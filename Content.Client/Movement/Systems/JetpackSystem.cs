using Content.Shared._WG.Planets.Jetpack; // SCM
using Content.Shared._SCM.Movement; // SCM
using Robust.Client.Player; // SCM
using Content.Shared._SCM.Clothing.ModsuitModules; // SCM
using Content.Shared.Clothing; // SCM
using Content.Shared.Clothing.Components;
using Content.Shared.Clothing.EntitySystems;
using Content.Shared.Item.ItemToggle; // SCM
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Client.GameObjects;
using Robust.Client.Animations; // SCM
using System.Numerics; // SCM
using Robust.Shared.Random; // SCM
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;

namespace Content.Client.Movement.Systems;

public sealed partial class JetpackSystem : SharedJetpackSystem
{
    // SCM-start
    [Dependency] private AnimationPlayerSystem _animations = default!;

    [Dependency] private IRobustRandom _random = default!;

    private readonly Animation[] _puffs = new Animation[24];

    private Animation CreatePuff()
    {
        var life = _random.NextFloat(0.68f, 1.18f);
        var size = _random.NextFloat(0.65f, 1.18f);
        var opacity = _random.NextFloat(0.55f, 0.95f);
        var start = _random.NextVector2(0.16f);
        var drift = _random.NextVector2(0.18f, 0.58f);

        return new Animation
        {
            Length = TimeSpan.FromSeconds(life),
            AnimationTracks =
            {
                new AnimationTrackComponentProperty
                {
                    ComponentType = typeof(SpriteComponent),
                    Property = nameof(SpriteComponent.Offset),
                    KeyFrames =
                    {
                        new AnimationTrackProperty.KeyFrame(start, 0f),
                        new AnimationTrackProperty.KeyFrame(start + drift, life),
                    },
                },
                new AnimationTrackComponentProperty
                {
                    ComponentType = typeof(SpriteComponent),
                    Property = nameof(SpriteComponent.Scale),
                    KeyFrames =
                    {
                        new AnimationTrackProperty.KeyFrame(new Vector2(0.44f * size), 0f),
                        new AnimationTrackProperty.KeyFrame(new Vector2(0.78f * size), life * 0.33f),
                        new AnimationTrackProperty.KeyFrame(new Vector2(1.12f * size), life * 0.67f),
                    },
                },
                new AnimationTrackComponentProperty
                {
                    ComponentType = typeof(SpriteComponent),
                    Property = nameof(SpriteComponent.Color),
                    KeyFrames =
                    {
                        new AnimationTrackProperty.KeyFrame(Color.White.WithAlpha(0f), 0f),
                        new AnimationTrackProperty.KeyFrame(Color.White.WithAlpha(opacity), life * 0.08f),
                        new AnimationTrackProperty.KeyFrame(Color.White.WithAlpha(opacity * 0.42f), life * 0.35f),
                        new AnimationTrackProperty.KeyFrame(Color.White.WithAlpha(0f), life * 0.57f),
                    },
                },
            },
        };
    }
    // SCM-end

    [Dependency] private IPlayerManager _player = default!; // SCM
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ClothingSystem _clothing = default!;
    [Dependency] private ItemToggleSystem _toggle = default!; // SCM
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    public override void Initialize()
    {
        base.Initialize();
        // SCM-start: reuse the animation tracks across particles.
        for (var i = 0; i < _puffs.Length; i++)
            _puffs[i] = CreatePuff();
        // SCM-end
        SubscribeLocalEvent<JetpackComponent, AppearanceChangeEvent>(OnJetpackAppearance);
    }

    protected override bool CanEnable(EntityUid uid, EntityUid user, JetpackComponent component)
    {
        // SCM-start: only welding-fuel packs expose their fuel through a replicated
        // solution. Ordinary gas packs still wait for server-side tank validation.
        return HasComp<WGAtmosphericJetpackComponent>(uid) && base.CanEnable(uid, user, component);
        // SCM-end
    }

    private void OnJetpackAppearance(EntityUid uid, JetpackComponent component, ref AppearanceChangeEvent args)
    {
        // SCM-start: modsuits use their own control and sealed sprites.
        if (HasComp<ModsuitControllerComponent>(uid))
            return;
        // SCM-end

        Appearance.TryGetData<bool>(uid, JetpackVisuals.Enabled, out var enabled, args.Component);
        enabled |= HasComp<MagbootsComponent>(uid) && _toggle.IsActivated(uid); // SCM

        var state = "icon" + (enabled ? "-on" : "");
        if (args.Sprite != null)
            _sprite.LayerSetRsiState((uid, args.Sprite), 0, state);

        if (TryComp<ClothingComponent>(uid, out var clothing))
            _clothing.SetEquippedPrefix(uid, enabled ? "on" : null, clothing);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // SCM-start: replay movement on every prediction pass, particles only once.
        if (_player.LocalEntity is { } wearer &&
            TryComp<ArmedJetpackComponent>(wearer, out var armed) &&
            TryComp<PhysicsComponent>(wearer, out var physics) && physics.Predict)
            UpdateThrust(wearer, armed, prediction: true);
        // SCM-end

        if (!_timing.IsFirstTimePredicted)
            return;

        // TODO: Please don't copy-paste this I beg
        // make a generic particle emitter system / actual particles instead.
        var query = EntityQueryEnumerator<ActiveJetpackComponent, JetpackComponent>(); // SCM

        while (query.MoveNext(out var uid, out var comp, out var pack)) // SCM
        {
            if (_timing.CurTime < comp.TargetTime)
                continue;

            comp.TargetTime = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(0.08f, 0.2f)); // SCM

            CreateParticles(uid, pack.TrailColor); // SCM
        }
    }

    private void CreateParticles(EntityUid uid, Color tint) // SCM
    {
        var uidXform = Transform(uid);
        // Don't show particles unless the user is moving.
        if (Container.TryGetContainingContainer((uid, uidXform, null), out var container) &&
            TryComp<PhysicsComponent>(container.Owner, out var body) &&
            body.LinearVelocity.LengthSquared() < 1f)
        {
            return;
        }

        var coordinates = uidXform.Coordinates;
        var gridUid = _transform.GetGrid(coordinates);

        if (TryComp<MapGridComponent>(gridUid, out var grid))
        {
            coordinates = new EntityCoordinates(gridUid.Value, _mapSystem.WorldToLocal(gridUid.Value, grid, _transform.ToMapCoordinates(coordinates).Position));
        }
        else if (uidXform.MapUid != null)
        {
            coordinates = new EntityCoordinates(uidXform.MapUid.Value, _transform.GetWorldPosition(uidXform));
        }
        else
        {
            return;
        }

        // SCM-start
        var puff = SpawnAttachedTo("JetpackEffect", coordinates);
        _sprite.SetRotation(puff, _random.NextAngle());
        _sprite.LayerSetColor(puff, "SCMMist", tint.WithAlpha(0.2f));
        _sprite.LayerSetColor(puff, "SCMCrystals", tint);
        _animations.Play(puff, _puffs[_random.Next(_puffs.Length)], "SCMJetpackPuff");
        // SCM-end
    }
}
