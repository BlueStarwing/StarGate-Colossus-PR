using System.Linq;
// SCM-start
using Content.Client.Shuttles.Systems;
using Robust.Client.Input;
using Robust.Shared.Input;
using Robust.Shared.Localization;
// SCM-end
using Content.Shared._Mono.FireControl;
using Content.Shared._Mono.ShipGuns;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Map;
using Content.Client.Stylesheets;
using Content.Client._SCM.UserInterface.Hud; // SCM

namespace Content.Client.Shuttles.UI;

/// <summary>
/// Weapons panel of the shuttle console, so the pilot can also act as the gunner.
/// </summary>
public sealed partial class NavScreen
{
    public event Action? OnFireControlRefresh;
    public event Action<List<NetEntity>, NetCoordinates>? OnGunneryFire;

    private readonly Dictionary<NetEntity, GroupWeaponButton> _weaponButtons = new(); // SCM
    // SCM-start
    [Dependency] private ILocalizationManager _gunLoc = default!;
    private (bool Connected, string? Culture)? _lastGunStatus;
    // SCM-end
    private bool _gunneryConnected;
    // SCM-start
    private static readonly List<NetEntity> EmptySelectedWeapons = new();
    private static readonly string[] GroupLampStyles =
        [ConsoleStyles.Red, ConsoleStyles.Blue, ConsoleStyles.Yellow, ConsoleStyles.Violet, ConsoleStyles.Green];
    private const int Combat = -1;
    private const int ChooseGroup = -2;
    private readonly GunSlotButton[] _gunSlots = new GunSlotButton[5];
    private readonly HashSet<NetEntity> _selectedGuns = new();
    private readonly ClearedGroup?[] _clearedGroups = new ClearedGroup?[5];
    private sealed record ClearedGroup(HashSet<NetEntity> Weapons, bool Active, TimeSpan Until);
    private static HashSet<NetEntity>[] EmptyGroups() => [new(), new(), new(), new(), new()];
    private HashSet<NetEntity>[] _gunGroups = EmptyGroups();
    private EntityUid? _gunShip;
    private int _editingGroup = Combat;
    private readonly HashSet<NetEntity> _missingGuns = new();
    internal bool FiringOnRadar => _editingGroup == Combat && UserInterfaceManager.ControlFocused == NavRadar && NavRadar.GunneryMouseDown;
    private int _activeGroups;
    public bool GunsSelected => _selectedGuns.Count > 0;
    private bool _shortWeaponTypes;
    // SCM-end

    private void InitializeGunnery()
    {
        // SCM-start
        GunneryRefreshButton.OnPressed += _ =>
        {
            _lastGunStatus = null;
            OnFireControlRefresh?.Invoke();
        };
        GunnerySelectAllButton.OnPressed += _ => SelectWeapons();
        GunneryUnselectAllButton.OnPressed += _ => ClearOrUndo();
        GunneryBallisticButton.OnPressed += _ => SelectWeapons(ShipGunType.Ballistic);
        GunneryEnergyButton.OnPressed += _ => SelectWeapons(ShipGunType.Energy);
        GunneryMissileButton.OnPressed += _ => SelectWeapons(ShipGunType.Missile);

        NavRadar.SetGunnerySelection(_selectedGuns);
        for (var i = 0; i < _gunSlots.Length; i++)
        {
            var index = i;
            var slot = _gunSlots[index] = new GunSlotButton(index);
            GunGroups.AddChild(slot);
            slot.OnPressed += _ => UseGroup(index, IoCManager.Resolve<IInputManager>().IsKeyDown(Keyboard.Key.Shift));
            slot.OnKeyBindDown += args =>
            {
                if (slot.Disabled || args.Function != EngineKeyFunctions.UIRightClick)
                    return;

                args.Handle();
                SetGroupEditor(index);
            };
        }

        StoreGunGroup.OnPressed += _ => SetGroupEditor(_editingGroup == Combat ? ChooseGroup : Combat);
        OnVisibilityChanged += _ =>
        {
            if (!Visible)
                FinishGunGroupEdit();
        };
        // SCM-end

        NavRadar.OnRadarClick += OnGunneryRadarClick;
        NavRadar.OnGunneryCursorMove += OnGunneryCursorMove;
    }

