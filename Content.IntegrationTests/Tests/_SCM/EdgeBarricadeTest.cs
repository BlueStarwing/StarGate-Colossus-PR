using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.UserInterface.Controls;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Verbs;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Shared.Localization;
using Content.Shared._SCM.Barricades;
using Content.Shared._SCM.Sprite.EdgeConnections;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Foldable;
using Content.Shared.Tools.Systems;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;

namespace Content.IntegrationTests.Tests._SCM;

[TestFixture]
public sealed class EdgeBarricadeTest
{
    [Test]
    public async Task MixedCornersFollowConstructionAndRemoval()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var center = new EntityCoordinates(map.Grid, 0.5f, 0.5f);
            var south = em.SpawnAttachedTo("SCMBarricadePortable", center);
            var appearance = server.System<SharedAppearanceSystem>();
            void Check(EdgeConnectionDirections expected)
            {
                Assert.That(appearance.TryGetData<EdgeConnectionDirections>(south, EdgeConnectionVisuals.ConnectionMask, out var actual));
                Assert.That(actual, Is.EqualTo(expected));
            }

            var east = em.SpawnAttachedTo("SCMBarricadeSteel", center, rotation: Direction.East.ToAngle());
            Check(EdgeConnectionDirections.East);
            em.SpawnAttachedTo("SCMBarricadePlastitanium", center, rotation: Direction.West.ToAngle());
            Check(EdgeConnectionDirections.East | EdgeConnectionDirections.West);
            em.SpawnAttachedTo("SCMBarricadeSteelFolding", center, rotation: Direction.North.ToAngle());
            Check(EdgeConnectionDirections.East | EdgeConnectionDirections.West | EdgeConnectionDirections.North);
            em.DeleteEntity(east);
            Check(EdgeConnectionDirections.West | EdgeConnectionDirections.North);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BulletPassageUsesShooterTileOnBothSides()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        var shots = new List<(EntityUid Barricade, EntityUid Target, bool Passes, Vector2 From)>();

        await server.WaitAssertion(() =>
        {
            var maps = server.System<SharedMapSystem>();
            for (var x = 0; x <= 10; x++)
            for (var y = -2; y <= 2; y++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);

            void Fire(Vector2 from, Vector2 to, bool passes, bool folded = false)
            {
                var center = new EntityCoordinates(map.Grid, 0.5f + shots.Count * 3, 0.5f);
                var edge = em.SpawnAttachedTo("SCMBarricadeSteelFolding", center);
                if (folded)
                    Assert.That(server.System<FoldableSystem>().TryToggleFold(edge, em.GetComponent<FoldableComponent>(edge)));

                var target = em.SpawnAttachedTo("TargetHuman", center.Offset(to));
                var shooter = em.SpawnAttachedTo(null, center.Offset(from));
                var bullet = em.SpawnAttachedTo("Bullet9x19mmFMJ", center.Offset(from));
                server.System<SharedGunSystem>().ShootProjectile(bullet, to - from, Vector2.Zero, shooter, shooter);
                // Stepping into cover after firing must not let a distant shot through.
                if (!passes)
                    server.System<SharedTransformSystem>().SetCoordinates(shooter, center);
                shots.Add((edge, target, passes, from));
            }

            // The diagonal neighbor is farther from the center than the shooter two tiles north.
            Fire(Vector2.Zero, -Vector2.UnitY, true);
            Fire(new Vector2(0.85f, -1.4f), new Vector2(-0.85f, 1.4f), true);
            Fire(new Vector2(0f, 1.55f), -Vector2.UnitY, false);
            Fire(new Vector2(0f, -2f), Vector2.UnitY, true, folded: true);
        });

