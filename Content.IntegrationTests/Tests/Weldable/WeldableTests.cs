using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Tools.Components;
// SCM-start
using System.Linq;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.FixedPoint;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
// SCM-end

namespace Content.IntegrationTests.Tests.Weldable;

/// <summary>
///  Simple test to check that using a welder on a locker will weld it shut.
/// </summary>
public sealed class WeldableTests : InteractionTest
{
    public const string Locker = "LockerFreezer";

    // SCM-start
    private static readonly ProtoId<DamageTypePrototype> Blunt = "Blunt";

    [Test]
    public async Task RepairKeepsBarricadeWelded()
    {
        TargetCoords = SEntMan.GetNetCoordinates(Transform.WithEntityId(SEntMan.GetCoordinates(TargetCoords), MapData.Grid.Owner));
        await StartConstruction("SCMBarricadeSteelFolding");
        await InteractUsing(Steel, 4);
        AssertPrototype("SCMBarricadeSteelFolding");
        var uid = STarget.Value;
        var weld = Comp<WeldableComponent>();
        var welder = SEntMan.GetEntity(await PlaceInHands("Welder"));
        var tools = Server.System<SharedToolSystem>();
        var verbs = Server.System<SharedVerbSystem>();
        var loc = Server.ResolveDependency<ILocalizationManager>();
        async Task Toggle(string key)
        {
            await Server.WaitPost(() => verbs.GetLocalVerbs(uid, SPlayer, typeof(Verb))
                .Single(v => v.Text == loc.GetString(key)).Act());
            await AwaitDoAfters();
        }

        await Toggle("scm-weld-verb");
        Assert.That(weld.IsWelded);
        var damage = new DamageSpecifier(ProtoMan.Index(Blunt), FixedPoint2.New(20));
        await Server.WaitPost(() => Server.System<DamageableSystem>().TryChangeDamage(uid, damage, ignoreResistances: true));
        var fuel = tools.GetWelderFuelAndCapacity(welder).fuel;
        await Interact(awaitDoAfters: false);
        Assert.That(Comp<DamageableComponent>().TotalDamage > 0);
        await AwaitDoAfters();
        Assert.That(Comp<DamageableComponent>().TotalDamage, Is.EqualTo(FixedPoint2.Zero));
        Assert.That(tools.GetWelderFuelAndCapacity(welder).fuel <= fuel - 5);
        Assert.That(weld.IsWelded);
        await Toggle("scm-unweld-verb");
        Assert.That(weld.IsWelded, Is.False);
    }
    // SCM-end

    [Test]
    public async Task WeldLocker()
    {
        await SpawnTarget(Locker);
        var comp = Comp<WeldableComponent>();

        Assert.That(comp.IsWelded, Is.False);

        await InteractUsing(Weld);
        Assert.That(comp.IsWelded, Is.True);
        AssertPrototype(Locker); // Prototype did not change.
    }
}
