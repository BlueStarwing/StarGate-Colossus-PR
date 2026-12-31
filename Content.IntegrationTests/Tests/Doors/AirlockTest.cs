using System.Numerics;
// SCM-start
using Content.Server._WG.Planets;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._WG.Planets;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.CCVar;
using Robust.Shared.Configuration;
using Robust.Shared.Map.Components;
// SCM-end
using Content.Server.Doors.Systems;
using Content.Shared.Doors.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.UnitTesting.Pool; // SCM

namespace Content.IntegrationTests.Tests.Doors
{
    [TestFixture]
    [TestOf(typeof(AirlockComponent))]
    public sealed class AirlockTest
    {
        [TestPrototypes]
        private const string Prototypes = @"
- type: entity
  name: AirlockPhysicsDummy
  id: AirlockPhysicsDummy
  components:
  - type: Physics
    bodyType: Dynamic
  - type: GravityAffected
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
            bounds: ""-0.49,-0.49,0.49,0.49""
        layer:
        - Impassable

- type: entity
  name: AirlockDummy
  id: AirlockDummy
  components:
  - type: Door
  - type: Airlock
  - type: DoorBolt
  - type: ApcPowerReceiver
    needsPower: false
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
            bounds: ""-0.49,-0.49,0.49,0.49""
        mask:
        - Impassable
";
        [Test]
        public async Task OpenCloseDestroyTest()
        {
            await using var pair = await PoolManager.GetServerClient();
            var server = pair.Server;

            var entityManager = server.ResolveDependency<IEntityManager>();
            var doors = entityManager.EntitySysManager.GetEntitySystem<DoorSystem>();

            EntityUid airlock = default;
            DoorComponent doorComponent = null;

            await server.WaitAssertion(() =>
            {
                airlock = entityManager.Spawn("AirlockDummy", MapCoordinates.Nullspace); // SCM

#pragma warning disable NUnit2045 // Interdependent assertions.
                Assert.That(entityManager.TryGetComponent(airlock, out doorComponent), Is.True);
                Assert.That(doorComponent.State, Is.EqualTo(DoorState.Closed));
#pragma warning restore NUnit2045
            });

            await server.WaitIdleAsync();

            await server.WaitAssertion(() =>
            {
                doors.StartOpening(airlock);
                Assert.That(doorComponent.State, Is.EqualTo(DoorState.Opening));
            });

            await server.WaitIdleAsync();

            await PoolManager.WaitUntil(server, () => doorComponent.State == DoorState.Open);

            Assert.That(doorComponent.State, Is.EqualTo(DoorState.Open));

            await server.WaitAssertion(() =>
            {
                doors.TryClose(airlock);
                Assert.That(doorComponent.State, Is.EqualTo(DoorState.Closing));
            });

            await PoolManager.WaitUntil(server, () => doorComponent.State == DoorState.Closed);

            Assert.That(doorComponent.State, Is.EqualTo(DoorState.Closed));

            await server.WaitAssertion(() =>
            {
                Assert.DoesNotThrow(() =>
                {
                    entityManager.DeleteEntity(airlock);
                });
            });

            server.RunTicks(5);

            await pair.CleanReturnAsync();
        }

        // SCM-start
        [Test]
        public async Task ReversingAfterPartialTransitionUpdatesCollision()
        {
            await using var pair = await PoolManager.GetServerClient();
            var server = pair.Server;
            var doors = server.System<DoorSystem>();
            var map = await pair.CreateTestMap();
            EntityUid uid = default;
            DoorComponent door = null;
            PhysicsComponent body = null;

            await server.WaitPost(() =>
            {
                uid = server.EntMan.SpawnAttachedTo("Airlock", new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f));
                door = server.EntMan.GetComponent<DoorComponent>(uid);
                body = server.EntMan.GetComponent<PhysicsComponent>(uid);
                door.OpenTimeTwo = System.TimeSpan.FromSeconds(0.5);
                doors.StartOpening(uid);
            });

