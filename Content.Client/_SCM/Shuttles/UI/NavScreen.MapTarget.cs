using System.Numerics; // SCM
using Robust.Client.UserInterface.Controls; // SCM
using Robust.Shared.Map;

namespace Content.Client.Shuttles.UI;

/// <summary>
/// Autopilot to the radar marker and removing it.
/// </summary>
public sealed partial class NavScreen
{
    public event Action<MapCoordinates, Angle>? OnTargetAutopilot;
    public event Action? OnClearTarget;

    private void InitializeTargetControls()
    {
        TargetClear.OnPressed += _ => ClearTarget();
        TargetX.OnTextEntered += _ => SetTargetCoords(); // SCM
        TargetY.OnTextEntered += _ => SetTargetCoords(); // SCM
    }

    // SCM-start
    internal BoxContainer BookmarkHost => NavBookmarks;
    internal Vector2? BookmarkPosition => ShuttleMarkerAutopilot.Parse(TargetX.Text, TargetY.Text);

    internal void LoadBookmark(Vector2 position)
    {
        TargetX.Text = position.X.ToString("F1");
        TargetY.Text = position.Y.ToString("F1");
        _targetCoordsModified = true;
    }

    private void PlotCourse(MapCoordinates point)
    {
        CancelCourse();
        if (_courseBlocked || !Visible ||
            !ShuttleMarkerAutopilot.TryGetDestination(_entManager, _shuttleEntity, point.Position, out var destination, out var angle)
            || destination.MapId != point.MapId)
            return;

        LoadBookmark(point.Position);
        OnTargetAutopilot?.Invoke(destination, angle);
    }
    // SCM-end

    private void AutopilotToTarget()
    {
        // SCM-start
        if (_courseBlocked || BookmarkPosition is not { } target ||
            !ShuttleMarkerAutopilot.TryGetDestination(_entManager, _shuttleEntity, target, out var destination, out var angle))
            return;

        CancelCourse();
        SetTargetCoords();
        // SCM-end
        OnTargetAutopilot?.Invoke(destination, angle);
    }

    private void ClearTarget()
    {
        NavRadar.Target = null;
        NavRadar.TargetEntity = NetEntity.Invalid;
        TargetX.Text = 0.0f.ToString("F1");
        TargetY.Text = 0.0f.ToString("F1");
        _targetCoordsModified = false;

        OnClearTarget?.Invoke();
    }
}
