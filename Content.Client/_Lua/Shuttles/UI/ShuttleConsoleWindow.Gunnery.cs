using Content.Shared._Mono.FireControl; // SCM
using Robust.Shared.Map;
// SCM-start
using Content.Client.Shuttles.Systems;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
// SCM-end

namespace Content.Client.Shuttles.UI;

public sealed partial class ShuttleConsoleWindow
{
    public event Action? OnFireControlRefresh;
    public event Action<List<NetEntity>, NetCoordinates>? OnGunneryFire;

    // SCM-start
    public void UpdateWeapons(FireControllableEntry[]? weapons)
    {
        NavContainer.UpdateWeapons(weapons != null, weapons);
    }
    // SCM-end

    // SCM-start
    [Dependency] private IInputManager _groupInput = default!;

    private ShuttleSystem? _groupSystem;

    private void BindGunGroupKeys()
    {
        _groupInput.FirstChanceOnKeyEvent += GunGroupKey;
        _groupSystem = _entManager.System<ShuttleSystem>();
        _groupSystem.GunGroupsChanged += NavContainer.OnGunGroupsChanged;
    }

    private void UnbindGunGroupKeys()
    {
        _groupInput.FirstChanceOnKeyEvent -= GunGroupKey;
        if (_groupSystem == null)
            return;

        _groupSystem.GunGroupsChanged -= NavContainer.OnGunGroupsChanged;
        _groupSystem = null;
    }

    private void GunGroupKey(KeyEventArgs args, KeyEventType type)
    {
        if (type == KeyEventType.Up || args.Handled || args.Control || args.Alt || args.System ||
            _mode != ShuttleConsoleMode.Nav || !VisibleInTree || !NavContainer.VisibleInTree)
            return;

        var index = (int) args.Key - (int) Keyboard.Key.Num1;
        if ((uint) index >= 5)
            index = (int) args.Key - (int) Keyboard.Key.NumpadNum1;
        if (((uint) index >= 5 && args.Key != Keyboard.Key.Escape) || UserInterfaceManager.KeyboardFocused != null ||
            (UserInterfaceManager.ControlFocused != null && !NavContainer.FiringOnRadar) || !IsAtFront())
            return;

        foreach (var modal in UserInterfaceManager.ModalRoot.Children)
        {
            if (modal.VisibleInTree)
                return;
        }

        if (args.Key == Keyboard.Key.Escape)
        {
            if (NavContainer.FinishGunGroupEdit())
                args.Handle();
            return;
        }

        if (!HasFlightBinding(args.Key, args.Shift) && NavContainer.TryGunGroupKey(index, args.Shift, args.IsRepeat))
            args.Handle();
    }

    private bool HasFlightBinding(Keyboard.Key pressed, bool shift)
    {
        // Match the modifiers required by the flight binding, as the engine does on key down.
        bool Held(Keyboard.Key key) => key == Keyboard.Key.Unknown ||
            (key == Keyboard.Key.Shift ? shift : _groupInput.IsKeyDown(key));

        foreach (var binding in _groupInput.AllBindings)
        {
            if (binding.BaseKey == pressed && binding.Function.FunctionName.StartsWith("Shuttle", StringComparison.Ordinal) &&
                Held(binding.Mod1) && Held(binding.Mod2) && Held(binding.Mod3))
                return true;
        }

        return false;
    }
    // SCM-end

    private void InitializeGunnery()
    {
        NavContainer.OnFireControlRefresh += () => OnFireControlRefresh?.Invoke();
        NavContainer.OnGunneryFire += (selected, coordinates) => OnGunneryFire?.Invoke(selected, coordinates);
    }
}