            await PoolManager.WaitUntil(server, () => door.State == DoorState.Opening && door.Partial);
            Assert.That(body.CanCollide, Is.False);
            Assert.That(door.NextStateChange, Is.EqualTo(server.Timing.CurTime + door.OpenTimeTwo).Within(server.Timing.TickPeriod));
            await server.WaitPost(() => doors.StartClosing(uid));
            await PoolManager.WaitUntil(server, () => door.State == DoorState.Closed);
            Assert.That(body.CanCollide, Is.True);

            await server.WaitPost(() => doors.StartOpening(uid));
            await PoolManager.WaitUntil(server, () => door.State == DoorState.Open);
            await server.WaitPost(() => doors.StartClosing(uid));
            await PoolManager.WaitUntil(server, () => door.State == DoorState.Closing && door.Partial);
            Assert.That(body.CanCollide, Is.True);
            await server.WaitPost(() => doors.StartOpening(uid));
            await PoolManager.WaitUntil(server, () => door.State == DoorState.Open);
            Assert.That(body.CanCollide, Is.False);
            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task OpenDoorStaysPassableAfterPvsReentry()
        {
            await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
            var (server, client) = pair;
            var map = await pair.CreateTestMap();
            var transform = server.System<SharedTransformSystem>();
            var doors = server.System<DoorSystem>();
            var center = new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f);
            EntityUid viewer = default;
            EntityUid uid = default;

            await server.WaitPost(() =>
            {
                server.CfgMan.SetCVar(Robust.Shared.CVars.NetPVS, true);
                viewer = server.EntMan.SpawnAttachedTo("MobHuman", center.Offset(new Vector2(2, 0)));
                server.PlayerMan.SetAttachedEntity(pair.Player!, viewer);
                uid = server.EntMan.SpawnAttachedTo("BlastDoorOpen", center);
            });

            await pair.RunTicksSync(15);
            var clientDoor = pair.ToClientUid(uid);
            var body = client.EntMan.GetComponent<PhysicsComponent>(clientDoor);
            var door = client.EntMan.GetComponent<DoorComponent>(clientDoor);
            Assert.That(body.CanCollide, Is.False);

            await server.WaitPost(() => doors.SetNextStateChange(uid, System.TimeSpan.FromSeconds(2)));
            await pair.RunTicksSync(5);
            Assert.That(door.NextStateChange, Is.Not.Null);
            await server.WaitPost(() => doors.SetNextStateChange(uid, null));
            await pair.RunTicksSync(5);
            Assert.That(door.NextStateChange, Is.Null);

            await server.WaitPost(() => transform.SetCoordinates(viewer, center.Offset(new Vector2(64, 0))));
            await pair.RunTicksSync(20);
            var doorTransform = client.EntMan.GetComponent<TransformComponent>(clientDoor);
            Assert.That(doorTransform.ParentUid, Is.EqualTo(EntityUid.Invalid));

            await server.WaitPost(() => transform.SetCoordinates(viewer, center.Offset(new Vector2(2, 0))));
            await pair.RunTicksSync(20);
            Assert.That(doorTransform.Anchored, Is.True);
            Assert.That(door.State, Is.EqualTo(DoorState.Open));
            Assert.That(body.CanCollide, Is.False);
            await pair.CleanReturnAsync();
        }
        // SCM-end

