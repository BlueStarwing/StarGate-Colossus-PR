using System.Numerics;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Events;
using Content.Server._SCM.Shuttles; // SCM
using Content.Shared.Shuttles.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Random;

namespace Content.Server.Shuttles.Systems;

/// <summary>
/// This system prevents ships from colliding when they FTL to the same location
/// by separating them once they arrive.
///
/// When a ship completes FTL travel, this system checks if there are any other ships
/// nearby that are too close. If so, it repositions the arriving ship to a safe distance
/// in a random direction.
///
/// This solves the problem of ships "merging" together when they FTL to the same destination
/// coordinates, which can cause visual glitches, physics issues, and gameplay problems.
/// </summary>
public sealed partial class FTLAntiCollisionSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapManager = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private DockIndexSystem _dockIndex = default!; // SCM

    // How far to check for other ships
    private const float CollisionCheckRange = 30f;

    // Minimum distance to separate ships
    private const float MinimumSafeDistance = 50f;

    // Maximum attempts to find a safe position
    private const int MaxRepositionAttempts = 10;

    private EntityQuery<PhysicsComponent> _physicsQuery;
    private EntityQuery<MapGridComponent> _gridQuery;
    private EntityQuery<TransformComponent> _xformQuery;
    private EntityQuery<DockingComponent> _dockingQuery;

    public override void Initialize()
    {
        base.Initialize();

        _physicsQuery = GetEntityQuery<PhysicsComponent>();
        _gridQuery = GetEntityQuery<MapGridComponent>();
        _xformQuery = GetEntityQuery<TransformComponent>();
        _dockingQuery = GetEntityQuery<DockingComponent>();

        // Subscribe to FTL events to handle collision prevention
        SubscribeLocalEvent<FTLCompletedEvent>(OnFTLCompleted);
    }

    /// <summary>
    /// Called when a ship completes FTL travel to check for potential collisions
    /// </summary>
    private void OnFTLCompleted(ref FTLCompletedEvent ev)
    {
        var shuttle = ev.Entity;

        if (!_xformQuery.TryGetComponent(shuttle, out var xform) ||
            !_physicsQuery.TryGetComponent(shuttle, out var physics) ||
            !_gridQuery.TryGetComponent(shuttle, out var grid))
            return;

        var mapId = xform.MapID;

        // Don't process if this is a linked shuttle (those will be moved with their main shuttle)
        if (TryComp<FTLComponent>(shuttle, out var ftlComp) && ftlComp.LinkedShuttle.HasValue)
            return;

        // SCM-start: only the grids that made this jump may be repositioned together.
        var group = ev.FlightGroup ?? new HashSet<EntityUid> { shuttle };

        // Check for nearby ships
        var shuttlePosition = _transform.GetWorldPosition(shuttle);
        var shuttleAABB = grid.LocalAABB.Translated(shuttlePosition);
        var range = shuttleAABB.MaxDimension + CollisionCheckRange;

        var gridsInRange = new List<Entity<MapGridComponent>>();
        _mapManager.FindGridsIntersecting(mapId, new Box2(
            shuttlePosition - new Vector2(range, range),
            shuttlePosition + new Vector2(range, range)), ref gridsInRange);
        var tooClose = false;
        foreach (var otherGrid in gridsInRange)
        {
            if (group.Contains(otherGrid.Owner) || !_physicsQuery.HasComponent(otherGrid.Owner) ||
                !_xformQuery.TryGetComponent(otherGrid.Owner, out var otherXform))
                continue;

            if (Vector2.DistanceSquared(_transform.GetWorldPosition(otherXform), shuttlePosition) <
                MinimumSafeDistance * MinimumSafeDistance)
            {
                tooClose = true;
                break;
            }
        }

        if (!tooClose)
            return;

        // Keep the original clearance around the leader and include
        // the rotated hulls of every grid that will move with it.
        var clearance = new Vector2(shuttleAABB.Size.X + MinimumSafeDistance);
        var bounds = new Box2(shuttlePosition - clearance, shuttlePosition + clearance);
        foreach (var member in group)
        {
            if (!_xformQuery.TryGetComponent(member, out var other) || other.MapID != mapId ||
                !_gridQuery.TryGetComponent(member, out var hull))
                return;

            // A station may have docked on arrival with FTL lock off. Never pull a port off its partner.
            if (_dockIndex.DocksOn(member) is { } ports)
            {
                foreach (var port in ports)
                {
                    if (_dockingQuery.TryGetComponent(port, out var dock) && dock.DockedWith is { } partner &&
                        (!_xformQuery.TryGetComponent(partner, out var peer) ||
                         peer.GridUid is not { } gridUid || !group.Contains(gridUid)))
                        return;
                }
            }

            bounds = bounds.Union(_transform.GetWorldMatrix(other).TransformBox(hull.LocalAABB));
        }

        // Reuse the query buffer for all attempts, including the last resort.
        for (var attempt = 0; attempt <= MaxRepositionAttempts; attempt++)
        {
            var distance = MinimumSafeDistance + attempt * (attempt == MaxRepositionAttempts ? 30f : 15f);
            var offset = _random.NextAngle().ToVec() * distance;
            gridsInRange.Clear();
            if (!IsPositionClear(mapId, bounds.Translated(offset), group, gridsInRange))
                continue;

            foreach (var member in group)
            {
                if (member != shuttle)
                    _transform.SetWorldPosition(member, _transform.GetWorldPosition(member) + offset);
            }

            _transform.SetWorldPosition(shuttle, shuttlePosition + offset);
            // Log the repositioning
            Log.Info($"FTL Anti-Collision: Repositioned ship {ToPrettyString(shuttle)} to prevent collision");
            return;
        }
    }

    private bool IsPositionClear(MapId mapId, Box2 bounds, IReadOnlySet<EntityUid> moving,
        List<Entity<MapGridComponent>> candidates)
    {
        _mapManager.FindGridsIntersecting(mapId, bounds, ref candidates);
        foreach (var grid in candidates)
        {
            if (!moving.Contains(grid.Owner) && _physicsQuery.HasComponent(grid.Owner))
                return false;
        }

        return true;
    }
    // SCM-end
}
