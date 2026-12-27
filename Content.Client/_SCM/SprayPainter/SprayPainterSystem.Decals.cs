// SCM-start
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Client.Clickable;
using Content.Client.Decals.Overlays;
using Content.Client.Interaction;
using Content.Client.SprayPainter.UI;
using Content.Client.Viewport;
using Robust.Client.Graphics;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Input;
using Robust.Shared.Input.Binding;
using Robust.Shared.Map;
// SCM-end
using System.Linq;
using Content.Client.Items;
using Content.Client.Message;
using Content.Client.Stylesheets;
using Content.Shared._SCM.SprayPainter;
using Content.Shared.Decals;
using Content.Shared.SprayPainter;
using Content.Shared.SprayPainter.Components;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client.SprayPainter;

/// <summary>
/// Decal list and item status for decal painting, ported from the upstream spray painter rework.
/// </summary>
public sealed partial class SprayPainterSystem
{
    [Dependency] private UserInterfaceSystem _ui = default!;

    // SCM-start
    [Dependency] private SpriteSystem _sprites = default!;
    [Dependency] private IClickMapManager _clickMaps = default!;
    [Dependency] private InputSystem _input = default!;
    [Dependency] private IEyeManager _eyes = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IUserInterfaceManager _uiManager = default!;
    // SCM-end

    public List<SprayPainterDecalEntry> Decals { get; } = new();

    public override void Initialize()
    {
        base.Initialize();

        Subs.ItemStatus<SprayPainterComponent>(ent => new DecalModeStatusControl(ent));
        SubscribeLocalEvent<SprayPainterComponent, AfterAutoHandleStateEvent>(OnStateUpdate);

        // SCM-start
        CommandBinds.Builder
            .BindBefore(EngineKeyFunctions.Use, new PointerInputCmdHandler(OnSampleFloor, outsidePrediction: true),
                typeof(DragDropSystem), typeof(Content.Shared.Interaction.SharedInteractionSystem))
            .Register<SprayPainterSystem>();
        // SCM-end
        CacheDecals();
    }

    // SCM-start
    public override void Shutdown()
    {
        CommandBinds.Unregister<SprayPainterSystem>();
        base.Shutdown();
    }

    private bool OnSampleFloor(in PointerInputCmdHandler.PointerInputCmdArgs args)
    {
        if (_input.Predicted || args.EntityUid.IsValid() || args.Session?.AttachedEntity is not { } user
            || !Hands.TryGetActiveItem(user, out var tool) || !TryComp<SprayPainterComponent>(tool.Value, out var painter)
            || painter.Sampling == SprayPainterSampleTarget.None
            || !_ui.TryGetOpenUi(tool.Value, SprayPainterUiKey.Key, out var bui))
            return false;

        var click = args.Coordinates;
        uint? index = null;
        if (_overlays.HasOverlay<DecalOverlay>() && TryFloor(click, false, out var local))
        {
            click = local;
            var grid = click.EntityId;
            var rotation = PaintTransform.GetWorldRotation(grid);
            var point = click.Position;
            var eye = _eyes.CurrentEye;
            if (args.ScreenCoordinates.IsValid
                && _uiManager.MouseGetControl(args.ScreenCoordinates) is ScalingViewport { Eye: { } view } viewport
                && viewport.CurrentRenderScale > 0)
            {
                eye = view;
                var scale = viewport.CurrentRenderScale;
                var shift = DecalOverlay.PixelOffset(PaintTransform.GetWorldPosition(grid), eye,
                    new Vector2(scale), viewport.ViewportSize * scale);
                point -= (-rotation).RotateVec(shift);
            }

            index = PickDecal(grid, point, eye.Rotation + rotation);
        }

        bui.SendPredictedMessage(new SprayPainterSampleDecalMessage(GetNetCoordinates(click), index));
        return true;
    }

    public uint? PickDecal(EntityUid grid, Vector2 point, Angle viewRotation)
    {
        if (!TryComp<DecalGridComponent>(grid, out var decals))
            return null;

        uint? top = null;
        var depth = int.MinValue;
        foreach (var chunk in SprayPainterDecals.NearbyChunks(decals, point))
        foreach (var (id, decal) in chunk.Decals)
        {
            if (decal.Color is { AByte: 0 } || decal.ZIndex < depth || decal.ZIndex == depth && id <= top
                || Vector2.DistanceSquared(point, decal.Coordinates) > SprayPainterDecals.MaxExtent * SprayPainterDecals.MaxExtent * 2
                || !Proto.TryIndex<DecalPrototype>(decal.Id, out var proto))
                continue;

            var frame = _sprites.RsiStateLike(proto.Sprite);
            var texture = frame.Default;
            var center = texture.Size / 2f;
            var angle = DecalOverlay.DrawAngle(decal.Angle, proto.SnapCardinals, viewRotation);
            var offset = (point - decal.Coordinates) * EyeManager.PixelsPerMeter - center;
            var pixel = center + (-angle).RotateVec(offset);
            var pos = new Vector2i((int) MathF.Floor(pixel.X), texture.Height - 1 - (int) MathF.Floor(pixel.Y));
            var hit = frame is RSI.State state
                ? _clickMaps.IsOccludingExact(state.RSI, state.StateId, RsiDirection.South, 0, pos)
                : _clickMaps.IsOccludingExact(texture, pos);
            if (!hit)
                continue;

            top = id;
            depth = decal.ZIndex;
        }

        return top;
    }

