// SCM-start
using Content.Shared._Funkystation.Explosion.Components;
using Content.Shared._Funkystation.Explosion.EntitySystems;
using Content.Shared._SCM.CCVar;
using Content.Shared.CCVar;
using Robust.Shared.Configuration;
using Robust.Shared.Timing;

namespace Content.Client._Funkystation.Explosion.EntitySystem;

public sealed partial class ExplosionEffectSystem : SharedExplosionEffectSystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly Dictionary<EntityUid, TimeSpan> _waveStarts = new();
    private bool _wavesEnabled;

    internal bool HasWaves => _waveStarts.Count != 0;

    public override void Initialize()
    {
        base.Initialize();
        Subs.CVar(_cfg, SCMCVars.Shockwaves, _ => UpdateWaves());
        Subs.CVar(_cfg, CCVars.ReducedMotion, _ => UpdateWaves(), true);

        SubscribeLocalEvent<ExplosionShockWaveComponent, ComponentStartup>(OnWaveStartup);
        SubscribeLocalEvent<ExplosionShockWaveComponent, ComponentShutdown>(OnWaveShutdown);
    }

    private void UpdateWaves()
    {
        _wavesEnabled = _cfg.GetCVar(SCMCVars.Shockwaves) && !_cfg.GetCVar(CCVars.ReducedMotion);
        if (!_wavesEnabled)
            _waveStarts.Clear();
    }

    private void OnWaveStartup(Entity<ExplosionShockWaveComponent> ent, ref ComponentStartup args)
    {
        if (_wavesEnabled)
            _waveStarts[ent.Owner] = _timing.RealTime;
    }

    private void OnWaveShutdown(Entity<ExplosionShockWaveComponent> ent, ref ComponentShutdown args)
    {
        _waveStarts.Remove(ent.Owner);
    }

    // Start at component startup, even when the wave is off-screen or all draw slots are busy.
    internal float WaveAge(EntityUid uid)
    {
        return _waveStarts.TryGetValue(uid, out var start) ? (float) (_timing.RealTime - start).TotalSeconds : 0f;
    }
}
// SCM-end
