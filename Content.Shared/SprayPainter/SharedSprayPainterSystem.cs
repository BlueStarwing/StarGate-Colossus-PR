using Content.Shared._SCM.SprayPainter; // SCM
using Content.Shared.Atmos.Piping; // SCM
using Content.Shared.Hands; // SCM
using Content.Shared.Storage; // SCM
using Content.Shared.Lock; // SCM
using Content.Shared.Charges.Components; // SCM
using Content.Shared.Wall; // SCM
using Content.Shared.Atmos.Piping.Unary.Components; // SCM
using Content.Shared.Hands.EntitySystems; // SCM
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Doors.Components;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.SprayPainter.Components;
using Content.Shared.SprayPainter.Prototypes;
using Content.Shared.Verbs; // SCM
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;
using System.Linq;

namespace Content.Shared.SprayPainter;

/// <summary>
/// System for painting airlocks using a spray painter.
/// Pipes are handled serverside since AtmosPipeColorSystem is server only.
/// </summary>
public abstract partial class SharedSprayPainterSystem : EntitySystem
{
    [Dependency] protected IPrototypeManager Proto = default!;
    [Dependency] protected SharedHandsSystem Hands = default!; // SCM
    [Dependency] protected SharedInteractionSystem Interaction = default!; // SCM
    [Dependency] private   ISharedAdminLogManager _adminLogger = default!;
    [Dependency] protected SharedAppearanceSystem Appearance = default!;
    [Dependency] protected SharedAudioSystem Audio = default!;
    [Dependency] protected SharedDoAfterSystem DoAfter = default!;
    [Dependency] private   SharedPopupSystem _popup = default!;

    public List<AirlockStyle> Styles { get; private set; } = new();
    public List<AirlockGroupPrototype> Groups { get; private set; } = new();

    private static readonly ProtoId<AirlockDepartmentsPrototype> Departments = "Departments";

    public override void Initialize()
    {
        base.Initialize();

        CacheStyles();

        SubscribeLocalEvent<SprayPainterComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<SprayPainterComponent, SprayPainterDoorDoAfterEvent>(OnDoorDoAfter);
        Subs.BuiEvents<SprayPainterComponent>(SprayPainterUiKey.Key, subs =>
        {
            subs.Event<SprayPainterSpritePickedMessage>(OnSpritePicked);
            subs.Event<SprayPainterColorPickedMessage>(OnColorPicked);
            // SCM-start
            subs.Event<SprayPainterSampleMessage>(OnSample);
            subs.Event<SprayPainterStorageMessage>(OnStorageChoice);
            subs.Event<SprayPainterRestoreMessage>(OnRestore);
            subs.Event<BoundUIClosedEvent>(OnPainterClosed);
            subs.Event<SprayPainterVehicleColorMessage>(OnVehicleColor);
            subs.Event<SprayPainterSampleDecalMessage>(OnSampleDecal);
            subs.Event<SprayPainterDrawMessage>(OnDrawMode);
            subs.Event<SprayPainterSetDecalMessage>(OnSetDecal);
            subs.Event<SprayPainterSetDecalColorMessage>(OnSetDecalColor);
            subs.Event<SprayPainterSetDecalAngleMessage>(OnSetDecalAngle);
            subs.Event<SprayPainterSetDecalSnapMessage>(OnSetDecalSnap);
            // SCM-end
        });
        SubscribeLocalEvent<SprayPainterComponent, GetVerbsEvent<AlternativeVerb>>(OnPainterGetAltVerbs); // SCM

        // SCM-start
        SubscribeLocalEvent<SprayPainterComponent, BeforeRangedInteractEvent>(OnBeforeInteract);
        SubscribeLocalEvent<SprayPainterComponent, HandDeselectedEvent>(OnDeselected);
        // SCM-end
        SubscribeLocalEvent<PaintableAirlockComponent, InteractUsingEvent>(OnAirlockInteract);

        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
    }