    /// <summary>
    /// Shows the weapons of the shuttle's fire control server, or hides the panel when there are none.
    /// </summary>
    public void UpdateWeapons(bool connected, FireControllableEntry[]? weapons)
    {
        // SCM-start
        // Remote piloting may show a different ship. Fire control belongs to the console's physical grid.
        EntityUid? gunShip = null;
        if (connected && _entManager.TryGetComponent(_consoleEntity, out TransformComponent? transform))
            gunShip = transform.GridUid ?? _consoleEntity;
        var reset = _gunShip != gunShip || _gunneryConnected != connected;
        if (reset)
        {
            _activeGroups = 0;
            _selectedGuns.Clear();
            _editingGroup = Combat;
            Array.Clear(_clearedGroups);
            if (_gunShip != gunShip)
            {
                _gunShip = gunShip;
                if (_gunShip is { } ship)
                {
                    var cache = _entManager.System<ShuttleSystem>().GunGroupsByShip;
                    var id = _entManager.GetNetEntity(ship);
                    if (!cache.TryGetValue(id, out var saved))
                        cache.Add(id, saved = EmptyGroups());
                    _gunGroups = saved;
                }
                else
                    _gunGroups = EmptyGroups();
            }
        }
        // SCM-end
        _gunneryConnected = connected;
        if (!connected) // SCM
            weapons = null; // SCM

        GunneryHeader.Visible = connected;
        GunneryControls.Visible = connected;
        UpdateWeaponsPanelVisibility();
        NavRadar.DefaultCursorShape = connected ? CursorShape.Crosshair : CursorShape.Arrow;
        NavRadar.SetGunneryControllables(weapons); // SCM

        // SCM-start
        var status = (connected, _gunLoc.DefaultCulture?.Name);
        var refresh = _lastGunStatus != status;
        if (refresh)
        {
            _lastGunStatus = status;
            GunneryStatus.Lead = Loc.GetString(connected ? "gunnery-window-connected" : "gunnery-window-disconnected").ToUpperInvariant();
            GunneryStatus.Status = connected ? HudStatus.Nominal : HudStatus.Warning;
        }

        var membershipChanged = UpdateWeaponButtons(weapons ?? Array.Empty<FireControllableEntry>(), refresh) || reset;
        if (membershipChanged || refresh)
        {
            if (membershipChanged && weapons != null)
            {
                var pruned = 0;
                for (var i = 0; i < _gunGroups.Length; i++)
                {
                    if (_gunGroups[i].RemoveWhere(id => !_weaponButtons.ContainsKey(id)) != 0)
                        pruned |= 1 << i;
                }

                if (pruned != 0)
                    _entManager.System<ShuttleSystem>().NotifyGunGroupsChanged(this, pruned);
            }

            RefreshGunGroups(true);
        }
        // SCM-end
    }

    /// <summary>
    /// The left panel holds the weapons and the shield, it shows up when there is either.
    /// </summary>
    private void UpdateWeaponsPanelVisibility()
    {
        WeaponsPanel.Visible = _gunneryConnected || ShieldPanel.Visible || _holoCommsAvailable; // SCM - and the comms button
    }

    private void OnGunneryRadarClick(EntityCoordinates coordinates)
    {
        if (!_gunneryConnected || _editingGroup != Combat || !NavRadar.GunneryMouseDown) // SCM
            return;

        if (_selectedGuns.Count == 0) // SCM
            return;

        OnGunneryFire?.Invoke(_selectedGuns.ToList(), _entManager.GetNetCoordinates(coordinates)); // SCM
    }

    /// <summary>
    /// Sends the cursor with no weapons selected: nothing fires, guided missiles just follow it.
    /// </summary>
    private void OnGunneryCursorMove(EntityCoordinates coordinates)
    {
        if (!_gunneryConnected)
            return;

        // SCM-start
        OnGunneryFire?.Invoke(EmptySelectedWeapons, _entManager.GetNetCoordinates(coordinates));
        // SCM-end
    }

    // SCM-start
    // The radar always references _selectedGuns. Editing membership never changes that set.
    private void SetGroupEditor(int index)
    {
        _editingGroup = index;
        RefreshGunGroups();
    }

