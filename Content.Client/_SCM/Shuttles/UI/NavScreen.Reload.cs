using Content.Shared._Mono.FireControl;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client.Shuttles.UI;

/// <summary>
/// Reload bar under each weapon button of the shuttle console, the same as in the gunnery console.
/// </summary>
public sealed partial class NavScreen
{
    [Dependency] private IGameTiming _timing = default!;

    private static readonly TimeSpan MinShownReload = TimeSpan.FromSeconds(0.3);
    private static readonly StyleBoxFlat ReloadReadyStyle = new(Color.FromHex("#3A7D44"));
    private static readonly StyleBoxFlat ReloadChargingStyle = new(Color.FromHex("#D98C1A"));
    private static readonly StyleBoxFlat ReloadBackgroundStyle = new(Color.FromHex("#1C1C1C"));

    // SCM-start
    // Rebuilt with the weapons packet. Idle bars never need a per-frame lookup.
    private readonly List<(ProgressBar Bar, TimeSpan Start, TimeSpan Duration)> _reloads = new();

    private static ProgressBar CreateReloadBar() => new()
    {
        MinValue = 0,
        MaxValue = 1,
        Value = 1,
        SetHeight = 4,
        Margin = new Thickness(0, 0, 0, 2),
        ForegroundStyleBoxOverride = ReloadReadyStyle,
        BackgroundStyleBoxOverride = ReloadBackgroundStyle,
    };

    private void TrackReload(ProgressBar bar, in FireControllableEntry weapon)
    {
        if (weapon is { ReloadStart: { } start, ReloadEnd: { } end } && end - start >= MinShownReload)
            _reloads.Add((bar, start, end - start));
        else if (bar.ForegroundStyleBoxOverride != ReloadReadyStyle)
            SetReady(bar);
    }

    private static void SetReady(ProgressBar bar)
    {
        bar.Value = 1;
        bar.ForegroundStyleBoxOverride = ReloadReadyStyle;
    }
    // SCM-end

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        ExpireGunGroupUndo(); // SCM
        UpdateHoloCommsButton();
        UpdateRadarMenu();
        UpdateNebulaWarning();
        UpdateTargetBlock();

        // SCM-start
        if (_reloads.Count != 0)
            UpdateReloadBars(_timing.CurTime);
    }

    private void UpdateReloadBars(TimeSpan now)
    {
        for (var i = _reloads.Count - 1; i >= 0; i--)
        {
            var (bar, start, duration) = _reloads[i];
            var elapsed = now - start;
            if (elapsed >= duration)
            {
                SetReady(bar);
                _reloads[i] = _reloads[^1];
                _reloads.RemoveAt(_reloads.Count - 1);
                continue;
            }

            var value = Math.Clamp((float) (elapsed / duration), 0f, 1f);
            if (bar.Value != value)
                bar.Value = value;
            if (bar.ForegroundStyleBoxOverride != ReloadChargingStyle)
                bar.ForegroundStyleBoxOverride = ReloadChargingStyle;
        }
    }
    // SCM-end
}
