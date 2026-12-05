using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// Dark below ground for everything that isn't dug ground (lighting brief L2, Sean 2026-12-02: option B, dark where unknown, and
/// the 3% floor every unlit place keeps, <see cref="RoomShade.Floor"/>, mines too). Dug faces already carry the share of the sky
/// that reaches them in their vertices (<see cref="PlanetEdits.SkyAt"/>, mining brief K2); a body, a player or a zombie standing in a
/// tunnel, and the air in it, had the open sky's light.
/// <para>
/// A small map round the camera on a planetoid holds, for each metre of ground (<see cref="Texels"/> x <see cref="Texels"/>, laid
/// on the tangent plane at the camera), the <b>covered hollow</b> of its dug column: the bottom of the column's top solid span
/// (the roof: anything under it has rock over it) and the floor of the hollow under that roof, with the share of the sky in that
/// hollow and the least share in any hollow lower down (<see cref="PlanetEdits.SkyAt"/> at its middle). A column with one span
/// (untouched ground, a pit, a crater, a trench) has no roof: what stands there is open to the sky. <c>Lighting.Glsl</c>'s
/// <c>UnderAt</c> reads the four texels round a pixel (texture unit <see cref="Unit"/>), takes the sky share of each one whose roof
/// is over the pixel's altitude (1 where none is) and filters the four, so the light falls off from a portal into a tunnel as the
/// dug walls' does. <c>ApplyLightAt</c> takes it as the dug faces take theirs (gUnderSky), and the fog adds no sky light under ground.
/// </para>
/// <para>
/// Made on the CPU a slice a frame (<see cref="BudgetMs"/>) into a second array and sent whole when done, so the map in use is always
/// complete: again when the camera moves <see cref="Recentre"/> from its middle, or when ground under the map changed (the versions of
/// the chunks it read, at most every <see cref="Settle"/> seconds while a machine digs). No planetoid, no dug ground or
/// <c>--no-under-dark</c>: nothing runs and the shaders skip it on one uniform. Flat maps' dug ground isn't darkened (their caves are:
/// <see cref="TerrainVoids.Light"/>).
/// </para>
/// </summary>
public static unsafe class UnderSky
{
    /// <summary>The map's texture unit (0-32 are taken: WorldShadows 31, AerialFog 32).</summary>
    public const int Unit = 33;

    /// <summary>Texels along a side (one a metre: a 128 m square round the camera).</summary>
    public const int Texels = 128;

    /// <summary>A texel's side (m).</summary>
    public const float Cell = 1f;

    /// <summary>How far the camera goes from the map's middle before it is made again round it (m): 40 m left on every side.</summary>
    public const float Recentre = 24f;

    /// <summary>The CPU time (ms) a frame gives to making the map (at least one row).</summary>
    public const double BudgetMs = 0.35;

    /// <summary>The least time (s) between two makings for changed ground (a machine digging changes it every tick).</summary>
    public const double Settle = 0.5;

    /// <summary>A texel's roof with no covered hollow: nothing is under it.</summary>
    private const float NoRoof = -1e9f;

    /// <summary>--no-under-dark: bodies, players and fog under ground keep the open sky's light, as before (a before picture, a bench).</summary>
    public static bool ForcedOff;

    /// <summary>True while a map with some covered hollow is in use (the LitFrame block turns <c>UnderAt</c> on).</summary>
    public static bool Live { get; private set; }

    /// <summary>The share of the sky at the camera (1 in the open): the first-person gun and the lit fog take it.</summary>
    public static float Eye { get; private set; } = 1f;

    /// <summary>The map in use: its middle (world), its axes (east, north on the tangent plane, up), its middle's altitude, 1 / (2 x its radius from the planet's centre), the highest roof on it.</summary>
    public static Vector3 Centre, East, North, Up;
    public static float CentreAlt, Bend, MaxRoof;

    /// <summary>Makings finished, and the last one's CPU time (ms; checks, the perf window).</summary>
    public static int Made;
    public static double LastMs;

