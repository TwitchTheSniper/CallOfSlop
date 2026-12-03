using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// How much sky reaches dug ground (mining brief K2, Sean 2026-12-02: a mine is dark until the player lights it, with the
/// 3% floor every unlit place keeps, <see cref="RoomShade.Floor"/>). Worked out once per vertex as a dug block's mesh is
/// made (PlanetRendererDug.cs), never per frame: thirteen rays from just off the face, straight up and in two rings round
/// the local "up", each marched through the columns in growing steps until it meets solid ground (blocked), rises out of
/// the dug ground above the surface as built (sky), or has gone <see cref="SkyReach"/> metres (blocked). The share of
/// the weighted rays that reach the sky is the answer: 1 on open ground and in a wide pit, a little at a portal or the foot
/// of a shaft, 0 a few metres into a tunnel. Samples are kept per metre of column and of height until the ground changes, so a face's many
/// vertices, and the blocks made in one frame, cost one answer; a point open straight up within 2.5 m of the top takes the sky at once.
/// <para>
/// Samples outlive a change by up to half a second while the ground keeps changing (a machine digging every tick). A dig only redoes the blocks it changed: opening a shaft over an old tunnel lights that tunnel's blocks when their own
/// ground next changes, not at once (a known limit).
/// </para>
/// </summary>
public sealed partial class PlanetEdits
{
    /// <summary>How far a sky ray is followed (metres): past this, a shaft's foot or a tunnel's end is dark.</summary>
    public const float SkyReach = 48f;

    /// <summary>How far off the face the rays start (metres), so a wall doesn't shade itself.</summary>
    private const double SkyLift = 0.3;

    private readonly Dictionary<long, float> _sky = new();

    // The rays in the local frame: (sideways a, sideways b, up), and each one's weight (the sine of its rise: sky seen
    // straight up counts most). Straight up, six at 55 degrees and six at 20 degrees, the rings turned 30 degrees apart.
    private static readonly (double A, double B, double U, float W)[] SkyRays = MakeRays();

    private static readonly float SkyWeight = SumWeights();

    private static (double, double, double, float)[] MakeRays()
    {
        var r = new (double, double, double, float)[13];
        r[0] = (0, 0, 1, 1f);
        for (var k = 0; k < 6; k++)
        {
            double a1 = k * Math.PI / 3, a2 = a1 + Math.PI / 6;
            double e1 = 55 * Math.PI / 180, e2 = 20 * Math.PI / 180;
            r[1 + k] = (Math.Cos(a1) * Math.Cos(e1), Math.Sin(a1) * Math.Cos(e1), Math.Sin(e1), (float)Math.Sin(e1));
            r[7 + k] = (Math.Cos(a2) * Math.Cos(e2), Math.Sin(a2) * Math.Cos(e2), Math.Sin(e2), (float)Math.Sin(e2));
        }
        return r;
    }

    private static float SumWeights()
    {
        var s = 0f;
        foreach (var r in SkyRays)
            s += r.W;
        return s;
    }

    private int _skyVersion = -1;

    /// <summary>Drops every sample kept (a check that times them).</summary>
    internal void SkyForget()
    {
        _sky.Clear();
        _skyVersion = -1;
    }

