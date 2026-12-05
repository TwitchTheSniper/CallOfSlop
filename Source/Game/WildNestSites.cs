using System.Numerics;

namespace CallOfSlop;

/// <summary>One nest's spot (a function of the map: its id is its place in the scatter, so a save names it by that); <c>Ground</c>: the ground's distance from the centre there (the ground mesh's height at its vertices; within centimetres of its triangles).</summary>
public readonly record struct NestSite(int Id, Vector3 Dir, byte Kind, bool Matriarch, byte Biome, float Ground);

/// <summary>
/// The nests' scatter (thread E: <see cref="WildNests"/>): a jittered Fibonacci lattice over the sphere, one candidate a lattice
/// cell, kept where its ground is land a zombie stands on (not water, not past the wilds' slope, not a high flat top), its
/// strongest biome names a kind, a seeded roll passes the chance, it is at least the spacing from every kept one and the clear
/// distance from every safe circle's centre. A function of the planetoid and the rules alone (the game and the threat picture
/// read one answer); about 800 candidates on Tangle, laid off the main thread (GameSandboxNests.cs).
/// </summary>
public static class WildNestSites
{
    /// <summary>A repeatable hash of a seed and an index into 0 to 1.</summary>
    public static double Hash(int seed, int i, int salt)
    {
        var h = (ulong)(uint)seed * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)i * 0xC2B2AE3D27D4EB4FUL ^ (ulong)(uint)salt * 0x165667B19E3779F9UL;
        h ^= h >> 31;
        h *= 0xBF58476D1CE4E5B9UL;
        h ^= h >> 29;
        return (h >> 11) / (double)(1UL << 53);
    }

    /// <summary>The first placed nest's id: past the most lattice points a scatter has (20,000).</summary>
    public const int PlacedIds = 20000;

    public static List<NestSite> Lay(SandboxWilds w, Planetoid p)
    {
        var n = w.Nests!;
        var sites = new List<NestSite>();
        var step = n.Spacing * 1.15;
        var count = (int)Math.Clamp(Math.Round(4 * Math.PI * p.Radius * p.Radius / (step * step)), 1, 20000);
        var golden = Math.PI * (3 - Math.Sqrt(5));
        Span<float> shares = stackalloc float[PlanetBiomes.MaxBiomes];
        var cosSpacing = Math.Cos(n.Spacing / p.Radius);
        // Nests set by hand first (ids past every lattice index), standing where they are put: the scatter keeps its spacing from them.
        for (var k = 0; k < n.Placed.Count; k++)
        {
            var (la, lo, kind) = n.Placed[k];
            var dir = Planetoid.DirOfLatLon(la, lo);
            var h = p.HeightAt(dir.X, dir.Y, dir.Z);
            var slope = WildsGround.Slope(p, dir.X, dir.Y, dir.Z, h);
            WildsGround.Shares(p, dir.X, dir.Y, dir.Z, h, slope, shares);
            var biome = 0;
            for (var b = 1; b < shares.Length; b++)
                if (shares[b] > shares[biome])
                    biome = b;
            sites.Add(new NestSite(PlacedIds + k, dir, (byte)kind, false, (byte)biome, (float)(p.Radius + h)));
        }
        for (var i = 0; i < count; i++)
        {
            // The lattice point, nudged up to a quarter step each way across.
            var y = 1 - 2 * (i + 0.5) / count;
            var r = Math.Sqrt(Math.Max(0, 1 - y * y));
            var phi = i * golden;
            double x = Math.Cos(phi) * r, z = Math.Sin(phi) * r;
            double ex = z, ez = -x;
            var el = Math.Sqrt(ex * ex + ez * ez);
            if (el < 1e-6)
            {
                ex = 1;
                ez = 0;
                el = 1;
            }
            ex /= el;
            ez /= el;
            double nx = y * ez, ny = z * ex - x * ez, nz = -y * ex;
            var ja = (Hash(n.Seed, i, 1) - 0.5) * 0.5 * step / p.Radius;
            var jb = (Hash(n.Seed, i, 2) - 0.5) * 0.5 * step / p.Radius;
            x += ex * ja + nx * jb;
            y += ny * jb;
            z += ez * ja + nz * jb;
            var l = Math.Sqrt(x * x + y * y + z * z);
            x /= l;
            y /= l;
            z /= l;
            if (Hash(n.Seed, i, 3) >= n.Chance)
                continue;
            if (TooClose(w, n, p, x, y, z))
                continue;
            var h = p.HeightAt(x, y, z);
            var slope = WildsGround.Slope(p, x, y, z, h);
            if (slope > w.Slope || p.HasSeasCached && p.IsWater(x, y, z, h) || p.OnHighTop(x, y, z))
                continue;
            var sum = WildsGround.Shares(p, x, y, z, h, slope, shares);
            if (sum <= 0)
                continue;
            var best = -1;
            var most = 0f;
            for (var b = 0; b < n.KindOf.Length && b < shares.Length; b++)
                if (shares[b] > most)
                {
                    most = shares[b];
                    best = b;
                }
            if (best < 0 || n.KindOf[best] < 0)
                continue;
            var near = false;
            foreach (var s in sites)
                if (s.Dir.X * x + s.Dir.Y * y + s.Dir.Z * z > cosSpacing)
                {
                    near = true;
                    break;
                }
            if (near)
                continue;
            var dir = new Vector3((float)x, (float)y, (float)z);
            sites.Add(new NestSite(i, dir, (byte)n.KindOf[best], Hash(n.Seed, i, 4) < n.Matriarch, (byte)best, (float)(p.Radius + h))); // (the ground mesh's vertex height there: no tile is made off the main thread for it)
        }
        return sites;
    }

    /// <summary>Within the clear distance of a safe circle's centre (the landing: Sean 2026-12-02, no nest within 1.5 km), or in a keep circle?</summary>
    private static bool TooClose(SandboxWilds w, WildNests n, Planetoid p, double x, double y, double z)
    {
        foreach (var c in w.Safe)
        {
            if (!c.OnSphere)
                continue;
            var d = c.Dir;
            var cos = Math.Clamp(x * d.X + y * d.Y + z * d.Z, -1, 1);
            if (Math.Acos(cos) * p.Radius < MathF.Max(n.Clear, c.Radius))
                return true;
        }
        foreach (var (la, lo, r) in n.Keep)
        {
            var d = Planetoid.DirOfLatLon(la, lo);
            if (Math.Acos(Math.Clamp(x * d.X + y * d.Y + z * d.Z, -1, 1)) * p.Radius < r)
                return true;
        }
        return false;
    }
}
