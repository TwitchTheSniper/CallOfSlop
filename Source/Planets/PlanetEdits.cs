using System.Numerics;
using System.Runtime.CompilerServices;

namespace CallOfSlop;

/// <summary>
/// Dug ground on a <see cref="Planetoid"/> (docs/planets/PLANETS.md "Digging"): the flat terrain's layered columns
/// (<see cref="TerrainEdits"/>, after Peytavie et al., "Arches", 2009) stood up along "up". The first change in a planetoid
/// cell (face, i, j) turns it into <see cref="Sub"/> x <see cref="Sub"/> <b>radial columns</b> about half a metre wide, each a
/// short list of solid spans in <b>altitude</b> (metres above <see cref="Planetoid.Radius"/>), read off the ground's
/// triangles along the column's middle. Untouched ground stays the planetoid's triangles and costs nothing.
/// <para>
/// A column's walls are planes through the centre: on an equiangular cube-sphere every grid line is a great circle, so a
/// column is a frustum between two altitudes and its neighbour's wall is the same plane. Along a face's seam the columns of
/// the two faces line up exactly (the grid points on a cube edge are the same on both faces), so a crater on a seam or on a
/// cube corner is one crater; a column off a face's edge is found through its direction (<see cref="Planetoid.Locate"/>).
/// </para>
/// <para>
/// An op is a ball in the world (<see cref="DigOp"/>, the flat map's own wire format): for every column whose middle line
/// passes through it, the interval of that line inside the ball (a crater's flattened along the column) is taken out or put
/// in. Column directions are worked out once per use and rounded to 2^-30, so every peer applies the same ops to the same
/// numbers (square roots only after that), and ends with the same ground.
/// </para>
/// Runtime state only: never baked, never in the map's fingerprint, cleared when a match restores the map.
/// </summary>
public sealed partial class PlanetEdits : IDigGround
{
    /// <summary>Planetoid cells per side of a drawing chunk.</summary>
    public const int ChunkCells = TerrainEdits.ChunkCells;

    private const float MinSpan = TerrainEdits.MinSpan;
    private const int MaxSpans = TerrainEdits.MaxSpans;
    private const int SlotShift = 6, SlotPage = 1 << SlotShift, SlotMask = SlotPage - 1;
    private const double DirQuantum = 1073741824.0; // 2^30

    private readonly Planetoid _p;
    private readonly int _n;
    private readonly double _r;

    /// <summary>Columns per cell side.</summary>
    public readonly int Sub;

    /// <summary>Columns along a face's side.</summary>
    public readonly int Cols;

    /// <summary>A column's width at a face's middle (metres).</summary>
    public readonly double Size;

    /// <summary>Drawing chunks along a face's side (<see cref="ChunkCells"/> cells each).</summary>
    public readonly int ChunksPerSide;

    /// <summary>
    /// The lowest altitude anything can be dug to (bedrock: <see cref="TerrainEdits.BedrockDepth"/> under the lowest ground).
    /// On a hollow planetoid it is the cavity's roof: a column dug that far is open to the cavity.
    /// </summary>
    public readonly float Bedrock;

    /// <summary>A hollow planetoid's cavity roof (<see cref="Planetoid.Inner"/>; -infinity when solid): no span is solid below it.</summary>
    private readonly float _inner;

    /// <summary>The recent ops applied, in order (<see cref="PitBlocks.LogWindow"/>; saves and joiners get the state by block: <see cref="State"/>).</summary>
    public readonly List<DigOp> Log = new();

    List<DigOp> IDigGround.Ops => Log;

    /// <summary>Bumped on every change anywhere.</summary>
    public int Version { get; private set; }

    /// <summary>Bumped when everything is filled in again (the drawing drops its blocks).</summary>
    public int Generation { get; private set; }

    /// <summary>Has any column been dug right through a hollow planetoid's crust (the cavity can be seen from outside)?</summary>
    public bool OpenToCavity { get; private set; }

    /// <summary>Most a fill has raised a column over the surface as built (metres): rays far from the ground allow for it.</summary>
    public float MaxRise { get; private set; }

    // Per cell: 0 = untouched, else 1 + its first column; paged in blocks of SlotPage x SlotPage cells per face.
    private int[]?[]? _slot;
    private readonly int _pagesPerSide;
    private float[][] _spans = [];
    private int[] _count = [];
    private float[] _orig = [];
    private float[]?[] _bands = []; // per column: the ground fills laid there, by kind (FillBands; made on its first fill)
    private byte[] _bandN = [];
    private int _cols;
    private readonly List<int> _touchedCells = new();
    private readonly Dictionary<int, int> _chunkVersion = new();
    private readonly List<int> _chunks = new();

    public PlanetEdits(Planetoid p)
    {
        _p = p;
        _n = p.N;
        _r = p.Radius;
        Sub = Math.Max(1, (int)Math.Round(p.Cell / TerrainEdits.TargetSize));
        Cols = _n * Sub;
        Size = p.Cell / Sub;
        ChunksPerSide = (_n + ChunkCells - 1) / ChunkCells;
        _pagesPerSide = (_n + SlotMask) >> SlotShift;
        _inner = p.Inner;
        Bedrock = p.Hollow ? _inner : p.MinHeight - TerrainEdits.BedrockDepth;
    }

    public Planetoid Planet => _p;

    /// <summary>Has any ground been dug?</summary>
    public bool Any => _cols > 0;

    /// <summary>Cells turned into columns so far.</summary>
    public int TouchedCells => _touchedCells.Count;

    /// <summary>Chunks that have ever held dug cells this generation, in the order they were first touched (the drawing walks them).</summary>
    public IReadOnlyList<int> Chunks => _chunks;

    /// <summary>The drawing blocks whose dug ground changed (key: (face x <see cref="BlocksPerSide"/> + row) x per side + column).</summary>
    public readonly DigBlocks Blocks = new();

    /// <summary>Drawing blocks along a face's side (<see cref="DigBlocks.Cells"/> cells each).</summary>
    public int BlocksPerSide => (_n + DigBlocks.Cells - 1) / DigBlocks.Cells;

    /// <summary>The face and first cell of a block key.</summary>
    public void BlockOf(int key, out int face, out int i0, out int j0)
    {
        var per = BlocksPerSide;
        face = key / (per * per);
        var rest = key - face * per * per;
        j0 = rest / per * DigBlocks.Cells;
        i0 = rest % per * DigBlocks.Cells;
    }

    /// <summary>A chunk's change count (0: never touched). Key: (face x per side + row) x per side + column.</summary>
    public int ChunkVersion(int key) => _chunkVersion.TryGetValue(key, out var v) ? v : 0;

    /// <summary>The face and first cell of a chunk key.</summary>
    public void ChunkOf(int key, out int face, out int i0, out int j0)
    {
        var per = ChunksPerSide;
        face = key / (per * per);
        var rest = key - face * per * per;
        j0 = rest / per * ChunkCells;
        i0 = rest % per * ChunkCells;
    }

    // ---- Cells and columns --------------------------------------------------------------------------------------------

    /// <summary>Has cell (i, j) of <paramref name="face"/> been dug (its columns, not the triangles, are the ground there)?</summary>
    public bool Touched(int face, int i, int j) => _slot != null && (uint)i < (uint)_n && (uint)j < (uint)_n && SlotAt(face, i, j) != 0;

    /// <summary><see cref="Touched"/>, for a cell that may be off the face's edge (then the neighbouring face's cell there).</summary>
    public bool TouchedAround(int face, int i, int j)
    {
        if (_slot == null)
            return false;
        if ((uint)i < (uint)_n && (uint)j < (uint)_n)
            return SlotAt(face, i, j) != 0;
        _p.DirOf(face, i + 0.5, j + 0.5, out var x, out var y, out var z);
        _p.Locate(x, y, z, out var f, out var fi, out var fj);
        return Touched(f, Math.Clamp((int)Math.Floor(fi), 0, _n - 1), Math.Clamp((int)Math.Floor(fj), 0, _n - 1));
    }

    private int SlotAt(int face, int i, int j) =>
        _slot![(face * _pagesPerSide + (j >> SlotShift)) * _pagesPerSide + (i >> SlotShift)] is { } p ? p[((j & SlotMask) << SlotShift) | (i & SlotMask)] : 0;

    private ref int SlotRef(int face, int i, int j)
    {
        _slot ??= new int[]?[6 * _pagesPerSide * _pagesPerSide];
        var p = _slot[(face * _pagesPerSide + (j >> SlotShift)) * _pagesPerSide + (i >> SlotShift)] ??= new int[SlotPage * SlotPage];
        return ref p[((j & SlotMask) << SlotShift) | (i & SlotMask)];
    }

    /// <summary>Column (ci, cj) of a face in this object's storage, or -1 when its cell is untouched or it's off the face.</summary>
    private int Col(int face, int ci, int cj)
    {
        if (_slot == null || (uint)ci >= (uint)Cols || (uint)cj >= (uint)Cols)
            return -1;
        var s = SlotAt(face, ci / Sub, cj / Sub);
        return s == 0 ? -1 : s - 1 + cj % Sub * Sub + ci % Sub;
    }

    /// <summary>A column's middle direction, rounded to 2^-30 (the same numbers on every peer: ops use nothing else).</summary>
    public void ColDir(int face, int ci, int cj, out double x, out double y, out double z)
    {
        _p.DirOf(face, (ci + 0.5) / Sub, (cj + 0.5) / Sub, out x, out y, out z);
        x = Math.Round(x * DirQuantum) / DirQuantum;
        y = Math.Round(y * DirQuantum) / DirQuantum;
        z = Math.Round(z * DirQuantum) / DirQuantum;
    }

    /// <summary>The ground's altitude along a column's middle as built (the triangles there).</summary>
    private float BaseTop(int face, int ci, int cj)
    {
        ColDir(face, ci, cj, out var x, out var y, out var z);
        return BaseAlt(x, y, z);
    }

    private float BaseAlt(double x, double y, double z) => (float)(_p.SurfaceRadius(new Vector3((float)x, (float)y, (float)z), out _) - _r);

