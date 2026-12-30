using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices; // SCM
using System.Text; // SCM
using System.Threading;
using System.Threading.Tasks;
using Content.Server.Salvage.Expeditions; // SCM
using Content.Server._SCM.Maps; // SCM
using Content.Shared.NPC;
using Content.Shared.Physics;
using Robust.Shared.Collections;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components; // SCM
using Robust.Shared.Physics.Dynamics; // SCM
using Robust.Shared.Physics.Events;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server.NPC.Pathfinding;

public sealed partial class PathfindingSystem
{
    [Dependency] private GradualMapDeletionSystem _mapDeletion = default!; // SCM
    private static readonly TimeSpan UpdateCooldown = TimeSpan.FromSeconds(0.45);

    // SCM-start
    private const int MaxChunksPerTick = 16;
    private static readonly TimeSpan GridBuildBudget = TimeSpan.FromMilliseconds(5);
    private static readonly TimeSpan SlowGridBuild = TimeSpan.FromMilliseconds(100);
    // SCM-end

    // What relevant collision groups we track for pathfinding.
    // Stuff like chairs have collision but aren't relevant for mobs.
    public const int PathfindingCollisionMask = (int) CollisionGroup.MobMask;
    public const int PathfindingCollisionLayer = (int) CollisionGroup.MobLayer;

    /// <summary>
    ///     If true, UpdateGrid() will not process grids.
    /// </summary>
    /// <remarks>
    ///     Useful if something like a large explosion is in the process of shredding the grid, as it avoids unneccesary
    ///     updating.
    /// </remarks>
    public bool PauseUpdating = false;

    private readonly Stopwatch _stopwatch = new();

    // Probably can't pool polys as there might be old pathfinding refs to them.

    private void InitializeGrid()
    {
        SubscribeLocalEvent<GridInitializeEvent>(OnGridInit);
        SubscribeLocalEvent<GridRemovalEvent>(OnGridRemoved);
        SubscribeLocalEvent<GridPathfindingComponent, ComponentShutdown>(OnGridPathShutdown);
        SubscribeLocalEvent<CollisionChangeEvent>(OnCollisionChange);
        SubscribeLocalEvent<FixturesComponent, EntityTerminatingEvent>(OnObstacleTerminating); // SCM
        SubscribeLocalEvent<CollisionLayerChangeEvent>(OnCollisionLayerChange);
        SubscribeLocalEvent<PhysicsBodyTypeChangedEvent>(OnBodyTypeChange);
        SubscribeLocalEvent<TileChangedEvent>(OnTileChange);
        _transform.OnGlobalMoveEvent += OnMoveEvent;
    }

    private void OnTileChange(ref TileChangedEvent ev)
    {
        foreach (var change in ev.Changes)
        {
            if (change.OldTile.IsEmpty == change.NewTile.IsEmpty)
                continue;

            DirtyChunk(ev.Entity, _maps.GridTileToLocal(ev.Entity, ev.Entity.Comp, change.GridIndices));
        }
    }


    private void OnGridPathShutdown(EntityUid uid, GridPathfindingComponent component, ref ComponentShutdown args) // SCM
    {
        foreach (var chunk in component.Chunks)
        {
            // Invalidate all polygons in case there's portals or the likes.
            foreach (var poly in chunk.Value.Polygons)
            {
                ClearTilePolys(poly);
            }
        }

        component.DirtyChunks.Clear();
        component.Chunks.Clear();
    }

