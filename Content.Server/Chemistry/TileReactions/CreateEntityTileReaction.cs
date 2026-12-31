using Content.Shared.Chemistry.Reaction;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Maps;
using Content.Shared.Whitelist;
using Robust.Shared.Map;
using Robust.Shared.Map.Components; // SCM
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using System.Numerics;

namespace Content.Server.Chemistry.TileReactions;

[DataDefinition]
public sealed partial class CreateEntityTileReaction : ITileReaction
{
    [DataField(required: true)]
    public EntProtoId Entity = default!;

    [DataField]
    public FixedPoint2 Usage = FixedPoint2.New(1);

    /// <summary>
    ///     How many of the whitelisted entity can fit on one tile?
    /// </summary>
    [DataField]
    public int MaxOnTile = 1;

    /// <summary>
    ///     The whitelist to use when determining what counts as "max entities on a tile".0
    /// </summary>
    [DataField("maxOnTileWhitelist")]
    public EntityWhitelist? Whitelist;

    [DataField]
    public float RandomOffsetMax = 0.0f;

    // SCM-start
    [DataField]
    public bool FloorResidue;
    // SCM-end

    public FixedPoint2 TileReact(TileRef tile,
        ReagentPrototype reagent,
        FixedPoint2 reactVolume,
        IEntityManager entityManager,
        List<ReagentData>? data)
    {
        // WOLFGATE(Planets) START: spilled chimera blood cannot seed an unbounded planetary hive.
        if (Entity == "ChimeraFleshKudzu" &&
            entityManager.System<Content.Server._WG.Planets.WGPlanetBiomassSystem>().IsPlanet(tile.GridUid))
            return FixedPoint2.Zero;
        // WOLFGATE END

        if (reactVolume < Usage)
            return FixedPoint2.Zero;

        // SCM-start
        if (FloorResidue)
        {
            var turf = entityManager.System<TurfSystem>();
            if (reactVolume <= FixedPoint2.Zero || turf.IsSpace(tile)
                || turf.GetContentTileDefinition(tile) is { WGLiquidDepth: > 0 } or { WGBedDepth: > 0 })
                return FixedPoint2.Zero;

            // Non-colliding floor sprites are absent from the static physics lookup.
            var maps = entityManager.System<SharedMapSystem>();
            var grid = entityManager.GetComponent<MapGridComponent>(tile.GridUid);
            foreach (var uid in maps.GetAnchoredEntities(tile.GridUid, grid, tile.GridIndices))
            {
                if (entityManager.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == Entity.Id)
                    return FixedPoint2.Zero;
            }
        }
        // SCM-end

        if (Whitelist != null)
        {
            var lookup = entityManager.System<EntityLookupSystem>();

            int acc = 0;
            foreach (var ent in lookup.GetEntitiesInTile(tile, LookupFlags.Static))
            {
                var whitelistSystem = entityManager.System<EntityWhitelistSystem>();
                if (whitelistSystem.IsWhitelistPass(Whitelist, ent))
                    acc += 1;

                if (acc >= MaxOnTile)
                    return FixedPoint2.Zero;
            }
        }

        var random = IoCManager.Resolve<IRobustRandom>();
        var xoffs = random.NextFloat(-RandomOffsetMax, RandomOffsetMax);
        var yoffs = random.NextFloat(-RandomOffsetMax, RandomOffsetMax);

        var center = entityManager.System<TurfSystem>().GetTileCenter(tile);
        var pos = center.Offset(new Vector2(xoffs, yoffs));
        entityManager.SpawnAttachedTo(Entity, pos); // SCM

        return Usage;
    }
}
