using Content.Shared.Foldable;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Tools.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._SCM.Barricades;

public sealed partial class EdgeBarricadeSystem : EntitySystem
{
    [Dependency] private FoldableSystem _foldable = default!;
    [Dependency] private WeldableSystem _weldable = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private INetManager _net = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<BarricadeKitComponent, UseInHandEvent>(OnUse);
        SubscribeLocalEvent<BarricadeKitComponent, AfterInteractEvent>(OnClick);
        SubscribeLocalEvent<EdgeBarricadeComponent, InteractHandEvent>(OnHand);
        SubscribeLocalEvent<EdgeBarricadeComponent, FoldAttemptEvent>(OnFoldAttempt);
        SubscribeLocalEvent<EdgeBarricadeComponent, WeldableAttemptEvent>(OnWeldAttempt);
        SubscribeLocalEvent<EdgeBarricadeComponent, FoldedEvent>(OnFolded);
    }

    private void OnHand(Entity<EdgeBarricadeComponent> ent, ref InteractHandEvent args)
    {
        if (args.Handled || !TryComp<FoldableComponent>(ent, out var foldable))
            return;

        args.Handled = true;
        if (_weldable.IsWelded(ent))
            _popup.PopupClient(Loc.GetString("scm-barricade-welded"), ent, args.User);
        else
            _foldable.TryToggleFold(ent, foldable);
    }

    private void OnFoldAttempt(Entity<EdgeBarricadeComponent> ent, ref FoldAttemptEvent args)
    {
        if (_weldable.IsWelded(ent))
            args.Cancelled = true;
    }

    private void OnWeldAttempt(Entity<EdgeBarricadeComponent> ent, ref WeldableAttemptEvent args)
    {
        if (_foldable.IsFolded(ent))
            args.Cancel();
    }

    private void OnFolded(Entity<EdgeBarricadeComponent> ent, ref FoldedEvent args)
    {
        _physics.SetCanCollide(ent, !args.IsFolded);
    }

    private void OnUse(Entity<BarricadeKitComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        Deploy(ent, args.User, null);
    }

    private void OnClick(Entity<BarricadeKitComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach)
            return;

        args.Handled = true;
        Deploy(ent, args.User, args.ClickLocation);
    }

    private void Deploy(Entity<BarricadeKitComponent> ent, EntityUid user, EntityCoordinates? cursor)
    {
        var xform = Transform(user);
        if (TerminatingOrDeleted(ent) || EntityManager.IsQueuedForDeletion(ent) || xform.GridUid is not { } grid ||
            !TryComp<MapGridComponent>(grid, out var map))
            return;

        var pos = _transform.WithEntityId(xform.Coordinates, grid);
        var center = _map.GridTileToLocal(grid, map, _map.TileIndicesFor(grid, map, pos));
        var angle = _transform.GetWorldRotation(xform) - _transform.GetWorldRotation(grid);
        if (cursor is { } click)
        {
            var delta = _transform.WithEntityId(click, grid).Position - pos.Position;
            if (delta.LengthSquared() > 0.0001f)
                angle = delta.ToWorldAngle();
        }

        var direction = angle.GetCardinalDir();
        if (!CanPlace(center, direction))
        {
            _popup.PopupClient(Loc.GetString("scm-barricade-blocked"), user, user);
            return;
        }

        if (_net.IsServer)
        {
            SpawnAttachedTo(ent.Comp.Barricade, center, rotation: direction.ToAngle());
            QueueDel(ent);
        }
    }

    public bool CanPlace(EntityCoordinates location, Direction direction)
    {
        if (direction is not (Direction.South or Direction.North or Direction.East or Direction.West) ||
            !TryComp<MapGridComponent>(location.EntityId, out var grid) ||
            !_map.TryGetTileRef(location.EntityId, grid, location, out var tile) ||
            (location.Position - _turf.GetTileCenter(tile).Position).LengthSquared() > 0.0001f ||
            _turf.IsSpace(tile) || !_turf.GetContentTileDefinition(tile).Sturdy)
            return false;

        // Two neighbouring tiles share a physical edge. Lowering a section does not free it.
        var entities = _map.GetAnchoredEntities(tile.GridUid, grid, tile.GridIndices);
        while (entities.MoveNext(out var uid))
        {
            if (HasComp<EdgeBarricadeComponent>(uid))
            {
                if (Transform(uid.Value).LocalRotation.GetCardinalDir() == direction)
                    return false;
            }
            else if (TryComp<PhysicsComponent>(uid, out var body) && body.CanCollide && body.Hard &&
                     (body.CollisionLayer & (int) CollisionGroup.Impassable) != 0)
                return false;
        }

        var across = _map.GetAnchoredEntities(tile.GridUid, grid, tile.GridIndices + direction.ToIntVec());
        while (across.MoveNext(out var uid))
        {
            if (HasComp<EdgeBarricadeComponent>(uid) &&
                Transform(uid.Value).LocalRotation.GetCardinalDir() == direction.GetOpposite())
                return false;
        }

        return true;
    }
}