    /// <summary>The column a unit direction is in (face, column indices).</summary>
    public void ColumnAt(double x, double y, double z, out int face, out int ci, out int cj)
    {
        _p.Locate(x, y, z, out face, out var fi, out var fj);
        ci = Math.Clamp((int)Math.Floor(fi * Sub), 0, Cols - 1);
        cj = Math.Clamp((int)Math.Floor(fj * Sub), 0, Cols - 1);
    }

    /// <summary>The solid spans (altitudes, bottom-top pairs, lowest first) of the dug column in unit direction (x, y, z); false where the ground is untouched.</summary>
    public bool TryColumn(double x, double y, double z, out ReadOnlySpan<float> spans)
    {
        spans = default;
        if (_cols == 0)
            return false;
        ColumnAt(x, y, z, out var f, out var ci, out var cj);
        var c = Col(f, ci, cj);
        if (c < 0)
            return false;
        spans = new ReadOnlySpan<float>(_spans[c], 0, _count[c] * 2);
        return true;
    }

    /// <summary>Is the cell under unit direction (x, y, z), or one next to it, dug (rays step finely there)?</summary>
    public bool NearDug(double x, double y, double z)
    {
        if (_cols == 0)
            return false;
        _p.Locate(x, y, z, out var f, out var fi, out var fj);
        int i = Math.Clamp((int)Math.Floor(fi), 0, _n - 1), j = Math.Clamp((int)Math.Floor(fj), 0, _n - 1);
        for (var b = -1; b <= 1; b++)
        for (var a = -1; a <= 1; a++)
            if (TouchedAround(f, i + a, j + b))
                return true;
        return false;
    }

    /// <summary>The solid spans of column (face, ci, cj) now, dug or not, without touching it.</summary>
    private ReadOnlySpan<float> ColumnNow(int face, int ci, int cj, Span<float> into)
    {
        var c = Col(face, ci, cj);
        if (c >= 0)
            return new ReadOnlySpan<float>(_spans[c], 0, _count[c] * 2);
        into[0] = float.NegativeInfinity;
        into[1] = BaseTop(face, ci, cj);
        return into[..2];
    }

    /// <summary>How far a point is above the surface as built straight under it.</summary>
    public float AboveBuilt(Vector3 p)
    {
        double x = p.X - _p.Cx, y = p.Y - _p.Cy, z = p.Z - _p.Cz;
        var d = Math.Sqrt(x * x + y * y + z * z);
        if (d < 1e-3)
            return -(float)_r;
        x /= d;
        y /= d;
        z /= d;
        ColumnAt(x, y, z, out var f, out var ci, out var cj);
        var c = Col(f, ci, cj);
        var top = c >= 0 ? _orig[c] : BaseAlt(x, y, z);
        return (float)(d - _r) - top;
    }

    // ---- Changes ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Applies one op (logged; quantise it first when it will be sent). Returns the columns it changed (0: nothing to dig,
    /// or nothing to fill).
    /// </summary>
    public int Apply(DigOp op)
    {
        if (op.Kind == DigKind.PitBlock)
            return ApplyPitBlock(in op);
        if (!(op.Radius > 0) || !float.IsFinite(op.At.X + op.At.Y + op.At.Z))
            return 0;
        if (op.Kind == DigKind.BenchCut)
            return Logged(ApplyBench(in op), in op);
        if (GroundShape.IsRound(op.Kind))
            return Logged(ApplyBore(in op), in op);
        if (GroundShape.IsShape(op.Kind))
            return Logged(ApplyShape(in op), in op);
        var changed = 0;
        var fill = op.Kind >= DigKind.FillDirt;
        Span<float> s = stackalloc float[(MaxSpans + 1) * 2];
        Span<int> box = stackalloc int[6 * 4];
        var reached = 0;
        for (var f = 0; f < 6; f++)
        {
            if (!Footprint(op.At, op.Radius, f, out var ci0, out var ci1, out var cj0, out var cj1))
                continue;
            op.Rows(cj0, cj1, out cj0, out cj1); // (a big crater's band of each face: Game.MegaDigTick)
            if (cj1 < cj0)
                continue;
            reached |= 1 << f;
            box[f * 4] = ci0;
            box[f * 4 + 1] = cj0;
            box[f * 4 + 2] = ci1;
            box[f * 4 + 3] = cj1;
            for (var cj = cj0; cj <= cj1; cj++)
            for (var ci = ci0; ci <= ci1; ci++)
            {
                if (fill)
                {
                    if (!FillSpan(in op, f, ci, cj, s, out var flo, out var fhi))
                        continue;
                    var filled = Col(f, ci, cj);
                    if (filled < 0)
                        filled = Touch(f, ci / Sub, cj / Sub) + cj % Sub * Sub + ci % Sub;
                    if (Add(filled, flo, fhi, op.Kind))
                        changed++;
                    continue;
                }
                if (!Ball(in op, f, ci, cj, out var lo, out var hi))
                    continue;
                var col = Col(f, ci, cj);
                if (col < 0)
                {
                    if (lo >= BaseTop(f, ci, cj))
                        continue; // (only touch a cell the dig really reaches)
                    col = Touch(f, ci / Sub, cj / Sub) + cj % Sub * Sub + ci % Sub;
                }
                hi = op.Kind == DigKind.Crater ? TerrainEdits.CraterTop(new ReadOnlySpan<float>(_spans[col], 0, _count[col] * 2), hi, op.Radius)
                    : TerrainEdits.RoofTop(new ReadOnlySpan<float>(_spans[col], 0, _count[col] * 2), hi, TerrainEdits.MinRoof);
                if (Subtract(col, lo, hi))
                {
                    changed++;
                    TouchBeside(f, ci, cj);
                }
            }
        }
        if (changed == 0)
            return 0;
        // Every face the op reaches, changed there or not: a column by a seam draws its sides and its top's slope against
        // the next face's columns.
        for (var f = 0; f < 6; f++)
            if ((reached & (1 << f)) != 0)
                Bump(f, box[f * 4] / Sub - 1, box[f * 4 + 1] / Sub - 1, box[f * 4 + 2] / Sub + 1, box[f * 4 + 3] / Sub + 1);
        return Logged(changed, in op); // (only ops that changed something: what clients and joiners replay)
    }

    /// <summary>
    /// The interval of column (face, ci, cj)'s middle line inside <paramref name="op"/>'s ball (a crater's flattened to
    /// <see cref="TerrainEdits.CraterDepth"/> along the column), as altitudes. False when the line misses it or only grazes it.
    /// </summary>
    private bool Ball(in DigOp op, int face, int ci, int cj, out float lo, out float hi)
    {
        lo = hi = 0;
        ColDir(face, ci, cj, out var dx, out var dy, out var dz);
        double cx = op.At.X - _p.Cx, cy = op.At.Y - _p.Cy, cz = op.At.Z - _p.Cz;
        var t = cx * dx + cy * dy + cz * dz;
        if (t <= 0)
            return false;
        var perp2 = cx * cx + cy * cy + cz * cz - t * t;
        var r2 = (double)op.Radius * op.Radius;
        if (perp2 >= r2)
            return false;
        var h = Math.Sqrt(r2 - Math.Max(perp2, 0)) * (op.Kind == DigKind.Crater ? TerrainEdits.CraterDepth : 1.0);
        lo = (float)Math.Max(t - h - _r, Bedrock);
        hi = (float)(t + h - _r);
        if (op.Kind == DigKind.Crater)
            hi = (float)(t + op.Radius - _r); // (a blast throws out what is over it too: TerrainEdits.CraterTop)
        return hi - lo >= MinSpan;
    }

    /// <summary>
    /// The interval a fill adds to column (face, ci, cj): the ball over that column, reaching down to the ground under it
    /// when the gap is no taller than the ball's radius (as on flat ground: no air under a heap on a slope).
    /// </summary>
    private bool FillSpan(in DigOp op, int face, int ci, int cj, Span<float> scratch, out float lo, out float hi)
    {
        if (!Ball(in op, face, ci, cj, out lo, out hi))
            return false;
        var below = TerrainEdits.GroundBelow(ColumnNow(face, ci, cj, scratch), lo);
        if (below < lo && lo - below <= op.Radius)
            lo = below;
        return true;
    }

    /// <summary>The columns of <paramref name="face"/> a ball can reach (false: none). The ball's box projected onto the face's grid.</summary>
    private bool Footprint(Vector3 at, float r, int face, out int ci0, out int ci1, out int cj0, out int cj1)
    {
        ci0 = ci1 = cj0 = cj1 = 0;
        Planetoid.FaceBasis(face, out var fn, out var fu, out var fv);
        var c = at - _p.Center;
        double lo0 = double.MaxValue, hi0 = double.MinValue, lo1 = double.MaxValue, hi1 = double.MinValue;
        var any = false;
        for (var k = 0; k < 8; k++)
        {
            var p = c + new Vector3((k & 1) == 0 ? -r : r, (k & 2) == 0 ? -r : r, (k & 4) == 0 ? -r : r);
            var dn = Vector3.Dot(p, fn);
            if (dn <= 0.1f * p.Length())
                continue;
            double gi = (Planetoid.Unwarp(Vector3.Dot(p, fu) / dn) + 1) * 0.5 * Cols, gj = (Planetoid.Unwarp(Vector3.Dot(p, fv) / dn) + 1) * 0.5 * Cols;
            lo0 = Math.Min(lo0, gi);
            hi0 = Math.Max(hi0, gi);
            lo1 = Math.Min(lo1, gj);
            hi1 = Math.Max(hi1, gj);
            any = true;
        }
        if (!any || hi0 < -1 || lo0 > Cols + 1 || hi1 < -1 || lo1 > Cols + 1)
            return false;
        ci0 = Math.Max(0, (int)Math.Floor(lo0) - 1);
        ci1 = Math.Min(Cols - 1, (int)Math.Floor(hi0) + 1);
        cj0 = Math.Max(0, (int)Math.Floor(lo1) - 1);
        cj1 = Math.Min(Cols - 1, (int)Math.Floor(hi1) + 1);
        return ci0 <= ci1 && cj0 <= cj1;
    }

