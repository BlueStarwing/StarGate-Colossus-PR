using Content.Shared._SCM.Shuttles.Events; // SCM
using Content.Server._Mono.FireControl;
using Content.Shared._Mono.FireControl;
using Content.Shared.Shuttles.BUIStates;
using Content.Server.Shuttles.Components;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Events;

namespace Content.Server.Shuttles.Systems;

/// <summary>
/// Gunnery inside the shuttle console: weapon list in the state, firing and refreshing.
/// </summary>
public sealed partial class ShuttleConsoleSystem
{
    [Dependency] private FireControlSystem _fireControl = default!;

    private void InitializeFireControl()
    {
        Subs.BuiEvents<ShuttleConsoleComponent>(ShuttleConsoleUiKey.Key, subs =>
        {
            subs.Event<ShuttleConsoleFireMessage>(OnShuttleConsoleFire);
            // SCM-start
            subs.Event<SCMShuttleMissileLockMessage>((uid, _, msg) =>
                _fireControl.SetMissileLock(uid, msg.Actor, msg.Grid));
            // SCM-end
            subs.Event<ShuttleConsoleRefreshFireControlMessage>(OnShuttleConsoleRefreshFireControl);
        });
    }

    // SCM-start
    public void UpdateConsoleWeapons(EntityUid console, Dictionary<EntityUid, FireControllableEntry[]>? cache = null)
    {
        if (!_ui.IsUiOpen(console, ShuttleConsoleUiKey.Key))
            return;

        var weapons = _fireControl.GetShuttleConsoleWeapons(console, cache);
        _ui.ServerSendUiMessage(console, ShuttleConsoleUiKey.Key, new ShuttleConsoleWeaponsMessage(weapons));
    }

    private ShuttleBoundUserInterfaceState WithFireControl(EntityUid console, ShuttleBoundUserInterfaceState state, SCMConsoleRefresh refresh)
    {
        var weapons = _fireControl.GetShuttleConsoleWeapons(console, refresh.Weapons ??= new());
        state.FireControlConnected = weapons != null;
        state.FireControllables = weapons;
        return state;
    }
    // SCM-end

    private void OnShuttleConsoleFire(EntityUid uid, ShuttleConsoleComponent component, ShuttleConsoleFireMessage args)
    {
        _fireControl.FireFromShuttleConsole(uid, args.Actor, args.Selected, args.Coordinates);
    }

    private void OnShuttleConsoleRefreshFireControl(EntityUid uid, ShuttleConsoleComponent component, ShuttleConsoleRefreshFireControlMessage args)
    {
        _fireControl.RefreshShuttleConsoleWeapons(uid);
        UpdateConsoleWeapons(uid); // SCM
    }
}
