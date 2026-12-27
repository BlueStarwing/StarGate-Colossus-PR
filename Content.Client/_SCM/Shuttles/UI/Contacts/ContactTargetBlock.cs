using Content.Client._SCM.UserInterface.Hud;
using Content.Client.Stylesheets;
using Robust.Client.Graphics; // SCM
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Shuttles.UI;

// SCM: the selected target in the console's right column, the same kit panel on NAV and MAP.
// The radar or the map fills a ContactPanel, this block only shows it; the host puts its buttons in Buttons.
// SCM: Collapse the unused readout and actions when no contact is selected.
public sealed class ContactTargetBlock : PanelContainer
{
    private const int MaxRows = 6;
    private const string Blank = " ";

    private readonly Label _caption;
    private readonly Label _kind;
    private readonly Label _title;
    private readonly MapGlyphIcon _glyph = new() { Visible = false, Margin = new Thickness(0, 0, 6, 0) };
    private readonly Label _empty;
    private readonly BoxContainer _data;
    internal readonly ShuttleReadoutGrid Readings = new(); // SCM
    private readonly StyleBoxScreen _screen = new();
    private readonly Label[] _keys = new Label[MaxRows];
    private readonly Label[] _values = new Label[MaxRows];
    private TimeSpan _shown = TimeSpan.MinValue;
    private EntityUid? _shownEntity;
    private bool _powered = true;

    public readonly BoxContainer Buttons;

    public EntityUid? Entity => _shownEntity;

    public string Caption
    {
        get => _caption.Text ?? string.Empty;
        set => _caption.Text = value;
    }

    public string EmptyText
    {
        get => _empty.Text ?? string.Empty;
        set => _empty.Text = value;
    }

    public ContactTargetBlock()
    {
        PanelOverride = HudThemeStyles.Flat(HudPalette.Panel, HudPalette.LineDim);
        HorizontalExpand = true;

        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };

        var header = HudThemeStyles.Header(null, true);
        header.Inset = 0;
        header.LineColor = HudPalette.Fg; // SCM
        var head = new PanelContainer { PanelOverride = header };
        var headRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        _caption = new Label { StyleClasses = { ConsoleStyles.HeaderLabel }, HorizontalExpand = true };
        _kind = new Label { StyleClasses = { ConsoleStyles.Key }, VAlign = Label.VAlignMode.Center };
        headRow.AddChild(_caption);
        headRow.AddChild(_kind);
        head.AddChild(headRow);
        box.AddChild(head);

        var screen = new PanelContainer { PanelOverride = _screen, Margin = new Thickness(5, 5, 5, 0) };
        _data = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            Margin = new Thickness(7, 1, 7, 1), // SCM
            SeparationOverride = 0, // SCM
        };
        _title = new Label { StyleClasses = { ConsoleStyles.Value }, ClipText = true, FontColorOverride = HudPalette.Cream, Text = Blank };
        _title.HorizontalExpand = true;
        _title.MinHeight = 22; // SCM
        _title.VAlign = Label.VAlignMode.Center; // SCM
        _data.AddChild(new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, Children = { _glyph, _title } });

        var grid = Readings; // SCM
        for (var i = 0; i < MaxRows; i++)
        {
            _keys[i] = new Label { StyleClasses = { ConsoleStyles.Key }, Text = Blank };
            _values[i] = new Label
            {
                StyleClasses = { ConsoleStyles.Value },
                HorizontalExpand = true,
                Align = Label.AlignMode.Right,
                ClipText = true,
                Text = Blank,
            };
            grid.AddChild(_keys[i]);
            grid.AddChild(_values[i]);
        }

        _data.AddChild(grid);
        screen.AddChild(_data);

        // SCM
        _empty = new Label
        {
            Margin = new Thickness(0, 5), // SCM
            StyleClasses = { ConsoleStyles.HeaderLabel },
            FontColorOverride = HudPalette.TextDim,
            HorizontalAlignment = HAlignment.Center,
            VerticalAlignment = VAlignment.Center,
        };
        screen.AddChild(_empty);
        box.AddChild(screen);

        Buttons = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 3,
            HorizontalExpand = true,
            Margin = new Thickness(5, 5, 5, 5),
        };
        box.AddChild(Buttons);
        AddChild(box);

        SetPowered(false);
    }

    public void Show(ContactPanel? panel)
    {
        if (panel?.Entity is not { } entity)
        {
            if (_shownEntity != null || _powered)
            {
                _shownEntity = null;
                _shown = TimeSpan.MinValue;
                SetPowered(false);
            }

            return;
        }

        if (entity == _shownEntity && panel.NextRefresh == _shown)
            return;

        _shownEntity = entity;
        _shown = panel.NextRefresh;
        SetPowered(true);

        ContactHud.SetText(_title, panel.Title);
        // -- значок и имя в цвете объекта, если хозяин блока знает его тип
        _glyph.Visible = panel.Glyph != null;
        _glyph.Kind = panel.Glyph ?? MapGlyphKind.Unknown;
        _glyph.Color = panel.Accent;
        _title.FontColorOverride = panel.Glyph != null ? panel.Accent : HudPalette.Cream;
        ContactHud.SetText(_kind, panel.Kind);
        _kind.FontColorOverride = panel.Accent;

        for (var i = 0; i < MaxRows; i++)
        {
            _keys[i].Visible = _values[i].Visible = i < panel.Rows.Count; // SCM
            if (i >= panel.Rows.Count)
            {
                ContactHud.SetText(_keys[i], Blank);
                ContactHud.SetText(_values[i], Blank);
                continue;
            }

            var row = panel.Rows[i];
            ContactHud.SetText(_keys[i], row.Label);
            ContactHud.SetText(_values[i], row.Value);
            _values[i].FontColorOverride = row.Color ?? ShuttleReadoutGrid.ValueInk; // SCM
        }
    }

    private void SetPowered(bool powered)
    {
        _powered = powered;
        _screen.Unpowered = !powered;
        _data.Visible = powered; // SCM
        Buttons.Visible = powered; // SCM
        _empty.Visible = !powered;
        _kind.Visible = powered;
    }
}

