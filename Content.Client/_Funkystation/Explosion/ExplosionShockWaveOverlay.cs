using System.Numerics;
using Content.Client._Funkystation.Explosion.EntitySystem; // SCM
using Content.Client._SCM.Graphics; // SCM
using Content.Shared._Funkystation.Explosion.Components;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;

namespace Content.Client._Funkystation.Explosion;

public sealed partial class ExplosionShockWaveOverlay : Overlay, IEntityEventSubscriber
{
    [Dependency] private IEntityManager _entMan = null!;
    [Dependency] private IPrototypeManager _prototypeManager = null!;

    private static readonly ProtoId<ShaderPrototype> ShockWaveShaderId = "ShockWave";

    private SharedTransformSystem? _xformSystem;
    private ExplosionEffectSystem? _effects; // SCM

    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool RequestScreenTexture => true;

    private readonly ShaderInstance _shader;

    public const int MaxCount = 10;

    // SCM-start
    // The default squared envelope can compress spacing by about 0.3 per unit of gain.
    private const float MaxRefractionGain = 2.5f;
    private const float HalfWidth = 0.1f;
    // SCM-end

    public ExplosionShockWaveOverlay()
    {
        IoCManager.InjectDependencies(this);
        _shader = _prototypeManager.Index(ShockWaveShaderId).InstanceUnique(); // SCM
    }

    private readonly Vector2[] _positions = new Vector2[MaxCount];
    // SCM-start
    private Box2 _pixels;
    private readonly RefractionRing[] _rings = new RefractionRing[MaxCount];
    private readonly Vector2[] _shape = new Vector2[MaxCount];
    private readonly Vector2[] _wave = new Vector2[MaxCount];
    private readonly float[] _inverseFalloff = new float[MaxCount];
    // SCM-end
    private int _count;

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        // SCM-start
        var size = args.Viewport.Size;
        if (args.Viewport.Eye == null || size.X <= 0 || size.Y <= 0 ||
            _xformSystem is null && !_entMan.TrySystem(out _xformSystem) ||
            _effects is null && !_entMan.TrySystem(out _effects) || !_effects.HasWaves)
            return false;
        // SCM-end

        var query = _entMan.EntityQueryEnumerator<ExplosionShockWaveComponent, TransformComponent>();

        var half = (Vector2) size * 0.5f; // SCM
        _count = 0;

        while (query.MoveNext(out var uid, out var distortion, out var xform))
        {
            if (xform.MapID != args.MapId)
                continue;

            // SCM-start
            var age = _effects.WaveAge(uid);
            if (age <= 0.03f)
                continue;

            var center = args.Viewport.WorldToLocal(_xformSystem.GetWorldPosition(xform));
            center.Y = size.Y - center.Y;
            // Do not request a screen copy or consume a slot if the annulus misses this viewport.
            if (!ScreenWorldMapping.TryGetRingBounds(center, half, age * size.X, HalfWidth * size.X, out var ring))
                continue;

            _pixels = _count == 0 ? ring : _pixels.Union(ring);
            var fade = MathF.Min(1f, (age - 0.03f) * 10f);
            _positions[_count] = center;
            _shape[_count] = new Vector2(MathF.Abs(distortion.Sharpness), MathF.Max(distortion.Width, 0.000001f));
            _wave[_count] = new Vector2(age, fade / MathF.Max(age, 0.13f));
            _inverseFalloff[_count] = 1f / MathF.Max(distortion.FalloffPower, 0.000001f);
            // Bound refraction independently of brightness. The inner edge has the largest gain.
            var gain = _wave[_count].Y * _inverseFalloff[_count] / MathF.Max(0.13f, age - HalfWidth);
            _rings[_count] = new RefractionRing(age * size.X, HalfWidth * size.X, gain / MaxRefractionGain);
            // SCM-end
            _count++;

            if (_count == MaxCount)
                break;
        }

        RefractionRing.Limit(_count, _positions, _rings, _inverseFalloff); // SCM
        return _count > 0;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null || args.Viewport.Eye == null)
            return;

        // SCM-start
        _shader.SetParameter("count", _count);
        _shader.SetParameter("position", _positions);
        _shader.SetParameter("shape", _shape);
        _shader.SetParameter("wave", _wave);
        _shader.SetParameter("inverseFalloff", _inverseFalloff);
        // SCM-end
        _shader.SetParameter("SCREEN_TEXTURE", ScreenTexture);

        var worldHandle = args.WorldHandle;
        worldHandle.UseShader(_shader);
        // SCM-start
        var bounds = ScreenWorldMapping.ToWorldBounds(args.WorldBounds, args.Viewport.Size, _pixels);
        worldHandle.DrawRect(bounds, Color.White);
        // SCM-end
        worldHandle.UseShader(null);
    }

    // SCM-start
    protected override void DisposeBehavior()
    {
        _shader.Dispose();
        base.DisposeBehavior();
    }
    // SCM-end
}
