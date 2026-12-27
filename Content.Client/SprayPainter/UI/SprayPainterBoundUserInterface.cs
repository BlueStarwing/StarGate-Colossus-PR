using Content.Shared._SCM.SprayPainter; // SCM
using Content.Shared.SprayPainter;
using Content.Shared.SprayPainter.Components;
using Robust.Client.UserInterface;
using Content.Shared.Charges.Components; // SCM

namespace Content.Client.SprayPainter.UI;

public sealed class SprayPainterBoundUserInterface : BoundUserInterface
{
    [ViewVariables]
    private SprayPainterWindow? _window;

    public SprayPainterBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<SprayPainterWindow>();

        // SCM-start
        _window.OnSpritePicked = index => SendPredictedMessage(new SprayPainterSpritePickedMessage(index));
        _window.Decals.OnDecalSelected = id => SendPredictedMessage(new SprayPainterSetDecalMessage(id));
        _window.Decals.OnColorChanged = color => SendPredictedMessage(new SprayPainterSetDecalColorMessage(color));
        _window.Decals.OnAngleChanged = angle => SendPredictedMessage(new SprayPainterSetDecalAngleMessage(angle));
        _window.Decals.OnSnapChanged = snap => SendPredictedMessage(new SprayPainterSetDecalSnapMessage(snap));
        _window.Decals.OnDrawMode = enabled => SendPredictedMessage(new SprayPainterDrawMessage(enabled));
        _window.OnSample = target =>
        {
            SendPredictedMessage(new SprayPainterSampleMessage(target));
            Update();
        };
        _window.OnRestore = target =>
        {
            SendPredictedMessage(new SprayPainterRestoreMessage(target));
            Update();
        };
        _window.OnPaletteChanged = Update;
        _window.OnTintPicked = (key, target) => SendPredictedMessage(new SprayPainterColorPickedMessage(key, target));
        _window.OnStorageChoice = (mode, finish) =>
        {
            SendPredictedMessage(new SprayPainterStorageMessage(mode, finish));
            Update();
        };
        _window.OnVehicleColorPicked = hex => SendPredictedMessage(new SprayPainterVehicleColorMessage(hex));
        _window.PopulateDecals(EntMan.System<SprayPainterSystem>().Decals);
        // SCM-end

        if (EntMan.TryGetComponent(Owner, out SprayPainterComponent? comp))
        {
            _window.Populate(EntMan.System<SprayPainterSystem>().Entries, comp); // SCM
        }
    }

    // SCM-start
    internal void ReloadDecals(List<SprayPainterDecalEntry> decals)
    {
        if (_window == null)
            return;

        _window.PopulateDecals(decals);
        if (_window.Decals.Visible)
            _window.Decals.ShowCatalog();
        Update();
    }

    public override void Update()
    {
        if (_window == null || !EntMan.TryGetComponent(Owner, out SprayPainterComponent? comp))
            return;

        EntMan.TryGetComponent(Owner, out LimitedChargesComponent? charges);
        _window.SetCharges(charges);
        _window.Decals.SetMode(comp.DecalMode);
        _window.Decals.SetSelectedDecal(comp.SelectedDecal);
        _window.Decals.SetAngle(comp.SelectedDecalAngle);
        _window.Decals.SetColor(comp.SelectedDecalColor);
        _window.Decals.SetSnap(comp.SnapDecals);
        _window.SetPalette(comp);
        _window.SetVehicleColor(comp.VehicleColor);
    }
    // SCM-end
}