    /// <summary>Laid ground the measures counted, by kind (<see cref="IDigGround.Loose"/>; hard rock, GroundHardness.cs).</summary>
    public float[] Loose { get; } = new float[(int)GroundKind.COUNT];

    /// <summary>What <paramref name="op"/> would change (cubic metres, by kind of ground), without changing it. As <see cref="TerrainEdits.Measure"/>.</summary>
    public float Measure(in DigOp op, ReadOnlySpan<GroundKind> surfaceGives, float stoneDepth, Span<float> byKind)
    {
        byKind.Clear();
        if (!(op.Radius > 0) || !float.IsFinite(op.At.X + op.At.Y + op.At.Z) || op.Kind == DigKind.PitBlock)
            return 0;
        if (GroundShape.IsRound(op.Kind))
            return MeasureBore(in op, surfaceGives, stoneDepth, byKind);
        if (GroundShape.IsShape(op.Kind) || op.Kind == DigKind.BenchCut)
            return MeasureShape(in op, surfaceGives, stoneDepth, byKind, out _);
        Span<float> s = stackalloc float[(MaxSpans + 1) * 2];
        var total = 0f;
        for (var f = 0; f < 6; f++)
        {
            if (!Footprint(op.At, op.Radius, f, out var ci0, out var ci1, out var cj0, out var cj1))
                continue;
            for (var cj = cj0; cj <= cj1; cj++)
            for (var ci = ci0; ci <= ci1; ci++)
            {
                float lo, hi;
                if (op.Kind >= DigKind.FillDirt)
                {
                    if (!FillSpan(in op, f, ci, cj, s, out lo, out hi))
                        continue;
                    var open = hi - lo;
                    var have = ColumnNow(f, ci, cj, s);
                    for (var k = 0; k < have.Length; k += 2)
                        open -= MathF.Max(MathF.Min(have[k + 1], hi) - MathF.Max(have[k], lo), 0);
                    if (open > 0)
                    {
                        var v = open * ColumnArea(f, ci, cj);
                        byKind[op.Kind - DigKind.FillDirt] += v;
                        total += v;
                    }
                    continue;
                }
                if (!Ball(in op, f, ci, cj, out lo, out hi))
                    continue;
                total += CutVolume(f, ci, cj, lo, hi, surfaceGives, stoneDepth, byKind, s);
            }
        }
        return total;
    }

    /// <summary>The cubic metres [lo, hi] of column (face, ci, cj) would give if cut out, added to <paramref name="byKind"/> by what they are made of. Returns them.</summary>
    private float CutVolume(int f, int ci, int cj, float lo, float hi, ReadOnlySpan<GroundKind> surfaceGives, float stoneDepth, Span<float> byKind, Span<float> s)
    {
        var total = 0f;
        var area = ColumnArea(f, ci, cj);
        var col = Col(f, ci, cj);
        var spans = ColumnNow(f, ci, cj, s);
        var orig = col >= 0 ? _orig[col] : spans[1];
        var surface = (int)SurfaceKind(f, ci, cj, surfaceGives);
        var stoneBelow = orig - stoneDepth;
        var bands = col >= 0 ? Bands(col) : default;
        for (var k = 0; k < spans.Length; k += 2)
        {
            var a = MathF.Max(spans[k], lo);
            var b = MathF.Min(spans[k + 1], hi);
            if (b <= a)
                continue;
            total += (b - a) * area;
            var laid = FillBands.Take(bands, a, b, byKind, Loose, area); // (what fills laid there, by kind; the rest is the world's own ground)
            var deep = MathF.Min(b, stoneBelow);
            var inStone = deep > a ? deep - a - FillBands.Overlap(bands, a, deep) : 0;
            byKind[(int)GroundKind.Stone] += inStone * area;
            byKind[surface] += MathF.Max(b - a - laid - inStone, 0) * area;
        }
        return total;
    }

    /// <summary>A column's cross-section at the ground (square metres).</summary>
    private float ColumnArea(int face, int ci, int cj)
    {
        _p.DirOf(face, (double)ci / Sub, (double)cj / Sub, out var ax, out var ay, out var az);
        _p.DirOf(face, (ci + 1.0) / Sub, (cj + 1.0) / Sub, out var bx, out var by, out var bz);
        _p.DirOf(face, (ci + 1.0) / Sub, (double)cj / Sub, out var cx, out var cy, out var cz);
        _p.DirOf(face, (double)ci / Sub, (cj + 1.0) / Sub, out var dx, out var dy, out var dz);
        var e = new Vector3((float)(bx - ax), (float)(by - ay), (float)(bz - az));
        var g = new Vector3((float)(dx - cx), (float)(dy - cy), (float)(dz - cz));
        return (float)(Vector3.Cross(e, g).Length() * 0.5 * _r * _r);
    }

    /// <summary>What the surface over a column is, by the slope and height rules (the drawing's), through the table.</summary>
    private GroundKind SurfaceKind(int face, int ci, int cj, ReadOnlySpan<GroundKind> gives)
    {
        ColDir(face, ci, cj, out var x, out var y, out var z);
        return gives[Math.Min((int)SurfaceMaterial(x, y, z, out _, out _), gives.Length - 1)];
    }

    private TerrainMaterial SurfaceMaterial(double x, double y, double z, out float cosSlope, out float h)
    {
        var dir = new Vector3((float)x, (float)y, (float)z);
        h = (float)(_p.SurfaceRadius(dir, out var n) - _r);
        cosSlope = Math.Clamp(Vector3.Dot(n, dir), -1f, 1f);
        var slope = MathF.Acos(cosSlope) * (180f / MathF.PI);
        var surf = _p.Surface;
        return slope >= surf.RockSlope ? TerrainMaterial.Rock
            : slope >= surf.DirtSlope ? TerrainMaterial.Dirt
            : surf.SandBelow is { } sb && h <= sb ? TerrainMaterial.Sand
            : TerrainMaterial.Grass;
    }

    /// <summary>Would a fill put new ground inside the world box min..max (along the columns whose middles cross it)?</summary>
    public bool FillTouches(in DigOp op, Vector3 min, Vector3 max)
    {
        if (!GroundShape.Adds(op.Kind))
            return false; // (a bench cut or a folded block puts nothing in)
        if (GroundShape.IsShape(op.Kind))
            return ShapeFillTouches(in op, min, max);
        Span<float> s = stackalloc float[(MaxSpans + 1) * 2];
        for (var f = 0; f < 6; f++)
        {
            if (!Footprint(op.At, op.Radius, f, out var ci0, out var ci1, out var cj0, out var cj1))
                continue;
            for (var cj = cj0; cj <= cj1; cj++)
            for (var ci = ci0; ci <= ci1; ci++)
            {
                if (!FillSpan(in op, f, ci, cj, s, out var lo, out var hi))
                    continue;
                ColDir(f, ci, cj, out var dx, out var dy, out var dz);
                // The box along this column's line (slabs), as altitudes.
                double s0 = double.NegativeInfinity, s1 = double.PositiveInfinity;
                if (!Slab(_p.Cx, dx, min.X, max.X, ref s0, ref s1) || !Slab(_p.Cy, dy, min.Y, max.Y, ref s0, ref s1) || !Slab(_p.Cz, dz, min.Z, max.Z, ref s0, ref s1))
                    continue;
                lo = MathF.Max(lo, (float)(s0 - _r));
                hi = MathF.Min(hi, (float)(s1 - _r));
                if (hi <= lo)
                    continue;
                var open = hi - lo;
                var have = ColumnNow(f, ci, cj, s);
                for (var k = 0; k < have.Length; k += 2)
                    open -= MathF.Max(MathF.Min(have[k + 1], hi) - MathF.Max(have[k], lo), 0);
                if (open > 0.001f)
                    return true;
            }
        }
        return false;

        static bool Slab(double o, double d, double lo, double hi, ref double s0, ref double s1)
        {
            if (Math.Abs(d) < 1e-12)
                return o >= lo && o <= hi;
            double a = (lo - o) / d, b = (hi - o) / d;
            if (a > b)
                (a, b) = (b, a);
            s0 = Math.Max(s0, a);
            s1 = Math.Min(s1, b);
            return s1 >= s0;
        }
    }

    /// <summary>Every dug cell back to the planetoid's own ground and the log emptied (a new match on this map).</summary>
    public void Clear()
    {
        foreach (var k in _touchedCells)
        {
            var face = k / (_n * _n);
            var rest = k - face * _n * _n;
            SlotRef(face, rest % _n, rest / _n) = 0;
        }
        _touchedCells.Clear();
        _chunkVersion.Clear();
        _chunks.Clear();
        Blocks.Clear();
        _cols = 0;
        _reserved = 0; // (the span lists made stay: Reserve walks past them)
        Log.Clear();
        Pits.Clear();
        ForgetTops();
        MaxRise = 0;
        OpenToCavity = false;
        Version++;
        Generation++;
    }

    private void Bump(int face, int i0, int j0, int i1, int j1)
    {
        var a0 = Math.Max(i0, 0) / ChunkCells;
        var a1 = Math.Min(i1, _n - 1) / ChunkCells;
        var b0 = Math.Max(j0, 0) / ChunkCells;
        var b1 = Math.Min(j1, _n - 1) / ChunkCells;
        ForgetTops(face, i0, j0, i1, j1);
        for (var b = b0; b <= b1; b++)
        for (var a = a0; a <= a1; a++)
            BumpChunk((face * ChunksPerSide + b) * ChunksPerSide + a);
        var per = BlocksPerSide;
        for (var b = Math.Max(j0, 0) / DigBlocks.Cells; b <= Math.Min(j1, _n - 1) / DigBlocks.Cells; b++)
        for (var a = Math.Max(i0, 0) / DigBlocks.Cells; a <= Math.Min(i1, _n - 1) / DigBlocks.Cells; a++)
            Blocks.Bump((face * per + b) * per + a);
        if (i0 < 0 || j0 < 0 || i1 >= _n || j1 >= _n)
            BumpOverSeam(face, i0, j0, i1, j1);
        Version++;
    }

