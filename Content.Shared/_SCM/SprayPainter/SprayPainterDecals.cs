using Content.Shared.Decals;
using System.Numerics; // SCM

namespace Content.Shared._SCM.SprayPainter;

public static class SprayPainterDecals
{
    // SCM-start
    // A rotated 3x3 decal can extend just over 3.6 tiles from its lower-left anchor.
    public const float MaxExtent = 4f;

    // Rotation and off-grid placement can put the anchor across either chunk boundary.
    public static IEnumerable<DecalGridComponent.DecalChunk> NearbyChunks(DecalGridComponent grid, Vector2 point)
    {
        var min = SharedDecalSystem.GetChunkIndices(point - new Vector2(MaxExtent));
        var max = SharedDecalSystem.GetChunkIndices(point + Vector2.One);
        for (var y = min.Y; y <= max.Y; y++)
        for (var x = min.X; x <= max.X; x++)
        {
            if (grid.ChunkCollection.ChunkCollection.TryGetValue(new Vector2i(x, y), out var chunk))
                yield return chunk;
        }
    }
    // SCM-end

    /// <summary>
    /// Station markings can be painted and removed, dirt and other decals cannot.
    /// </summary>
    public static bool IsPaintable(DecalPrototype proto)
    {
        return (proto.Tags.Contains("station") || proto.Tags.Contains("markings"))
            && !proto.Tags.Contains("dirty");
    }
}
