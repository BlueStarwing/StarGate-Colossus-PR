using System.Collections.Generic;
using Robust.Shared.Maths;
using Content.Server.Fluids.EntitySystems;
using Content.Server.Storage.Components; // SCM
using Content.Shared.Damage; // SCM
using Content.Shared.Damage.Systems; // SCM
using Content.Shared.Chemistry.Components;
using Content.Shared.Coordinates;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests.Fluids
{
    [TestFixture]
    [TestOf(typeof(PuddleComponent))]
    public sealed class PuddleTest
    {
        // SCM-start
        [TestCase(30, "CrystalMonolithicBlue")]
        [TestCase(49, "CrystalMonolithicBlue")]
        [TestCase(50, "CrystalMonolithicBlueMedium")]
        public async Task AzurimGrowsOncePerPuddle(int amount, string expected)
        {
            await using var pair = await PoolManager.GetServerClient();
            var server = pair.Server;
            var map = await pair.CreateTestMap();
            var em = server.EntMan;
            var puddles = server.System<PuddleSystem>();
            EntityUid puddle = default;

            List<EntityUid> Crystals()
            {
                var result = new List<EntityUid>();
                foreach (var uid in server.System<SharedMapSystem>().GetAnchoredEntities(map.Grid, map.Grid.Comp, map.Tile.GridIndices))
                {
                    if (em.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID is
                        "CrystalMonolithicBlue" or "CrystalMonolithicBlueMedium" or "CrystalMonolithicBlueBig")
                        result.Add(uid);
                }

                return result;
            }

            await server.WaitAssertion(() =>
            {
                Assert.That(puddles.TrySpillAt(map.Tile, new Solution("SCMAzurim", 29), out puddle));
                Assert.That(puddles.TryAddSolution(puddle, new Solution("Water", 8)));
                Assert.That(puddles.GetOverflowSolution(puddle).Volume, Is.EqualTo(FixedPoint2.Zero));
            });
            await pair.RunTicksSync(server.Timing.TickRate * 2);
            await server.WaitAssertion(() =>
            {
                Assert.That(puddles.TryAddSolution(puddle, new Solution("SCMAzurim", amount - 29)));
                var overflow = puddles.GetOverflowSolution(puddle);
                Assert.That(overflow.GetTotalPrototypeQuantity("SCMAzurim"), Is.EqualTo(FixedPoint2.Zero));
                Assert.That(puddles.CurrentVolume(puddle), Is.LessThanOrEqualTo(FixedPoint2.New(50)));
            });
            await pair.RunTicksSync(server.Timing.TickRate * 29);
            await server.WaitAssertion(() => Assert.That(Crystals(), Is.Empty));
            await pair.RunTicksSync(server.Timing.TickRate * 2);
            await server.WaitAssertion(() =>
            {
                var crystals = Crystals();
                Assert.That(crystals, Has.Count.EqualTo(1));
                var crystal = crystals[0];
                Assert.That(em.GetComponent<MetaDataComponent>(crystal).EntityPrototype?.ID, Is.EqualTo(expected));
                Assert.That(em.GetComponent<TransformComponent>(crystal).Anchored, Is.True);
                server.System<DamageableSystem>().TryChangeDamage(crystal,
                    new DamageSpecifier { DamageDict = { ["Blunt"] = 100 } }, ignoreResistances: true);
            });
            await pair.RunTicksSync(2);
            await server.WaitAssertion(() =>
            {
                Assert.That(Crystals(), Is.Empty);
                var fragments = 0;
                var query = em.EntityQueryEnumerator<SpawnItemsOnUseComponent>();
                while (query.MoveNext(out var uid, out var fragment))
                {
                    if (em.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID != "LootBlueCrystal")
                        continue;

                    fragments++;
                    Assert.That(fragment.Items, Has.Count.EqualTo(1));
                    Assert.That(fragment.Items[0].PrototypeId?.Id, Is.EqualTo("CrystalBlueLittle"));
                }

                Assert.That(fragments, Is.InRange(1, amount < 50 ? 1 : 2));
                Assert.That(puddles.TrySpillAt(map.Tile, new Solution("SCMAzurim", 1), out var same));
                Assert.That(same, Is.EqualTo(puddle));
            });
            await pair.RunTicksSync(server.Timing.TickRate * 31);
            await server.WaitAssertion(() => Assert.That(Crystals(), Is.Empty));
            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task AzurimLeavesOneTraceWithoutConsumingTheSpill()
        {
            await using var pair = await PoolManager.GetServerClient();
            var server = pair.Server;
            var map = await pair.CreateTestMap();
            await server.WaitAssertion(() =>
            {
                var puddles = server.System<PuddleSystem>();
                var maps = server.System<SharedMapSystem>();
                int CountTraces()
                {
                    var count = 0;
                    foreach (var uid in maps.GetAnchoredEntities(map.Grid, map.Grid.Comp, map.Tile.GridIndices))
                    {
                        if (server.EntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == "SCMAzurimTrace")
                            count++;
                    }
                    return count;
                }

                Assert.That(puddles.TrySpillAt(map.Tile, new Solution("Blood", 1), out var puddle), Is.True);
                Assert.That(CountTraces(), Is.Zero);
                foreach (var amount in new[] { 0.5f, 5f })
                {
                    var before = puddles.CurrentVolume(puddle);
                    var spill = new Solution("SCMAzurim", FixedPoint2.New(amount));
                    Assert.That(puddles.TrySpillAt(map.Tile, spill, out var current), Is.True);
                    Assert.That(puddles.CurrentVolume(current), Is.EqualTo(before + FixedPoint2.New(amount)));
                    Assert.That(CountTraces(), Is.EqualTo(1));
                }
            });
            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task SpaceCleanerRemovesDryAzurimTraceOnly()
        {
            await using var pair = await PoolManager.GetServerClient();
            var server = pair.Server;
            var map = await pair.CreateTestMap();
            var puddles = server.System<PuddleSystem>();
            var entities = server.EntMan;
            EntityUid trace = default;
            EntityUid shadowstone = default;

            await server.WaitAssertion(() =>
            {
                shadowstone = entities.SpawnAttachedTo("ShadowBasaltRandom", map.GridCoords);
                Assert.That(puddles.TrySpillAt(map.Tile, new Solution("SCMAzurim", 5), out var puddle), Is.True);
                entities.DeleteEntity(puddle);
                var maps = server.System<SharedMapSystem>();
                foreach (var entity in maps.GetAnchoredEntities(map.Grid, map.Grid.Comp, map.Tile.GridIndices))
                {
                    if (entities.GetComponent<MetaDataComponent>(entity).EntityPrototype?.ID == "SCMAzurimTrace")
                        trace = entity;
                }

                Assert.That(entities.EntityExists(trace), Is.True);
                puddles.DoTileReactions(map.Tile, new Solution("Water", 1));
            });

            await pair.RunTicksSync(1);
            await server.WaitAssertion(() =>
            {
                Assert.That(entities.EntityExists(trace), Is.True);
                Assert.That(puddles.TryGetPuddle(map.Tile, out _), Is.False);
                puddles.DoTileReactions(map.Tile, new Solution("SpaceCleaner", FixedPoint2.New(0.25f)));
            });

            await pair.RunTicksSync(1);
            await server.WaitAssertion(() =>
            {
                Assert.That(entities.EntityExists(trace), Is.False);
                Assert.That(entities.EntityExists(shadowstone), Is.True);
            });
            await pair.CleanReturnAsync();
        }
        // SCM-end

        [Test]
        public async Task TilePuddleTest()
        {
            await using var pair = await PoolManager.GetServerClient();
            var server = pair.Server;

            var testMap = await pair.CreateTestMap();

            var spillSystem = server.System<PuddleSystem>();

            await server.WaitAssertion(() =>
            {
                var solution = new Solution("Water", FixedPoint2.New(20));
                var tile = testMap.Tile;
                var gridUid = tile.GridUid;
                var (x, y) = tile.GridIndices;
                var coordinates = new EntityCoordinates(gridUid, x, y);

                Assert.That(spillSystem.TrySpillAt(coordinates, solution, out _), Is.True);
            });
            await pair.RunTicksSync(5);

            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task SpaceNoPuddleTest()
        {
            await using var pair = await PoolManager.GetServerClient();
            var server = pair.Server;

            var testMap = await pair.CreateTestMap();
            var grid = testMap.Grid;

            var entitySystemManager = server.ResolveDependency<IEntitySystemManager>();
            var spillSystem = server.System<PuddleSystem>();
            var mapSystem = server.System<SharedMapSystem>();

            // Remove all tiles
            await server.WaitPost(() =>
            {
                var tiles = new List<(Vector2i GridIndices, Tile Tile)>();
                foreach (var tile in mapSystem.GetAllTiles(grid.Owner, grid.Comp))
                {
                    tiles.Add((tile.GridIndices, Tile.Empty));
                }

                mapSystem.SetTiles(grid, tiles);
            });

            await pair.RunTicksSync(5);

            await server.WaitAssertion(() =>
            {
                var coordinates = grid.Owner.ToCoordinates();
                var solution = new Solution("Water", FixedPoint2.New(20));

                Assert.That(spillSystem.TrySpillAt(coordinates, solution, out _), Is.False);
            });

            await pair.CleanReturnAsync();
        }
    }
}
