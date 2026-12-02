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
        if (_edits is { Any: true, Wet: true } e && e.DugWater(dir.X, dir.Y, dir.Z, out var level, out var top, out var sea))
        {
            // Dug ground near a sea (PlanetEditsWater.cs): a flooded column's water over its highest top, unless the
            // point is down a cave under that top; a dry one (filled over the level, or no water reaches it) none. A
            // column of the sea's own (its top as built is the water's) is at least as deep as the sea there.
            if (float.IsNaN(level) || d - Radius < top - 0.5)
                return -1;
            var depth = Math.Max(level - top, 0);
            return sea ? Math.Max(depth, WaterDepthBuilt(dir.X, dir.Y, dir.Z, SurfaceRadius(dir, out _) - Radius, ulong.MaxValue, ulong.MaxValue)) : depth;
        }
        return WaterDepthBuilt(dir.X, dir.Y, dir.Z, SurfaceRadius(dir, out _) - Radius, ulong.MaxValue, ulong.MaxValue);
    }

    /// <summary>
    /// Which waters could lie within <paramref name="metres"/> of world point <paramref name="p"/>: a bit per sea or lake (by
    /// its reach) and per river (by its course and banks, point by point), the first 64 of each (past that, always). Coarse
    /// and generous, so a whole patch (a zombie field: CurvedFlow) asks <see cref="WaterDepth(double, double, double, double, ulong, ulong)"/>
    /// of only those. Tens of microseconds.
    /// </summary>
    public (ulong Seas, ulong Rivers) WaterNear(Vector3 p, float metres)
    {
        if (!HasSeasCached)
            return (0, 0);
        var rel = p - Center;
        var d = rel.Length();
        if (d < 1e-3f)
            return (0, 0);
        double x = rel.X / d, y = rel.Y / d, z = rel.Z / d;
        ulong seas = 0, rivers = 0;
        var list = Seas;
        for (var k = 0; k < list.Length; k++)
        {
            var s = list[k];
            if (!s.Flag)
                continue;
            var ang = Math.Acos(Math.Clamp(x * s.Dx + y * s.Dy + z * s.Dz, -1, 1));
            if (ang * Radius < Math.Acos(Math.Clamp(s.CosReach, -1, 1)) * Radius + metres)
                seas |= Bit(k);
        }
        var rl = Rivers;
        for (var k = 0; k < rl.Length; k++)
        {
            var r = rl[k];
            if (x * r.Dx + y * r.Dy + z * r.Dz <= r.CosReach)
                continue;
            var rd = r.River!;
            var cos = Math.Cos(Math.Min((metres + rd.Reach + RiverStep) / Radius, Math.PI));
            var pts = rd.P;
            for (var i = 0; i + 2 < pts.Length; i += 3)
                if (x * pts[i] + y * pts[i + 1] + z * pts[i + 2] > cos)
                {
                    rivers |= Bit(k);
                    break;
                }
        }
        return (seas, rivers);
    }

    private static ulong Bit(int k) => k < 64 ? 1UL << k : 1UL << 63;

    private static bool In(ulong mask, int k) => (mask & Bit(k)) != 0;

    /// <summary><see cref="WaterDepth(Vector3)"/> for unit direction (x, y, z) and ground height <paramref name="h"/> over the radius.</summary>
    public float WaterDepth(double x, double y, double z, double h) => WaterDepth(x, y, z, h, ulong.MaxValue, ulong.MaxValue);

    /// <summary>
    /// <see cref="WaterDepth(double, double, double, double)"/> over only the seas and rivers in the masks (<see cref="WaterNear"/>).
    /// Where the ground is dug near a sea, ground height <paramref name="h"/> is read against the dug columns' water
    /// (PlanetEditsWater.cs): under a flooded column's level, the water over it; else dry.
    /// </summary>
    public float WaterDepth(double x, double y, double z, double h, ulong seaMask, ulong riverMask)
    {
        if (!HasSeasCached)
            return -1;
        if (_edits is { Any: true, Wet: true } e && e.DugWater(x, y, z, out var level, out var top, out var sea))
        {
            if (float.IsNaN(level) || h > level + WaterTolerance || h < top - 0.5)
                return -1; // (dry, over the water, or a cave's floor under the column's top)
            var depth = (float)Math.Max(level - h, 0);
            return sea ? Math.Max(depth, WaterDepthBuilt(x, y, z, h, seaMask, riverMask)) : depth;
        }
        return WaterDepthBuilt(x, y, z, h, seaMask, riverMask);
    }

    /// <summary>The water's depth from the ground as built (height <paramref name="h"/> on it): a sea's or a river's flat top.</summary>
    internal float WaterDepthBuilt(double x, double y, double z, double h, ulong seaMask, ulong riverMask)
    {
        if (!HasSeasCached)
            return -1;
        var seas = Seas;
        for (var k = 0; k < seas.Length; k++)
        {
            var p = seas[k];
            if (!In(seaMask, k) || !p.Flag || Math.Abs(h - p.G) > WaterTolerance)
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
            if (!In(riverMask, k) || x * p.Dx + y * p.Dy + z * p.Dz <= p.CosReach)
                continue;
            if (!RiverNear(p.River!, x, y, z, out var dist, out var wl, out var half, out var mid, out _, out var lake) || lake || dist > half || Math.Abs(h - wl) > WaterTolerance)
                continue;
            var t = dist / Math.Max(half, 0.01);
            return (float)(mid * (1 - t * t));
        }
        return -1;
    }

    /// <summary>Could a wet sea's water lie within <paramref name="metres"/> of unit direction (x, y, z) (its reach, coarse)?</summary>
    internal bool NearWetSea(double x, double y, double z, double metres)
    {
        foreach (var s in Seas)
        {
            if (!s.Flag)
                continue;
            var ang = Math.Acos(Math.Clamp(x * s.Dx + y * s.Dy + z * s.Dz, -1, 1));
            if (ang * Radius < Math.Acos(Math.Clamp(s.CosReach, -1, 1)) * Radius + metres)
                return true;
        }
        return false;
    }

    /// <summary>The level (altitude) of the wet sea whose water the ground as built at unit direction (x, y, z), height h, is; NaN where it is none's.</summary>
    internal double SeaLevelAt(double x, double y, double z, double h)
    {
        foreach (var p in Seas)
        {
            if (!p.Flag || Math.Abs(h - p.G) > WaterTolerance)
                continue;
            var c = x * p.Dx + y * p.Dy + z * p.Dz;
            if (c <= p.CosReach)
                continue;
            if (SeaWeight(p, x, y, z, Math.Acos(Math.Clamp(c, -1, 1)) * Radius, out _) > 0)
                return p.G;
        }
        return double.NaN;
    }
}
