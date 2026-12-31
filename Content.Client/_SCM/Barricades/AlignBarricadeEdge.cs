using Robust.Client.Placement;
using Robust.Client.Placement.Modes;
using Robust.Shared.Map;

namespace Content.Client._SCM.Barricades;

public sealed class AlignBarricadeEdge(PlacementSystem manager) : SnapgridCenter(manager)
{
    public override void AlignPlacementMode(ScreenCoordinates mouseScreen)
    {
        base.AlignPlacementMode(mouseScreen);
        if (Grid == null || pManager.PlacementType != PlacementSystem.PlacementTypes.None)
            return;

        // Both positions are grid-local, so rotating the camera or the grid keeps the selected edge.
        var offset = ScreenToCursorGrid(mouseScreen).Position - MouseCoords.Position;
        if (offset.LengthSquared() < 0.01f)
            return;

        var direction = offset.ToWorldAngle().GetCardinalDir();
        if (pManager.Direction != direction)
            pManager.Direction = direction;
    }
}
