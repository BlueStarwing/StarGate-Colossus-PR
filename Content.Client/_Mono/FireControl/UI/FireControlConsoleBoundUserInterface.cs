// Copyright Rane (elijahrane@gmail.com) 2025
// All rights reserved. Relicensed under AGPL with permission

using Content.Shared._Mono.FireControl;
using Content.Shared._SCM.Shuttles.Events; // SCM
using JetBrains.Annotations;
using Robust.Client.UserInterface;
using Robust.Shared.Map;

namespace Content.Client._Mono.FireControl.UI;

[UsedImplicitly]
public sealed class FireControlConsoleBoundUserInterface : BoundUserInterface
{
    [ViewVariables]
    private FireControlWindow? _window;

    public FireControlConsoleBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<FireControlWindow>();

        _window.OnServerRefresh += OnRefreshServer;
        // SCM-start
        _window.MissileLockButton.OnPressed += _ =>
        {
            if (_window.Radar.MissileLock != null)
            {
                SetLock(null);
                SendMessage(new SCMShuttleMissileLockMessage(null));
                return;
            }

            _selectingTarget = !_selectingTarget;
            _window.MissileLockButton.Text = Loc.GetString(_selectingTarget ? "scm-gunner-lock-select" : "scm-missile-lock");
        };
        _window.Radar.OnInspect += grid =>
        {
            if (_window.Radar.MissileLock is { } locked)
                _window.Radar.Inspect(locked);

            if (!_selectingTarget || grid == null)
                return;

            SetLock(null);
            SendMessage(new SCMShuttleMissileLockMessage(EntMan.GetNetEntity(grid.Value)));
        };
        // SCM-end

        _window.Radar.OnRadarClick += (coords) =>
        {
            if (_selectingTarget && _window.Radar.IsMouseDown()) // SCM
                return;

            var netCoords = EntMan.GetNetCoordinates(coords);

            // Send empty list of weapons for cursor tracking only when not clicking
            // This allows guided missiles to follow the cursor without firing weapons
            if (!_window.Radar.IsMouseDown())
            {
                SendCursorUpdateMessage(netCoords);
            }
            else
            {
                // Normal fire message when actually clicking
                SendFireMessage(netCoords);
            }
        };

        _window.Radar.DefaultCursorShape = Control.CursorShape.Crosshair;

        // Add event handler for when weapons are selected/deselected
        _window.OnWeaponSelectionChanged += UpdateSelectedWeapons;
    }

    // SCM-start
    private bool _selectingTarget;

    private void SetLock(NetEntity? grid)
    {
        _selectingTarget = false;
        if (_window == null)
            return;

        _window.Radar.MissileLock = EntMan.GetEntity(grid);
        _window.Radar.Inspect(_window.Radar.MissileLock);
        _window.MissileLockButton.Pressed = grid != null;
        _window.MissileLockButton.Text = Loc.GetString(grid == null ? "scm-missile-lock" : "scm-gunner-lock-release");
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is SCMShuttleMissileLockMessage response)
            SetLock(response.Grid);
    }
    // SCM-end

    private void OnRefreshServer()
    {
        SendMessage(new FireControlConsoleRefreshServerMessage());
    }

    private void UpdateSelectedWeapons()
    {
        if (_window?.Radar is not FireControlNavControl navControl)
            return;

        var selectedWeapons = new HashSet<NetEntity>();
        foreach (var (netEntity, button) in _window.WeaponsList)
        {
            if (button.Pressed)
                selectedWeapons.Add(netEntity);
        }

        navControl.UpdateSelectedWeapons(selectedWeapons);
    }

    private void SendFireMessage(NetCoordinates coordinates)
    {
        if (_window == null)
            return;

        var selected = new List<NetEntity>();
        foreach (var button in _window.WeaponsList)
        {
            if (button.Value.Pressed)
                selected.Add(button.Key);
        }

        if (selected.Count > 0)
            SendMessage(new FireControlConsoleFireMessage(selected, coordinates));
    }

    private void SendCursorUpdateMessage(NetCoordinates coordinates)
    {
        // Send an empty weapon list to indicate this is just a cursor update, not a firing action
        SendMessage(new FireControlConsoleFireMessage(new List<NetEntity>(), coordinates));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is not FireControlConsoleBoundInterfaceState castState)
            return;

        _window?.UpdateStatus(castState);
        if (_window?.Radar is FireControlNavControl navControl)
        {
            // SCM-start
            _window.MissileLockButton.Disabled = !castState.Connected;
            if (!castState.Connected)
                SetLock(null);
            // SCM-end
            navControl.SetConsole(Owner);
            navControl.UpdateControllables(Owner, castState.FireControllables);

            // Update selected weapons when state updates
            UpdateSelectedWeapons();
        }
    }
}
