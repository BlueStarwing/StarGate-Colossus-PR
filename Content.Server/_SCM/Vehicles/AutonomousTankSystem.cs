using System.Numerics;
using Content.Server.Destructible;
using Content.Server.NPC.Systems;
using Content.Server.Storage.Components; // SCM
using Content.Shared._Crescent.ShipShields; // SCM
using Content.Shared._SCM.Vehicles;
using Content.Shared._SCM.Vehicles.Components;
using Content.Shared.Buckle.Components;
using Content.Shared.CCVar;
using Content.Shared.Damage.Components; // SCM
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Physics;
using Content.Shared.Repairable;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components; // SCM
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._SCM.Vehicles;

[RegisterComponent]
public sealed partial class AutonomousTankComponent : Component
{
    [DataField] public float SightRange = 20f;
    [DataField] public float PatrolRadius = 12f;
    [DataField] public float GuardRadius = 28f;

    // SCM-start
    public EntityUid? Frame;
    public Vector2? FiringPosition;
    public TimeSpan MoveUntil;
    public TimeSpan NextManeuver;
    public int BlockedShots;
    // SCM-end
    public Vector2 Home;
    public Vector2? Waypoint;
    public TimeSpan PatrolAt;
    public EntityUid? Target;
    public Vector2 LastSeen;
    public TimeSpan SearchUntil;
    public TimeSpan FireAfter;
    public TimeSpan ThinkAt;
    public TimeSpan CheckPlayersAt;
}

