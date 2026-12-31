/*
 * Monolith-DS - This file is licensed under AGPLv3
 * Copyright (c) 2026 Monolith-DS Contributors
 * See AGPLv3.txt for details.
 */
using System;
using System.Numerics;
// SCM-start
using Content.Client._Mono.Radar;
using Content.Shared._Crescent.ShipShields;
using Content.Shared._Mono.FireControl;
using Robust.Shared.Physics;
using Content.Server._Mono.Radar;
using Content.Shared._Mono.Radar;
using Content.Shared.Shuttles.Components;
using Robust.Shared.Physics.Components;
// SCM-end
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._RMC14.Weapons.Ranged.Prediction; // SCM
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests._SCM;

[TestFixture]
public sealed class ShuttleGunneryTest
{
    // SCM-start
    [Test]
    public async Task ShipGunsBlockFireAcrossTheirMount()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        var transform = server.System<SharedTransformSystem>();
        var fire = server.System<Content.Server._Mono.FireControl.FireControlSystem>();
        EntityUid rear = default;
        EntityUid front = default;
        NetEntity netRear = default;
        NetEntity netFront = default;

        EntityUid Mount(int y)
        {
            var coords = new EntityCoordinates(map.Grid, 0.5f, y + 0.5f);
            em.SpawnAttachedTo("HardpointUniversalSuperheavy", coords);
            return em.SpawnAttachedTo("WeaponTurretBofors", coords);
        }

