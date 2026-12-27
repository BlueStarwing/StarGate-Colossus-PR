using System.Numerics;
using Content.Client._SCM.UserInterface.Hud;
using Content.Client.Stylesheets;
using Content.Shared._Mono.ShipGuns;
using Content.Shared._NF.Shuttles.Events;
using Content.Shared.Shuttles.Components;
using Robust.Client.Graphics; // SCM
using Robust.Client.ResourceManagement; // SCM
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Shuttles.UI;

/// <summary>
/// Console rework: the drive mode switch and the weapon type colors and shapes.
/// </summary>
public sealed partial class NavScreen
{
    private void InitializeConsoleLook()
    {
        ModeSwitch.SetTexts(DampenerOff.Text ?? string.Empty, DampenerOn.Text ?? string.Empty, AnchorOn.Text ?? string.Empty);
        ModeSwitch.OnSelected += mode => SetDampenerMode(mode switch
        {
            0 => InertiaDampeningMode.Off,
            2 => InertiaDampeningMode.Anchor,
            _ => InertiaDampeningMode.Dampen,
        });

        NavDisplayLabel.FontColorOverride = HudPalette.Cream;
        // SCM-start
        GridPositionRow.AlignWith = ReadonlyDisplay;
        RightDisplayNav.OnResized += FitReadouts;
        // SCM-end
        AddGunShape(GunneryBallisticButton, HudStatus.Caution);
        AddGunShape(GunneryEnergyButton, HudStatus.Advisory);
        AddGunShape(GunneryMissileButton, HudStatus.Warning);
    }

    // SCM-start
    private void FitReadouts()
    {
        var compact = RightDisplayNav.Height < 560;
        GridPositionRow.RowHeight = ReadonlyDisplay.RowHeight = compact ? 18 : 20;
        NavTargetBlock.Readings.RowHeight = compact ? 16 : 18;
    }
    // SCM-end

    private void SyncModeSwitch()
    {
        ModeSwitch.Mode = NavRadar.DampeningMode switch
        {
            InertiaDampeningMode.Off => 0,
            InertiaDampeningMode.Anchor => 2,
            _ => 1,
        };
        ModeSwitch.AnchorLocked = AnchorOn.Disabled;
    }

    private int _coordsCaption;
    private float _coordsFullWidth = -1;
    private float _coordsShortWidth;
    private string? _coordsFullText;
    private string? _coordsShortText;
    private int _coordsFittedLength = -1;
    private float _coordsFittedRow = -1;

    private void FitCoordsCaption()
    {
        var avail = GridPositionRow.Size.X;
        if (avail <= 0)
            return;

        // the fit only changes with the row width or the number of characters in the coordinates
        var length = GridPosition.Text?.Length ?? 0;
        if (length == _coordsFittedLength && avail == _coordsFittedRow)
            return;

        _coordsFittedLength = length;
        _coordsFittedRow = avail;

        if (_coordsFullWidth < 0)
        {
            _coordsFullText = GridPositionCaption.Text;
            _coordsShortText = Loc.GetString("shuttle-console-position-short").ToUpperInvariant();
            _coordsFullWidth = CaptionWidth(_coordsFullText);
            _coordsShortWidth = CaptionWidth(_coordsShortText);
            GridPositionCaption.Text = _coordsFullText;
        }

        GridPosition.Measure(new Vector2(float.PositiveInfinity, float.PositiveInfinity));
        var value = GridPosition.DesiredSize.X;
        var gap = GridPositionRow.HSeparationOverride ?? 0; // SCM
        var mode = value + gap + _coordsFullWidth <= avail ? 0
            : value + gap + _coordsShortWidth <= avail ? 1
            : 2;
        if (mode == _coordsCaption)
            return;

        _coordsCaption = mode;
        GridPositionRow.Columns = mode == 2 ? 1 : 2; // SCM
        GridPositionCaption.Visible = mode != 2;
        GridPositionCaption.Text = mode == 0 ? _coordsFullText : _coordsShortText;
    }

    private float CaptionWidth(string? text)
    {
        GridPositionCaption.Text = text;
        GridPositionCaption.Measure(new Vector2(float.PositiveInfinity, float.PositiveInfinity));
        return GridPositionCaption.DesiredSize.X;
    }

    private static string GunStyle(ShipGunType? type) => ConsoleStyles.GunStyle(type);

    private static HudStatus? GunShape(ShipGunType? type) => ConsoleStyles.GunShape(type);

    private static void AddGunShape(Button button, HudStatus? shape) => ConsoleStyles.AddGunShape(button, shape);

    // SCM-start
    private static readonly Color[] GunGroupColors =
    [
        Color.FromHex("#FF817A"), Color.FromHex("#7CC4FF"), Color.FromHex("#EEBB62"),
        Color.FromHex("#C1A0FF"), Color.FromHex("#95D999"),
    ];

