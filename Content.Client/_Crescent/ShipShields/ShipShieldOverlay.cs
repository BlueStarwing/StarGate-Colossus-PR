using System.Numerics;
using Content.Shared._Crescent.ShipShields;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing; // SCM
using Content.Client._SCM.ShipShields; // SCM

namespace Content.Client._Crescent.ShipShields;

// SCM-start: port the animated shader-based shuttle shield visual from Sector Frontier.
public sealed class ShipShieldOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> ShaderId = "SCMShipShieldSkin";
    private readonly FixtureSystem _fixture;
    private readonly SharedPhysicsSystem _physics;
    private readonly IEntityManager _entManager;
    private readonly IGameTiming _timing; // SCM
    // SCM-start
    private readonly ShipShieldImpactSystem _impacts;
    private readonly ShaderInstance _baseShader;
    private readonly Dictionary<EntityUid, ShieldShader> _shaders = new();
    // SCM-end
    private readonly HashSet<EntityUid> _seen = new();
    private readonly List<EntityUid> _expired = new(); // SCM

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowWorld;

    public ShipShieldOverlay(IEntityManager entityManager, IPrototypeManager prototypeManager)
    {
        _entManager = entityManager;
        _timing = IoCManager.Resolve<IGameTiming>(); // SCM
        _impacts = _entManager.System<ShipShieldImpactSystem>(); // SCM
        _fixture = _entManager.System<FixtureSystem>();
        _physics = _entManager.System<Robust.Client.Physics.PhysicsSystem>();
        _baseShader = prototypeManager.Index(ShaderId).Instance().Duplicate();
        ZIndex = 8;
    }

    protected override void DisposeBehavior()
    {
        base.DisposeBehavior();
        // SCM-start
        foreach (var state in _shaders.Values)
            state.Shader.Dispose();
        // SCM-end
        _shaders.Clear();
        _baseShader.Dispose();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.MapId == MapId.Nullspace)
            return;

        var handle = args.WorldHandle;
        _seen.Clear();
        var enumerator = _entManager.AllEntityQueryEnumerator<ShipShieldVisualsComponent, FixturesComponent, TransformComponent>();
        while (enumerator.MoveNext(out var uid, out var visuals, out var fixtures, out var xform))
        {
            if (xform.MapID != args.MapId || !ShipShieldVisualsProgress.IsVisible(visuals)) // SCM
                continue;

            var fixture = _fixture.GetFixtureOrNull(uid, "shield", fixtures);
            if (fixture is not { Shape: ChainShape chain })
                continue;

            var transform = _physics.GetPhysicsTransform(uid, xform);
            if (!TryGetChainLocalBounds(chain, out var localBounds))
                continue;

            var size = localBounds.Size;
            if (size.X <= 0f || size.Y <= 0f)
                continue;

            // SCM: the bounds of the rotated quad, an unrotated box cut elongated shields off at the screen edge
            var angle = new Angle(MathF.Atan2(transform.Quaternion2D.S, transform.Quaternion2D.C));
            var worldBounds = new Box2Rotated(Box2.CenteredAround(transform.Position, size), angle, transform.Position).CalcBoundingBox();
            if (!args.WorldAABB.Intersects(worldBounds))
                continue;

            var color = visuals.ShieldColor;
            if (color.A >= 1f)
                color = color.WithAlpha(0.92f);

            // SCM-start
            var state = GetShader(uid);
            var shader = state.Shader;
            // SCM-end
            _seen.Add(uid);
            shader.SetParameter("progress", ShipShieldVisualsProgress.GetShaderProgress(visuals, _timing.CurTime)); // SCM
            shader.SetParameter("skin_color", color);
            shader.SetParameter("brightness", visuals.Brightness);
            shader.SetParameter("pixel_grid", visuals.PixelGrid);
            shader.SetParameter("hex_density", visuals.HexDensity);
            shader.SetParameter("form_origin", visuals.FormOrigin);
            shader.SetParameter("fill_level", visuals.FillLevel);
            shader.SetParameter("line_level", visuals.LineLevel);
            shader.SetParameter("rim_level", visuals.RimLevel);
            shader.SetParameter("shard_scale", visuals.ShardScale);
            shader.SetParameter("breath_depth", visuals.BreathDepth);
            shader.SetParameter("half_size", size / 2f);
            shader.SetParameter("edge_depth", visuals.EdgeDepth);
            // SCM-start
            var impactCount = _impacts.Fill(uid, state.Positions, state.Ages, state.Strengths);
            shader.SetParameter("impact_count", impactCount);
            if (impactCount > 0)
            {
                shader.SetParameter("impact_pos", state.Positions);
                shader.SetParameter("impact_age", state.Ages);
                shader.SetParameter("impact_strength", state.Strengths);
            }
            // SCM-end

            handle.UseShader(shader);
            handle.SetTransform(Matrix3Helpers.CreateTransform(transform.Position, angle));
            handle.DrawTextureRect(Texture.White, Box2.CenteredAround(Vector2.Zero, size));
        }

        PruneShaders();
        handle.SetTransform(Matrix3x2.Identity);
        handle.UseShader(null);
    }

    // SCM-start
    private ShieldShader GetShader(EntityUid uid)
    {
        if (_shaders.TryGetValue(uid, out var existing))
            return existing;
        var state = new ShieldShader(_baseShader.Duplicate());
        _shaders[uid] = state;
        return state;
    }

    private void PruneShaders()
    {
        _expired.Clear();
        foreach (var uid in _shaders.Keys)
        {
            if (!_seen.Contains(uid))
                _expired.Add(uid);
        }

        foreach (var uid in _expired)
        {
            _shaders[uid].Shader.Dispose();
            _shaders.Remove(uid);
        }
    }

    // Clyde reads the arrays when it flushes the draw queue, after other shields have been submitted.
    private sealed class ShieldShader(ShaderInstance shader)
    {
        public readonly ShaderInstance Shader = shader;
        public readonly Vector2[] Positions = new Vector2[ShipShieldImpactSystem.MaxImpacts];
        public readonly float[] Ages = new float[ShipShieldImpactSystem.MaxImpacts];
        public readonly float[] Strengths = new float[ShipShieldImpactSystem.MaxImpacts];
    }

    // SCM-end

    private static bool TryGetChainLocalBounds(ChainShape chain, out Box2 localBounds)
    {
        localBounds = default;
        if (chain.Count < 2)
            return false;
        localBounds = Box2.CenteredAround(chain.Vertices[0], Vector2.Zero);
        for (var i = 0; i < chain.Count; i++)
            localBounds = localBounds.ExtendToContain(chain.Vertices[i]);
        return localBounds.Width > 0f && localBounds.Height > 0f;
    }
}
// SCM-end
