using System.Numerics;
using Robust.Client.Graphics;

namespace Content.Client._SCM.Graphics;

// -- Переводит FRAGCOORD основного вьюпорта в метры мира, чтобы шум шейдеров стоял на месте при движении камеры
public readonly record struct ScreenWorldMapping(Vector2 Origin, Vector2 AxisX, Vector2 AxisY, float PixelsPerMeter)
{
    // -- Начало координат заворачивается с этим периодом: большие координаты сектора ломают точность шума в шейдере
    internal const float Period = 64f;

    public static ScreenWorldMapping From(IClydeViewport viewport)
    {
        var worldToLocal = viewport.GetWorldToLocalMatrix();
        Matrix3x2.Invert(worldToLocal, out var localToWorld);
        var origin = Vector2.Transform(new Vector2(0f, viewport.Size.Y), localToWorld);
        origin -= new Vector2(MathF.Floor(origin.X / Period), MathF.Floor(origin.Y / Period)) * Period;
        return new ScreenWorldMapping(
            origin,
            Vector2.TransformNormal(Vector2.UnitX, localToWorld),
            -Vector2.TransformNormal(Vector2.UnitY, localToWorld),
            Vector2.TransformNormal(Vector2.UnitX, worldToLocal).Length());
    }

    // SCM-start
    // An annulus intersects a viewport if it reaches the nearest point and has not passed the farthest corner.
    internal static bool TryGetRingBounds(Vector2 center, Vector2 halfSize, float radius, float halfWidth, out Box2 pixels)
    {
        var delta = Vector2.Abs(center - halfSize);
        var outer = radius + halfWidth;
        var inner = MathF.Max(0f, radius - halfWidth);
        if (Vector2.Max(delta - halfSize, Vector2.Zero).LengthSquared() > outer * outer ||
            (delta + halfSize).LengthSquared() < inner * inner)
        {
            pixels = default;
            return false;
        }

        // Two pixels of padding cover projection rounding and pixel snapping.
        pixels = Box2.CenteredAround(center, new Vector2((outer + 2f) * 2f));
        return true;
    }

    // FRAGCOORD and the unrotated viewport box both start at the bottom left.
    internal static Box2Rotated ToWorldBounds(Box2Rotated viewport, Vector2 size, Box2 pixels)
    {
        var clipped = pixels.Intersect(new Box2(Vector2.Zero, size));
        var units = viewport.Box.Size / size;
        var origin = viewport.Box.BottomLeft;
        viewport.Box = new Box2(origin + clipped.BottomLeft * units, origin + clipped.TopRight * units);
        return viewport;
    }
    // SCM-end

    public void Apply(ShaderInstance shader)
    {
        shader.SetParameter("worldOrigin", Origin);
        shader.SetParameter("worldAxisX", AxisX);
        shader.SetParameter("worldAxisY", AxisY);
    }
}

// SCM-start
// A bound on the change of sample position across a front. Only adjust waves whose bands overlap.
internal readonly record struct RefractionRing(float Radius, float HalfWidth, float Load)
{
    internal static void Limit(int count, Vector2[] centers, RefractionRing[] rings, float[] strengths)
    {
        for (var i = 0; i < count; i++)
        {
            var a = rings[i];
            var load = a.Load;
            for (var j = 0; j < count; j++)
            {
                if (i == j)
                    continue;

                var b = rings[j];
                var distance = Vector2.Distance(centers[i], centers[j]);
                var gap = MathF.Max(distance - a.Radius - b.Radius, MathF.Abs(a.Radius - b.Radius) - distance);
                // Fade the limit in as the soft tails meet, including nested rings.
                var overlap = a.HalfWidth + b.HalfWidth - gap;
                if (overlap > 0f)
                    load += b.Load * MathF.Min(1f, overlap / MathF.Min(a.HalfWidth, b.HalfWidth));
            }

            if (load > 1f)
                strengths[i] /= load;
        }
    }
}
// SCM-end
