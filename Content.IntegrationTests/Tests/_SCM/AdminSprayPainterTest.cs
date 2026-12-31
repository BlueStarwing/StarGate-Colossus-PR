using Content.Server._SCM.SprayPainter;
using Content.Shared._SCM.SprayPainter;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Content.Shared._SCM.Shuttles.WallStyle;
using Content.Server.Examine;
using Content.Shared.Interaction;
using Content.Shared._Mono.Company;
using System.Linq;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._SCM;

[TestFixture]
public sealed class AdminSprayPainterTest
{
    private static readonly ProtoId<CompanyPrototype> TsfCompany = "TSF";
    private static readonly ProtoId<CompanyPrototype> PdvCompany = "PDV";

    [Test]
    public async Task SpriteAndHandsFollowFaction()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var server = pair.Server;
        var client = pair.Client;
        var map = await pair.CreateTestMap();
        EntityUid tool = default;
        NetEntity netTool = default;
        NetEntity netUser = default;
        await server.WaitPost(() =>
        {
            var user = server.EntMan.SpawnAttachedTo("MobHuman", map.GridCoords); // SCM
            server.PlayerMan.SetAttachedEntity(pair.Player!, user);
            tool = server.EntMan.SpawnAttachedTo("AdminSprayPainter", map.GridCoords); // SCM
            netTool = server.EntMan.GetNetEntity(tool);
            netUser = server.EntMan.GetNetEntity(user);
        });

        await CheckColor(server.ProtoMan.Index(TsfCompany).Color);
        await server.WaitPost(() =>
        {
            var painter = server.EntMan.GetComponent<AdminSprayPainterComponent>(tool);
            painter.Style = "PDV";
            server.EntMan.Dirty(tool, painter);
        });
        await CheckColor(server.ProtoMan.Index(PdvCompany).Color);
        await server.WaitPost(() =>
        {
            var painter = server.EntMan.GetComponent<AdminSprayPainterComponent>(tool);
            painter.Style = null;
            server.EntMan.Dirty(tool, painter);
        });
        await CheckColor(Color.FromHex("#CE98FF"));

        async Task CheckColor(Color expected)
        {
            await pair.RunTicksSync(10);
            await client.WaitAssertion(() =>
            {
                var entities = client.EntMan;
                var item = entities.GetEntity(netTool);
                Assert.That(entities.GetComponent<SpriteComponent>(item).Color, Is.EqualTo(expected));
                foreach (var hand in new[] { HandLocation.Left, HandLocation.Right })
                {
                    var visuals = new GetInhandVisualsEvent(entities.GetEntity(netUser), hand);
                    entities.EventBus.RaiseLocalEvent(item, visuals);
                    Assert.That(visuals.Layers.Single().Item2.Color, Is.EqualTo(expected));
                }
            });
        }

