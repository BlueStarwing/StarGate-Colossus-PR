using Content.Client.Stylesheets;
using Content.Shared._SCM.HoloComms;
using Content.Shared._SCM.Shuttles.Events;
using Content.Shared.Shuttles.BUIStates;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client.Shuttles.UI;

// SCM: the right column's target block and the one autopilot block of the NAV screen.
// The radar picks the target (a click on a contact), the block shows it and follows or calls it.
// SCM: Direct course, marker, approach and continuous follow have separate actions.
public sealed partial class NavScreen
{
    private static readonly TimeSpan TargetQueryInterval = TimeSpan.FromSeconds(2);

    private Button _followButton = default!;
    private Button _callButton = default!;
    private Button _dismissButton = default!;

    // SCM-start
    public event Action<NetEntity?>? OnMissileLock;
    private Button _missileLockButton = default!;
    private NetEntity? _requestedLock;

    internal void SetMissileLock(NetEntity? grid)
    {
        if (grid != null && grid != _requestedLock)
            return;

        if (grid == null)
            _requestedLock = null;

        NavRadar.MissileLock = _entManager.GetEntity(grid);
        _missileLockButton.Pressed = NavRadar.MissileLock != null;
    }

    private void ReleaseMissileLock()
    {
        if (_requestedLock == null)
            return;

        SetMissileLock(null);
        OnMissileLock?.Invoke(null);
    }

    private bool _courseBlocked;
    // SCM-end
    private EntityUid? _following;

    private EntityUid? _targetQueryGrid;
    private TimeSpan _targetQueryAt;
    private bool _targetCanFollow = true;
    private readonly List<HoloCommsContact> _targetCalls = new();
    private RadarContextMenu? _callMenu;

    public event Action? OnAutopilotStop;
    public event Action? OnAutopilotObject;

    // -- цель общая с картой
    public event Action<EntityUid?>? OnSelectionChanged;
    public Func<bool>? HasMapSelection;

    public void SelectEntity(EntityUid? entity)
    {
        NavRadar.Inspect(entity);
    }

    public List<Content.Shared.Shuttles.BUIStates.DockingPortState>? GetDocks(NetEntity grid) => NavRadar.GetDocks(grid);

    private void InitializeAutopilotBlock()
    {
        _followButton = new Button
        {
            Text = Loc.GetString("shuttle-console-target-follow"),
            ToggleMode = true,
            HorizontalExpand = true,
            StyleClasses = { ConsoleStyles.Button, ConsoleStyles.Green },
        };
        _callButton = new Button
        {
            Text = Loc.GetString("shuttle-console-target-call"),
            HorizontalExpand = true,
            Visible = false,
            StyleClasses = { ConsoleStyles.Button, ConsoleStyles.Blue },
        };
        _dismissButton = new Button
        {
            Text = "×",
            MinWidth = 26,
            ToolTip = Loc.GetString("shuttle-console-target-dismiss"),
            StyleClasses = { ConsoleStyles.Thin },
        };
        NavTargetBlock.Buttons.AddChild(_followButton);
        NavTargetBlock.Buttons.AddChild(_callButton);
        // SCM-start
        _missileLockButton = new Button
        {
            Text = Loc.GetString("scm-missile-lock"),
            ToolTip = Loc.GetString("scm-missile-lock-hint"),
            ToggleMode = true,
            Visible = false,
            StyleClasses = { ConsoleStyles.Button, ConsoleStyles.Red },
        };
        _missileLockButton.OnPressed += _ =>
        {
            _missileLockButton.Pressed = NavRadar.MissileLock != null;
            if (_requestedLock != null)
                ReleaseMissileLock();
            else if (_gunneryConnected && NavTargetBlock.Entity is { } grid)
            {
                _requestedLock = _entManager.GetNetEntity(grid);
                OnMissileLock?.Invoke(_requestedLock);
            }
        };
        NavTargetBlock.Buttons.AddChild(_missileLockButton);
        // SCM-end
        NavTargetBlock.Buttons.AddChild(_dismissButton);

        _followButton.OnPressed += _ =>
        {
            _followButton.Pressed = _following != null && _following == NavTargetBlock.Entity;
            CancelCourse(); // SCM
            FollowFocus();
        };
        _callButton.OnPressed += _ => CallFocus();
        _dismissButton.OnPressed += _ => NavRadar.DismissFocus();
        NavRadar.OnInspect += entity => OnSelectionChanged?.Invoke(entity);

        // SCM-start
        AutopilotObject.OnPressed += _ =>
        {
            CancelCourse();
            if (!_courseBlocked && HasMapSelection?.Invoke() == true)
                OnAutopilotObject?.Invoke();
        };
        NavMarkerCourse.OnPressed += _ => AutopilotToTarget();
        NavCourse.OnToggled += args => NavRadar.PlotCourse = args.Pressed;
        NavRadar.OnPlotCourse += PlotCourse;
        OnVisibilityChanged += _ =>
        {
            if (Visible)
                return;

            CancelCourse();
            ReleaseMissileLock(); // SCM
            NavRadar.CancelRadarPress();
            CloseRadarMenu();
            CloseCallMenu();
        };
        AutopilotStop.OnPressed += _ =>
        {
            CancelCourse();
            OnAutopilotStop?.Invoke();
        };
        UpdateTargetButtons();
    }

