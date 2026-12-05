using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// A ship design's sky light baked with its lamps (dark-first lighting L1, Sean 2026-12-02: option B, dark where unknown, a 3% floor):
/// each cell of the bake's grid holds how open the sky is from there, so the design mesh no longer asks the dark interiors' camera-centred
/// maps (RoomShade), whose eight directions gave the dark bubble, the hull X and black hull sides. The value is the share of a fixed set
/// of <see cref="SkyRays"/> rays over the whole sphere that leave the grid past the design's own mesh (through windows, open doors and
/// holes), doubled and capped at 1: a cell a hand off a surface has that surface over half its sphere, so twice its share is the share of
/// the half the surface faces (a flat hull side reads 1, as open ground does). It goes in the atlas's direction texel's w (snorm, 127 open);
/// the shader eases it as RoomShade eased its share (Lighting.Glsl <c>ShipSky</c>) and lights the sky's ambient by
/// <c>mix(Floor, 1, share)</c>. A brick with no light whose cells are all open is marked open in the index (<see cref="Open"/>) and
/// takes no atlas room; one all shut is left out (index 0: the floor, dark where unknown).
/// <para>
/// Not every cell is traced. The 20 cm voxels are flooded from the grid's edge twice: through air (the outside, <c>O</c>: windows and
/// shut doors stop it) and through air and glass (<c>R</c>: every place the sky can get to). A cell in a voxel neither in nor next to
/// <c>R</c> is shut (0, no ray); a cell of the outside more than a voxel from any surface is open (127, no ray); a cell of <c>R</c> more
/// than a voxel from any surface takes its voxel's one trace; every cell near a surface is traced. Only cells near surfaces are read by
/// the mesh (a cell and a half off it), so the far ones matter only to the first-person gun's sample at the eye.
/// </para>
/// </summary>
public static partial class ShipLightBake
{
    /// <summary>The rays a traced cell casts (a fixed spiral over the sphere: the same at every cell, so neighbours agree).</summary>
    public const int SkyRays = 48;

    /// <summary>A door's bake traces the sky again this far round the door's old and new places (m): past it a door changes a cell's share by less than a step.</summary>
    public const float SkyReach = 6f;

    /// <summary>The index of a brick with no light whose stored cells are all open sky (it has no atlas slot).</summary>
    public const uint Open = uint.MaxValue;

    /// <summary>An index's mark of a brick in the sky's own atlas (no light; the rest is its slot + 1).</summary>
    public const uint SkyBit = 0x80000000u;

    /// <summary>An atlas's bricks across, down and deep for <paramref name="count"/> bricks and <paramref name="more"/> (a door's bake may add some).</summary>
    private static (int X, int Y, int Z) AtlasSize(int count, int more)
    {
        var room = count + more;
        var side = Math.Max(1, (int)Math.Ceiling(Math.Cbrt(room)));
        return (side, side, Math.Max(1, (room + side * side - 1) / (side * side)));
    }

    /// <summary>How far past the mesh the grid reaches (m): the hull's outside is read a cell and a half off it, and filtered over two more.</summary>
    private const float SkyMargin = 0.4f;

    private static readonly Vector3[] SkyDirs = MakeSkyDirs(SkyRays);

    private static Vector3[] MakeSkyDirs(int n)
    {
        var d = new Vector3[n];
        var golden = MathF.PI * (3f - MathF.Sqrt(5f));
        for (var i = 0; i < n; i++)
        {
            var y = 1f - (i + 0.5f) * 2f / n;
            var r = MathF.Sqrt(MathF.Max(0f, 1f - y * y));
            var a = golden * i + 0.3f; // (turned off the axes a little: a grid-aligned hull side doesn't graze a ray)
            d[i] = new Vector3(MathF.Cos(a) * r, y, MathF.Sin(a) * r);
        }
        return d;
    }

    /// <summary>A traced cell's value (0..127): twice the share of rays from <paramref name="p"/> that leave past the mesh, capped at open.</summary>
    private static byte SkyAt(Vector3 p, Occluders occ, float len, ref long rays)
    {
        var free = 0;
        foreach (var d in SkyDirs)
            if (!occ.Blocked(p, p + d * len))
                free++;
        rays += SkyDirs.Length;
        // (eased as RoomShade eased its share, Karl 2026-12-02: a surface that sees most of the sky is outside, fully lit; under 0.35, a
        // room or a window's light on its floor, kept as it is. Here, not in the shader: a brick all eased open takes no atlas room.)
        var open = MathF.Min(2f * free / SkyDirs.Length, 1f);
        var t = Math.Clamp((open - 0.35f) / 0.35f, 0f, 1f);
        open += (1f - open) * t * t * (3f - 2f * t);
        return (byte)MathF.Round(open * 127f);
    }

