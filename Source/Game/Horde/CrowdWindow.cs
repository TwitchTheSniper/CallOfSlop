using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The crowd window's frame (docs/sandbox/MASS-HORDE.md, "On round worlds"): on a planetoid the crowd tiers work in a
/// flat local frame, the tangent plane at <see cref="O"/> (a point on the ground), with x right, y up and -z north as
/// everywhere else (GravityFrames). A crowd zombie's (x, z) and the window ground's height y are that frame's; a world
/// point is <c>O + R x + U y - N z</c>, a rigid move, so distances, rays and blasts carry over unchanged. Across the
/// window (a kilometre) the planet's own up leans at most a couple of degrees from the frame's. Off (a flat map): every
/// call returns what it is given, so the flat maps' crowd is exactly as before.
/// </summary>
public struct CrowdFrame
{
    public bool On;
    public Vector3 O, R, U, N;

    /// <summary>The frame of a window centred on the ground point <paramref name="origin"/> (the map's gravity frame there).</summary>
    public static CrowdFrame At(Vector3 origin)
    {
        GravityFrames.Frame(origin, out var r, out var u, out var n);
        return new CrowdFrame { On = true, O = origin, R = r, U = u, N = n };
    }

    public readonly Vector3 ToLocal(Vector3 w)
    {
        if (!On)
            return w;
        var v = w - O;
        return new Vector3(Vector3.Dot(v, R), Vector3.Dot(v, U), -Vector3.Dot(v, N));
    }

    public readonly Vector3 ToWorld(Vector3 l) => On ? O + R * l.X + U * l.Y - N * l.Z : l;

    public readonly Vector3 DirToLocal(Vector3 d) => On ? new Vector3(Vector3.Dot(d, R), Vector3.Dot(d, U), -Vector3.Dot(d, N)) : d;

    public readonly Vector3 DirToWorld(Vector3 d) => On ? R * d.X + U * d.Y - N * d.Z : d;

    /// <summary>Local to world as a row-vector matrix (System.Numerics: p * M), for the crowd's shader and its culling.</summary>
    public readonly Matrix4x4 Matrix => On
        ? new Matrix4x4(R.X, R.Y, R.Z, 0, U.X, U.Y, U.Z, 0, -N.X, -N.Y, -N.Z, 0, O.X, O.Y, O.Z, 1)
        : Matrix4x4.Identity;

    /// <summary>A world look direction as the frame's yaw and pitch (atan2(x, -z), asin(y), as GravityFrames.Angles).</summary>
    public readonly (float Yaw, float Pitch) Angles(Vector3 dirWorld)
    {
        var l = DirToLocal(dirWorld);
        var len = l.Length();
        if (len < 1e-6f)
            return (0, 0);
        return (MathF.Atan2(l.X, -l.Z), MathF.Asin(Math.Clamp(l.Y / len, -1f, 1f)));
    }
}

/// <summary>
/// The ground under a crowd window, laid a slice at a time (no hitch: <see cref="Step"/> does a budget of probes a tick):
/// a height grid of <see cref="HCell"/> m in the window's frame (each point the ground straight down the frame's up,
/// probed radially from the height its neighbour had, which lands within centimetres), and which points are water too
/// deep to wade (<see cref="Planetoid.CrowdDeepWater"/>). Done, <see cref="Ground"/> is a plain heightfield in the frame,
/// so everything the crowd does on a terrain map (the walk, the sight lines, the horizon, the drawing) works on it
/// unchanged. The host builds one for the crowd (with its walls: HordeCrowd.Window.cs); a joined client builds its own for
/// drawing from the origin the keyframe carries. Pure function of the planet and the origin.
/// </summary>
public sealed class CrowdWindowGround
{
    /// <summary>The window's half size (m): 1 km across, which the network's 255 cells of 4 m cover.</summary>
    public const float Half = 500f;

    /// <summary>Height grid spacing (m), and its points a side.</summary>
    public const float HCell = 4f;

    public const int HN = (int)(Half * 2 / HCell) + 1;

    /// <summary>The deepest water (m) the crowd wades; deeper is a wall (Sean, 2026-12-02: wade shallows, stop at deep water).</summary>
    public const float WadeDepth = 1.2f;

    /// <summary>The smallest planet a window is laid on: across the window its ground falls at most Half^2 / 2R (12.5 m) below the frame.</summary>
    public const double MinRadius = Half * 20;

    public readonly CrowdFrame Frame;
    private readonly Planetoid _planet;
    private readonly float[] _h = new float[HN * HN];

    /// <summary>Per height point: water too deep to wade.</summary>
    public readonly bool[] Deep = new bool[HN * HN];

    private int _laid;

    /// <summary>The ground, once laid (null before).</summary>
    public TerrainData? Ground { get; private set; }

    public int Probes => _laid;

    public double Ms;

    public CrowdWindowGround(Planetoid planet, CrowdFrame frame)
    {
        _planet = planet;
        Frame = frame;
        // The planet makes its ground tiles on demand (Planetoid.MakeTile, safe from any thread), a few ms each: a worker
        // makes the window's first, so no tick or frame pays for them. The probes wait for it.
        _warm = Task.Run(Warm);
    }

    private readonly Task _warm;

