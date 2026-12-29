// SCM-start
using Content.Server._SCM.Shuttles;
using System.Numerics;
using Content.Shared._SCM.Shuttles.Events;
using Robust.Shared.Map;
// SCM-end
using Content.Server._Mono.Projectiles.TargetGuided;
using Content.Shared._Mono.FireControl;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Shuttles.Components;
using EntityCoordinates = Robust.Shared.Map.EntityCoordinates;

namespace Content.Server._Mono.FireControl;

public sealed partial class FireControlSystem
{
    [Dependency] private TargetGuidedSystem _targetGuided = null!;

    /// <summary>
    /// List of active guided missiles that need cursor position updates
    /// </summary>
    private readonly HashSet<EntityUid> _activeMissiles = new();
    private readonly HashSet<EntityUid> _activeConsoles = new(); // SCM

    /// <summary>
    /// Map of console entities to their current mouse positions
    /// </summary>
    private readonly Dictionary<EntityUid, EntityCoordinates> _consoleMousePositions = new();

    /// <summary>
    /// Registers handlers for events related to target guided projectiles.
    /// </summary>
    private void InitializeTargetGuided()
    {
        SubscribeLocalEvent<GunComponent, AmmoShotEvent>(OnTargetGuidedShot);
        SubscribeLocalEvent<TargetGuidedComponent, ComponentShutdown>(OnGuidedMissileShutdown);
        // Track fire messages to update cursor positions
        SubscribeLocalEvent<FireControlConsoleComponent, FireControlConsoleFireEvent>(OnConsoleFireEvent);
    }

    /// <summary>
    /// Track console fire events to update cursor positions
    /// </summary>
    private void OnConsoleFireEvent(EntityUid uid, FireControlConsoleComponent component, FireControlConsoleFireEvent args)
    {
        // Store the current mouse position for this console
        _consoleMousePositions[uid] = GetCoordinates(args.Coordinates);
    }

    /// <summary>
    /// Subscribed to AmmoShotEvent to check for and configure guided projectiles.
    /// </summary>
    private void OnTargetGuidedShot(EntityUid uid, GunComponent component, AmmoShotEvent args)
    {
        if (args.FiredProjectiles.Count == 0)
            return;

        // Get the shooter entity
        EntityUid? shooter = null;
        if (TryComp<ProjectileComponent>(args.FiredProjectiles[0], out var projectileComp))
        {
            shooter = projectileComp.Shooter;
        }

        // We need to get the target coordinates from the gun component
        var targetCoords = component.ShootCoordinates;
        if (!targetCoords.HasValue || !targetCoords.Value.IsValid(EntityManager))
            return;

        // Find the controlling console for position updates if this is a fire controllable
        EntityUid? controllingConsole = null;
// Lua-start: weapons last fired from a shuttle console follow its cursor
        if (TryGetShuttleConsoleGuidance(uid, targetCoords.Value, out var shuttleConsole))
            controllingConsole = shuttleConsole;
        else
// Lua-end
        if (TryComp<FireControllableComponent>(uid, out var fireControllable) &&
            fireControllable.ControllingServer != null)
        {
            // Find the active console that fired this
            var query = EntityQueryEnumerator<FireControlConsoleComponent>();
            while (query.MoveNext(out var consoleUid, out var console))
            {
                if (console.ConnectedServer == fireControllable.ControllingServer)
                {
                    controllingConsole = consoleUid;

                    // Store initial cursor position if we're seeing it for the first time
                    if (!_consoleMousePositions.ContainsKey(consoleUid))
                    {
                        _consoleMousePositions[consoleUid] = targetCoords.Value;
                    }

                    break;
                }
            }
        }

        foreach (var projectileUid in args.FiredProjectiles)
        {
            if (!TryComp<TargetGuidedComponent>(projectileUid, out var guidedComp))
                continue;

            // If firing ship is in FTL, missile won't have guidance
            if (ShooterInFtl(shooter)) // SCM
                continue;

            // Set up initial target for guided missile
            guidedComp.TargetPosition = targetCoords.Value;

            // Add to our tracking list for cursor position updates
            _activeMissiles.Add(projectileUid);

            // Record the console this was fired from for position updates
            if (controllingConsole.HasValue)
            {
                guidedComp.ControllingConsole = controllingConsole;
            }
        }
    }

    // SCM-start
    [Dependency] private RadarIdentificationSystem _identification = default!;

    private readonly Dictionary<EntityUid, SCMMissileLock> _missileLocks = new();
    private TimeSpan _nextLockCheck;

    private readonly record struct SCMMissileLock(EntityUid Actor, EntityUid Grid, EntityCoordinates Aim, Vector2 Velocity);

    public void ClearMissileLock(EntityUid console, EntityUid actor)
    {
        if (_missileLocks.TryGetValue(console, out var current) && current.Actor == actor)
            _missileLocks.Remove(console);
    }

    public void SetMissileLock(EntityUid console, EntityUid actor, NetEntity? target)
    {
        ClearMissileLock(console, actor);
        if (target == null)
            return;

        if (TryGetEntity(target, out var grid) &&
            !_missileLocks.ContainsKey(console) &&
            TryMissileAim(console, actor, grid.Value, out var aim))
        {
            _missileLocks[console] = new(actor, grid.Value, aim, _physics.GetMapLinearVelocity(grid.Value));
        }
        else
            target = null;

        _ui.ServerSendUiMessage(console, ShuttleConsoleUiKey.Key, new SCMShuttleMissileLockMessage(target), actor);
    }