    /// <summary>The thread that last changed the chunks (0: none yet): only it may read <see cref="ChunkVersion"/> (a Dictionary, not safe across threads).</summary>
    public int ChunkThread { get; private set; }

    private void BumpChunk(int key)
    {
        ChunkThread = Environment.CurrentManagedThreadId;
        if (_chunkVersion.TryGetValue(key, out var v))
            _chunkVersion[key] = v + 1;
        else
        {
            _chunkVersion[key] = 1;
            _chunks.Add(key);
        }
    }

    /// <summary>
    /// The part of a changed range that lies over the face's edge: the next face's cells there draw their sides and their
    /// tops' slopes against the changed columns, so they are stale too.
    /// </summary>
    private void BumpOverSeam(int face, int i0, int j0, int i1, int j1)
    {
        for (var j = j0; j <= j1; j++)
        for (var i = i0; i <= i1; i++)
        {
            bool offI = (uint)i >= (uint)_n, offJ = (uint)j >= (uint)_n;
            if (offI == offJ)
                continue; // (on the face, or off it both ways: past a cube's corner)
            _p.DirOf(face, i + 0.5, j + 0.5, out var x, out var y, out var z);
            _p.Locate(x, y, z, out var f, out var fi, out var fj);
            int ni = Math.Clamp((int)Math.Floor(fi), 0, _n - 1), nj = Math.Clamp((int)Math.Floor(fj), 0, _n - 1);
            ForgetTops(f, ni, nj, ni, nj);
            if (Touched(f, ni, nj))
            {
                BumpChunk((f * ChunksPerSide + nj / ChunkCells) * ChunksPerSide + ni / ChunkCells);
                Blocks.Bump((f * BlocksPerSide + nj / DigBlocks.Cells) * BlocksPerSide + ni / DigBlocks.Cells);
            }
        }
    }

    /// <summary>Turns cell (i, j) of a face into columns read off the triangles along their middles. Returns its first column.</summary>
    /// <inheritdoc cref="IDigGround.Reserve"/>
    public int Reserve(int columns, int most)
    {
        var from = Math.Max(_reserved, _cols);
        var want = from + Math.Max(0, columns);
        if (_spans.Length < want)
        {
            var size = Math.Max(64, want);
            Array.Resize(ref _spans, size); // (once, to the crater's size: not doubling as it digs)
            Array.Resize(ref _count, size);
            Array.Resize(ref _orig, size);
            Array.Resize(ref _bands, size);
            Array.Resize(ref _bandN, size);
            GrowTops();
        }
        var made = 0;
        _reserved = from;
        while (_reserved < want && made < most)
        {
            if (_spans[_reserved] == null)
            {
                _spans[_reserved] = new float[8]; // (what Touch would make)
                made++;
            }
            _reserved++;
        }
        return want - _reserved;
    }

    /// <summary>
    /// A column on its cell's border was dug: the cells it borders become dug cells too (still the ground as built), so
    /// the hole's side can run out across the border as a slope (<see cref="GroundTops"/>) and isn't held to a cell's
    /// straight edge. (Across a face's seam the next cell is left as it is.)
    /// </summary>
    private void TouchBeside(int f, int ci, int cj)
    {
        int a = ci % Sub, b = cj % Sub;
        int di = a == 0 ? -1 : a == Sub - 1 ? 1 : 0, dj = b == 0 ? -1 : b == Sub - 1 ? 1 : 0;
        if (di != 0 && (uint)(ci + di) < (uint)Cols)
            Touch(f, (ci + di) / Sub, cj / Sub);
        if (dj != 0 && (uint)(cj + dj) < (uint)Cols)
            Touch(f, ci / Sub, (cj + dj) / Sub);
        if (di != 0 && dj != 0 && (uint)(ci + di) < (uint)Cols && (uint)(cj + dj) < (uint)Cols)
            Touch(f, (ci + di) / Sub, (cj + dj) / Sub);
    }

    private int _reserved; // (Reserve's cursor: every span list below it is made)

    private int Touch(int face, int i, int j)
    {
        ref var slot = ref SlotRef(face, i, j);
        if (slot != 0)
            return slot - 1;
        var first = _cols;
        var n = Sub * Sub;
        if (_cols + n > _spans.Length)
        {
            var size = Math.Max(64, Math.Max(_spans.Length * 2, _cols + n));
            Array.Resize(ref _spans, size);
            Array.Resize(ref _count, size);
            Array.Resize(ref _orig, size);
            Array.Resize(ref _bands, size);
            Array.Resize(ref _bandN, size);
            GrowTops();
        }
        for (var b = 0; b < Sub; b++)
        for (var a = 0; a < Sub; a++)
        {
            var c = first + b * Sub + a;
            var s = _spans[c] ??= new float[8];
            s[0] = float.NegativeInfinity;
            s[1] = _orig[c] = BaseTop(face, i * Sub + a, j * Sub + b);
            _count[c] = 1;
            _bandN[c] = 0;
        }
        _cols += n;
        slot = first + 1;
        if (CellOrdinal(first) < _topsMade.Length)
            _topsMade[CellOrdinal(first)] = false;
        if (CellOrdinal(first) < _coloursMade.Length)
            _coloursMade[CellOrdinal(first)] = false;
        _touchedCells.Add((face * _n + j) * _n + i);
        return first;
    }

    private bool Subtract(int c, float lo, float hi)
    {
        var s = _spans[c];
        Span<float> o = stackalloc float[(MaxSpans + 1) * 2];
        var m = TerrainEdits.SubtractSpans(new ReadOnlySpan<float>(s, 0, _count[c] * 2), lo, hi, Bedrock, o);
        if (m < 0)
            return false;
        if (s.Length < m)
            _spans[c] = s = new float[Math.Max(m, s.Length * 2)];
        o[..m].CopyTo(s);
        _count[c] = m / 2;
        LowerRoom(c); // (the skin's room is made with the spans, so a query never allocates)
        if (s[1] <= _inner)
            OpenToCavity = true; // (its lowest span stops at the cavity's roof: a way in)
        if (_bandN[c] != 0)
        {
            Span<float> b = stackalloc float[FillBands.Max * FillBands.Stride];
            SetBands(c, b[..FillBands.Cut(Bands(c), lo, hi, b)]);
        }
        return true;
    }

    /// <summary>Column <paramref name="c"/>'s fill bands (<see cref="FillBands"/>).</summary>
    private ReadOnlySpan<float> Bands(int c) => _bandN[c] == 0 ? default : new ReadOnlySpan<float>(_bands[c], 0, _bandN[c] * FillBands.Stride);

    private void SetBands(int c, ReadOnlySpan<float> b)
    {
        if (b.Length > 0)
        {
            var a = _bands[c];
            if (a == null || a.Length < b.Length)
                _bands[c] = a = new float[FillBands.Max * FillBands.Stride];
            b.CopyTo(a);
        }
        _bandN[c] = (byte)(b.Length / FillBands.Stride);
    }

    private bool Add(int c, float lo, float hi, DigKind kind)
    {
        var s = _spans[c];
        Span<float> o = stackalloc float[(MaxSpans + 1) * 2];
        var m = TerrainEdits.AddSpans(new ReadOnlySpan<float>(s, 0, _count[c] * 2), lo, hi, o, out _);
        if (m < 0)
            return false;
        Span<float> b = stackalloc float[FillBands.Max * FillBands.Stride];
        SetBands(c, b[..FillBands.Lay(Bands(c), new ReadOnlySpan<float>(s, 0, _count[c] * 2), lo, hi, GroundShape.GroundOf(kind), b)]);
        if (s.Length < m)
            _spans[c] = s = new float[Math.Max(m, s.Length * 2)];
        o[..m].CopyTo(s);
        _count[c] = m / 2;
        LowerRoom(c); // (the skin's room is made with the spans, so a query never allocates)
        MaxRise = MathF.Max(MaxRise, s[m - 1] - _orig[c]);
        return true;
    }

    /// <summary>A digest of every dug column (cells in the order they were touched, then their spans bit for bit): equal on peers that applied the same ops.</summary>
    public ulong Digest()
    {
        var h = 14695981039346656037UL;
        foreach (var k in _touchedCells)
        {
            var face = k / (_n * _n);
            var rest = k - face * _n * _n;
            var first = SlotAt(face, rest % _n, rest / _n) - 1;
            h = (h ^ (uint)k) * 1099511628211UL;
            for (var c = first; c < first + Sub * Sub; c++)
            {
                h = (h ^ (uint)_count[c]) * 1099511628211UL;
                for (var q = 0; q < _count[c] * 2; q++)
                    h = (h ^ BitConverter.SingleToUInt32Bits(_spans[c][q])) * 1099511628211UL;
            }
        }
        return h;
    }

    /// <summary>Is a point (relative to the centre) under the planetoid's own triangles straight below it (by more than <paramref name="by"/>)?</summary>
    private bool UnderTriangles(Vector3 p, float by = 0)
    {
        var d = p.Length();
        return d > 1e-3f && d - _p.SurfaceRadius(p / d, out _) < -by && d - (float)_r > _inner + by; // (and over a hollow planetoid's cavity)
    }

    /// <summary>Is altitude <paramref name="a"/> solid in a column's spans (never in a hollow planetoid's cavity)?</summary>
    private bool SolidAt(ReadOnlySpan<float> s, float a) => a >= _inner && TerrainEdits.Solid(s, a);

    /// <summary>Column <paramref name="c"/>'s joined skin at (u, v) (<see cref="Skin"/>, its cell's tops made), never under a hollow planetoid's cavity roof.</summary>
    private ReadOnlySpan<float> SkinIn(int c, float u, float v, Span<float> into)
    {
        var k = Skin(c, u, v, into);
        for (var e = 0; e < k.Length; e++)
            into[e] = MathF.Max(into[e], _inner);
        return k;
    }