    private static readonly float[] Building = new float[Texels * Texels * 4];
    private static readonly float[] InUse = new float[Texels * Texels * 4];
    private static readonly HashSet<int> BuildChunks = new(), UseChunks = new();
    private static int _row = -1, _col, _useStamp;
    private static bool _buildAny, _hasMap;
    private static float _buildMax;
    private static Vector3 _bC, _bE, _bN, _bU;
    private static double _bAlt, _bRad, _buildMs;
    private static Planetoid? _planet;
    private static int _seenVersion = -1, _seenGeneration = -1;
    private static long _startedAt;
    private static uint _tex;
    private static bool _broken;

    /// <summary>The frame's map (before the world is drawn): goes on making it, starts it again where needed, and works out <see cref="Eye"/>.</summary>
    public static void Frame(Map map, Vector3 cam)
    {
        if (CameraFeeds.InPass)
            return; // (a camera part's picture: the map stays round the player's camera, and Eye with it)
        var pl = map.Planetoid;
        var e = pl?.EditsIfMade;
        if (ForcedOff || PlanetRenderer.DugSkyOff || pl == null || e is not { Any: true } || _broken)
        {
            Clear();
            return;
        }
        if (!ReferenceEquals(pl, _planet) || e.Generation != _seenGeneration)
        {
            Clear();
            _planet = pl;
            _seenGeneration = e.Generation;
        }
        if (_row < 0 && Wanted(pl, e, cam))
            Start(pl, e, cam);
        if (_row >= 0)
            Step(pl, e);
        Eye = _hasMap && Live ? At(pl, cam) : 1f;
    }

    /// <summary>Not on a planetoid with dug ground (or off): nothing in use.</summary>
    private static void Clear()
    {
        Live = false;
        _hasMap = false;
        _row = -1;
        _planet = null;
        _seenVersion = _seenGeneration = -1;
        Eye = 1f;
        UseChunks.Clear();
    }

    private static bool Wanted(Planetoid pl, PlanetEdits e, Vector3 cam)
    {
        if (!_hasMap)
            return true;
        var q = cam - Centre;
        var off = q - Up * Vector3.Dot(q, Up);
        if (off.LengthSquared() > Recentre * Recentre || MathF.Abs(Vector3.Dot(q, Up)) > 2f * Recentre)
            return true;
        if (e.Version == _seenVersion)
            return false;
        if (System.Diagnostics.Stopwatch.GetElapsedTime(_startedAt).TotalSeconds < Settle)
            return false;
        // Ground changed somewhere: only a change in a chunk the map read (or a new chunk under it) makes it again.
        if (ChunkStamp(e, UseChunks) == _useStamp && !NewChunkUnder(e))
        {
            _seenVersion = e.Version;
            return false;
        }
        return true;
    }

    private static int _seenChunkCount;

    /// <summary>Has ground been dug in a chunk the map didn't read as dug (a new tunnel under the map)?</summary>
    private static bool NewChunkUnder(PlanetEdits e) => e.Chunks.Count != _seenChunkCount;

    private static int ChunkStamp(PlanetEdits e, HashSet<int> keys)
    {
        var s = 0;
        foreach (var k in keys)
            s = s * 31 + e.ChunkVersion(k);
        return s;
    }

    private static void Start(Planetoid pl, PlanetEdits e, Vector3 cam)
    {
        double x = cam.X - pl.Cx, y = cam.Y - pl.Cy, z = cam.Z - pl.Cz;
        var d = Math.Sqrt(x * x + y * y + z * z);
        if (d < 1)
            return;
        var up = new Vector3((float)(x / d), (float)(y / d), (float)(z / d));
        var side = MathF.Abs(up.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
        var east = Vector3.Normalize(Vector3.Cross(side, up));
        var north = Vector3.Cross(up, east);
        (_bC, _bE, _bN, _bU, _bRad, _bAlt) = (cam, east, north, up, d, d - pl.Radius);
        _row = 0;
        _col = 0;
        _buildAny = false;
        _buildMax = NoRoof;
        _buildMs = 0;
        BuildChunks.Clear();
        _seenVersion = e.Version;
        _seenChunkCount = e.Chunks.Count;
        _startedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!AnyChunkNear(pl, e, up, d))
        {
            // No dug chunk reaches the map: nothing to read (open ground far from every dig costs this test alone).
            _row = Texels;
            Step(pl, e);
        }
    }