        await server.WaitAssertion(() =>
        {
            var maps = server.System<SharedMapSystem>();
            for (var y = 0; y <= 4; y++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(0, y), map.Tile.Tile);

            rear = Mount(0);
            front = Mount(4);
            netRear = em.GetNetEntity(rear);
            netFront = em.GetNetEntity(front);
            var origin = transform.GetWorldPosition(rear);
            var target = origin + new Vector2(4, 20);
            Assert.That(fire.HasLineOfSight(front, transform.GetWorldPosition(front), target, map.MapId), Is.True);
            Assert.That(fire.HasLineOfSight(rear, origin, origin + new Vector2(0, 20), map.MapId), Is.False, "Straight through another gun");
            Assert.That(fire.HasLineOfSight(rear, origin, origin + new Vector2(16, 20), map.MapId), Is.True);
            Assert.That(fire.HasLineOfSight(rear, origin, target, map.MapId), Is.False, "Through the side of another gun");
            Assert.That(fire.AttemptFire(rear, rear, new EntityCoordinates(map.Grid, target), noServer: true), Is.False);
            var viewer = em.SpawnAttachedTo("MobHuman", new EntityCoordinates(map.Grid, -3f, 2f));
            server.PlayerMan.SetAttachedEntity(pair.Player!, viewer);
        });
        await pair.RunTicksSync(10);
        await pair.Client.WaitAssertion(() =>
        {
            var client = pair.Client.EntMan;
            var grid = client.GetComponent<TransformComponent>(client.GetEntity(netRear)).GridUid!.Value;
            var tree = client.GetComponent<BroadphaseComponent>(grid);
            var transforms = client.GetEntityQuery<TransformComponent>();
            var shields = client.GetEntityQuery<ShipShieldVisualsComponent>();
            var target = new Vector2(4.5f, 20.5f);
            float? Trace(NetEntity gun)
            {
                var uid = client.GetEntity(gun);
                var pos = transforms.GetComponent(uid).LocalPosition;
                var ray = new Ray(pos, Vector2.Normalize(target - pos));
                return FireControlLine.Trace(uid, grid, tree, ray, (target - pos).Length(), transforms, shields, firstHit: false);
            }

            Assert.That(Trace(netFront), Is.Null);
            Assert.That(Trace(netRear), Is.InRange(2.5f, 2.6f));
        });
        await server.WaitAssertion(() =>
        {
            server.PlayerMan.SetAttachedEntity(pair.Player!, null);
            var origin = transform.GetWorldPosition(rear);
            var target = origin + new Vector2(4, 20);
            em.DeleteEntity(front);
            Assert.That(fire.HasLineOfSight(rear, origin, target, map.MapId), Is.True);
            var neighbour = Mount(1);
            Assert.That(fire.HasLineOfSight(neighbour, transform.GetWorldPosition(neighbour), target, map.MapId), Is.True);
            Assert.That(fire.HasLineOfSight(rear, origin, target, map.MapId), Is.False);
        });
        await pair.CleanReturnAsync();
    }
    // SCM-end

    // SCM-start
    [Test]
    public async Task RadarFollowsMountedBlipAcrossMaps()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var home = await pair.CreateTestMap();
        var away = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.EntMan;
        var transform = server.System<SharedTransformSystem>();
        var radar = pair.Client.System<RadarBlipsSystem>();
        EntityUid target = default;
        NetEntity netTarget = default;
        NetEntity netConsole = default;

        await server.WaitPost(() =>
        {
            var viewer = entities.SpawnAttachedTo("MobHuman", home.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, viewer);
            var console = entities.SpawnAttachedTo(null, home.GridCoords);
            entities.AddComponent<RadarConsoleComponent>(console);
            netConsole = entities.GetNetEntity(console);
            target = entities.SpawnAttachedTo(null, home.GridCoords);
            entities.AddComponent<PhysicsComponent>(target);
            var signature = entities.AddComponent<RadarBlipComponent>(target);
            signature.GridConfig = new BlipConfig { Shape = RadarBlipShape.Hexagon };
            netTarget = entities.GetNetEntity(target);
        });

        await Check(true);
        await server.WaitPost(() => transform.SetCoordinates(target, away.GridCoords));
        await Check(false);
        await server.WaitPost(() => transform.SetCoordinates(target, home.GridCoords));
        await Check(true);
        await server.WaitPost(() => entities.DeleteEntity(target));
        await pair.RunTicksSync(5);
        await pair.Client.WaitAssertion(() =>
            Assert.That(radar.GetCurrentBlips().Exists(b => b.NetUid == netTarget), Is.False));

        async Task Check(bool visible)
        {
            await pair.RunTicksSync(server.Timing.TickRate / 2 + 2);
            await pair.Client.WaitPost(() => radar.RequestBlips(pair.Client.EntMan.GetEntity(netConsole)));
            await pair.RunTicksSync(5);
            await pair.Client.WaitAssertion(() =>
            {
                var blips = radar.GetCurrentBlips();
                Assert.That(blips.Exists(b => b.NetUid == netTarget), Is.EqualTo(visible));
                if (visible)
                {
                    var blip = blips.Find(b => b.NetUid == netTarget);
                    Assert.That(blip.Config.Shape, Is.EqualTo(RadarBlipShape.Hexagon));
                    Assert.That(blip.Position.Position, Is.EqualTo(home.GridCoords.Position));
                }
            });
        }

        await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, null));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PredictedProjectileOutlivesShooter()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.EntMan;
        var client = pair.Client.EntMan;
        EntityUid shooter = default;
        EntityUid projectile = default;
        NetEntity netShooter = default;
        NetEntity netProjectile = default;

        await server.WaitPost(() =>
        {
            var viewer = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, viewer);
            shooter = entities.SpawnAttachedTo(null, map.GridCoords);
            projectile = entities.SpawnAttachedTo(null, map.GridCoords);
            var predicted = entities.AddComponent<PredictedProjectileServerComponent>(projectile);
            predicted.ClientId = projectile.Id;
            predicted.ClientEnt = shooter;
            netShooter = entities.GetNetEntity(shooter);
            netProjectile = entities.GetNetEntity(projectile);
        });

        await CheckClient(netShooter);
        await server.WaitPost(() =>
        {
            entities.DeleteEntity(shooter);
            entities.Dirty(projectile, entities.GetComponent<PredictedProjectileServerComponent>(projectile));
        });
        await CheckClient(NetEntity.Invalid);

        await server.WaitAssertion(() =>
        {
            var predicted = entities.GetComponent<PredictedProjectileServerComponent>(projectile);
            Assert.That(predicted.ClientEnt, Is.EqualTo(shooter));
            predicted.ClientEnt = null;
            entities.Dirty(projectile, predicted);
        });
        await CheckClient(null);

        async Task CheckClient(NetEntity? expected)
        {
            await pair.RunTicksSync(5);
            await pair.Client.WaitAssertion(() =>
            {
                var predicted = client.GetComponent<PredictedProjectileServerComponent>(client.GetEntity(netProjectile));
                Assert.That(predicted.ClientId, Is.EqualTo(projectile.Id));
                if (expected is { Valid: true })
                    Assert.That(predicted.ClientEnt, Is.Not.EqualTo(EntityUid.Invalid));
                Assert.That(predicted.ClientEnt, Is.EqualTo(client.GetEntity(expected)));
            });
        }

        await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, null));
        await pair.CleanReturnAsync();
    }
    // SCM-end

    [Test]
    public async Task FangOnMovingGrid()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.EntMan;
        var physics = server.System<SharedPhysicsSystem>();
        var transform = server.System<SharedTransformSystem>();
        EntityUid gun = default;
        await server.WaitAssertion(() =>
        {
            var maps = server.System<SharedMapSystem>();
            for (var y = 0; y <= 13; y++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(0, y), map.Tile.Tile);

            transform.SetWorldPosition(map.Grid, new Vector2(-100, 379));
            transform.SetWorldRotation(map.Grid, Angle.FromDegrees(167));
            gun = entities.SpawnAttachedTo("WeaponTurretFang", new EntityCoordinates(map.Grid, 0.5f, 13.5f)); // SCM
            physics.SetLinearVelocity(map.Grid, new Vector2(-23.7f, -14.3f));
            physics.SetAngularVelocity(map.Grid, -0.085f);
            server.System<GunSystem>().AttemptShots(gun, gun, entities.GetComponent<GunComponent>(gun),
                new EntityCoordinates(map.Grid, 0.5f, 313.5f), TimeSpan.FromSeconds(0.2));
        });

        await server.WaitRunTicks(12);
        await server.WaitAssertion(() =>
        {
            var query = entities.AllEntityQueryEnumerator<ProjectileComponent>();
            var count = 0;
            while (query.MoveNext(out var uid, out var projectile))
            {
                if (projectile.Weapon != gun)
                    continue;

                var velocity = physics.GetMapLinearVelocity(uid);
                var forward = transform.GetWorldRotation(map.Grid).RotateVec(Vector2.UnitY);
                Assert.That(Vector2.Dot(Vector2.Normalize(velocity), forward), Is.GreaterThan(0.97f),
                    $"Projectile velocity {velocity}, expected heading {forward}");
                var displacement = transform.GetWorldPosition(uid) - transform.GetWorldPosition(gun);
                Assert.That(Vector2.Dot(Vector2.Normalize(displacement), forward), Is.GreaterThan(0.97f),
                    $"Projectile displacement {displacement}, expected heading {forward}");
                count++;
            }

            Assert.That(count, Is.GreaterThanOrEqualTo(2), "Fang did not fire a burst");
        });
        await pair.CleanReturnAsync();
    }
}
