using System.Numerics;
using Content.Client._Lua.UserInterface;
using Content.Client.Stylesheets;
using Content.Client._SCM.UserInterface.Hud; // SCM
using Content.Shared.Shuttles.UI.MapObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Shuttles.UI;

/// <summary>
/// Compact map screen look: zoom slider, small fonts, sorted object list with icons.
/// </summary>
public sealed partial class MapScreen
{
    private Font _mapObjectFont = default!;
    private Font _mapCompactFont = default!;

    private void InitializeMapControls()
    {
        var cache = IoCManager.Resolve<IResourceCache>();
        _mapObjectFont = LobbyHudStyles.MonoFont(cache, 9); // SCM: NotoSans 9 > IBM Plex Mono 9
        _mapCompactFont = LobbyHudStyles.MonoFont(cache, 9); // SCM: NotoSans 10 > IBM Plex Mono 9

        MapZoomSlider.OnValueChanged += range => SetMapZoom(range.Value);
        MapRadar.WorldRangeChanged += _ => UpdateMapZoomDisplay();
        UpdateMapZoomDisplay();
        ApplyCompactMapStyle(RightDisplayMap);
    }

    private void SetMapZoom(float zoom)
    {
        MapRadar.SetRadarZoom(zoom);
        UpdateMapZoomDisplay();
    }

    private void UpdateMapZoomDisplay()
    {
        MapZoomSlider.SetValueWithoutEvent(MapRadar.RadarZoom);
    }

    private void ApplyCompactMapStyle(Control root)
    {
        foreach (var child in root.Children)
        {
            switch (child)
            {
                case Label label:
                    label.AddStyleClass(StyleNano.StyleClassLabelSmall);
                    break;
                case Button button when !button.HasStyleClass(ConsoleStyles.Thin) && !button.HasStyleClass(ConsoleStyles.Toggle) && !button.HasStyleClass(ConsoleStyles.Stick) && !button.HasStyleClass(ConsoleStyles.StickToggle): // SCM: thin and stick buttons keep their mono font
                    button.Label.FontOverride = _mapCompactFont;
                    break;
                case Slider slider:
                    ApplyThinSliderStyle(slider);
                    break;
            }

            ApplyCompactMapStyle(child);
        }
    }

    private static void ApplyThinSliderStyle(Slider slider)
    {
        slider.BackgroundStyleBoxOverride = new StyleBoxFlat
        {
            BackgroundColor = Color.FromHex("#07090A"), // SCM: #121512 > #07090A
            ContentMarginTopOverride = 2,
            ContentMarginBottomOverride = 2,
        };
        slider.FillStyleBoxOverride = new StyleBoxFlat
        {
            BackgroundColor = Color.FromHex("#4CAF6A"),
            ContentMarginTopOverride = 2,
            ContentMarginBottomOverride = 2,
        };
        slider.ForegroundStyleBoxOverride = new StyleBoxFlat
        {
            BackgroundColor = Color.FromHex("#1A1F22"), // SCM: #2A302A > #1A1F22
            BorderColor = Color.FromHex("#3D484D"), // SCM: #3E463E > #3D484D
            BorderThickness = new Thickness(1),
            ContentMarginTopOverride = 2,
            ContentMarginBottomOverride = 2,
        };
        slider.GrabberStyleBoxOverride = new StyleBoxFlat
        {
            BackgroundColor = Color.FromHex("#D7F5D7"),
            BorderColor = Color.FromHex("#75BEC6"),
            BorderThickness = new Thickness(1),
            ContentMarginLeftOverride = 1,
            ContentMarginRightOverride = 1,
            ContentMarginTopOverride = 5,
            ContentMarginBottomOverride = 5,
        };
    }

    private void StyleMapHeading(CollapsibleHeading heading)
    {
        heading.MinHeight = 28f;
        heading.Label.FontColorOverride = Color.FromHex("#C5CEDB");
        heading.Label.FontOverride = _mapObjectFont;
    }

