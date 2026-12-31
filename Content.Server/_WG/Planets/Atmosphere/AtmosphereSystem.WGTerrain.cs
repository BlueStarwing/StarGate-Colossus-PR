using Content.Server._WG.Planets.Atmosphere;
using Content.Server.Atmos.Components;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared._WG.Planets;
using Content.Shared.Doors.Components; // SCM
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server.Atmos.EntitySystems;

public sealed partial class AtmosphereSystem
{
    /// <summary>Gives a planet layer's ground grid an atmosphere that simulates only what is built on it.</summary>
    public void WgAddTerrainAtmosphere(Entity<MapGridComponent> ground, HashSet<int> openTiles)
    {
        var terrain = EnsureComp<WGTerrainAtmosphereComponent>(ground);
        terrain.OpenTiles.UnionWith(openTiles);

        var atmos = EnsureComp<GridAtmosphereComponent>(ground);

        // Startup queued every loaded tile; only what is already built needs a look.
        atmos.InvalidatedCoords.Clear();
        var tiles = _map.GetAllTiles(ground, ground.Comp);

        while (tiles.MoveNext(out var tile))
        {
            if (!terrain.OpenTiles.Contains(tile.Value.Tile.TypeId))
                atmos.InvalidatedCoords.Add(tile.Value.GridIndices);
        }
    }

