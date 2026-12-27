using System.Numerics;
using Content.Client._SCM.UserInterface.Hud;
using Content.Client.Stylesheets;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Systems;
using Content.Shared.Shuttles.UI.MapObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization; // SCM
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.Client.Shuttles.UI;

// SCM: «Навигатор»: слайдеры категорий и подписей, список объектов по дистанции, сводка БСС и прыжок к объекту
public sealed partial class MapScreen
{
    // -- зазор между корпусами при прыжке к объекту
    private const float JumpGap = 150f;
    private const float PlanetJumpGap = 300f;
    private const float MassConstant = 50f;
    private const float MassMultiplierMin = 0.5f;
    private const float MassMultiplierMax = 5f;
    private static readonly TimeSpan NavigatorRefresh = TimeSpan.FromSeconds(0.25);
    private static readonly TimeSpan ListResort = TimeSpan.FromSeconds(1);

    // -- выбор категории и подписей живёт, пока открыт клиент; -1 = все
    private static int _mapCategory = -1;
    private static int _mapLabelMode = 1;

    // SCM-start
    private const int MapTrackWidth = 26;
    private const int MapColumnGap = 3;
    private static readonly StyleBoxFlat SelectedContact = new()
    {
        BackgroundColor = StyleBoxLamp.Mix(HudPalette.Fg, HudPalette.Background, 0.12f),
        BorderColor = HudPalette.Fg,
        BorderThickness = new Thickness(2, 0, 0, 0),
        ContentMarginLeftOverride = 0,
    };
    // SCM-end

    private sealed class MapListRow
    {
        public IMapObject Object = default!;
        public Label Distance = default!;
        public ContainerButton Background = default!; // SCM
        public MapGlyphKind Kind;
        public int ScanOrder; // SCM
        public float Metres = float.MaxValue;
    }

    private readonly Dictionary<Control, MapListRow> _mapListRows = new();
    // SCM-start
    [Dependency] private ILocalizationManager _mapLoc = default!;
    [Dependency] private IPrototypeManager _mapPrototypes = default!;
    private readonly List<MapListRow> _resortRows = new();
    private (string? Language, string Numbers) _distanceCulture;
    // SCM-end
    private readonly List<MapGlyphIcon> _categoryIcons = new();
    private TimeSpan _nextNavigatorRefresh;
    private TimeSpan _nextListResort;
    private ConsoleSlider _mapLabelSlider = default!;

    private void InitializeMapNavigator()
    {
        MapCategorySlider.OnSegmentColor += (index, color) =>
        {
            if (index < 1 || index > _categoryIcons.Count)
                return;

            var icon = _categoryIcons[index - 1];
            icon.Color = color;
        };
        MapCategorySlider.AddText(Loc.GetString("shuttle-map-category-all"), Loc.GetString("shuttle-map-category-all-description"));
        foreach (var category in MapGlyphs.Categories)
        {
            var icon = new MapGlyphIcon(MapGlyphs.CategoryGlyph(category), HudPalette.TextDim);
            _categoryIcons.Add(icon);
            MapCategorySlider.AddIcon(icon, Loc.GetString(MapGlyphs.CategoryName(category)));
        }

        MapCategorySlider.Selected = _mapCategory + 1;
        MapCategorySlider.RefreshColors();
        MapCategorySlider.OnSelected += index =>
        {
            _mapCategory = index - 1;
            UpdateMapListCaption();
            ApplyMapSearch();
        };
        UpdateMapListCaption();

        // -- подписи на карте: слайдер в левом верхнем углу карты
        _mapLabelSlider = new ConsoleSlider(8)
        {
            HorizontalExpand = false,
            HorizontalAlignment = HAlignment.Left,
            VerticalAlignment = VAlignment.Top,
            SetWidth = 230f,
            Margin = new Thickness(8),
        };
        _mapLabelSlider.AddText(Loc.GetString("shuttle-map-labels-none"));
        _mapLabelSlider.AddText(Loc.GetString("shuttle-map-labels-important"));
        _mapLabelSlider.AddText(Loc.GetString("shuttle-map-labels-all"));
        _mapLabelSlider.Selected = _mapLabelMode;
        _mapLabelSlider.RefreshColors();
        _mapLabelSlider.OnSelected += index =>
        {
            _mapLabelMode = index;
            MapRadar.MapLabelMode = index;
        };
        MapRadar.MapLabelMode = _mapLabelMode;
        MapRadar.AddChild(_mapLabelSlider);

        MapZonesButton.OnToggled += args => MapRadar.ShowZones = args.Pressed;
        MapRingsButton.OnToggled += args => MapRadar.ShowRings = args.Pressed;
        MapNebulaeButton.OnToggled += args => MapRadar.ShowNebulae = args.Pressed;
        MapJumpTarget.OnPressed += _ => JumpToSelected();
    }