        await pair.RunTicksSync(16);
        await server.WaitAssertion(() =>
        {
            foreach (var (edge, target, passes, from) in shots)
            {
                Assert.That(em.GetComponent<DamageableComponent>(edge).TotalDamage > 0, Is.EqualTo(!passes), $"Edge, shot from {from}");
                Assert.That(em.GetComponent<DamageableComponent>(target).TotalDamage > 0, Is.EqualTo(passes), $"Target, shot from {from}");
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task WeldingLocksTheEdgeAndFoldingAllowsBothMeleeAttacks()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            server.System<SharedMapSystem>().SetTile(map.Grid, map.Grid.Comp, Vector2i.Down, map.Tile.Tile);
            var center = new EntityCoordinates(map.Grid, 0.5f, 0.5f);
            var edge = em.SpawnAttachedTo("SCMBarricadeSteelFolding", center);
            var placement = server.System<EdgeBarricadeSystem>();
            Assert.That(placement.CanPlace(center, Direction.South), Is.False);
            Assert.That(placement.CanPlace(center, Direction.East), Is.True);

            var actor = em.SpawnAttachedTo("MobHuman", center.Offset(Vector2.UnitY * 0.15f));
            var behind = center.Offset(-Vector2.UnitY);
            Assert.That(placement.CanPlace(behind, Direction.North), Is.False);
            var target = em.SpawnAttachedTo("TargetHuman", behind);
            var damage = em.GetComponent<DamageableComponent>(target);
            var weapon = em.GetComponent<MeleeWeaponComponent>(actor);
            var melee = server.System<SharedMeleeWeaponSystem>();
            server.System<SharedCombatModeSystem>().SetInCombatMode(actor, true);

            void Attack(bool passes)
            {
                var before = damage.TotalDamage;
                weapon.NextAttack = default;
                Assert.That(melee.AttemptLightAttack(actor, actor, weapon, target));
                Assert.That(damage.TotalDamage > before, Is.EqualTo(passes), "Light attack");
                before = damage.TotalDamage;
                weapon.NextAttack = default;
                Assert.That(melee.AttemptHeavyAttack(actor, actor, weapon, [target], behind));
                Assert.That(damage.TotalDamage > before, Is.EqualTo(passes), "Heavy attack");
            }

            var fold = server.System<FoldableSystem>();
            var state = em.GetComponent<FoldableComponent>(edge);
            var weld = server.System<WeldableSystem>();
            var body = em.GetComponent<PhysicsComponent>(edge);
            weld.SetWeldedState(edge, true);
            Assert.That(fold.TryToggleFold(edge, state), Is.False);
            Assert.That(body.CanCollide);
            Attack(false);
            weld.SetWeldedState(edge, false);
            Assert.That(fold.TryToggleFold(edge, state));
            Assert.That(body.CanCollide, Is.False);
            Assert.That(placement.CanPlace(center, Direction.South), Is.False);
            Attack(true);
            Assert.That(fold.TryToggleFold(edge, state));
            Assert.That(body.CanCollide);
            Attack(false);
        });

        await pair.CleanReturnAsync();
    }
}

public sealed class EdgeBarricadeInteractionTest : InteractionTest
{
    [Test]
    public async Task KitIsConsumedOnlyOnFreeEdgeAndClientJoinsMixedSections()
    {
        var center = MapData.GridCoords.Offset(new Vector2(0.5f));
        NetEntity south = default;
        await Server.WaitPost(() =>
        {
            Transform.SetCoordinates(SPlayer, center);
            Transform.SetLocalRotation(SPlayer, Angle.Zero);
            south = SEntMan.GetNetEntity(SEntMan.SpawnAttachedTo("SCMBarricadeSteelFolding", center));
        });
        var kit = await PlaceInHands("SCMBarricadeKit");
        await UseInHand();
        await RunTicks(3);
        Assert.That(Hands.ActiveHandEntity, Is.EqualTo(ToServer(kit)));
        await Interact(null, center.Offset(new Vector2(0.3f, 0)));
        await RunTicks(6);
        Assert.That(Hands.ActiveHandEntity, Is.Null);
        await AssertEntityLookup("SCMBarricadePortable", "SCMBarricadeSteelFolding");

        await Client.WaitAssertion(() =>
        {
            var sprite = CEntMan.GetComponent<SpriteComponent>(ToClient(south));
            Assert.That(sprite["raised"].RsiState.Name, Is.EqualTo("steel-folding-right"));
            Assert.That(sprite["raised"].Visible);
            Assert.That(sprite["lowered"].Visible, Is.False);
        });
    }

    [Test]
    public async Task MaterialOpensTwoRecipes()
    {
        var material = await PlaceInHands("Plastitanium", 4);
        await RunTicks(4);
        await Client.WaitAssertion(() =>
        {
            var verbs = Client.System<SharedVerbSystem>();
            var label = Client.ResolveDependency<ILocalizationManager>().GetString("scm-barricade-construction");
            verbs.GetLocalVerbs(ToClient(material), CPlayer, typeof(Verb)).Single(v => v.Text == label).Act();
            var root = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot;
            var menu = root.Children.OfType<RadialMenu>().Single();
            var ring = menu.Children.OfType<RadialContainer>().Single();
            Assert.That(ring.Children.OfType<RadialMenuTextureButtonWithSector>().Count(), Is.EqualTo(2));
            menu.Close();
        });
    }
}