    /// <summary>
    /// Whether any tile in a tile box of a planet layer, corners included, is built on: one the layer's atmosphere
    /// simulates rather than leaves to the planet's air.
    /// </summary>
    public bool WgHasBuiltTile(EntityUid grid, Vector2i from, Vector2i to)
    {
        if (!WgIsTerrain(grid) || !_atmosQuery.TryComp(grid, out var atmos))
            return false;

        var tiles = atmos.Tiles;

        for (var x = from.X; x <= to.X; x++)
        for (var y = from.Y; y <= to.Y; y++)
        {
            if (tiles.TryGetValue(new Vector2i(x, y), out var tile) && !tile.NoGridTile)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Takes the smoke, the missing oxygen and the heat a fire left out of a tracked tile on a planet layer, back to the
    /// map's air. Bare ground shares that air already.
    /// </summary>
    public void WgRestoreBurntAir(EntityUid grid, Vector2i index)
    {
        if (!WgIsTerrain(grid) || !_atmosQuery.TryComp(grid, out var atmos)
            || !atmos.Tiles.TryGetValue(index, out var tile) || tile.Air is not { Immutable: false } air
            || !TryComp<MapAtmosphereComponent>(Transform(grid).MapUid, out var map) || map.Space
            || map.Mixture.Volume <= 0f)
        {
            return;
        }

        var scale = air.Volume / map.Mixture.Volume;
        var oxygen = map.Mixture.GetMoles(Gas.Oxygen) * scale;

        if (air.GetMoles(Gas.Oxygen) < oxygen)
            air.SetMoles(Gas.Oxygen, oxygen);


        if (air.Temperature > map.Mixture.Temperature)
            air.Temperature = map.Mixture.Temperature;

        tile.Hotspot = new Hotspot();
    }

    /// <summary>Whether the grid is a planet layer's ground.</summary>
    private bool WgIsTerrain(EntityUid grid)
    {
        return HasComp<WGTerrainAtmosphereComponent>(grid);
    }

    /// <summary>Whether a tile is a planet layer's bare ground, which shares the map's air instead of holding its own.</summary>
    private bool WgIsBareGround(EntityUid grid, Tile tile)
    {
        return TryComp<WGTerrainAtmosphereComponent>(grid, out var terrain) && terrain.OpenTiles.Contains(tile.TypeId);
    }

    /// <summary>Whether a tile is bare or missing ground of a planet layer that atmos isn't tracking, so nothing needs revalidating.</summary>
    private bool WgIsUntrackedGround(EntityUid grid, Vector2i index)
    {
        if (!TryComp<WGTerrainAtmosphereComponent>(grid, out var terrain)
            || !_atmosQuery.TryComp(grid, out var atmos)
            || atmos.Tiles.ContainsKey(index)
            || !TryComp<MapGridComponent>(grid, out var mapGrid))
        {
            return false;
        }

        return !_map.TryGetTile(mapGrid, index, out var tile) || tile.IsEmpty || terrain.OpenTiles.Contains(tile.TypeId);
    }

    // SCM-start
    private bool IsPlanetWithAir(EntityUid grid, EntityUid? mapUid) =>
        mapUid is { } layer && _mapAtmosQuery.TryComp(layer, out var map) && !map.Space
        && (WgIsTerrain(grid) || HasComp<WGPlanetLayerComponent>(layer));

    // An airlock can retain its own air while closed. Only seed that volume during
    // initial grid setup. A later replacement of a wall must not pressurize a vacuum.
    private bool TryInitializeClosedPlanetDoor(
        Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent> ent,
        TileAtmosphere tile,
        float volume)
    {
        if (!IsPlanetWithAir(ent, ent.Comp4.MapUid))
            return false;

        foreach (var uid in _map.GetAnchoredEntities(ent.Owner, ent.Comp3, tile.GridIndices))
        {
            if (!HasComp<DoorComponent>(uid))
                continue;

            if (ent.Comp1.UpdateCounter == 1)
            {
                tile.Air = new GasMixture(volume);
                WgFillFromMap(ent, tile.Air);
            }

            return true;
        }

        return false;
    }

    // A material door becomes passable before the next atmos cycle. Restore its missing
    // volume from reachable tiles now, leaving the normal queued revalidation in place.
    private void OnPlanetDoorOpened(Entity<DoorComponent> door, ref AirtightChanged args)
    {
        if (!args.AirBlockedChanged || args.Airtight.AirBlocked || !args.Airtight.FixVacuum
            || args.Airtight.LifeStage != ComponentLifeStage.Running || !Transform(door).Anchored)
            return;

        var (uid, indices) = args.Airtight.LastPosition;
        if (!_atmosQuery.TryComp(uid, out var atmos) || !atmos.Simulated
            || !atmos.Tiles.TryGetValue(indices, out var tile) || tile.Air != null || tile.MapAtmosphere
            || tile.AirtightData.BlockedDirections != AtmosDirection.All)
            return;

        var xform = Transform(uid);
        if (!IsPlanetWithAir(uid, xform.MapUid)
            || !TryComp(uid, out MapGridComponent? grid) || !TryComp(uid, out GasTileOverlayComponent? overlay))
            return;

        UpdateAirtightData(uid, atmos, grid, tile);
        if (tile.AirtightData.BlockedDirections == AtmosDirection.All || !tile.AirtightData.FixVacuum)
            return;

        Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent> ent =
            new(uid, atmos, overlay, grid, xform);
        UpdateAdjacentTiles(ent, tile, activate: true, openingDoor: true);
        if (!TryFillPlanetDoor(tile, GetVolumeForTiles(grid)))
            return;

        AddActiveTile(atmos, tile);
        InvalidateVisuals(ent, tile);
    }

    private bool TryFillPlanetDoor(TileAtmosphere tile, float volume)
    {
        // Count real vacuum as a cell. An uninitialized or blocked neighbour has no volume.
        Span<float> pressures = stackalloc float[Atmospherics.Directions];
        var total = 0f;
        var count = 0;
        for (var i = 0; i < pressures.Length; i++)
        {
            var air = tile.AdjacentTiles[i]?.Air;
            pressures[i] = air?.Pressure ?? 0f;
            total += pressures[i];
            if (air != null)
                count++;
        }

        if (count == 0)
            return false;

        var passage = new GasMixture(volume) { Temperature = Atmospherics.T20C };
        tile.Air = passage;
        tile.AirArchived = null;
        tile.ArchivedCycle = 0;

        // Include the new volume in the mean. Draw only the surplus above it so that
        // opening a second door cannot drain the first below the equilibrium pressure.
        var target = total / (count + 1);
        var surplus = 0f;
        foreach (var pressure in pressures)
            surplus += MathF.Max(0f, pressure - target);

        if (surplus <= 0f)
            return true;

        var fraction = MathF.Min(1f, target / surplus);
        for (var i = 0; i < pressures.Length; i++)
        {
            var pressure = pressures[i];
            if (pressure <= target || tile.AdjacentTiles[i]?.Air is not { } donor)
                continue;

            var ratio = fraction * (pressure - target) / pressure;
            Merge(passage, donor.RemoveRatio(ratio));
        }

        return true;
    }
    // SCM-end

    /// <summary>
    /// Fills a tile newly built on a planet layer with the air around it, or the map's air, instead of a vacuum. On the
    /// ground grid it takes its neighbours' air; on any other grid, the layer's.
    /// </summary>
    private void WgFillTerrainTile(
        Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent> ent,
        TileAtmosphere tile,
        AirtightData airtight)
    {
        // FixVacuum has already averaged the neighbours in.
        if (airtight.FixVacuum || tile.Air is not { Immutable: false } air)
            return;

        if (!WgIsTerrain(ent))
        {
            // A grid off the ground, such as a city's upper level, gets its atmosphere only once it is big enough, every
            // tile at once; without this its sealed rooms start as a vacuum. Orbit's air is space, so it stays empty.
            if (ent.Comp4.MapUid is { } layer && HasComp<WGPlanetLayerComponent>(layer))
                WgFillFromMap(ent, air);

            return;
        }

        var neighbours = 0;

        foreach (var adjacent in tile.AdjacentTiles)
        {
            if (adjacent?.Air != null)
                neighbours++;
        }

        if (neighbours > 0)
        {
            // An equal share of each neighbour, put back afterwards. GridFixTileVacuum does the same but leaves
            // the tile at room temperature, which is a gust on a hot or cold world.
            foreach (var adjacent in tile.AdjacentTiles)
            {
                if (adjacent?.Air == null)
                    continue;

                var share = adjacent.Air.RemoveRatio(1f / neighbours);
                Merge(air, share);
                Merge(adjacent.Air, share);
            }

            return;
        }

        WgFillFromMap(ent, air);
    }

    /// <summary>Gives a tile's air the grid's map air, scaled to the tile's volume, unless the map is space.</summary>
    private void WgFillFromMap(Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent> ent, GasMixture air)
    {
        if (!TryComp<MapAtmosphereComponent>(ent.Comp4.MapUid, out var map) || map.Space)
            return;

        var volume = air.Volume;
        air.CopyFrom(map.Mixture);

        if (map.Mixture.Volume > 0f && !MathHelper.CloseTo(volume, map.Mixture.Volume))
            air.Multiply(volume / map.Mixture.Volume);

        air.Volume = volume;
    }
}