    private sealed class GunSlotButton : Button
    {
        private readonly int _index;
        private readonly StyleBoxThin _face = new(false);
        private int _count = -1;
        private bool _editing;

        public GunSlotButton(int index)
        {
            _index = index;
            HorizontalExpand = true;
            MinHeight = 30;
            ClipText = true;
            TextAlign = Label.AlignMode.Center;
            AddStyleClass(ConsoleStyles.Thin);
            Label.FontOverride = LobbyHudStyles.MonoFont(IoCManager.Resolve<IResourceCache>(), 10, true);
            _face.SetContentMarginOverride(StyleBox.Margin.Horizontal, 2);
            StyleBoxOverride = _face;
            ShowSlot(0, false, false);
        }

        public void ShowSlot(int count, bool active, bool editing)
        {
            Pressed = active;
            _editing = editing;
            if (_count == count)
                return;

            _count = count;
            Text = count == 0 ? $"{_index + 1} +" : $"{_index + 1} ×{count}";
        }

        protected override void Draw(DrawingHandleScreen handle)
        {
            var accent = GunGroupColors[_index];
            var active = !Disabled && Pressed;
            var hover = !Disabled && IsHovered;
            Label.FontColorOverride = Disabled ? HudPalette.Offline : active ? HudPalette.Background : accent;
            _face.Background = active ? accent
                : _editing ? StyleBoxLamp.Mix(accent, HudPalette.Background, hover ? 0.3f : 0.18f)
                : hover ? HudPalette.PanelHover : HudPalette.Background;
            _face.Border = Disabled ? HudPalette.LineDim : hover ? HudPalette.Cream
                : active || _editing ? accent : HudPalette.Border;
            base.Draw(handle);
            if (_editing)
                handle.DrawRect(new UIBox2(0, PixelHeight - 3 * UIScale, PixelWidth, PixelHeight), accent);
        }
    }

    private sealed class GroupWeaponButton : Button
    {
        private readonly BoxContainer Badges = new()
        {
            SeparationOverride = 2,
            VerticalAlignment = VAlignment.Center,
            MouseFilter = MouseFilterMode.Ignore,
            Visible = false,
        };

        private readonly StyleBoxThin _face = new(true);
        private int _editing = -1;
        private (int Members, int Lit) _shown;
        private readonly Color[] _bands = new Color[GunGroupColors.Length];
        private int _bandCount;
        public readonly ProgressBar ReloadBar = CreateReloadBar();
        public ShipGunType? GunType;
        private int? _ammo;
        private static readonly Color EmptyInk = Color.FromHex("#FF9985");

        public GroupWeaponButton()
        {
            StyleBoxOverride = _face;
        }

        // Clip the moving text between the fixed weapon icon and the group numbers.
        // The entire row remains a single target for both clicks and drags.
        public void ArrangeWeaponLabel()
        {
            var text = new Control
            {
                RectClipContent = true,
                MouseFilter = MouseFilterMode.Ignore,
                HorizontalExpand = true,
                Margin = new Thickness(15, 0, 0, 0),
            };
            Label.Margin = default;
            for (var i = ChildCount - 1; i >= 0; i--)
            {
                if (GetChild(i) is not Label label)
                    continue;

                label.Orphan();
                text.AddChild(label);
            }

            AddChild(new BoxContainer
            {
                MouseFilter = MouseFilterMode.Ignore,
                SeparationOverride = 3,
                Children = { text, Badges },
            });
        }

        public void ShowWeapon(string name, int? ammo, bool refresh)
        {
            // The tooltip is always the unformatted weapon name.
            if (!refresh && ToolTip == name && _ammo == ammo)
                return;

            ToolTip = name;
            Text = ammo is { } count
                ? Loc.GetString("gunnery-gun-select-ammo", ("name", name), ("ammo", count))
                : Loc.GetString("gunnery-gun-select", ("name", name));

            var wasEmpty = _ammo == 0;
            _ammo = ammo;
            var empty = ammo == 0;
            if (wasEmpty == empty)
                return;

            // Tint both copies of the scrolling text without changing the group background.
            foreach (var child in Label.Parent!.Children)
            {
                if (child is Label label)
                    label.FontColorOverride = empty ? EmptyInk : null;
            }
        }

