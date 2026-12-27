using System.Numerics;
using Content.Client._Lua.UserInterface;
using Content.Client._SCM.UserInterface.Hud; // SCM
using Robust.Shared.Map; // SCM
using Robust.Client.Graphics;

namespace Content.Client.Shuttles.UI;

/// <summary>
/// Draws the console marker (the radar marker on NAV) on the sector map.
/// </summary>
public sealed partial class ShuttleMapControl
{
    private static readonly Color MapTargetColor = Color.FromHex("#99ff66");
    private const float MapTargetEdgeMargin = 18f;

    private Vector2? _mapTarget;
    private NetEntity? _mapTargetEntity;
    private bool _mapTargetHidden = true;

    // SCM-start
    internal bool ShowBookmarks = true;
    internal int SelectedBookmark = -1;
    internal event Action<int>? BookmarkClicked;

    private IReadOnlyList<ShuttleConsoleWindow.Bookmark> _bookmarks = [];
    private readonly List<(int Index, UIBox2 Area)> _visibleBookmarks = new();
    private readonly List<(int Index, UIBox2 Box)> _bookmarkLabels = new();

    internal void SetBookmarks(IReadOnlyList<ShuttleConsoleWindow.Bookmark> entries, int selected)
    {
        _bookmarks = entries;
        SelectedBookmark = selected;
        _bookmarkLabels.Clear();
    }

    internal void FitBookmarks()
    {
        if (_bookmarks.Count == 0 || PixelWidth <= 0 || PixelHeight <= 0 ||
            !EntManager.TryGetComponent(_shuttleEntity, out TransformComponent? shuttle) ||
            shuttle.MapID == MapId.Nullspace)
            return;

        var min = _bookmarks[0].Position;
        var max = min;
        for (var i = 1; i < _bookmarks.Count; i++)
        {
            min = Vector2.Min(min, _bookmarks[i].Position);
            max = Vector2.Max(max, _bookmarks[i].Position);
        }

        // Keep the outside flags clear of the label switch and compass.
        var centre = min * 0.5f + max * 0.5f;
        // Grid lines advance in metre steps. Reject centres where adding one metre can round back to the same float.
        const float maxCentre = 16_777_216f - 65536f;
        if (MathF.Abs(centre.X) >= maxCentre || MathF.Abs(centre.Y) >= maxCentre)
            return;

        var half = max - centre;
        var padding = 62f * UIScale;
        var range = MathF.Max(half.X / MathF.Max(1f, PixelWidth * 0.5f - padding),
            half.Y / MathF.Max(1f, PixelHeight * 0.5f - padding)) * ScaledMinimapRadius;
        SetMap(shuttle.MapID, centre);
        Offset = centre;
        ActualRadarRange = Math.Clamp(range, WorldMinRange, WorldMaxRange);
        _bookmarkLabels.Clear();
    }

    private bool CanShowBookmarks => ShowBookmarks && _bookmarks.Count > 0 && !InFtl && _mapObjects.Count > 0 &&
        ViewingMap != MapId.Nullspace && EntManager.TryGetComponent(_shuttleEntity, out TransformComponent? shuttle) &&
        shuttle.MapID == ViewingMap;

    private UIBox2 BookmarkArea(Vector2 point) =>
        new(point + new Vector2(-5, -17) * UIScale, point + new Vector2(13, 4) * UIScale);

    private void PrepareBookmarks()
    {
        _visibleBookmarks.Clear();
        _bookmarkLabels.Clear();
        if (!CanShowBookmarks)
            return;

        var transform = Matrix3Helpers.CreateInverseTransform(Offset, Angle.Zero);
        for (var i = 0; i < _bookmarks.Count; i++)
        {
            var point = MapToScreen(_bookmarks[i].Position, transform);
            if (!PixelSizeBox.Contains(point.Floored()))
                continue;

            var area = BookmarkArea(point);
            _visibleBookmarks.Add((i, area));
            _mapLayout.Reserve(area);
            var color = i == SelectedBookmark ? HudPalette.Cream : HudPalette.Caution;
            var pole = point - new Vector2(0, 15) * UIScale;
            var flag = _mapFills.Get(color);
            flag.Add(pole);
            flag.Add(pole + new Vector2(11, 4) * UIScale);
            flag.Add(pole + new Vector2(0, 8) * UIScale);
            var lines = _mapLines.Get(color);
            lines.Add(pole);
            lines.Add(point);
            lines.Add(point - new Vector2(3, 0) * UIScale);
            lines.Add(point + new Vector2(3, 0) * UIScale);
        }
    }

    private void DrawBookmarkLabels(DrawingHandleScreen handle)
    {
        if (_visibleBookmarks.Count == 0)
            return;

        _mapLines.Draw(handle);
        foreach (var (index, area) in _visibleBookmarks)
        {
            var selected = index == SelectedBookmark;
            if (selected)
                ContactHud.Reticle(handle, area, HudPalette.Caution, UIScale, 1f);
            if (MapLabelMode == 0)
                continue;

            var name = _bookmarks[index].Name;
            var size = MapMeasure(handle, name, selected);
            if (!_mapLayout.TryPlace(area, size, 3f * UIScale, selected, out var label, out _))
                continue;

            _bookmarkLabels.Add((index, label));
            MapText(handle, label.TopLeft, name, selected ? HudPalette.Cream : HudPalette.Caution, selected);
        }
    }

