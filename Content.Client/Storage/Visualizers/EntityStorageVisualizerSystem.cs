using Content.Shared._SCM.SprayPainter; // SCM
using Robust.Shared.Utility; // SCM
using Content.Shared.Storage;
using Robust.Client.GameObjects;

namespace Content.Client.Storage.Visualizers;

public sealed class EntityStorageVisualizerSystem : VisualizerSystem<EntityStorageVisualsComponent>
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<EntityStorageVisualsComponent, ComponentInit>(OnComponentInit);
    }

    /// <summary>
    /// Sets the base sprite to this layer. Exists to make the inheritance tree less boilerplate-y.
    /// </summary>
    private void OnComponentInit(EntityUid uid, EntityStorageVisualsComponent comp, ComponentInit args)
    {
        if (comp.StateBaseClosed == null)
            return;

        comp.StateBaseOpen ??= comp.StateBaseClosed;
        if (!TryComp<SpriteComponent>(uid, out var sprite))
            return;

        SpriteSystem.LayerSetRsiState((uid, sprite), StorageVisualLayers.Base, comp.StateBaseClosed);
    }

    protected override void OnAppearanceChange(EntityUid uid, EntityStorageVisualsComponent comp, ref AppearanceChangeEvent args)
    {
        if (args.Sprite == null
        || !AppearanceSystem.TryGetData<bool>(uid, StorageVisuals.Open, out var open, args.Component))
            return;

        // SCM-start
        if (AppearanceSystem.TryGetData<string>(uid, StorageVisuals.PaintFinish, out var key, args.Component)
            && SpriteSystem.TryGetLayer((uid, args.Sprite), StorageVisualLayers.Base, out var body, false)
            && SpriteSystem.TryGetLayer((uid, args.Sprite), StorageVisualLayers.Door, out var door, false))
        {
            var original = comp.Original ??= new(body.RSI, body.State, body.Color, door.RSI, door.State, door.Color);
            var tint = AppearanceSystem.TryGetData<Color>(uid, StorageVisuals.PaintTint, out var color, args.Component)
                ? color : Color.White;
            SpriteSystem.LayerSetColor(body, original.BodyColor * tint);
            SpriteSystem.LayerSetColor(door, original.DoorColor * tint);

            if (StorageFinish.Catalog.TryGetValue(key, out var style) && style.Group != StorageGroup.Canister)
            {
                var path = new ResPath(style.Path);
                SpriteSystem.LayerSetRsi(body, path, style.Base);
                SpriteSystem.LayerSetRsi(door, path, open ? style.Open : style.Closed);
                SpriteSystem.LayerSetVisible(door, true);
                if ((open ? comp.OpenDrawDepth : comp.ClosedDrawDepth) is { } depth)
                    SpriteSystem.SetDrawDepth((uid, args.Sprite), depth);
                return;
            }

            // Restore layer overrides before applying the native open/closed state below.
            SpriteSystem.LayerSetRsi(body, original.Body, original.BodyState);
            SpriteSystem.LayerSetRsi(door, original.Door, original.DoorState);
        }
        // SCM-end

        // Open/Closed state for the storage entity.
        if (SpriteSystem.LayerMapTryGet((uid, args.Sprite), StorageVisualLayers.Door, out _, false))
        {
            if (open)
            {
                if (comp.OpenDrawDepth != null)
                    SpriteSystem.SetDrawDepth((uid, args.Sprite), comp.OpenDrawDepth.Value);

                if (comp.StateDoorOpen != null)
                {
                    SpriteSystem.LayerSetRsiState((uid, args.Sprite), StorageVisualLayers.Door, comp.StateDoorOpen);
                    SpriteSystem.LayerSetVisible((uid, args.Sprite), StorageVisualLayers.Door, true);
                }
                else
                {
                    SpriteSystem.LayerSetVisible((uid, args.Sprite), StorageVisualLayers.Door, false);
                }

                if (comp.StateBaseOpen != null)
                    SpriteSystem.LayerSetRsiState((uid, args.Sprite), StorageVisualLayers.Base, comp.StateBaseOpen);
            }
            else
            {
                if (comp.ClosedDrawDepth != null)
                    SpriteSystem.SetDrawDepth((uid, args.Sprite), comp.ClosedDrawDepth.Value);

                if (comp.StateDoorClosed != null)
                {
                    SpriteSystem.LayerSetRsiState((uid, args.Sprite), StorageVisualLayers.Door, comp.StateDoorClosed);
                    SpriteSystem.LayerSetVisible((uid, args.Sprite), StorageVisualLayers.Door, true);
                }
                else
                    SpriteSystem.LayerSetVisible((uid, args.Sprite), StorageVisualLayers.Door, false);

                if (comp.StateBaseClosed != null)
                    SpriteSystem.LayerSetRsiState((uid, args.Sprite), StorageVisualLayers.Base, comp.StateBaseClosed);
            }
        }
    }
}

public enum StorageVisualLayers : byte
{
    Base,
    Door
}