    private void UpdateMapListCaption()
    {
        var name = _mapCategory < 0
            ? Loc.GetString("shuttle-map-category-all-objects")
            : Loc.GetString(MapGlyphs.CategoryName(MapGlyphs.Categories[_mapCategory]));
        MapListCaption.Text = name.ToUpperInvariant(); // SCM
    }

    // SCM-start
    private (MapGlyphKind Kind, Color Color) GetMapObjectAppearance(IMapObject mapObj)
    {
        if (mapObj is not GridMapObject grid)
        {
            var glyph = mapObj is ShuttleBeaconObject ? MapGlyphKind.Beacon : MapGlyphKind.Unknown;
            return (glyph, MapGlyphs.KindColor(glyph, mapObj.Name) ?? HudPalette.TextDim);
        }

        var masked = IsMaskedGrid(grid);
        var kind = MapGlyphs.Classify(_entManager, grid.Entity, _shuttleEntity, masked);
        if (MapGlyphs.KindColor(kind, grid.Name) is { } own)
            return (kind, own);

        if (masked)
            return (kind, HudPalette.TextDim);

        var color = ShuttleContacts.TryGetCompany(_entManager, _mapPrototypes, grid.Entity, out var company)
            ? company.Color
            : _shuttles.GetIFFColor(grid.Entity, self: false);
        return (kind, color);
    }

    private void SelectGridInfo(GridMapObject grid)
    {
        // IFF may have changed since the sector list was built.
        var (kind, color) = GetMapObjectAppearance(grid);
        MapRadar.SelectInfo(grid.Entity, grid.Name, kind, color);
    }

    private ContainerButton WrapMapListRow(IMapObject mapObj, BoxContainer row, MapGlyphKind kind)
    {
        row.Margin = new Thickness(4, 0, 0, 0);
        var distance = new Label
        {
            StyleClasses = { ConsoleStyles.Caption },
            VerticalAlignment = Control.VAlignment.Center,
            MinWidth = 44f,
            Align = Label.AlignMode.Right,
        };
        row.AddChild(distance);
        if (mapObj is GridMapObject)
            distance.SetPositionInParent(row.ChildCount - 2);
        else
            distance.Margin = new Thickness(0, 0, MapTrackWidth + MapColumnGap, 0);

        var background = new ContainerButton
        {
            StyleClasses = { ContainerButton.StyleClassButton, ConsoleStyles.MapContact },
            Children = { row },
        };
        _mapListRows[background] = new MapListRow
        {
            Object = mapObj,
            Distance = distance,
            Background = background,
            Kind = kind,
            ScanOrder = _mapListRows.Count,
        };
        return background;
    }

    private void PopulateMapRows()
    {
        foreach (var (mapId, objects) in _mapObjects)
        {
            var contents = _mapHeadings[mapId];
            foreach (var obj in objects)
            {
                var control = CreateMapObjectRow(obj);
                _resortRows.Add(_mapListRows[control]);
            }

            // Before the first range update, all distances are equal: self first, then name.
            _resortRows.Sort(CompareMapRows);
            foreach (var row in _resortRows)
                contents.AddChild(row.Background);

            _resortRows.Clear();
        }
    }

    private void ClearMapNavigatorRows()
    {
        _mapListRows.Clear();
        _resortRows.Clear();
    }

