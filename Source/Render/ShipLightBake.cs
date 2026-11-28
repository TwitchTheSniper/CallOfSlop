using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// A ship design's room lamps baked into a light grid in the body's frame (Karl, 2026-11-28, the doc "Ship lighting without hard limits":
/// straight to the bake, 10 cm cells). Every steady lamp of the design (each room's ceiling strips and every light bar, as whole lines:
/// <see cref="DesignParts.BarRun"/>) lights every cell in its range, past rays cast against the design's own mesh (its hull, rooms,
/// furniture and shut doors), so there is no cap on how many lamps light a room, a lamp's light never goes through a wall, and a bar's
/// shadow is a line's (soft, from its whole length), not a point's. The design mesh reads it in the shader (Lighting.Glsl <c>ShipLight</c>);
/// those lamps then no longer light it live (<see cref="ConstructLamps"/> marks them), though they still light people and loose parts.
/// <para>
/// The grid is dense, <see cref="Cell"/> on a side, over the lamps' reach within the mesh's bounds; past <see cref="MaxCells"/> its cell
/// grows (the log says so). Visibility is traced at every other cell first (20 cm) and only where those corners disagree at each cell,
/// so open space costs an eighth of the rays and a shadow's edge is still found at 10 cm. A light is the shader's own strip light
/// (<c>DynLight</c>: the same falloff, face and line gain), so a baked lamp looks as the live one did, less what it can't see.
/// </para>
/// Runs on a worker thread (<see cref="Start"/>); nothing here touches the GL.
/// </summary>
public static class ShipLightBake
{
    /// <summary>The cell's side (m).</summary>
    public const float Cell = 0.1f;

    /// <summary>How far a baked lamp's light reaches (m; the live lamps' <see cref="ConstructLamps.Range"/> is 4.5: a room's far wall stayed black).</summary>
    public const float Range = 6f;

    /// <summary>The shader's strip constants (Lighting.Glsl DynLight): its fill behind its face and the piece a line's gain is measured against.</summary>
    private const float StripFill = 0.05f, StripPiece = 0.9f;

    /// <summary>A line light of the design, in the body's rest frame (colour without the frame's lamp strength).</summary>
    public readonly record struct Lamp(Vector3 At, Vector3 Half, Vector3 Face, Vector3 Colour);

    /// <summary>What a bake reads, taken on the main thread (<see cref="Gather"/>): occluding triangles and lamps, both in the rest frame.</summary>
    public sealed class Input
    {
        public float[] Tris = []; // (9 floats a triangle)
        public int TriCount;
        public Lamp[] Lamps = [];
        public Vector3 Min, Max; // (the mesh's bounds)
        public string Name = "";
    }

    /// <summary>
    /// A finished grid, sparse: cell (0,0,0)'s low corner, the cell, the counts in cells and in bricks of <see cref="Brick"/>, and each
    /// brick that holds light in an atlas of <see cref="Stored"/>-cell blocks (<see cref="AX"/> x <see cref="AY"/> x <see cref="AZ"/>),
    /// light as RGB9E5 and its direction (snorm xyz, w unused), x fastest. <see cref="Index"/>: a brick's place in the atlas + 1, 0 none.
    /// </summary>
    public sealed class Grid
    {
        public Vector3 Origin;
        public float Cell;
        public int NX, NY, NZ, BX, BY, BZ, AX, AY, AZ, Kept;
        public uint[] Index = [];
        public uint[] Light = [];
        public sbyte[] Dir = [];
        public int Lamps;
        public long Rays;
        public double Ms;
        public long Bytes => (long)Light.Length * 8 + Index.Length * 4;
    }

    /// <summary>The design body's lamps and occluders now. Null: it has no steady design lamp.</summary>
    public static Input? Gather(Construct c)
    {
        var lamps = new List<Lamp>();
        var tris = new List<float>(1 << 16);
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        c.EnsureDoors();
        for (var i = 0; i < c.PartCount; i++)
        {
            ref var p = ref c.Parts[i];
            var d = p.D;
            if (!DesignParts.IsDesign(d) || p.Broken)
                continue;
            var door = d.Door != null || c.DoorOfListed(i) >= 0;
            if (c.MoveSeg(p.Seg) != 0 || door && c.MovingDoorOf(i) >= 0)
                continue; // (on a moving segment, or a door moving now: it settles and the ship is baked again)
            c.RestPose(p.Seg, out var sq, out var st);
            var q = sq * Rot24.Quat(p.Rot);
            var t = st + Vector3.Transform(p.Pos, sq);
            if (!door && d.Lamps.Length > 0 && d.LampLines.Length == d.Lamps.Length)
                for (var l = 0; l < d.Lamps.Length; l++)
                {
                    var (at, colour) = d.Lamps[l];
                    var (half, face) = d.LampLines[l];
                    lamps.Add(new Lamp(t + Vector3.Transform(at, q), Vector3.Transform(half, q), Vector3.Normalize(Vector3.Transform(face, q)), colour));
                }
            if (DesignParts.LookOf(d) is not { Vertices: > 0 } look)
                continue;
            for (var v = 0; v + 2 < look.Vertices; v += 3)
            {
                var col = look.Colour[v];
                if (col >> 24 == DesignParts.GlowAlpha || look.GlassVertices > 0 && DesignParts.IsGlass(col))
                    continue; // (a lamp's own face and the windows let light through)
                for (var k = 0; k < 3; k++)
                {
                    var w = t + Vector3.Transform(new Vector3(look.Pos[(v + k) * 3], look.Pos[(v + k) * 3 + 1], look.Pos[(v + k) * 3 + 2]), q);
                    tris.Add(w.X);
                    tris.Add(w.Y);
                    tris.Add(w.Z);
                    (lo, hi) = (Vector3.Min(lo, w), Vector3.Max(hi, w));
                }
            }
        }
        if (lamps.Count == 0 || tris.Count == 0)
            return null;
        return new Input { Tris = [.. tris], TriCount = tris.Count / 9, Lamps = [.. lamps], Min = lo, Max = hi, Name = DesignParts.ShownName(c.Parts[0].D) ?? $"body {c.Id}" };
    }

