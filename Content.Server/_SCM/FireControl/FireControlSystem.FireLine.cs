using System.Numerics;
// SCM-start
using Content.Server._Mono.Radar;
using Content.Shared._Mono.FireControl;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Systems;
// SCM-end
using Content.Shared._Crescent.ShipShields;
using Robust.Shared.Physics;

namespace Content.Server._Mono.FireControl;

public sealed partial class FireControlSystem
{
    [Dependency] private EntityQuery<BroadphaseComponent> _broadphaseQuery;
    [Dependency] private EntityQuery<ShipShieldComponent> _shieldQuery;

    // SCM-start
    [Dependency] private FixtureSystem _fixtures = default!;
    [Dependency] private EntityQuery<TransformComponent> _fireTransforms;

    private void OnGunMapInit(Entity<FireControllableComponent> gun, ref MapInitEvent args)
    {
        if (!HasComp<FixturesComponent>(gun))
            return;

        // The narrow physical base fits through doors. Only fire control sees the full mount.
        TryComp<RadarBlipComponent>(gun, out var blip);
        var radius = FireControlLine.MountRadius(blip?.GridConfig);
        _fixtures.TryCreateFixture(gun, new PhysShapeCircle(radius), FireControlLine.GunFootprint, density: 0, hard: false);
    }
    // SCM-end

    /// <summary>
    /// Whether anything on the weapon's own grid stands in the way. Only that grid can block the shot,
    /// so its trees are searched directly instead of looking for every grid along the ray.
    /// </summary>
    private bool OwnGridBlocks(EntityUid weapon, EntityUid grid, BroadphaseComponent broadphase, CollisionRay ray, float length)
    {
        var (_, rotation, invMatrix) = _xform.GetWorldPositionRotationInvMatrix(grid);
        var local = new Ray(Vector2.Transform(ray.Position, invMatrix), (-rotation).RotateVec(ray.Direction));
        // SCM-start
        return FireControlLine.Trace(weapon, grid, broadphase, local, length, _fireTransforms, _shieldQuery, firstHit: true) != null;
        // SCM-end
    }
}