    // ---- Ray hits -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// Where a short segment <paramref name="p0"/>..<paramref name="p1"/> (relative to the centre) first goes into a dug
    /// column's span, as a fraction of it (-1: it doesn't). Pieces within one column are exact (a column is a convex cone,
    /// and the altitude along a short chord is near enough linear); a piece over a column line is halved down to 2 mm. The
    /// planetoid's triangles (untouched cells) are the ray march's own business.
    /// </summary>
    public float SegmentHit(Vector3 p0, Vector3 p1)
    {
        if (_cols == 0)
            return -1;
        var len = Vector3.Distance(p0, p1);
        return Piece(p0, p1, 0f, 1f, len, 0);
    }

    [SkipLocalsInit] // (stack scratch, written before it is read)
    private float Piece(Vector3 p0, Vector3 p1, float u0, float u1, float len, int depth)
    {
        var a = Vector3.Lerp(p0, p1, u0);
        var b = Vector3.Lerp(p0, p1, u1);
        var da = ColumnAt(a.X, a.Y, a.Z, out var fa, out var ia, out var ja, out var ua, out var va, out var ca);
        var db = ColumnAt(b.X, b.Y, b.Z, out var fb, out var ib, out var jb, out var ub, out var vb, out var cb);
        if (fa == fb && ia == ib && ja == jb)
        {
            if (!da)
                return UnderTriangles(b) ? u1 : -1; // (untouched ground: the ray march settles onto its triangles)
            // Every end slopes (GroundSkin): a few triangles each, so the height of each over the piece is a few straight
            // runs. In air at the start (it wasn't solid there); in each run only the end under the point (a span's top) and
            // the one over it (the next span's underside) can be met first.
            float aa = (float)(a.Length() - _r), ab = (float)(b.Length() - _r);
            Span<float> bufA = stackalloc float[GroundSkin.MaxEnds];
            Span<float> bufB = stackalloc float[GroundSkin.MaxEnds];
            var prev = SkinIn(ca, ua, va, bufA);
            if (SolidAt(prev, aa))
                return u0;
            const int runs = 4;
            var best = float.MaxValue;
            var prevAlt = aa;
            for (var q = 1; q <= runs; q++)
            {
                var f = q / (float)runs;
                var alt = q == runs ? ab : (float)(Vector3.Lerp(a, b, f).Length() - _r);
                var next = SkinIn(ca, ua + (ub - ua) * f, va + (vb - va) * f, (q & 1) == 1 ? bufB : bufA);
                var eLo = -1;
                for (var e = prev.Length - 1; e > 0; e -= 2)
                    if (prev[e] < prevAlt)
                    {
                        eLo = e;
                        break;
                    }
                var eHi = eLo + 1;
                if (eLo >= 0)
                {
                    float o0 = prevAlt - prev[eLo], o1 = alt - next[eLo];
                    if (o1 <= 0)
                        best = MathF.Min(best, (q - 1 + o0 / MathF.Max(o0 - o1, 1e-9f)) / runs);
                }
                if (eHi < prev.Length && float.IsFinite(prev[eHi]))
                {
                    float o0 = prev[eHi] - prevAlt, o1 = next[eHi] - alt;
                    if (o1 <= 0)
                        best = MathF.Min(best, (q - 1 + o0 / MathF.Max(o0 - o1, 1e-9f)) / runs);
                }
                if (best <= 1)
                    break;
                prev = next;
                prevAlt = alt;
            }
            return best <= 1 ? u0 + (u1 - u0) * Math.Clamp(best, 0f, 1f) : -1;
        }
        if ((u1 - u0) * len < 0.002f || depth > 20)
        {
            // Over a column line (within 2 mm): solid on the near side at the far end (a rim's very corner), or on the far side.
            var ab = (float)(b.Length() - _r);
            Span<float> buf = stackalloc float[GroundSkin.MaxEnds];
            if (da ? SolidAt(SkinIn(ca, ua, va, buf), ab + 0.001f) : UnderTriangles(b, 0.001f))
                return u0; // (more than a millimetre into it: a graze closer than that is no hit)
            return (db ? SolidAt(SkinIn(cb, ub, vb, buf), ab) : UnderTriangles(b)) ? u1 : -1;
        }
        var um = (u0 + u1) * 0.5f;
        var r = Piece(p0, p1, u0, um, len, depth + 1);
        return r >= 0 ? r : Piece(p0, p1, um, u1, len, depth + 1);
    }

    /// <summary>
    /// The normal at a ray hit in a dug column (world point <paramref name="p"/>): "up" on a span's top, down on its underside,
    /// else the wall plane (through the centre) of the nearer column line, facing back along the ray.
    /// </summary>
    public Vector3 HitNormal(Vector3 p, Vector3 dir)
    {
        double x = p.X - _p.Cx, y = p.Y - _p.Cy, z = p.Z - _p.Cz;
        var d = Math.Sqrt(x * x + y * y + z * z);
        if (d < 1e-3)
            return -dir;
        x /= d;
        y /= d;
        z /= d;
        var up = new Vector3((float)x, (float)y, (float)z);
        // The column as drawn (walls rounded: GroundSkin.Node) and where in it, before the stretch.
        var dug = ColumnAt(x, y, z, out var f, out var ci, out var cj, out var u, out var v, out var c);
        if (dug)
        {
            var a = (float)(d - _r);
            const float near = 0.04f;
            // Every end slopes (GroundSkin): the nearest within reach, the highest top first.
            Span<float> buf = stackalloc float[GroundSkin.MaxEnds];
            var k = SkinIn(c, u, v, buf);
            if (k[^1] > k[^2] && MathF.Abs(a - k[^1]) < near)
                return TopNormal(f, ci, cj, c, u, v);
            for (var e = k.Length - 2; e > 0; e--)
                if (MathF.Abs(a - k[e]) < near && k[e | 1] > k[e & ~1])
                    return EndNormal(f, ci, cj, c, e, u, v);
            if (float.IsFinite(k[0]) && k[1] > k[0] && MathF.Abs(a - k[0]) < near)
                return -up;
        }
        // A wall: the nearer column edge, along its moved nodes.
        Vector2 m00 = default, m10 = default, m01 = default, m11 = default;
        if (dug)
            Moves(c, ci, cj, out m00, out m10, out m01, out m11);
        double ax, ay, az, bx, by, bz;
        if (MathF.Min(u, 1 - u) < MathF.Min(v, 1 - v))
        {
            var e1 = u >= 0.5f;
            Vector2 mp = e1 ? m10 : m00, mq = e1 ? m11 : m01;
            var li = ci + (e1 ? 1 : 0);
            _p.DirOf(f, (li + mp.X) / Sub, (cj + mp.Y) / Sub, out ax, out ay, out az);
            _p.DirOf(f, (li + mq.X) / Sub, (cj + 1 + mq.Y) / Sub, out bx, out by, out bz);
        }
        else
        {
            var e1 = v >= 0.5f;
            Vector2 mp = e1 ? m01 : m00, mq = e1 ? m11 : m10;
            var lj = cj + (e1 ? 1 : 0);
            _p.DirOf(f, (ci + mp.X) / Sub, (lj + mp.Y) / Sub, out ax, out ay, out az);
            _p.DirOf(f, (ci + 1 + mq.X) / Sub, (lj + mq.Y) / Sub, out bx, out by, out bz);
        }
        var n = Vector3.Cross(new Vector3((float)ax, (float)ay, (float)az), new Vector3((float)bx, (float)by, (float)bz));
        var len = n.Length();
        if (len < 1e-12f)
            return -dir;
        n /= len;
        return Vector3.Dot(n, dir) > 0 ? -n : n;
    }

