using System.Numerics;
using Content.Server._WG.Caverns;
using Content.Server.Salvage.Expeditions; // SCM
using Content.Shared._CE.ZLevels.Core.Components;
using Content.Shared._WG.Caverns;
using Content.Shared.Parallax.Biomes;
using Robust.Shared.Map.Components;

namespace Content.Server._CE.ZLevels.Core;

public sealed partial class CEZLevelsSystem
{
    [Dependency] private WGCavernEyeSystem _wgCavernEyes = default!;

    /// <inheritdoc/>
    // Called once the tile above is known to be empty. Pinned, it is a hole wherever it is; on a loaded chunk it is one
    // the hole queue has yet to pin. Anything else is ground nobody has loaded.
    protected override bool WgSealedAbove(Entity<CEZPhysicsComponent> body)
    {
        var xform = Transform(body);

        // SCM-start
        if (TryComp<SalvageExpeditionBasementComponent>(xform.MapUid, out var basement))
        {
            return !TryComp<MapGridComponent>(basement.Surface, out var surface) ||
                   !basement.StairOpenings.Contains(_map.WorldToTile(basement.Surface, surface, _transform.GetWorldPosition(xform)));
        }
        // SCM-end

        if (!TryComp<WGCavernLayerComponent>(xform.MapUid, out var layer)
            || !TryComp<BiomeComponent>(layer.Ground, out var biome)
            || !TryComp<MapGridComponent>(layer.Ground, out var grid))
            return false;

        var index = _map.WorldToTile(layer.Ground, grid, _transform.GetWorldPosition(xform));
        Entity<BiomeComponent> ground = (layer.Ground, biome);

        return !_wgLandingBiome.WgIsPinned(ground, index) && !_wgLandingBiome.WgIsChunkLoaded(ground, index);
    }

    // SCM-start
    private bool WgLimitsViewBelow(EntityUid level) =>
        HasComp<CEZGroundLayerComponent>(level) ||
        TryComp<SalvageExpeditionComponent>(level, out var expedition) && expedition.Basement != null;
    // SCM-end

    /// <summary>Whether the downward eye walk stops under a level: a ground with no hole in view or a cavern.</summary>
    // Only the one cavern under the ground opens, never what lies below it.
    private bool WgEyesStopUnder(EntityUid viewer, EntityUid viewerMap, EntityUid level, Vector2 position, float pvsScale)
    {
        if (HasComp<WGCavernLayerComponent>(level))
            return level != viewerMap;

        return WgLimitsViewBelow(level) // SCM
               && !_wgCavernEyes.SeesCavern(viewer, level, position, GetZEyePvsScale(viewerMap, level, pvsScale));
    }

    // SCM-start: SeesCavern only accepts an observer on the surface itself.
    public (EntityUid Ground, Vector2 Position, float Scale)? WgGroundInView(EntityUid viewer)
    {
        var xform = Transform(viewer);
        if (MaxZLevelsBelowRendering == 0 || xform.MapUid is not { } map || !HasComp<CEZGroundLayerComponent>(map))
            return null;

        var (position, scale) = ViewerOrigin(viewer, xform, CompOrNull<EyeComponent>(viewer));
        return (map, position, scale);
    }
    // SCM-end

    /// <summary>Rebuilds a viewer's z-level eyes on the next tick.</summary>
    public void WgQueueViewerUpdate(EntityUid viewer)
    {
        _dirtyViewers.Add(viewer);
    }
}