    private void CancelCourse()
    {
        NavRadar.CancelCourse();
        if (!NavCourse.Pressed)
            return;

        NavCourse.Pressed = false;
    }

    internal void SetCourseBlocked(bool blocked)
    {
        if (_courseBlocked == blocked)
            return;

        _courseBlocked = blocked;
        UpdateTargetButtons();
        if (blocked)
            CloseRadarMenu();
        NavCourse.Disabled = NavMarkerCourse.Disabled = blocked;
        if (blocked)
            CancelCourse();
        AutopilotObject.Disabled = blocked || HasMapSelection?.Invoke() != true;
    }
    // SCM-end

    private void FollowFocus()
    {
        if (NavTargetBlock.Entity is not { } target || !_targetCanFollow)
            return;

        OnRadarFollow?.Invoke(_entManager.GetNetEntity(target));
    }

    private void UpdateAutopilotState(NavInterfaceState state)
    {
        _following = _entManager.GetEntity(state.Following);
        AutopilotStop.Disabled = !state.Autopilot; // SCM
        UpdateTargetButtons();
    }

    private void UpdateTargetBlock()
    {
        var panel = NavRadar.FocusPanel;
        var previous = NavTargetBlock.Entity;
        NavTargetBlock.Show(panel);

        var target = NavTargetBlock.Entity;
        AutopilotObject.Disabled = _courseBlocked || HasMapSelection?.Invoke() != true; // SCM
        // SCM-start
        _missileLockButton.Visible = _gunneryConnected && target != null;
        if (!_gunneryConnected || target != previous)
            ReleaseMissileLock();
        // SCM-end
        if (target != previous)
        {
            _targetCanFollow = true;
            _targetCalls.Clear();
            _targetQueryGrid = null;
            CloseCallMenu();
            UpdateTargetButtons();
        }

        // -- following and calls are the server's to decide; ask again now and then, a holopad may free up
        if (target is { } grid && (_targetQueryGrid != grid || _timing.RealTime >= _targetQueryAt))
        {
            _targetQueryGrid = grid;
            _targetQueryAt = _timing.RealTime + TargetQueryInterval;
            OnRadarMenuRequest?.Invoke(_entManager.GetNetEntity(grid));
        }
    }

    // -- the server's answer to the block's own question; true if it was not a menu the pilot opened
    private bool TakeTargetAnswer(ShuttleRadarMenuMessage msg)
    {
        if (_targetQueryGrid is not { } grid || _entManager.GetNetEntity(grid) != msg.Grid)
            return false;

        _targetCanFollow = msg.CanFollow;
        _targetCalls.Clear();
        _targetCalls.AddRange(msg.Calls);
        UpdateTargetButtons();
        return msg.Grid != _radarMenuGrid;
    }

    private void UpdateTargetButtons()
    {
        var target = NavTargetBlock.Entity;
        _followButton.Pressed = target != null && _following == target;
        _followButton.Disabled = _courseBlocked || target == null || !_targetCanFollow; // SCM
        _dismissButton.Disabled = target == null;

        _callButton.Visible = _holoCommsAvailable;
        var reachable = target != null && _targetCalls.Exists(call => !call.Busy);
        _callButton.Disabled = !reachable;
        _callButton.ToolTip = reachable ? null : Loc.GetString("shuttle-radar-menu-unreachable");
    }

    private void CallFocus()
    {
        CloseCallMenu();
        var free = 0;
        HoloCommsContact? only = null;
        foreach (var call in _targetCalls)
        {
            if (call.Busy)
                continue;
            free++;
            only = call;
        }

        if (free == 0)
            return;

        if (_targetCalls.Count == 1 && only is { Kind: HoloCommsContactKind.Ship } single)
        {
            OnRadarCall?.Invoke(single.Target);
            return;
        }

        var menu = new RadarContextMenu();
        foreach (var call in _targetCalls)
        {
            var target = call.Target;
            menu.AddItem(call.Name, call.Busy ? null : () =>
                {
                    OnRadarCall?.Invoke(target);
                    CloseCallMenu();
                },
                call.Busy ? Loc.GetString("shuttle-radar-menu-unreachable") : null);
        }

        _callMenu = menu;
        menu.OpenAt(_callButton.GlobalPosition + new System.Numerics.Vector2(0f, _callButton.Size.Y));
    }

    private void CloseCallMenu()
    {
        if (_callMenu == null)
            return;

        _callMenu.Close();
        _callMenu.Orphan();
        _callMenu = null;
    }
}