    // ---- Faces --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The faces of dug cell (i, j) of <paramref name="face"/> (nothing when untouched), with positions relative to
    /// (<paramref name="ox"/>, <paramref name="oy"/>, <paramref name="oz"/>) (worked out in doubles, so a chunk's own origin keeps
    /// them precise): each span's top and underside, and the sides where a span meets air in the next column, or where it
    /// meets the next cell's untouched ground (up to that ground's triangles along the shared edge, so the seam is closed).
    /// Collision and drawing share these.
    /// </summary>
    [SkipLocalsInit] // (stack scratch, written before it is read)
    public void CellFaces<T>(int face, int i, int j, double ox, double oy, double oz, ref T sink) where T : struct, IDigFaceSink
    {
        if (!Touched(face, i, j))
            return;
        var vs = Sub + 1;
        var first = EnsureTops(face, i, j);
        // The cell's nodes where they are drawn: moved across the face so walls round off (GroundSkin.Node).
        var ord = CellOrdinal(first);
        var moves = _cellMoves[ord];
        Span<double> corner = stackalloc double[vs * vs * 3];
        for (var b = 0; b < vs; b++)
        for (var a = 0; a < vs; a++)
        {
            var k = (b * vs + a) * 3;
            double ma = 0, mb = 0;
            if (moves)
            {
                var nk = (ord * vs * vs + b * vs + a) * 2;
                (ma, mb) = (_nodes[nk], _nodes[nk + 1]);
            }
            _p.DirOf(face, i + (a + ma) / Sub, j + (b + mb) / Sub, out corner[k], out corner[k + 1], out corner[k + 2]);
        }
        var ctx = new FaceCtx { Ox = _p.Cx - ox, Oy = _p.Cy - oy, Oz = _p.Cz - oz, R = _r };
        var cornerBase = new ReadOnlySpan<float>(_cornerBase, CellOrdinal(first) * vs * vs, vs * vs);
        // This cell's columns and the ring round them: their tops' corners (NaN where a column isn't dug, or is over the
        // face's edge), for the sides against the next column and for the shading across columns.
        var rs = Sub + 2;
        var shaded = sink.Shaded;
        Span<float> ring = stackalloc float[rs * rs * GroundTops.Stride];
        Span<int> ringCol = stackalloc int[rs * rs];
        if (shaded)
            EnsureColours(face, i, j, first);
        for (var b = -1; b <= Sub; b++)
        for (var a = -1; a <= Sub; a++)
        {
            var k = (b + 1) * rs + a + 1;
            int ci = i * Sub + a, cj = j * Sub + b;
            var c = Col(face, ci, cj);
            ringCol[k] = c;
            if (c < 0)
            {
                ring.Slice(k * GroundTops.Stride, GroundTops.Stride).Fill(float.NaN);
                continue;
            }
            if ((uint)a >= (uint)Sub || (uint)b >= (uint)Sub)
            {
                var other = EnsureTops(face, ci / Sub, cj / Sub);
                if (shaded)
                    EnsureColours(face, ci / Sub, cj / Sub, other);
            }
            Tops(c).CopyTo(ring.Slice(k * GroundTops.Stride, GroundTops.Stride));
        }
        // The cell's own axes for shading: one column along i and along j (not square to each other near a cube's corner).
        var o00 = D(corner, 0);
        var o10 = D(corner, Sub * 3);
        var o01 = D(corner, Sub * vs * 3);
        var along = new Vector3((float)((o10.X - o00.X) * _r), (float)((o10.Y - o00.Y) * _r), (float)((o10.Z - o00.Z) * _r)) / Sub;
        var across = new Vector3((float)((o01.X - o00.X) * _r), (float)((o01.Y - o00.Y) * _r), (float)((o01.Z - o00.Z) * _r)) / Sub;
        for (var b = 0; b < Sub; b++)
        for (var a = 0; a < Sub; a++)
        {
            int ci = i * Sub + a, cj = j * Sub + b;
            var c = first + b * Sub + a;
            var s = new ReadOnlySpan<float>(_spans[c], 0, _count[c] * 2);
            var d00 = D(corner, (b * vs + a) * 3);
            var d10 = D(corner, (b * vs + a + 1) * 3);
            var d01 = D(corner, ((b + 1) * vs + a) * 3);
            var d11 = D(corner, ((b + 1) * vs + a + 1) * 3);
            ColDir(face, ci, cj, out var ux, out var uy, out var uz);
            var up = new Vector3((float)ux, (float)uy, (float)uz);
            // Its middle as drawn: moved with its nodes (the mean of their moves).
            var md = new Dir3(ux, uy, uz);
            if (moves && Moves(c, ci, cj, out var m00, out var m10, out var m01, out var m11))
            {
                var mm = (m00 + m10 + m01 + m11) * 0.25f;
                _p.DirOf(face, (ci + 0.5 + mm.X) / Sub, (cj + 0.5 + mm.Y) / Sub, out var mx, out var my, out var mz);
                md = new Dir3(mx, my, mz);
            }
            var rk = (b + 1) * rs + a + 1;
            var t = ring.Slice(rk * GroundTops.Stride, GroundTops.Stride);
            for (var k = 0; k < s.Length; k += 2)
            {
                float lo = MathF.Max(s[k], _inner), hi = s[k + 1];
                if (hi <= lo)
                    continue; // (dug open to a hollow planetoid's cavity: nothing left here)
                var covered = k + 2 < s.Length;
                if (covered)
                {
                    // A lower top: it slopes between its corners too (GroundSkin).
                    var (col, rock) = shaded ? Shade(c, End(c, k + 1)[4], true, new Dir3(ux, uy, uz)) : default;
                    EndFace(ref sink, ctx, c, k + 1, ringCol, rs, a, b, d00, d10, d01, d11, md, up, along, across, new Vector4(col, Math.Clamp(rock, 0f, 1f + LooseShade)));
                }
                else
                {
                    // Its sloping top (GroundTops): two triangles, or a fan round its middle.
                    Vector3 p00 = ctx.P(d00, t[0]), p10 = ctx.P(d10, t[1]), p01 = ctx.P(d01, t[2]), p11 = ctx.P(d11, t[3]);
                    Vector3 n00 = up, n10 = up, n01 = up, n11 = up, nm = up;
                    Vector4 c00 = default, c10 = default, c01 = default, c11 = default, cm = default;
                    if (shaded)
                    {
                        TopVertex(ring, ringCol, rs, a, b, 0, up, along, across, out n00, out c00);
                        TopVertex(ring, ringCol, rs, a, b, 1, up, along, across, out n10, out c10);
                        TopVertex(ring, ringCol, rs, a, b, 2, up, along, across, out n01, out c01);
                        TopVertex(ring, ringCol, rs, a, b, 3, up, along, across, out n11, out c11);
                    }
                    if (!GroundTops.Fans(t))
                        sink.Smooth(p00, p01, p11, p10, n00, n01, n11, n10, c00, c01, c11, c10);
                    else
                    {
                        var pm = ctx.P(md, t[4]);
                        if (shaded)
                        {
                            cm = _topColour[c];
                            nm = Vector3.Normalize(Vector3.Cross(across + up * ((t[2] + t[3] - t[0] - t[1]) * 0.5f), along + up * ((t[1] + t[3] - t[0] - t[2]) * 0.5f)));
                            if (Vector3.Dot(nm, up) < 0)
                                nm = -nm;
                        }
                        sink.Tri(pm, p00, p01, nm, n00, n01, cm, c00, c01);
                        sink.Tri(pm, p01, p11, nm, n01, n11, cm, c01, c11);
                        sink.Tri(pm, p11, p10, nm, n11, n10, cm, c11, c10);
                        sink.Tri(pm, p10, p00, nm, n10, n00, cm, c10, c00);
                    }
                }
                if (k > 0)
                {
                    // An underside: it slopes between its corners too (GroundSkin).
                    var (bc, br) = shaded ? Shade(c, End(c, k)[4], true, new Dir3(ux, uy, uz)) : default;
                    EndFace(ref sink, ctx, c, k, ringCol, rs, a, b, d00, d10, d01, d11, md, up, along, across, new Vector4(bc * 0.85f, Math.Clamp(br, 0f, 1f + LooseShade)));
                }
                else if (float.IsFinite(lo)) // (a hollow planetoid's cavity roof under a dug cell: the cavity's own drawing leaves dug cells out)
                {
                    var (bc, br) = Shade(c, lo, true, new Dir3(ux, uy, uz));
                    Emit(ref sink, ctx.P(d00, lo), ctx.P(d10, lo), ctx.P(d11, lo), ctx.P(d01, lo), -up, bc * 0.85f, br);
                }
            }
            // Each side: the edge p..q, this column's corners at its ends, the next column and its corners there.
            Side(ref sink, ctx, s, c, face, ci - 1, cj, d00, d01, up, 0, 2, ringCol[rk - 1], 1, 3, cornerBase[b * vs + a], cornerBase[(b + 1) * vs + a]);
            Side(ref sink, ctx, s, c, face, ci + 1, cj, d11, d10, up, 3, 1, ringCol[rk + 1], 2, 0, cornerBase[(b + 1) * vs + a + 1], cornerBase[b * vs + a + 1]);
            Side(ref sink, ctx, s, c, face, ci, cj - 1, d10, d00, up, 1, 0, ringCol[rk - rs], 3, 2, cornerBase[b * vs + a + 1], cornerBase[b * vs + a]);
            Side(ref sink, ctx, s, c, face, ci, cj + 1, d01, d11, up, 2, 3, ringCol[rk + rs], 0, 1, cornerBase[(b + 1) * vs + a], cornerBase[(b + 1) * vs + a + 1]);
        }

        static Dir3 D(Span<double> v, int k) => new(v[k], v[k + 1], v[k + 2]);
    }

    /// <summary>
    /// A lower end of column <paramref name="c"/> (a covered top, odd <paramref name="e"/>, or an underside, even), sloping
    /// between its corners (<see cref="GroundSkin"/>): two triangles, or a fan round its middle (<paramref name="mid"/>),
    /// facing out or in, with shading normals shared with the ends beside it that meet it at a corner.
    /// </summary>
    private void EndFace<T>(ref T sink, in FaceCtx ctx, int c, int e, ReadOnlySpan<int> ringCol, int rs, int a, int b, Dir3 d00, Dir3 d10, Dir3 d01, Dir3 d11, Dir3 mid,
        Vector3 up, Vector3 along, Vector3 across, Vector4 colour) where T : struct, IDigFaceSink
    {
        var t = End(c, e);
        var down = (e & 1) == 0;
        Vector3 p00 = ctx.P(d00, MathF.Max(t[0], _inner)), p10 = ctx.P(d10, MathF.Max(t[1], _inner)), p01 = ctx.P(d01, MathF.Max(t[2], _inner)), p11 = ctx.P(d11, MathF.Max(t[3], _inner));
        var face = down ? -up : up;
        Vector3 n00 = face, n10 = face, n01 = face, n11 = face, nm = face;
        if (sink.Shaded)
        {
            n00 = EndVertex(ringCol, rs, a, b, 0, e, t[0], up, along, across);
            n10 = EndVertex(ringCol, rs, a, b, 1, e, t[1], up, along, across);
            n01 = EndVertex(ringCol, rs, a, b, 2, e, t[2], up, along, across);
            n11 = EndVertex(ringCol, rs, a, b, 3, e, t[3], up, along, across);
            nm = Vector3.Normalize(Vector3.Cross(across + up * ((t[2] + t[3] - t[0] - t[1]) * 0.5f), along + up * ((t[1] + t[3] - t[0] - t[2]) * 0.5f)));
            if (Vector3.Dot(nm, face) < 0)
                nm = -nm;
        }
        if (!GroundTops.Fans(t))
        {
            if (down)
                sink.Smooth(p00, p10, p11, p01, n00, n10, n11, n01, colour, colour, colour, colour);
            else
                sink.Smooth(p00, p01, p11, p10, n00, n01, n11, n10, colour, colour, colour, colour);
            return;
        }
        var pm = ctx.P(mid, MathF.Max(t[4], _inner));
        if (down)
        {
            sink.Tri(pm, p01, p00, nm, n01, n00, colour, colour, colour);
            sink.Tri(pm, p11, p01, nm, n11, n01, colour, colour, colour);
            sink.Tri(pm, p10, p11, nm, n10, n11, colour, colour, colour);
            sink.Tri(pm, p00, p10, nm, n00, n10, colour, colour, colour);
        }
        else
        {
            sink.Tri(pm, p00, p01, nm, n00, n01, colour, colour, colour);
            sink.Tri(pm, p01, p11, nm, n01, n11, colour, colour, colour);
            sink.Tri(pm, p11, p10, nm, n11, n10, colour, colour, colour);
            sink.Tri(pm, p10, p00, nm, n10, n00, colour, colour, colour);
        }
    }

