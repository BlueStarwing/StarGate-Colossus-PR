/*
 * This file is sublicensed under MIT License
 * https://github.com/space-wizards/space-station-14/blob/master/LICENSE.TXT
 */

using System.Numerics; // SCM
using Content.Shared._CE.ZLevels.Core.Components;
using Content.Shared._CE.ZLevels.Core.EntitySystems;
using Content.Shared._CE.ZLevels.Roof;
using Content.Shared.Light.Components;
using Content.Shared.Maps;
using Robust.Shared.Map.Components; // SCM

namespace Content.Server._CE.ZLevels.Roof;

public sealed partial class CEZLevelsRoofSystem
{
    // SCM-start: only project roofs while a deck belongs to a network.
    [Dependency] private SharedTransformSystem _transform = default!;

    private readonly record struct GridRoof(
        int Depth, EntityUid Uid, MapGridComponent Grid, RoofComponent Roof, Matrix3x2 Inverse);

    private readonly Dictionary<EntityUid, (Color? ImplicitColor, Dictionary<Vector2i, ulong>? Tiles, bool HadMarker)> _originalRoofs = new();
    private readonly List<GridRoof> _gridRoofs = new();

    private void InitGrids()
    {
        SubscribeLocalEvent<CEZGridComponent, ComponentShutdown>(OnGridShutdown);
        SubscribeLocalEvent<CEZGridNetworkComponent, CEZLevelGridNetworkUpdatedEvent>(OnZGridNetworkUpdate);
    }

    private void OnZGridNetworkUpdate(Entity<CEZGridNetworkComponent> ent, ref CEZLevelGridNetworkUpdatedEvent args)
    {
        RecalculateGridRoofs(ent);
    }

    private RoofComponent PrepareGridRoof(EntityUid uid)
    {
        if (_originalRoofs.ContainsKey(uid))
            return EnsureComp<RoofComponent>(uid);

        // A shuttle normally has an implicit roof. An authored roof may have a custom mask instead.
        Color? color = null;
        if (TryComp<ImplicitRoofComponent>(uid, out var implicitRoof))
        {
            color = implicitRoof.Color;
            RemComp<ImplicitRoofComponent>(uid);
        }

        Dictionary<Vector2i, ulong>? original = null;
        if (RoofQuery.TryComp(uid, out var roof))
        {
            original = roof.Data;
            roof.Data = new();
            Dirty(uid, roof);
        }
        else
            roof = EnsureComp<RoofComponent>(uid);

        _originalRoofs.Add(uid, (color, original, HasComp<CEZLevelRoofComponent>(uid)));
        EnsureComp<CEZLevelRoofComponent>(uid);
        return roof;
    }

    private void OnGridShutdown(Entity<CEZGridComponent> ent, ref ComponentShutdown args)
    {
        if (!_originalRoofs.Remove(ent.Owner, out var original) || TerminatingOrDeleted(ent.Owner))
            return;

        if (!original.HadMarker)
            RemComp<CEZLevelRoofComponent>(ent.Owner);

        if (original.Tiles != null)
        {
            var roof = EnsureComp<RoofComponent>(ent.Owner);
            roof.Data = original.Tiles;
            Dirty(ent.Owner, roof);
        }
        else
            RemComp<RoofComponent>(ent.Owner);

        if (original.ImplicitColor is { } color)
        {
            var implicitRoof = EnsureComp<ImplicitRoofComponent>(ent.Owner);
            implicitRoof.Color = color;
            Dirty(ent.Owner, implicitRoof);
        }
    }

    public void RecalculateGridRoofs(Entity<CEZGridNetworkComponent> network)
    {
        _gridRoofs.Clear();
        foreach (var uid in network.Comp.Grids)
        {
            if (!TerminatingOrDeleted(uid) && ZLevel.TryGetGridZDepth(uid) is { } depth &&
                GridQuery.TryComp(uid, out var grid))
                _gridRoofs.Add(new GridRoof(depth, uid, grid, PrepareGridRoof(uid), _transform.GetInvWorldMatrix(uid)));
        }

        _gridRoofs.Sort(static (a, b) => b.Depth.CompareTo(a.Depth));
        foreach (var (depth, uid, grid, roof, _) in _gridRoofs)
        {
            if (depth == _gridRoofs[0].Depth)
            {
                if (roof.Data.Count != 0)
                {
                    roof.Data.Clear();
                    Dirty(uid, roof);
                }

                continue;
            }

            // Round only in the upper deck's local frame. Rotated neighbours can share a world tile.
            var world = _transform.GetWorldMatrix(uid);
            var tiles = Map.GetAllTiles(uid, grid);
            while (tiles.MoveNext(out var tile))
            {
                var cell = tile.Value.GridIndices;
                var position = Vector2.Transform(Map.TileCenterToVector((uid, grid), cell), world);
                var covered = false;
                foreach (var above in _gridRoofs)
                {
                    if (above.Depth <= depth)
                        break;

                    var index = (Vector2.Transform(position, above.Inverse) / above.Grid.TileSize).Floored();
                    if (!Map.TryGetTile(above.Grid, index, out var floor) || floor.IsEmpty ||
                        ((ContentTileDefinition) TilDefMan[floor.TypeId]).Transparent)
                        continue;

                    covered = true;
                    break;
                }

                Roof.SetRoof((uid, grid, roof), cell, covered);
            }
        }

        _gridRoofs.Clear();
    }
    // SCM-end
}