    private bool TryPickBookmark(Vector2 pixel)
    {
        if (!CanShowBookmarks)
            return false;

        if (MapLabelMode != 0)
        {
            foreach (var (index, label) in _bookmarkLabels)
            {
                if (!label.Contains(pixel))
                    continue;

                BookmarkClicked?.Invoke(index);
                return true;
            }
        }

        // Cycle through colocated flags, starting just after the selected one.
        var transform = Matrix3Helpers.CreateInverseTransform(Offset, Angle.Zero);
        for (var step = 1; step <= _bookmarks.Count; step++)
        {
            var index = (SelectedBookmark + step) % _bookmarks.Count;
            var point = MapToScreen(_bookmarks[index].Position, transform);
            if (!PixelSizeBox.Contains(point.Floored()) || !BookmarkArea(point).Contains(pixel))
                continue;

            BookmarkClicked?.Invoke(index);
            return true;
        }

        return false;
    }
    // SCM-end

    public void SetMapTarget(Vector2? target, NetEntity? targetEntity, bool hidden)
    {
        _mapTarget = target;
        _mapTargetEntity = targetEntity;
        _mapTargetHidden = hidden;
    }

    private void DrawMapTarget(DrawingHandleScreen handle, Matrix3x2 mapTransform)
    {
        if (_mapTargetHidden || _mapTarget is not { } target)
            return;

        // The marker lives on the shuttle's own map.
        if (_shuttleEntity is not { } shuttle
            || !EntManager.TryGetComponent(shuttle, out TransformComponent? shuttleXform)
            || shuttleXform.MapID != ViewingMap)
            return;

        var targetLocal = Vector2.Transform(target, mapTransform);
        var targetUi = ScalePosition(targetLocal with { Y = -targetLocal.Y });

        var min = new Vector2(MapTargetEdgeMargin, MapTargetEdgeMargin);
        var max = new Vector2(PixelWidth - MapTargetEdgeMargin, PixelHeight - MapTargetEdgeMargin);
        var markerUi = Vector2.Clamp(targetUi, min, max);
        var outside = markerUi != targetUi;

        var shuttlePos = _xformSystem.GetWorldPosition(shuttleXform);
        if (_physicsQuery.TryGetComponent(shuttle, out var shuttlePhysics))
            shuttlePos = Maps.GetGridPosition((shuttle, shuttlePhysics), shuttlePos, _xformSystem.GetWorldRotation(shuttleXform));

        var alpha = outside ? 0.6f : 1f;
        LunaDraw.Circle(handle, markerUi, 7f, MapTargetColor.WithAlpha(alpha), false);
        LunaDraw.Circle(handle, markerUi, 2f, MapTargetColor.WithAlpha(alpha), true);
        if (!outside)
        {
            LunaDraw.Line(handle, markerUi + new Vector2(0f, -12f), markerUi + new Vector2(0f, -8f), MapTargetColor);
            LunaDraw.Line(handle, markerUi + new Vector2(0f, 8f), markerUi + new Vector2(0f, 12f), MapTargetColor);
            LunaDraw.Line(handle, markerUi + new Vector2(-12f, 0f), markerUi + new Vector2(-8f, 0f), MapTargetColor);
            LunaDraw.Line(handle, markerUi + new Vector2(8f, 0f), markerUi + new Vector2(12f, 0f), MapTargetColor);
        }

        var targetEntity = EntManager.GetEntity(_mapTargetEntity);
        var name = targetEntity != EntityUid.Invalid && EntManager.TryGetComponent(targetEntity, out MetaDataComponent? meta)
            ? meta.EntityName
            : Loc.GetString("shuttle-console-target-name");

        var distance = Vector2.Distance(target, shuttlePos);
        var displayedDistance = distance < 50f ? $"{distance:0.0}" : distance < 1000 ? $"{distance:0}" : $"{distance / 1000:0.0}k";
        var label = Loc.GetString("shuttle-console-iff-label", ("name", name), ("distance", displayedDistance));

        // Keep the label inside the map when the marker sits on the edge.
        var labelSize = handle.GetDimensions(_font, label, 1f);
        var labelPos = markerUi + new Vector2(14f, -labelSize.Y * 0.5f);
        if (labelPos.X + labelSize.X > PixelWidth - 4f)
            labelPos.X = markerUi.X - 14f - labelSize.X;
        labelPos.Y = Math.Clamp(labelPos.Y, 4f, MathF.Max(4f, PixelHeight - labelSize.Y - 4f));
        if (_mapLayout.TryPlace(new UIBox2(markerUi - new Vector2(12f), markerUi + new Vector2(12f)), labelSize, 2f, true, out var placed, out _)) // SCM: keep clear of the contact labels
            labelPos = placed.TopLeft;

        DrawSoftMapText(handle, label, labelPos, 1f, MapTargetColor.WithAlpha(0.92f), Color.Black.WithAlpha(0.5f));
    }
}