    private void UpdateGrid(ParallelOptions options)
    {
        if (PauseUpdating)
            return;

        var curTime = _timing.CurTime;
#if DEBUG
        var updateCount = 0;
#endif
        _stopwatch.Restart();
        var builtChunks = 0; // SCM

        // We defer chunk updates because rebuilding a navmesh is hella costly
        // Still run even when paused.
        var query = AllEntityQuery<GridPathfindingComponent>();

        while (query.MoveNext(out var uid, out var comp))
        {
            var pathfinding = new Entity<GridPathfindingComponent>(uid, comp);
            // TODO: Dump all this shit and just do it live it's probably fast enough.
            if (comp.DirtyChunks.Count == 0 ||
                curTime < comp.NextUpdate ||
                !_gridQuery.TryGetComponent(uid, out var mapGridComp))
            {
                continue;
            }

            // SCM-start
            if (builtChunks >= MaxChunksPerTick || _stopwatch.Elapsed >= GridBuildBudget)
                break;

            // Both floors are paused and still changing. Keep dirty chunks until the layout is final.
            if (MetaData(uid).EntityPaused)
            {
                if (_mapDeletion.IsDeleting(uid))
                    continue;

                var surface = TryComp<SalvageExpeditionBasementComponent>(uid, out var lower) ? lower.Surface : uid;
                if (TryComp<SalvageExpeditionComponent>(surface, out var expedition) && (expedition.Generating || expedition.Closing))
                    continue;
            }
            // SCM-end

            var dirtyPortals = comp.DirtyPortals;
            dirtyPortals.Clear();

            // TODO: Often we invalidate the entire chunk when it might be something as simple as an airlock change
            // Would be better to handle that though this was safer and max it's taking is like 1-2ms every half-second.
            // WOLFGATE(Planets) START: a planet layer builds only the dirty chunks near someone, a slice an update
            var building = WgChunksToBuild(uid, comp);
            if (building.Count == 0)
                continue;

            var dirt = new GridPathfindingChunk[Math.Min(building.Count, MaxChunksPerTick - builtChunks)]; // SCM
            var idx = 0;

            // foreach (var origin in comp.DirtyChunks)
            foreach (var origin in building)
            // WOLFGATE END
            {
                // SCM-start
                if (idx >= dirt.Length)
                    break;
                // SCM-end
                var chunk = GetChunk(origin, uid, pathfinding);
                dirt[idx] = chunk;
                idx++;
            }

            builtChunks += dirt.Length; // SCM
            CollectionsMarshal.GetValueRefOrAddDefault(_navBuilt, uid, out _) += dirt.Length; // SCM
            var gridStart = _stopwatch.Elapsed; // SCM

            // We force clear portals in a single-threaded context to be safe
            // as they may not be thread-safe to touch.
            foreach (var chunk in dirt)
            {
                foreach (var (_, poly) in chunk.PortalPolys)
                {
                    ClearPoly(poly);
                }

                chunk.PortalPolys.Clear();

                foreach (var portal in chunk.Portals)
                {
                    dirtyPortals.Add(portal);
                }
            }

            // TODO: Inflate grid bounds slightly and get chunks.
            // This is for map <> grid pathfinding

            // Without parallel this is roughly 3x slower on my desktop.
            using (_prof.Group("Navmesh breadcrumbs")) // SCM
            Parallel.For(0, dirt.Length, options, i =>
            {
                BuildBreadcrumbs(dirt[i], (uid, mapGridComp));
            });
            var breadcrumbsTime = _stopwatch.Elapsed - gridStart; // SCM

            const int Division = 4;

            // You can safely do this in parallel as long as no neighbor chunks are being touched in the same iteration.
            // You essentially do bottom left, bottom right, top left, top right in quadrants.
            // For each 4x4 block of chunks.

            // i.e. first iteration: 0,0; 2,0; 0,2
            // second iteration: 1,0; 3,0; 1;2
            // third iteration: 0,1; 2,1; 0,3 etc

            for (var it = 0; it < Division; it++)
            {
                var it1 = it;

                Parallel.For(0, dirt.Length, options, j =>
                {
                    var chunk = dirt[j];
                    // Check if the chunk is safe on this iteration.
                    var x = Math.Abs(chunk.Origin.X % 2);
                    var y = Math.Abs(chunk.Origin.Y % 2);
                    var index = x * 2 + y;

                    if (index != it1)
                        return;

                    ClearOldPolys(uid, chunk); // SCM
                });
            }

            // TODO: You can probably skimp on some neighbor chunk caches
            for (var it = 0; it < Division; it++)
            {
                var it1 = it;

                Parallel.For(0, dirt.Length, options, j =>
                {
                    var chunk = dirt[j];
                    // Check if the chunk is safe on this iteration.
                    var x = Math.Abs(chunk.Origin.X % 2);
                    var y = Math.Abs(chunk.Origin.Y % 2);
                    var index = x * 2 + y;

                    if (index != it1)
                        return;

                    BuildNavmesh(chunk, pathfinding);
#if DEBUG
                    Interlocked.Increment(ref updateCount);
#endif
                });
            }

            var navmeshTime = _stopwatch.Elapsed - gridStart; // SCM

            // Handle portals at the end after having cleared their neighbors above.
            // We do this because there's no guarantee of where these are for chunks.
            foreach (var portal in dirtyPortals)
            {
                var polyA = GetPoly(portal.CoordinatesA);
                var polyB = GetPoly(portal.CoordinatesB);

                if (polyA == null || polyB == null)
                    continue;

                DebugTools.Assert((polyA.Data.Flags & PathfindingBreadcrumbFlag.Invalid) == 0x0);
                DebugTools.Assert((polyB.Data.Flags & PathfindingBreadcrumbFlag.Invalid) == 0x0);
                var chunkA = GetChunk(polyA.ChunkOrigin, polyA.GraphUid);
                var chunkB = GetChunk(polyB.ChunkOrigin, polyB.GraphUid);

                chunkA.PortalPolys.TryAdd(portal, polyA);
                chunkB.PortalPolys.TryAdd(portal, polyB);
                AddNeighbors(polyA, polyB);
            }

            // SCM-start
            var gridTime = _stopwatch.Elapsed - gridStart;
            if (gridTime > SlowGridBuild)
            {
                Log.Warning($"Navmesh rebuild of {ToPrettyString(uid)} took {gridTime.TotalMilliseconds:F0} ms for {dirt.Length} chunks " +
                            $"(breadcrumbs {breadcrumbsTime.TotalMilliseconds:F0}, polys {(navmeshTime - breadcrumbsTime).TotalMilliseconds:F0}, " +
                            $"portals {dirtyPortals.Count} {(gridTime - navmeshTime).TotalMilliseconds:F0}), {comp.DirtyChunks.Count - dirt.Length} chunks left");
            }

            if (dirt.Length == comp.DirtyChunks.Count)
            {
                comp.DirtyChunks.Clear();
                continue;
            }

            foreach (var chunk in dirt)
            {
                comp.DirtyChunks.Remove(chunk.Origin);
            }
            // SCM-end
        }

        ReportNavBuilds(curTime); // SCM
    }

