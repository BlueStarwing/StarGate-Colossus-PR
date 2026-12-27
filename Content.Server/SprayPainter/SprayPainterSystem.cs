// SCM-start
using Robust.Shared.Prototypes;
using Content.Server.Storage.Components;
using Content.Server._SCM.SprayPainter;
using Content.Shared._SCM.SprayPainter;
using Content.Shared._SCM.Vehicles.Components;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Atmos.Piping.Unary.Components;
using Content.Shared.Database;
using Content.Shared.Storage;
// SCM-end
using Content.Server.Atmos.Piping.Components;
using Content.Server.Atmos.Piping.EntitySystems;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.SprayPainter;
using Content.Shared.SprayPainter.Components;

namespace Content.Server.SprayPainter;

/// <summary>
/// Handles spraying pipes using a spray painter.
/// Airlocks are handled in shared.
/// </summary>
public sealed partial class SprayPainterSystem : SharedSprayPainterSystem
{
    [Dependency] private AccessReaderSystem _readers = default!; // SCM
    [Dependency] private AtmosPipeColorSystem _pipeColor = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SprayPainterComponent, SprayPainterPipeDoAfterEvent>(OnPipeDoAfter);

        // SCM-start
        SubscribeLocalEvent<SprayPainterComponent, SprayPainterStorageDoAfterEvent>(OnStoragePainted);
        SubscribeLocalEvent<StorageFinishComponent, ComponentStartup>(OnFinishStartup);
        SubscribeLocalEvent<VehiclePaintComponent, InteractUsingEvent>(OnVehicleInteract);
        SubscribeLocalEvent<SprayPainterComponent, PaintVehicleDoAfterEvent>(OnVehiclePainted);
        // SCM-end
        SubscribeLocalEvent<AtmosPipeColorComponent, InteractUsingEvent>(OnPipeInteract);
        SubscribeLocalEvent<SprayPainterComponent, AfterInteractEvent>(OnFloorAfterInteract); // SCM
    }

    // SCM-start
    protected override void StartStoragePaint(Entity<SprayPainterComponent> ent, EntityUid user, EntityUid target)
    {
        var mode = ent.Comp.StorageMode;
        var (finish, tint) = ent.Comp.StorageChoice(mode);
        if (!CanPaintStorage(ent, user, target, mode, finish, tint, true)
            || !HasPaint(ent, ent.Comp.StorageChargeCost, user, predicted: false))
            return;

        var paint = new SprayPainterStorageDoAfterEvent(mode, finish, tint);
        DoAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, ent.Comp.StorageSprayTime, paint, ent, target, ent)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        });
    }

    private bool CanPaintStorage(Entity<SprayPainterComponent> ent, EntityUid user, EntityUid target,
        SprayPainterSampleTarget mode, string finish, Color tint, bool notify)
    {
        if (!Hands.TryGetActiveItem(user, out var item) || item != ent.Owner
            || !_blocker.CanUseHeldEntity(user, ent) || !_blocker.CanInteract(user, target)
            || !Interaction.InRangeUnobstructed(user, target))
            return false;

        var group = HasComp<GasCanisterComponent>(target) ? StorageGroup.Canister
            : HasComp<EntityStorageComponent>(target) ? PaintGroup(target) : null;
        if (group is not { } family || StorageFinish.Category(family) != mode
            || finish.Length > 0 && (!StorageFinish.Catalog.TryGetValue(finish, out var style) || style.Group != family)
            || !HasComp<AppearanceComponent>(target))
        {
            if (notify)
                _popup.PopupEntity(Loc.GetString("spray-painter-storage-incompatible"), target, user);
            return false;
        }

        // Check the reader without toggling the lock or recording a door entry.
        if (TryComp<AccessReaderComponent>(target, out var reader))
        {
            var sources = _readers.FindPotentialAccessItems(user);
            _readers.FindStationRecordKeys(user, out var keys, sources);
            if (!_readers.IsAllowed(_readers.FindAccessTags(user, sources), keys, target, reader))
            {
                _popup.PopupEntity(Loc.GetString("lock-comp-has-user-access-fail"), target, user);
                return false;
            }
        }

        TryComp<StorageFinishComponent>(target, out var current);
        var previous = current?.Finish ?? string.Empty;
        if (family == StorageGroup.Canister && (previous.Length == 0 || finish.Length == 0)
            && MetaData(target).EntityPrototype is { } prototype)
        {
            // The original finish is the nearest canister variant, including inherited storage shells.
            foreach (var (id, _) in Proto.EnumerateAllParents<EntityPrototype>(prototype.ID, true))
            {
                if (!StorageFinish.Catalog.TryGetValue(id, out var native) || native.Group != StorageGroup.Canister)
                    continue;

                if (previous.Length == 0)
                    previous = id;
                if (finish.Length == 0)
                    finish = id;
                break;
            }
        }

        if (previous != finish || (current?.Tint ?? Color.White) != tint)
            return true;

        if (notify)
            _popup.PopupEntity(Loc.GetString("spray-painter-storage-same"), target, user);
        return false;
    }

    private void OnStoragePainted(Entity<SprayPainterComponent> ent, ref SprayPainterStorageDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Args.Target is not { } target
            || ent.Comp.StorageMode != args.Mode || ent.Comp.StorageChoice(args.Mode) != (args.Finish, args.Tint)
            || !CanPaintStorage(ent, args.Args.User, target, args.Mode, args.Finish, args.Tint, false)
            || !TryUsePaint(ent, ent.Comp.StorageChargeCost))
            return;

        args.Handled = true;
        var finish = EnsureComp<StorageFinishComponent>(target);
        finish.Finish = args.Finish;
        finish.Tint = args.Tint;
        ShowFinish((target, finish));
        Audio.PlayPvs(ent.Comp.SpraySound, ent);
        _adminLog.Add(LogType.Action, LogImpact.Low, $"{ToPrettyString(args.Args.User):user} painted {ToPrettyString(target):target} {args.Finish} {args.Tint.ToHexNoAlpha()}");
    }

    private void OnFinishStartup(Entity<StorageFinishComponent> ent, ref ComponentStartup args) => ShowFinish(ent);

    private void ShowFinish(Entity<StorageFinishComponent> ent)
    {
        Appearance.SetData(ent, StorageVisuals.PaintFinish, ent.Comp.Finish);
        Appearance.SetData(ent, StorageVisuals.PaintTint, ent.Comp.Tint);
    }

    private void OnVehicleInteract(Entity<VehiclePaintComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !TryComp<SprayPainterComponent>(args.Used, out var painter))
            return;

        args.Handled = true;
        if (painter.VehicleColor is not { } tint)
        {
            _popup.PopupEntity(Loc.GetString("spray-painter-vehicle-unset"), ent, args.User);
            return;
        }

        if (ent.Comp.Tint == tint)
        {
            _popup.PopupEntity(Loc.GetString("spray-painter-vehicle-same"), ent, args.User);
            return;
        }

        if (!HasPaint(args.Used, painter.VehicleChargeCost, args.User, predicted: false))
            return;

        DoAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, painter.VehicleSprayTime,
            new PaintVehicleDoAfterEvent { Tint = tint }, args.Used, target: ent, used: args.Used)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        });
    }

    private void OnVehiclePainted(Entity<SprayPainterComponent> ent, ref PaintVehicleDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Args.Target is not { } target ||
            !TryComp<VehiclePaintComponent>(target, out var paint) || paint.Tint == args.Tint ||
            !TryUsePaint(ent, ent.Comp.VehicleChargeCost))
            return;

        args.Handled = true;
        paint.Tint = args.Tint;
        Dirty(target, paint);
        Audio.PlayPvs(ent.Comp.SpraySound, ent);
    }
    // SCM-end

    private void OnPipeDoAfter(Entity<SprayPainterComponent> ent, ref SprayPainterPipeDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled)
            return;

        if (args.Args.Target is not {} target)
            return;

        if (!TryComp<AtmosPipeColorComponent>(target, out var color))
            return;

        // SCM-start
        if (!TryPipeColor(ent.Comp, color, out var selected) || selected != args.Color
            || color.Color == args.Color || Hands.GetActiveItem(args.Args.User) != ent.Owner
            || !Interaction.InRangeUnobstructed(args.Args.User, target)
            || !TryUsePaint(ent, ent.Comp.PipeChargeCost))
            return;
        // SCM-end

        Audio.PlayPvs(ent.Comp.SpraySound, ent);

        // SCM-start
        color.OriginalPaintColor ??= color.Color;
        if (args.Color == color.OriginalPaintColor)
            color.OriginalPaintColor = null;
        _pipeColor.SetColor(target, color, args.Color);
        // SCM-end

        args.Handled = true;
    }

    // SCM-start
    private static bool TryPipeColor(SprayPainterComponent painter, AtmosPipeColorComponent pipe, out Color color)
    {
        if (!painter.RestorePipe)
            return painter.TryGetPaintColor(painter.PickedColor, out color);

        color = pipe.OriginalPaintColor ?? pipe.Color;
        return true;
    }
    // SCM-end

    private void OnPipeInteract(Entity<AtmosPipeColorComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        // SCM-start
        if (!TryComp<SprayPainterComponent>(args.Used, out var painter)
            || !TryPipeColor(painter, ent.Comp, out var color))
            return;

        if (ent.Comp.Color == color)
        {
            args.Handled = true;
            _popup.PopupEntity(Loc.GetString("spray-painter-pipe-same"), ent, args.User);
            return;
        }

        if (!HasPaint(args.Used, painter.PipeChargeCost, args.User, predicted: false))
        {
            args.Handled = true;
            return;
        }
        // SCM-end

        var doAfterEventArgs = new DoAfterArgs(EntityManager, args.User, painter.PipeSprayTime, new SprayPainterPipeDoAfterEvent(color), args.Used, target: ent, used: args.Used)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            // multiple pipes can be sprayed at once just not the same one
            DuplicateCondition = DuplicateConditions.SameTarget,
            NeedHand = true,
        };

        args.Handled = DoAfter.TryStartDoAfter(doAfterEventArgs);
    }
}
