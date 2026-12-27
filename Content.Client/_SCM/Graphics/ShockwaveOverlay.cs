using System.Numerics;
using Content.Shared.Explosion.Components;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._SCM.Graphics;

public sealed partial class ShockwaveOverlay : Overlay
{
    private const int MaxWaves = 8;
    private const float Duration = 0.65f;
    private const float MinRadius = 4f;
    private const float MaxRadius = 20f;
    private const float StrengthMeters = 0.35f;
    private const float ThicknessMeters = 0.9f;
    private const float MaxCompression = 0.8f; // SCM: at least 20% of the original spacing at the front.
    private static readonly ProtoId<ShaderPrototype> Shader = "SCMShockwave";

    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    private readonly ShaderInstance _shader;
    // SCM-start
    private Box2 _pixels;
    private readonly RefractionRing[] _rings = new RefractionRing[MaxWaves];
    // SCM-end
    private readonly Vector2[] _centers = new Vector2[MaxWaves];
    private readonly float[] _radii = new float[MaxWaves];
    private readonly float[] _thickness = new float[MaxWaves];
    private readonly float[] _strength = new float[MaxWaves];
    private readonly List<Wave> _waves = new();
    private readonly HashSet<EntityUid> _seen = new();
    private readonly HashSet<EntityUid> _alive = new();

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;
    public override bool RequestScreenTexture => true;

    public ShockwaveOverlay()
    {
        IoCManager.InjectDependencies(this);
        _shader = _prototypes.Index(Shader).InstanceUnique();
        ZIndex = 1001;

        // -- Взрывы, шедшие до включения эффекта, не проигрываются задним числом
        var query = _entities.EntityQueryEnumerator<ExplosionVisualsComponent>();
        while (query.MoveNext(out var uid, out _))
            _seen.Add(uid);
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (args.Viewport.Eye == null || args.Viewport.Eye != _eye.CurrentEye)
            return false;

        var now = _timing.RealTime.TotalSeconds; // SCM: subtract before narrowing to float.
        for (var i = _waves.Count - 1; i >= 0; i--)
        {
            if (_waves[i].Map != args.MapId || now - _waves[i].Start >= Duration)
                _waves.RemoveAt(i);
        }

        TrackExplosions(now, args.MapId, args.WorldAABB);
        // SCM-start
        var viewport = args.Viewport;
        if (_waves.Count == 0 || viewport.Size.X <= 0 || viewport.Size.Y <= 0)
            return false;

        var half = (Vector2) viewport.Size * 0.5f;
        var pixelsPerMeter = Vector2.TransformNormal(Vector2.UnitX, viewport.GetWorldToLocalMatrix()).Length();
        var index = 0;
        foreach (var wave in _waves)
        {
            var t = Math.Clamp((float) (now - wave.Start) / Duration, 0f, 1f);
            var remaining = 1f - t;
            var radius = wave.Radius * (1f - remaining * remaining * remaining) * pixelsPerMeter;
            var thickness = ThicknessMeters * (0.6f + 0.4f * t) * pixelsPerMeter;
            var width = MathF.Max(1f, thickness);
            var center = viewport.WorldToLocal(wave.Center);
            center.Y = viewport.Size.Y - center.Y;
            if (remaining <= 0f ||
                !ScreenWorldMapping.TryGetRingBounds(center, half, radius, width * 3f, out var ring))
                continue;

            _pixels = index == 0 ? ring : _pixels.Union(ring);
            _centers[index] = center;
            _radii[index] = radius;
            _thickness[index] = thickness;
            _strength[index] = StrengthMeters * pixelsPerMeter * MathF.Pow(remaining, 1.5f) * MathF.Min(1f, wave.Radius / 8f);
            // The strongest compression of x * exp(-2.5 * x²) is at the front.
            _rings[index] = new RefractionRing(radius, width * 3f, _strength[index] / (width * MaxCompression));
            index++;
        }

        if (index > 1)
            RefractionRing.Limit(index, _centers, _rings, _strength);

        // The shader stops at the first zero. No copy is needed if the entire viewport is inside a ring.
        if (index < MaxWaves)
            _strength[index] = 0f;
        return index > 0;
        // SCM-end
    }

    private void TrackExplosions(double now, MapId map, Box2 bounds) // SCM
    {
        _alive.Clear();
        var query = _entities.EntityQueryEnumerator<ExplosionVisualsComponent>();
        while (query.MoveNext(out var uid, out var visuals))
        {
            if (visuals.Epicenter.MapId == MapId.Nullspace)
                continue;

            _alive.Add(uid);
            // Даже пропущенная волна уже началась. Не перезапускаем её при освобождении слота.
            if (!_seen.Add(uid) || visuals.Epicenter.MapId != map || _waves.Count >= MaxWaves)
                continue;

            var radius = Math.Clamp(visuals.Intensity.Count * 0.9f + 3f, MinRadius, MaxRadius);
            if (bounds.Enlarged(radius + ThicknessMeters * 3f).Contains(visuals.Epicenter.Position))
                _waves.Add(new Wave(map, visuals.Epicenter.Position, radius, now));
        }

        _seen.IntersectWith(_alive);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null)
            return;

        _shader.SetParameter("sceneTexture", ScreenTexture);
        _shader.SetParameter("center", _centers);
        _shader.SetParameter("radius", _radii);
        _shader.SetParameter("thickness", _thickness);
        _shader.SetParameter("strength", _strength);
        var world = args.WorldHandle;
        world.UseShader(_shader);
        // SCM-start
        var bounds = ScreenWorldMapping.ToWorldBounds(args.WorldBounds, args.Viewport.Size, _pixels);
        world.DrawRect(bounds, Color.White);
        // SCM-end
        world.UseShader(null);
    }

    protected override void DisposeBehavior()
    {
        _shader.Dispose();
        base.DisposeBehavior();
    }

    private readonly record struct Wave(MapId Map, Vector2 Center, float Radius, double Start); // SCM
}
