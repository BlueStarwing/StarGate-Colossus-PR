using System.Linq;
using System.Numerics;
using Content.Server._Shitmed.Medical.Surgery;
using Content.Server.Wagging;
using Content.Shared.Wagging;
using Robust.Client.GameObjects;
using Content.Shared._SCM.Surgery;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared._Shitmed.Medical.Surgery.Conditions;
using Content.Shared.Body.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Movement.Pulling.Systems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._SCM;

[TestFixture]
public sealed class DragonTailTest
{
    [Test]
    public async Task DragonTailStartsStillAndCanToggle()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var (server, client) = pair;
        var map = await pair.CreateTestMap();
        EntityUid dragon = default;
        await server.WaitAssertion(() =>
        {
            dragon = server.EntMan.SpawnAttachedTo("SCMMobKristallik", map.GridCoords); // SCM
            server.PlayerMan.SetAttachedEntity(pair.Player!, dragon);
            Assert.That(server.EntMan.GetComponent<WaggingComponent>(dragon).ActionEntity, Is.Not.Null);
        });

        const string resting = "SCMDragonTail-tail_smooth_primary";
        const string moving = "SCMDragonTailAnimated-tail_smooth_primary_idle";
        for (var step = 0; step < 3; step++)
        {
            if (step > 0)
                await server.WaitAssertion(() => Assert.That(server.System<WaggingSystem>().TryToggleWagging(dragon)));

            await pair.RunTicksSync(10);
            await client.WaitAssertion(() =>
            {
                var uid = client.EntMan.GetEntity(server.EntMan.GetNetEntity(dragon));
                var sprite = client.EntMan.GetComponent<SpriteComponent>(uid);
                var layers = client.System<SpriteSystem>();
                var current = step == 1 ? moving : resting;
                var previous = step == 1 ? resting : moving;
                Assert.That(sprite[current].Visible, Is.True);
                Assert.That(layers.LayerMapTryGet((uid, sprite), current + "-underlay", out var behind, false));
                Assert.That(layers.LayerMapTryGet((uid, sprite), HumanoidVisualLayers.Chest, out var chest, false));
                Assert.That(behind, Is.LessThan(chest));
                Assert.That(layers.LayerMapTryGet((uid, sprite), previous + "-underlay", out _, false), Is.False);
                Assert.That(layers.LayerMapTryGet((uid, sprite), previous, out _, false), Is.False);
            });
        }

        await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, null));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TailSurgeryTogglesHandsFreePulling()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var body = server.System<SharedBodySystem>();
            var hands = server.System<SharedHandsSystem>();
            var surgery = server.System<SurgerySystem>();
            var dragon = em.SpawnAttachedTo("SCMMobKristallik", map.GridCoords); // SCM
            var surgeon = em.SpawnAttachedTo("MobHuman", map.GridCoords); // SCM
            em.EnsureComponent<SanitizedComponent>(surgeon);
            var torso = body.GetRootPartOrNull(dragon)!.Value.Entity;
            var tail = body.GetPartOrgans(torso).Single(o => em.HasComponent<SCMPrehensileTailComponent>(o.Id)).Id;
            var appearance = em.GetComponent<HumanoidAppearanceComponent>(dragon);
            var pulling = server.System<PullingSystem>();
            var target = em.SpawnAttachedTo("MobHuman", map.GridCoords.Offset(Vector2.UnitX)); // SCM
            var items = new[] { em.SpawnAttachedTo("Crowbar", map.GridCoords), em.SpawnAttachedTo("Wrench", map.GridCoords) }; // SCM
            var remove = surgery.GetSingleton("SCMRemoveDragonTail")!.Value;
            var attach = surgery.GetSingleton("SCMAttachDragonTail")!.Value;

            bool Available(EntityUid patient, EntityUid operation)
            {
                var check = new SurgeryValidEvent(patient, body.GetRootPartOrNull(patient)!.Value.Entity);
                em.EventBus.RaiseLocalEvent(operation, ref check);
                return !check.Cancelled;
            }

            void Perform(EntityUid operation, params string[] tools)
            {
                foreach (var tool in tools)
                {
                    Assert.That(Available(dragon, operation), Is.True, tool);
                    var next = surgery.GetNextStep(dragon, torso, operation)!.Value;
                    var step = surgery.GetSingleton(next.Surgery.Comp.Steps[next.Step])!.Value;
                    var used = tool == "tail" ? tail : em.SpawnAttachedTo(tool, map.GridCoords); // SCM
                    var ev = new SurgeryStepEvent(surgeon, dragon, torso, [used], next.Surgery.Owner);
                    em.EventBus.RaiseLocalEvent(step, ref ev);
                }
            }

            Assert.That(Available(surgeon, attach), Is.False);
            Assert.That(Available(dragon, attach), Is.False);
            Assert.That(hands.EnumerateHands(dragon).Count(), Is.EqualTo(2));
            foreach (var item in items)
                Assert.That(hands.TryPickupAnyHand(dragon, item), Is.True);
            Assert.That(pulling.TryStartPull(dragon, target), Is.True);
            Perform(remove, "Scalpel", "Retractor", "Hemostat", "Hemostat", "Hemostat");
            Assert.That(Available(dragon, remove), Is.False);
            Assert.That(pulling.IsPulling(dragon), Is.False);
            Assert.That(pulling.TryStartPull(dragon, target), Is.False);
            Assert.That(appearance.PermanentlyHidden, Does.Contain(HumanoidVisualLayers.Tail));
            Assert.That(hands.EnumerateHeld(dragon), Is.EquivalentTo(items));

            Perform(attach, "tail", "Cautery");
            Assert.That(Available(dragon, attach), Is.False);
            Assert.That(Available(dragon, remove), Is.True);
            Assert.That(appearance.PermanentlyHidden, Does.Not.Contain(HumanoidVisualLayers.Tail));
            Assert.That(body.GetPartOrgans(torso).Any(o => o.Id == tail), Is.True);
            Assert.That(hands.EnumerateHands(dragon).Count(), Is.EqualTo(2));
            Assert.That(pulling.TryStartPull(dragon, target), Is.True);
            Assert.That(hands.EnumerateHeld(dragon), Is.EquivalentTo(items));
        });
        await pair.CleanReturnAsync();
    }
}