    /// <summary>
    /// The sky's share at every cell (<see cref="Sky"/>), from the voxels' regions as the doors are now (<see cref="Voxels.Regions"/>),
    /// within cells <c>(x0..x1, y0..y1, z0..z1)</c> (the whole grid, or a door's reach), by z slices on the pool. Returns the rays.
    /// </summary>
    private static long SkyCellsIn(Ship ship, Occluders occ, int x0, int y0, int z0, int x1, int y1, int z1, bool again)
    {
        var g = ship.Grid;
        var vox = ship.Vox;
        var reg = vox.Regions();
        var sky = ship.Sky;
        var origin = g.Origin;
        var cell = g.Cell;
        var len = new Vector3(g.NX, g.NY, g.NZ).Length() * cell + 1f;
        // (the air of R more than a voxel from any surface: one trace a voxel, at its centre)
        int vx0 = x0 >> 1, vy0 = y0 >> 1, vz0 = z0 >> 1, vx1 = x1 >> 1, vy1 = y1 >> 1, vz1 = z1 >> 1;
        int wx = vx1 - vx0 + 1, wy = vy1 - vy0 + 1;
        var far = new byte[(long)wx * wy * (vz1 - vz0 + 1)];
        long rays = 0;
        Parallel.For(vz0, vz1 + 1, () => 0L, (vz, _, local) =>
        {
            for (var vy = vy0; vy <= vy1; vy++)
                for (var vx = vx0; vx <= vx1; vx++)
                {
                    var f = reg[vox.Index(vx, vy, vz)];
                    if ((f & (Voxels.InR | Voxels.NearSolid | Voxels.InO)) != Voxels.InR)
                        continue;
                    var p = vox.Centre(vx, vy, vz);
                    far[((long)(vz - vz0) * wy + vy - vy0) * wx + vx - vx0] = SkyAt(p, occ, len, ref local);
                }
            return local;
        }, l => Interlocked.Add(ref rays, l));
        Parallel.For(z0, z1 + 1, () => 0L, (z, _, local) =>
        {
            for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    var f = reg[vox.Index(x >> 1, y >> 1, z >> 1)];
                    byte v;
                    if ((f & Voxels.NearR) == 0)
                        v = 0; // (no way in for the sky: shut)
                    else if ((f & Voxels.NearSolid) == 0)
                        v = (f & Voxels.InO) != 0 ? (byte)127 : far[((long)((z >> 1) - vz0) * wy + (y >> 1) - vy0) * wx + (x >> 1) - vx0];
                    else
                        v = SkyAt(origin + new Vector3((x + 0.5f) * cell, (y + 0.5f) * cell, (z + 0.5f) * cell), occ, len, ref local);
                    if (again ? sky.Get(x, y, z) != v : v != 0)
                        sky.Set(x, y, z, v);
                }
            return local;
        }, l => Interlocked.Add(ref rays, l));
        sky.Compact();
        return rays;
    }

    /// <summary>The triangles of the still parts' windows, placed (the outside's flood stops at them; rays pass).</summary>
    private static float[] PlaceGlass(List<Piece> pieces, out int count)
    {
        count = 0;
        foreach (var pc in pieces)
            if (pc.Look.GlassVertices > 0)
                for (var v = 0; v + 2 < pc.Look.Vertices; v += 3)
                    if (IsGlassTri(pc.Look, v))
                        count++;
        var tris = new float[count * 9];
        var n = 0;
        foreach (var (look, q, t, _, _) in pieces)
        {
            if (look.GlassVertices == 0)
                continue;
            for (var v = 0; v + 2 < look.Vertices; v += 3)
            {
                if (!IsGlassTri(look, v))
                    continue;
                for (var j = 0; j < 3; j++)
                {
                    var w = t + Vector3.Transform(new Vector3(look.Pos[(v + j) * 3], look.Pos[(v + j) * 3 + 1], look.Pos[(v + j) * 3 + 2]), q);
                    (tris[n], tris[n + 1], tris[n + 2]) = (w.X, w.Y, w.Z);
                    n += 3;
                }
            }
        }
        return tris;
    }

    private static bool IsGlassTri(DesignParts.Look look, int v) => look.GlassVertices > 0 && DesignParts.IsGlass(look.Colour[v]);

    /// <summary>
    /// A door's bake's sky: the cells within <see cref="SkyReach"/> of the doors' old and new places (<paramref name="blo"/>..<paramref name="bhi"/>)
    /// traced again with the doors as they are now (the voxels hold them so). Returns the rays and widens the bricks to pack.
    /// </summary>
    private static long SkyLocal(Ship ship, Vector3 blo, Vector3 bhi, ref int bx0, ref int by0, ref int bz0, ref int bx1, ref int by1, ref int bz1, ref Vector3 rlo, ref Vector3 rhi)
    {
        if (blo.X > bhi.X)
            return 0;
        var g = ship.Grid;
        var lo = (blo - new Vector3(SkyReach) - g.Origin) / g.Cell;
        var hi = (bhi + new Vector3(SkyReach) - g.Origin) / g.Cell;
        int x0 = Math.Max(0, (int)MathF.Floor(lo.X)), y0 = Math.Max(0, (int)MathF.Floor(lo.Y)), z0 = Math.Max(0, (int)MathF.Floor(lo.Z));
        int x1 = Math.Min(g.NX - 1, (int)hi.X), y1 = Math.Min(g.NY - 1, (int)hi.Y), z1 = Math.Min(g.NZ - 1, (int)hi.Z);
        if (x0 > x1 || y0 > y1 || z0 > z1)
            return 0;
        ship.Vox.FloodSky();
        var rays = SkyCellsIn(ship, new Occluders(ship.Still, ship.Doors), x0, y0, z0, x1, y1, z1, true);
        (bx0, by0, bz0) = (Math.Min(bx0, x0 / Brick), Math.Min(by0, y0 / Brick), Math.Min(bz0, z0 / Brick));
        (bx1, by1, bz1) = (Math.Max(bx1, (x1 + 1) / Brick), Math.Max(by1, (y1 + 1) / Brick), Math.Max(bz1, (z1 + 1) / Brick));
        (rlo, rhi) = (Vector3.Min(rlo, new Vector3(x0, y0, z0)), Vector3.Max(rhi, new Vector3(x1 + 1, y1 + 1, z1 + 1)));
        return rays;
    }

    /// <summary>Cell (x, y, z)'s sky as the grid holds it (0..127; an open brick 127, none 0): a check compares a door's bake with a whole one.</summary>
    public static int CellSky(Grid g, int x, int y, int z)
    {
        var id = g.Index[((z / Brick) * g.BY + y / Brick) * g.BX + x / Brick];
        if (id == Open)
            return 127;
        if (id == 0)
            return 0;
        if ((id & SkyBit) != 0)
        {
            var k = (int)(id & ~SkyBit) - 1;
            int stx = g.SAX * Stored, sty = g.SAY * Stored;
            int qx = k % g.SAX * Stored + x % Brick, qy = k / g.SAX % g.SAY * Stored + y % Brick, qz = k / (g.SAX * g.SAY) * Stored + z % Brick;
            return g.SkyAtlas[((long)qz * sty + qy) * stx + qx];
        }
        var slot = (int)id - 1;
        int tx = g.AX * Stored, ty = g.AY * Stored;
        int sx = slot % g.AX * Stored + x % Brick, sy = slot / g.AX % g.AY * Stored + y % Brick, sz = slot / (g.AX * g.AY) * Stored + z % Brick;
        return g.Dir[(((long)sz * ty + sy) * tx + sx) * 4 + 3];
    }

    /// <summary>
    /// The sky's share at body rest-frame point <paramref name="p"/> (0..1 before the shader's easing; the first-person gun's sample at
    /// the eye: <see cref="ConstructRender.EyeSky"/>), trilinear over the cells as baked; false outside the grid.
    /// </summary>
    public static bool SampleSky(Ship ship, Vector3 p, out float share)
    {
        var g = ship.Grid;
        var c = (p - g.Origin) / g.Cell - new Vector3(0.5f);
        share = 1f;
        if (c.X < -0.5f || c.Y < -0.5f || c.Z < -0.5f || c.X > g.NX - 0.5f || c.Y > g.NY - 0.5f || c.Z > g.NZ - 0.5f)
            return false;
        int x = (int)MathF.Floor(c.X), y = (int)MathF.Floor(c.Y), z = (int)MathF.Floor(c.Z);
        float fx = c.X - x, fy = c.Y - y, fz = c.Z - z, sum = 0f;
        for (var o = 0; o < 8; o++)
        {
            var w = ((o & 1) != 0 ? fx : 1f - fx) * ((o & 2) != 0 ? fy : 1f - fy) * ((o & 4) != 0 ? fz : 1f - fz);
            sum += w * ship.Sky.Get(x + (o & 1), y + ((o >> 1) & 1), z + (o >> 2));
        }
        share = sum / 127f;
        return true;
    }

    /// <summary>
    /// The baked lamps' light at body rest-frame point <paramref name="p"/> (linear, before the frame's strength) and its way (towards
    /// the lamps, in the body's frame; length = how one-sided), trilinear over the cells: the first-person gun's lamps aboard a design,
    /// whose baked lamps are no live lamps (ConstructRender.EyeSky). False outside the grid.
    /// </summary>
    public static bool SampleLight(Ship ship, Vector3 p, out Vector3 rgb, out Vector3 dir)
    {
        var g = ship.Grid;
        var c = (p - g.Origin) / g.Cell - new Vector3(0.5f);
        (rgb, dir) = (Vector3.Zero, Vector3.Zero);
        if (c.X < -0.5f || c.Y < -0.5f || c.Z < -0.5f || c.X > g.NX - 0.5f || c.Y > g.NY - 0.5f || c.Z > g.NZ - 0.5f)
            return false;
        int x = (int)MathF.Floor(c.X), y = (int)MathF.Floor(c.Y), z = (int)MathF.Floor(c.Z);
        float fx = c.X - x, fy = c.Y - y, fz = c.Z - z;
        Span<sbyte> d = stackalloc sbyte[4];
        for (var o = 0; o < 8; o++)
        {
            var w = ((o & 1) != 0 ? fx : 1f - fx) * ((o & 2) != 0 ? fy : 1f - fy) * ((o & 4) != 0 ? fz : 1f - fz);
            if (!OldSafe(g, Math.Clamp(x + (o & 1), 0, g.NX - 1), Math.Clamp(y + ((o >> 1) & 1), 0, g.NY - 1), Math.Clamp(z + (o >> 2), 0, g.NZ - 1), out var l, d))
                continue;
            dir += w * new Vector3(d[0], d[1], d[2]) / 127f; // (a dark cell's too, as the GPU's filter takes it: its lit neighbours' way, Encode)
            if (l == 0)
                continue;
            var sc = MathF.Pow(2f, (int)(l >> 27) - 15 - 9);
            rgb += w * sc * new Vector3(l & 511, (l >> 9) & 511, (l >> 18) & 511);
        }
        return true;
    }

    // Old() for a reader on the main thread while a door's re-bake may be growing the atlas: a slot past the arrays it holds now is skipped.
    private static bool OldSafe(Grid g, int x, int y, int z, out uint light, Span<sbyte> dir)
    {
        (light, dir[0], dir[1], dir[2], dir[3]) = (0, 0, 0, 0, 0);
        var index = g.Index;
        var bi = ((z / Brick) * g.BY + y / Brick) * g.BX + x / Brick;
        if (bi >= index.Length)
            return false;
        var id = index[bi];
        if ((id & SkyBit) != 0 || id == 0)
            return false;
        var slot = (int)id - 1;
        int tx = g.AX * Stored, ty = g.AY * Stored;
        int sx = slot % g.AX * Stored + x % Brick, sy = slot / g.AX % g.AY * Stored + y % Brick, sz = slot / (g.AX * g.AY) * Stored + z % Brick;
        var t = ((long)sz * ty + sy) * tx + sx;
        var lights = g.Light;
        var dirs = g.Dir;
        if (t >= lights.Length || t * 4 + 3 >= dirs.Length)
            return false;
        light = lights[t];
        dirs.AsSpan((int)(t * 4), 4).CopyTo(dir);
        return true;
    }

    /// <summary>
    /// Every cell's sky value over a grid, in bricks of <see cref="Brick"/>: a brick all one value (shut 0 or open 127) holds no array.
    /// Reads past the grid take the nearest cell inside (as the atlas's stored copies do).
    /// </summary>
    internal sealed class SkyCells(int nx, int ny, int nz)
    {
        private readonly int _bx = (nx + Brick - 1) / Brick, _by = (ny + Brick - 1) / Brick, _bz = (nz + Brick - 1) / Brick;
        private readonly byte[]?[] _b = new byte[]?[(long)((nx + Brick - 1) / Brick) * ((ny + Brick - 1) / Brick) * ((nz + Brick - 1) / Brick)];
        private readonly byte[] _open = new byte[(long)((nx + Brick - 1) / Brick) * ((ny + Brick - 1) / Brick) * ((nz + Brick - 1) / Brick)];
        private readonly byte[] _touched = new byte[(long)((nx + Brick - 1) / Brick) * ((ny + Brick - 1) / Brick) * ((nz + Brick - 1) / Brick)];
        private const int Per = Brick * Brick * Brick;

        public long Arrays;

        public byte Get(int x, int y, int z)
        {
            (x, y, z) = (Math.Clamp(x, 0, nx - 1), Math.Clamp(y, 0, ny - 1), Math.Clamp(z, 0, nz - 1));
            var bi = ((z / Brick) * _by + y / Brick) * _bx + x / Brick;
            var a = _b[bi];
            return a != null ? a[((z % Brick) * Brick + y % Brick) * Brick + x % Brick] : _open[bi] != 0 ? (byte)127 : (byte)0;
        }

        public void Set(int x, int y, int z, byte v)
        {
            var bi = ((z / Brick) * _by + y / Brick) * _bx + x / Brick;
            var a = _b[bi];
            if (a == null)
            {
                var fresh = new byte[Per];
                if (_open[bi] != 0)
                    Array.Fill(fresh, (byte)127);
                Interlocked.CompareExchange(ref _b[bi], fresh, null);
                a = _b[bi]!;
            }
            a[((z % Brick) * Brick + y % Brick) * Brick + x % Brick] = v;
            _touched[bi] = 1;
        }

        /// <summary>Bricks all one value (within the grid) lose their arrays.</summary>
        public void Compact()
        {
            long arrays = 0;
            for (var bi = 0; bi < _b.Length; bi++)
            {
                var a = _b[bi];
                if (a == null)
                    continue;
                int bx = bi % _bx, by = bi / _bx % _by, bz = bi / (_bx * _by);
                int ex = Math.Min(Brick, nx - bx * Brick), ey = Math.Min(Brick, ny - by * Brick), ez = Math.Min(Brick, nz - bz * Brick);
                var first = a[0];
                var same = first is 0 or 127;
                for (var z = 0; z < ez && same; z++)
                    for (var y = 0; y < ey && same; y++)
                        for (var x = 0; x < ex && same; x++)
                            same = a[(z * Brick + y) * Brick + x] == first;
                if (same)
                {
                    // _open first: the gun's eye sample (main thread) may read this brick while a door's re-bake compacts it.
                    _open[bi] = first == 127 ? (byte)1 : (byte)0;
                    System.Threading.Volatile.Write(ref _b[bi], null);
                }
                else
                    arrays++;
            }
            Arrays = arrays;
        }

        /// <summary>Brick (bx, by, bz) and the high neighbours its stored copy reads: 0 all shut, 1 all open, 2 mixed.</summary>
        public int Footprint(int bx, int by, int bz)
        {
            var kind = -1;
            for (var o = 0; o < 8; o++)
            {
                int ix = bx + (o & 1), iy = by + ((o >> 1) & 1), iz = bz + (o >> 2);
                if (ix >= _bx || iy >= _by || iz >= _bz)
                    continue;
                var bi = (iz * _by + iy) * _bx + ix;
                var k = _b[bi] != null ? 2 : _open[bi];
                if (k == 2 || kind >= 0 && k != kind)
                    return 2;
                kind = k;
            }
            return Math.Max(kind, 0);
        }

        /// <summary>Was brick (bx, by, bz) set since <see cref="Untouch"/> (past the grid: no)?</summary>
        public bool Touched(int bx, int by, int bz) =>
            (uint)bx < (uint)_bx && (uint)by < (uint)_by && (uint)bz < (uint)_bz && _touched[(bz * _by + by) * _bx + bx] != 0;

        public void Untouch() => Array.Clear(_touched);
    }
}
