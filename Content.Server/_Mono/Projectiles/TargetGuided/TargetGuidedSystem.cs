using System.Numerics;
using Content.Shared.Interaction;
using Content.Shared.Projectiles;
using Content.Server._Mono.FireControl;
using Content.Shared._Mono.FireControl;
using Content.Server.Shuttles.Components; // Lua
using Robust.Server.GameObjects;
using EntityCoordinates = Robust.Shared.Map.EntityCoordinates;

namespace Content.Server._Mono.Projectiles.TargetGuided;

/// <summary>
/// Handles the logic for cursor-guided projectiles.
/// </summary>
public sealed partial class TargetGuidedSystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _transform = null!;
    [Dependency] private RotateToFaceSystem _rotateToFace = null!;
    [Dependency] private PhysicsSystem _physics = null!;
    [Dependency] private FireControlSystem _fireControl = null!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TargetGuidedComponent, ProjectileHitEvent>(OnProjectileHit);
    }

    /// <summary>
    /// Called when a guided projectile hits something.
    /// </summary>
    private void OnProjectileHit(EntityUid uid, TargetGuidedComponent component, ref ProjectileHitEvent args)
    {
        // No special handling needed after removing target seeking
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<TargetGuidedComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var guidedComp, out var xform))
        {
            // Update lifetime
            guidedComp.CurrentLifetime += frameTime;
            if (guidedComp.CurrentLifetime >= guidedComp.MaxLifetime)
            {
                QueueDel(uid);
                continue;
            }

            // Update cursor tracking time
            guidedComp.TimeSinceLastUpdate += frameTime;

            // Update time since cursor has actually moved
            guidedComp.TimeSinceLastCursorMovement += frameTime;

            // Initialize speed if needed
            if (guidedComp.CurrentSpeed < guidedComp.LaunchSpeed)
            {
                guidedComp.CurrentSpeed = guidedComp.LaunchSpeed;
            }

            // Check if we should stop guiding and just maintain current direction
            bool lostConnection = HasLostConnection(uid, guidedComp);

            // If we newly lost connection, store current direction and mark control as permanently lost
            if (lostConnection && !guidedComp.ConnectionLost)
            {
                // Record current direction when connection is first lost
                guidedComp.FixedDirection = _transform.GetWorldRotation(xform);
                guidedComp.ConnectionLost = true;
                guidedComp.ControlPermanentlyLost = true;
            }

            // SCM-start
            var braking = !guidedComp.ControlPermanentlyLost && guidedComp.TargetPosition.HasValue &&
                          GuideToTarget(uid, guidedComp, xform, frameTime);
            var step = guidedComp.Acceleration * frameTime;
            guidedComp.CurrentSpeed = braking
                ? MathF.Max(guidedComp.LaunchSpeed, guidedComp.CurrentSpeed - step)
                : MathF.Min(guidedComp.MaxSpeed, guidedComp.CurrentSpeed + step);
            // SCM-end

            // Apply velocity in the appropriate direction
            if (guidedComp.ControlPermanentlyLost && guidedComp.FixedDirection.HasValue)
            {
                // Use the fixed direction when control is permanently lost
                _physics.SetLinearVelocity(uid, guidedComp.FixedDirection.Value.ToWorldVec() * guidedComp.CurrentSpeed);

                // Also set the transform rotation to match the fixed direction to prevent visual stuttering
                _transform.SetWorldRotation(xform, guidedComp.FixedDirection.Value);
            }
            else
            {
                // Normal operation - use current rotation
                _physics.SetLinearVelocity(uid, _transform.GetWorldRotation(xform).ToWorldVec() * guidedComp.CurrentSpeed);
            }
        }
    }

    /// <summary>
    /// Sets the target position for a guided projectile.
    /// </summary>
    public void SetTargetPosition(EntityUid uid, EntityCoordinates coordinates, TargetGuidedComponent? component = null)
    {
        if (!Resolve(uid, ref component))
            return;

        // If control has been permanently lost, ignore new targeting commands
        if (component.ControlPermanentlyLost)
            return;

        // Store the previous position to check if it's changed
        component.PreviousCursorPosition = component.TargetPosition;

        // SCM-start
        if (component.TargetPosition is { } previous && previous != coordinates)
        {
            // A shared parent preserves distances, even when the grid moves or rotates.
            const float threshold = 0.1f;
            if (previous.EntityId == coordinates.EntityId)
            {
                if (Vector2.DistanceSquared(previous.Position, coordinates.Position) > threshold * threshold)
                    component.TimeSinceLastCursorMovement = 0f;
            }
            else
            {
                var currentMapPos = _transform.ToMapCoordinates(coordinates);
                var previousMapPos = _transform.ToMapCoordinates(previous);
                if (currentMapPos.MapId != previousMapPos.MapId ||
                    Vector2.DistanceSquared(currentMapPos.Position, previousMapPos.Position) > threshold * threshold)
                    component.TimeSinceLastCursorMovement = 0f;
            }
        }
        // SCM-end

        // Always reset the update time as we're receiving input
        component.TimeSinceLastUpdate = 0f;
        component.TargetPosition = coordinates;
    }

    /// <summary>
    /// Guides the projectile toward its target position.
    /// </summary>
    // SCM-start
    private bool GuideToTarget(EntityUid uid, TargetGuidedComponent guidedComp, TransformComponent xform, float frameTime)
    {
        if (guidedComp.TargetPosition is not { } target)
            return false;

        var targetPos = _transform.ToMapCoordinates(target);
        var missilePos = _transform.ToMapCoordinates(xform.Coordinates);
        if (targetPos.MapId != missilePos.MapId)
            return false;

        var offset = targetPos.Position - missilePos.Position;
        var distance = offset.Length();
        if (distance < 0.001f)
            return false;

        if (guidedComp.LockVelocity != Vector2.Zero)
        {
            var travel = distance / MathF.Max(1f, guidedComp.CurrentSpeed);
            offset += guidedComp.LockVelocity * MathF.Min(travel, 1f);
        }

        var angle = offset.ToWorldAngle();
        var rate = guidedComp.TurnRate?.Theta ?? MathF.Tau;
        // Ease off on tight turns after a miss instead of circling at full speed.
        var braking = rate > 0 && distance * rate < 2 * guidedComp.CurrentSpeed &&
                      Math.Abs(Angle.ShortestDistance(_transform.GetWorldRotation(xform), angle).Theta) > 0.4;
        _rotateToFace.TryRotateTo(uid, angle, frameTime, new Angle(MathF.Tau), rate, xform);
        return braking;
    }
    // SCM-end

    /// <summary>
    /// Determines if the missile has lost connection to its controlling console.
    /// When connection is lost, the missile should maintain its current direction.
    /// </summary>
    private bool HasLostConnection(EntityUid uid, TargetGuidedComponent component)
    {
        // Check if cursor hasn't been updated for too long (console closed/UI not active)
        if (component.TimeSinceLastUpdate > component.FallbackTime)
            return true;

        // Check if cursor hasn't moved for too long
        if (component.TimeSinceLastCursorMovement > component.FallbackTime)
            return true;

        // Check if controlling console still exists
        if (component.ControllingConsole.HasValue)
        {
            if (!Exists(component.ControllingConsole.Value))
                return true;

// Lua-start: a shuttle console guides while its grid still has fire control
            if (HasComp<ShuttleConsoleComponent>(component.ControllingConsole.Value))
                return !_fireControl.TryGetShuttleConsoleServer(component.ControllingConsole.Value, out _, out _);
// Lua-end

            // Check if console is still powered/functioning
            if (!TryComp<FireControlConsoleComponent>(component.ControllingConsole.Value, out var console) ||
                console.ConnectedServer == null)
                return true;
        }

        return false;
    }
}
