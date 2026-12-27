/*
 * This file is sublicensed under MIT License
 * https://github.com/space-wizards/space-station-14/blob/master/LICENSE.TXT
 */

using System.Linq;
using Content.Server._CE.ZLevels.Core;
using Content.Shared._CE.ZLevels.Core.Components;
using Content.Shared.Light.Components;
using Content.Shared.Maps;

namespace Content.Server._CE.ZLevels.Roof;

public sealed partial class CEZLevelsRoofSystem
{
    private void InitMaps()
    {
        SubscribeLocalEvent<CEZMapNetworkComponent, CEZLevelMapNetworkUpdatedEvent>(OnMapNetworkUpdated);
    }

    // SCM-start: only columns covered by the retiring map can lose their roof.
    private void OnLevelRemoved(CEZMapNetworkComponent network, Entity<CEZMapComponent> ent)
    {
        if (!GridQuery.TryComp(ent, out var grid))
            return;

        var tiles = Map.GetAllTiles(ent, grid);
        while (tiles.MoveNext(out var removed))
        {
            if (((ContentTileDefinition) TilDefMan[removed.Value.Tile.TypeId]).Transparent)
                continue;

            var index = removed.Value.GridIndices;
            for (var i = network.SortedZLevels.Count - 1; i >= 0; i--)
            {
                var map = network.SortedZLevels[i];
                if (!map.IsValid() || map == ent.Owner || !GridQuery.TryComp(map, out var other) ||
                    TerminatingOrDeleted(map) || EntityManager.IsQueuedForDeletion(map))
                    continue;

                if (i + network.SortedMin < ent.Comp.Depth && RoofQuery.TryComp(map, out var roof))
                    Roof.SetRoof((map, other, roof), index, false);

                if (Map.TryGetTile(other, index, out var tile) && !tile.IsEmpty &&
                    !((ContentTileDefinition) TilDefMan[tile.TypeId]).Transparent)
                    break;
            }
        }
    }
    // SCM-end

    private void OnMapNetworkUpdated(Entity<CEZMapNetworkComponent> ent, ref CEZLevelMapNetworkUpdatedEvent args)
    {
        // SCM-start
        if (args.RemovedLevel is { } level)
        {
            OnLevelRemoved(ent.Comp, level);
            return;
        }
        // SCM-end

        RecalculateMapRoofs(ent);
    }

    private void RecalculateMapRoofs(Entity<CEZMapNetworkComponent> network)
    {
        _roofMap.Clear();

        List<EntityUid> sortedMaps = new();
        foreach (var mapUid in network.Comp.ZLevels
                     .OrderByDescending(kv => kv.Key) // depth sorting
                     .Select(kv => kv.Value)
                     .Where(uid => uid.HasValue)
                     .Select(uid => uid!.Value))
        {
            sortedMaps.Add(mapUid);
        }

        foreach (var map in sortedMaps)
        {
            if (!GridQuery.TryComp(map, out var mapGrid))
                continue;

            var enumerator = Map.GetAllTiles(map, mapGrid);
            var roofComp = EnsureComp<RoofComponent>(map);

            while (enumerator.MoveNext(out var tileRef))
            {
                Roof.SetRoof((map, mapGrid, roofComp), tileRef.Value.GridIndices, _roofMap.Contains(tileRef.Value.GridIndices));

                var tileDef = (ContentTileDefinition)TilDefMan[tileRef.Value.Tile.TypeId];

                if (!tileDef.Transparent)
                    _roofMap.Add(tileRef.Value.GridIndices);
            }
        }
    }
}
