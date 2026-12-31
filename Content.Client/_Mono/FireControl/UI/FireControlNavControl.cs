using System.Numerics;
using Content.Client.Shuttles.UI;
using Content.Shared._Mono.FireControl;
using Content.Shared.Shuttles.BUIStates;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
using Robust.Shared.Timing;

namespace Content.Client._Mono.FireControl.UI;

public sealed class FireControlNavControl : ShuttleNavControl
{
    private FireControlConsoleComponent? _activeConsole; // SCM

    // Add a limit to how often we update the cursor position to prevent network spam
    private float _lastCursorUpdateTime = 0f;
    private const float CursorUpdateInterval = 0.1f; // 10 updates per second

    public FireControlNavControl() : base(64f, 512f, 512f) { } // SCM

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        if (_isMouseInside)
            // Continuously update the cursor position for guided missiles
            TryUpdateCursorPosition(_lastMousePos);
    }

    // SCM-start
    // Read the latest snapshot independently of the order in which the two component states arrive.
    public override List<DockingPortState>? GetDocks(NetEntity grid)
    {
        return _activeConsole?.DockState is { } state ? state.Docks.GetValueOrDefault(grid) : base.GetDocks(grid);
    }

    public void UpdateControllables(EntityUid console, FireControllableEntry[] controllables)
    {
        EntManager.TryGetComponent(console, out _activeConsole);
        SetGunneryControllables(controllables);
        // SCM-end
    }

    public void UpdateSelectedWeapons(HashSet<NetEntity> selectedWeapons)
    {
        SetGunnerySelection(selectedWeapons); // SCM
    }

    private void TryUpdateCursorPosition(Vector2 relativePosition)
    {
        var currentTime = IoCManager.Resolve<IGameTiming>().CurTime.TotalSeconds;
        if (currentTime - _lastCursorUpdateTime < CursorUpdateInterval)
            return;

        _lastCursorUpdateTime = (float)currentTime;

        var coords = GetMouseEntityCoordinates(relativePosition);
        // This will update the server of our cursor position without triggering actual firing
        OnRadarClick?.Invoke(coords);
    }

    /// <summary>
    /// Returns true if the mouse button is currently pressed down
    /// </summary>
    public bool IsMouseDown() => _isMouseDown;
}