    /// <summary>
    /// Builds one row of the sector object list: icon, name button and the track button for grids.
    /// </summary>
    private ContainerButton CreateMapObjectRow(IMapObject mapObj) // SCM
    {
        var (kind, color) = GetMapObjectAppearance(mapObj); // SCM
        var gridButton = new Button()
        {
            Text = mapObj.Name,
            HorizontalExpand = true,
            MinHeight = 24f, // SCM
        };
        gridButton.AddStyleClass(ConsoleStyles.MapContact); // SCM
        gridButton.Label.ClipText = true;
        gridButton.Label.Align = Label.AlignMode.Left;
        gridButton.Label.FontColorOverride = color; // SCM: имя в цвете объекта
        gridButton.Label.FontOverride = _mapCompactFont; // SCM: строка списка моноширинным, как в ките
        // SCM-start
        void SelectContact(BaseButton.ButtonEventArgs _) => OnMapObjectPress(mapObj);
        gridButton.OnPressed += SelectContact;
        // SCM-end
        Content.Client._SCM.UserInterface.Hud.HudMarquee.Attach(gridButton); // SCM

        var iconSlot = new CenterContainer()
        {
            MinWidth = 16f,
            MaxWidth = 16f,
            MinHeight = 18f,
            VerticalAlignment = VAlignment.Center,
            HorizontalAlignment = HAlignment.Center,
            Children =
            {
                new MapGlyphIcon(kind, color), // SCM
            },
        };

        var row = new BoxContainer()
        {
            SeparationOverride = MapColumnGap, // SCM
            Children =
            {
                iconSlot,
                gridButton,
            },
        };

        if (mapObj is GridMapObject)
        {
            var trackButton = new Button()
            {
                ToolTip = Loc.GetString("shuttle-console-map-track"),
                SetWidth = MapTrackWidth, // SCM
                MinHeight = 24f, // SCM
            };
            trackButton.AddStyleClass(ConsoleStyles.MapTrack); // SCM
            trackButton.AddChild(new MapTargetIcon()); // SCM
            trackButton.OnPressed += _ => OnMapObjectPress(mapObj, centre: true); // SCM
            row.AddChild(trackButton);
        }

        // SCM-start
        var contact = WrapMapListRow(mapObj, row, kind);
        contact.OnPressed += SelectContact;
        return contact;
        // SCM-end
    }

// SCM-commented-start
//  private Control CreateMapObjectIcon(IMapObject mapObj)
//  {
//      if (mapObj is ShuttleBeaconObject)
//          return new MapObjectIconControl(MapObjectIconShape.Diamond, Color.FromHex("#7DDBA3"), false);
//      if (mapObj is ShuttleExclusionObject)
//          return new MapObjectIconControl(MapObjectIconShape.Diamond, Color.FromHex("#E07070"), false);
//      if (mapObj is GridMapObject grid)
//      {
//          if (IsMaskedGrid(grid)) // SCM: a signature must not tell a ship from a station
//              return new MapObjectIconControl(MapObjectIconShape.Hexagon, Color.FromHex("#8A96A8"), false);
//
//          if (IsStationMapObject(grid))
//              return new MapObjectIconControl(MapObjectIconShape.Hexagon, Color.FromHex("#5EC8E8"), true);
//
//          return new MapObjectIconControl(MapObjectIconShape.Triangle, Color.FromHex("#F0C674"), true);
//      }
//
//      return new MapObjectIconControl(MapObjectIconShape.Hexagon, Color.FromHex("#8A96A8"), false);
//  }
// SCM-commented-end

    private enum MapObjectIconShape
    {
        Triangle,
        Hexagon,
        Diamond,
    }

// SCM: the glyph control moved to MapGlyphIcon
// SCM-commented-start
//  private sealed class MapObjectIconControl : Control
//  {
//      private readonly MapObjectIconShape _shape;
//      private readonly Color _color;
//      private readonly bool _filled;
//
//      public MapObjectIconControl(MapObjectIconShape shape, Color color, bool filled)
//      {
//          _shape = shape;
//          _color = color;
//          _filled = filled;
//          MinSize = new Vector2(12f, 12f);
//          MaxSize = new Vector2(12f, 12f);
//          HorizontalAlignment = HAlignment.Center;
//          VerticalAlignment = VAlignment.Center;
//      }
//
//      protected override void Draw(DrawingHandleScreen handle)
//      {
//          base.Draw(handle);
//
//          var center = new Vector2(PixelWidth * 0.5f, PixelHeight * 0.5f);
//          var radius = MathF.Min(PixelWidth, PixelHeight) * 0.46f;
//          var sides = _shape switch
//          {
//              MapObjectIconShape.Triangle => 3,
//              MapObjectIconShape.Hexagon => 6,
//              _ => 4,
//          };
//          const float angleOffset = -MathF.PI / 2f;
//          var vertices = new Vector2[sides];
//
//          for (var i = 0; i < sides; i++)
//          {
//              var angle = angleOffset + MathF.Tau * i / sides;
//              vertices[i] = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
//          }
//
//          handle.DrawPrimitives(
//              _filled ? DrawPrimitiveTopology.TriangleFan : DrawPrimitiveTopology.LineLoop,
//              vertices,
//              _color);
//      }
//  }
// SCM-commented-end
}
