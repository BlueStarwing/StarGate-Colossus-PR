/*
 * This file is sublicensed under MIT License
 * https://github.com/space-wizards/space-station-14/blob/master/LICENSE.TXT
 */

using System.Numerics; // SCM
using Content.Shared._CE.ZLevels.Core.Components;
using Content.Shared._CE.ZLevels.Core.EntitySystems;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared.Maps;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared._CE.ZLevels.Roof;

/// <summary>
/// Systems that automatically covers tiles with roofs (or removes roofs)
/// if there is a tile on one of the levels above in the ZLevels Map or Grid network.
/// </summary>
public abstract partial class CESharedZLevelsRoofSystem : EntitySystem
{
    [Dependency] protected CESharedZLevelsSystem ZLevel = null!;
    [Dependency] protected SharedRoofSystem Roof = null!;
    [Dependency] protected SharedMapSystem Map = null!;
    [Dependency] protected ITileDefinitionManager TilDefMan = null!;

    [Dependency] protected EntityQuery<MapGridComponent> GridQuery = default!;
    [Dependency] protected EntityQuery<RoofComponent> RoofQuery = default!;
    [Dependency] protected EntityQuery<CEZMapComponent> ZMapQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CEZLevelRoofComponent, TileChangedEvent>(OnTileChanged);
    }

    private void OnTileChanged(Entity<CEZLevelRoofComponent> ent, ref TileChangedEvent args)
    {
        if (!GridQuery.TryComp(ent, out var currentMapGrid))
            return;
        if (!RoofQuery.TryComp(ent, out var currentRoof))
            return;

        if (args.Changes.Length == 0)
            return;

        if (ZMapQuery.TryComp(ent, out var zLevelMapComp))
            OnMapTileChanged(ent, currentMapGrid, currentRoof, zLevelMapComp, args);
        else
            OnGridTileChanged(ent, currentMapGrid, args); // SCM
    }

    /// <summary>
    /// Planetary map path: propagate roof state down through the z-map network.
    /// </summary>
    private void OnMapTileChanged(
        EntityUid mapUid,
        MapGridComponent currentMapGrid,
        RoofComponent currentRoof,
        CEZMapComponent zLevelMapComp,
        TileChangedEvent args)
    {
        // SCM-start: empty columns were skipped by the full map pass. Resolve the
        // real ceiling when the first tile is placed there, including a glass floor.
        var mapsBelow = ZLevel.GetAllMapsBelow((mapUid, zLevelMapComp));
        // The planet surface and its roofs are already maintained by the city system.
        var resolveCeiling = !HasComp<Content.Shared._WG.Planets.WGPlanetLayerComponent>(mapUid);
        if (!resolveCeiling && mapsBelow.Count == 0)
            return;

        List<EntityUid>? above = null;
        // SCM-end
        Dictionary<Vector2i, bool> roofMap = new();
        foreach (var change in args.Changes)
        {
            var tileDef = (ContentTileDefinition)TilDefMan[change.NewTile.TypeId];
            var roovedAbove = Roof.IsRooved((mapUid, currentMapGrid, currentRoof), change.GridIndices);
            // SCM-start
            if (resolveCeiling && !roovedAbove && change.OldTile.IsEmpty && !change.NewTile.IsEmpty)
            {
                above ??= ZLevel.GetAllMapsAbove((mapUid, zLevelMapComp));
                foreach (var level in above)
                {
                    if (!GridQuery.TryComp(level, out var grid) ||
                        !Map.TryGetTile(grid, change.GridIndices, out var tile) || tile.IsEmpty ||
                        ((ContentTileDefinition) TilDefMan[tile.TypeId]).Transparent)
                        continue;

                    Roof.SetRoof((mapUid, currentMapGrid, currentRoof), change.GridIndices, true);
                    roovedAbove = true;
                    break;
                }
            }

            roofMap[change.GridIndices] = roovedAbove || !tileDef.Transparent;
            // SCM-end
        }

        foreach (var mapBelow in mapsBelow)
        {
            if (!GridQuery.TryComp(mapBelow, out var mapGridBelow))
                continue;

            var roofBelow = EnsureComp<RoofComponent>(mapBelow);

            foreach (var (indices, rooved) in roofMap)
            {
                Roof.SetRoof((mapBelow, mapGridBelow, roofBelow), indices, rooved);

                // SCM-start: match the full roof calculation on intermediate glass floors.
                if (Map.TryGetTile(mapGridBelow, indices, out var tile) && !tile.IsEmpty &&
                    !((ContentTileDefinition) TilDefMan[tile.TypeId]).Transparent)
                    roofMap[indices] = true;
                // SCM-end
            }
        }
    }

    // SCM-start: resolve just the edited columns. A deck only shades lower depths.
    private readonly List<(int Depth, EntityUid Uid, MapGridComponent Grid, RoofComponent Roof)> _decks = new();

    private void OnGridTileChanged(EntityUid gridUid, MapGridComponent grid, TileChangedEvent args)
    {
        if (!ZLevel.TryGetGridNetwork(gridUid, out var network))
            return;

        _decks.Clear();
        foreach (var uid in network.Comp.Grids)
        {
            if (ZLevel.TryGetGridZDepth(uid) is { } depth && GridQuery.TryComp(uid, out var other) &&
                RoofQuery.TryComp(uid, out var roof))
                _decks.Add((depth, uid, other, roof));
        }

        _decks.Sort(static (a, b) => b.Depth.CompareTo(a.Depth));
        var editedDepth = ZLevel.TryGetGridZDepth(gridUid);
        foreach (var change in args.Changes)
        {
            var position = Map.GridTileToWorldPos(gridUid, grid, change.GridIndices);
            foreach (var (depth, uid, other, roof) in _decks)
            {
                if (uid == gridUid)
                {
                    Roof.SetRoof((uid, other, roof), change.GridIndices,
                        !change.NewTile.IsEmpty && CoveredAbove(depth, position));
                    continue;
                }

                if (editedDepth == null || depth >= editedDepth)
                    continue;

                // Bound the edited tile by its half-diagonal. For unit tiles at
                // most four lower centres qualify, even for independently rotated decks.
                var center = Map.WorldToLocal(uid, other, position) / other.TileSize - new Vector2(0.5f);
                var radius = grid.TileSize * 0.707107f / other.TileSize;
                var maxX = (int) MathF.Floor(center.X + radius);
                var maxY = (int) MathF.Floor(center.Y + radius);
                for (var x = (int) MathF.Ceiling(center.X - radius); x <= maxX; x++)
                for (var y = (int) MathF.Ceiling(center.Y - radius); y <= maxY; y++)
                {
                    var cell = new Vector2i(x, y);
                    if (!Map.TryGetTile(other, cell, out var tile) || tile.IsEmpty)
                        continue;

                    var world = Map.GridTileToWorldPos(uid, other, cell);
                    if (Map.WorldToTile(gridUid, grid, world) == change.GridIndices)
                        Roof.SetRoof((uid, other, roof), cell, CoveredAbove(depth, world));
                }
            }
        }

        _decks.Clear();
    }

    private bool CoveredAbove(int depth, Vector2 position)
    {
        foreach (var deck in _decks)
        {
            if (deck.Depth <= depth)
                break;

            var cell = Map.WorldToTile(deck.Uid, deck.Grid, position);
            if (Map.TryGetTile(deck.Grid, cell, out var tile) && !tile.IsEmpty &&
                !((ContentTileDefinition) TilDefMan[tile.TypeId]).Transparent)
                return true;
        }

        return false;
    }
    // SCM-end
}