    public bool TryPreviewPainter(EntityUid user, [NotNullWhen(true)] out SprayPainterComponent? painter)
    {
        painter = null;
        return Hands.TryGetActiveItem(user, out var tool) && TryComp(tool.Value, out painter)
            && painter.StorageMode == SprayPainterSampleTarget.None
            && painter.DecalMode == DecalPaintMode.Add && painter.Sampling == SprayPainterSampleTarget.None
            && !Charges.HasInsufficientCharges(tool.Value, painter.DecalChargeCost) && _overlays.HasOverlay<DecalOverlay>();
    }

    public bool TryPreview(EntityUid user, SprayPainterComponent painter, EntityCoordinates click, out EntityCoordinates origin,
        out DecalPrototype? proto, out Angle angle, out Color tint)
    {
        origin = default;
        proto = null;
        angle = Angle.Zero;
        tint = default;
        if (!TryPaintPosition(user, painter, click, out origin))
            return false;

        proto = Proto.Index(painter.SelectedDecal);
        angle = Angle.FromDegrees(painter.SelectedDecalAngle);
        tint = painter.SelectedDecalColor ?? Color.White;
        return true;
    }
    // SCM-end

    private void OnStateUpdate(Entity<SprayPainterComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (_ui.TryGetOpenUi(ent.Owner, SprayPainterUiKey.Key, out var bui))
            bui.Update();
    }

    protected override void OnDecalPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        // SCM-start
        if (!args.WasModified<DecalPrototype>())
            return;

        CacheDecals();
        var painters = AllEntityQuery<SprayPainterComponent>();
        while (painters.MoveNext(out var uid, out _))
        {
            if (_ui.TryGetOpenUi(uid, SprayPainterUiKey.Key, out SprayPainterBoundUserInterface? ui))
                ui.ReloadDecals(Decals);
        }
        // SCM-end
    }

    private void CacheDecals()
    {
        Decals.Clear();
        foreach (var proto in Proto.EnumeratePrototypes<DecalPrototype>().OrderBy(x => x.ID))
        {
            if (!SprayPainterDecals.IsPaintable(proto))
                continue;

            Decals.Add(new SprayPainterDecalEntry(proto.ID, proto.Sprite, proto.Stencil)); // SCM
        }
    }

    private sealed class DecalModeStatusControl : Control
    {
        private readonly RichTextLabel _label;
        private readonly Entity<SprayPainterComponent> _entity;
        private DecalPaintMode? _lastMode;
        private SprayPainterSampleTarget _lastStorage; // SCM

        public DecalModeStatusControl(Entity<SprayPainterComponent> ent)
        {
            _entity = ent;
            _label = new RichTextLabel { StyleClasses = { StyleNano.StyleClassItemStatus } };
            AddChild(_label);
        }

        protected override void FrameUpdate(FrameEventArgs args)
        {
            base.FrameUpdate(args);

            // SCM-start
            if (_entity.Comp.DecalMode == _lastMode && _entity.Comp.StorageMode == _lastStorage)
                return;

            _lastMode = _entity.Comp.DecalMode;
            _lastStorage = _entity.Comp.StorageMode;
            if (_lastStorage != SprayPainterSampleTarget.None)
            {
                _label.SetMarkupPermissive(Robust.Shared.Localization.Loc.GetString(_lastStorage switch
                {
                    SprayPainterSampleTarget.Lockers => "spray-painter-tab-lockers",
                    SprayPainterSampleTarget.Crates => "spray-painter-tab-crates",
                    _ => "spray-painter-tab-canisters",
                }));
                return;
            }
            // SCM-end

            var mode = _entity.Comp.DecalMode switch
            {
                DecalPaintMode.Add => "spray-painter-item-status-add",
                DecalPaintMode.Remove => "spray-painter-item-status-remove",
                _ => "spray-painter-item-status-off",
            };

            _label.SetMarkupPermissive(Robust.Shared.Localization.Loc.GetString("spray-painter-item-status-label",
                ("mode", Robust.Shared.Localization.Loc.GetString(mode))));
        }
    }
}

/// <summary>
/// A spray paintable decal, mapped by ID.
/// </summary>
public sealed record SprayPainterDecalEntry(string Name, SpriteSpecifier Sprite, string? Stencil); // SCM