// SCM-start
/// <summary>Two-column readings on the flight display and the NAV/MAP contact cards.</summary>
public sealed class ShuttleReadoutGrid : GridContainer
{
    internal static readonly Color ValueInk = Color.FromHex("#E2EEEE");
    private static readonly Color KeyInk = Color.FromHex("#ABBDC2");
    private static readonly Color Stripe = HudPalette.Fg.WithAlpha(0.105f);
    private static readonly Color DimStripe = HudPalette.Fg.WithAlpha(0.035f);
    private static readonly Color Rule = Color.FromHex("#28383C");
    private static readonly Color HeadingRule = Color.FromHex("#486A6B");
    private static readonly Color Divider = Color.FromHex("#304145");

    public bool Continued { get; set; }
    internal ShuttleReadoutGrid? AlignWith;
    private int _rowHeight = 18;

    internal int RowHeight
    {
        set
        {
            if (_rowHeight == value)
                return;

            _rowHeight = value;
            foreach (var child in Children)
                child.MinHeight = value;
        }
    }

    public ShuttleReadoutGrid()
    {
        Columns = 2;
        HorizontalExpand = true;
        // GridContainer swaps non-uniform gaps during arrangement. Keep the gutter on the labels.
        VSeparationOverride = HSeparationOverride = 0;
    }

    protected override void ChildAdded(Control child)
    {
        base.ChildAdded(child);
        if (child is not Label label)
            return;

        label.MinHeight = _rowHeight;
        label.VAlign = Label.VAlignMode.Center;
        var caption = label.GetPositionInParent() % 2 == 0;
        label.FontColorOverride = caption ? KeyInk : ValueInk;
        if (caption)
            label.Margin = new Thickness(0, 0, 10, 0);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        if (PixelWidth <= 0 || PixelHeight <= 0)
            return;

        // Follow the arranged cells. The altimeter and shorter contacts can hide whole pairs.
        var px = MathF.Max(1, MathF.Round(UIScale));
        var pad = MathF.Round(5 * UIScale);
        var row = Continued ? 1 : 0;
        for (var i = 1; i < ChildCount; i += 2)
        {
            var value = GetChild(i);
            if (!value.Visible || value.PixelHeight <= 0)
                continue;

            var top = value.PixelPosition.Y;
            var bottom = top + value.PixelHeight;
            var right = PixelWidth + pad;
            handle.DrawRect(new UIBox2(-pad, top, right, bottom), row % 2 == 0 ? Stripe : DimStripe);
            handle.DrawRect(new UIBox2(-pad, top, right, MathF.Min(top + px, bottom)), row == 0 ? HeadingRule : Rule);
            row++;

            if (!GetChild(i - 1).Visible)
                continue;

            // Coordinates use their own row to fit long positions. Keep its divider aligned
            // with the display unless the numbers need that space.
            var x = value.PixelPosition.X - pad;
            if (AlignWith is { ChildCount: > 1 } display)
            {
                var split = display.GetChild(1).PixelPosition.X - pad;
                x = MathF.Max(x, MathF.Min(split, PixelWidth - value.DesiredPixelSize.X - pad));
            }

            if (x > 0 && x + px < PixelWidth)
                handle.DrawRect(new UIBox2(x, top, x + px, bottom), Divider);
        }
    }
}
// SCM-end
