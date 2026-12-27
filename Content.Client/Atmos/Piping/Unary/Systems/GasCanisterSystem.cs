using Content.Shared._SCM.SprayPainter; // SCM
using Content.Shared.Storage; // SCM
using Robust.Client.GameObjects; // SCM
using Content.Client.Atmos.UI;
using Content.Shared.Atmos.Piping.Binary.Components;
using Content.Shared.Atmos.Piping.Unary.Components;
using Content.Shared.Atmos.Piping.Unary.Systems;
using Content.Shared.NodeContainer;

namespace Content.Client.Atmos.Piping.Unary.Systems;

public sealed partial class GasCanisterSystem : SharedGasCanisterSystem // SCM
{
    [Dependency] private SpriteSystem _sprites = default!; // SCM
    [Dependency] private SharedAppearanceSystem _paint = default!; // SCM

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GasCanisterComponent, AfterAutoHandleStateEvent>(OnGasState);
        // SCM-start
        SubscribeLocalEvent<GasCanisterComponent, AppearanceChangeEvent>(OnPaint);
    }

    private void OnPaint(Entity<GasCanisterComponent> ent, ref AppearanceChangeEvent args)
    {
        if (args.Sprite == null || !_paint.TryGetData<Color>(ent, StorageVisuals.PaintTint, out var tint, args.Component)
            || !_sprites.TryGetLayer((ent.Owner, args.Sprite), GasCanisterVisuals.Body, out var body, false))
            return;

        var original = ent.Comp.OriginalBodyState ??= body.State.ToString();
        var state = _paint.TryGetData<string>(ent, StorageVisuals.PaintFinish, out var key, args.Component)
            && StorageFinish.Catalog.TryGetValue(key, out var style) && style.Group == StorageGroup.Canister
            ? style.Body : original;
        _sprites.LayerSetRsiState(body, state);
        _sprites.LayerSetColor(body, tint);
    }
    // SCM-end

    private void OnGasState(Entity<GasCanisterComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (UI.TryGetOpenUi<GasCanisterBoundUserInterface>(ent.Owner, GasCanisterUiKey.Key, out var bui))
        {
            bui.Update<GasCanisterBoundUserInterfaceState>();
        }
    }

    protected override void DirtyUI(EntityUid uid, GasCanisterComponent? component = null, NodeContainerComponent? nodes = null)
    {
        if (UI.TryGetOpenUi<GasCanisterBoundUserInterface>(uid, GasCanisterUiKey.Key, out var bui))
        {
            bui.Update<GasCanisterBoundUserInterfaceState>();
        }
    }
}
