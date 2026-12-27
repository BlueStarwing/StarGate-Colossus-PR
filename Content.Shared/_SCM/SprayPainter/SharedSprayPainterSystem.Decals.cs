// SCM-start
using System.Numerics;
using Content.Shared.ActionBlocker;
using Content.Shared.Coordinates.Helpers;
using Content.Shared.Decals;
using Content.Shared.Maps;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
// SCM-end
using Content.Shared._SCM.SprayPainter;
using Content.Shared.Charges.Systems;
using Content.Shared.Database;
using Content.Shared.SprayPainter.Components;
using Content.Shared.Verbs;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Shared.SprayPainter;

/// <summary>
/// Decal painting, ported from the upstream spray painter rework.
/// </summary>
public abstract partial class SharedSprayPainterSystem
{
    // SCM-start
    [Dependency] protected SharedTransformSystem PaintTransform = default!;
    [Dependency] protected SharedMapSystem PaintMaps = default!;
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] protected ActionBlockerSystem _blocker = default!;
    // SCM-end
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] protected SharedChargesSystem Charges = default!;

    /// <summary>
    /// Checks the painter has enough paint for a job, telling the user when it does not.
    /// </summary>
    protected bool HasPaint(EntityUid painter, int cost, EntityUid user, bool predicted = true)
    {
        if (!Charges.HasInsufficientCharges(painter, cost))
            return true;

        var msg = Loc.GetString("spray-painter-interact-no-charges");
        if (predicted)
            _popup.PopupClient(msg, user, user);
        else
            _popup.PopupEntity(msg, user, user);
        return false;
    }

    /// <summary>
    /// Spends paint for a finished job. Painters without charges paint for free.
    /// </summary>
    protected bool TryUsePaint(EntityUid painter, int cost)
    {
        if (Charges.HasInsufficientCharges(painter, cost))
            return false;

        Charges.UseCharges(painter, cost);
        return true;
    }

    private void OnPainterGetAltVerbs(Entity<SprayPainterComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !args.Using.HasValue)
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("spray-painter-verb-toggle-decals"),
            Icon = new SpriteSpecifier.Texture(new ResPath("/Textures/Interface/VerbIcons/settings.svg.192dpi.png")),
            Act = () => TogglePaintDecals(ent, user),
            Impact = LogImpact.Low,
        });
    }

    /// <summary>
    /// Cycles the floor mode: off, add, remove.
    /// </summary>
    private void TogglePaintDecals(Entity<SprayPainterComponent> ent, EntityUid user)
    {
        if (!_timing.IsFirstTimePredicted)
            return;

        SetSampling(ent, SprayPainterSampleTarget.None); // SCM
        ent.Comp.StorageMode = SprayPainterSampleTarget.None; // SCM
        float pitch;
        switch (ent.Comp.DecalMode)
        {
            case DecalPaintMode.Add:
                ent.Comp.DecalMode = DecalPaintMode.Remove;
                pitch = 1.2f;
                break;
            case DecalPaintMode.Remove:
                ent.Comp.DecalMode = DecalPaintMode.Off;
                pitch = 0.8f;
                break;
            default:
                ent.Comp.DecalMode = DecalPaintMode.Add;
                pitch = 1.0f;
                break;
        }
        Dirty(ent);

        Audio.PlayPredicted(ent.Comp.SoundSwitchDecalMode, ent, user, ent.Comp.SoundSwitchDecalMode.Params.WithPitchScale(pitch));
    }

    protected virtual void OnDecalPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
    }

    // SCM-start
    protected bool TryFloor(EntityCoordinates click, bool snap, out EntityCoordinates center)
    {
        center = default;
        if (!click.IsValid(EntityManager))
            return false;

        var grid = PaintTransform.GetGrid(click);
        if (!TryComp<MapGridComponent>(grid, out var map))
        {
            if (!PaintMaps.TryFindGridAt(PaintTransform.ToMapCoordinates(click), out var found, out map))
                return false;

            grid = found;
        }

        center = PaintTransform.WithEntityId(click, grid.Value);
        if (snap)
            center = center.SnapToGrid(map);

        return HasComp<DecalGridComponent>(grid) && !_turf.IsSpace(PaintMaps.GetTileRef(grid.Value, map, center));
    }

    protected bool TryPaintPosition(EntityUid user, SprayPainterComponent painter, EntityCoordinates click,
        out EntityCoordinates origin)
    {
        origin = default;
        if (painter.DecalMode != DecalPaintMode.Add || painter.Sampling != SprayPainterSampleTarget.None
            || !Proto.TryIndex(painter.SelectedDecal, out var proto) || !SprayPainterDecals.IsPaintable(proto)
            || painter.SelectedDecalColor is { } color && (!ValidDecalColor(color) || color.AByte == 0)
            || !TryFloor(click, painter.SnapDecals, out var center)
            || !Interaction.InRangeUnobstructed(user, center))
            return false;

        // The decal system stores and validates the lower-left corner, even for free placement.
        origin = center.Offset(new Vector2(-0.5f));
        return !_turf.IsSpace(PaintMaps.GetTileRef(origin.EntityId, Comp<MapGridComponent>(origin.EntityId), origin));
    }

    private static bool ValidDecalColor(Color color) => color.R is >= 0 and <= 1 && color.G is >= 0 and <= 1
        && color.B is >= 0 and <= 1 && color.A is >= 0 and <= 1;

    private void OnDrawMode(Entity<SprayPainterComponent> ent, ref SprayPainterDrawMessage args)
    {
        if (Hands.GetActiveItem(args.Actor) != ent.Owner || !Enum.IsDefined(args.Mode))
            return;

        SetSampling(ent, SprayPainterSampleTarget.None);
        ent.Comp.StorageMode = SprayPainterSampleTarget.None;
        ent.Comp.DecalMode = args.Mode;
        Dirty(ent);
    }

    private void OnSampleDecal(Entity<SprayPainterComponent> ent, ref SprayPainterSampleDecalMessage args)
    {
        var mode = ent.Comp.Sampling;
        if (mode == SprayPainterSampleTarget.None || Hands.GetActiveItem(args.Actor) != ent.Owner)
            return;

        SetSampling(ent, SprayPainterSampleTarget.None);
        if (args.Index is not { } id || !_blocker.CanUseHeldEntity(args.Actor, ent)
            || !TryFloor(GetCoordinates(args.Click), false, out var point)
            || !Interaction.InRangeUnobstructed(args.Actor, point)
            || !TryComp<DecalGridComponent>(point.EntityId, out var grid)
            || !TryGetNearbyDecal(grid, point.Position, id, out var decal)
            || !Proto.TryIndex<DecalPrototype>(decal.Id, out var proto)
            || !SprayPainterDecals.IsPaintable(proto) || !double.IsFinite(decal.Angle.Theta)
            || !ContainsPoint(decal, proto, point.Position)
            || decal.Color is { } color && (!ValidDecalColor(color) || color.AByte == 0))
        {
            _popup.PopupClient(Loc.GetString("spray-painter-decal-miss"), args.Actor, args.Actor);
            return;
        }

        if (mode == SprayPainterSampleTarget.Decals)
        {
            ent.Comp.SelectedDecal = decal.Id;
            ent.Comp.SelectedDecalAngle = (int) Math.Round(decal.Angle.Degrees % 360);
            ent.Comp.SelectedDecalColor = decal.Color;
            Dirty(ent);
        }
        else
            SetColor(ent, (decal.Color ?? Color.White).ToHexNoAlpha(), mode);
    }

    private static bool ContainsPoint(Decal decal, DecalPrototype proto, Vector2 point)
    {
        var half = proto.PainterSize / 2f;
        var local = (-decal.Angle).RotateVec(point - decal.Coordinates - half);
        // Allow one texture pixel for the renderer's grid rounding. Cardinal snapping may swap axes.
        var bounds = Vector2.Abs(local) - new Vector2(1f / 32);
        return bounds.X <= half.X && bounds.Y <= half.Y
            || proto.SnapCardinals && bounds.X <= half.Y && bounds.Y <= half.X;
    }

    private static bool TryGetNearbyDecal(DecalGridComponent grid, Vector2 point, uint id, out Decal decal)
    {
        foreach (var chunk in SprayPainterDecals.NearbyChunks(grid, point))
        {
            if (chunk.Decals.TryGetValue(id, out var found))
            {
                decal = found;
                return true;
            }
        }

        decal = default!;
        return false;
    }
    // SCM-end

    private void OnSetDecal(Entity<SprayPainterComponent> ent, ref SprayPainterSetDecalMessage args)
    {
        if (!Proto.TryIndex(args.DecalPrototype, out var proto) || !SprayPainterDecals.IsPaintable(proto)) // SCM
            return;

        // SCM-start
        SetSampling(ent, SprayPainterSampleTarget.None);
        if (ent.Comp.DecalMode == DecalPaintMode.Remove)
            ent.Comp.DecalMode = DecalPaintMode.Off;
        // SCM-end
        ent.Comp.SelectedDecal = args.DecalPrototype;
        Dirty(ent);
    }

    private void OnSetDecalColor(Entity<SprayPainterComponent> ent, ref SprayPainterSetDecalColorMessage args)
    {
        // SCM-start
        if (args.Color is { } color && !ValidDecalColor(color))
            return;
        SetSampling(ent, SprayPainterSampleTarget.None);
        // SCM-end
        ent.Comp.SelectedDecalColor = args.Color;
        Dirty(ent);
    }

    private void OnSetDecalAngle(Entity<SprayPainterComponent> ent, ref SprayPainterSetDecalAngleMessage args)
    {
        ent.Comp.SelectedDecalAngle = args.Angle % 360; // SCM
        Dirty(ent);
    }

    private void OnSetDecalSnap(Entity<SprayPainterComponent> ent, ref SprayPainterSetDecalSnapMessage args)
    {
        ent.Comp.SnapDecals = args.Snap;
        Dirty(ent);
    }
}
