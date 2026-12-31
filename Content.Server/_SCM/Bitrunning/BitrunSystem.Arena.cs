using System.Numerics;
using Content.Server._Mono.Cleanup;
using Content.Server._SCM.Maps;
using Content.Server._WG.Planets;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Shuttles.Components;
using Content.Shared.Gravity;
using Content.Shared.Light.Components;
using Robust.Server.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;

namespace Content.Server._SCM.Bitrunning;

public sealed partial class BitrunSystem
{
    [Dependency] private StagedMapInitSystem _arenaInit = default!;
    [Dependency] private SharedMapSystem _arenaMaps = default!;
    [Dependency] private PvsOverrideSystem _arenaPvs = default!;
    [Dependency] private AtmosphereSystem _arenaAtmos = default!;
    [Dependency] private ITileDefinitionManager _arenaTiles = default!;
    [Dependency] private SharedPhysicsSystem _arenaPhysics = default!;

    // North is up. The white stripe connects the blue entry pad to the orange archive.
    private static readonly string[] ArchivePlan =
    [
        "###############",
        "#.............#",
        "#....=====....#",
        "#.BRB=...=OOO.#",
        "#.BSS=.#.=OMO.#",
        "#.BSS..#..OOO.#",
        "#......#......#",
        "#......#......#",
        "###############",
    ];

    private IEnumerable<bool> BuildArena(Run run)
    {
        run.Map = _arenaMaps.CreateMap(out var mapId, runMapInit: false);
        _arenaPvs.SetRangeLimited(run.Map, true);
        _arenaPvs.LimitDeletionToMap(run.Map, run.Map);
        EnsureComp<CleanupImmuneComponent>(run.Map);
        _arenaMaps.SetAmbientLight(mapId, Color.FromHex("#DAEDFF"));

        // The map has no grids yet, so there are no existing atmosphere tiles to refresh.
        var air = EnsureComp<MapAtmosphereComponent>(run.Map);
        _arenaAtmos.SetMapGasMixture(run.Map, WGPlanetNetworkSystem.SCMStandardAir(), air, updateTiles: false);
        _arenaAtmos.SetMapSpace(run.Map, false, air, updateTiles: false);
        yield return true;

        var grid = _arenaMaps.CreateGridEntity(run.Map);
        run.Grid = grid.Owner;
        _arenaPvs.SetRangeLimited(run.Grid, true);
        _arenaPvs.LimitDeletionToMap(run.Grid, run.Map);
        EnsureComp<CleanupImmuneComponent>(run.Grid);
        EnsureComp<SkipAutomaticAtmosphereComponent>(run.Grid);
        RemComp<ShuttleComponent>(run.Grid);
        RemComp<ImplicitRoofComponent>(run.Grid);
        var gravity = EnsureComp<GravityComponent>(run.Grid);
        gravity.Enabled = true;
        gravity.Inherent = true;
        Dirty(run.Grid, gravity);

        var floor = new Tile(_arenaTiles["FloorDarkMono"].TileId);
        var path = new Tile(_arenaTiles["FloorWhiteMono"].TileId);
        var blue = new Tile(_arenaTiles["FloorShuttleBlue"].TileId);
        var orange = new Tile(_arenaTiles["FloorShuttleOrange"].TileId);
        var tiles = new List<(Vector2i, Tile)>(ArchivePlan.Length * ArchivePlan[0].Length);
        var walls = new List<EntityCoordinates>(48);
        var receiver = default(EntityCoordinates);
        for (var row = 0; row < ArchivePlan.Length; row++)
        for (var x = 0; x < ArchivePlan[row].Length; x++)
        {
            var y = ArchivePlan.Length - 1 - row;
            var cell = ArchivePlan[row][x];
            var tile = cell switch
            {
                'B' or 'S' or 'R' => blue,
                'O' or 'M' => orange,
                '=' => path,
                _ => floor,
            };
            tiles.Add((new Vector2i(x, y), tile));
            var center = new EntityCoordinates(run.Grid, x + 0.5f, y + 0.5f);
            switch (cell)
            {
                case '#': walls.Add(center); break;
                case 'S': run.Spawns.Add(center); break;
                case 'R': receiver = center; break;
                case 'M': run.ModuleSpawn = center; break;
            }
        }

        // All tiles fit one chunk. Rebuild its fixtures once, before placing the walls.
        _arenaMaps.SetTiles(grid, tiles);
        yield return true;

        const int wallsPerTick = 6;
        for (var i = 0; i < walls.Count; i++)
        {
            var wall = SpawnAttachedTo("SCMBitrunWall", walls[i]); // SCM
            _arenaPvs.LimitDeletionToMap(wall, run.Map);
            if ((i + 1) % wallsPerTick == 0)
                yield return true;
        }

        run.Receiver = SpawnAttachedTo("SCMBitrunReceiver", receiver); // SCM
        run.Module = SpawnAttachedTo("SCMBitrunModule", run.ModuleSpawn); // SCM
        _arenaInit.Queue(run.Map);
        while (_arenaInit.IsPending(run.Map))
            yield return true;
    }

    private void RecoverArenaModule(Run run)
    {
        if (_containers.IsEntityInContainer(run.Module))
            return;

        var xform = Transform(run.Module);
        var x = (int) MathF.Floor(xform.LocalPosition.X);
        var row = ArchivePlan.Length - 1 - (int) MathF.Floor(xform.LocalPosition.Y);
        if (xform.ParentUid == run.Grid && row >= 0 && row < ArchivePlan.Length &&
            x >= 0 && x < ArchivePlan[row].Length && ArchivePlan[row][x] is not ('#' or 'R'))
            return;

        _arenaPhysics.SetLinearVelocity(run.Module, Vector2.Zero);
        _arenaPhysics.SetAngularVelocity(run.Module, 0f);
        _transform.SetCoordinates(run.Module, run.ModuleSpawn);
    }
}