    /// <summary>Bakes <paramref name="input"/> on the thread pool.</summary>
    public static Task<Grid?> Start(Input input)
    {
        Interlocked.Increment(ref Running);
        return Task.Run(() =>
        {
            try
            {
                return Bake(input);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[shiplight] \"{input.Name}\": the bake failed: {ex.Message}");
                return null;
            }
            finally
            {
                Interlocked.Decrement(ref Running);
                Interlocked.Increment(ref Finished);
            }
        });
    }

    /// <summary>Bakes running now, and finished since the start (a window shot waits for them: "wait bake").</summary>
    public static int Running, Finished;

    public static Grid? Bake(Input input)
    {
        var sw = Stopwatch.StartNew();
        // The grid: the lamps' reach, within the mesh.
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var l in input.Lamps)
        {
            var a = Vector3.Abs(l.Half);
            (lo, hi) = (Vector3.Min(lo, l.At - a - new Vector3(Range)), Vector3.Max(hi, l.At + a + new Vector3(Range)));
        }
        lo = Vector3.Max(lo, input.Min - new Vector3(Cell));
        hi = Vector3.Min(hi, input.Max + new Vector3(Cell));
        var size = hi - lo;
        if (size.X <= 0 || size.Y <= 0 || size.Z <= 0)
            return null;
        var cell = Cell;
        while ((long)Math.Ceiling(size.X / cell / Brick) * (long)Math.Ceiling(size.Y / cell / Brick) * (long)Math.Ceiling(size.Z / cell / Brick) > MaxBricks)
            cell *= 1.05f;
        int nx = (int)MathF.Ceiling(size.X / cell), ny = (int)MathF.Ceiling(size.Y / cell), nz = (int)MathF.Ceiling(size.Z / cell);
        var bvh = new Bvh(input.Tris, input.TriCount);
        var acc = new Accum(nx, ny, nz);
        long rays = 0;
        var vox = new Voxels(input.Tris, input.TriCount, lo, cell * 2f, (nx + 1) / 2, (ny + 1) / 2, (nz + 1) / 2);
        for (var li = 0; li < input.Lamps.Length; li++)
        {
            var stamp = vox.Flood(input.Lamps[li], li + 1);
            rays += LightOne(input.Lamps[li], bvh, vox, stamp, lo, cell, nx, ny, nz, acc);
        }
        var grid = acc.Pack();
        (grid.Origin, grid.Cell, grid.Lamps, grid.Rays) = (lo, cell, input.Lamps.Length, rays);
        grid.Ms = sw.Elapsed.TotalMilliseconds;
        if (cell > Cell * 1.01f)
            Console.WriteLine($"[shiplight] \"{input.Name}\": its lamps reach {size.X:0}x{size.Y:0}x{size.Z:0} m, past {MaxBricks:N0} bricks of {Cell * 100:0} cm cells: cells of {cell * 100:0.#} cm");
        Console.WriteLine($"[shiplight] \"{input.Name}\": {input.Lamps.Length} lamps baked into {grid.Kept:N0} of {grid.BX * grid.BY * grid.BZ:N0} bricks of {Brick}^3 cells of {cell * 100:0.#} cm ({grid.Bytes / 1048576.0:0.0} MB; {nx}x{ny}x{nz} cells dense would be {(long)nx * ny * nz * 8 / 1048576.0:0} MB), {input.TriCount:N0} triangles, {rays:N0} rays, {grid.Ms:0} ms");
        return grid;
    }

    /// <summary>A brick's side in cells (the GPU's copy holds one more each way, its high neighbours' first cells, so its filtering never reads past it).</summary>
    public const int Brick = 8, Stored = Brick + 1;

    /// <summary>The most bricks a ship's grid spans before its cell grows (only the ones that hold light are kept).</summary>
    public const long MaxBricks = 4_000_000;

    /// <summary>The light reaching each cell as it is summed, in bricks made on first use (most of a ship's grid gets none: 15% on the Zero Day).</summary>
    private sealed class Accum(int nx, int ny, int nz)
    {
        private readonly int _bx = (nx + Brick - 1) / Brick, _by = (ny + Brick - 1) / Brick, _bz = (nz + Brick - 1) / Brick;
        private readonly float[]?[] _b = new float[]?[(long)((nx + Brick - 1) / Brick) * ((ny + Brick - 1) / Brick) * ((nz + Brick - 1) / Brick)];
        private const int Per = Brick * Brick * Brick;

        public void Add(int x, int y, int z, Vector3 col, Vector3 dir)
        {
            var bi = ((z / Brick) * _by + y / Brick) * _bx + x / Brick;
            var a = _b[bi] ?? Make(bi);
            var o = (((z % Brick) * Brick + y % Brick) * Brick + x % Brick) * 6;
            var lum = col.X + col.Y + col.Z;
            a[o] += col.X;
            a[o + 1] += col.Y;
            a[o + 2] += col.Z;
            a[o + 3] += dir.X * lum;
            a[o + 4] += dir.Y * lum;
            a[o + 5] += dir.Z * lum;
        }

        private float[] Make(int bi)
        {
            Interlocked.CompareExchange(ref _b[bi], new float[Per * 6], null);
            return _b[bi]!;
        }

        /// <summary>Cell (x, y, z)'s six sums, or null where its brick has none (or it is past the grid: the nearest inside).</summary>
        private (float[]? A, int O) At(int x, int y, int z)
        {
            (x, y, z) = (Math.Min(x, nx - 1), Math.Min(y, ny - 1), Math.Min(z, nz - 1));
            var a = _b[((z / Brick) * _by + y / Brick) * _bx + x / Brick];
            return (a, (((z % Brick) * Brick + y % Brick) * Brick + x % Brick) * 6);
        }

        /// <summary>The kept bricks (any cell lit in its stored footprint) into the atlas, and the index of where each went.</summary>
        public Grid Pack()
        {
            var keep = new List<int>();
            for (var bz = 0; bz < _bz; bz++)
                for (var by = 0; by < _by; by++)
                    for (var bx = 0; bx < _bx; bx++)
                    {
                        var lit = false;
                        for (var o = 0; o < 8 && !lit; o++)
                        {
                            int ix = bx + (o & 1), iy = by + ((o >> 1) & 1), iz = bz + (o >> 2);
                            lit = ix < _bx && iy < _by && iz < _bz && _b[(iz * _by + iy) * _bx + ix] != null; // (its own, or a high neighbour its last cells filter into)
                        }
                        if (lit)
                            keep.Add((bz * _by + by) * _bx + bx);
                    }
            var side = Math.Max(1, (int)Math.Ceiling(Math.Cbrt(keep.Count)));
            int ax = side, ay = side, az = Math.Max(1, (keep.Count + side * side - 1) / (side * side));
            int tx = ax * Stored, ty = ay * Stored, tz = az * Stored;
            var g = new Grid
            {
                NX = nx, NY = ny, NZ = nz, BX = _bx, BY = _by, BZ = _bz, AX = ax, AY = ay, AZ = az, Kept = keep.Count,
                Index = new uint[_bx * _by * _bz], Light = new uint[(long)tx * ty * tz], Dir = new sbyte[(long)tx * ty * tz * 4],
            };
            Parallel.For(0, keep.Count, k =>
            {
                var bi = keep[k];
                g.Index[bi] = (uint)k + 1;
                int bx = bi % _bx, by = bi / _bx % _by, bz = bi / (_bx * _by);
                int sx = k % ax * Stored, sy = k / ax % ay * Stored, sz = k / (ax * ay) * Stored;
                for (var z = 0; z < Stored; z++)
                    for (var y = 0; y < Stored; y++)
                        for (var x = 0; x < Stored; x++)
                        {
                            var (a, o) = At(bx * Brick + x, by * Brick + y, bz * Brick + z);
                            if (a == null)
                                continue;
                            var t = ((long)(sz + z) * ty + sy + y) * tx + sx + x;
                            g.Light[t] = Rgb9e5(a[o], a[o + 1], a[o + 2]);
                            var lum = a[o] + a[o + 1] + a[o + 2];
                            if (lum <= 1e-6f)
                                continue;
                            g.Dir[t * 4] = Snorm(a[o + 3] / lum); // (the light's average direction; its length: how one-sided)
                            g.Dir[t * 4 + 1] = Snorm(a[o + 4] / lum);
                            g.Dir[t * 4 + 2] = Snorm(a[o + 5] / lum);
                        }
            });
            return g;
        }
    }

    private static sbyte Snorm(float v) => (sbyte)Math.Clamp(MathF.Round(v * 127f), -127f, 127f);

    /// <summary>One lamp into the grid: every cell in its reach, by z slices on the pool. Returns the rays cast.</summary>
    private static long LightOne(Lamp lamp, Bvh bvh, Voxels vox, int stamp, Vector3 origin, float cell, int nx, int ny, int nz, Accum acc)
    {
        var a = Vector3.Abs(lamp.Half) + new Vector3(Range);
        int x0 = Math.Max(0, (int)((lamp.At.X - a.X - origin.X) / cell)), x1 = Math.Min(nx - 1, (int)((lamp.At.X + a.X - origin.X) / cell));
        int y0 = Math.Max(0, (int)((lamp.At.Y - a.Y - origin.Y) / cell)), y1 = Math.Min(ny - 1, (int)((lamp.At.Y + a.Y - origin.Y) / cell));
        int z0 = Math.Max(0, (int)((lamp.At.Z - a.Z - origin.Z) / cell)), z1 = Math.Min(nz - 1, (int)((lamp.At.Z + a.Z - origin.Z) / cell));
        if (x0 > x1 || y0 > y1 || z0 > z1)
            return 0;
        x0 &= ~1; y0 &= ~1; z0 &= ~1; // (the coarse lattice on even cells)
        // Pass 1: visibility at every other cell (a byte, 255 seen whole, 0 hidden, 1 out of reach: no ray).
        int cx = (x1 - x0) / 2 + 2, cy = (y1 - y0) / 2 + 2, cz = (z1 - z0) / 2 + 2;
        var coarse = new byte[cx * cy * cz];
        long rays = 0;
        Parallel.For(0, cz, () => 0L, (k, _, local) =>
        {
            var z = z0 + k * 2;
            for (var j = 0; j < cy; j++)
                for (var i = 0; i < cx; i++)
                {
                    var p = origin + new Vector3((x0 + i * 2 + 0.5f) * cell, (y0 + j * 2 + 0.5f) * cell, (z + 0.5f) * cell);
                    if (!vox.Reached((x0 >> 1) + i, (y0 >> 1) + j, z >> 1, stamp))
                        continue; // (0: hidden, no ray: no way to it that a wall doesn't close)
                    coarse[(k * cy + j) * cx + i] = Reaches(lamp, p, 0.6f) ? (byte)MathF.Round(Visible(lamp, p, bvh, ref local) * 254f) : (byte)255;
                }
            return local;
        }, l => Interlocked.Add(ref rays, l));
        // Pass 2: each cell's light; its visibility from the coarse corners round it where they agree, else traced.
        Parallel.For(z0, z1 + 1, () => 0L, (z, _, local) =>
        {
            var kz = (z - z0) >> 1;
            var fz = (z - z0) & 1;
            for (var y = y0; y <= y1; y++)
            {
                var ky = (y - y0) >> 1;
                var fy = (y - y0) & 1;
                for (var x = x0; x <= x1; x++)
                {
                    if (!vox.Reached(x >> 1, y >> 1, z >> 1, stamp))
                        continue;
                    var p = origin + new Vector3((x + 0.5f) * cell, (y + 0.5f) * cell, (z + 0.5f) * cell);
                    if (!Light(lamp, p, out var col, out var dir))
                        continue;
                    var kx = (x - x0) >> 1;
                    var fx = (x - x0) & 1;
                    float vis;
                    var c0 = coarse[(kz * cy + ky) * cx + kx];
                    if ((fx | fy | fz) == 0 && c0 != 255)
                        vis = c0 / 254f;
                    else
                    {
                        // (the 8 coarse corners round it: within an eighth of each other (seen whole, hidden, or a soft shadow's smooth
                        // middle), it is their blend; a hard edge between them, or a corner out of reach, its own rays)
                        float lo8 = 255f, hi8 = 0f, sum = 0f;
                        for (var o = 0; o < 8; o++)
                        {
                            int ix = Math.Min(kx + (o & 1) * fx, cx - 1), iy = Math.Min(ky + ((o >> 1) & 1) * fy, cy - 1), iz = Math.Min(kz + (o >> 2) * fz, cz - 1);
                            float cv = coarse[(iz * cy + iy) * cx + ix];
                            (lo8, hi8, sum) = (MathF.Min(lo8, cv), MathF.Max(hi8, cv), sum + cv);
                        }
                        // (a fine cell is a corner, an edge's or a face's middle or the cube's centre of the coarse lattice: with fx, fy or fz 0
                        // the loop reads a corner twice over, so the sum is the mean of the corners it lies between)
                        vis = hi8 < 255f && hi8 - lo8 <= 32f ? sum / (8f * 254f) : Visible(lamp, p, bvh, ref local);
                    }
                    if (vis <= 0f)
                        continue;
                    acc.Add(x, y, z, col * vis, dir);
                }
            }
            return local;
        }, l => Interlocked.Add(ref rays, l));
        return rays;
    }

    /// <summary>Is <paramref name="p"/> within the lamp's range (plus <paramref name="more"/>), by its nearest point?</summary>
    private static bool Reaches(Lamp lamp, Vector3 p, float more)
    {
        var hh = lamp.Half.LengthSquared();
        var c = hh > 1e-6f ? lamp.At + lamp.Half * Math.Clamp(Vector3.Dot(p - lamp.At, lamp.Half) / hh, -1f, 1f) : lamp.At;
        return Vector3.DistanceSquared(c, p) < (Range + more) * (Range + more);
    }

    /// <summary>The lamp's unshadowed light at <paramref name="p"/> before the surface's facing (the shader's DynLight strip, its face term
    /// apart), and the unit direction to its nearest point. False where it gives none.</summary>
    private static bool Light(Lamp lamp, Vector3 p, out Vector3 col, out Vector3 dir)
    {
        var c = lamp.At;
        var hh = lamp.Half.LengthSquared();
        var run = 1f;
        if (hh > 1e-6f)
        {
            var hl = MathF.Sqrt(hh);
            var ax = lamp.Half / hl;
            var t = Vector3.Dot(p - c, ax);
            var dp = MathF.Max((p - c - ax * t).Length(), 0.1f);
            run = MathF.Max((MathF.Atan((hl - t) / dp) + MathF.Atan((hl + t) / dp)) / (2f * MathF.Atan(StripPiece / dp)), 1f);
            c += ax * Math.Clamp(t, -hl, hl);
        }
        var l = c - p;
        var d = l.Length();
        var q = Math.Clamp(d / Range, 0f, 1f);
        var f = (1f - q * q) * (1f - q * q);
        if (f <= 0f)
        {
            (col, dir) = (default, default);
            return false;
        }
        dir = l / MathF.Max(d, 1e-3f);
        var strip = 2f * (StripFill + (1f - StripFill) * MathF.Max(Vector3.Dot(-dir, lamp.Face), 0f));
        col = lamp.Colour * (f * run * strip);
        return col.X + col.Y + col.Z > 1e-5f;
    }

    /// <summary>
    /// How much of the lamp's line <paramref name="p"/> sees, 0 to 1: the line cut into pieces (about 40 cm, at most 16), one ray to a
    /// point at the middle of each (the same for every cell: no speckle), each weighed by the angle it fills from <paramref name="p"/> (what it gives of the line's light).
    /// </summary>
    private static float Visible(Lamp lamp, Vector3 p, Bvh bvh, ref long rays)
    {
        var face = lamp.Face * 0.03f; // (off the strip's own face: its housing is no shadow on what it lights)
        var hh = lamp.Half.LengthSquared();
        if (hh <= 1e-6f)
        {
            rays++;
            return bvh.Blocked(p, lamp.At + face) ? 0f : 1f;
        }
        var hl = MathF.Sqrt(hh);
        var ax = lamp.Half / hl;
        var t = Vector3.Dot(p - lamp.At, ax);
        var dp = MathF.Max((p - lamp.At - ax * t).Length(), 0.05f);
        var k = Math.Clamp((int)MathF.Ceiling(2f * hl / 0.4f), 2, 16);
        // Each piece's weight first (the angle it fills), then its rays in an order spread along the line (every fourth piece first):
        // once the first four agree, seen or hidden, the rest are taken to as well (open air and the far side of a wall: most cells).
        Span<float> w = stackalloc float[16];
        var a0 = MathF.Atan((-hl - t) / dp);
        float all = 0f;
        for (var s = 0; s < k; s++)
        {
            var a1 = MathF.Atan((-hl + 2f * hl * (s + 1) / k - t) / dp);
            w[s] = MathF.Max(a1 - a0, 0f);
            all += w[s];
            a0 = a1;
        }
        if (all <= 0f)
            return 0f;
        var seen = 0f;
        int cast = 0, hits = 0;
        for (var pass = 0; pass < 4; pass++)
            for (var s = pass; s < k; s += 4)
            {
                if (w[s] <= 1e-4f)
                    continue;
                if (cast >= 4 && (hits == 0 || hits == cast))
                    return hits == 0 ? 1f : 0f;
                float u0 = -hl + 2f * hl * s / k, u1 = -hl + 2f * hl * (s + 1) / k;
                var u = (u0 + u1) * 0.5f; // (each piece's middle, the same for every cell: a jitter a cell made speckle where pieces were part hidden)
                rays++;
                cast++;
                if (bvh.Blocked(p, lamp.At + ax * u + face))
                    hits++;
                else
                    seen += w[s];
            }
        return seen / all;
    }

    /// <summary>RGB9E5 (GL_UNSIGNED_INT_5_9_9_9_REV): a shared exponent, 9 bits a channel.</summary>
    public static uint Rgb9e5(float r, float g, float b)
    {
        const float Max = 65408f;
        r = Math.Clamp(r, 0f, Max);
        g = Math.Clamp(g, 0f, Max);
        b = Math.Clamp(b, 0f, Max);
        var m = MathF.Max(r, MathF.Max(g, b));
        if (m < 1e-7f)
            return 0;
        var e = Math.Max(-16, (int)MathF.Floor(MathF.Log2(m))) + 1 + 15;
        var scale = MathF.Pow(2f, e - 15 - 9);
        if ((int)MathF.Round(m / scale) == 512)
        {
            e++;
            scale *= 2f;
        }
        uint R = (uint)MathF.Round(r / scale), G = (uint)MathF.Round(g / scale), B = (uint)MathF.Round(b / scale);
        return Math.Min(R, 511u) | Math.Min(G, 511u) << 9 | Math.Min(B, 511u) << 18 | (uint)e << 27;
    }

    /// <summary>
    /// The mesh as voxels of two cells (which hold a surface), and for each lamp the voxels its light can get to without crossing one: a
    /// flood from its line through the empty voxels in its range, taking the surface voxels it touches. Cells in a voxel it never reaches
    /// (the far side of a wall, the next deck, the outside of the hull) get no ray: on a ship most cells in a lamp's range are those.
    /// </summary>
    private sealed class Voxels
    {
        private readonly bool[] _solid;
        private readonly int[] _reach; // (the last lamp that reached each voxel, + 1)
        private readonly int _nx, _ny, _nz;
        private readonly Vector3 _origin;
        private readonly float _v;
        private int[] _queue = new int[4096];

        public Voxels(float[] tris, int count, Vector3 origin, float v, int nx, int ny, int nz)
        {
            (_origin, _v, _nx, _ny, _nz) = (origin, v, nx, ny, nz);
            _solid = new bool[nx * ny * nz];
            _reach = new int[nx * ny * nz];
            var half = new Vector3(v * 0.5f);
            for (var t = 0; t < count; t++)
            {
                var a = new Vector3(tris[t * 9], tris[t * 9 + 1], tris[t * 9 + 2]);
                var b = new Vector3(tris[t * 9 + 3], tris[t * 9 + 4], tris[t * 9 + 5]);
                var c = new Vector3(tris[t * 9 + 6], tris[t * 9 + 7], tris[t * 9 + 8]);
                var nrm = Vector3.Cross(b - a, c - a);
                var len = nrm.Length();
                if (len < 1e-10f)
                    continue;
                nrm /= len;
                var r = half.X * (MathF.Abs(nrm.X) + MathF.Abs(nrm.Y) + MathF.Abs(nrm.Z)); // (a voxel's reach across the triangle's plane)
                var lo = (Vector3.Min(a, Vector3.Min(b, c)) - origin) / v;
                var hi = (Vector3.Max(a, Vector3.Max(b, c)) - origin) / v;
                int x0 = Math.Max(0, (int)lo.X), y0 = Math.Max(0, (int)lo.Y), z0 = Math.Max(0, (int)lo.Z);
                int x1 = Math.Min(nx - 1, (int)hi.X), y1 = Math.Min(ny - 1, (int)hi.Y), z1 = Math.Min(nz - 1, (int)hi.Z);
                for (var z = z0; z <= z1; z++)
                    for (var y = y0; y <= y1; y++)
                        for (var x = x0; x <= x1; x++)
                        {
                            var centre = origin + new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) * v;
                            if (MathF.Abs(Vector3.Dot(centre - a, nrm)) <= r)
                                _solid[(z * ny + y) * nx + x] = true;
                        }
            }
        }

        public bool Reached(int x, int y, int z, int stamp) => (uint)x < (uint)_nx && (uint)y < (uint)_ny && (uint)z < (uint)_nz && _reach[(z * _ny + y) * _nx + x] == stamp;

        /// <summary>Floods from <paramref name="lamp"/>'s line, marking what it reaches with <paramref name="stamp"/>; returns the stamp.</summary>
        public int Flood(Lamp lamp, int stamp)
        {
            int head = 0, tail = 0;
            var far = Range + _v * 1.8f;
            var len = lamp.Half.Length() * 2f;
            var steps = Math.Max(1, (int)MathF.Ceiling(len / (_v * 0.5f)));
            for (var s = 0; s <= steps; s++)
            {
                var p = lamp.At + lamp.Half * (2f * s / steps - 1f) + lamp.Face * 0.05f;
                var q = (p - _origin) / _v;
                Visit((int)MathF.Floor(q.X), (int)MathF.Floor(q.Y), (int)MathF.Floor(q.Z), true);
            }
            while (head < tail)
            {
                var i = _queue[head++];
                int x = i % _nx, y = i / _nx % _ny, z = i / (_nx * _ny);
                Visit(x + 1, y, z, false);
                Visit(x - 1, y, z, false);
                Visit(x, y + 1, z, false);
                Visit(x, y - 1, z, false);
                Visit(x, y, z + 1, false);
                Visit(x, y, z - 1, false);
            }
            return stamp;

            void Visit(int x, int y, int z, bool seed)
            {
                if ((uint)x >= (uint)_nx || (uint)y >= (uint)_ny || (uint)z >= (uint)_nz)
                    return;
                var i = (z * _ny + y) * _nx + x;
                if (_reach[i] == stamp)
                    return;
                if (!seed && !Reaches(lamp, _origin + new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) * _v, far - Range))
                    return;
                _reach[i] = stamp;
                if (_solid[i] && !seed)
                    return; // (a surface: lit on the side it was come to from, not gone through)
                if (tail == _queue.Length)
                    Array.Resize(ref _queue, _queue.Length * 2);
                _queue[tail++] = i;
            }
        }
    }

    /// <summary>A bounding volume tree over triangles, for "does anything stand between these two points".</summary>
    private sealed class Bvh
    {
        private readonly float[] _t; // (the triangles, reordered: 9 floats each)
        private readonly float[] _box; // (each node's min and max: 6 floats)
        private readonly int[] _a, _n; // (a leaf: its first triangle and count; an inner node: its right child, count 0, the left child next)
        private int _nodes;

        public Bvh(float[] tris, int count)
        {
            var idx = new int[count];
            var cen = new Vector3[count];
            for (var i = 0; i < count; i++)
            {
                idx[i] = i;
                cen[i] = new Vector3(tris[i * 9] + tris[i * 9 + 3] + tris[i * 9 + 6], tris[i * 9 + 1] + tris[i * 9 + 4] + tris[i * 9 + 7], tris[i * 9 + 2] + tris[i * 9 + 5] + tris[i * 9 + 8]) / 3f;
            }
            var max = Math.Max(1, count * 2);
            _box = new float[max * 6];
            _a = new int[max];
            _n = new int[max];
            Build(tris, idx, cen, 0, count);
            _t = new float[count * 9];
            for (var i = 0; i < count; i++)
                Array.Copy(tris, idx[i] * 9, _t, i * 9, 9);
        }

        private int Build(float[] tris, int[] idx, Vector3[] cen, int start, int count)
        {
            var node = _nodes++;
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue), clo = new(float.MaxValue), chi = new(float.MinValue);
            for (var i = start; i < start + count; i++)
            {
                var t = idx[i] * 9;
                for (var k = 0; k < 9; k += 3)
                {
                    var v = new Vector3(tris[t + k], tris[t + k + 1], tris[t + k + 2]);
                    (lo, hi) = (Vector3.Min(lo, v), Vector3.Max(hi, v));
                }
                (clo, chi) = (Vector3.Min(clo, cen[idx[i]]), Vector3.Max(chi, cen[idx[i]]));
            }
            (_box[node * 6], _box[node * 6 + 1], _box[node * 6 + 2], _box[node * 6 + 3], _box[node * 6 + 4], _box[node * 6 + 5]) = (lo.X, lo.Y, lo.Z, hi.X, hi.Y, hi.Z);
            var ext = chi - clo;
            if (count <= 4 || MathF.Max(ext.X, MathF.Max(ext.Y, ext.Z)) < 1e-5f)
            {
                (_a[node], _n[node]) = (start, count);
                return node;
            }
            // The split by the surface area heuristic over 12 bins of the centroids on each axis (a ray's work goes by a box's area).
            const int Bins = 12;
            Span<float> bmin = stackalloc float[Bins * 3], bmax = stackalloc float[Bins * 3];
            Span<int> bcount = stackalloc int[Bins];
            Span<float> rightArea = stackalloc float[Bins];
            Span<int> rightCount = stackalloc int[Bins];
            float best = float.MaxValue;
            int bestAxis = -1, bestBin = 0;
            for (var axis = 0; axis < 3; axis++)
            {
                float c0 = axis == 0 ? clo.X : axis == 1 ? clo.Y : clo.Z, span = axis == 0 ? ext.X : axis == 1 ? ext.Y : ext.Z;
                if (span < 1e-6f)
                    continue;
                bmin.Fill(float.MaxValue);
                bmax.Fill(float.MinValue);
                bcount.Clear();
                for (var i = start; i < start + count; i++)
                {
                    var c = cen[idx[i]];
                    var bi = Math.Min(Bins - 1, (int)(((axis == 0 ? c.X : axis == 1 ? c.Y : c.Z) - c0) / span * Bins));
                    bcount[bi]++;
                    var t = idx[i] * 9;
                    for (var k = 0; k < 9; k += 3)
                        for (var q = 0; q < 3; q++)
                        {
                            bmin[bi * 3 + q] = MathF.Min(bmin[bi * 3 + q], tris[t + k + q]);
                            bmax[bi * 3 + q] = MathF.Max(bmax[bi * 3 + q], tris[t + k + q]);
                        }
                }
                // (from the right: the area and count of bins b.. Bins-1)
                Vector3 rlo = new(float.MaxValue), rhi = new(float.MinValue);
                var rc = 0;
                for (var bi = Bins - 1; bi > 0; bi--)
                {
                    if (bcount[bi] > 0)
                        (rlo, rhi) = (Vector3.Min(rlo, new Vector3(bmin[bi * 3], bmin[bi * 3 + 1], bmin[bi * 3 + 2])), Vector3.Max(rhi, new Vector3(bmax[bi * 3], bmax[bi * 3 + 1], bmax[bi * 3 + 2])));
                    rc += bcount[bi];
                    (rightArea[bi], rightCount[bi]) = (rc > 0 ? Area(rlo, rhi) : 0f, rc);
                }
                Vector3 llo = new(float.MaxValue), lhi = new(float.MinValue);
                var lc = 0;
                for (var bi = 0; bi < Bins - 1; bi++)
                {
                    if (bcount[bi] > 0)
                        (llo, lhi) = (Vector3.Min(llo, new Vector3(bmin[bi * 3], bmin[bi * 3 + 1], bmin[bi * 3 + 2])), Vector3.Max(lhi, new Vector3(bmax[bi * 3], bmax[bi * 3 + 1], bmax[bi * 3 + 2])));
                    lc += bcount[bi];
                    if (lc == 0 || rightCount[bi + 1] == 0)
                        continue;
                    var cost = Area(llo, lhi) * lc + rightArea[bi + 1] * rightCount[bi + 1];
                    if (cost < best)
                        (best, bestAxis, bestBin) = (cost, axis, bi);
                }
            }
            if (bestAxis < 0 || count <= 8 && best >= Area(lo, hi) * count)
            {
                (_a[node], _n[node]) = (start, count);
                return node;
            }
            float s0 = bestAxis == 0 ? clo.X : bestAxis == 1 ? clo.Y : clo.Z, sspan = bestAxis == 0 ? ext.X : bestAxis == 1 ? ext.Y : ext.Z;
            int i0 = start, i1 = start + count - 1;
            while (i0 <= i1)
            {
                var c = cen[idx[i0]];
                if (Math.Min(Bins - 1, (int)(((bestAxis == 0 ? c.X : bestAxis == 1 ? c.Y : c.Z) - s0) / sspan * Bins)) <= bestBin)
                    i0++;
                else
                {
                    (idx[i0], idx[i1]) = (idx[i1], idx[i0]);
                    i1--;
                }
            }
            var left = i0 - start;
            if (left == 0 || left == count)
                left = count / 2; // (all on one side of the middle: split by order)
            Build(tris, idx, cen, start, left);
            _a[node] = Build(tris, idx, cen, start + left, count - left);
            _n[node] = 0;
            return node;
        }

        private static float Area(Vector3 lo, Vector3 hi)
        {
            var e = Vector3.Max(hi - lo, Vector3.Zero);
            return e.X * e.Y + e.Y * e.Z + e.Z * e.X;
        }

        [ThreadStatic] private static int[]? _stack;

        /// <summary>Does a triangle cross the segment from <paramref name="from"/> to <paramref name="to"/> (its last 2 cm left out: the lamp's own face)?</summary>
        public bool Blocked(Vector3 from, Vector3 to)
        {
            var d = to - from;
            var len = d.Length();
            if (len < 0.02f)
                return false;
            var tmax = 1f - 0.02f / len;
            var inv = new Vector3(1f / (MathF.Abs(d.X) < 1e-12f ? 1e-12f : d.X), 1f / (MathF.Abs(d.Y) < 1e-12f ? 1e-12f : d.Y), 1f / (MathF.Abs(d.Z) < 1e-12f ? 1e-12f : d.Z));
            var stack = _stack ??= new int[128];
            var sp = 0;
            stack[sp++] = 0;
            while (sp > 0)
            {
                var node = stack[--sp];
                var o = node * 6;
                float tx0 = (_box[o] - from.X) * inv.X, tx1 = (_box[o + 3] - from.X) * inv.X;
                float ty0 = (_box[o + 1] - from.Y) * inv.Y, ty1 = (_box[o + 4] - from.Y) * inv.Y;
                float tz0 = (_box[o + 2] - from.Z) * inv.Z, tz1 = (_box[o + 5] - from.Z) * inv.Z;
                var tn = MathF.Max(MathF.Max(MathF.Min(tx0, tx1), MathF.Min(ty0, ty1)), MathF.Max(MathF.Min(tz0, tz1), 0f));
                var tf = MathF.Min(MathF.Min(MathF.Max(tx0, tx1), MathF.Max(ty0, ty1)), MathF.Min(MathF.Max(tz0, tz1), tmax));
                if (tn > tf)
                    continue;
                if (_n[node] == 0)
                {
                    if (sp + 2 > stack.Length)
                        Array.Resize(ref _stack, stack.Length * 2);
                    stack = _stack!;
                    stack[sp++] = _a[node];
                    stack[sp++] = node + 1;
                    continue;
                }
                for (int i = _a[node], e = _a[node] + _n[node]; i < e; i++)
                    if (Hits(i * 9, from, d, tmax))
                        return true;
            }
            return false;
        }

        private bool Hits(int t, Vector3 o, Vector3 d, float tmax)
        {
            var v0 = new Vector3(_t[t], _t[t + 1], _t[t + 2]);
            var e1 = new Vector3(_t[t + 3], _t[t + 4], _t[t + 5]) - v0;
            var e2 = new Vector3(_t[t + 6], _t[t + 7], _t[t + 8]) - v0;
            var pv = Vector3.Cross(d, e2);
            var det = Vector3.Dot(e1, pv);
            if (MathF.Abs(det) < 1e-12f)
                return false;
            var id = 1f / det;
            var tv = o - v0;
            var u = Vector3.Dot(tv, pv) * id;
            if (u < 0f || u > 1f)
                return false;
            var qv = Vector3.Cross(tv, e1);
            var v = Vector3.Dot(d, qv) * id;
            if (v < 0f || u + v > 1f)
                return false;
            var s = Vector3.Dot(e2, qv) * id;
            return s > 1e-4f && s < tmax;
        }
    }
}
