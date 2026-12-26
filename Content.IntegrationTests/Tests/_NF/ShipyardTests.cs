using System.Linq;
// SCM-start
using Content.Shared.Power;
using Content.Server.Atmos.Components;
using Content.Shared.Doors.Components;
using Content.Shared._Mono.Economy;
using Content.Server._NF.SectorServices;
using Content.Server.Shuttles.Components;
using Content.Server.Station.Systems;
using Content.Shared._SCM.Shipyard;
using Content.Shared._Mono.Ships.Components;
using Content.Shared._NF.Bank.Components;
using Content.Shared._NF.Shipyard;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared._NF.Shipyard.Events;
using Content.Shared.Station;
using Robust.Shared.Containers;
// SCM-end
using Content.Server.Cargo.Systems;
using Content.Shared._NF.Shipyard.Prototypes;
using Robust.Server.GameObjects;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._NF;

[TestFixture]
public sealed class ShipyardTest
{
    // SCM-start
    [TestCase(false)]
    [TestCase(true)]
    public async Task DeniedPurchaseSkipsLoadAndReleasesDockForRetry(bool cash)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        var coords = new EntityCoordinates(map.Grid, 0.5f, 1.5f);
        var console = EntityUid.Invalid;
        var player = EntityUid.Invalid;
        var card = EntityUid.Invalid;
        var port = EntityUid.Invalid;

        void Buy(string vessel) => entities.EventBus.RaiseLocalEvent(console,
            (object) new ShipyardConsolePurchaseMessage(vessel) { Actor = player, UiKey = ShipyardConsoleUiKey.Shipyard });

        EntityUid AddCash()
        {
            Assert.That(server.System<SharedCreditReceiverSystem>().TryGetCashSlot(console, out var slot));
            var money = entities.SpawnEntity("SpaceCash10000", coords);
            Assert.That(server.System<SharedContainerSystem>().Insert(money, slot!.ContainerSlot!));
            return money;
        }

        await server.WaitAssertion(() =>
        {
            var stations = server.System<StationSystem>();
            var config = new StationConfig { StationPrototype = "RecordsFrontierOutpost", StationComponentOverrides = new() };
            var station = stations.InitializeNewStation(config, [map.Grid]);
            entities.EnsureComponent<StationSectorServiceHostComponent>(station);
            server.System<SharedMapSystem>().SetTile(map.Grid, map.Grid.Comp, coords, map.Tile.Tile);
            port = entities.SpawnEntity("AirlockShuttle", new EntityCoordinates(map.Grid, 0.5f, 0.5f));
            // The test grid has no power network. Exercise both an opening and a closed port.
            var power = new PowerChangedEvent(cash, cash ? 100f : 0f);
            entities.EventBus.RaiseLocalEvent(port, ref power);
            Assert.That(entities.GetComponent<AirlockComponent>(port).Powered, Is.EqualTo(cash));
            var dock = entities.GetComponent<DockingComponent>(port);
            console = entities.SpawnEntity("ComputerShipyard", coords);
            player = entities.SpawnEntity(null, coords);
            entities.EnsureComponent<BankAccountComponent>(player);
            card = entities.SpawnEntity(cash ? "MercenaryIDCard" : "ShipVoucherVGMars", coords);
            entities.EnsureComponent<ShipyardListingComponent>(console).Shuttles.AddRange(["VGMars", "Rac-Man"]);
            var containers = server.System<SharedContainerSystem>();
            Assert.That(containers.Insert(card, containers.GetContainer(console, ShipyardConsoleComponent.TargetIdCardSlotId)));

            var money = EntityUid.Invalid;
            ShipyardVoucherComponent voucher = null;
            if (cash)
            {
                money = AddCash();
            }
            else
            {
                voucher = entities.GetComponent<ShipyardVoucherComponent>(card);
                voucher.ConsoleType = ShipyardConsoleUiKey.Shipyard;
                voucher.RedemptionsLeft = 1;
                voucher.Vessels.Add("Rac-Man");
                Assert.That(server.System<VesselTierSystem>().TryGetTierLimit("VGMars", out var tier));
                for (var i = 0; i < tier.Limit; i++)
                {
                    var active = entities.SpawnEntity(null, coords);
                    entities.EnsureComponent<VesselComponent>(active).VesselId = "VGMars";
                }
            }

            var loads = 0;
            void OnSpawn(Entity<MetaDataComponent> ent)
            {
                if (!entities.HasComponent<MapGridComponent>(ent.Owner))
                    return;

                loads++;
                // Payment becomes unavailable after the initial check, while the grid loads.
                if (voucher != null)
                    voucher.RedemptionsLeft = 0;
                else
                    entities.DeleteEntity(money);
            }

            entities.EntityInitialized += OnSpawn;
            try
            {
                if (voucher != null)
                {
                    Buy("VGMars");
                    Assert.That(loads, Is.Zero);
                    Assert.That(voucher.RedemptionsLeft, Is.EqualTo(1));
                }

                Buy("Rac-Man");
                Assert.That(loads, Is.EqualTo(1));
                Assert.That(dock.DockedWith, Is.Null);
                Assert.That(dock.DockJointId, Is.Null);
                var door = entities.GetComponent<DoorComponent>(port);
                Assert.That(door.State, Is.EqualTo(cash ? DoorState.Closing : DoorState.Closed));
                Assert.That(door.ChangeAirtight, Is.True);
                Assert.That(entities.HasComponent<ShuttleDeedComponent>(card), Is.False);
                if (voucher != null)
                    Assert.That(voucher.NextBuyAt, Is.EqualTo(TimeSpan.Zero));
            }
            finally
            {
                entities.EntityInitialized -= OnSpawn;
            }
        });