    // SCM-start
    private static readonly TimeSpan NavReportPeriod = TimeSpan.FromMinutes(10);
    private readonly Dictionary<EntityUid, int> _navBuilt = new();
    private readonly List<KeyValuePair<EntityUid, int>> _navSorted = new();
    private TimeSpan _nextNavReport;

    private void ReportNavBuilds(TimeSpan curTime)
    {
        if (curTime < _nextNavReport)
            return;

        if (_nextNavReport != TimeSpan.Zero && _navBuilt.Count > 0)
        {
            _navSorted.Clear();
            _navSorted.AddRange(_navBuilt);
            _navSorted.Sort((a, b) => b.Value.CompareTo(a.Value));

            var total = 0;
            foreach (var (_, count) in _navSorted)
            {
                total += count;
            }

            var sb = new StringBuilder($"Navmesh {NavReportPeriod.TotalMinutes:F0} min: {total} chunks on {_navSorted.Count} grids");
            for (var i = 0; i < _navSorted.Count && i < 8; i++)
            {
                var (grid, count) = _navSorted[i];
                sb.Append(i == 0 ? ": " : ", ");
                sb.Append($"{count} {(Exists(grid) ? ToPrettyString(grid) : grid.ToString())}");
            }

            Log.Info(sb.ToString());
        }

        _navBuilt.Clear();
        _nextNavReport = curTime + NavReportPeriod;
    }
    // SCM-end

    private bool IsBodyRelevant(FixturesComponent fixtures)
    {
        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (!fixture.Hard)
                continue;

            if ((fixture.CollisionMask & PathfindingCollisionLayer) != 0x0 ||
                (fixture.CollisionLayer & PathfindingCollisionMask) != 0x0)
            {
                return true;
            }
        }

