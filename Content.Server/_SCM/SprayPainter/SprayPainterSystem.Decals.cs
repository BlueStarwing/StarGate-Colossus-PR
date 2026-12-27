using System.Numerics; // SCM
using Content.Server.Administration.Logs;
using Content.Server.Decals;
using Content.Server.Popups;
using Content.Shared._SCM.SprayPainter;
using Content.Shared.Database;
using Content.Shared.Decals;
using Content.Shared.Interaction;
using Content.Shared.SprayPainter.Components;
using Robust.Shared.Map.Enumerators; // SCM

namespace Content.Server.SprayPainter;

/// <summary>
/// Paints and removes floor decals, ported from the upstream spray painter rework.
/// </summary>
public sealed partial class SprayPainterSystem
{
    [Dependency] private DecalSystem _decals = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private IAdminLogManager _adminLog = default!;

    private void OnFloorAfterInteract(Entity<SprayPainterComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target != null)
            return;

        if (ent.Comp.DecalMode is not (DecalPaintMode.Add or DecalPaintMode.Remove))
            return;

        args.Handled = true;

        if (!HasPaint(ent, ent.Comp.DecalChargeCost, args.User, predicted: false))
            return;

        // SCM-start
        if (Hands.GetActiveItem(args.User) != ent.Owner)
            return;

        if (ent.Comp.DecalMode == DecalPaintMode.Add)
        {
            if (!TryPaintPosition(args.User, ent.Comp, args.ClickLocation, out var position))
                return;

            if (!_decals.TryAddDecal(ent.Comp.SelectedDecal, position, out _, ent.Comp.SelectedDecalColor, Angle.FromDegrees(ent.Comp.SelectedDecalAngle), 0, false))
                return;

            _adminLog.Add(LogType.CrayonDraw, LogImpact.Low, $"{ToPrettyString(args.User):user} painted a {ent.Comp.SelectedDecal} at {position}");
        }
        else
        {
            if (!TryFloor(args.ClickLocation, ent.Comp.SnapDecals, out var position)
                || !TryComp<DecalGridComponent>(position.EntityId, out var decalGrid))
            {
                _popup.PopupEntity(Loc.GetString("spray-painter-interact-nothing-to-remove"), args.User, args.User);
                return;
            }

            var grid = position.EntityId;
            var decals = GetRemovableDecals(decalGrid, position.Position);
            // SCM-end
            if (decals.Count == 0)
            {
                _popup.PopupEntity(Loc.GetString("spray-painter-interact-nothing-to-remove"), args.User, args.User);
                return;
            }

            // SCM-start
            foreach (var id in decals)
                _decals.RemoveDecal(grid, id, decalGrid);
            // SCM-end

            _adminLog.Add(LogType.CrayonDraw, LogImpact.Low, $"{ToPrettyString(args.User):user} removed {decals.Count} decals at {position}");
        }

        TryUsePaint(ent, ent.Comp.DecalChargeCost);
        Audio.PlayPvs(ent.Comp.SpraySound, ent);
    }

    // SCM-start
    private List<uint> GetRemovableDecals(DecalGridComponent grid, Vector2 center)
    {
        // Decals are indexed by their lower-left corner, which can be across a chunk boundary.
        const float radius = 0.75f;
        var origin = center - new Vector2(0.5f);
        var chunks = new ChunkIndicesEnumerator(origin, radius, SharedDecalSystem.ChunkSize);
        var ids = new List<uint>();
        while (chunks.MoveNext(out var index))
        {
            if (!grid.ChunkCollection.ChunkCollection.TryGetValue(index.Value, out var chunk))
                continue;

            foreach (var (id, decal) in chunk.Decals)
            {
                if (Vector2.DistanceSquared(origin, decal.Coordinates) <= radius * radius && IsDecalRemovable(decal))
                    ids.Add(id);
            }
        }

        return ids;
    }
    // SCM-end

    /// <summary>
    /// Only the decals the painter can draw can be scrubbed off with it.
    /// </summary>
    private bool IsDecalRemovable(Decal decal)
    {
        return Proto.TryIndex<DecalPrototype>(decal.Id, out var proto) && SprayPainterDecals.IsPaintable(proto);
    }
}
