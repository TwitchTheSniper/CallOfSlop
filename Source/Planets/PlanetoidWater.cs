using System.Numerics;

namespace CallOfSlop;

/// <summary>How deep the water is where something stands (Tangle wilds, Sean 2026-12-02: zombies wade shallows and stop at deep water).</summary>
public sealed partial class Planetoid
{
    /// <summary>How far off the water's flat top a ground height may be and still count as on it (m): a world point's floats at a planet's radius, and feet a little over the ground.</summary>
    private const double WaterTolerance = 0.06;

    /// <summary>
    /// The water's depth over its bed (m) at the ground under world point <paramref name="p"/>, or -1 where the ground there is
    /// not a wet sea's, a lake's or a river's water. The ground of a planetoid's water is the water's flat top (people walk
    /// on it), so this is what says a body is "in" it. A sea's middle (where its edge weight is whole) costs a dot and a noise;
    /// only its shore band reads the ground under the sea again. Allocation-free; server and checks.
    /// </summary>
    public float WaterDepth(Vector3 p)
    {
        if (!HasSeasCached)
            return -1;
        var rel = p - Center;
        var d = rel.Length();
        if (d < 1e-3f)
            return -1;
        var dir = rel / d;
        return WaterDepth(dir.X, dir.Y, dir.Z, SurfaceRadius(dir, out _) - Radius);
    }

    /// <summary><see cref="WaterDepth(Vector3)"/> for unit direction (x, y, z) and ground height <paramref name="h"/> over the radius.</summary>
    public float WaterDepth(double x, double y, double z, double h)
    {
        if (!HasSeasCached)
            return -1;
        var seas = Seas;
        for (var k = 0; k < seas.Length; k++)
        {
            var p = seas[k];
            if (!p.Flag || Math.Abs(h - p.G) > WaterTolerance)
                continue;
            var c = x * p.Dx + y * p.Dy + z * p.Dz;
            if (c <= p.CosReach)
                continue;
            var w = SeaWeight(p, x, y, z, Math.Acos(Math.Clamp(c, -1, 1)) * Radius, out var dw);
            if (w <= 0)
                continue;
            var mid = Math.Clamp(dw / p.R, 0, 1);
            var bed = p.G - p.A * (0.35 + 0.65 * (1 - mid * mid));
            if (w >= 1)
                return (float)Math.Max(p.G - bed, 0); // (inside its edge: the bed as Sea draws it)
            var before = HeightOver(PlacedFeatures, Array.IndexOf(PlacedFeatures, p), x, y, z); // (the shore band: the ground before the sea, as SeaTint)
            return (float)Math.Max(p.G - (before + (bed - before) * w), 0);
        }
        var rivers = Rivers;
        for (var k = 0; k < rivers.Length; k++)
        {
            var p = rivers[k];
            if (x * p.Dx + y * p.Dy + z * p.Dz <= p.CosReach)
                continue;
            if (!RiverNear(p.River!, x, y, z, out var dist, out var wl, out var half, out var mid, out _, out var lake) || lake || dist > half || Math.Abs(h - wl) > WaterTolerance)
                continue;
            var t = dist / Math.Max(half, 0.01);
            return (float)(mid * (1 - t * t));
        }
        return -1;
    }
}
