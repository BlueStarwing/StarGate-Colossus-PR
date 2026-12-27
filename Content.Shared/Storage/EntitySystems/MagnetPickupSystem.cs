using Content.Shared.Storage.Components; // Frontier: Server<Shared
using Content.Shared.Examine;
using Content.Shared.Hands.Components;
using Content.Shared.Item.ItemToggle; // DeltaV
using Content.Shared.Whitelist;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Content.Shared.Item; // Frontier
using Content.Shared.Verbs; // Frontier
// SCM-start
using Content.Shared.Stacks;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
// SCM-end

namespace Content.Shared.Storage.EntitySystems;

/// <summary>
/// <see cref="MagnetPickupComponent"/>
/// </summary>
public sealed partial class MagnetPickupSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private ItemToggleSystem _toggle = default!; // DeltaV
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedStorageSystem _storage = default!;
    [Dependency] private EntityWhitelistSystem _whitelistSystem = default!;
    [Dependency] private SharedItemSystem _item = default!; // Frontier
    // SCM-start
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedStackSystem _stacks = default!;
    // SCM-end


    private static readonly TimeSpan ScanDelay = TimeSpan.FromSeconds(1);
    private const int MaxEntitiesToInsert = 15; // Frontier

    // SCM-start
    private readonly HashSet<Entity<ItemComponent>> _nearby = new();
    private readonly HashSet<EntityUid> _fixtures = new();
    private readonly HashSet<ProtoId<StackPrototype>> _openStackTypes = new();
    private EntityQuery<StorageComponent> _storageQuery;
    private EntityQuery<ItemComponent> _itemQuery;
    private EntityQuery<StackComponent> _stackQuery;
    // SCM-end
    private EntityQuery<PhysicsComponent> _physicsQuery;

    public override void Initialize()
    {
        base.Initialize();
        _physicsQuery = GetEntityQuery<PhysicsComponent>();
        // SCM-start
        _storageQuery = GetEntityQuery<StorageComponent>();
        _itemQuery = GetEntityQuery<ItemComponent>();
        _stackQuery = GetEntityQuery<StackComponent>();
        // SCM-end
        SubscribeLocalEvent<MagnetPickupComponent, MapInitEvent>(OnMagnetMapInit);
        SubscribeLocalEvent<MagnetPickupComponent, ExaminedEvent>(OnExamined); // Frontier
        SubscribeLocalEvent<MagnetPickupComponent, GetVerbsEvent<AlternativeVerb>>(AddToggleMagnetVerb); // Frontier
    }

    private void OnMagnetMapInit(EntityUid uid, MagnetPickupComponent component, MapInitEvent args)
    {
        component.NextScan = _timing.CurTime + _random.NextFloat() * ScanDelay; // SCM: + _random.NextFloat() * ScanDelay
    }


    // Frontier: togglable magnets
    private void AddToggleMagnetVerb(EntityUid uid, MagnetPickupComponent component, GetVerbsEvent<AlternativeVerb> args)
    {
        // Magnet run by other means (e.g. toggles)
        if (!component.MagnetCanBeEnabled)
            return;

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
            Priority = component.MagnetTogglePriority // Frontier: 3 < component.MagnetTogglePriority
        };

        args.Verbs.Add(verb);
    }

    // Show the magnet state on examination
    private void OnExamined(EntityUid uid, MagnetPickupComponent component, ExaminedEvent args)
    {
        // Magnet run by other means (e.g. toggles)
        if (!component.MagnetCanBeEnabled)
            return;

        args.PushMarkup(Loc.GetString("magnet-pickup-component-on-examine-main",
                        ("stateText", Loc.GetString(component.MagnetEnabled
                        ? "magnet-pickup-component-magnet-on"
                        : "magnet-pickup-component-magnet-off"))));
    }

    //Toggles the magnet on the ore bag/box
    public void ToggleMagnet(EntityUid uid, MagnetPickupComponent comp)
    {
        // Magnet run by other means (e.g. toggles)
        if (!comp.MagnetCanBeEnabled)
            return;

        comp.MagnetEnabled = !comp.MagnetEnabled;
        Dirty(uid, comp);
    }
    // End Frontier: togglable magnets

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        // SCM-start
        if (_net.IsClient || _timing.CurTick.Value % 3 != 2)
            return;

        var query = EntityQueryEnumerator<MagnetPickupComponent>();
        var currentTime = _timing.CurTime;

        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.NextScan > currentTime || !_storageQuery.TryComp(uid, out var storage))
                continue;
            // SCM-end

            comp.NextScan = currentTime + ScanDelay; // Frontier: no need to rerun if built late in-round

            // Frontier: combine DeltaV/White Dream's magnet toggle with old system
            if (comp.MagnetCanBeEnabled)
            {
                if (!comp.MagnetEnabled)
                    continue;
            }
            else
            {
                if (!_toggle.IsActivated(uid))
                    continue;
            }
            // End Frontier

            // SCM-start
            // Avoid a spatial query over a whole pile when nothing can fit.
            var freeArea = GetFreeArea(storage);
            var openStacks = freeArea <= 0 ? GetOpenStackTypes(storage) : null;
            if (openStacks is { Count: 0 })
                continue;

            var xform = Transform(uid);
            var parentUid = xform.ParentUid;
            var playedSound = false;
            var count = 0; // Frontier
            EntityCoordinates finalCoords = default;
            EntityCoordinates moverCoords = default;

            FindItems(_transform.GetMapCoordinates(uid, xform), comp.Range);

            foreach (var (near, item) in _nearby)
            // SCM-end
            {
                // Frontier: stop spamming bags
                if (count >= MaxEntitiesToInsert)
                    break;

                if (near == uid || near == parentUid) // SCM: near == uid ||
                    continue;

                if (!_physicsQuery.TryGetComponent(near, out var physics) || physics.BodyStatus != BodyStatus.OnGround)
                    continue;

                // SCM-start
                if (_whitelistSystem.IsWhitelistFail(storage.Whitelist, near) ||
                    _whitelistSystem.IsBlacklistPass(storage.Blacklist, near) ||
                    EntityManager.IsQueuedForDeletion(near))
                    continue;

                var itemSize = freeArea > 0 ? GetArea(_item.GetItemShape(item)) : 0;
                var mergeOnly = freeArea <= 0 || itemSize > freeArea;
                if (mergeOnly)
                {
                    openStacks ??= GetOpenStackTypes(storage);
                    if (freeArea <= 0 && openStacks.Count == 0)
                        break;

                    if (!_stackQuery.TryComp(near, out var stack) || !openStacks.Contains(stack.StackTypeId))
                        continue;
                }

                if (count == 0)
                {
                    finalCoords = xform.Coordinates;
                    moverCoords = _transform.GetMoverCoordinates(uid, xform);
                }
                // SCM-end

                // Count only objects we _could_ insert.
                count++;
                // End Frontier: stop spamming bags

                // TODO: Probably move this to storage somewhere when it gets cleaned up
                // TODO: This sucks but you need to fix a lot of stuff to make it better
                // the problem is that stack pickups delete the original entity, which is fine, but due to
                // game state handling we can't show a lerp animation for it.
                var nearXform = Transform(near);
                var nearMap = _transform.GetMapCoordinates(near, xform: nearXform);
                var nearCoords = _transform.ToCoordinates(moverCoords.EntityId, nearMap);

                // SCM-start
                if (!_storage.Insert(uid, near, out var stacked, out _, storageComp: storage,
                        playSound: !playedSound, mergeOnly: mergeOnly))
                    continue;

                // A merge may leave the remainder on the floor or put it in a new slot.
                if (!mergeOnly && (stacked == null || storage.StoredItems.ContainsKey(near)))
                {
                    freeArea -= itemSize;
                    openStacks = null;
                }
                else if (openStacks != null && stacked is { } target &&
                         _stackQuery.TryComp(target, out var recipient) && _stacks.GetAvailableSpace(recipient) == 0)
                    openStacks = null;
                // SCM-end

                // Play pickup animation for either the stack entity or the original entity.
                if (stacked != null)
                    _storage.PlayPickupAnimation(stacked.Value, nearCoords, finalCoords, nearXform.LocalRotation);
                else
                    _storage.PlayPickupAnimation(near, nearCoords, finalCoords, nearXform.LocalRotation);

                playedSound = true;
            }
        }
    }

    // SCM-start
    private void FindItems(MapCoordinates center, float range)
    {
        const LookupFlags flags = LookupFlags.Dynamic | LookupFlags.Sundries;
        _nearby.Clear();
        var count = Count<ItemComponent>();
        if (count > 4f * range * range)
        {
            _lookup.GetEntitiesInRange(center, range, _nearby, flags);
            return;
        }

        // Sparse typed lookups reject off-center fixtures even when they overlap the scan.
        if (count == 0)
            return;

        _fixtures.Clear();
        _lookup.GetEntitiesInRange(center.MapId, center.Position, range, _fixtures, flags);
        foreach (var near in _fixtures)
        {
            if (_itemQuery.TryComp(near, out var item))
                _nearby.Add((near, item));
        }
    }

    private int GetFreeArea(StorageComponent storage)
    {
        var free = GetArea(storage.Grid);
        var contents = storage.Container.ContainedEntities;
        for (var i = 0; i < contents.Count; i++)
        {
            if (_itemQuery.TryComp(contents[i], out var item))
                free -= GetArea(_item.GetItemShape(item));
        }

        return free;
    }

    private static int GetArea(IReadOnlyList<Box2i> shape)
    {
        // Storage uses inclusive cell bounds. Composite shapes can overlap.
        if (shape.Count != 1)
            return shape.GetArea();

        var box = shape[0];
        return box.Width < 0 || box.Height < 0 ? 0 : (box.Width + 1) * (box.Height + 1);
    }

    // Reuse the type filter while stack capacity is unchanged. Insert still validates individual merges.
    private HashSet<ProtoId<StackPrototype>> GetOpenStackTypes(StorageComponent storage)
    {
        _openStackTypes.Clear();
        var contents = storage.Container.ContainedEntities;
        for (var i = 0; i < contents.Count; i++)
        {
            if (_stackQuery.TryComp(contents[i], out var stack) && _stacks.GetAvailableSpace(stack) > 0)
                _openStackTypes.Add(stack.StackTypeId);
        }

        return _openStackTypes;
    }
    // SCM-end
}