    internal bool FinishGunGroupEdit()
    {
        if (_editingGroup == Combat)
            return false;

        SetGroupEditor(Combat);
        return true;
    }

    internal bool TryGunGroupKey(int index, bool exclusive, bool repeat)
    {
        if (!_gunneryConnected || !GunGroups.VisibleInTree || _weaponButtons.Count == 0 ||
            (_editingGroup == Combat && _gunGroups[index].Count == 0))
            return false;

        if (!repeat)
            UseGroup(index, exclusive);
        return true;
    }

    private void UseGroup(int index, bool exclusive)
    {
        var group = _gunGroups[index];
        if (_editingGroup != Combat || group.Count == 0)
        {
            SetGroupEditor(index);
            return;
        }

        if (exclusive)
        {
            _selectedGuns.Clear();
            _activeGroups = 0;
        }

        var bit = 1 << index;
        _activeGroups ^= bit;
        if ((_activeGroups & bit) != 0)
            _selectedGuns.UnionWith(group);
        else
        {
            // Keep a shared gun armed while another active group still needs it.
            foreach (var id in group)
            {
                if ((Membership(id) & _activeGroups) == 0)
                    _selectedGuns.Remove(id);
            }
        }

        RefreshGunGroups();
    }

    private int Membership(NetEntity weapon)
    {
        var mask = 0;
        for (var i = 0; i < _gunGroups.Length; i++)
        {
            if (_gunGroups[i].Contains(weapon))
                mask |= 1 << i;
        }
        return mask;
    }

    internal void OnGunGroupsChanged(NavScreen source, int slots)
    {
        if (source == this || !ReferenceEquals(_gunGroups, source._gunGroups))
            return;

        // Only group membership is shared. Never change which weapons this window has armed.
        for (var i = 0; i < _clearedGroups.Length; i++)
        {
            if ((slots & (1 << i)) != 0)
                _clearedGroups[i] = null;
        }
        RefreshGunGroups(true);
    }

    private void GroupChanged(int index)
    {
        _activeGroups &= ~(1 << index);
        _clearedGroups[index] = null;
        _entManager.System<ShuttleSystem>().NotifyGunGroupsChanged(this, 1 << index);
        RefreshGunGroups(true);
    }

    private void ToggleWeapon(NetEntity id)
    {
        if (_editingGroup == ChooseGroup)
            return;

        var set = _editingGroup >= 0 ? _gunGroups[_editingGroup] : _selectedGuns;
        if (!set.Add(id))
            set.Remove(id);

        if (_editingGroup >= 0)
            GroupChanged(_editingGroup);
        else
            RefreshGunGroups();
    }

    private void DropWeapon(NetEntity id, BaseButton.ButtonEventArgs args)
    {
        for (var i = 0; i < _gunSlots.Length; i++)
        {
            var slot = _gunSlots[i];
            if (!slot.VisibleInTree || !slot.GlobalRect.Contains(args.Event.PointerLocation.Position / slot.UIScale))
                continue;

            if (_gunGroups[i].Add(id))
                GroupChanged(i);
            return;
        }
    }

    private void SelectWeapons(ShipGunType? filter = null)
    {
        if (_editingGroup == ChooseGroup)
            return;

        var set = _editingGroup >= 0 ? _gunGroups[_editingGroup] : _selectedGuns;
        if (_editingGroup == Combat)
        {
            // Select all also activates each non-empty slot. A type filter selects individual guns.
            _activeGroups = filter == null ? (1 << _gunGroups.Length) - 1 : 0;
            set.Clear();
        }

        var changed = false;
        foreach (var (weapon, button) in _weaponButtons)
        {
            if (filter == null || button.GunType == filter)
                changed |= set.Add(weapon);
        }

        if (_editingGroup == Combat)
            RefreshGunGroups();
        else if (changed)
            GroupChanged(_editingGroup);
    }