    private bool MapRowVisible(MapListRow row)
    {
        if (_mapCategory >= 0 && row.Kind != MapGlyphKind.Self
            && MapGlyphs.Category(row.Kind) != MapGlyphs.Categories[_mapCategory])
            return false;

        return _mapSearch.Length == 0 || row.Object.Name.Contains(_mapSearch, StringComparison.CurrentCultureIgnoreCase);
    }
    // SCM-end

    private void UpdateMapNavigator(TimeSpan curTime)
    {
        if (curTime < _nextNavigatorRefresh)
            return;

        _nextNavigatorRefresh = curTime + NavigatorRefresh;
        Vector2? own = null;
        var ownMap = MapId.Nullspace;
        if (_shuttleEntity is { } shuttle && _entManager.TryGetComponent<TransformComponent>(shuttle, out var shuttleXform))
        {
            own = _xformSystem.GetWorldPosition(shuttleXform);
            ownMap = shuttleXform.MapID;
        }

        // SCM-start
        var culture = (_mapLoc.DefaultCulture?.Name, System.Globalization.CultureInfo.CurrentCulture.Name);
        var languageChanged = _distanceCulture != culture;
        _distanceCulture = culture;
        // SCM-end
        var selected = MapRadar.InfoTarget;
        foreach (var row in _mapListRows.Values)
        {
            var isSelected = row.Object is GridMapObject grid && grid.Entity == selected;
            // SCM-start
            if (isSelected != (row.Background.StyleBoxOverride == SelectedContact))
            {
                row.Background.StyleBoxOverride = isSelected ? SelectedContact : null;
                row.Distance.FontColorOverride = isSelected ? HudPalette.Cream : null;
            }

            var metres = float.MaxValue;
            // A grid can disappear between two sector scans.
            if (own is { } from && (row.Object is not GridMapObject current ||
                current.Entity != _shuttleEntity && _entManager.EntityExists(current.Entity)))
            {
                var coords = _shuttles.GetMapCoordinates(row.Object);
                if (coords.MapId == ownMap)
                    metres = (coords.Position - from).Length();
            }

            // Sort by the live distance, even when the displayed whole metre has not changed.
            var previous = row.Metres;
            row.Metres = metres;
            if (!languageChanged && (previous == metres ||
                previous < 1000f && metres < 1000f && MathF.Round(previous) == MathF.Round(metres)))
                continue;

            ContactHud.SetText(row.Distance, metres == float.MaxValue ? string.Empty : ContactHud.Distance(metres));
            // SCM-end
        }

        if (curTime >= _nextListResort)
        {
            _nextListResort = curTime + ListResort;
            ResortMapList();
        }

        UpdateBssPage(curTime, own, ownMap);
    }

    // SCM-start
    private void ResortMapList()
    {
        foreach (var contents in _mapHeadings.Values)
        {
            if (MapRowsInOrder(contents))
                continue;

            foreach (var child in contents.Children)
                _resortRows.Add(_mapListRows[child]);

            _resortRows.Sort(CompareMapRows);
            for (var i = 0; i < _resortRows.Count; i++)
            {
                var control = _resortRows[i].Background;
                if (contents.GetChild(i) != control)
                    control.SetPositionInParent(i);
            }

            _resortRows.Clear();
        }
    }

    private bool MapRowsInOrder(BoxContainer contents)
    {
        // Check adjacent rows in linear time. GetPositionInParent searches the entire list.
        MapListRow? previous = null;
        foreach (var child in contents.Children)
        {
            var next = _mapListRows[child];
            if (previous != null && CompareMapRows(previous, next) > 0)
                return false;

            previous = next;
        }

        return true;
    }

    private static int CompareMapRows(MapListRow a, MapListRow b)
    {
        var group = (b.Kind == MapGlyphKind.Self).CompareTo(a.Kind == MapGlyphKind.Self);
        if (group != 0)
            return group;

        var distance = a.Metres.CompareTo(b.Metres);
        if (distance != 0)
            return distance;

        var name = string.Compare(a.Object.Name, b.Object.Name, StringComparison.CurrentCultureIgnoreCase);
        return name != 0 ? name : a.ScanOrder.CompareTo(b.ScanOrder);
    }
    // SCM-end

