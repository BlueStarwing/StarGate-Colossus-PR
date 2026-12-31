using Content.Shared.CCVar;
// SCM-start
using Content.Shared.DoAfter;
using Content.Shared.Foldable;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
// SCM-end
using Content.Shared.Salvage;
// SCM-start
using Content.Shared.Salvage.Fulton;
using Content.Shared.Stacks;
// SCM-end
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
    public async Task FultonLinkSurvivesFailedRelinkAndStackOperations()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.EntMan;
        var foldable = server.System<FoldableSystem>();
        var stacks = server.System<SharedStackSystem>();
        EntityUid stack = default;
        await server.WaitPost(() => stack = entities.SpawnAttachedTo("Fulton", map.GridCoords));
        await server.WaitRunTicks(2);
        await server.WaitAssertion(() =>
        {
            var user = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            var beacon = entities.SpawnAttachedTo("FultonBeacon", map.GridCoords);
            var other = entities.SpawnAttachedTo("FultonBeacon", map.GridCoords);
            var single = entities.SpawnAttachedTo("Fulton1", map.GridCoords);
            var fulton = entities.GetComponent<FultonComponent>(stack);
            var before = fulton.LastModifiedTick;

            void Link(EntityUid pack, EntityUid target) =>
                entities.EventBus.RaiseLocalEvent(pack, new AfterInteractEvent(user, pack, target, map.GridCoords, true));

            foldable.SetFolded(beacon, entities.GetComponent<FoldableComponent>(beacon), false);
            Link(stack, beacon);
            Assert.That(fulton.Beacon, Is.EqualTo(beacon));
            Assert.That(fulton.LastModifiedTick, Is.Not.EqualTo(before));
            Link(stack, other);
            Assert.That(fulton.Beacon, Is.EqualTo(beacon));

            var split = stacks.Split(stack, 1, map.GridCoords);
            Assert.That(split, Is.Not.Null);
            var part = split.GetValueOrDefault();
            Assert.That(entities.GetComponent<FultonComponent>(part).Beacon, Is.EqualTo(beacon));
            Assert.That(stacks.TryAdd(part, single), Is.False);
            Assert.That(stacks.TryAdd(single, part), Is.False);

            foldable.SetFolded(other, entities.GetComponent<FoldableComponent>(other), false);
            Link(single, other);
            Assert.That(stacks.TryAdd(part, single), Is.False);
            Assert.That(entities.GetComponent<FultonComponent>(single).Beacon, Is.EqualTo(other));
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(user, part), Is.True);
            Assert.That(server.System<SharedInteractionSystem>().InteractUsing(user, part, single, map.GridCoords), Is.True);
            Assert.That(entities.GetComponent<DoAfterComponent>(user).DoAfters, Is.Empty);

            Assert.That(stacks.TryAdd(part, stack), Is.True);
            Assert.That(entities.GetComponent<StackComponent>(stack).Count, Is.EqualTo(10));
            Assert.That(fulton.Beacon, Is.EqualTo(beacon));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DeletingBeaconDuringApplicationDoesNotConsumeFulton()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.EntMan;
        EntityUid stack = default, target = default;
        await server.WaitAssertion(() =>
        {
            var user = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            var beacon = entities.SpawnAttachedTo("FultonBeacon", map.GridCoords);
            stack = entities.SpawnAttachedTo("Fulton1", map.GridCoords);
            target = entities.SpawnAttachedTo("Crowbar", map.GridCoords);
            server.System<FoldableSystem>().SetFolded(beacon, entities.GetComponent<FoldableComponent>(beacon), false);
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(user, stack), Is.True);
            var interaction = server.System<SharedInteractionSystem>();
            Assert.That(interaction.InteractUsing(user, stack, beacon, map.GridCoords), Is.True);
            Assert.That(interaction.InteractUsing(user, stack, target, map.GridCoords), Is.True);
            Assert.That(entities.GetComponent<DoAfterComponent>(user).DoAfters, Is.Not.Empty);
            entities.DeleteEntity(beacon);
        });

        await server.WaitRunTicks(server.Timing.TickRate * 4);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<StackComponent>(stack).Count, Is.EqualTo(1));
            Assert.That(entities.HasComponent<FultonedComponent>(target), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DeletingBeaconOnlyUnlinksItsFultons()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var entities = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var beacon = entities.SpawnAttachedTo("FultonBeacon", map.GridCoords);
            var other = entities.SpawnAttachedTo("FultonBeacon", map.GridCoords);
            var first = entities.GetComponent<FultonComponent>(entities.SpawnAttachedTo("Fulton", map.GridCoords));
            var second = entities.GetComponent<FultonComponent>(entities.SpawnAttachedTo("Fulton", map.GridCoords));
            first.Beacon = beacon;
            second.Beacon = other;

            entities.DeleteEntity(beacon);
            Assert.That(first.Beacon, Is.Null);
            Assert.That(second.Beacon, Is.EqualTo(other));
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
