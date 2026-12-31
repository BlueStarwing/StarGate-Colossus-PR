// SCM-start
using Content.Server._SCM.Shuttles;
using Content.Server._Mono.Projectiles.TargetSeeking;
using Content.Shared._SCM.Shuttles.Events;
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
        // SCM-start
        UpdatesBefore.Add(typeof(TargetSeekingSystem));
        SubscribeLocalEvent<FireControlConsoleComponent, SCMShuttleMissileLockMessage>(
            (uid, _, msg) => SetMissileLock(uid, msg.Actor, msg.Grid));
        // SCM-end
        UpdatesBefore.Add(typeof(TargetGuidedSystem)); // SCM: apply the latest cursor before steering.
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

        // SCM-start
        var hasConsole = TryGetWeaponGuidance(uid, targetCoords.Value, out var console);
        // SCM-end

        foreach (var projectileUid in args.FiredProjectiles)
        {
            // SCM-start
            if (TryComp<TargetSeekingComponent>(projectileUid, out var seeker) && !ShooterInFtl(shooter))
                seeker.ControllingConsole = hasConsole ? console : FindShooterLock(shooter);
            // SCM-end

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
            if (hasConsole) // SCM
                guidedComp.ControllingConsole = console; // SCM
        }
    }

    // SCM-start
    [Dependency] private RadarIdentificationSystem _identification = default!;

    private readonly Dictionary<EntityUid, SCMMissileLock> _missileLocks = new();
    private TimeSpan _nextLockCheck;

    private readonly record struct SCMMissileLock(EntityUid Actor, EntityUid Grid);

    // A portable launcher can use its operator's own lock on the same ship.
    private EntityUid? FindShooterLock(EntityUid? shooter)
    {
        if (_missileLocks.Count == 0 || !TryComp<TransformComponent>(shooter, out var transform) ||
            transform.GridUid is not { } grid)
            return null;

        EntityUid? match = null;
        foreach (var (console, current) in _missileLocks)
        {
            if (current.Actor != shooter || TerminatingOrDeleted(console) || Transform(console).GridUid != grid)
                continue;

            if (match != null)
                return null;

            match = console;
        }

        return match;
    }

    public EntityUid? GetMissileLock(EntityUid console)
    {
        return _missileLocks.TryGetValue(console, out var current) ? current.Grid : null;
    }

    public void ClearMissileLock(EntityUid console, EntityUid actor)
    {
        if (_missileLocks.TryGetValue(console, out var current) && current.Actor == actor)
            _missileLocks.Remove(console);
    }

    private Enum MissileLockUi(EntityUid console)
    {
        return HasComp<FireControlConsoleComponent>(console) ? FireControlConsoleUiKey.Key : ShuttleConsoleUiKey.Key;
    }

    private bool HasMissileControl(EntityUid console)
    {
        if (!TryComp<FireControlConsoleComponent>(console, out var gunner))
            return TryGetShuttleConsoleServer(console, out _, out _);

        return gunner.ConnectedServer is { } uid &&
               TryComp<FireControlServerComponent>(uid, out var server) &&
               server.Consoles.Contains(console) &&
               Transform(console).GridUid is { } grid && Transform(uid).GridUid == grid;
    }

    public void SetMissileLock(EntityUid console, EntityUid actor, NetEntity? target)
    {
        ClearMissileLock(console, actor);
        if (target == null)
            return;

        if (TryGetEntity(target, out var grid) &&
            !_missileLocks.ContainsKey(console) &&
            CanLockMissileTarget(console, actor, grid.Value))
        {
            _missileLocks[console] = new(actor, grid.Value);
        }
        else
            target = null;

        _ui.ServerSendUiMessage(console, MissileLockUi(console), new SCMShuttleMissileLockMessage(target), actor);
    }

    private bool CanLockMissileTarget(EntityUid console, EntityUid actor, EntityUid grid)
    {
        return !TerminatingOrDeleted(grid) && !TerminatingOrDeleted(actor) &&
               !ShooterInFtl(console) && !HasComp<FTLComponent>(grid) &&
               HasMissileControl(console) &&
               _identification.CanTarget(console, grid, actor);
    }

    private void UpdateMissileLocks()
    {
        if (_missileLocks.Count == 0 || _timing.CurTime < _nextLockCheck)
            return;

        _nextLockCheck = _timing.CurTime + TimeSpan.FromSeconds(0.1);
        foreach (var (console, current) in _missileLocks)
        {
            if (TerminatingOrDeleted(console) || !_ui.IsUiOpen(console, MissileLockUi(console), current.Actor))
                _missileLocks.Remove(console);
            else if (!CanLockMissileTarget(console, current.Actor, current.Grid))
            {
                _missileLocks.Remove(console);
                _ui.ServerSendUiMessage(console, MissileLockUi(console), new SCMShuttleMissileLockMessage(null), current.Actor);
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
    private void OnGuidedMissileShutdown(EntityUid uid, TargetGuidedComponent component, ref ComponentShutdown args) // SCM
    {
        _activeMissiles.Remove(uid);
    }

    /// <summary>
    /// Updates the cursor position for any tracking missiles from a given console
    /// </summary>
    public void OnGuidanceUpdate(EntityUid consoleUid, EntityCoordinates targetCoordinates)
    {
        // SCM: coalesce input and let SetTargetPosition compare against the previous target once per tick.
        _consoleMousePositions[consoleUid] = targetCoordinates;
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

        // SCM-start
        try
        {
            UpdatePendingConsoleUi();
            UpdateMissileLocks();
            UpdatePendingShuttleConsoles();
        }
        finally
        {
            _pendingWeaponEntries.Clear();
        }
        // SCM-end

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

            if (!_consoleMousePositions.TryGetValue(consoleUid, out var mousePosition))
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