        // SCM-start
        [TestCase("N14DoorWoodRoom", false, false, false, false, TestName = "PlanetDoorPressure_Verdansk")]
        [TestCase("WoodDoor", true, false, false, false, TestName = "PlanetDoorPressure_NerisTerrain")]
        [TestCase("Airlock", false, false, false, false, TestName = "PlanetDoorPressure_RetainedVolume")]
        [TestCase("WoodDoor", false, true, false, false, TestName = "PlanetDoorPressure_StackedDoorsInVacuum")]
        [TestCase("WoodDoor", false, false, true, false, TestName = "PlanetDoorPressure_AdjacentDoors")]
        [TestCase("WoodDoor", false, false, false, true, TestName = "PlanetDoorPressure_CloseDuringRevalidation")]
        public async Task PlanetDoorPressureAtPartialOpen(string prototype, bool terrain, bool vacuum, bool adjacentDoors, bool pause)
        {
            await using var pair = await PoolManager.GetServerClient();
            var server = pair.Server;
            var map = await pair.CreateTestMap();
            var entities = server.EntMan;
            var atmos = server.System<AtmosphereSystem>();
            var doors = server.System<DoorSystem>();
            var maps = server.System<SharedMapSystem>();
            var grid = map.Grid.Owner;
            var center = new EntityCoordinates(grid, 0.5f, 0.5f);
            EntityUid door = default;
            EntityUid second = default;
            var rightRoom = new Vector2i(adjacentDoors ? 2 : 1, 0);
            GasMixture Air(Vector2i at) => atmos.GetTileMixture(grid, map.MapUid, at);

            await server.WaitPost(() =>
            {
                entities.EnsureComponent<WGPlanetLayerComponent>(map.MapUid);
                atmos.SetMapAtmosphere(map.MapUid, false, WGPlanetNetworkSystem.SCMStandardAir());

                // Two sealed rooms separated by the doorway, with no outside gas supply.
                for (var x = -2; x <= rightRoom.X + 1; x++)
                for (var y = -1; y <= 1; y++)
                {
                    maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
                    if (y != 0 || x == -2 || x == rightRoom.X + 1)
                        entities.SpawnAttachedTo("WallSolid", center.Offset(new Vector2(x, y)));
                }

                door = entities.SpawnAttachedTo(prototype, center);
                if (vacuum)
                    second = entities.SpawnAttachedTo("Airlock", center);
                else if (adjacentDoors)
                    second = entities.SpawnAttachedTo("WoodDoor", center.Offset(Vector2.UnitX));

                if (terrain)
                    atmos.WgAddTerrainAtmosphere(map.Grid, new());
                else
                    entities.EnsureComponent<GridAtmosphereComponent>(grid);
            });

            await server.WaitRunTicks(45);
            var total = 0f;
            await server.WaitAssertion(() =>
            {
                var left = Air(Vector2i.Left);
                var right = Air(rightRoom);
                if (vacuum)
                {
                    left.Clear();
                    right.Clear();
                }

                var retained = Air(Vector2i.Zero);
                if (prototype == "Airlock")
                    Assert.That(retained.Pressure, Is.GreaterThan(90f));
                else
                    Assert.That(retained, Is.Null);

                total = left.TotalMoles + right.TotalMoles + (retained?.TotalMoles ?? 0f);
                doors.StartOpening(door);
                doors.OnPartialOpen(door);
                if (vacuum)
                    Assert.That(Air(Vector2i.Zero), Is.Null);

                if (vacuum || adjacentDoors)
                {
                    doors.StartOpening(second);
                    doors.OnPartialOpen(second);
                }

                // No simulation tick between losing collision and sampling the pressure.
                var passage = Air(Vector2i.Zero);
                if (vacuum)
                    Assert.That(passage.Pressure, Is.Zero);
                else
                    Assert.That(passage.Pressure, Is.GreaterThan(Atmospherics.WarningLowPressure));

                if (adjacentDoors)
                    Assert.That(Air(Vector2i.Right).Pressure, Is.GreaterThan(Atmospherics.WarningLowPressure));

                var other = adjacentDoors ? Air(Vector2i.Right).TotalMoles : 0f;
                Assert.That(left.TotalMoles + right.TotalMoles + passage.TotalMoles + other, Is.EqualTo(total).Within(0.001f));
            });

            if (!vacuum && prototype != "Airlock")
            {
                await server.WaitAssertion(() =>
                {
                    Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent> gridAtmos = default;
                    if (pause)
                    {
                        gridAtmos = new(grid,
                            entities.GetComponent<GridAtmosphereComponent>(grid),
                            entities.GetComponent<GasTileOverlayComponent>(grid),
                            map.Grid.Comp,
                            entities.GetComponent<TransformComponent>(grid));

                        // Pause deterministically between the data and adjacency passes.
                        var cfg = server.ResolveDependency<IConfigurationManager>();
                        var budget = cfg.GetCVar(CCVars.AtmosMaxProcessTime);
                        try
                        {
                            atmos.InvalidateTile(grid, Vector2i.Zero);
                            cfg.SetCVar(CCVars.AtmosMaxProcessTime, 0f);
                            Assert.That(atmos.RunProcessingStage(gridAtmos, AtmosphereProcessingState.Revalidate), Is.False);
                        }
                        finally
                        {
                            cfg.SetCVar(CCVars.AtmosMaxProcessTime, budget);
                        }
                    }

                    doors.StartClosing(door);
                    Assert.That(doors.OnPartialClose(door), Is.True);
                    if (pause)
                    {
                        Assert.That(atmos.RunProcessingStage(gridAtmos, AtmosphereProcessingState.Revalidate), Is.True);
                        Assert.That(Air(Vector2i.Zero), Is.Null);
                        Assert.That(Air(Vector2i.Left).TotalMoles + Air(rightRoom).TotalMoles, Is.EqualTo(total).Within(0.001f));
                    }

                    if (adjacentDoors)
                    {
                        doors.StartClosing(second);
                        Assert.That(doors.OnPartialClose(second), Is.True);
                    }
                });
                await server.WaitRunTicks(45);
                await server.WaitAssertion(() =>
                {
                    Assert.That(Air(Vector2i.Zero), Is.Null);
                    if (adjacentDoors)
                        Assert.That(Air(Vector2i.Right), Is.Null);
                    Assert.That(Air(Vector2i.Left).TotalMoles + Air(rightRoom).TotalMoles,
                        Is.EqualTo(total).Within(0.001f));
                });
            }

            await pair.CleanReturnAsync();
        }
        // SCM-end