public sealed partial class AutonomousTankSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    // SCM-start
    [Dependency] private EntityQuery<ShipShieldComponent> _shields;
    [Dependency] private EntityQuery<RequireProjectileTargetComponent> _requiresTarget;
    // SCM-end
    [Dependency] private RayCastSystem _rays = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private NpcFactionSystem _factions = default!;
    [Dependency] private NPCSystem _npc = default!;
    [Dependency] private NPCCombatSystem _combat = default!;
    [Dependency] private GridVehicleMoverSystem _mover = default!;
    [Dependency] private VehicleNavigationSystem _navigation = default!;
    [Dependency] private VehicleEngineSystem _engine = default!;
    [Dependency] private VehicleShellSystem _shells = default!;
    [Dependency] private VehicleTurretSystem _turrets = default!;
    [Dependency] private SharedGunSystem _guns = default!;

    private const CollisionGroup ShellMask = CollisionGroup.Impassable | CollisionGroup.BulletImpassable;
    private const float MinRange = 6f;
    private const float BlastClearance = 4f;
    private const float CoverRange = 3f;
    private static readonly TimeSpan ThinkInterval = TimeSpan.FromSeconds(0.2);

    private readonly record struct FireTarget(EntityUid Entity, EntityUid Body, MapCoordinates Position, bool IsCover);

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<AutonomousTankComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<AutonomousTankComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnMapInit(Entity<AutonomousTankComponent> ent, ref MapInitEvent args)
    {
        // VehicleSeats нужен контроллеру движения, но пристёгивать людей к корпусу нельзя.
        RemComp<StrapComponent>(ent.Owner);
        RemComp<RepairableComponent>(ent.Owner);
    }

    private void OnShutdown(Entity<AutonomousTankComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent) || !TryComp<VehicleTurretComponent>(ent, out var turret))
            return;

        Park((ent.Owner, turret));
        RemCompDeferred<VehicleAutopilotComponent>(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<AutonomousTankComponent, VehicleTurretComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var ai, out var turret, out var xf))
        {
            if (now < ai.ThinkAt)
            {
                // Между решениями башня продолжает сопровождение. Разрешение на выстрел даём только после проверки видимости.
                if (ai.Target is { } enemy && turret.Mode == VehicleTurretMode.Autonomous &&
                    turret.ActiveGun is { } weapon && TryComp<GunComponent>(weapon, out var gun) && !TerminatingOrDeleted(enemy))
                {
                    var hull = TargetBody(enemy);
                    if (TryComp(hull, out TransformComponent? target) && xf.MapID == target.MapID)
                        Track((uid, turret), (weapon, gun), enemy, _transform.GetMapCoordinates(hull, target), out _);
                }

                continue;
            }

            ai.ThinkAt = now + ThinkInterval;
            Think((uid, turret), ai, xf, now);
        }
    }

    private void Think(Entity<VehicleTurretComponent> tank, AutonomousTankComponent ai, TransformComponent xf, TimeSpan now)
    {
        // SCM-start
        // Для движения и охраны используем локальные координаты палубы или открытой карты.
        if (!_npc.Enabled || (xf.GridUid ?? xf.MapUid) is not { } frame || xf.ParentUid != frame ||
            xf.MapID == MapId.Nullspace || Comp<VehicleIntegrityComponent>(tank).Wrecked || !PlayerNearby(tank, ai, now) ||
            !_turrets.TryGetSelectedWeapon(tank, tank.Comp, out var weapon, out var gun) ||
            !TryComp<VehicleShellMagazineComponent>(weapon, out var mag) ||
            mag.Shells.Count != 1 || mag.Shells[0].Proto.Id != "SCMCartridgeTankHE" ||
            mag.Counts.Count != 1)
        {
            ai.Target = null;
            ai.FiringPosition = null;
            ai.Waypoint = null;
            ai.SearchUntil = default;
            ai.ThinkAt = now + TimeSpan.FromSeconds(1);
            Park(tank, brake: true);
            return;
        }

        var pilot = EnsureComp<VehicleAutopilotComponent>(tank);
        if (ai.Frame != frame)
        {
            // На границе палубы не переносим точку охраны вслед за преследуемым игроком.
            ai.Home = ai.Frame is { } previous && TryComp(previous, out TransformComponent? old) && old.MapID == xf.MapID
                ? _transform.ToCoordinates(frame, _transform.ToMapCoordinates(new EntityCoordinates(previous, ai.Home))).Position
                : xf.LocalPosition;
            ai.Frame = frame;
            ai.FiringPosition = null;
            ai.Waypoint = null;
            ai.Target = null;
            ai.SearchUntil = default;
            // Направление и срок предыдущего маршрута относятся к старой палубе.
            ai.PatrolAt = default;
            Halt(tank, pilot);
        }
        // SCM-end

        var origin = _transform.GetMapCoordinates(tank.Owner);
        var engine = Comp<VehicleEngineComponent>(tank);
        if (!engine.EngineOn)
            _engine.TryStart(tank);

        if (!_engine.CanDrive(engine))
        {
            Halt(tank, pilot);
            _turrets.SetMode(tank, VehicleTurretMode.Locked);
            return;
        }

        // Автоподача принадлежит корпусу. Снятая пушка сохраняет только заряженный снаряд.
        if (mag.Counts[0] == 0)
            _shells.AddShells((weapon.Value, mag), 0, 1);

        // SCM-start
        if (FindTarget(tank, ai, origin, frame) is { } target)
        {
            if (ai.Target != target.Entity)
            {
                ai.FireAfter = now + TimeSpan.FromSeconds(1);
                ai.FiringPosition = null;
                ai.BlockedShots = 0;
            }

            ai.Target = target.Entity;
            ai.LastSeen = _transform.ToCoordinates(frame, target.Position).Position;
            ai.SearchUntil = now + TimeSpan.FromSeconds(8);
            ai.Waypoint = null;
            Engage(tank, ai, pilot, (weapon.Value, gun), target, origin, now);
            return;
        }

        ai.Target = null;
        ai.FiringPosition = null;
        if (now < ai.SearchUntil && Vector2.Distance(xf.LocalPosition, ai.LastSeen) > 2f)
        {
            // За укрытием известна только последняя видимая точка.
            _turrets.AimAt(tank, _transform.ToMapCoordinates(new EntityCoordinates(frame, ai.LastSeen)));
            (pilot.Throttle, pilot.Heading) = _navigation.Drive(tank, ai.LastSeen, 2f);
            return;
        }
        // SCM-end

        _turrets.SetMode(tank, VehicleTurretMode.Locked);
        if (ai.SearchUntil != default)
        {
            ai.SearchUntil = default;
            ai.Waypoint = ai.Home;
            ai.PatrolAt = now + TimeSpan.FromSeconds(16);
        }

        Patrol(tank, ai, pilot, xf.LocalPosition, frame, now); // SCM
    }

    private bool PlayerNearby(EntityUid tank, AutonomousTankComponent ai, TimeSpan now)
    {
        if (now < ai.CheckPlayersAt || !_config.GetCVar(CCVars.NPCPauseWhenNoPlayersInRange))
            return true;

        var range = _config.GetCVar(CCVars.NPCPlayerPauseDistance);
        if (range <= 0f || _lookup.GetEntitiesInRange<ActorComponent>(_transform.GetMapCoordinates(tank), range).Count == 0)
            return false;

        ai.CheckPlayersAt = now + TimeSpan.FromSeconds(2);
        return true;
    }

    // SCM-start
    // Фугас LTB не является корабельным снарядом. Поле не блокирует его, сам генератор остаётся препятствием.
    private bool PassesThrough(EntityUid uid)
    {
        return _shields.HasComp(uid) ||
               _requiresTarget.TryComp(uid, out var target) && target.Active &&
               !(TryComp<OccluderComponent>(uid, out var occluder) && occluder.Enabled);
    }

    // SCM-end

    private FireTarget? FindTarget(EntityUid tank, AutonomousTankComponent ai, MapCoordinates origin, EntityUid frame) // SCM
    {
        FireTarget? best = null;
        var bestScore = float.MaxValue;
        foreach (var enemy in _factions.GetNearbyHostiles(tank, ai.SightRange))
        {
            if (!_mobs.IsAlive(enemy) || _containers.IsEntityOrParentInContainer(enemy))
                continue;

            var hull = TargetBody(enemy);
            var point = _transform.GetMapCoordinates(hull);
            if (point.MapId != origin.MapId || hull == tank)
                continue;

            var distance = Vector2.Distance(origin.Position, point.Position);
            var score = distance - (ai.Target == enemy ? 4f : 0f);
            if (score >= bestScore || distance > ai.SightRange ||
                Vector2.Distance(_transform.ToCoordinates(frame, point).Position, ai.Home) > ai.GuardRadius) // SCM
                continue;

            var sight = _rays.CastRay(origin.MapId, origin.Position, point.Position - origin.Position, new QueryFilter
            {
                MaskBits = (int) (ShellMask | CollisionGroup.Opaque),
                IsIgnored = uid => uid == tank || uid == enemy || uid == hull,
            });
            // SCM-start
            // Несколько частей одного объекта считаются одним укрытием. У ящика можно целиться в сам ящик.
            RayHit? obstacle = null;
            var blocked = false;
            foreach (var part in sight.Results)
            {
                if (part.Entity == obstacle?.Entity ||
                    PassesThrough(part.Entity) && !(HasComp<EntityStorageComponent>(part.Entity) &&
                        Vector2.DistanceSquared(part.Point, point.Position) <= CoverRange * CoverRange))
                    continue;

                if (obstacle != null)
                {
                    blocked = true;
                    break;
                }

                obstacle = part;
            }

            if (blocked)
                continue;

            if (obstacle is not { } hit)
            {
                best = new FireTarget(enemy, hull, point, false);
                bestScore = score;
                continue;
            }

            // Если пехотинец прижался к одиночному укрытию, сопровождаем само укрытие.
            if (hull != enemy ||
                Vector2.DistanceSquared(hit.Point, point.Position) > CoverRange * CoverRange ||
                !HasComp<DestructibleComponent>(hit.Entity) || HasComp<MobStateComponent>(hit.Entity) ||
                TryComp<OccluderComponent>(hit.Entity, out var occluder) && occluder.Enabled ||
                _factions.IsEntityFriendly(tank, hit.Entity))
                continue;
            // SCM-end

            score = distance + (ai.Target == hit.Entity ? 0f : 4f);
            if (score >= bestScore)
                continue;

            best = new FireTarget(hit.Entity, hit.Entity, _transform.GetMapCoordinates(hit.Entity), true);
            bestScore = score;
        }

        return best;
    }

    private EntityUid TargetBody(EntityUid enemy)
        => TryComp<VehicleOccupantComponent>(enemy, out var seat) ? seat.Vehicle : enemy;

    private MapCoordinates Track(Entity<VehicleTurretComponent> tank, Entity<GunComponent> gun, EntityUid enemy,
        MapCoordinates position, out MapCoordinates muzzle)
    {
        muzzle = _transform.ToMapCoordinates(_turrets.GetMuzzle(tank, gun.Owner));
        var lead = _combat.VehicleAimPoint(enemy, gun.Owner, gun.Comp.ProjectileSpeedModified, muzzle.Position, position.Position);
        var aim = new MapCoordinates(lead, position.MapId);
        _turrets.AimAt(tank, aim);
        return aim;
    }

    private void Engage(Entity<VehicleTurretComponent> tank, AutonomousTankComponent ai, VehicleAutopilotComponent pilot,
        Entity<GunComponent> gun, FireTarget target, MapCoordinates origin, TimeSpan now)
    {
        // SCM-start
        var (enemy, body, position, cover) = target;
        var xf = Transform(tank);
        var distance = Vector2.Distance(xf.LocalPosition, ai.LastSeen);
        _turrets.SetMode(tank, VehicleTurretMode.Autonomous, gun.Owner);
        var aim = Track(tank, gun, enemy, position, out var muzzle);
        if (ai.FiringPosition is { } next)
        {
            if (now < ai.MoveUntil && distance >= 8f && distance <= 15f &&
                Vector2.DistanceSquared(xf.LocalPosition, next) > 0.25f)
            {
                (pilot.Throttle, pilot.Heading) = _navigation.Drive(tank, next, 0.5f, direct: true);
                return;
            }

            ai.FiringPosition = null;
        }

        if (distance < 8f)
        {
            var away = distance > 0.01f ? (xf.LocalPosition - ai.LastSeen) / distance : -xf.LocalRotation.ToWorldVec();
            (pilot.Throttle, pilot.Heading) = _navigation.Drive(tank, ai.LastSeen + away * 11f, 1f);
        }
        else if (distance > 15f)
            (pilot.Throttle, pilot.Heading) = _navigation.Drive(tank, ai.LastSeen, 11f);
        else
            Halt(tank, pilot);

        var mover = Comp<GridVehicleMoverComponent>(tank);
        var moving = mover.Floating
            ? Comp<PhysicsComponent>(tank).LinearVelocity.LengthSquared() > 1f
            : MathF.Abs(mover.CurrentSpeed) > 1f;
        if (!_combat.Enabled || now < ai.FireAfter || !_guns.CanShoot(gun.Comp) ||
            moving || distance < MinRange || Vector2.DistanceSquared(origin.Position, aim.Position) < MinRange * MinRange ||
            !_turrets.IsAligned(tank, aim))
        {
            ai.BlockedShots = 0;
            return;
        }

        // Для укрытия и занятой машины важна ближняя поверхность, а не центр корпуса.
        EntityUid? surface = cover || body != enemy ? body : null;
        var filter = new QueryFilter
        {
            MaskBits = (int) ShellMask,
            IsIgnored = uid => uid == tank.Owner || uid != surface && (uid == enemy || PassesThrough(uid)),
        };
        var travel = _turrets.GetWorldRotation(tank, tank.Comp).ToWorldVec() *
            Vector2.Distance(muzzle.Position, aim.Position);
        var lead = aim.Position - position.Position;
        if (!TryFireLine(origin, muzzle.Position, travel, filter, surface, lead, out var hit))
        {
            if (distance is >= 8f and <= 15f && now >= ai.NextManeuver && ++ai.BlockedShots >= 3)
                TryReposition(tank, ai, xf, position, filter, surface, now);
            return;
        }

        ai.BlockedShots = 0;
        var impact = surface != null ? new MapCoordinates(hit, origin.MapId) : aim;
        if (Vector2.DistanceSquared(origin.Position, impact.Position) < MinRange * MinRange)
            return;

        if (surface != null && TryComp<StrapComponent>(body, out var strap))
        {
            foreach (var rider in strap.BuckledEntities)
            {
                if (_factions.IsEntityFriendly(tank.Owner, rider))
                    return;
            }
        }
        // SCM-end

        foreach (var other in _lookup.GetEntitiesInRange<NpcFactionMemberComponent>(impact, BlastClearance))
        {
            if (other.Owner != tank.Owner && _factions.IsEntityFriendly(tank.Owner, other.Owner))
                return;
        }

        _guns.AttemptShoot(tank.Owner, gun.Owner, gun.Comp, _transform.ToCoordinates(aim), body);
    }

    // SCM-start
    private bool TryFireLine(MapCoordinates origin, Vector2 muzzle, Vector2 travel, QueryFilter filter,
        EntityUid? surface, Vector2 lead, out Vector2 impact)
    {
        impact = default;
        if (_rays.CastRayClosest(origin.MapId, origin.Position, muzzle - origin.Position, filter).Hit)
            return false;

        // Для движущейся машины проверяем ближнюю грань там, где она окажется при попадании.
        // Её нынешнее положение не должно заслонять реальную преграду на пути до этой точки.
        if (surface is { } hull && lead.LengthSquared() >= 0.0001f)
        {
            var projected = _rays.CastRayClosest(origin.MapId, muzzle - lead, travel, new QueryFilter
            {
                MaskBits = (int) ShellMask,
                IsIgnored = uid => uid != hull,
            });
            if (!projected.Hit)
                return false;

            impact = projected.Results[0].Point + lead;
            var ignore = filter.IsIgnored;
            filter.IsIgnored = uid => uid == hull || ignore?.Invoke(uid) == true;
            return !_rays.CastRayClosest(origin.MapId, muzzle, impact - muzzle, filter).Hit;
        }

        var shot = _rays.CastRayClosest(origin.MapId, muzzle, travel, filter);
        if (surface == null)
            return !shot.Hit;
        if (!shot.Hit || shot.Results[0].Entity != surface)
            return false;

        impact = shot.Results[0].Point;
        return true;
    }

    private void TryReposition(Entity<VehicleTurretComponent> tank, AutonomousTankComponent ai, TransformComponent xf,
        MapCoordinates aim, QueryFilter filter, EntityUid? surface, TimeSpan now)
    {
        ai.BlockedShots = 0;
        ai.NextManeuver = now + TimeSpan.FromSeconds(6);
        var forward = Vector2.Normalize(ai.LastSeen - xf.LocalPosition);
        var side = new Vector2(-forward.Y, forward.X);
        var pivot = _turrets.GetAimPivot(tank, xf);
        if (Vector2.Dot(side, pivot) > 0f)
            side = -side;

        // Одна короткая проба в каждую сторону. После переезда проверим реальный ствол заново.
        for (var i = 0; i < 2; i++)
        {
            var point = xf.LocalPosition + side * (i == 0 ? 3f : -3f);
            if (Vector2.DistanceSquared(point, ai.Home) > ai.GuardRadius * ai.GuardRadius)
                continue;

            var origin = _transform.ToMapCoordinates(new EntityCoordinates(xf.ParentUid, point));
            var start = _transform.ToMapCoordinates(new EntityCoordinates(xf.ParentUid, point + pivot)).Position;
            var delta = aim.Position - start;
            if (delta.LengthSquared() < MinRange * MinRange)
                continue;

            var muzzle = start + Vector2.Normalize(delta) * tank.Comp.MuzzleLength;
            if (!TryFireLine(origin, muzzle, aim.Position - muzzle, filter, surface, Vector2.Zero, out var hit) ||
                surface != null && Vector2.DistanceSquared(hit, origin.Position) < MinRange * MinRange ||
                !_navigation.CanDriveDirect(tank, point))
                continue;

            ai.FiringPosition = point;
            ai.MoveUntil = now + TimeSpan.FromSeconds(4);
            return;
        }
    }

    // SCM-end

    private void Patrol(EntityUid tank, AutonomousTankComponent ai, VehicleAutopilotComponent pilot,
        Vector2 position, EntityUid frame, TimeSpan now) // SCM
    {
        if (ai.Waypoint is { } waypoint)
        {
            if (now < ai.PatrolAt && Vector2.Distance(position, waypoint) > 1.5f)
            {
                (pilot.Throttle, pilot.Heading) = _navigation.Drive(tank, waypoint, 1.5f);
                return;
            }

            ai.Waypoint = null;
            ai.PatrolAt = now + TimeSpan.FromSeconds(2);
            Halt(tank, pilot);
        }

        if (now < ai.PatrolAt)
            return;

        // SCM-start
        var flying = Comp<GridVehicleMoverComponent>(tank).Floating;
        var map = CompOrNull<MapGridComponent>(frame);
        ai.PatrolAt = now + TimeSpan.FromSeconds(2);
        for (var i = 0; i < 6; i++)
        {
            // Последние две попытки оставляем для коротких прямых проходов на тесной палубе.
            var close = i >= 4;
            var point = ai.Home + _random.NextAngle().ToVec() * (close ? ai.PatrolRadius * 0.5f : ai.PatrolRadius);
            if (Vector2.DistanceSquared(position, point) < 25f)
                continue;

            if (flying || close)
            {
                if (!_navigation.CanDriveDirect(tank, point))
                    continue;
            }
            else if (map == null || !_map.TryGetTile(map, (point / map.TileSize).Floored(), out var tile) ||
                     tile.IsEmpty || !_mover.CanOccupy(tank, point, null))
                continue;
            ai.Waypoint = point;
            ai.PatrolAt = now + TimeSpan.FromSeconds(14);
            break;
        }
        // SCM-end
    }

    private void Halt(EntityUid tank, VehicleAutopilotComponent pilot)
    {
        pilot.Throttle = 0f;
        pilot.Heading = null;
        _navigation.Stop(tank);
    }

    private void Park(Entity<VehicleTurretComponent> tank, bool brake = false) // SCM
    {
        if (!TryComp<VehicleAutopilotComponent>(tank, out var pilot))
            return;

        Halt(tank, pilot);
        _turrets.SetMode(tank, VehicleTurretMode.Locked);
        // SCM-start
        // Дать стабилизатору остановить ховер перед сном, иначе без тяги он уплывёт за пределы зоны охраны.
        if (brake && TryComp<GridVehicleMoverComponent>(tank, out var mover) && mover.Floating &&
            TryComp<PhysicsComponent>(tank, out var body) && body.LinearVelocity.LengthSquared() > 0.01f)
            return;
        // SCM-end
        _engine.Stall(tank);
    }
}
