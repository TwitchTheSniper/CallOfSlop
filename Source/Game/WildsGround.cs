using System.Numerics;

namespace CallOfSlop;

/// <summary>Why nothing rises at a spot (the wilds check counts each).</summary>
public enum WildQuiet : byte
{
    None,
    /// <summary>The biome's row says 0 (a glade).</summary>
    Biome,
    /// <summary>Steeper than the section's slope (cliffs, tower and gorge walls).</summary>
    Slope,
    /// <summary>A sea's or a river's water.</summary>
    Water,
    /// <summary>A high flat top behind sheer walls: a tepui's or a karst tower's.</summary>
    Landform,
    /// <summary>The slow noise mask's quiet stretches.</summary>
    Mask,
    /// <summary>An authored safe circle (the landing).</summary>
    Safe,
    /// <summary>A cleared nest's territory (thread E's hook: <c>Game.WildCleared</c>).</summary>
    Cleared,
    /// <summary>The spot's density roll said no (thin ground: savanna beside jungle).</summary>
    Thin,
    /// <summary>Held ground (GameSandboxHeld.cs): the try moved on out past the base's edge, out of sight.</summary>
    Held,
}

/// <summary>
/// What the wilds' rules say about a spot (Tangle wilds, Sean 2026-12-02: zombies that belong to the ground they rise
/// from): its biome shares, whether it is quiet ground and how many zombies a person standing there draws. A function of
/// the planetoid and the map's <see cref="SandboxWilds"/> alone, so the game's risings (GameSandboxWilds.cs) and the threat
/// picture of <c>--check-planetoid --png</c> (PlanetCli.cs) read the same answer. Allocates nothing after the first call.
/// </summary>
public static class WildsGround
{
    public const int QuietReasons = 10;

    /// <summary>The ground's slope at unit direction (x, y, z), height <paramref name="h"/>: two tangents, 3 m each way (degrees).</summary>
    public static float Slope(Planetoid p, double x, double y, double z, double h)
    {
        // Tangents: east and north (any pair across up does; near the pole east falls back to +X).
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
        var e = 3.0 / p.Radius;
        double H(double ax, double ay, double az, double s)
        {
            double qx = x + ax * s, qy = y + ay * s, qz = z + az * s;
            var l = Math.Sqrt(qx * qx + qy * qy + qz * qz);
            return p.HeightAt(qx / l, qy / l, qz / l);
        }
        var ga = (H(ex, 0, ez, e) - H(ex, 0, ez, -e)) / 6.0;
        var gb = (H(nx, ny, nz, e) - H(nx, ny, nz, -e)) / 6.0;
        return (float)(Math.Atan(Math.Sqrt(ga * ga + gb * gb)) * 180 / Math.PI);
    }

    /// <summary>
    /// Is the spot quiet ground by the planetoid's lie (not its biome): too steep, water, a high flat top, the noise mask, a
    /// safe circle. <paramref name="h"/> is the ground's height, <paramref name="slope"/> in degrees.
    /// </summary>
    public static WildQuiet Quiet(SandboxWilds w, Planetoid p, double x, double y, double z, double h, float slope)
    {
        if (InSafe(w, p, x, y, z))
            return WildQuiet.Safe;
        if (slope > w.Slope)
            return WildQuiet.Slope;
        if (p.HasSeasCached && p.IsWater(x, y, z, h))
            return WildQuiet.Water;
        if (p.OnHighTop(x, y, z))
            return WildQuiet.Landform;
        if (w.Quiet > 0 && Mask(w, p, x, y, z) < QuietCut(w, p))
            return WildQuiet.Mask;
        return WildQuiet.None;
    }

    /// <summary>Is unit direction (x, y, z) inside one of the section's safe circles (on a sphere)?</summary>
    public static bool InSafe(SandboxWilds w, Planetoid p, double x, double y, double z)
    {
        foreach (var c in w.Safe)
        {
            if (!c.OnSphere)
                continue;
            var d = c.Dir;
            var cos = Math.Clamp(x * d.X + y * d.Y + z * d.Z, -1, 1);
            if (Math.Acos(cos) * p.Radius < c.Radius)
                return true;
        }
        return false;
    }

    /// <summary>Is a flat map's point inside one of the section's x, z safe circles?</summary>
    public static bool InSafeFlat(SandboxWilds w, Vector3 at)
    {
        foreach (var c in w.Safe)
            if (!c.OnSphere && (at.X - c.X) * (at.X - c.X) + (at.Z - c.Z) * (at.Z - c.Z) < c.Radius * c.Radius)
                return true;
        return false;
    }

    /// <summary>The quiet mask's noise at a place (about -0.6 to 0.6).</summary>
    private static float Mask(SandboxWilds w, Planetoid p, double x, double y, double z) =>
        (float)Planetoid.Fbm3(x * p.Radius, y * p.Radius, z * p.Radius, w.QuietScale, 2, 0.5, 2.1, 4517);

    /// <summary>The mask's cut for the section's quiet share: the share-th of 4,096 even samples of the sphere (once).</summary>
    private static float QuietCut(SandboxWilds w, Planetoid p)
    {
        if (!float.IsNaN(w.QuietCut))
            return w.QuietCut;
        const int N = 4096;
        var v = new float[N];
        var golden = Math.PI * (3 - Math.Sqrt(5));
        for (var i = 0; i < N; i++)
        {
            var y = 1 - (i + 0.5) * 2.0 / N;
            var r = Math.Sqrt(1 - y * y);
            v[i] = Mask(w, p, Math.Cos(golden * i) * r, y, Math.Sin(golden * i) * r);
        }
        Array.Sort(v);
        return w.QuietCut = v[Math.Clamp((int)(w.Quiet * N), 0, N - 1)];
    }

    /// <summary>
    /// The biomes' shares at a spot into <paramref name="shares"/> (one per planetoid biome; fields included). Returns their
    /// sum: the rest is ground in no biome, which takes the section's default row.
    /// </summary>
    public static float Shares(Planetoid p, double x, double y, double z, double h, float slope, Span<float> shares)
    {
        if (p.Biomes is not { } pb)
            return 0;
        return pb.Weights(x, y, z, p.Radius, (float)h, slope, shares, p, out _);
    }

    /// <summary>How many round a person standing at a spot with these shares (the rows blended by share).</summary>
    public static float Count(SandboxWilds w, ReadOnlySpan<float> shares, float sum)
    {
        var n = (1 - MathF.Min(sum, 1)) * w.Default.Zombies;
        for (var b = 0; b < w.RowOf.Length && b < shares.Length; b++)
            if (shares[b] > 0)
                n += shares[b] * w.Row(b).Zombies;
        return n;
    }

    /// <summary>The seconds between risings round a person at a spot with these shares (blended as the count).</summary>
    public static float Every(SandboxWilds w, ReadOnlySpan<float> shares, float sum)
    {
        var e = (1 - MathF.Min(sum, 1)) * w.Default.Every;
        for (var b = 0; b < w.RowOf.Length && b < shares.Length; b++)
            if (shares[b] > 0)
                e += shares[b] * w.Row(b).Every;
        return MathF.Max(e, 0.2f);
    }

    /// <summary>A biome picked by its share (<paramref name="r"/> 0 to 1): its index, or -1 for ground in no biome.</summary>
    public static int Pick(ReadOnlySpan<float> shares, int count, float sum, float r)
    {
        var t = r * MathF.Max(sum, 1);
        for (var b = 0; b < count && b < shares.Length; b++)
        {
            t -= shares[b];
            if (t < 0 && shares[b] > 0)
                return b;
        }
        return -1;
    }
}