    private void ClearOrUndo()
    {
        var index = _editingGroup;
        if (index == Combat)
        {
            _activeGroups = 0;
            _selectedGuns.Clear();
            RefreshGunGroups();
            return;
        }

        if (index < 0)
            return;

        var members = _gunGroups[index];
        if (members.Count > 0)
        {
            _clearedGroups[index] = new ClearedGroup(new(members), (_activeGroups & (1 << index)) != 0,
                _timing.RealTime + TimeSpan.FromSeconds(5));
            members.Clear();
            _activeGroups &= ~(1 << index);
        }
        else if (_clearedGroups[index] is { } saved && saved.Until > _timing.RealTime)
        {
            foreach (var id in saved.Weapons)
            {
                if (_weaponButtons.ContainsKey(id))
                    members.Add(id);
            }

            if (saved.Active)
                _activeGroups |= 1 << index;
            _clearedGroups[index] = null;
        }

        _entManager.System<ShuttleSystem>().NotifyGunGroupsChanged(this, 1 << index);
        RefreshGunGroups(true);
    }

    private void ExpireGunGroupUndo()
    {
        if (_editingGroup >= 0 && _clearedGroups[_editingGroup] is { } saved && saved.Until <= _timing.RealTime)
        {
            _clearedGroups[_editingGroup] = null;
            RefreshGunGroups();
        }
    }

    private string GunSelectionLabel()
    {
        if (_editingGroup >= 0)
            return Loc.GetString("shuttle-console-group-number", ("num", _editingGroup + 1));
        if (_editingGroup == ChooseGroup)
            return Loc.GetString("shuttle-console-group-choose");
        if (_activeGroups == 0)
            return Loc.GetString("shuttle-console-guns-selected");

        var active = Enumerable.Range(1, _gunSlots.Length).Where(number => _gunSlots[number - 1].Pressed);
        return Loc.GetString("shuttle-console-group-salvo", ("groups", string.Join("+", active)));
    }

    private void RefreshGunGroups(bool membershipChanged = false)
    {
        if (_weaponButtons.Count == 0)
            _editingGroup = Combat;
        var index = _editingGroup;
        var editing = index >= 0;
        var choosing = index == ChooseGroup;
        for (var i = 0; i < _gunSlots.Length; i++)
        {
            var slot = _gunSlots[i];
            var members = _gunGroups[i];
            if (members.Count == 0 || !members.IsSubsetOf(_selectedGuns))
                _activeGroups &= ~(1 << i);

            slot.Disabled = _weaponButtons.Count == 0;
            slot.ShowSlot(members.Count, index == Combat && (_activeGroups & (1 << i)) != 0, index == i);
            if (membershipChanged)
            {
                slot.ToolTip = members.Count == 0
                    ? Loc.GetString("shuttle-console-group-hint")
                    : Loc.GetString("shuttle-console-group-keys", ("num", i + 1));
            }
        }

        var selected = editing ? _gunGroups[index] : _selectedGuns;
        foreach (var (id, button) in _weaponButtons)
        {
            button.Pressed = selected.Contains(id);
            button.ShowGroups(Membership(id), _activeGroups, index);
        }

        var undo = editing && _clearedGroups[index] is { } saved && saved.Until > _timing.RealTime;
        GunSelectionCaption.Text = GunSelectionLabel().ToUpperInvariant();
        GunSelectionCaption.FontColorOverride = editing ? GunGroupColors[index]
            : !choosing && _activeGroups != 0 ? HudPalette.Fg : null;
        SelectedGuns.FontColorOverride = editing ? GunGroupColors[index] : HudPalette.Fg;
        SelectedGuns.Text = choosing ? string.Empty : $"{selected.Count}/{_weaponButtons.Count}";
        StoreGunGroup.Text = Loc.GetString(editing ? "shuttle-console-group-finish"
            : choosing ? "shuttle-console-group-cancel" : "shuttle-console-group-edit").ToUpperInvariant();
        StoreGunGroup.ToolTip = Loc.GetString(index == Combat ? "shuttle-console-group-hint" : "shuttle-console-group-edit-hint");
        StoreGunGroup.Disabled = _weaponButtons.Count == 0;
        StoreGunGroup.Pressed = editing;
        for (var i = 0; i < GroupLampStyles.Length; i++)
        {
            if (i == index)
                StoreGunGroup.AddStyleClass(GroupLampStyles[i]);
            else
                StoreGunGroup.RemoveStyleClass(GroupLampStyles[i]);
        }
        GunnerySelectAllButton.Disabled = choosing || _weaponButtons.Count == 0;
        GunnerySelectAllButton.Text = Loc.GetString(editing ? "shuttle-console-group-add-all" : "gunnery-select-all").ToUpperInvariant();
        GunneryUnselectAllButton.Text = Loc.GetString(undo ? "shuttle-console-group-undo"
            : editing ? "shuttle-console-group-clear" : "gunnery-unselect-all").ToUpperInvariant();
        GunneryUnselectAllButton.Disabled = choosing || (!undo && selected.Count == 0);
        GunneryUnselectAllButton.ToolTip = editing && !undo ? Loc.GetString("shuttle-console-group-clear-hint") : null;
        GunneryBallisticButton.Disabled = GunneryEnergyButton.Disabled = GunneryMissileButton.Disabled = choosing;
    }
    // SCM-end