        public void ShowGroups(int membership, int active, int editing)
        {
            _editing = editing;
            var lit = membership & (editing < 0 ? active : 1 << editing);
            if (_shown == (membership, lit))
                return;

            _shown = (membership, lit);
            Badges.Visible = membership != 0;
            _bandCount = 0;
            var used = 0;
            for (var i = 0; i < GunGroupColors.Length; i++)
            {
                if ((membership & (1 << i)) == 0)
                    continue;

                if (used == Badges.ChildCount)
                    Badges.AddChild(new GroupBadge());
                var badge = (GroupBadge) Badges.GetChild(used++);
                var enabled = (lit & (1 << i)) != 0;
                badge.ShowNumber(i, enabled);
                if (enabled)
                    _bands[_bandCount++] = GunGroupColors[i];
            }

            for (; used < Badges.ChildCount; used++)
                Badges.GetChild(used).Visible = false;
        }

        protected override void Draw(DrawingHandleScreen handle)
        {
            var edit = _editing >= 0;
            var selected = !Disabled && Pressed;
            var hover = !Disabled && IsHovered;
            var grouped = !edit && selected && _bandCount > 0;
            var accent = edit ? GunGroupColors[_editing] : grouped ? _bands[0] : HudPalette.Fg;
            var fill = hover ? 0.24f : grouped ? 0.17f : 0.14f;
            _face.Background = selected ? StyleBoxLamp.Mix(accent, HudPalette.Background, fill)
                : hover ? HudPalette.PanelHover : HudPalette.Background;
            _face.Border = Disabled ? HudPalette.LineDim : hover || (edit && selected) ? accent
                : grouped ? StyleBoxLamp.Mix(accent, HudPalette.Background, 0.7f)
                : selected ? HudPalette.FgDim : HudPalette.Border;
            _face.Strip = edit ? null : selected ? accent : HudPalette.Offline;
            _face.Glow = !edit && selected;
            _face.Sunken = !Pressed && DrawMode == DrawModeEnum.Pressed;
            base.Draw(handle);

            if (grouped && _bandCount > 1)
                DrawSharedGroups(handle, fill, hover);
            if (!edit)
                return;

            var center = new Vector2(10 * UIScale, MathF.Round(PixelHeight * 0.5f));
            var extent = new Vector2(5 * UIScale);
            if (!selected)
            {
                StyleBoxHud.DrawFrame(handle, new UIBox2(center - extent, center + extent), MathF.Max(1, UIScale), HudPalette.BorderBright);
                return;
            }

            var joint = center + new Vector2(-1, 4) * UIScale;
            for (var i = 0; i < 2; i++)
            {
                var shift = new Vector2(i * UIScale, 0);
                handle.DrawLine(center - new Vector2(4, 2) * UIScale + shift, joint + shift, accent);
                handle.DrawLine(joint + shift, center + new Vector2(3, -5) * UIScale + shift, accent);
            }
        }

        // The normal face already draws the first band and lamp. Keep the remaining
        // bands in slot order and share their edges so no seams cross the label.
        private void DrawSharedGroups(DrawingHandleScreen handle, float fill, bool hover)
        {
            var px = MathF.Max(1, MathF.Round(UIScale));
            if (PixelHeight <= 2 * px || PixelWidth < 16 * px * _bandCount)
                return;

            var width = (float) PixelWidth / _bandCount;
            for (var i = 1; i < _bandCount; i++)
            {
                var left = MathF.Round(width * i);
                var last = i == _bandCount - 1;
                var right = last ? PixelWidth : MathF.Round(width * (i + 1));
                var color = _bands[i];
                var edge = hover ? color : StyleBoxLamp.Mix(color, HudPalette.Background, 0.7f);
                handle.DrawRect(new UIBox2(left, 0, right, PixelHeight), edge);
                handle.DrawRect(new UIBox2(left, px, last ? right - px : right, PixelHeight - px),
                    StyleBoxLamp.Mix(color, HudPalette.Background, fill));
            }
        }
    }

    private sealed class GroupBadge : Label
    {
        private Color _color;
        private bool _lit;

        public GroupBadge()
        {
            SetSize = new Vector2(15, 18);
            MouseFilter = MouseFilterMode.Ignore;
            Align = AlignMode.Center;
            VAlign = VAlignMode.Center;
            FontOverride = LobbyHudStyles.MonoFont(IoCManager.Resolve<IResourceCache>(), 9, true);
        }

        public void ShowNumber(int index, bool lit)
        {
            Visible = true;
            _color = GunGroupColors[index];
            _lit = lit;
            Text = (index + 1).ToString();
            FontColorOverride = lit ? HudPalette.Background : _color;
        }

        protected override void Draw(DrawingHandleScreen handle)
        {
            if (_lit)
                handle.DrawRect(PixelSizeBox, _color);
            else
                StyleBoxHud.DrawFrame(handle, PixelSizeBox, MathF.Max(1, UIScale), _color.WithAlpha(0.65f));
            base.Draw(handle);
        }
    }
    // SCM-end
}