        [Test]
        public async Task AirlockBlockTest()
        {
            await using var pair = await PoolManager.GetServerClient();
            var server = pair.Server;

            await server.WaitIdleAsync();

            var mapManager = server.System<SharedMapSystem>();
            var entityManager = server.ResolveDependency<IEntityManager>();
            var physicsSystem = entityManager.System<SharedPhysicsSystem>();
            var xformSystem = entityManager.System<SharedTransformSystem>();

            PhysicsComponent physBody = null;
            EntityUid airlockPhysicsDummy = default;
            EntityUid airlock = default;
            DoorComponent doorComponent = null;

            var airlockPhysicsDummyStartingX = -1;

            var map = await pair.CreateTestMap();

            await server.WaitAssertion(() =>
            {
                var humanCoordinates = new MapCoordinates(new Vector2(airlockPhysicsDummyStartingX, 0), map.MapId);
                airlockPhysicsDummy = entityManager.Spawn("AirlockPhysicsDummy", humanCoordinates); // SCM

                airlock = entityManager.Spawn("AirlockDummy", new MapCoordinates(new Vector2(0, 0), map.MapId)); // SCM

                Assert.Multiple(() =>
                {
                    Assert.That(entityManager.TryGetComponent(airlockPhysicsDummy, out physBody), Is.True);
                    Assert.That(entityManager.TryGetComponent(airlock, out doorComponent), Is.True);
                });
                Assert.That(doorComponent.State, Is.EqualTo(DoorState.Closed));
            });

            await server.WaitIdleAsync();

            // Push the human towards the airlock
            await server.WaitAssertion(() => Assert.That(physBody, Is.Not.EqualTo(null)));
            await server.WaitPost(() =>
            {
                physicsSystem.SetLinearVelocity(airlockPhysicsDummy, new Vector2(0.5f, 0f), body: physBody);
            });

            for (var i = 0; i < 240; i += 10)
            {
                // Keep the airlock awake so they collide
                await server.WaitPost(() =>
                {
                    physicsSystem.WakeBody(airlock);
                });

                await server.WaitRunTicks(10);
                await server.WaitIdleAsync();
            }

            // Sanity check
            // Sloth: Okay I'm sorry but I hate having to rewrite tests for every refactor
            // If you see this yell at me in discord so I can continue to pretend this didn't happen.
            // REMINDER THAT I STILL HAVE TO FIX THIS TEST EVERY OTHER PHYSICS PR
            // _transform.GetMapCoordinates(UID HERE, xform: Assert.That(AirlockPhysicsDummy.Transform).X, Is.GreaterThan(AirlockPhysicsDummyStartingX));

            // Blocked by the airlock
            await server.WaitAssertion(() =>
            {
                Assert.That(Math.Abs(xformSystem.GetWorldPosition(airlockPhysicsDummy).X - 1), Is.GreaterThan(0.01f));
            });
            await pair.CleanReturnAsync();
        }
    }
}
