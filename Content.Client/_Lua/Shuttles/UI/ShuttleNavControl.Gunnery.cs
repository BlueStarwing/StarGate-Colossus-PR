using System.Numerics;
using Content.Shared._Mono.FireControl;
// SCM-start
using Content.Shared._Crescent.ShipShields;
using Content.Shared._Mono.Radar;
// SCM-end
using Robust.Client.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Physics;

namespace Content.Client.Shuttles.UI;

/// <summary>
/// Aim lines for the weapons selected in the shuttle console.
/// </summary>
public partial class ShuttleNavControl
{
    private static readonly TimeSpan GunneryCursorInterval = TimeSpan.FromSeconds(0.1);

    private FireControllableEntry[]? _gunneryControllables;
    private HashSet<NetEntity> _gunnerySelected = new();
    // SCM-start
    private readonly Dictionary<NetEntity, BlipConfig> _gunBlips = new();
    private readonly List<(NetEntity Id, NetEntity Grid, Box2 Bounds)> _remoteGuns = new();
    private readonly Dictionary<NetEntity, float?> _gunneryLos = new();
    private static readonly Color BlockedAim = Color.FromHex("#FF675D");
    // SCM-end
    private TimeSpan _nextGunneryCursor;
    private static readonly TimeSpan GunneryLosInterval = TimeSpan.FromSeconds(0.1);
    private TimeSpan _nextGunneryLos;
    /// <summary>
    /// Whether the fire button is held over the radar.
    /// </summary>
    public bool GunneryMouseDown => _isMouseDown;

    /// <summary>
    /// Raised while the cursor moves over the radar without firing, so guided missiles can follow it.
    /// </summary>
    public event Action<EntityCoordinates>? OnGunneryCursorMove;

    private void UpdateGunneryCursor()
    {
        // While firing every shot already carries the cursor.
        if (_gunneryControllables == null || _coordinates == null || _isMouseDown || !_isMouseInside || OnGunneryCursorMove == null)
            return;

        var now = Timing.RealTime;
        if (now < _nextGunneryCursor)
            return;

        _nextGunneryCursor = now + GunneryCursorInterval;
        OnGunneryCursorMove(GetMouseEntityCoordinates(_lastMousePos));
    }

    public void SetGunneryControllables(FireControllableEntry[]? controllables)
    {
        _gunneryControllables = controllables;
        _gunneryLos.Clear();
        _nextGunneryLos = TimeSpan.Zero; // SCM
    }

    public void SetGunnerySelection(HashSet<NetEntity> selected)
    {
        _gunnerySelected = selected;
    }

    private void DrawGunneryLines(DrawingHandleScreen handle, Matrix3x2 worldToView, MapId mapId)
    {
        if (_gunneryControllables == null || _gunnerySelected.Count == 0 || !_isMouseInside)
            return;

        // SCM-start
        var target = _transform.ToMapCoordinates(GetMouseEntityCoordinates(_lastMousePos)).Position;
        var cursor = Vector2.Transform(target, worldToView);
        var now = Timing.RealTime;
        var recheck = now >= _nextGunneryLos;
        if (recheck)
        {
            _nextGunneryLos = now + GunneryLosInterval;
            _gunBlips.Clear();
            foreach (var blip in _blips.GetCurrentBlips())
                _gunBlips[blip.NetUid] = blip.Config;

            // Console entries and radar blips can reach farther than the client's physics tree.
            _remoteGuns.Clear();
            foreach (var entry in _gunneryControllables)
            {
                if (EntManager.TryGetComponent<TransformComponent>(EntManager.GetEntity(entry.NetEntity), out var xform)
                    && xform.MapID == mapId && xform.GridUid != null)
                    continue;

                var radius = FireControlLine.MountRadius(_gunBlips.GetValueOrDefault(entry.NetEntity));
                var half = new Vector2(radius);
                _remoteGuns.Add((entry.NetEntity, entry.Coordinates.NetEntity,
                    new Box2(entry.Coordinates.Position - half, entry.Coordinates.Position + half)));
            }
        }

        foreach (var gun in _gunneryControllables)
        {
            if (!_gunnerySelected.Contains(gun.NetEntity))
                continue;

            var coords = EntManager.GetCoordinates(gun.Coordinates);
            if (!coords.IsValid(EntManager))
                continue;

            var origin = _transform.ToMapCoordinates(coords).Position;
            var length = (target - origin).Length();
            if (length <= 0.001f)
                continue;

            float? hit = null;
            if (!gun.IgnoresLos && (recheck || !_gunneryLos.TryGetValue(gun.NetEntity, out hit)))
            {
                var localTarget = Vector2.Transform(target, _transform.GetInvWorldMatrix(coords.EntityId));
                var ray = new Ray(coords.Position, (localTarget - coords.Position).Normalized());
                hit = TraceGun(gun, coords.EntityId, ray, MathF.Min(length, FireControlLine.MaxDistance));
                _gunneryLos[gun.NetEntity] = hit;
            }

            var start = Vector2.Transform(origin, worldToView);
            if (hit is not { } distance)
            {
                var color = _gunBlips.TryGetValue(gun.NetEntity, out var blip) ? blip.Color : Color.Cyan;
                handle.DrawLine(start, cursor, color.WithAlpha(0.55f));
                handle.DrawCircle(start, 2f * UIScale, color);
                continue;
            }

            var end = Vector2.Lerp(start, cursor, MathF.Min(1f, distance / length));
            handle.DrawLine(start, end, BlockedAim);
            var left = new Vector2(4, 4) * UIScale;
            var right = new Vector2(4, -4) * UIScale;
            handle.DrawLine(start - left, start + left, BlockedAim);
            handle.DrawLine(start - right, start + right, BlockedAim);
        }
    }

    private float? TraceGun(in FireControllableEntry gun, EntityUid grid, in Ray ray, float length)
    {
        float? hit = null;
        if (EntManager.TryGetComponent<BroadphaseComponent>(grid, out var tree))
        {
            hit = FireControlLine.Trace(EntManager.GetEntity(gun.NetEntity), grid, tree, ray, length,
                EntManager.GetEntityQuery<TransformComponent>(), EntManager.GetEntityQuery<ShipShieldVisualsComponent>(),
                firstHit: false);
        }

        foreach (var other in _remoteGuns)
        {
            if (other.Id == gun.NetEntity || other.Grid != gun.Coordinates.NetEntity ||
                !ray.Intersects(other.Bounds, out var distance, out _) || distance > (hit ?? length))
                continue;

            if (FireControlLine.BlocksMount(ray.Position, ray.Direction, other.Bounds.Center, distance))
                hit = distance;
        }

        return hit;
    }
    // SCM-end
}
