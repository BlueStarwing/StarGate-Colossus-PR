using System.Numerics;
// SCM-start
using Content.Server.Body.Systems;
using Content.Server.EntityEffects.Effects;
using Content.Shared._CE.ZLevels.Flight.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.DoAfter;
using Content.Shared.EntityEffects;
using Content.Shared.Medical;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
// SCM-end
using Content.Shared._Goobstation.Dash;
using Content.Shared.Actions;
using Content.Shared.Gravity;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics.Components;

namespace Content.IntegrationTests.Tests._SCM;

[TestFixture]
public sealed class KristallikDashTest
{
    // SCM-start
    [Test]
    public async Task BloodRecoveryRequiresFoodAndWaterForBonus()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        EntityUid mob = default;
        await server.WaitAssertion(() =>
        {
            mob = em.SpawnAttachedTo("SCMMobKristallik", map.GridCoords);
            var hunger = em.GetComponent<HungerComponent>(mob);
            var thirst = em.GetComponent<ThirstComponent>(mob);
            var food = server.System<HungerSystem>();
            food.SetHunger(mob, 120, hunger);
            server.System<ThirstSystem>().SetThirst(mob, thirst, 350);
            var args = new EntityEffectBaseArgs(mob, em);
            new SatiateHunger().Effect(args);
            new SatiateThirst().Effect(args);
            Assert.That(food.GetHunger(hunger), Is.EqualTo(124.5f).Within(0.01f));
            Assert.That(thirst.CurrentThirst, Is.EqualTo(354.5f).Within(0.01f));

            var blood = server.System<BloodstreamSystem>();
            blood.TryModifyBloodLevel(mob, -20);
            var initial = blood.GetBloodLevelPercentage(mob);
            var pack = em.SpawnAttachedTo("Bloodpack", map.GridCoords);
            var heal = new HealingDoAfterEvent();
            heal.DoAfter = new(0, new DoAfterArgs(em, mob, TimeSpan.Zero, heal, mob, mob, pack), server.Timing.CurTime);
            em.EventBus.RaiseLocalEvent(mob, (object) heal);
            Assert.That(blood.GetBloodLevelPercentage(mob), Is.EqualTo(initial), "Bloodpack");
            foreach (var id in new[] { "Blood", "Saline", "Protein", "Iron" })
            {
                var reagent = server.ProtoMan.Index<ReagentPrototype>(id);
                new ModifyBloodLevel().Effect(new EntityEffectReagentArgs(mob, em, null, null, 1, reagent, null, 1));
                var current = blood.GetBloodLevelPercentage(mob);
                if (id is "Blood" or "Saline")
                    Assert.That(current, Is.EqualTo(initial), id);
                else
                    Assert.That(current, Is.GreaterThan(initial), id);
                initial = current;
            }
        });

        foreach (var (food, water, expected) in new[] { (120, 350, 2), (80, 350, 1), (120, 200, 1) })
        {
            await server.WaitAssertion(() =>
            {
                server.System<HungerSystem>().SetHunger(mob, food);
                server.System<ThirstSystem>().SetThirst(mob, em.GetComponent<ThirstComponent>(mob), water);
            });
            await pair.RunSeconds(2);
            float before = 0;
            float unit = 0;
            await server.WaitAssertion(() =>
            {
                var blood = server.System<BloodstreamSystem>();
                var level = blood.GetBloodLevelPercentage(mob);
                blood.TryModifyBloodLevel(mob, -1);
                before = blood.GetBloodLevelPercentage(mob);
                unit = level - before;
            });
            await pair.RunSeconds(3);
            await server.WaitAssertion(() =>
            {
                var after = server.System<BloodstreamSystem>().GetBloodLevelPercentage(mob);
                Assert.That(after - before, Is.EqualTo(unit * expected).Within(0.00001f));
            });
        }
        await pair.CleanReturnAsync();
    }
    // SCM-end

    [Test]
    public async Task DashMovesWithoutTurning()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            em.EnsureComponent<GravityComponent>(map.Grid).Enabled = true;
            var mob = em.SpawnAttachedTo("SCMMobKristallik", map.GridCoords); // SCM
            // SCM-start
            var flight = em.GetComponent<CEControllableFlightComponent>(mob);
            Assert.That(flight.ZLevelToggleActionEntity, Is.Not.Null);
            Assert.That(flight.ZLevelUpActionEntity, Is.Not.Null);
            Assert.That(flight.ZLevelDownActionEntity, Is.Not.Null);
            // SCM-end
            var id = em.GetComponent<DashActionComponent>(mob).ActionUid!.Value;
            var action = em.GetComponent<WorldTargetActionComponent>(id);
            var dash = (DashActionEvent) action.Event!;
            var moth = em.SpawnAttachedTo("ActionDashMoth", map.GridCoords); // SCM
            var original = em.GetComponent<WorldTargetActionComponent>(moth);
            Assert.That(((DashActionEvent) original.Event!).DoSpin, Is.True);
            Assert.That(action.UseDelay, Is.EqualTo(original.UseDelay));

            var body = em.GetComponent<PhysicsComponent>(mob);
            var transform = em.GetComponent<TransformComponent>(mob);
            var rotation = transform.LocalRotation;
            dash.Target = map.GridCoords.Offset(Vector2.UnitX);
            server.System<SharedActionsSystem>().PerformAction(mob, null, id, action, dash, TimeSpan.Zero);
            Assert.That(dash.Handled, Is.True);
            Assert.That(body.LinearVelocity.X, Is.Positive);
            Assert.That(body.AngularVelocity, Is.Zero);
            Assert.That(transform.LocalRotation, Is.EqualTo(rotation));
            Assert.That(action.Cooldown, Is.Not.Null);
        });
        await pair.CleanReturnAsync();
    }
}