    /// <summary>
    /// The shading normal of a lower end at its corner <paramref name="q"/> (altitude <paramref name="mine"/>): the mean
    /// slope of the ends of the same kind round the corner that meet it there (as <see cref="TopVertex"/>), out of a top and
    /// in from an underside.
    /// </summary>
    private Vector3 EndVertex(ReadOnlySpan<int> ringCol, int rs, int a, int b, int q, int e, float mine, Vector3 up, Vector3 along, Vector3 across)
    {
        int va = a + 1 + (q & 1), vb = b + 1 + (q >> 1);
        float di = 0, dj = 0;
        var n = 0;
        for (var k = 0; k < 4; k++)
        {
            var nc = ringCol[(vb - 1 + (k >> 1)) * rs + va - 1 + (k & 1)];
            if (nc < 0)
                continue;
            var len = _count[nc] * 2;
            for (var f = (e & 1) == 1 ? 1 : 2; f < len; f += 2)
            {
                if (!(MathF.Abs(EndCorner(nc, f, 3 - k) - mine) < GroundSkin.SameSurface))
                    continue;
                var t = End(nc, f);
                di += (t[1] + t[3] - t[0] - t[2]) * 0.5f;
                dj += (t[2] + t[3] - t[0] - t[1]) * 0.5f;
                n++;
                break;
            }
        }
        var down = (e & 1) == 0;
        if (n == 0)
            return down ? -up : up;
        var normal = Vector3.Cross(across + up * (dj / n), along + up * (di / n));
        var l = normal.Length();
        normal = l < 1e-12f ? up : normal / l;
        if (Vector3.Dot(normal, up) < 0)
            normal = -normal;
        return down ? -normal : normal;
    }

    /// <summary>
    /// The shading normal and the colour of column (a, b)'s top at its corner <paramref name="q"/> (0..3): the mean slope and
    /// colour of the columns that share the corner's height there (one surface: <see cref="GroundTops"/>), so a slope is lit
    /// as one face, not a facet a column, and grass runs into dug dirt without a saw's edge. <paramref name="ring"/> holds
    /// the tops of the cell's columns and the ring round them.
    /// </summary>
    private void TopVertex(ReadOnlySpan<float> ring, ReadOnlySpan<int> ringCol, int rs, int a, int b, int q, Vector3 up, Vector3 along, Vector3 across, out Vector3 normal, out Vector4 colour)
    {
        var mine = ring[((b + 1) * rs + a + 1) * GroundTops.Stride + q];
        // The corner in ring coordinates, and the four columns round it.
        int va = a + 1 + (q & 1), vb = b + 1 + (q >> 1);
        float di = 0, dj = 0;
        var n = 0;
        var loose = 0;
        colour = default;
        for (var k = 0; k < 4; k++)
        {
            int ma = va - 1 + (k & 1), mb = vb - 1 + (k >> 1);
            var t = ring.Slice((mb * rs + ma) * GroundTops.Stride, GroundTops.Stride);
            if (!(MathF.Abs(t[3 - k] - mine) < 0.03f))
                continue; // (not dug, over the face's edge, or a top of its own there)
            di += (t[1] + t[3] - t[0] - t[2]) * 0.5f;
            dj += (t[2] + t[3] - t[0] - t[1]) * 0.5f;
            var tc = _topColour[ringCol[mb * rs + ma]];
            if (tc.W > 1.5f)
            {
                tc.W -= LooseShade; // (a fill's: averaged apart, so the mean of a fill and the world's own ground isn't read as rock)
                loose++;
            }
            colour += tc;
            n++;
        }
        colour /= n; // (its own column is always one of them)
        if (loose * 2 > n)
            colour.W += LooseShade; // (the corner is a fill's if most of its columns are)
        normal = Vector3.Cross(across + up * (dj / n), along + up * (di / n));
        var len = normal.Length();
        if (len < 1e-12f)
        {
            normal = up;
            return;
        }
        normal /= len;
        if (Vector3.Dot(normal, up) < 0)
            normal = -normal;
    }

    /// <summary>A unit direction in doubles.</summary>
    private readonly record struct Dir3(double X, double Y, double Z)
    {
        public Dir3 Lerp(Dir3 o, double u)
        {
            double x = X + (o.X - X) * u, y = Y + (o.Y - Y) * u, z = Z + (o.Z - Z) * u;
            var l = Math.Sqrt(x * x + y * y + z * z);
            return new Dir3(x / l, y / l, z / l);
        }
    }

    /// <summary>Where positions are made: the centre relative to the output's origin, and the radius.</summary>
    private struct FaceCtx
    {
        public double Ox, Oy, Oz, R;

        public readonly Vector3 P(Dir3 d, float alt)
        {
            var r = R + alt;
            return new Vector3((float)(Ox + d.X * r), (float)(Oy + d.Y * r), (float)(Oz + d.Z * r));
        }
    }

    /// <summary>
    /// The sides of one column facing neighbour (ni, nj) along the edge p..q: where this column is solid and the next is
    /// not, from both columns' span ends at the edge's ends (this one's corners <paramref name="qp"/>, <paramref name="qq"/>;
    /// the next one's, <paramref name="nc"/>, at <paramref name="np"/>, <paramref name="nq"/>, or found by where they are
    /// over the face's edge), every end sloping (<see cref="GroundSkin.Walls"/>). Where the next column is untouched it is
    /// solid up to the ground as built, <paramref name="sp"/> to <paramref name="sq"/> along the edge, and this column draws
    /// the faces both ways.
    /// </summary>
    [SkipLocalsInit] // (stack scratch, written before it is read)
    private void Side<T>(ref T sink, in FaceCtx ctx, ReadOnlySpan<float> s, int c, int face, int ni, int nj, Dir3 p, Dir3 q, Vector3 up,
        int qp, int qq, int nc, int np, int nq, float sp, float sq)
        where T : struct, IDigFaceSink
    {
        // The wall's plane passes through the centre; its normal faces away from this column.
        var n = Vector3.Normalize(Vector3.Cross(new Vector3((float)p.X, (float)p.Y, (float)p.Z), new Vector3((float)q.X, (float)q.Y, (float)q.Z)));
        var mid = new Vector3((float)(p.X + q.X), (float)(p.Y + q.Y), (float)(p.Z + q.Z)) * 0.5f;
        if (Vector3.Dot(n, up - mid) > 0)
            n = -n;
        if (nc < 0 && ((uint)ni >= (uint)Cols || (uint)nj >= (uint)Cols) && (nc = Neighbour(face, ni, nj, out var nf, out var nci, out var ncj)) >= 0)
            SeamCorners(nf, nci, ncj, p, q, out np, out nq); // (over the face's edge: the next face's column, its corners found by where they are)
        var len = s.Length;
        // Never under a hollow planetoid's cavity roof, and never infinite (a solid planetoid's lowest span reaches down for ever).
        var floor = MathF.Max(_inner, Bedrock - 1000f);
        Span<float> aP = stackalloc float[GroundSkin.MaxEnds];
        Span<float> aQ = stackalloc float[GroundSkin.MaxEnds];
        Span<float> bP = stackalloc float[GroundSkin.MaxEnds];
        Span<float> bQ = stackalloc float[GroundSkin.MaxEnds];
        for (var e = 0; e < len; e++)
        {
            aP[e] = MathF.Max(EndCorner(c, e, qp), floor);
            aQ[e] = MathF.Max(EndCorner(c, e, qq), floor);
        }
        Span<GroundSkin.WallPiece> pieces = stackalloc GroundSkin.WallPiece[GroundSkin.MaxPieces];
        var topSpan = len / 2 - 1;
        int w;
        if (nc >= 0)
        {
            var nlen = _count[nc] * 2;
            for (var f = 0; f < nlen; f++)
            {
                bP[f] = MathF.Max(EndCorner(nc, f, np), floor);
                bQ[f] = MathF.Max(EndCorner(nc, f, nq), floor);
            }
            w = GroundSkin.Walls(aP[..len], aQ[..len], bP[..nlen], bQ[..nlen], pieces);
            for (var k = 0; k < w; k++)
                Piece(ref sink, ctx, p, q, pieces[k], n, c, pieces[k].Span < topSpan);
            return;
        }
        // The next cell is untouched: solid up to its triangles along the shared edge.
        (bP[0], bP[1], bQ[0], bQ[1]) = (floor, MathF.Max(sp, floor), floor, MathF.Max(sq, floor));
        w = GroundSkin.Walls(aP[..len], aQ[..len], bP[..2], bQ[..2], pieces);
        for (var k = 0; k < w; k++)
            Piece(ref sink, ctx, p, q, pieces[k], n, c, pieces[k].Span < topSpan);
        w = GroundSkin.Walls(bP[..2], bQ[..2], aP[..len], aQ[..len], pieces);
        for (var k = 0; k < w; k++)
            Piece(ref sink, ctx, p, q, pieces[k], -n, c, pieces[k].Under < topSpan || MathF.Max(sp, sq) < s[^1]);
    }

    private void Piece<T>(ref T sink, in FaceCtx ctx, Dir3 p, Dir3 q, in GroundSkin.WallPiece w, Vector3 n, int c, bool covered) where T : struct, IDigFaceSink =>
        Wall(ref sink, ctx, w.U0 == 0 ? p : p.Lerp(q, w.U0), w.U1 == 1 ? q : p.Lerp(q, w.U1), w.Lo0, w.Lo1, w.Hi0, w.Hi1, n, c, covered);