        await server.WaitRunTicks(60);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<DoorComponent>(port).State, Is.EqualTo(DoorState.Closed));
            Assert.That(entities.GetComponent<AirtightComponent>(port).AirBlocked, Is.True);
            if (cash)
                AddCash();
            else
                entities.GetComponent<ShipyardVoucherComponent>(card).RedemptionsLeft = 1;
            Buy("Rac-Man");
            Assert.That(entities.GetComponent<DockingComponent>(port).DockedWith, Is.Not.Null);
            Assert.That(entities.HasComponent<ShuttleDeedComponent>(card));
            if (!cash)
                Assert.That(entities.GetComponent<ShipyardVoucherComponent>(card).RedemptionsLeft, Is.Zero);
        });
        await pair.CleanReturnAsync();
    }
    // SCM-end

    [Test]
    public async Task CheckAllShuttleGrids()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        var entManager = server.ResolveDependency<IEntityManager>();
        var protoManager = server.ResolveDependency<IPrototypeManager>();
        var mapLoader = entManager.System<MapLoaderSystem>();
        var map = entManager.System<MapSystem>();

        await server.WaitPost(() =>
        {
            Assert.Multiple(() =>
            {
                foreach (var vessel in protoManager.EnumeratePrototypes<VesselPrototype>())
                {
                    map.CreateMap(out var mapId);

                    try
                    {
                        Assert.That(mapLoader.TryLoadGrid(mapId, vessel.ShuttlePath, out var shuttle));
                        Assert.That(shuttle.HasValue, Is.True);
                        Assert.That(entManager.HasComponent<MapGridComponent>(shuttle.Value), Is.True);
                    }
                    catch (Exception ex)
                    {
                        throw new Exception($"Failed to load shuttle {vessel.ShuttlePath}", ex);
                    }

                    try
                    {
                        map.DeleteMap(mapId);
                    }
                    catch (Exception ex)
                    {
                        throw new Exception($"Failed to delete map {vessel.ShuttlePath}", ex);
                    }
                }
            });
        });
        await server.WaitRunTicks(1);
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task NoShipyardShipArbitrage()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        var entManager = server.ResolveDependency<IEntityManager>();
        var mapLoader = server.ResolveDependency<IEntitySystemManager>().GetEntitySystem<MapLoaderSystem>();
        var map = entManager.System<MapSystem>();
        var protoManager = server.ResolveDependency<IPrototypeManager>();
        var pricing = server.ResolveDependency<IEntitySystemManager>().GetEntitySystem<PricingSystem>();

        await server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                foreach (var vessel in protoManager.EnumeratePrototypes<VesselPrototype>())
                {
                    map.CreateMap(out var mapId);
                    double appraisePrice = 0;

                    Assert.That(mapLoader.TryLoadGrid(mapId, vessel.ShuttlePath, out var shuttle));
                    Assert.That(entManager.HasComponent<MapGridComponent>(shuttle.Value), Is.True);

                    pricing.AppraiseGrid(shuttle.Value, null, (uid, price) =>
                    {
                        appraisePrice += price;
                    });

                    var idealMinPrice = appraisePrice * vessel.MinPriceMarkup;

                    Assert.That(vessel.Price, Is.AtLeast(idealMinPrice),
                        $"Arbitrage possible on {vessel.ID}. Minimal price should be {idealMinPrice}, {(vessel.MinPriceMarkup - 1.0f) * 100}% over the appraise price ({appraisePrice}).");
                    
                    map.DeleteMap(mapId);
                }
            });
        });

        await pair.CleanReturnAsync();
    }
}