        await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, null));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ExamineShowsCurrentFactionModeAndReset()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings());
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            // SCM-start
            var tool = server.EntMan.SpawnAttachedTo("AdminSprayPainter", map.GridCoords);
            var user = server.EntMan.SpawnAttachedTo("MobHuman", map.GridCoords);
            // SCM-end
            var painter = server.EntMan.GetComponent<AdminSprayPainterComponent>(tool);
            string Examine() => server.System<ExamineSystem>().GetExamineText(tool, user).ToString();

            Assert.That(Examine(), Does.Contain("TSF").And.Contain(Loc.GetString("admin-painter-single")));
            painter.WholeGrid = true;
            painter.Style = "PDV";
            Assert.That(Examine(), Does.Contain("PDV").And.Contain(Loc.GetString("admin-painter-grid")));
            foreach (var (style, company) in new[]
                     {
                         ("TSF", "TSF"), ("PDV", "PDV"), ("USSP", "USSP"),
                         ("Colossus", "Colonial"), ("ViperGroup", "TheViperGroup"),
                     })
            {
                painter.Style = style;
                var message = server.System<ExamineSystem>().GetExamineText(tool, user);
                var color = server.ProtoMan.Index<CompanyPrototype>(company).Color;
                Assert.That(message.Nodes.Any(node => node.Name == "color" && node.Value.ColorValue == color),
                    Is.True, style);
            }

            painter.Style = null;
            Assert.That(Examine(), Does.Contain(Loc.GetString("admin-painter-clear-grid")).And.Not.Contain("ViperGroup"));
            painter.WholeGrid = false;
            Assert.That(Examine(), Does.Contain(Loc.GetString("admin-painter-reset")));
        });
        await pair.CleanReturnAsync();
    }

    // SCM-start
    [Test]
    public async Task ShipGunFollowsGridAndRestoresBaseLayer()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var server = pair.Server;
        var client = pair.Client;
        var map = await pair.CreateTestMap();
        EntityUid gun = default;
        NetEntity netGun = default;
        await server.WaitPost(() =>
        {
            var user = server.EntMan.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, user);
            server.System<Content.Server._SCM.Shuttles.WallStyleSystem>().SetStyle(map.Grid, "MMC");
            gun = server.EntMan.SpawnAttachedTo("WeaponTurretAk820", map.GridCoords);
            netGun = server.EntMan.GetNetEntity(gun);
        });

        try
        {
            await CheckLayer("MMC");
            await server.WaitAssertion(() => Assert.That(server.System<AdminSprayPainterSystem>().TryPaint(gun, "PDV"), Is.True));
            await CheckLayer("PDV");
            await server.WaitAssertion(() => Assert.That(server.System<AdminSprayPainterSystem>().TryPaint(gun, null), Is.True));
            await CheckLayer("MMC");
            await server.WaitPost(() => server.System<AdminSprayPainterSystem>().TryPaintGrid(null, map.GridCoords, null));
            await CheckLayer("space_artillery");
        }
        finally
        {
            await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, null));
        }

        async Task CheckLayer(string expected)
        {
            await pair.RunTicksSync(10);
            await client.WaitAssertion(() =>
            {
                client.System<Content.Client.IconSmoothing.IconSmoothSystem>().FrameUpdate(0.016f);
                var sprite = client.EntMan.GetComponent<SpriteComponent>(client.EntMan.GetEntity(netGun));
                Assert.That(sprite.LayerData[0].State.Name, Is.EqualTo(expected));
                Assert.That(sprite.LayerData[0].RSI == null, Is.EqualTo(expected == "space_artillery"));
                Assert.That(sprite.LayerData[1].State.Name, Is.EqualTo("fcs-unshaded"));
                Assert.That(sprite.LayerData[1].RSI, Is.Null);
            });
        }

        await pair.CleanReturnAsync();
    }
    // SCM-end

    [Test]
    public async Task GridPaintClearsOverridesAndAcceptsFloorClicks()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings());
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var painter = server.System<AdminSprayPainterSystem>();
            var wall = entities.SpawnAttachedTo("WallSolid", map.GridCoords); // SCM
            Assert.That(painter.TryPaint(wall, "PDV"), Is.True);
            Assert.That(painter.TryPaintGrid(wall, map.GridCoords, "TSF"), Is.True);
            Assert.That(entities.HasComponent<WallStyleComponent>(wall), Is.False);
            Assert.That(entities.GetComponent<WallStyleComponent>(map.Grid).Style.Id, Is.EqualTo("TSF"));
            Assert.That(painter.TryPaintGrid(null, map.GridCoords, "Colossus"), Is.True);
            Assert.That(entities.GetComponent<WallStyleComponent>(map.Grid).Style.Id, Is.EqualTo("Colossus"));
            Assert.That(painter.TryPaintGrid(null, map.GridCoords, null), Is.True);
            Assert.That(entities.HasComponent<WallStyleComponent>(map.Grid), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PaintAndResetSingleStructure()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings());
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var painter = server.System<AdminSprayPainterSystem>();
            // SCM-start
            var tool = entities.SpawnAttachedTo("AdminSprayPainter", map.GridCoords);
            var user = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            var wall = entities.SpawnAttachedTo("WallSolid", map.GridCoords);
            // SCM-end

            entities.EventBus.RaiseLocalEvent(tool, new AfterInteractEvent(user, tool, wall, map.GridCoords, true));
            Assert.That(entities.HasComponent<WallStyleComponent>(wall), Is.False);
            Assert.That(painter.TryPaint(user, "TSF"), Is.False);
            Assert.That(painter.TryPaintGrid(wall, map.GridCoords, "Colossus"), Is.True);
            Assert.That(painter.TryPaint(map.Grid, "PDV"), Is.False);
            Assert.That(painter.TryPaint(wall, entities.GetComponent<AdminSprayPainterComponent>(tool).Style), Is.True);
            Assert.That(painter.TryPaint(wall, "PDV"), Is.True);
            Assert.That(entities.GetComponent<WallStyleComponent>(wall).Style.Id, Is.EqualTo("PDV"));
            Assert.That(painter.TryPaint(wall, "USSP"), Is.True);
            Assert.That(entities.GetComponent<WallStyleComponent>(wall).Style.Id, Is.EqualTo("USSP"));
            Assert.That(entities.GetComponent<WallStyleComponent>(map.Grid).Style.Id, Is.EqualTo("Colossus"));
            Assert.That(painter.TryPaint(wall, null), Is.True);
            Assert.That(entities.HasComponent<WallStyleComponent>(wall), Is.False);

            var brickWall = entities.SpawnAttachedTo("WallBrick", map.GridCoords); // SCM
            Assert.That(painter.TryPaint(brickWall, "USSP"), Is.False);
            Assert.That(entities.HasComponent<WallStyleComponent>(brickWall), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