    private bool TryMissileAim(EntityUid console, EntityUid actor, EntityUid grid, out EntityCoordinates aim)
    {
        aim = default;
        if (TerminatingOrDeleted(grid) || TerminatingOrDeleted(actor) ||
            ShooterInFtl(console) || HasComp<FTLComponent>(grid) ||
            !TryGetShuttleConsoleServer(console, out _, out _) ||
            !_identification.CanTarget(console, grid, actor))
            return false;

        // Snapshot the center in map space so a deleted grid cannot invalidate the last aim.
        aim = _xform.ToCoordinates(new MapCoordinates(_identification.GetCenter(grid), Transform(grid).MapID));
        return true;
    }

    private void UpdateMissileLocks()
    {
        if (_missileLocks.Count == 0 || _timing.CurTime < _nextLockCheck)
            return;

        _nextLockCheck = _timing.CurTime + TimeSpan.FromSeconds(0.1);
        foreach (var (console, current) in _missileLocks)
        {
            if (TerminatingOrDeleted(console) || !_ui.IsUiOpen(console, ShuttleConsoleUiKey.Key, current.Actor))
                _missileLocks.Remove(console);
            else if (TryMissileAim(console, current.Actor, current.Grid, out var aim))
                _missileLocks[console] = current with { Aim = aim, Velocity = _physics.GetMapLinearVelocity(current.Grid) };
            else
            {
                _missileLocks.Remove(console);
                _ui.ServerSendUiMessage(console, ShuttleConsoleUiKey.Key, new SCMShuttleMissileLockMessage(null), current.Actor);
            }
        }
    }

    private bool ShooterInFtl(EntityUid? shooter)
    {
        return TryComp<TransformComponent>(shooter, out var transform) &&
               HasComp<FTLComponent>(transform.GridUid);
    }
    // SCM-end

    /// <summary>
    /// Cleanup guided missiles when they're destroyed
    /// </summary>
    private void OnGuidedMissileShutdown(EntityUid uid, TargetGuidedComponent component, ComponentShutdown args)
    {
        _activeMissiles.Remove(uid);
    }

    /// <summary>
    /// Updates the cursor position for any tracking missiles from a given console
    /// </summary>
    public void OnGuidanceUpdate(EntityUid consoleUid, EntityCoordinates targetCoordinates)
    {
        // Store the updated position for this console
        _consoleMousePositions[consoleUid] = targetCoordinates;
        // SCM-start
        if (_missileLocks.ContainsKey(consoleUid))
            return;
        // SCM-end

        // Update any active missiles being controlled by this console
        foreach (var missile in _activeMissiles)
        {
            if (!TryComp<TargetGuidedComponent>(missile, out var guidedComp))
                continue;

            if (guidedComp.ControllingConsole != consoleUid)
                continue;

            // Don't update position if the missile's ship is in FTL
            if (TryComp<ProjectileComponent>(missile, out var projectileComp) &&
                ShooterInFtl(projectileComp.Shooter)) // SCM
            {
                continue;
            }

            guidedComp.TargetPosition = targetCoordinates;
        }
    }

    /// <summary>
    /// Helper method to get the current position of a specific console
    /// </summary>
    public EntityCoordinates? GetConsolePosition(EntityUid consoleUid)
    {
        if (_consoleMousePositions.TryGetValue(consoleUid, out var coords))
            return coords;

        return null;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        UpdatePendingConsoleUi(); // SCM
        UpdateMissileLocks(); // SCM
        UpdatePendingShuttleConsoles(); // Lua

// SCM-start:
        if (_activeMissiles.Count == 0 && _consoleMousePositions.Count == 0)
            return;

        if (_activeMissiles.Count == 0)
        {
            _consoleMousePositions.Clear();
            return;
        }
// SCM-end.

        // SCM-start
        _activeConsoles.Clear();
        foreach (var missileUid in _activeMissiles)
        {
            if (!TryComp<TargetGuidedComponent>(missileUid, out var guidedComp) ||
                !guidedComp.ControllingConsole.HasValue)
                continue;

            // Get the controlling console
            var consoleUid = guidedComp.ControllingConsole.Value;
            _activeConsoles.Add(consoleUid);
            if (guidedComp.ControlPermanentlyLost)
                continue;

            guidedComp.LockVelocity = Vector2.Zero;
            EntityCoordinates mousePosition;
            if (_missileLocks.TryGetValue(consoleUid, out var current))
            {
                mousePosition = current.Aim;
                guidedComp.LockVelocity = current.Velocity;
                guidedComp.TimeSinceLastCursorMovement = 0f;
            }
            else if (!_consoleMousePositions.TryGetValue(consoleUid, out mousePosition))
                continue;
            // SCM-end

            // Don't update position if the missile's ship is in FTL
            if (TryComp<ProjectileComponent>(missileUid, out var projectileComp) &&
                ShooterInFtl(projectileComp.Shooter)) // SCM
            {
                continue;
            }

            // Update the missile's target to the console's current mouse position
            _targetGuided.SetTargetPosition(missileUid, mousePosition, guidedComp); // SCM
        }

        // Clean up any console positions for consoles that no longer exist or have no active missiles
        CleanupConsolePositions();
    }

    /// <summary>
    /// Remove any console positions that no longer have active missiles
    /// </summary>
    private void CleanupConsolePositions()
    {
        // SCM-start
        foreach (var consoleUid in _consoleMousePositions.Keys)
        {
            if (!_activeConsoles.Contains(consoleUid) || !Exists(consoleUid))
            {
                _consoleMousePositions.Remove(consoleUid);
            }
        }
        // SCM-end
    }
}
