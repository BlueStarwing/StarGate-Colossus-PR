using Content.Server.Storage.Components;
using Content.Shared.Materials;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;
using Content.Shared.Whitelist; // Mono
using Content.Shared.Examine;   // Frontier
using Content.Shared.Hands.Components;  // Frontier
using Content.Shared.Verbs;     // Frontier
using Robust.Shared.Utility;    // Frontier
// SCM-start
using Content.Shared._SCM.Materials;
using Content.Shared.Materials.OreSilo;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Power.Generator;
using Content.Shared.Xenoborgs.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Network;
using Robust.Shared.Random;
// SCM-end

namespace Content.Shared.Storage.EntitySystems;

/// <summary>
/// <see cref="MaterialStorageMagnetPickupComponent"/>
/// </summary>
public sealed partial class MaterialStorageMagnetPickupSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedMaterialStorageSystem _storage = default!;
    // SCM-start
    [Dependency] private INetManager _net = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedPowerReceiverSystem _power = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    // SCM-end

    private static readonly TimeSpan ScanDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan IdleScanDelay = TimeSpan.FromSeconds(1.5); // SCM
    private const int MaxEntitiesToInsert = 15; // Mono

    // SCM-start
    private readonly HashSet<Entity<MaterialComponent>> _nearby = new();
    private readonly HashSet<EntityUid> _fixtures = new();
    private EntityQuery<MaterialComponent> _materials;
    // SCM-end
    private readonly HashSet<string> _popups = new(); // SCM
    private EntityQuery<PhysicsComponent> _physicsQuery;

    public override void Initialize()
    {
        base.Initialize();
        _physicsQuery = GetEntityQuery<PhysicsComponent>();
        _materials = GetEntityQuery<MaterialComponent>(); // SCM
        SubscribeLocalEvent<MaterialStorageMagnetPickupComponent, MapInitEvent>(OnMagnetMapInit);
        SubscribeLocalEvent<MaterialStorageMagnetPickupComponent, ExaminedEvent>(OnExamined);  // Frontier
        SubscribeLocalEvent<MaterialStorageMagnetPickupComponent, GetVerbsEvent<AlternativeVerb>>(AddToggleMagnetVerb);    // Frontier
    }


    private void OnMagnetMapInit(EntityUid uid, MaterialStorageMagnetPickupComponent component, MapInitEvent args)
    {
        component.NextScan = _timing.CurTime + _random.NextFloat() * ScanDelay; // SCM: + _random.NextFloat() * ScanDelay
    }

    // Frontier, used to add the magnet toggle to the context menu
    private void AddToggleMagnetVerb(EntityUid uid, MaterialStorageMagnetPickupComponent component, GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        if (!HasComp<HandsComponent>(args.User))
            return;

        AlternativeVerb verb = new()
        {
            Act = () =>
            {
                ToggleMagnet(uid, component);
            },
            Icon = new SpriteSpecifier.Texture(new("/Textures/Interface/VerbIcons/Spare/poweronoff.svg.192dpi.png")),
            Text = Loc.GetString("magnet-pickup-component-toggle-verb"),
            Priority = 3
        };

        args.Verbs.Add(verb);
    }

    // Frontier, used to show the magnet state on examination
    private void OnExamined(EntityUid uid, MaterialStorageMagnetPickupComponent component, ExaminedEvent args)
    {
        args.PushMarkup(Loc.GetString("magnet-pickup-component-on-examine-main",
                        ("stateText", Loc.GetString(component.MagnetEnabled
                        ? "magnet-pickup-component-magnet-on"
                        : "magnet-pickup-component-magnet-off"))));
    }

    // Frontier, used to toggle the magnet on the ore bag/box
    public bool ToggleMagnet(EntityUid uid, MaterialStorageMagnetPickupComponent comp)
    {
        comp.MagnetEnabled = !comp.MagnetEnabled;

        if (comp.MagnetEnabled) // SCM
            comp.NextScan = _timing.CurTime; // SCM

        return comp.MagnetEnabled;
    }

    // SCM-start
    private void FindMaterials(EntityUid uid, TransformComponent xform, float range)
    {
        const LookupFlags flags = LookupFlags.Dynamic | LookupFlags.Sundries;
        _nearby.Clear();
        var materialCount = Count<MaterialComponent>();
        if (materialCount == 0)
            return;

        var center = _transform.GetMapCoordinates(uid, xform);

        // The typed query tests centers first when the component count is no larger
        // than the search box area. In that case search fixtures so edge hits still count.
        if (materialCount > 4f * range * range)
        {
            _lookup.GetEntitiesInRange(center, range, _nearby, flags);
            return;
        }

        _fixtures.Clear();
        _lookup.GetEntitiesInRange(center.MapId, center.Position, range, _fixtures, flags);
        foreach (var near in _fixtures)
        {
            if (_materials.TryComp(near, out var material))
                _nearby.Add((near, material));
        }
    }
    // SCM-end

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_net.IsClient) // SCM
            return; // SCM

        // SCM-start
        if (_timing.CurTick.Value % 3 != 0)
            return;
        // SCM-end

        var query = EntityQueryEnumerator<MaterialStorageMagnetPickupComponent, MaterialStorageComponent, TransformComponent>();
        var currentTime = _timing.CurTime;

        while (query.MoveNext(out var uid, out var comp, out var storage, out var xform))
        {
            if (comp.NextScan > currentTime) // Reversed - Mono
                continue;

            comp.NextScan = currentTime + IdleScanDelay; // Mono: no need to rerun if built late in-round // SCM: ScanDelay > IdleScanDelay

            // Frontier - magnet disabled
            if (!comp.MagnetEnabled || !_power.IsPowered(uid)) // SCM: || !_power.IsPowered(uid)
                continue;

            var parentUid = xform.ParentUid;
            var count = 0; // Mono

            // SCM-start
            FindMaterials(uid, xform, comp.Range);
            if (_nearby.Count == 0)
                continue;

            var stationary = !HasComp<PortableGeneratorComponent>(uid) && !HasComp<MothershipCoreComponent>(uid);
            var scan = new SharedMaterialStorageSystem.MagnetScan(_storage, xform.GridUid);
            var isSilo = HasComp<OreSiloComponent>(uid);
            _popups.Clear();

            foreach (var (near, material) in _nearby)
            // SCM-end
            {
                if (count >= MaxEntitiesToInsert) // Mono
                    break;

                if (near == uid || near == parentUid) // SCM: near == uid ||
                    continue;

                if (!_physicsQuery.TryGetComponent(near, out var physics) || physics.BodyStatus != BodyStatus.OnGround)
                    continue;

                if (stationary && !scan.CanTake(near, Transform(near))) // SCM
                    continue; // SCM

                // SCM-start: insertion deletes the source before it returns.
                SiloMagnetDepositEvent deposit = default;
                string? popup = null;
                if (isSilo)
                {
                    deposit = TryComp<StackComponent>(near, out var stack)
                        ? new(stack.StackTypeId, null, stack.Count)
                        : new(null, MetaData(near).EntityName, 1);
                }
                else
                    popup = Loc.GetString("machine-insert-item", ("user", uid), ("machine", uid), ("item", near));

                if (!_storage.TryInsertMaterialEntity(uid, near, uid, storage, material)) // SCM: + material
                    continue;

                if (isSilo)
                    RaiseLocalEvent(uid, ref deposit);
                else if (popup != null && _popups.Add(popup))
                    _popup.PopupEntity(popup, uid);
                // SCM-end

                count++; // Mono
            }

            // SCM-start
            if (count == 0)
                continue;

            comp.NextScan = currentTime + ScanDelay;
            _audio.PlayPvs(storage.InsertingSound, uid);
            // SCM-end
        }
    }
}