    /// <summary>The corners of a column on another face nearest the two ends of an edge it shares with this one (its cell's tops made).</summary>
    private void SeamCorners(int face, int ci, int cj, Dir3 p, Dir3 q, out int kp, out int kq)
    {
        EnsureTops(face, ci / Sub, cj / Sub);
        kp = kq = 0;
        double bestP = double.MaxValue, bestQ = double.MaxValue;
        for (var k = 0; k < 4; k++)
        {
            _p.DirOf(face, (double)(ci + (k & 1)) / Sub, (double)(cj + (k >> 1)) / Sub, out var x, out var y, out var z);
            double dp = (x - p.X) * (x - p.X) + (y - p.Y) * (y - p.Y) + (z - p.Z) * (z - p.Z);
            double dq = (x - q.X) * (x - q.X) + (y - q.Y) * (y - q.Y) + (z - q.Z) * (z - q.Z);
            if (dp < bestP)
                (bestP, kp) = (dp, k);
            if (dq < bestQ)
                (bestQ, kq) = (dq, k);
        }
    }

    /// <summary>The storage index of the column next to (ni, nj) on a face, which may be over the face's edge (-1: untouched).</summary>
    private int Neighbour(int face, int ni, int nj) => Neighbour(face, ni, nj, out _, out _, out _);

    /// <summary><see cref="Neighbour(int, int, int)"/>, and which column of which face it is.</summary>
    private int Neighbour(int face, int ni, int nj, out int f, out int ci, out int cj)
    {
        if ((uint)ni < (uint)Cols && (uint)nj < (uint)Cols)
        {
            (f, ci, cj) = (face, ni, nj);
            return Col(face, ni, nj);
        }
        _p.DirOf(face, (ni + 0.5) / Sub, (nj + 0.5) / Sub, out var x, out var y, out var z);
        ColumnAt(x, y, z, out f, out ci, out cj);
        return Col(f, ci, cj);
    }

    private void Wall<T>(ref T sink, in FaceCtx ctx, Dir3 p, Dir3 q, float loP, float loQ, float hiP, float hiQ, Vector3 n, int c, bool covered)
        where T : struct, IDigFaceSink
    {
        var (col, rock) = Shade(c, (MathF.Min(loP, loQ) + MathF.Max(hiP, hiQ)) * 0.5f, covered, p.Lerp(q, 0.5));
        Emit(ref sink, ctx.P(p, loP), ctx.P(q, loQ), ctx.P(q, hiQ), ctx.P(p, hiP), n, col * 0.92f, rock);
    }

    private static void Emit<T>(ref T sink, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Vector3 col, float rock) where T : struct, IDigFaceSink
    {
        if (Vector3.Dot(Vector3.Cross(c - a, d - b), n) < 0)
            (b, d) = (d, b);
        sink.Quad(a, b, c, d, n, col, rock);
    }

    /// <summary>How a column looks at an altitude on a dug face: a fill's own colour, else freshly dug ground by its depth, in the world's colours (<see cref="TerrainEdits.DugShade"/>).</summary>
    /// <remarks>
    /// The world's own ground takes its rock layers where it is rocky (the ground shader's strata, per pixel); a fill or an ore face
    /// doesn't, and says so by its rockiness plus <see cref="LooseShade"/> (PlanetRendererDug splits it off into the vertex's own loose flag).
    /// </remarks>
    private (Vector3 Color, float Rock) Shade(int c, float y, bool covered, Dir3 dir)
    {
        var kind = FillBands.KindAt(Bands(c), y);
        var (col, rock) = Shade(c, y, covered, kind);
        if (kind >= 0)
            return (col, rock + LooseShade);
        if (_p.OreShade is not { } ore)
            return (col, rock);
        var depth = _orig[c] - y;
        if (depth <= TerrainEdits.OreShadeFrom)
            return (col, rock);
        var r = _r + y;
        var at = new Vector3((float)(_p.Cx + dir.X * r), (float)(_p.Cy + dir.Y * r), (float)(_p.Cz + dir.Z * r));
        return ore.OreTint(at, depth, out var tint) ? (Vector3.Lerp(col, tint * (covered ? 0.6f : 1f), TerrainEdits.OreShadeShare), rock + LooseShade) : (col, rock);
    }

    /// <summary>
    /// Added to a dug face's rockiness where no rock layers are to be drawn on it (a fill, an ore face). The dug mesh's vertices split it off
    /// into a loose flag of their own (PlanetRendererDug.DugVertex.Of), which the GPU blends apart from the rockiness; where columns' colours are
    /// averaged (TopVertex) the flag is averaged apart too and goes to the corner whose columns are mostly loose.
    /// </summary>
    public const float LooseShade = 2f;

    private (Vector3 Color, float Rock) Shade(int c, float y, bool covered, int kind)
    {
        var sf = _p.Surface;
        // (the biomes' dirt and rock at this column, made with the cell's top colours; the world's before they are)
        var made = c < _ownDirt.Length && _ownDirt[c] != default;
        var dirt = made ? _ownDirt[c] : sf.Dirt;
        if (kind < 0)
        {
            var own = c < _ownColour.Length ? _ownColour[c] : sf.Grass; // (made with the cell's top colours: EnsureColours)
            return TerrainEdits.DugShade(dirt, made ? _ownRock[c] : sf.Rock, own, _orig[c] - y, covered);
        }
        var (col, rock) = (GroundKind)kind switch
        {
            GroundKind.Stone => (sf.StoneFill, 1f),
            GroundKind.Sand => (sf.Sand, 0.2f),
            _ => (dirt, 0.25f),
        };
        return (col * (covered ? 0.6f : 1f), rock);
    }

    /// <summary>
    /// <see cref="Shade"/> for a column's open top: ground as built keeps the surface's colour there (<paramref name="own"/>:
    /// rgb and rockiness), and a shallow cut fades from it (<see cref="TerrainEdits.ShadeFade"/>).
    /// </summary>
    private (Vector3 Color, float Rock) TopShade(int c, Vector4 own, float y, Dir3 dir)
    {
        var depth = _orig[c] - y;
        if (FillBands.KindAt(Bands(c), y) >= 0 || depth >= TerrainEdits.ShadeFade || depth <= -0.01f)
            return Shade(c, y, false, dir);
        if (depth < 0.01f)
            return (new Vector3(own.X, own.Y, own.Z), own.W);
        var (col, rock) = Shade(c, y, false, dir);
        var loose = rock > 1.5f ? LooseShade : 0; // (an ore face: the fade is in its colour, not its flag)
        var f = depth / TerrainEdits.ShadeFade;
        return (Vector3.Lerp(new Vector3(own.X, own.Y, own.Z), col, f), own.W + (rock - loose - own.W) * f + loose);
    }

    /// <summary>
    /// The surface's colour (rgb, rockiness) at grid point (fi, fj) of a face, worked out as the planetoid's own drawing
    /// does at a cell's corner (PlanetRenderer: the slope across the cells either side, not the finer slope right there),
    /// so untouched ground in a dug cell is the colour of the ground round it and a hole has no square patch about it.
    /// </summary>
    private Vector4 GroundColour(int face, double fi, double fj) => GroundColour(face, fi, fj, out _, out _);

    /// <summary><see cref="GroundColour(int, double, double)"/>, with the dirt and rock colours of the biomes there (dug faces shade towards them).</summary>
    private Vector4 GroundColour(int face, double fi, double fj, out Vector3 dirt, out Vector3 rockCol)
    {
        _p.DirOf(face, fi, fj, out var x, out var y, out var z);
        var h = BaseAlt(x, y, z);
        Vector3 Off(double gi, double gj)
        {
            _p.DirOf(face, gi, gj, out var ax, out var ay, out var az);
            var ra = _r + BaseAlt(ax, ay, az);
            var r0 = _r + h;
            return new Vector3((float)(ax * ra - x * r0), (float)(ay * ra - y * r0), (float)(az * ra - z * r0));
        }
        var du = Off(Math.Min(fi + 1, _n), fj) - Off(Math.Max(fi - 1, 0), fj);
        var dv = Off(fi, Math.Min(fj + 1, _n)) - Off(fi, Math.Max(fj - 1, 0));
        var up = new Vector3((float)x, (float)y, (float)z);
        var cs = Math.Clamp(MathF.Abs(Vector3.Dot(Vector3.Normalize(Vector3.Cross(dv, du)), up)), 0f, 1f);
        var slope = MathF.Acos(cs) * (180f / MathF.PI);
        var surf = _p.Surface;
        var rule = slope >= surf.RockSlope ? TerrainMaterial.Rock
            : slope >= surf.DirtSlope ? TerrainMaterial.Dirt
            : surf.SandBelow is { } sb && h <= sb ? TerrainMaterial.Sand
            : TerrainMaterial.Grass;
        var local = new Vector3(MathF.Sqrt(MathF.Max(0, 1 - cs * cs)), cs, 0);
        double px = x * (_r + h), py = y * (_r + h), pz = z * (_r + h);
        // (Sean, 2026-11-23: dug ground keeps the biomes' colours, as the planetoid's drawing does: PlanetRenderer.MakePage)
        var here = _p.Biomes is { } bio ? bio.SurfaceAt(surf, x, y, z, _r, (float)h, slope, _p) : surf;
        dirt = here.Dirt;
        rockCol = here.Rock;
        _p.GroundMarks(x, y, z, h, out var wet, out var scree); // (as the drawing does: PlanetRenderer.MakePage)
        var (col, rock) = TerrainData.ColourOf(here, local, h, (byte)rule, (float)(px + py * 0.5), (float)(pz - py * 0.5), wet, scree,
            here.Strata != null ? TerrainData.StrataWarp(here, new Vector3((float)px, (float)py, (float)pz)) : 0); // (the ground shader's strata, matched: PlanetRenderer)
        if (_p.HasSeasCached)
            col = _p.SeaTint(x, y, z, h, col); // (as the drawing does: PlanetRenderer.MakePage)
        return new Vector4(col, Math.Clamp(rock, 0f, 1f));
    }
}
