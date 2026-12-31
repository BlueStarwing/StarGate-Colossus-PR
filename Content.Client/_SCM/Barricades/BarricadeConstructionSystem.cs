using System.Numerics;
using Content.Client.Construction;
using Content.Client.UserInterface.Controls;
using Content.Shared.Construction.Prototypes;
using Content.Shared.Stacks;
using Content.Shared.Verbs;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Placement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;

namespace Content.Client._SCM.Barricades;

public sealed partial class BarricadeConstructionSystem : EntitySystem
{
    [Dependency] private ConstructionSystem _construction = default!;
    [Dependency] private PlacementSystem _placement = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IInputManager _input = default!;
    [Dependency] private IClyde _display = default!;

    private static readonly ProtoId<ConstructionPrototype>[] Steel = ["SCMBarricadeSteel", "SCMBarricadeSteelFolding"];
    private static readonly ProtoId<ConstructionPrototype>[] Plastitanium = ["SCMBarricadePlastitanium", "SCMBarricadePlastitaniumFolding"];
    private RadialMenu? _menu;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<StackComponent, GetVerbsEvent<Verb>>(OnGetVerbs);
    }

    public override void Shutdown()
    {
        _menu?.Close();
        base.Shutdown();
    }

    private void OnGetVerbs(EntityUid uid, StackComponent stack, GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract || args.Hands == null || stack.Count == 0)
            return;

        var recipes = stack.StackTypeId.Id switch
        {
            "Steel" => Steel,
            "Plastitanium" => Plastitanium,
            _ => null,
        };
        if (recipes == null)
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("scm-barricade-construction"),
            Icon = _prototypes.Index(recipes[0]).Icon,
            ClientExclusive = true,
            Act = () => OpenMenu(recipes),
        });
    }

    private void OpenMenu(ProtoId<ConstructionPrototype>[] recipes)
    {
        _menu?.Close();
        var menu = _menu = new RadialMenu
        {
            MinSize = new Vector2(360),
            CloseButtonStyleClass = "RadialMenuCloseButton",
        };
        menu.OnClose += () => _menu = null;
        var ring = new RadialContainer();
        menu.AddChild(ring);

        foreach (var id in recipes)
        {
            var recipe = _prototypes.Index(id);
            var button = new RadialMenuTextureButtonWithSector
            {
                SetSize = new Vector2(64),
                ToolTip = Loc.GetString($"scm-barricade-build-{recipe.ID}"),
            };
            button.AddChild(new TextureRect
            {
                HorizontalAlignment = Control.HAlignment.Center,
                VerticalAlignment = Control.VAlignment.Center,
                TextureScale = new Vector2(2),
                Texture = _sprite.Frame0(recipe.Icon),
            });
            button.OnButtonUp += _ =>
            {
                menu.Close();
                _placement.BeginPlacing(new PlacementInformation { PlacementOption = recipe.PlacementMode },
                    new ConstructionPlacementHijack(_construction, recipe));
            };
            ring.AddChild(button);
        }

        menu.OpenCenteredAt(_input.MouseScreenPosition.Position / _display.ScreenSize);
    }
}
