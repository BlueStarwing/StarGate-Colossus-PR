using Robust.Client.Placement;
using Robust.Client.Placement.Modes;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.Client._SCM.Barricades;

public sealed class AlignBarricadeEdge(PlacementSystem manager) : SnapgridCenter(manager)
{
    public override void AlignPlacementMode(ScreenCoordinates mouseScreen)
    {
        base.AlignPlacementMode(mouseScreen);
        if (Grid == null || pManager.PlacementType != PlacementSystem.PlacementTypes.None)
            return;

        // SnapgridCenter already selected the grid under the cursor.
        var cursor = EntityManager.System<SharedTransformSystem>()
            .ToCoordinates(MouseCoords.EntityId, EyeManager.PixelToMap(mouseScreen.Position));
        var offset = cursor.Position - MouseCoords.Position;
        if (offset.LengthSquared() < 0.01f)
            return;

        var direction = offset.ToWorldAngle().GetCardinalDir();
        if (pManager.Direction != direction)
            pManager.Direction = direction;
    }
}
