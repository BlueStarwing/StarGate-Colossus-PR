#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server.Storage.Components;
using Content.Shared.Item;
// SCM-start
using Content.Shared._Goobstation.ChronoLegionnaire.Components;
using Robust.Shared.Containers;
// SCM-end
using Content.Shared.Prototypes;
using Content.Shared.Stacks;
using Content.Shared.Storage;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.EntitySerialization.Systems; // SCM
using Robust.Shared.GameObjects;
using Robust.Shared.Map; // SCM
using Robust.Shared.Maths; // SCM
using Robust.Shared.Utility; // SCM
using Robust.Shared.Prototypes;
using Robust.Shared.IoC;

namespace Content.IntegrationTests.Tests
{
    [TestFixture]
    public sealed class StorageTest
    {
        /// <summary>
        /// Can an item store more than itself weighs.
        /// In an ideal world this test wouldn't need to exist because sizes would be recursive.
        /// </summary>
        [Test]
        public async Task StorageSizeArbitrageTest()
        {
            await using var pair = await PoolManager.GetServerClient();
            var server = pair.Server;

            var protoManager = server.ResolveDependency<IPrototypeManager>();
            var entMan = server.ResolveDependency<IEntityManager>();
            var compFact = server.ResolveDependency<IComponentFactory>();

            var itemSys = entMan.System<SharedItemSystem>();

            await server.WaitAssertion(() =>
            {
                foreach (var proto in protoManager.EnumeratePrototypes<EntityPrototype>())
                {
                    if (!proto.TryComp<StorageComponent>(out var storage, compFact) ||
                        storage.Whitelist != null ||
                        storage.MaxItemSize == null ||
                        !proto.TryComp<ItemComponent>(out var item, compFact))
                        continue;

                    Assert.That(itemSys.GetSizePrototype(storage.MaxItemSize.Value).Weight,
                        Is.LessThanOrEqualTo(itemSys.GetSizePrototype(item.Size).Weight),
                        $"Found storage arbitrage on {proto.ID}");
                }
            });
            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task TestStorageFillPrototypes()
        {
            await using var pair = await PoolManager.GetServerClient();
            var server = pair.Server;

            var protoManager = server.ResolveDependency<IPrototypeManager>();
            var compFact = server.ResolveDependency<IComponentFactory>();

            await server.WaitAssertion(() =>
            {
                Assert.Multiple(() =>
                {
                    foreach (var proto in protoManager.EnumeratePrototypes<EntityPrototype>())
                    {
                        if (!proto.TryComp<StorageFillComponent>(out var storage, compFact))
                            continue;

                        foreach (var entry in storage.Contents)
                        {
                            Assert.That(entry.Amount, Is.GreaterThan(0), $"Specified invalid amount of {entry.Amount} for prototype {proto.ID}");
                            Assert.That(entry.SpawnProbability, Is.GreaterThan(0), $"Specified invalid probability of {entry.SpawnProbability} for prototype {proto.ID}");
                        }
                    }
                });
            });
            await pair.CleanReturnAsync();
        }

        // SCM-start
        [Test]
        public async Task GridSearchMatchesIndividualPlacementChecks()
        {
            await using var pair = await PoolManager.GetServerClient();
            var map = await pair.CreateTestMap();
            var server = pair.Server;
            await server.WaitAssertion(() =>
            {
                var entities = server.EntMan;
                var storage = server.System<SharedStorageSystem>();
                var items = server.System<SharedItemSystem>();
                var bag = entities.Spawn("ClothingBackpack", map.MapCoords);
                var grid = entities.GetComponent<StorageComponent>(bag);
                grid.DefaultStorageOrientation = null;
                grid.Grid = [new Box2i(0, 0, 1, 2), new Box2i(3, 0, 5, 1)];
                var item = entities.Spawn("Crowbar", map.MapCoords);
                var other = entities.Spawn("Crowbar", map.MapCoords);
                items.SetShape(item, [new Box2i(0, 0, 1, 0), new Box2i(0, 1, 0, 1)]);
                items.SetShape(other, [new Box2i(0, 0, 2, 0)]);
                grid.StoredItems[item] = new ItemStorageLocation(Angle.Zero, (0, 0));
                var start = Angle.FromDegrees(-entities.GetComponent<ItemComponent>(item).StoredRotation);

                // Include moving the item itself, a rotated blocker, a gap in the grid and a full bag.
                Check();
                grid.StoredItems[other] = new ItemStorageLocation(Angle.FromDegrees(90), (0, 0));
                Check();
                grid.Grid.RemoveAt(1);
                Check();
                grid.StoredItems.Clear();

                // Only the vertical orientation fits in the remaining 2x3 grid.
                items.SetShape(item, [new Box2i(0, 0, 2, 0)]);
                Check();
                Assert.That(storage.TryGetAvailableGridSpace(bag, item, out var rotated), Is.True);
                Assert.That(rotated!.Value.Position, Is.EqualTo(Vector2i.Zero));
                Assert.That(items.GetAdjustedItemShape(item, rotated.Value).Single(), Is.EqualTo(new Box2i(0, 0, 0, 2)));

                void Check()
                {
                    var bounds = grid.Grid.GetBoundingBox();
                    ItemStorageLocation? expected = null;
                    for (var y = bounds.Bottom; y <= bounds.Top && expected == null; y++)
                    for (var x = bounds.Left; x <= bounds.Right && expected == null; x++)
                    for (var angle = start; angle <= Angle.FromDegrees(360 - start); angle += Math.PI / 2f)
                    {
                        var candidate = new ItemStorageLocation(angle, (x, y));
                        if (!storage.ItemFitsInGridLocation(item, bag, candidate))
                            continue;

                        expected = candidate;
                        break;
                    }

                    Assert.That(storage.TryGetAvailableGridSpace(bag, item, out var actual), Is.EqualTo(expected != null));
                    Assert.That(actual, Is.EqualTo(expected));
                }
            });
            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task StasisCageOnlyFreezesActualOccupants()
        {
            await using var pair = await PoolManager.GetServerClient();
            var map = await pair.CreateTestMap();
            var server = pair.Server;
            await server.WaitAssertion(() =>
            {
                var entities = server.EntMan;
                var containers = server.System<SharedContainerSystem>();
                var cage = entities.SpawnEntity("StasisCage", map.MapCoords);
                var storage = containers.GetContainer(cage, SharedEntityStorageSystem.ContainerName);
                var sword = entities.SpawnEntity("WeaponMurasama", map.MapCoords);
                Assert.That(containers.Insert(sword, storage), Is.True);
                Assert.That(entities.HasComponent<InsideStasisComponent>(sword), Is.False);
                Assert.That(containers.Remove(sword, storage), Is.True);

                var mob = entities.SpawnEntity("MobHuman", map.MapCoords);
                Assert.That(containers.CanInsert(mob, storage), Is.True);
                Assert.That(entities.HasComponent<InsideStasisComponent>(mob), Is.False);
                Assert.That(containers.Insert(mob, storage), Is.True);
                Assert.That(entities.HasComponent<InsideStasisComponent>(mob), Is.True);
                Assert.That(containers.Remove(mob, storage), Is.True);
                Assert.That(entities.HasComponent<InsideStasisComponent>(mob), Is.False);
            });
            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task TestPackedStorageContents()
        {
            await using var pair = await PoolManager.GetServerClient();
            var server = pair.Server;
            await server.WaitAssertion(() =>
            {
                var entities = server.EntMan;
                var maps = server.System<SharedMapSystem>();
                var map = maps.CreateMap(out var mapId);

                IEnumerable<string?> Contents(EntityUid uid) =>
                    entities.GetComponent<StorageComponent>(uid).Container.ContainedEntities
                        .Select(item => entities.GetComponent<MetaDataComponent>(item).EntityPrototype?.ID);

                var gunCase = entities.SpawnEntity("WeaponCaseLongSaigaRegistered", new EntityCoordinates(map, 0, 0));
                Assert.That(Contents(gunCase), Is.EquivalentTo(new[]
                {
                    "WeaponShotgunSaigaRegistered",
                    "MagazineSaigaBuckshot", "MagazineSaigaBuckshot",
                    "AmmoBox12_gaugeBigBuckshot", "AmmoBox12_gaugeBigBuckshot",
                }));

                var path = new ResPath("/SharedMaps/_SCM/Shuttles/Expedition/dovakin.yml");
                Assert.That(server.System<MapLoaderSystem>().TryLoadGrid(mapId, path, out var grid));
                var packs = 0;
                var query = entities.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
                while (query.MoveNext(out var uid, out var meta, out var transform))
                {
                    if (transform.GridUid != grid!.Value.Owner || meta.EntityPrototype?.ID != "DrinkCanPack")
                        continue;

                    packs++;
                    Assert.That(Contents(uid), Is.EquivalentTo(Enumerable.Repeat("DrinkColaCan", 6)));
                }

                Assert.That(packs, Is.Positive);
                maps.DeleteMap(mapId);
            });
            await pair.CleanReturnAsync();
        }
        // SCM-end

        [Test]
        public async Task TestSufficientSpaceForFill()
        {
            await using var pair = await PoolManager.GetServerClient();
            var server = pair.Server;

            var entMan = server.ResolveDependency<IEntityManager>();
            var protoMan = server.ResolveDependency<IPrototypeManager>();
            var compFact = server.ResolveDependency<IComponentFactory>();
            var id = compFact.GetComponentName<StorageFillComponent>();

            var itemSys = entMan.System<SharedItemSystem>();

            var allSizes = protoMan.EnumeratePrototypes<ItemSizePrototype>().ToList();
            allSizes.Sort();

            await Assert.MultipleAsync(async () =>
            {
                foreach (var (proto, fill) in pair.GetPrototypesWithComponent<StorageFillComponent>())
                {
                    if (proto.HasComponent<EntityStorageComponent>(compFact))
                        continue;

                    StorageComponent? storage = null;
                    ItemComponent? item = null;
                    var size = 0;
                    await server.WaitAssertion(() =>
                    {
                        if (!proto.TryComp(out storage, compFact))
                        {
                            Assert.Fail($"Entity {proto.ID} has storage-fill without a storage component!");
                            return;
                        }

                        proto.TryComp(out item, compFact);
                        size = GetFillSize(fill, false, protoMan, itemSys);
                    });

                    if (storage == null)
                        continue;

                    var maxSize = storage.MaxItemSize;
                    if (storage.MaxItemSize == null)
                    {
                        if (item?.Size == null)
                        {
                            maxSize = SharedStorageSystem.DefaultStorageMaxItemSize;
                        }
                        else
                        {
                            var curIndex = allSizes.IndexOf(protoMan.Index(item.Size));
                            var index = Math.Max(0, curIndex - 1);
                            maxSize = allSizes[index].ID;
                        }
                    }

                    if (maxSize == null)
                        continue;

                    Assert.That(size, Is.LessThanOrEqualTo(storage.Grid.GetArea()), $"{proto.ID} storage fill is too large.");

                    foreach (var entry in fill.Contents)
                    {
                        if (entry.PrototypeId == null)
                            continue;

                        if (!protoMan.TryIndex<EntityPrototype>(entry.PrototypeId, out var fillItem))
                            continue;

                        ItemComponent? entryItem = null;
                        await server.WaitPost(() =>
                        {
                            fillItem.TryComp(out entryItem, compFact);
                        });

                        if (entryItem == null)
                            continue;

                        Assert.That(protoMan.Index(entryItem.Size).Weight,
                            Is.LessThanOrEqualTo(protoMan.Index(maxSize.Value).Weight),
                            $"Entity {proto.ID} has storage-fill item, {entry.PrototypeId}, that is too large");
                    }
                }
            });

            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task TestSufficientSpaceForEntityStorageFill()
        {
            await using var pair = await PoolManager.GetServerClient();
            var server = pair.Server;

            var entMan = server.ResolveDependency<IEntityManager>();
            var protoMan = server.ResolveDependency<IPrototypeManager>();
            var compFact = server.ResolveDependency<IComponentFactory>();
            var id = compFact.GetComponentName<StorageFillComponent>();

            var itemSys = entMan.System<SharedItemSystem>();

            foreach (var (proto, fill) in pair.GetPrototypesWithComponent<StorageFillComponent>())
            {
                if (proto.HasComponent<StorageComponent>(compFact))
                    continue;

                await server.WaitAssertion(() =>
                {
                    if (!proto.TryComp(out EntityStorageComponent? entStorage, compFact))
                        Assert.Fail($"Entity {proto.ID} has storage-fill without a storage component!");

                    if (entStorage == null)
                        return;

                    var size = GetFillSize(fill, true, protoMan, itemSys);
                    Assert.That(size, Is.LessThanOrEqualTo(entStorage.Capacity),
                        $"{proto.ID} storage fill is too large.");
                });
            }
            await pair.CleanReturnAsync();
        }

        private int GetEntrySize(EntitySpawnEntry entry, bool getCount, IPrototypeManager protoMan, SharedItemSystem itemSystem)
        {
            if (entry.PrototypeId == null)
                return 0;

            if (!protoMan.TryIndex<EntityPrototype>(entry.PrototypeId, out var proto))
            {
                Assert.Fail($"Unknown prototype: {entry.PrototypeId}");
                return 0;
            }

            if (getCount)
                return entry.Amount;

            // mono change start, make it consider stacks when checking if it can fit stuff
            var amount = entry.Amount;
            var stackMax = 1;

            var compFact = IoCManager.Resolve<IComponentFactory>();
            if (proto.TryComp<ItemComponent>(out var item, compFact))
            {
                if (proto.TryComp<StackComponent>(out var stack, compFact))
                {
                    if (protoMan.TryIndex<StackPrototype>(stack.StackTypeId, out var stackProto))
                    {
                        if (stackProto.MaxCount.HasValue)
                            stackMax = stackProto.MaxCount.Value;
                    }

                    if (stack.MaxCountOverride.HasValue)
                        stackMax = stack.MaxCountOverride.Value;

                    amount /= stackMax;
                    if (entry.Amount % stackMax != 0)
                        amount += 1;
                }

                return itemSystem.GetItemShape(item).GetArea() * amount;
            }
            // mono change end

            Assert.Fail($"Prototype is missing item comp: {entry.PrototypeId}");
            return 0;
        }

        private int GetFillSize(StorageFillComponent fill, bool getCount, IPrototypeManager protoMan, SharedItemSystem itemSystem)
        {
            var totalSize = 0;
            var groups = new Dictionary<string, int>();
            foreach (var entry in fill.Contents)
            {
                var size = GetEntrySize(entry, getCount, protoMan, itemSystem);

                if (entry.GroupId == null)
                    totalSize += size;
                else
                    groups[entry.GroupId] = Math.Max(size, groups.GetValueOrDefault(entry.GroupId));
            }

            return totalSize + groups.Values.Sum();
        }
    }
}