    private void UpdateBssPage(TimeSpan curTime, Vector2? own, MapId ownMap)
    {
        var target = GetJumpTarget(out var targetMap);
        if (target is { } point && own is { } from && targetMap == ownMap)
        {
            var range = _shuttleEntity is { } shuttle ? _shuttles.GetFTLRange(shuttle) : 0f; // SCM
            var distance = (point - from).Length();
            ContactHud.SetText(MapBssDistance, ContactHud.Distance(distance));
            MapBssDistance.FontColorOverride = distance > range ? HudPalette.Caution : null;
        }
        else
        {
            ContactHud.SetText(MapBssDistance, "—");
            MapBssDistance.FontColorOverride = null;
        }

        ContactHud.SetText(MapBssJump, GetJumpSeconds() is { } seconds
            ? Loc.GetString("shuttle-console-bss-seconds", ("value", (int) MathF.Ceiling(seconds)))
            : "—");

        ContactHud.SetText(MapBssCooldown, _state switch
        {
            FTLState.Available => Loc.GetString("shuttle-console-bss-ready"),
            FTLState.Cooldown => Loc.GetString("shuttle-console-bss-seconds", ("value", (int) MathF.Ceiling((float) Math.Max(0, (_ftlTime.End - curTime).TotalSeconds)))),
            _ => Loc.GetString($"shuttle-console-ftl-state-{_state}"),
        });

        MapJumpTarget.Disabled = _state != FTLState.Available || target == null || targetMap != ownMap;
    }

    // -- время старта и прыжка, как его считает сервер с поправкой на массу
    private float? GetJumpSeconds()
    {
        if (_shuttleEntity is not { } shuttle || !_shuttles.TryGetFTLDrive(shuttle, out _, out var drive))
            return null;

        var multiplier = 1f;
        if (drive.MassAffectedDrive && _entManager.TryGetComponent<PhysicsComponent>(shuttle, out var physics))
        {
            var mass = physics.Mass * drive.DriveMassMultiplier;
            multiplier = Math.Clamp(MathF.Log(MathF.Sqrt(mass / MassConstant + MathF.E)), MassMultiplierMin, MassMultiplierMax);
        }

        return (drive.StartupTime + drive.HyperSpaceTime) * multiplier;
    }

    // -- точка выхода: со стороны шаттла, за корпусом объекта или за краем планеты
    private Vector2? GetJumpTarget(out MapId map)
    {
        map = MapId.Nullspace;
        // SCM-start
        if (MapRadar.InfoTarget is not { } grid || !_entManager.EntityExists(grid) ||
            _shuttleEntity is not { } shuttle || !_entManager.EntityExists(shuttle))
            return null;

        var own = _xformSystem.GetWorldPosition(shuttle);
        if (MapRadar.InfoPlanet is { } planet)
        {
            map = _xformSystem.GetMapId(grid);
            // SCM-end
            var dir = own - planet.Centre;
            dir = dir.LengthSquared() > 0.01f ? Vector2.Normalize(dir) : new Vector2(0f, 1f);
            return planet.Centre + dir * (planet.Radius + PlanetJumpGap);
        }

        if (grid == shuttle) // SCM
            return null;

        map = _xformSystem.GetMapId(grid);
        var centre = _xformSystem.GetWorldPosition(grid);
        var toUs = own - centre;
        toUs = toUs.LengthSquared() > 0.01f ? Vector2.Normalize(toUs) : new Vector2(0f, 1f);
        return centre + toUs * (Radius(grid) + Radius(shuttle) + JumpGap);
    }

    private void JumpToSelected()
    {
        if (_shuttleEntity is not { } shuttle || GetJumpTarget(out var map) is not { } point)
            return;

        RequestFTL?.Invoke(new MapCoordinates(point, map), _xformSystem.GetWorldRotation(shuttle));
    }
}