    /// <summary>Does any dug chunk come within the map's reach of the camera (direction <paramref name="up"/>, <paramref name="d"/> from the middle)?</summary>
    private static bool AnyChunkNear(Planetoid pl, PlanetEdits e, Vector3 up, double d)
    {
        var chunk = PlanetEdits.ChunkCells * pl.Cell;
        var reach = (Texels * Cell * 0.75 + chunk) / d; // (half the map's diagonal and a chunk's side, as an angle)
        var cosReach = Math.Cos(Math.Min(reach, Math.PI));
        var chunks = e.Chunks;
        for (var k = 0; k < chunks.Count; k++)
        {
            e.ChunkOf(chunks[k], out var f, out var i0, out var j0);
            pl.DirOf(f, i0 + PlanetEdits.ChunkCells * 0.5, j0 + PlanetEdits.ChunkCells * 0.5, out var x, out var y, out var z);
            var l = Math.Sqrt(x * x + y * y + z * z);
            if ((x * up.X + y * up.Y + z * up.Z) / l >= cosReach)
                return true;
        }
        return false;
    }

    /// <summary>Rows of the map being made until the frame's budget is spent; sent and put in use once the last is made.</summary>
    private static void Step(Planetoid pl, PlanetEdits e)
    {
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        e.SkyBegin();
        Span<float> col = stackalloc float[4];
        double cx = _bC.X - pl.Cx, cy = _bC.Y - pl.Cy, cz = _bC.Z - pl.Cz;
        while (_row < Texels)
        {
            var oy = (_row + 0.5f - Texels * 0.5f) * Cell;
            for (var i = _col; i < Texels; i++)
            {
                if (i > _col && (i & 7) == 0 && System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds >= BudgetMs)
                {
                    _col = i; // (a cold mine: SkyAt's rays can cost far more than a row's share; go on from here next frame)
                    _buildMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                    return;
                }
                var ox = (i + 0.5f - Texels * 0.5f) * Cell;
                double px = cx + _bE.X * ox + _bN.X * oy, py = cy + _bE.Y * ox + _bN.Y * oy, pz = cz + _bE.Z * ox + _bN.Z * oy;
                var pd = Math.Sqrt(px * px + py * py + pz * pz);
                Texel(pl, e, px / pd, py / pd, pz / pd, col);
                var o = (_row * Texels + i) * 4;
                Building[o] = col[0];
                Building[o + 1] = col[1];
                Building[o + 2] = col[2];
                Building[o + 3] = col[3];
                if (col[0] > NoRoof)
                {
                    _buildAny = true;
                    _buildMax = MathF.Max(_buildMax, col[0]);
                }
            }
            _row++;
            _col = 0;
            if (System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds >= BudgetMs)
                break;
        }
        _buildMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        if (_row < Texels)
            return;
        _row = -1;
        Array.Copy(Building, InUse, Building.Length);
        (Centre, East, North, Up) = (_bC, _bE, _bN, _bU);
        CentreAlt = (float)_bAlt;
        Bend = (float)(0.5 / _bRad);
        MaxRoof = _buildMax;
        UseChunks.Clear();
        foreach (var k in BuildChunks)
            UseChunks.Add(k);
        _useStamp = ChunkStamp(e, UseChunks);
        _hasMap = true;
        Live = _buildAny;
        Made++;
        LastMs = _buildMs;
        if (Live)
            Upload();
    }

    /// <summary>One texel: (roof, its hollow's sky, its hollow's floor, the least sky lower down); no roof: (NoRoof, 1, NoRoof, 1).</summary>
    private static void Texel(Planetoid pl, PlanetEdits e, double ux, double uy, double uz, Span<float> into)
    {
        into[0] = NoRoof;
        into[1] = 1f;
        into[2] = NoRoof;
        into[3] = 1f;
        e.ColumnAt(ux, uy, uz, out var f, out var ci, out var cj);
        if (!e.Touched(f, ci / e.Sub, cj / e.Sub))
            return;
        var per = e.ChunksPerSide;
        BuildChunks.Add((f * per + cj / e.Sub / PlanetEdits.ChunkCells) * per + ci / e.Sub / PlanetEdits.ChunkCells);
        if (!e.TryColumn(ux, uy, uz, out var spans) || spans.Length < 4)
            return;
        var m = spans.Length / 2;
        var roof = spans[(m - 1) * 2];
        var floor = spans[(m - 2) * 2 + 1];
        if (roof - floor < 0.05f)
            return;
        into[0] = roof;
        into[2] = floor;
        into[1] = HollowSky(pl, e, ux, uy, uz, floor, roof);
        var low = into[1];
        for (var k = m - 2; k >= 1 && k >= m - 3; k--) // (two more hollows at most: a deeper level of a mine)
        {
            float lr = spans[k * 2], lf = spans[(k - 1) * 2 + 1];
            if (lr - lf >= 0.05f)
                low = MathF.Min(low, HollowSky(pl, e, ux, uy, uz, lf, lr));
        }
        into[3] = low;
    }