    /// <summary>On a worker: the ground straight under every 8 m of the window, which makes the planet's tiles there.</summary>
    private void Warm()
    {
        var t0 = Stopwatch.GetTimestamp();
        WarmStartDelayMs = Stopwatch.GetElapsedTime(_made, t0).TotalMilliseconds;
        var f = Frame;
        var c = _planet.Center;
        for (var z = -Half - 8; z <= Half + 8; z += 8)
            for (var x = -Half - 8; x <= Half + 8; x += 8)
            {
                var d = f.O + f.R * x - f.N * z - c;
                var l = d.Length();
                if (l > 1e-3f)
                    _planet.SurfaceRadius(d / l, out _);
            }
        WarmMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
    }

    private readonly long _made = Stopwatch.GetTimestamp();

    /// <summary>How long the worker waited to start, and took (ms; check).</summary>
    public double WarmStartDelayMs, WarmMs;

    public bool Warmed => _warm.IsCompleted;

    /// <summary>Can a window be laid on this planet (big enough that a kilometre of it is nearly flat)?</summary>
    public static bool Fits(Planetoid? p) => p != null && p.Radius >= MinRadius;

    /// <summary>Lays up to <paramref name="budget"/> points (stopping after about <paramref name="maxMs"/>); true once the whole grid is laid and <see cref="Ground"/> made.</summary>
    public bool Step(int budget, double maxMs = double.MaxValue)
    {
        if (Ground != null)
            return true;
        if (!_warm.IsCompleted)
            return false; // (the worker is still making the planet's tiles under the window)
        var t0 = Stopwatch.GetTimestamp();
        var f = Frame;
        var centre = _planet.Center;
        var radius = (float)_planet.Radius;
        var end = Math.Min(HN * HN, _laid + budget);
        var stopAt = maxMs < double.MaxValue ? t0 + (long)(maxMs * Stopwatch.Frequency / 1000) : long.MaxValue;
        var k = _laid;
        for (; k < end; k++)
        {
            if ((k & 3) == 0 && k > _laid && Stopwatch.GetTimestamp() > stopAt)
                break; // (cold ground: the planet makes its tiles on demand; the rest next time)
            int i = k % HN, j = k / HN;
            var guess = k == 0 ? 0f : i > 0 ? _h[k - 1] : _h[k - HN];
            var p = f.O + f.R * (-Half + i * HCell) - f.N * (-Half + j * HCell) + f.U * guess;
            var g = _planet.GroundUnder(p);
            var rel = g - centre;
            var d = rel.Length();
            var y = Vector3.Dot(g - f.O, f.U);
            if (!float.IsFinite(y))
                y = guess;
            _h[k] = y;
            Deep[k] = d > 1e-3f && _planet.CrowdDeepWater(rel / d, d - radius, WadeDepth);
        }
        _laid = k;
        if (_laid >= HN * HN)
            Ground = new TerrainData(HN, HN, HCell, -Half, -Half, _h, new byte[HN * HN], new TerrainSurface());
        Ms += Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        return Ground != null;
    }

    /// <summary>
    /// Once laid: probes again the height points within the frame's square (<paramref name="x0"/>, <paramref name="z0"/>) to
    /// (<paramref name="x1"/>, <paramref name="z1"/>), and their deep water: the ground under them was dug or filled (DugNotes;
    /// terrain brief J). Each from a little over the height it had, so a pit's floor and a bank's top are both found. Returns
    /// the points probed.
    /// </summary>
    public int Reprobe(float x0, float z0, float x1, float z1)
    {
        if (Ground == null)
            return 0;
        int i0 = Math.Clamp((int)MathF.Floor((x0 + Half) / HCell), 0, HN - 1), i1 = Math.Clamp((int)MathF.Ceiling((x1 + Half) / HCell), 0, HN - 1);
        int j0 = Math.Clamp((int)MathF.Floor((z0 + Half) / HCell), 0, HN - 1), j1 = Math.Clamp((int)MathF.Ceiling((z1 + Half) / HCell), 0, HN - 1);
        var f = Frame;
        var centre = _planet.Center;
        var radius = (float)_planet.Radius;
        var n = 0;
        for (var j = j0; j <= j1; j++)
            for (var i = i0; i <= i1; i++)
            {
                var k = j * HN + i;
                var p = f.O + f.R * (-Half + i * HCell) - f.N * (-Half + j * HCell) + f.U * (_h[k] + ProbeOver);
                var g = _planet.GroundUnder(p);
                var rel = g - centre;
                var d = rel.Length();
                var y = Vector3.Dot(g - f.O, f.U);
                if (float.IsFinite(y))
                    _h[k] = y;
                Deep[k] = d > 1e-3f && _planet.CrowdDeepWater(rel / d, d - radius, WadeDepth);
                n++;
            }
        return n;
    }

    /// <summary>How far over the old height a probe again starts (m): a fill as tall as this is found on its top, a taller one from under it (the fill's own top is still found: GroundUnder answers the span a point is in).</summary>
    public const float ProbeOver = 3f;

    /// <summary>Is the nearest height point to the frame's (x, z) deep water?</summary>
    public bool DeepAt(float x, float z)
    {
        var i = Math.Clamp((int)MathF.Round((x + Half) / HCell), 0, HN - 1);
        var j = Math.Clamp((int)MathF.Round((z + Half) / HCell), 0, HN - 1);
        return Deep[j * HN + i];
    }
}