    // SCM-start
    private bool UpdateWeaponButtons(FireControllableEntry[] weapons, bool refresh)
    {
        var changed = false;
        var ballistic = false;
        var energy = false;
        var missile = false;
        _reloads.Clear();
        _missingGuns.Clear();
        foreach (var id in _weaponButtons.Keys)
            _missingGuns.Add(id);

        for (var i = 0; i < weapons.Length; i++)
        {
            ref readonly var weapon = ref weapons[i];
            var id = weapon.NetEntity;
            _missingGuns.Remove(id);
            var type = weapon.GunType;
            if (type == null && _entManager.TryGetComponent<ShipGunTypeComponent>(_entManager.GetEntity(id), out var component))
                type = component.Type;

            ballistic |= type == ShipGunType.Ballistic;
            energy |= type == ShipGunType.Energy;
            missile |= type == ShipGunType.Missile;

            if (!_weaponButtons.TryGetValue(id, out var button))
            {
                button = AddWeaponButton(id, type);
                changed = true;
            }
            else if (button.GunType != type)
            {
                button.GunType = type;
                ConsoleStyles.UpdateGunType(button, type);
                button.Label.Margin = default;
            }

            button.ShowWeapon(weapon.Name, weapon.HasManualReload ? weapon.AmmoCount : null, refresh);
            TrackReload(button.ReloadBar, in weapon);
        }

        foreach (var id in _missingGuns)
        {
            _selectedGuns.Remove(id);
            if (_weaponButtons.Remove(id, out var button) && button.Parent is { } row)
                GunneryWeaponsBox.RemoveChild(row);
        }

        GunneryBallisticButton.Visible = ballistic;
        GunneryEnergyButton.Visible = energy;
        GunneryMissileButton.Visible = missile;
        var types = (GunneryBallisticButton.Visible ? 1 : 0) +
                    (GunneryEnergyButton.Visible ? 1 : 0) +
                    (GunneryMissileButton.Visible ? 1 : 0);
        if (refresh || _shortWeaponTypes != (types > 1))
        {
            _shortWeaponTypes = types > 1;
            GunneryBallisticButton.Text = Loc.GetString(_shortWeaponTypes ? "shuttle-console-ballistic-short" : "gunnery-select-ballistic").ToUpperInvariant();
            GunneryEnergyButton.Text = Loc.GetString(_shortWeaponTypes ? "shuttle-console-energy-short" : "gunnery-select-energy").ToUpperInvariant();
            GunneryMissileButton.Text = Loc.GetString(_shortWeaponTypes ? "shuttle-console-missiles-short" : "gunnery-select-missiles").ToUpperInvariant();
        }
        return changed || _missingGuns.Count > 0;
    }

    private GroupWeaponButton AddWeaponButton(NetEntity id, ShipGunType? type)
    {
        var button = new GroupWeaponButton
        {
            GunType = type,
            StyleClasses = { GunStyle(type) },
            HorizontalExpand = true,
            ClipText = true,
            Margin = new Thickness(0, 2),
        };
        AddGunShape(button, GunShape(type));
        HudMarquee.Attach(button);
        button.ArrangeWeaponLabel();
        button.OnPressed += _ => ToggleWeapon(id);
        button.OnButtonUp += args => DropWeapon(id, args);

        GunneryWeaponsBox.AddChild(new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            Children = { button, button.ReloadBar },
        });
        _weaponButtons.Add(id, button);
        return button;
    }
    // SCM-end
}