    private void OnMapInit(Entity<SprayPainterComponent> ent, ref MapInitEvent args)
    {
        if (ent.Comp.ColorPalette.Count == 0 || ent.Comp.TryGetPaintColor(ent.Comp.PickedColor, out _)) // SCM
            return;

        SetColor(ent, ent.Comp.ColorPalette.First().Key);
    }

    private void OnDoorDoAfter(Entity<SprayPainterComponent> ent, ref SprayPainterDoorDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled)
            return;

        if (args.Args.Target is not {} target)
            return;

        if (!TryComp<PaintableAirlockComponent>(target, out var airlock))
            return;

        // SCM-start
        if (Hands.GetActiveItem(args.Args.User) != ent.Owner
            || !Interaction.InRangeUnobstructed(args.Args.User, target)
            || ent.Comp.RestoreAirlock != args.Restore
            || !NeedsDoorPaint((target, airlock), args.Sprite, args.Tint, args.Restore)
            || !TryUsePaint(ent, ent.Comp.AirlockChargeCost))
            return;

        if (args.Restore && Appearance.TryGetData<string>(target, DoorVisuals.BaseRSI, out _))
        {
            airlock.Department = airlock.OriginalDepartment;
            airlock.OriginalDepartment = null;
            Appearance.RemoveData(target, DoorVisuals.BaseRSI);
        }
        else if (args.Sprite != null && !IsDockingDoor(airlock))
        {
            if (!Appearance.TryGetData<string>(target, DoorVisuals.BaseRSI, out _))
                airlock.OriginalDepartment = airlock.Department;
            airlock.Department = args.Department;
            Appearance.SetData(target, DoorVisuals.BaseRSI, args.Sprite);
        }

        airlock.PaintColor = args.Tint;
        Dirty(target, airlock);
        // SCM-end

        Audio.PlayPredicted(ent.Comp.SpraySound, ent, args.Args.User);
        _adminLogger.Add(LogType.Action, LogImpact.Low, $"{ToPrettyString(args.Args.User):user} painted {ToPrettyString(args.Args.Target.Value):target}");