    /// <summary>A dug block's mesh is about to be made: the samples kept are dropped if the ground changed since (blocks made at one version share them).</summary>
    public void SkyBegin()
    {
        if (_skyVersion == Version)
            return;
        // A machine digging every tick changes the ground every frame: the samples are kept for up to SkyKeep seconds of changes, so
        // its block isn't worked out cold each frame. The block being dug is made again every tick anyway, so a sample a dig made
        // stale is put right within that time.
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_skyVersion >= 0 && System.Diagnostics.Stopwatch.GetElapsedTime(_skyCleared, now).TotalSeconds < SkyKeep)
            return;
        _skyVersion = Version;
        _skyCleared = now;
        _sky.Clear();
    }

    /// <summary>How long (s) sky samples are kept while the ground keeps changing.</summary>
    private const double SkyKeep = 0.5;

    private long _skyCleared;

    /// <summary>The share of the sky (0-1) that reaches dug ground at world point <paramref name="p"/> facing <paramref name="n"/>.</summary>
    public float SkyAt(Vector3 p, Vector3 n)
    {
        double x = p.X + n.X * SkyLift - _p.Cx, y = p.Y + n.Y * SkyLift - _p.Cy, z = p.Z + n.Z * SkyLift - _p.Cz;
        var d = Math.Sqrt(x * x + y * y + z * z);
        if (d < 1)
            return 1f;
        double ux = x / d, uy = y / d, uz = z / d;
        ColumnAt(ux, uy, uz, out var f, out var ci, out var cj);
        var alt = d - _r;
        var key = ((long)f << 60) | ((long)((ci >> 1) & 0xFFFFF) << 40) | ((long)((cj >> 1) & 0xFFFFF) << 20) | (long)(((int)Math.Floor(alt) + (1 << 19)) & 0xFFFFF);
        if (_sky.TryGetValue(key, out var known))
            return known;
        float sky;
        if (Probe(x, y, z) == 2 || OpenAbove(f, ci, cj, (float)alt, 2.5f))
            sky = 1f; // (the start is already out of the dug ground, or open to the sky over a shallow dig: a crater's floor)
        else
        {
            // The local frame: up, and two sideways directions square to it.
            var ax = Math.Abs(ux) < 0.9 ? new Vector3D(1, 0, 0) : new Vector3D(0, 1, 0);
            var up = new Vector3D(ux, uy, uz);
            var sa = Vector3D.Cross(up, ax).Normalised();
            var sb = Vector3D.Cross(up, sa);
            var seen = 0f;
            foreach (var r in SkyRays)
            {
                double dx = sa.X * r.A + sb.X * r.B + up.X * r.U, dy = sa.Y * r.A + sb.Y * r.B + up.Y * r.U, dz = sa.Z * r.A + sb.Z * r.B + up.Z * r.U;
                if (Escapes(x, y, z, dx, dy, dz))
                    seen += r.W;
            }
            sky = seen / SkyWeight;
        }
        _sky[key] = sky;
        return sky;
    }

    /// <summary>Does a ray from (x, y, z) (relative to the middle) along unit (dx, dy, dz) leave the dug ground for the sky within <see cref="SkyReach"/>?</summary>
    private bool Escapes(double x, double y, double z, double dx, double dy, double dz)
    {
        double t = 0, step = 0.5;
        while (t < SkyReach)
        {
            t += step;
            step = Math.Min(step * 1.3, 4.0);
            switch (Probe(x + dx * t, y + dy * t, z + dz * t))
            {
                case 1:
                    return false;
                case 2:
                    return true;
            }
        }
        return false;
    }

    /// <summary>Is column (face, ci, cj) open straight up from altitude <paramref name="alt"/>, its top under <paramref name="within"/> m over it?</summary>
    private bool OpenAbove(int face, int ci, int cj, float alt, float within)
    {
        var c = Col(face, ci, cj);
        if (c < 0)
            return false;
        var s = _spans[c];
        var m = _count[c];
        var top = m > 0 ? MathF.Max(_orig[c], s[m * 2 - 1]) : _orig[c];
        if (top - alt > within)
            return false;
        for (var k = 0; k < m; k++)
            if (s[k * 2 + 1] > alt && s[k * 2] < top)
                return false; // (a span over the point: a roof)
        return true;
    }

    /// <summary>A point relative to the middle: 0 in a dug hollow, 1 in solid ground, 2 out in the open (above its column's dug ground and the surface as built).</summary>
    private int Probe(double x, double y, double z)
    {
        var d = Math.Sqrt(x * x + y * y + z * z);
        if (d < 1)
            return 1;
        double ux = x / d, uy = y / d, uz = z / d;
        var alt = (float)(d - _r);
        ColumnAt(ux, uy, uz, out var f, out var ci, out var cj);
        var c = Col(f, ci, cj);
        if (c < 0)
            return alt >= BaseAlt(ux, uy, uz) ? 2 : 1;
        var s = _spans[c];
        var m = _count[c];
        var top = m > 0 ? MathF.Max(_orig[c], s[m * 2 - 1]) : _orig[c];
        if (alt >= top)
            return 2;
        for (var k = 0; k < m; k++)
            if (alt >= s[k * 2] && alt < s[k * 2 + 1])
                return 1;
        return 0;
    }

    private readonly record struct Vector3D(double X, double Y, double Z)
    {
        public static Vector3D Cross(Vector3D a, Vector3D b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        public Vector3D Normalised()
        {
            var l = Math.Sqrt(X * X + Y * Y + Z * Z);
            return new Vector3D(X / l, Y / l, Z / l);
        }
    }
}
