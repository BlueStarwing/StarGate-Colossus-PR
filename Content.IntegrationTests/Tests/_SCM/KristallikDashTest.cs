using System.Numerics;
using Content.Shared._Goobstation.Dash;
using Content.Shared.Actions;
using Content.Shared.Gravity;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics.Components;

namespace Content.IntegrationTests.Tests._SCM;

[TestFixture]
public sealed class KristallikDashTest
{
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