        args.Handled = true;
    }

    #region UI messages

    private void OnColorPicked(Entity<SprayPainterComponent> ent, ref SprayPainterColorPickedMessage args)
    {
        // SCM-start
        if (Hands.GetActiveItem(args.Actor) == ent.Owner)
            SetSampling(ent, SprayPainterSampleTarget.None);
        if (args.Target is SprayPainterSampleTarget.Airlocks or SprayPainterSampleTarget.Pipes
            or SprayPainterSampleTarget.Crates or SprayPainterSampleTarget.Lockers or SprayPainterSampleTarget.Canisters)
            SetColor(ent, args.Key, args.Target);
        // SCM-end
    }

    private void OnSpritePicked(Entity<SprayPainterComponent> ent, ref SprayPainterSpritePickedMessage args)
    {
        // SCM-start
        if (args.Index is { } index)
        {
            if (index < 0 || index >= Styles.Count)
                return;

            ent.Comp.Index = index;
        }

        ent.Comp.RestoreAirlock = false;
        ent.Comp.KeepAirlockStyle = args.Index == null;
        SetSampling(ent, SprayPainterSampleTarget.None);
        Dirty(ent);
        // SCM-end
    }

    // SCM-start
    private void OnRestore(Entity<SprayPainterComponent> ent, ref SprayPainterRestoreMessage args)
    {
        if (Hands.GetActiveItem(args.Actor) != ent.Owner)
            return;

        if (args.Target == SprayPainterSampleTarget.Airlocks)
        {
            ent.Comp.KeepAirlockStyle = true;
            ent.Comp.RestoreAirlock = true;
            ent.Comp.AirlockColor = Color.White;
        }
        else if (args.Target == SprayPainterSampleTarget.Pipes)
            ent.Comp.RestorePipe = true;
        else
            return;

        SetSampling(ent, SprayPainterSampleTarget.None);
        Dirty(ent);
    }

    private void OnStorageChoice(Entity<SprayPainterComponent> ent, ref SprayPainterStorageMessage args)
    {
        if (args.Mode is not (SprayPainterSampleTarget.None or SprayPainterSampleTarget.Crates
            or SprayPainterSampleTarget.Lockers or SprayPainterSampleTarget.Canisters)
            || Hands.GetActiveItem(args.Actor) != ent.Owner)
            return;

        if (args.Finish is { } key)
        {
            if (args.Mode == SprayPainterSampleTarget.None || key.Length > 0 &&
                (!StorageFinish.Catalog.TryGetValue(key, out var style) || StorageFinish.Category(style.Group) != args.Mode))
                return;

            if (args.Mode == SprayPainterSampleTarget.Crates)
                ent.Comp.CrateFinish = key;
            else if (args.Mode == SprayPainterSampleTarget.Canisters)
                ent.Comp.CanisterFinish = key;
            else
                ent.Comp.LockerFinish = key;

            if (key.Length == 0)
                SetColor(ent, "#FFFFFF", args.Mode);
        }

        SetSampling(ent, SprayPainterSampleTarget.None);
        ent.Comp.StorageMode = args.Mode;
        ent.Comp.DecalMode = DecalPaintMode.Off;
        Dirty(ent);
    }

    private void SetColor(Entity<SprayPainterComponent> ent, string? key, SprayPainterSampleTarget mode = SprayPainterSampleTarget.Pipes)
    {
        if (!ent.Comp.TryGetPaintColor(key, out var color))
            return;

        if (mode == SprayPainterSampleTarget.Crates)
            ent.Comp.CrateColor = color;
        else if (mode == SprayPainterSampleTarget.Canisters)
            ent.Comp.CanisterColor = color;
        else if (mode == SprayPainterSampleTarget.Lockers)
            ent.Comp.LockerColor = color;
        else if (mode == SprayPainterSampleTarget.Airlocks)
        {
            if (!ent.Comp.RestoreAirlock && ent.Comp.AirlockColor == color)
                return;

            ent.Comp.RestoreAirlock = false;

            ent.Comp.AirlockColor = color;
        }
        else
        {
            if (!ent.Comp.RestorePipe && ent.Comp.PickedColor == key)
                return;

            ent.Comp.RestorePipe = false;

            ent.Comp.PickedColor = key;
        }

        Dirty(ent);
    }
    // SCM-end

    #endregion

    // SCM-start
    private void SetSampling(Entity<SprayPainterComponent> ent, SprayPainterSampleTarget mode)
    {
        if (ent.Comp.Sampling == mode)
            return;

        ent.Comp.Sampling = mode;
        Dirty(ent);
    }

    private void OnSample(Entity<SprayPainterComponent> ent, ref SprayPainterSampleMessage args)
    {
        if (Hands.GetActiveItem(args.Actor) != ent.Owner)
        {
            _popup.PopupClient(Loc.GetString("spray-painter-pipe-hold"), args.Actor, args.Actor);
            return;
        }

        if (Enum.IsDefined(args.Target))
            SetSampling(ent, args.Target);
    }

    private void OnPainterClosed(Entity<SprayPainterComponent> ent, ref BoundUIClosedEvent args)
    {
        if (Hands.GetActiveItem(args.Actor) == ent.Owner)
            SetSampling(ent, SprayPainterSampleTarget.None);
    }

    private void OnDeselected(Entity<SprayPainterComponent> ent, ref HandDeselectedEvent args)
        => SetSampling(ent, SprayPainterSampleTarget.None);

    private void OnBeforeInteract(Entity<SprayPainterComponent> ent, ref BeforeRangedInteractEvent args)
    {
        var mode = ent.Comp.Sampling;
        if (args.Handled)
            return;

        if (mode == SprayPainterSampleTarget.None)
        {
            if (ent.Comp.StorageMode != SprayPainterSampleTarget.None && !HasComp<LimitedChargesAmmoComponent>(args.Target))
            {
                // Consume before PlaceableSurface can put the tool into an open crate.
                args.Handled = true;
                if (args.CanReach && args.Target is { } storage)
                    StartStoragePaint(ent, args.User, storage);
            }
            return;
        }

        // Consume even a miss before door, floor or vehicle painting can run.
        args.Handled = true;
        SetSampling(ent, SprayPainterSampleTarget.None);
        if (!args.CanReach || args.Target is not { } target || Hands.GetActiveItem(args.User) != ent.Owner
            || !Interaction.InRangeUnobstructed(args.User, target) || !TrySample(target, out var tint))
        {
            _popup.PopupClient(Loc.GetString("spray-painter-sample-miss"), args.User, args.User);
            return;
        }

        if (mode == SprayPainterSampleTarget.Decals)
        {
            ent.Comp.SelectedDecalColor = tint;
            Dirty(ent);
        }
        else
            SetColor(ent, tint.ToHexNoAlpha(), mode);
    }

    protected StorageGroup? PaintGroup(EntityUid target)
    {
        if (MetaData(target).EntityPrototype is not { } proto || !proto.Components.ContainsKey("EntityStorage"))
            return null;

        var secure = HasComp<LockComponent>(target);
        var wall = HasComp<WallMountComponent>(target);
        // Only standard storage families with separate body and door layers are compatible.
        foreach (var (id, _) in Proto.EnumerateAllParents<EntityPrototype>(proto.ID, true))
        {
            switch (id)
            {
                case "CrateRadiation" or "CrateTrashCartJani" or "CrateBlueSpace" or "CrateCult" or "CrateShipWeaponBase"
                    or "GunSafe" or "BaseDarkPackSafe" or "ClosetCursed" or "ProjectileLocker" or "LockerBluespaceStation"
                    or "ClosetBluespace" or "ClosetBluespaceUnstable" or "NFPrisonerClosetWallOrange":
                    return null;
                case "CrateBaseSecure":
                    return secure && !wall ? StorageGroup.SecureCrate : null;
                case "CrateGenericSteel" or "CrateWood" or "CratePlastic" or "CratePlasticBiodegradable":
                case "CrateGeneric" when id == proto.ID:
                    return !secure && !wall ? StorageGroup.Crate : null;
                case "LockerBase" or "ClosetSteelBase" when !wall:
                    return secure ? StorageGroup.SecureLocker : StorageGroup.Locker;
                case "BaseWallCloset" when wall:
                    return secure ? StorageGroup.SecureWall : StorageGroup.Wall;
            }
        }

        return null;
    }

    protected virtual void StartStoragePaint(Entity<SprayPainterComponent> ent, EntityUid user, EntityUid target) { }

    private bool TrySample(EntityUid target, out Color tint)
    {
        if (TryComp<PaintableAirlockComponent>(target, out var door))
        {
            tint = door.PaintColor;
            return true;
        }

        if (HasComp<AppearanceComponent>(target) && (HasComp<GasCanisterComponent>(target) || PaintGroup(target) != null))
        {
            tint = Appearance.TryGetData<Color>(target, StorageVisuals.PaintTint, out var paint) ? paint : Color.White;
            return true;
        }

        tint = default;
        return TryComp<AppearanceComponent>(target, out var appearance)
            && Appearance.TryGetData(target, PipeColorVisuals.Color, out tint, appearance);
    }

    private static bool IsDockingDoor(PaintableAirlockComponent door)
        => door.Group.Id is "Shuttle" or "ShuttleGlass";

    private bool NeedsDoorPaint(Entity<PaintableAirlockComponent> door, string? sprite, Color tint, bool restore)
    {
        if (door.Comp.PaintColor != tint)
            return true;

        var styled = Appearance.TryGetData<string>(door, DoorVisuals.BaseRSI, out var current);
        return restore ? styled : sprite != null && !IsDockingDoor(door.Comp) && current != sprite;
    }

    private void OnVehicleColor(Entity<SprayPainterComponent> ent, ref SprayPainterVehicleColorMessage args)
    {
        Color? tint = null;
        if (args.Hex is { } hex)
        {
            if (!SprayPainterVehicleColorMessage.TryParse(hex, out var color))
                return;

            tint = color;
        }

        if (ent.Comp.VehicleColor == tint)
            return;

        ent.Comp.VehicleColor = tint;
        Dirty(ent);
    }
    // SCM-end

    private void OnAirlockInteract(Entity<PaintableAirlockComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        if (!TryComp<SprayPainterComponent>(args.Used, out var painter))
            return;

        if (!HasPaint(args.Used, painter.AirlockChargeCost, args.User)) // SCM
        {
            args.Handled = true;
            return;
        }

        // SCM-start
        string? sprite = null;
        string? department = null;
        if (!painter.KeepAirlockStyle && !IsDockingDoor(ent.Comp))
        {
            if (painter.Index < 0 || painter.Index >= Styles.Count)
                return;

            var style = Styles[painter.Index];
            var group = Proto.Index<AirlockGroupPrototype>(ent.Comp.Group);
            if (!group.StylePaths.TryGetValue(style.Name, out sprite))
            {
                args.Handled = true;
                _popup.PopupClient(Loc.GetString("spray-painter-style-not-available"), args.User, args.User);
                return;
            }

            department = style.Department;
        }

        if (!NeedsDoorPaint(ent, sprite, painter.AirlockColor, painter.RestoreAirlock))
        {
            args.Handled = true;
            _popup.PopupClient(Loc.GetString("spray-painter-door-same"), args.User, args.User);
            return;
        }

        var paint = new SprayPainterDoorDoAfterEvent(sprite, department, painter.AirlockColor, painter.RestoreAirlock);
        var doAfterEventArgs = new DoAfterArgs(EntityManager, args.User, painter.AirlockSprayTime, paint, args.Used, target: ent, used: args.Used)
        // SCM-end
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        };
        if (!DoAfter.TryStartDoAfter(doAfterEventArgs, out var id))
            return;

        args.Handled = true;

        // Log the attempt
        _adminLogger.Add(LogType.Action, LogImpact.Low, $"{ToPrettyString(args.User):user} is painting {ToPrettyString(ent):target} with {paint.Tint.ToHexNoAlpha()} ({sprite ?? "tint only"}) at {Transform(ent).Coordinates:targetlocation}"); // SCM
    }

    #region Style caching

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        OnDecalPrototypesReloaded(args); // SCM

        if (!args.WasModified<AirlockGroupPrototype>() && !args.WasModified<AirlockDepartmentsPrototype>())
            return;

        Styles.Clear();
        Groups.Clear();
        CacheStyles();

        // style index might be invalid now so check them all
        var max = Styles.Count - 1;
        var query = AllEntityQuery<SprayPainterComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Index > max)
            {
                comp.Index = max;
                Dirty(uid, comp);
            }
        }
    }

    protected virtual void CacheStyles()
    {
        // collect every style's name
        var names = new SortedSet<string>();
        foreach (var group in Proto.EnumeratePrototypes<AirlockGroupPrototype>())
        {
            Groups.Add(group);
            foreach (var style in group.StylePaths.Keys)
            {
                names.Add(style);
            }
        }

        // get their department ids too for the final style list
        var departments = Proto.Index<AirlockDepartmentsPrototype>(Departments);
        Styles.Capacity = names.Count;
        foreach (var name in names)
        {
            departments.Departments.TryGetValue(name, out var department);
            Styles.Add(new AirlockStyle(name, department));
        }
    }

    #endregion
}

public record struct AirlockStyle(string Name, string? Department);