        return false;
    }

    // SCM-start
    // Detaching a deleted obstacle can remove it from the grid without a collision change.
    private void OnObstacleTerminating(EntityUid uid, FixturesComponent fixtures, ref EntityTerminatingEvent args)
    {
        if (!IsBodyRelevant(fixtures) ||
            !_xformQuery.TryGetComponent(uid, out var xform) ||
            xform.GridUid is not { } grid ||
            xform.ParentUid != grid ||
            TerminatingOrDeleted(grid))
        {
            return;
        }

        if (TryQueueGridUpdate(grid, out var chunks))
            chunks.Add(GetOrigin(xform.LocalPosition));
    }
    // SCM-end

    private void OnCollisionChange(ref CollisionChangeEvent ev)
    {
        var xform = Transform(ev.BodyUid);

        if (xform.GridUid == null)
            return;

        // This will also rebuild on door open / closes which I think is good?
        var aabb = _lookup.GetAABBNoContainer(ev.BodyUid, xform.Coordinates.Position, xform.LocalRotation);
        DirtyChunkArea(xform.GridUid.Value, aabb);
    }

    private void OnCollisionLayerChange(ref CollisionLayerChangeEvent ev)
    {
        var xform = Transform(ev.Body);

        if (xform.GridUid == null)
            return;

        var aabb = _lookup.GetAABBNoContainer(ev.Body, xform.Coordinates.Position, xform.LocalRotation);
        DirtyChunkArea(xform.GridUid.Value, aabb);
    }

    private void OnBodyTypeChange(ref PhysicsBodyTypeChangedEvent ev)
    {
        if (TryComp(ev.Entity, out TransformComponent? xform) &&
            xform.GridUid != null)
        {
            var aabb = _lookup.GetAABBNoContainer(ev.Entity, xform.Coordinates.Position, xform.LocalRotation);
            DirtyChunkArea(xform.GridUid.Value, aabb);
        }
    }

    [Dependency] private EntityQuery<PhysicsComponent> _moveBodyQuery = default!; // SCM

    private void OnMoveEvent(ref MoveEvent ev)
    {
        // SCM-start
        if (_moveBodyQuery.TryGetComponent(ev.Sender, out var moveBody) &&
            (!moveBody.Hard ||
             ((moveBody.CollisionMask & PathfindingCollisionLayer) == 0x0 &&
              (moveBody.CollisionLayer & PathfindingCollisionMask) == 0x0)))
        {
            return;
        }
        // SCM-end

        if (!_fixturesQuery.TryGetComponent(ev.Sender, out var fixtures) ||
            !IsBodyRelevant(fixtures) ||
            _gridQuery.HasComponent(ev.Sender))
        {
            return;
        }

        var gridUid = ev.Component.GridUid;
        var oldGridUid = ev.OldPosition.EntityId == ev.NewPosition.EntityId
            ? gridUid
            : _transform.GetGrid((ev.Entity.Owner, ev.Component));

        if (oldGridUid != null && oldGridUid != gridUid)
        {
            var aabb = _lookup.GetAABBNoContainer(ev.Sender, ev.OldPosition.Position, ev.OldRotation);
            DirtyChunkArea(oldGridUid.Value, aabb);
        }

        if (gridUid != null)
        {
            var aabb = _lookup.GetAABBNoContainer(ev.Sender, ev.NewPosition.Position, ev.NewRotation);
            DirtyChunkArea(gridUid.Value, aabb);
        }
    }

    private void OnGridInit(GridInitializeEvent ev)
    {
        EnsureComp<GridPathfindingComponent>(ev.EntityUid);

        // Pathfinder refactor
        var mapGrid = Comp<MapGridComponent>(ev.EntityUid);

        for (var x = Math.Floor(mapGrid.LocalAABB.Left); x <= Math.Ceiling(mapGrid.LocalAABB.Right + ChunkSize); x += ChunkSize)
        {
            for (var y = Math.Floor(mapGrid.LocalAABB.Bottom); y <= Math.Ceiling(mapGrid.LocalAABB.Top + ChunkSize); y += ChunkSize)
            {
                DirtyChunk(ev.EntityUid, _maps.GridTileToLocal(ev.EntityUid, mapGrid, new Vector2i((int)x, (int)y)));
            }
        }
    }

    private void OnGridRemoved(GridRemovalEvent ev)
    {
        RemComp<GridPathfindingComponent>(ev.EntityUid);
    }

    // SCM-start
    private bool TryQueueGridUpdate(EntityUid gridUid, [NotNullWhen(true)] out HashSet<Vector2i>? chunks)
    {
        chunks = null;
        if (!TryComp<GridPathfindingComponent>(gridUid, out var comp))
            return false;

        // A new change must not postpone an overdue batch. NextUpdate is adjusted on unpause.
        chunks = comp.DirtyChunks;
        var currentTime = _timing.CurTime;
        if (chunks.Count == 0 && comp.NextUpdate < currentTime && !MetaData(gridUid).EntityPaused)
            comp.NextUpdate = currentTime + UpdateCooldown;

        return true;
    }

    private void DirtyChunk(EntityUid gridUid, EntityCoordinates coordinates)
    {
        if (TryQueueGridUpdate(gridUid, out var chunks))
            chunks.Add(GetOrigin(coordinates, gridUid));
    }

    private void DirtyChunkArea(EntityUid gridUid, Box2 aabb)
    {
        if (!TryQueueGridUpdate(gridUid, out var chunks))
            return;

        // This assumes you never have bounds equal to or larger than 2 * ChunkSize.
        var left = (int) Math.Floor(aabb.Left / ChunkSize);
        var right = (int) Math.Floor(aabb.Right / ChunkSize);
        var bottom = (int) Math.Floor(aabb.Bottom / ChunkSize);
        var top = (int) Math.Floor(aabb.Top / ChunkSize);
        chunks.Add(new Vector2i(left, bottom));
        chunks.Add(new Vector2i(right, top));
        chunks.Add(new Vector2i(right, bottom));
        chunks.Add(new Vector2i(left, top));
    }
    // SCM-end

    private GridPathfindingChunk GetChunk(Vector2i origin, EntityUid uid, GridPathfindingComponent? component = null)
    {
        if (!Resolve(uid, ref component))
        {
            throw new InvalidOperationException();
        }

        if (component.Chunks.TryGetValue(origin, out var chunk))
            return chunk;

        chunk = new GridPathfindingChunk()
        {
            Origin = origin,
        };

        component.Chunks[origin] = chunk;
        return chunk;
    }

    private bool TryGetChunk(Vector2i origin, GridPathfindingComponent component, [NotNullWhen(true)] out GridPathfindingChunk? chunk)
    {
        return component.Chunks.TryGetValue(origin, out chunk);
    }

    private byte GetIndex(int x, int y)
    {
        return (byte) (x * ChunkSize + y);
    }

    private Vector2i GetOrigin(Vector2 localPos)
    {
        return new Vector2i((int) Math.Floor(localPos.X / ChunkSize), (int) Math.Floor(localPos.Y / ChunkSize));
    }

    private Vector2i GetOrigin(EntityCoordinates coordinates, EntityUid gridUid)
    {
        var localPos = Vector2.Transform(_transform.ToMapCoordinates(coordinates).Position, _transform.GetInvWorldMatrix(gridUid));
        return new Vector2i((int) Math.Floor(localPos.X / ChunkSize), (int) Math.Floor(localPos.Y / ChunkSize));
    }

    // SCM-start
    [System.Runtime.CompilerServices.InlineArray(SubStep * SubStep)]
    private struct TileSamples
    {
        private PathfindingData _first;
    }

    private void BuildBreadcrumbs(GridPathfindingChunk chunk, Entity<MapGridComponent> grid)
    {
        var points = chunk.Points;
        var gridOrigin = chunk.Origin * ChunkSize;
        var available = new HashSet<EntityUid>();
        var fixtures = new ValueList<Fixture>();
        var tilePolys = new ValueList<Box2i>(SubStep);
        var chunkPolys = chunk.BufferPolygons;
        chunkPolys.Clear();

        var samples = new TileSamples();
        for (var x = 0; x < ChunkSize; x++)
        {
            for (var y = 0; y < ChunkSize; y++)
            {
                BuildTile(x, y, samples);
            }
        }

        SendBreadcrumbs(chunk, grid);

        void BuildTile(int x, int y, Span<PathfindingData> dataPoints)
        {
            var tilePos = new Vector2i(x, y) + gridOrigin;
            var tile = _maps.GetTileRef(grid.Owner, grid.Comp, tilePos);
            var flags = tile.Tile.IsEmpty ? PathfindingBreadcrumbFlag.Space : PathfindingBreadcrumbFlag.None;
            var firstPoint = new Vector2(StepOffset + gridOrigin.X + x, StepOffset + gridOrigin.Y + y);
            dataPoints.Clear();
            available.Clear();
            _lookup.GetLocalEntitiesIntersecting(grid.Owner, tilePos, available,
                flags: LookupFlags.Dynamic | LookupFlags.Static, gridComp: grid.Comp);

            // Keep the lookup order. Earlier bodies can already cover a fixture's layer and mask.
            foreach (var ent in available)
            {
                if (!_fixturesQuery.TryGetComponent(ent, out var body) || !IsBodyRelevant(body))
                    continue;

                var xform = _xformQuery.GetComponent(ent);
                if (xform.ParentUid != grid.Owner ||
                    _maps.LocalToTile(grid.Owner, grid.Comp, xform.Coordinates) != tilePos)
                {
                    continue;
                }

                // Reuse the hard fixture list across bodies (wizden#44340).
                fixtures.Clear();
                foreach (var fixture in body.Fixtures.Values)
                {
                    if (fixture.Hard)
                        fixtures.Add(fixture);
                }

                SampleBody(ent, new Transform(xform.LocalPosition, xform.LocalRotation), fixtures.Span, firstPoint, dataPoints);
            }

            // Flags accumulate in scan order within a tile. Masks and damage are per point.
            var uniform = true;
            for (var subX = 0; subX < SubStep; subX++)
            {
                for (var subY = 0; subY < SubStep; subY++)
                {
                    var xOffset = x * SubStep + subX;
                    var yOffset = y * SubStep + subY;
                    ref var sample = ref dataPoints[subX * SubStep + subY];
                    flags |= sample.Flags;
                    sample.Flags = flags;
                    uniform &= sample.Equals(dataPoints[0]);
                    points[xOffset, yOffset] = new PathfindingBreadcrumb
                    {
                        Coordinates = new Vector2i(xOffset, yOffset),
                        Data = sample,
                    };
                }
            }

            var tileIndex = GetIndex(x, y);
            var polyOffset = gridOrigin + new Vector2(x, y);
            if (uniform)
            {
                chunkPolys.Add((tileIndex, new Box2(polyOffset, polyOffset + Vector2.One), dataPoints[0]));
                return;
            }

            // Split each column into runs, then combine adjacent runs of the same height.
            tilePolys.Clear();
            var data = dataPoints[0];
            var start = Vector2i.Zero;

            for (var i = 0; i < SubStep * SubStep; i++)
            {
                var ix = i / SubStep;
                var iy = i % SubStep;

                var nextX = (i + 1) / SubStep;
                var nextY = (i + 1) % SubStep;

                // End point
                if (iy == SubStep - 1 ||
                    !dataPoints[i + 1].Equals(data))
                {
                    tilePolys.Add(new Box2i(start, new Vector2i(ix, iy)));

                    if (i < (SubStep * SubStep) - 1)
                    {
                        start = new Vector2i(nextX, nextY);
                        data = dataPoints[i + 1];
                    }
                }
            }

            // Now combine the lines
            var anyCombined = true;

            while (anyCombined)
            {
                anyCombined = false;

                for (var i = 0; i < tilePolys.Count; i++)
                {
                    var poly = tilePolys[i];
                    data = dataPoints[poly.Left * SubStep + poly.Bottom];

                    for (var j = i + 1; j < tilePolys.Count; j++)
                    {
                        var nextPoly = tilePolys[j];
                        var nextData = dataPoints[nextPoly.Left * SubStep + nextPoly.Bottom];

                        if (poly.Bottom == nextPoly.Bottom &&
                            poly.Top == nextPoly.Top &&
                            poly.Right + 1 == nextPoly.Left &&
                            data.Equals(nextData))
                        {
                            tilePolys.RemoveAt(j);
                            j--;
                            poly = new Box2i(poly.Left, poly.Bottom, poly.Right + 1, poly.Top);
                            anyCombined = true;
                        }
                    }

                    tilePolys[i] = poly;
                }
            }

            foreach (var poly in tilePolys)
            {
                var box = new Box2((Vector2) poly.BottomLeft / SubStep + polyOffset,
                    (Vector2) (poly.TopRight + Vector2i.One) / SubStep + polyOffset);
                var polyData = dataPoints[poly.Left * SubStep + poly.Bottom];

                chunkPolys.Add((tileIndex, box, polyData));
            }
        }
    }

    private void SampleBody(EntityUid ent, Transform transform, ReadOnlySpan<Fixture> fixtures,
        Vector2 firstPoint, Span<PathfindingData> samples)
    {
        var resolved = false;
        var flags = PathfindingBreadcrumbFlag.None;
        var damage = 0f;
        for (var x = 0; x < SubStep; x++)
        {
            for (var y = 0; y < SubStep; y++)
            {
                var point = firstPoint + new Vector2((float) x / SubStep, (float) y / SubStep);
                ref var sample = ref samples[x * SubStep + y];
                var colliding = false;
                foreach (var fixture in fixtures)
                {
                    if ((sample.CollisionMask & fixture.CollisionMask) == fixture.CollisionMask &&
                        (sample.CollisionLayer & fixture.CollisionLayer) == fixture.CollisionLayer)
                    {
                        continue;
                    }

                    var intersects = false;
                    foreach (var proxy in fixture.Proxies)
                    {
                        if (!proxy.AABB.Contains(point))
                            continue;

                        intersects = true;
                        break;
                    }

                    if (!intersects || !_fixtures.TestPoint(fixture.Shape, transform, point))
                        continue;

                    sample.CollisionLayer |= fixture.CollisionLayer;
                    sample.CollisionMask |= fixture.CollisionMask;
                    colliding = true;
                }

                if (!colliding)
                    continue;

                // Only query metadata on the first hit. A body can have several hard fixtures.
                if (!resolved)
                {
                    if (_accessQuery.HasComponent(ent))
                        flags |= PathfindingBreadcrumbFlag.Access;
                    if (_doorQuery.HasComponent(ent))
                        flags |= PathfindingBreadcrumbFlag.Door;
                    if (_climbableQuery.HasComponent(ent))
                        flags |= PathfindingBreadcrumbFlag.Climb;
                    if (_destructibleQuery.TryGetComponent(ent, out var destructible))
                        damage = _destructible.DestroyedAt(ent, destructible).Float();

                    resolved = true;
                }

                sample.Flags |= flags;
                sample.Damage += damage;
            }
        }
    }
    // SCM-end

    /// <summary>
    /// Clears all of the polygons on a tile.
    /// </summary>
    private void ClearTilePolys(List<PathPoly> polys)
    {
        foreach (var poly in polys)
        {
            ClearPoly(poly);
        }

        polys.Clear();
    }

    /// <summary>
    /// Clears a polygon and invalidates its flags if anyone still has a reference to it.
    /// </summary>
    private void ClearPoly(PathPoly poly)
    {
        if (poly.HasNeighbors) // Mono - guard check
        {
            foreach (var neighbor in poly.Neighbors)
            {
                neighbor.Neighbors.Remove(poly);
            }
            poly.Neighbors.Clear(); // Mono
        }
        // If any paths have a ref to it let them know that the class is no longer a valid node.
        poly.Data.Flags = PathfindingBreadcrumbFlag.Invalid;
        // SCM: avoid materializing a new neighbor set for an isolated poly.
    }

    // SCM-start: this phase runs after the parallel geometry pass, before rebuilding edges.
    private void ClearOldPolys(EntityUid grid, GridPathfindingChunk chunk)
    {
        var buffer = CollectionsMarshal.AsSpan(chunk.BufferPolygons);
        var end = 0;
        for (var index = 0; index < chunk.Polygons.Length; index++)
        {
            var start = end;
            while (end < buffer.Length && buffer[end].Tile == index)
                end++;

            var next = buffer[start..end];
            var existing = chunk.Polygons[index];
            var equivalent = existing.Count == next.Length;
            for (var i = 0; equivalent && i < next.Length; i++)
            {
                var old = existing[i];
                equivalent = old.Box.Equals(next[i].Box) && old.Data.IsEquivalent(next[i].Data);
            }

            // Grid, chunk and tile are implicit in the owning list. Only damage may
            // change without invalidating nodes held by a running path request.
            if (equivalent)
            {
                for (var i = 0; i < next.Length; i++)
                    existing[i].Data.Damage = next[i].Data.Damage;
                continue;
            }

            ClearTilePolys(existing);
            foreach (ref readonly var poly in next)
                existing.Add(new PathPoly(grid, chunk.Origin, poly.Tile, poly.Box, poly.Data));
        }
    }
    // SCM-end

    // SCM-start
    private void BuildNavmesh(GridPathfindingChunk chunk, Entity<GridPathfindingComponent> pathfinding)
    {
        var chunkPolys = chunk.Polygons; // SCM: timing is already collected by UpdateGrid
        var component = pathfinding.Comp;
        component.Chunks.TryGetValue(chunk.Origin + new Vector2i(-1, 0), out var leftChunk);
        component.Chunks.TryGetValue(chunk.Origin + new Vector2i(0, -1), out var bottomChunk);
        component.Chunks.TryGetValue(chunk.Origin + new Vector2i(1, 0), out var rightChunk);
        component.Chunks.TryGetValue(chunk.Origin + new Vector2i(0, 1), out var topChunk);

        // Now we can get the neighbors for our tile polys
        for (var x = 0; x < ChunkSize; x++)
        {
            for (var y = 0; y < ChunkSize; y++)
            {
                var index = GetIndex(x, y);
                var tile = chunkPolys[index];

                // Internal links are bidirectional. On a partial rebuild we still need all four borders.
                var left = x == 0 ? leftChunk?.Polygons[GetIndex(ChunkSize - 1, y)] : null;
                var bottom = y == 0 ? bottomChunk?.Polygons[GetIndex(x, ChunkSize - 1)] : null;
                var top = y + 1 < ChunkSize ? chunkPolys[GetIndex(x, y + 1)] : topChunk?.Polygons[GetIndex(x, 0)];
                var right = x + 1 < ChunkSize ? chunkPolys[GetIndex(x + 1, y)] : rightChunk?.Polygons[GetIndex(0, y)];

                for (var i = 0; i < tile.Count; i++)
                {
                    var poly = tile[i];
                    var enlarged = poly.Box.Enlarged(StepOffset);

                    // Preserve insertion order for paths with equal costs.
                    if (i + 1 < tile.Count)
                        LinkNeighbors(poly, enlarged, tile, i + 1);
                    if (left != null)
                        LinkNeighbors(poly, enlarged, left);
                    if (bottom != null)
                        LinkNeighbors(poly, enlarged, bottom);
                    if (top != null)
                        LinkNeighbors(poly, enlarged, top);
                    if (right != null)
                        LinkNeighbors(poly, enlarged, right);
                }
            }
        }

        SendPolys(chunk, pathfinding, chunkPolys);
    }

    private void LinkNeighbors(PathPoly poly, Box2 enlarged, List<PathPoly> tile, int start = 0)
    {
        for (var i = start; i < tile.Count; i++)
        {
            var neighbor = tile[i];
            var overlap = Box2.Area(enlarged.Intersect(neighbor.Box.Enlarged(StepOffset)));
            if (overlap <= 0.5f / SubStep)
                continue;

            AddNeighbors(poly, neighbor);
        }
    }
    // SCM-end

    private void AddNeighbors(PathPoly polyA, PathPoly polyB)
    {
        DebugTools.Assert((polyA.Data.Flags & PathfindingBreadcrumbFlag.Invalid) == 0x0);
        DebugTools.Assert((polyB.Data.Flags & PathfindingBreadcrumbFlag.Invalid) == 0x0);
        polyA.Neighbors.Add(polyB);
        polyB.Neighbors.Add(polyA);
    }
}
