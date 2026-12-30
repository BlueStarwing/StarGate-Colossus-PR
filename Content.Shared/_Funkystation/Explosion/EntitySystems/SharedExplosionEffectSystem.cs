// SCM-start
using Content.Shared._Funkystation.Explosion.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
// SCM-end
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Shared._Funkystation.Explosion.EntitySystems;

/// <summary>
/// RMC explosion visuals from forky-station #136: flash, shockwave, smoke, embers and flying shrapnel at the epicenter.
/// SCM: spawned by the explosion system for every explosion with the plain fire, ship shells included,
/// instead of per explosive through ExplosionEffectComponent. The forky prototypes never changed its defaults.
/// </summary>
public abstract partial class SharedExplosionEffectSystem : EntitySystem
{
    [Dependency] private IRobustRandom _random = null!;
    // SCM-start
    [Dependency] private SharedPhysicsSystem _physics = default!;

    private const string SmallWave = "ExplosionEffectGrenadeShockWave";
    private const string MediumWave = "ExplosionEffectSCMMediumShockWave";
    private const string LargeWave = "ExplosionEffectSCMLargeShockWave";
    private const int MaxLocalShrapnel = 96;
    // SCM-end

    private static readonly EntProtoId[] VisualEffects =
    {
        "ExplosionEffectGrenade",
        // SCM: ExplosionEffectGrenadeSmoke removed, the dark smoke cloud covered too much
        "ExplosionEffectGrenadeEmbers",
        "ExplosionEffectGrenadeGlowingEmbers",
    };

    private static readonly EntProtoId[] ShrapnelEffects = { "ExplosionEffectShrapnel1", "ExplosionEffectShrapnel2" };

    private const int MinShrapnel = 5;
    private const int MaxShrapnel = 9;
    private const float ShrapnelSpeed = 5f;

    // SCM-start
    public const int MediumRadius = 5;
    public const int LargeRadius = 10;

    private static readonly EntProtoId[] MediumVisualEffects =
    {
        "ExplosionEffectSCMMedium",
        "ExplosionEffectSCMMediumEmbers",
        "ExplosionEffectSCMMediumGlowingEmbers",
    };

    private static readonly EntProtoId[] LargeVisualEffects =
    {
        "ExplosionEffectSCMLarge",
        "ExplosionEffectSCMLargeEmbers",
        "ExplosionEffectSCMLargeGlowingEmbers",
    };
    // SCM-end

    /// <summary>
    /// Spawns the explosion visuals at the given position.
    /// </summary>
    public void SpawnEffects(MapCoordinates epicenter, int radius = 0) // SCM: radius picks the effect tier
    {
        // SCM-start
        // Only the wave is replicated. Its prototype selects the local effects in PVS.
        Spawn(radius >= LargeRadius ? LargeWave : radius >= MediumRadius ? MediumWave : SmallWave, epicenter);
    }

    protected void SpawnLocalEffects(MapCoordinates epicenter, string? wave)
    {
        var effects = wave switch
        {
            SmallWave => VisualEffects,
            MediumWave => MediumVisualEffects,
            LargeWave => LargeVisualEffects,
            _ => null,
        };
        if (effects == null)
            return;

        var shrapnelScale = wave == LargeWave ? 2.2f : wave == MediumWave ? 1.5f : 1f;

        foreach (var effect in effects)
        {
            Spawn(effect, epicenter);
        }

        var remaining = MaxLocalShrapnel - EntityManager.Count<DeleteOnCollideComponent>();
        foreach (var effect in ShrapnelEffects)
        {
            var shrapnelCount = (int) (_random.Next(MinShrapnel, MaxShrapnel) * shrapnelScale);
            for (var i = 0; i < shrapnelCount && remaining > 0; i++, remaining--)
            {
                var shrapnel = Spawn(effect, epicenter);
                var body = Comp<PhysicsComponent>(shrapnel);
                _physics.SetBodyStatus(shrapnel, body, BodyStatus.InAir);
                _physics.SetLinearVelocity(shrapnel, _random.NextAngle().ToVec() * (ShrapnelSpeed * 0.1f * shrapnelScale), body: body);
            }
        }
        // SCM-end
    }
}
