using System.Numerics;
using Content.Shared._SCM.Shuttles; // SCM
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.UI.MapObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Map;

namespace Content.Client.Shuttles.UI;

/// <summary>
/// Map marker shared with the radar marker on NAV, object search, and scanning the sector without a button.
/// </summary>
public sealed partial class MapScreen
{
    private static readonly TimeSpan MapAutoRefreshInterval = TimeSpan.FromSeconds(30);

    private TimeSpan _nextMapAutoRefresh;
    private bool _mapTargetModified;
    private string _mapSearch = string.Empty;
    private HashSet<MapId>? _preSearchExpanded;

    public event Action<NetEntity?, Vector2>? OnSetTargetCoordinates;
    public event Action<NetEntity?, bool>? OnSetHideTarget;
    public event Action? OnClearTarget;

    // SCM-start
    internal MapCoordinates ZoneCenter => new(MapRadar.Offset, MapRadar.ViewingMap);

    internal void SetZonePreview((NoFlyFaction Faction, int Radius, Color? Tint, string? Caption)? preview) => MapRadar.NoFlyPreview = preview;

    internal void SetSafeZonePreview(int? radius) => MapRadar.SafeZonePreview = radius;

    internal void SetupZoneMap(EntityUid? console, EntityUid? grid, MapCoordinates coords)
    {
        _state = Content.Shared.Shuttles.Systems.FTLState.Available;
        SetConsole(console);
        SetShuttle(grid);
        LeftDisplayMap.Visible = false; // SCM
        RightDisplayMap.Visible = false;
        Visible = true;
        SetMap(coords.MapId, coords.Position);
        MapRadar.WorldRange = 2400;
    }
    // SCM-end

    // SCM-start
    internal bool CourseBlocked => IsFTLBlocked();
    internal BoxContainer BookmarkHost => MapBookmarks;
    internal event Action<int>? BookmarkClicked;

    internal void SetBookmarks(IReadOnlyList<ShuttleConsoleWindow.Bookmark> bookmarks, int selected)
    {
        MapFitBookmarks.Disabled = bookmarks.Count == 0;
        MapRadar.SetBookmarks(bookmarks, selected);
    }

    internal void SelectBookmark(int index) => MapRadar.SelectedBookmark = index;

    internal Vector2? BookmarkPosition => ShuttleMarkerAutopilot.Parse(MapTargetX.Text, MapTargetY.Text);

    internal void LoadBookmark(Vector2 position)
    {
        MapTargetX.Text = position.X.ToString("F1");
        MapTargetY.Text = position.Y.ToString("F1");
        _mapTargetModified = true;
    }

    private void PlotCourse(MapCoordinates point, Angle? heading = null)
    {
        if (!Visible || !LeftDisplayMap.Visible || IsFTLBlocked() ||
            !ShuttleMarkerAutopilot.TryGetDestination(_entManager, _shuttleEntity, point.Position, out var destination, out var angle)
            || destination.MapId != point.MapId)
            return;

        LoadBookmark(point.Position);
        RequestAutopilot?.Invoke(destination, heading ?? angle);
    }

    public event Action? OnAutopilotStop;
    // SCM-end

    private void InitializeMapTarget()
    {
        // SCM-start
        MapRadar.BookmarkClicked += index =>
        {
            BookmarkClicked?.Invoke(index);
            MapSettingsScroll.VScrollTarget = MapRoutePage.Position.Y + MapRoutePage.Height;
        };
        MapBookmarksButton.OnToggled += args => MapRadar.ShowBookmarks = args.Pressed;
        MapFitBookmarks.OnPressed += _ =>
        {
            SetTargeting(false, false);
            MapBookmarksButton.Pressed = MapRadar.ShowBookmarks = true;
            MapRadar.FitBookmarks();
        };
        MapRadar.OnPlotCourse += point =>
        {
            if (MapRadar.FtlMode)
                SetTargeting(false, false);
            PlotCourse(point);
        };
        MapPilotStop.OnPressed += _ =>
        {
            SetTargeting(false, false);
            OnAutopilotStop?.Invoke();
        };
        // SCM-end
        MapTargetSet.AddChild(new MapTargetIcon());
        MapTargetX.OnTextChanged += _ => _mapTargetModified = true;
        MapTargetY.OnTextChanged += _ => _mapTargetModified = true;
        MapTargetX.OnTextEntered += _ => SetMapTarget();
        MapTargetY.OnTextEntered += _ => SetMapTarget();
        MapTargetSet.OnPressed += _ => SetMapTarget();
        MapTargetHide.OnPressed += _ => OnSetHideTarget?.Invoke(GetShuttleNetEntity(), !MapTargetHide.Pressed); // -- РљРЅРѕРїРєР° В«РџРѕРєР°Р·В»: РЅР°Р¶Р°С‚Р° = РјРµС‚РєР° РІРёРґРЅР°
        MapTargetAutopilot.OnPressed += _ => AutopilotToMapTarget();
        MapTargetClear.OnPressed += _ => ClearMapTarget();
    }

    private void InitializeMapSearch()
    {
        // SCM-start
        MapObjectSearch.OnTextChanged += args =>
        {
            MapSearchClear.Disabled = args.Text.Length == 0;
            SetMapSearch(args.Text);
        };
        MapSearchClear.OnPressed += _ => MapObjectSearch.SetText(string.Empty, invokeEvent: true);
        // SCM-end
    }