    /// <summary>The share of the sky in a hollow from altitude <paramref name="floor"/> to <paramref name="roof"/>, at a person's middle over its floor (or half way up a low one).</summary>
    private static float HollowSky(Planetoid pl, PlanetEdits e, double ux, double uy, double uz, float floor, float roof)
    {
        var alt = floor + MathF.Min(1.2f, (roof - floor) * 0.5f);
        var r = pl.Radius + alt;
        var p = new Vector3((float)(pl.Cx + ux * r), (float)(pl.Cy + uy * r), (float)(pl.Cz + uz * r));
        return e.SkyAt(p, new Vector3((float)ux, (float)uy, (float)uz));
    }

    /// <summary>The map's answer at world point <paramref name="p"/> (Lighting.Glsl's <c>UnderAt</c>, on the CPU: the eye, checks).</summary>
    public static float At(Planetoid pl, Vector3 p)
    {
        if (!_hasMap || !Live)
            return 1f;
        double x = p.X - pl.Cx, y = p.Y - pl.Cy, z = p.Z - pl.Cz;
        var alt = (float)(Math.Sqrt(x * x + y * y + z * z) - pl.Radius);
        if (alt > MaxRoof)
            return 1f;
        var q = p - Centre;
        float u = Vector3.Dot(q, East), v = Vector3.Dot(q, North);
        float tx = u / Cell + Texels * 0.5f - 0.5f, ty = v / Cell + Texels * 0.5f - 0.5f;
        int i0 = (int)MathF.Floor(tx), j0 = (int)MathF.Floor(ty);
        float fx = tx - i0, fy = ty - j0;
        return Mix(Mix(One(i0, j0, alt), One(i0 + 1, j0, alt), fx), Mix(One(i0, j0 + 1, alt), One(i0 + 1, j0 + 1, alt), fx), fy);

        static float Mix(float a, float b, float t) => a + (b - a) * t;
    }

    private static float One(int i, int j, float alt)
    {
        if ((uint)i >= Texels || (uint)j >= Texels)
            return 1f;
        var o = (j * Texels + i) * 4;
        if (alt >= InUse[o])
            return 1f;
        return alt > InUse[o + 2] - 0.5f ? InUse[o + 1] : InUse[o + 3];
    }

    private static void Upload()
    {
        if (_tex == 0)
        {
            try
            {
                GlTexture t = default;
                Native.glGenTextures(1, &t);
                _tex = t.Id;
                Native.glActiveTexture(GL_TEXTURE0 + Unit);
                Native.glBindTexture(GL_TEXTURE_2D, _tex);
                Native.glTexImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA32F, Texels, Texels, 0, GL_RGBA, GL_FLOAT, null);
                Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST);
                Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_NEAREST);
                Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
                Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
                Console.WriteLine($"[under] dark below ground ready: {Texels} x {Texels} m round the camera, texture unit {Unit}");
            }
            catch (Exception ex)
            {
                _broken = true;
                Live = false;
                Console.WriteLine($"[under] dark below ground off: {ex.Message}");
                return;
            }
        }
        Native.glActiveTexture(GL_TEXTURE0 + Unit);
        Native.glBindTexture(GL_TEXTURE_2D, _tex);
        fixed (float* p = InUse)
            Native.glTexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, Texels, Texels, GL_RGBA, GL_FLOAT, p);
        Native.glActiveTexture(GL_TEXTURE0);
    }
}
