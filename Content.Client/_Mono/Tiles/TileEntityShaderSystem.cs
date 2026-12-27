using System.Numerics;
using Content.Client.Graphics; // SCM
using Content.Shared._WG.Liquids; // SCM
using Content.Shared.Maps;
using Content.Shared._Mono.Tiles;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Client._Mono.Tiles;

/// <summary>
/// Applies <see cref="ContentTileDefinition.EntityShader"/> to entities standing on a tile that declares one.
/// </summary>
public sealed partial class TileEntityShaderSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _xform = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private TurfSystem _turf = default!;

    // SCM-start: support ocean and flooded decks (Wolfgate #1207).
    [Dependency] private WGLiquidSystem _liquids = default!;
    private const string OceanShader = "SCMOceanSubmerged";
    private const string TileShaderId = "TileEntityShader";
    // SCM-end

    private readonly Dictionary<EntityUid, (string Id, ShaderInstance Instance)> _instances = new();

    /// <summary>
    /// Shader ids already reported as missing. If this ever has a single entry, laugh at the coder who faulted that hard on their shader.
    /// Seriously, it's a single prototype ID.
    /// </summary>
    private readonly HashSet<string> _missing = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<TileShaderTargetComponent, BeforePostShaderRenderEvent>(OnBeforeRender);
        SubscribeLocalEvent<TileShaderTargetComponent, ComponentShutdown>(OnWaterExit); // SCM
    }

    private void OnBeforeRender(Entity<TileShaderTargetComponent> ent, ref BeforePostShaderRenderEvent args)
    {
        if (!_instances.TryGetValue(ent.Owner, out var owned) || args.Id != TileShaderId || args.Shader != owned.Instance)
            return;

        var shader = owned.Instance;

        var xform = Transform(ent.Owner);

        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return;

        var tileSize = grid.TileSize;

        // SCM-start
        var worldToGrid = _xform.GetInvWorldMatrix(gridUid);
        var local = Vector2.Transform(_xform.GetWorldPosition(xform), worldToGrid);
        // SCM-end
        var tile = new Vector2i(
            (int) MathF.Floor(local.X / tileSize),
            (int) MathF.Floor(local.Y / tileSize));

        if (!_map.TryGetTile(grid, tile, out var ownTile))
            return;

        var shaderId = owned.Id; // SCM: a flooded tile overrides its dry shader.

        // SCM-start: the waterline stays relative to the sprite. Only the shoreline follows the grid.
        var bounds = _sprite.GetLocalBounds((ent.Owner, args.Sprite));
        var view = args.Viewport.GetWorldToLocalMatrix();
        if (!Matrix3x2.Invert(view, out var viewToWorld))
            return;

        // SCREEN_UV is bottom-up even on intermediate sprite passes. Viewport pixels are top-down.
        var size = args.Viewport.Size;
        var uvToView = new Matrix3x2(size.X, 0f, 0f, -size.Y, 0f, size.Y);
        var uvToGrid = uvToView * viewToWorld * worldToGrid;
        uvToGrid.Translation -= local;
        var pixelsPerUnit = new Vector2(view.M21, view.M22).Length();

        var west = Matching(gridUid, grid, tile + new Vector2i(-1, 0), shaderId);
        var east = Matching(gridUid, grid, tile + new Vector2i(1, 0), shaderId);
        var south = Matching(gridUid, grid, tile + new Vector2i(0, -1), shaderId);
        var north = Matching(gridUid, grid, tile + new Vector2i(0, 1), shaderId);
        var left = (west ? tile.X - 1 : tile.X) * tileSize;
        var right = (east ? tile.X + 2 : tile.X + 1) * tileSize;
        var bottom = (south ? tile.Y - 1 : tile.Y) * tileSize;
        var top = (north ? tile.Y + 2 : tile.Y + 1) * tileSize;

        // Only a pair of wet sides can extend the rectangle over a dry diagonal.
        var dryCorners = new Vector4(
            west && south && !Matching(gridUid, grid, tile + new Vector2i(-1, -1), shaderId) ? 1f : 0f,
            east && south && !Matching(gridUid, grid, tile + new Vector2i(1, -1), shaderId) ? 1f : 0f,
            west && north && !Matching(gridUid, grid, tile + new Vector2i(-1, 1), shaderId) ? 1f : 0f,
            east && north && !Matching(gridUid, grid, tile + new Vector2i(1, 1), shaderId) ? 1f : 0f);
        var rect = new Vector4(left - local.X, bottom - local.Y, right - local.X, top - local.Y);
        shader.SetParameter("DRY_CORNERS", dryCorners);
        shader.SetParameter("TILE_RECT", rect / tileSize);
        shader.SetParameter("SCREEN_TO_TILE", uvToGrid * (1f / tileSize));
        shader.SetParameter("PIXELS_PER_TILE", pixelsPerUnit * tileSize);
        shader.SetParameter("GROUND", (bounds.Bottom - bounds.Center.Y) / tileSize);
        // SCM-end

        // Also allow any other system to listen to this event and tweak the incoming shader as needed.
        var ev = new TileShaderParametersEvent(shader, _turf.GetContentTileDefinition(ownTile));
        RaiseLocalEvent(ent.Owner, ref ev);
    }


    /// <summary>
    /// Whether the neighbouring tile carries the same shader.
    /// </summary>
    private bool Matching(EntityUid gridUid, MapGridComponent grid, Vector2i indices, string? shaderId) // SCM
    {
        if (!_map.TryGetTile(grid, indices, out var tile))
            return false;

        // SCM-start
        if (shaderId == OceanShader)
            return _liquids.At(gridUid, indices, tile) is { Depth: > 0f, Frozen: false };
        return _turf.GetContentTileDefinition(tile).EntityShader == shaderId;
        // SCM-end
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        // This really shouldn't be an EQE but what can you do; there's a whole host of potential edge cases if it's eventbased.
        var query = EntityQueryEnumerator<TileShaderTargetComponent, SpriteComponent, TransformComponent>();

        while (query.MoveNext(out var uid, out _, out var sprite, out var xform))
        {
            var wanted = GetTileShader(uid, xform); // SCM
            var owned = _instances.TryGetValue(uid, out var existing) ? existing : default;

            if (owned.Instance != null && wanted != owned.Id)
            {
                Release(uid, sprite, owned.Instance);
                owned = default;
            }

            if (wanted == null)
                continue;

            if (owned.Instance == null && !_proto.HasIndex<ShaderPrototype>(wanted)) // SCM
            {
                if (_missing.Add(wanted))
                    Log.Error($"Tile shader '{wanted}' does not exist."); // Fix your fucking prototype

                continue;
            }

            // SCM-start: permit the ocean pass under outlines and stealth.
            if (_sprite.HasPostShader(sprite, TileShaderId) ||
                wanted != OceanShader && _sprite.GetPostShaders(sprite).Count != 0)
                continue;
            // SCM-end

            var instance = owned.Instance ?? _proto.Index<ShaderPrototype>(wanted).InstanceUnique();
            _instances[uid] = (wanted, instance);

            // SCM-start
            _sprite.SetPostShader(sprite, new SpriteComponent.PostShaderArgs(TileShaderId, instance)
            {
                RaiseShaderEvent = true,
                Before = [ContentPostShaderIds.Stealth, .. ContentPostShaderIds.BeforeOutlines],
            });
        }
    }

    private void OnWaterExit(Entity<TileShaderTargetComponent> ent, ref ComponentShutdown args)
    {
        if (!_instances.TryGetValue(ent.Owner, out var owned))
            return;

        if (TryComp<SpriteComponent>(ent, out var sprite))
            Release(ent.Owner, sprite, owned.Instance);
        else
        {
            _instances.Remove(ent.Owner);
            owned.Instance.Dispose();
        }
    }
    // SCM-end

    private void Release(EntityUid uid, SpriteComponent sprite, ShaderInstance instance)
    {
        // SCM: release only the entry installed by this system.
        if (_sprite.TryGetPostShader(sprite, TileShaderId, out var entry) && entry.Shader == instance)
            _sprite.RemovePostShader(sprite, TileShaderId);

        _instances.Remove(uid);
        instance.Dispose();
    }

    private string? GetTileShader(EntityUid uid, TransformComponent xform) // SCM
    {
        // SCM-start: sample the actual deck, including under overlapping hulls.
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var gridComp) ||
            !_map.TryGetTileRef(grid, gridComp, xform.Coordinates, out var tile))
            return null;

        var def = _turf.GetContentTileDefinition(tile);
        if (def.WGLiquidDepth > 0f || HasComp<WGLiquidSurfaceComponent>(tile.GridUid))
        {
            if (_liquids.Contact(uid).Depth > 0f)
                return OceanShader;
            if (def.EntityShader == OceanShader)
                return null;
        }
        return def.EntityShader;
        // SCM-end
    }

}
