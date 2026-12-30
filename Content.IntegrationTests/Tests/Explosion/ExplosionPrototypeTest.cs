using Content.IntegrationTests.Utility;
using Content.Shared.Explosion;
// SCM-start
using System.Numerics;
using Content.Client.Explosion;
using Content.Shared.Explosion.Components;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
// SCM-end

namespace Content.IntegrationTests.Tests.Explosion;

public sealed class ExplosionPrototypeTest
{
    private static string[] _explosionKinds = GameDataScrounger.PrototypesOfKind<ExplosionPrototype>();

    [Test]
    [TestOf(typeof(ExplosionPrototype))]
    [TestCaseSource(nameof(_explosionKinds))]
    [Description("Ensures various properties of ExplosionPrototype are correctly configured.")]
    public async Task Validate(string protoKey)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var protoMan = server.ProtoMan;

        var proto = protoMan.Index<ExplosionPrototype>(protoKey);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(proto._tileBreakChance, Is.Not.Empty, $"Tile break chances cannot be empty.");
            // this diagnostic is broken.
#pragma warning disable NUnit2041
            Assert.That(proto._tileBreakChance,
                Has.All.GreaterThanOrEqualTo(0.0f).And.LessThanOrEqualTo(1.0f),
                "Tile break chances are probabilities and must be in the range [0, 1]");
#pragma warning restore NUnit2041
            Assert.That(proto._tileBreakChance,
                Has.Length.EqualTo(proto._tileBreakIntensity.Length),
                $"Tile break chances don't match the tile break intensities.");

            Assert.That(proto.FireStacks, Is.Null.Or.Positive);
            Assert.That(proto.Temperature, Is.Null.Or.Positive);
            Assert.That(proto.TileBreakRerollReduction, Is.Positive.Or.Zero);
            Assert.That(proto.SmallSoundIterationThreshold, Is.Positive.Or.Zero);
            Assert.That(proto.MaxCombineDistance, Is.Positive.Or.Zero);
            Assert.That(proto.IntensityPerState, Is.Positive);
            Assert.That(proto.FireStates, Is.Positive);
        }

        await pair.CleanReturnAsync();
    }

    // SCM-start
    [Test]
    public async Task RemovingExplosionFadesAndDeletesItsLight()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var entities = client.EntMan;
            client.System<SharedMapSystem>().CreateMap(out var mapId);
            var visual = entities.CreateEntityUninitialized(null, MapCoordinates.Nullspace);
            var explosion = entities.EnsureComponent<ExplosionVisualsComponent>(visual);
            explosion.ExplosionType = "Default";
            explosion.Epicenter = new MapCoordinates(Vector2.Zero, mapId);
            explosion.Intensity = [1f, 1f, 1f, 1f];
            entities.EnsureComponent<AppearanceComponent>(visual);
            entities.InitializeAndStartEntity(visual);
            var uid = entities.GetComponent<ExplosionVisualsTexturesComponent>(visual).LightEntity;
            var light = entities.GetComponent<PointLightComponent>(uid);
            var initial = light.Energy;

            // Exercise the RT 300 removal order even if component registration changes.
            entities.RemoveComponent<ExplosionVisualsTexturesComponent>(visual);
            entities.DeleteEntity(visual);
            var overlay = client.System<ExplosionOverlaySystem>();
            overlay.FrameUpdate(0.08f);
            Assert.That(light.Energy, Is.GreaterThan(0f).And.LessThan(initial));
            overlay.FrameUpdate(0.1f);
            Assert.That(entities.IsQueuedForDeletion(uid), Is.True);
        });
        await pair.CleanReturnAsync();
    }
    // SCM-end
}
