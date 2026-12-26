// SCM-start
using System.Numerics;
using Content.Server.GameTicking;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Server.Station.Systems;
using Content.Shared.Station;
using Content.Shared.Mind;
using Content.Server.Salvage;
using Content.Server.Salvage.Expeditions;
using Content.Shared.Salvage.Expeditions;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Systems;
using Content.Shared.Timing;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
// SCM-end
using Content.Shared.CCVar;
using Content.Shared.Salvage;
using Robust.Shared.Configuration;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests;

[TestFixture]
public sealed class SalvageTest
{
    // SCM-start
    [Test]
    public async Task EarlyFinishReturnsCrewDuringHeavyDriveCooldown()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { DummyTicker = false });
        var server = pair.Server;
        var entities = server.EntMan;
        var missionMap = await pair.CreateTestMap();
        var ship = EntityUid.Invalid;
        var passenger = EntityUid.Invalid;
        var console = EntityUid.Invalid;
        var station = EntityUid.Invalid;
        var home = EntityUid.Invalid;
        var shuttle = server.System<ShuttleSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        await server.WaitAssertion(() =>
        {
            var destination = server.System<GameTicker>().DefaultMap;
            home = server.System<SharedMapSystem>().GetMapOrInvalid(destination);
            Assert.That(home.IsValid() && home != missionMap.MapUid);
            entities.DeleteEntity(missionMap.Grid);
            var loader = server.System<MapLoaderSystem>();
            Assert.That(loader.TryLoadGrid(destination, new ResPath("/Maps/_NF/Shuttles/Scrap/nugget.yml"),
                out var grid, offset: new Vector2(500, 500)));
            ship = grid!.Value.Owner;
            var config = new StationConfig { StationPrototype = "RecordsFrontierOutpost", StationComponentOverrides = new() };
            station = server.System<StationSystem>().InitializeNewStation(config, [ship]);
            var data = entities.EnsureComponent<SalvageExpeditionDataComponent>(station);
            data.ActiveMission = 1;
            var mission = entities.EnsureComponent<SalvageExpeditionComponent>(missionMap.MapUid);
            mission.Station = station;
            mission.MissionParams = new SalvageMissionParams { Index = 1, MissionType = SalvageMissionType.Destruction };
            mission.EndTime = timing.CurTime + TimeSpan.FromMinutes(10);
            console = entities.SpawnEntity("ComputerSalvageExpedition", new EntityCoordinates(ship, 4.5f, 0.5f));
            passenger = entities.SpawnEntity("MobHuman", new EntityCoordinates(ship, 4.5f, 0.5f));
            var minds = server.System<SharedMindSystem>();
            minds.TransferTo(minds.CreateMind(null), passenger);
            var core = entities.SpawnEntity("MachineHeavyFTLDriveCore", new EntityCoordinates(ship, 5.5f, -3.5f));
            Assert.That(shuttle.TryGetFTLDrive(ship, out var selected, out _));
            Assert.That(selected, Is.EqualTo(core));
            shuttle.FTLToCoordinates(ship, entities.GetComponent<ShuttleComponent>(ship),
                new EntityCoordinates(missionMap.MapUid, new Vector2(500, 500)), Angle.Zero, 1f, 7f);
        });

        await server.WaitRunTicks(30 * 9);
        await server.WaitAssertion(() =>
        {
            var mission = entities.GetComponent<SalvageExpeditionComponent>(missionMap.MapUid);
            Assert.That(mission.ArrivedShuttle, Is.EqualTo(ship));
            var drive = entities.GetComponent<FTLComponent>(ship);
            Assert.That(drive.State, Is.EqualTo(FTLState.Cooldown));
            Assert.That(drive.StateTime.End - timing.CurTime, Is.GreaterThan(TimeSpan.FromSeconds(20)));
            Assert.That(entities.GetComponent<SalvageExpeditionDataComponent>(station).CanFinish);
            entities.EventBus.RaiseLocalEvent(console,
                (object) new FinishSalvageMessage { Actor = passenger, UiKey = SalvageConsoleUiKey.Expedition });
            Assert.That(mission.Stage, Is.EqualTo(ExpeditionStage.FinalCountdown));
            Assert.That(mission.EndTime - timing.CurTime, Is.EqualTo(TimeSpan.FromSeconds(20)));
        });

        await server.WaitRunTicks(30 * 72);
        await server.WaitAssertion(() =>
        {
            var position = entities.GetComponent<TransformComponent>(passenger);
            Assert.That(position.GridUid, Is.EqualTo(ship));
            Assert.That(position.MapUid, Is.EqualTo(home));
            Assert.That(entities.EntityExists(missionMap.MapUid), Is.False);
            Assert.That(entities.GetComponent<FTLComponent>(ship).State, Is.EqualTo(FTLState.Cooldown));
            Assert.That(entities.GetComponent<SalvageExpeditionDataComponent>(station).ActiveMission, Is.Zero);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(false, false, false)]
    [TestCase(true, false, false)]
    [TestCase(true, true, false)]
    [TestCase(true, false, true)]
    public async Task ExpiringExpeditionWaitsForShuttleInCooldown(bool docked, bool secondBelongsToStation, bool hasPlayer)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var from = await pair.CreateTestMap();
        var to = await pair.CreateTestMap();
        var entities = server.EntMan;
        var path = new ResPath("/Maps/_NF/Shuttles/Scrap/nugget.yml");
        var ship = EntityUid.Invalid;
        var passenger = EntityUid.Invalid;
        var second = EntityUid.Invalid;
        var secondPassenger = EntityUid.Invalid;
        var docking = server.System<DockingSystem>();
        var returnSecond = secondBelongsToStation || hasPlayer;
        await server.WaitAssertion(() =>
        {
            entities.DeleteEntity(from.Grid);
            var loader = server.System<MapLoaderSystem>();
            Assert.That(loader.TryLoadGrid(from.MapId, path, out var grid));
            ship = grid!.Value.Owner;
            // The grid origin is in space. Stand on the pilot seat tile.
            passenger = entities.SpawnEntity("MobHuman", new EntityCoordinates(ship, 4.5f, 0.5f));
            Assert.That(entities.GetComponent<TransformComponent>(passenger).GridUid, Is.EqualTo(ship));
            Assert.That(loader.TryLoadGrid(from.MapId, path, out var other, offset: new Vector2(100, 0)));
            second = other!.Value.Owner;
            if (docked)
            {
                var config = docking.GetDockingConfig(second, ship);
                Assert.That(config, Is.Not.Null);
                server.System<ShuttleSystem>().FTLDock((second, entities.GetComponent<TransformComponent>(second)), config!);
                var consoles = server.System<ShuttleConsoleSystem>();
                consoles.SetFTLLock(ship, true);
                consoles.SetFTLLock(second, true);
            }

            if (returnSecond)
                secondPassenger = entities.SpawnEntity("MobHuman", new EntityCoordinates(second, 4.5f, 0.5f));
            if (hasPlayer)
            {
                var minds = server.System<SharedMindSystem>();
                minds.TransferTo(minds.CreateMind(null), secondPassenger);
            }
        });

        await server.WaitRunTicks(5);
        await server.WaitAssertion(() =>
        {
            Assert.That(docking.AreGridsDocked(ship, second), Is.EqualTo(docked));
            var stationConfig = new StationConfig { StationPrototype = "RecordsFrontierOutpost", StationComponentOverrides = new() };
            var station = server.System<StationSystem>().InitializeNewStation(stationConfig,
                secondBelongsToStation ? [ship, second] : [ship]);
            var now = server.ResolveDependency<IGameTiming>().CurTime;
            var cooldown = entities.EnsureComponent<FTLComponent>(ship);
            cooldown.State = FTLState.Cooldown;
            cooldown.StateTime = StartEndTime.FromStartDuration(now, 60f);
            var mission = entities.EnsureComponent<SalvageExpeditionComponent>(from.MapUid);
            mission.Station = station;
            mission.Stage = ExpeditionStage.FinalCountdown;
            mission.EndTime = now;

            var salvage = server.System<SalvageSystem>();
            salvage.UpdateExpeditionReturn(from.MapUid, mission, to.MapId);
            Assert.That(entities.HasComponent<FTLComponent>(second), Is.EqualTo(returnSecond));
            Assert.That(docking.AreGridsDocked(ship, second), Is.False);
            var jump = entities.GetComponent<FTLComponent>(ship);
            if (returnSecond)
            {
                var otherJump = entities.GetComponent<FTLComponent>(second);
                Assert.That(otherJump.State, Is.EqualTo(FTLState.Starting));
                Assert.That(otherJump.TargetCoordinates.EntityId, Is.EqualTo(to.MapUid));
                Assert.That(Vector2.Distance(otherJump.TargetCoordinates.Position, jump.TargetCoordinates.Position),
                    Is.GreaterThanOrEqualTo(200f));
                otherJump.TravelTime = 2f;
            }
            Assert.That(jump.State, Is.EqualTo(FTLState.Starting));
            Assert.That(jump.StartupTime, Is.Zero);
            Assert.That(jump.TargetCoordinates.EntityId, Is.EqualTo(to.MapUid));
            Assert.That(entities.EntityExists(from.MapUid));
            Assert.That(entities.HasComponent<SalvageExpeditionComponent>(from.MapUid));

            // The common case waits for the departure event without polling the destination.
            salvage.UpdateExpeditionReturn(from.MapUid, mission, to.MapId);
            Assert.That(mission.ReturnAttempts, Is.EqualTo(1));

            // A second pass must preserve the ongoing jump, even past the deadline.
            mission.NextReturnAttempt = now;
            salvage.UpdateExpeditionReturn(from.MapUid, mission, to.MapId);
            Assert.That(entities.GetComponent<FTLComponent>(ship), Is.SameAs(jump));
            Assert.That(mission.ReturnAttempts, Is.EqualTo(1));
            Assert.That(jump.TravelTime, Is.EqualTo(50f));
            jump.TravelTime = 2f; // shorten only the transit in the test
        });

        await server.WaitRunTicks(30 * 15);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.EntityExists(from.MapUid), Is.False);
            var position = entities.GetComponent<TransformComponent>(passenger);
            Assert.That(position.GridUid, Is.EqualTo(ship));
            Assert.That(position.MapUid, Is.EqualTo(to.MapUid));
            Assert.That(entities.EntityExists(second), Is.EqualTo(returnSecond));
            if (returnSecond)
            {
                var otherPosition = entities.GetComponent<TransformComponent>(secondPassenger);
                Assert.That(otherPosition.GridUid, Is.EqualTo(second));
                Assert.That(otherPosition.MapUid, Is.EqualTo(to.MapUid));
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ExpeditionCancelledStartupRetainsInstantReturnOnLastAttempt()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var from = await pair.CreateTestMap();
        var to = await pair.CreateTestMap();
        var ship = EntityUid.Invalid;
        await server.WaitAssertion(() =>
        {
            entities.DeleteEntity(from.Grid);
            var loader = server.System<MapLoaderSystem>();
            Assert.That(loader.TryLoadGrid(from.MapId, new ResPath("/Maps/_NF/Shuttles/Scrap/nugget.yml"), out var grid));
            ship = grid!.Value.Owner;
            entities.SpawnEntity("MachineFTLDrive600Cicads", new EntityCoordinates(ship, 4.5f, 0.5f));
            var mission = entities.EnsureComponent<SalvageExpeditionComponent>(from.MapUid);
            mission.ArrivedShuttle = ship;
            mission.Stage = ExpeditionStage.FinalCountdown;
            mission.EndTime = server.ResolveDependency<IGameTiming>().CurTime;
            server.System<ShuttleSystem>().FTLToCoordinates(ship, entities.GetComponent<ShuttleComponent>(ship),
                new EntityCoordinates(to.MapUid, new Vector2(500, 500)), Angle.Zero, 60f);
        });

        // Exercise the real update loop beyond the entire retry window while the jump is starting.
        await server.WaitRunTicks(150);
        await server.WaitAssertion(() =>
        {
            var mission = entities.GetComponent<SalvageExpeditionComponent>(from.MapUid);
            Assert.That(server.System<ShuttleSystem>().TryGetFTLDrive(ship, out _, out var drive));
            Assert.That(drive!.SkipHyperspace, Is.True);
            Assert.That(mission.ReturnAttempts, Is.Zero);
            Assert.That(entities.GetComponent<FTLComponent>(ship).State, Is.EqualTo(FTLState.Starting));
            entities.RemoveComponent<FTLComponent>(ship);
            Assert.That(mission.NextReturnAttempt, Is.EqualTo(TimeSpan.Zero));

            var salvage = server.System<SalvageSystem>();
            salvage.UpdateExpeditionReturn(from.MapUid, mission, from.MapId);
            Assert.That(mission.ReturnAttempts, Is.EqualTo(1));
            mission.NextReturnAttempt = TimeSpan.Zero;
            salvage.UpdateExpeditionReturn(from.MapUid, mission, from.MapId);
            mission.NextReturnAttempt = TimeSpan.Zero;
            salvage.UpdateExpeditionReturn(from.MapUid, mission, to.MapId);
            Assert.That(mission.ReturnAttempts, Is.EqualTo(3));
            Assert.That(entities.GetComponent<FTLComponent>(ship).State, Is.EqualTo(FTLState.Starting));
        });

        await server.WaitRunTicks(90);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<TransformComponent>(ship).MapUid, Is.EqualTo(to.MapUid));
            Assert.That(entities.EntityExists(from.MapUid), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ExpeditionReturnStopsWhenDestinationIsUnavailable()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var salvage = server.System<SalvageSystem>();
            var mission = entities.EnsureComponent<SalvageExpeditionComponent>(map.MapUid);
            mission.ArrivedShuttle = map.Grid;
            mission.Stage = ExpeditionStage.FinalCountdown;
            mission.EndTime = server.ResolveDependency<IGameTiming>().CurTime;
            Assert.That(entities.HasComponent<ShuttleComponent>(map.Grid));

            // A destination pointing back to this same map must never start a jump.
            for (var i = 1; i <= 3; i++)
            {
                mission.NextReturnAttempt = TimeSpan.Zero;
                salvage.UpdateExpeditionReturn(map.MapUid, mission, map.MapId);
                Assert.That(mission.ReturnAttempts, Is.EqualTo(i));
                Assert.That(mission.NextReturnAttempt, Is.GreaterThan(mission.EndTime));
            }

            Assert.That(mission.NextReturnAttempt, Is.EqualTo(TimeSpan.MaxValue));
            Assert.That(entities.HasComponent<FTLComponent>(map.Grid), Is.False);
        });

        await server.WaitRunTicks(150);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<SalvageExpeditionComponent>(map.MapUid).ReturnAttempts, Is.EqualTo(3));
            Assert.That(entities.EntityExists(map.Grid));
            Assert.That(entities.HasComponent<FTLComponent>(map.Grid), Is.False);
        });
        await pair.CleanReturnAsync();
    }
    // SCM-end

    /// <summary>
    /// Asserts that all salvage maps have been saved as grids and are loadable.
    /// </summary>
    [Test]
    [Ignore("Not currently used by Frontier.")] // Frontier
    public async Task AllSalvageMapsLoadableTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        var entManager = server.ResolveDependency<IEntityManager>();
        var mapLoader = entManager.System<MapLoaderSystem>();
        var prototypeManager = server.ResolveDependency<IPrototypeManager>();
        var cfg = server.ResolveDependency<IConfigurationManager>();
        var mapSystem = entManager.System<SharedMapSystem>();
        Assert.That(cfg.GetCVar(CCVars.GridFill), Is.False);

        await server.WaitPost(() =>
        {
            foreach (var salvage in prototypeManager.EnumeratePrototypes<SalvageMapPrototype>())
            {
                mapSystem.CreateMap(out var mapId);
                try
                {
                    Assert.That(mapLoader.TryLoadGrid(mapId, salvage.MapPath, out var grid));
                }
                catch (Exception ex)
                {
                    throw new Exception($"Failed to load salvage map {salvage.ID}, was it saved as a map instead of a grid?", ex);
                }

                try
                {
                    mapSystem.DeleteMap(mapId);
                }
                catch (Exception ex)
                {
                    throw new Exception($"Failed to delete salvage map {salvage.ID}", ex);
                }
            }
        });
        await server.WaitRunTicks(1);

        await pair.CleanReturnAsync();
    }
}