    private void SetMapSearch(string text)
    {
        var search = text.Trim();
        if (search == _mapSearch)
            return;

        // Remember which sectors were open, the search opens every sector with a match.
        if (_mapSearch.Length == 0)
            _preSearchExpanded = GetExpandedHeadings();

        _mapSearch = search;
        MapRadar.SetMapSearch(search);
        ApplyMapSearch();

        if (search.Length == 0 && _preSearchExpanded != null)
        {
            SetExpandedHeadings(_preSearchExpanded);
            _preSearchExpanded = null;
        }
    }

    /// <summary>
    /// Hides list rows that don't match the search and sectors without matches.
    /// </summary>
    private void ApplyMapSearch()
    {
        var searching = _mapSearch.Length > 0;

        foreach (var contents in _mapHeadings.Values)
        {
            var anyVisible = false;
            // SCM-start
            foreach (var child in contents.Children)
            {
                if (!_mapListRows.TryGetValue(child, out var row))
                    continue;

                var visible = MapRowVisible(row);
                child.Visible = visible;
                anyVisible |= visible;
            }
            // SCM-end

            if (contents.Parent?.Parent is not Collapsible collapsible)
                continue;

            collapsible.Visible = !searching || anyVisible;
            if (searching && anyVisible)
                collapsible.BodyVisible = true;
        }
    }

    /// <summary>
    /// A grid with its IFF label turned off: the list only shows its signature, nothing else about it may leak.
    /// </summary>
    private bool IsMaskedGrid(GridMapObject grid)
    {
        return grid.Entity != _shuttleEntity
               && _entManager.TryGetComponent(grid.Entity, out IFFComponent? iff)
               && (iff.Flags & IFFFlags.HideLabel) != 0x0;
    }

    private HashSet<MapId> GetExpandedHeadings()
    {
        var expanded = new HashSet<MapId>();
        foreach (var (mapId, contents) in _mapHeadings)
        {
            if (contents.Parent?.Parent is Collapsible { BodyVisible: true })
                expanded.Add(mapId);
        }

        return expanded;
    }

    private void SetExpandedHeadings(HashSet<MapId> expanded)
    {
        foreach (var (mapId, contents) in _mapHeadings)
        {
            if (contents.Parent?.Parent is Collapsible collapsible)
                collapsible.BodyVisible = expanded.Contains(mapId);
        }
    }

    /// <summary>
    /// Shows the console marker on the map and in the marker fields, unless the fields are being edited.
    /// </summary>
    public void UpdateMapTarget(NavInterfaceState state)
    {
        // SCM-start
        if (string.IsNullOrEmpty(MapPilotStatus.Text) || MapPilotStop.Disabled == state.Autopilot)
        {
            MapPilotStatus.Text = Loc.GetString(state.Autopilot ? "shuttle-console-pilot-on" : "shuttle-console-pilot-off");
            MapPilotStop.Disabled = !state.Autopilot;
        }
        // SCM-end
        MapRadar.SetMapTarget(state.Target, state.TargetEntity, state.HideTarget);
        MapTargetHide.Pressed = !state.HideTarget;

        if (_mapTargetModified)
            return;

        var target = state.Target ?? Vector2.Zero;
        MapTargetX.Text = target.X.ToString("F1");
        MapTargetY.Text = target.Y.ToString("F1");
    }

    private void SetMapTarget()
    {
        if (BookmarkPosition is not { } target) // SCM
            return;

        MapRadar.SetMapTarget(target, NetEntity.Invalid, false);
        MapTargetHide.Pressed = true;
        _mapTargetModified = false;

        OnSetTargetCoordinates?.Invoke(GetShuttleNetEntity(), target);
    }

    private void AutopilotToMapTarget()
    {
        // SCM-start
        if (CourseBlocked || BookmarkPosition is not { } target ||
            !ShuttleMarkerAutopilot.TryGetDestination(_entManager, _shuttleEntity, target, out var destination, out var angle))
            return;

        SetTargeting(false, false);
        SetMapTarget();
        // SCM-end
        RequestAutopilot?.Invoke(destination, angle);
    }

    private void ClearMapTarget()
    {
        MapRadar.SetMapTarget(null, null, false);
        MapTargetHide.Pressed = true;
        MapTargetX.Text = 0.0f.ToString("F1");
        MapTargetY.Text = 0.0f.ToString("F1");
        _mapTargetModified = false;

        OnClearTarget?.Invoke();
    }

    private NetEntity? GetShuttleNetEntity()
    {
        _entManager.TryGetNetEntity(_shuttleEntity, out var shuttle);
        return shuttle;
    }

    /// <summary>
    /// Rescans on the next frame the map is visible.
    /// </summary>
    private void RequestMapRefresh()
    {
        _nextMapAutoRefresh = TimeSpan.Zero;
    }

    private void UpdateMapAutoRefresh(TimeSpan curTime)
    {
        if (IsFTLBlocked() || _shuttleEntity == null || curTime < _nextMapAutoRefresh)
            return;

        _nextMapAutoRefresh = curTime + MapAutoRefreshInterval;
        RefreshMapObjects();
    }

    /// <summary>
    /// Rebuilds the sector object list silently, keeping the sector headings the pilot opened.
    /// </summary>
    private void RefreshMapObjects()
    {
        var hadHeadings = _mapHeadings.Count > 0;
        var expanded = GetExpandedHeadings();

        RebuildMapObjects(); // SCM

        if (hadHeadings)
            SetExpandedHeadings(expanded);

        ApplyMapSearch();
    }
}
