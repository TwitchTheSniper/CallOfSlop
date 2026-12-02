using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Ground ops at scale on a planetoid (TerrainEditsPits.cs on flat ground; docs/sandbox/TERRAIN-DIGGING.md "Bench cuts" and "Pit blocks"):
/// a bench cut's floor and top are altitudes, its box laid along the sphere, and a pit block is one face's drawing block.
/// </summary>
public sealed partial class PlanetEdits
{
    /// <summary>The ground's state by block (<see cref="PitBlocks"/>): each dug block's blob, kept ready, and the bounded log.</summary>
    public readonly PitBlocks Pits = new();

    private Func<int, byte[]?>? _writeBlock;
    private Func<int, Vector3>? _blockCentre;

    private int Logged(int changed, in DigOp op)
    {
        if (changed <= 0)
            return 0;
        Pits.Log(Log, in op);
        return changed;
    }

    /// <inheritdoc cref="IDigGround.Applied"/>
    public long Applied => Pits.Applied;

    /// <inheritdoc cref="IDigGround.State"/>
    public void State(List<DigOp> into, Vector3 near) => Pits.State(Blocks, _writeBlock ??= WriteBlock, _blockCentre ??= BlockCentre, near, into);

    /// <inheritdoc cref="IDigGround.Upkeep"/>
    public int Upkeep() => Pits.Upkeep(Blocks, _writeBlock ??= WriteBlock);

    private Vector3 BlockCentre(int key)
    {
        BlockOf(key, out var face, out var i0, out var j0);
        _p.DirOf(face, Math.Min(i0 + DigBlocks.Cells * 0.5, _n), Math.Min(j0 + DigBlocks.Cells * 0.5, _n), out var x, out var y, out var z);
        return _p.Center + new Vector3((float)x, (float)y, (float)z) * (float)_r;
    }

    /// <summary>Block <paramref name="key"/>'s columns as they stand, as a pit block's blob (null: no dug cell in it).</summary>
    private byte[]? WriteBlock(int key)
    {
        BlockOf(key, out var face, out var i0, out var j0);
        if (_slot == null)
            return null;
        var any = false;
        for (var j = j0; j < Math.Min(j0 + DigBlocks.Cells, _n) && !any; j++)
        for (var i = i0; i < Math.Min(i0 + DigBlocks.Cells, _n) && !any; i++)
            any = SlotAt(face, i, j) != 0;
        if (!any)
            return null;
        var w = new PitBlocks.Writer(Sub, DigBlocks.Cells);
        for (var j = j0; j < Math.Min(j0 + DigBlocks.Cells, _n); j++)
        for (var i = i0; i < Math.Min(i0 + DigBlocks.Cells, _n); i++)
        {
            var slot = SlotAt(face, i, j);
            w.Cell(slot != 0);
            if (slot == 0)
                continue;
            for (var c = slot - 1; c < slot - 1 + Sub * Sub; c++)
                if (_count[c] == 1 && _fillKind[c] == 0 && _spans[c][0] == float.NegativeInfinity && _spans[c][1] == _orig[c])
                    w.AsBuilt(); // (as Touch made it)
                else
                    w.Column(new ReadOnlySpan<float>(_spans[c], 0, _count[c] * 2), _fillKind[c], _fillLo[c]);
        }
        return w.Done();
    }

    private int ApplyPitBlock(in DigOp op)
    {
        var r = PitBlocks.Reader.Open(op.Blob);
        var per = BlocksPerSide;
        if (r == null || r.Sub != Sub || r.Cells != DigBlocks.Cells || op.Key < 0 || op.Key >= 6 * per * per)
        {
            Console.WriteLine($"[dig] REFUSED pit block {op.Key}: its blob isn't one this planetoid reads");
            return 0;
        }
        BlockOf(op.Key, out var face, out var i0, out var j0);
        int i1 = Math.Min(i0 + DigBlocks.Cells, _n) - 1, j1 = Math.Min(j0 + DigBlocks.Cells, _n) - 1;
        Span<float> s = stackalloc float[(MaxSpans + 1) * 2];
        var set = 0;
        try
        {
            for (var j = j0; j <= j1; j++)
            for (var i = i0; i <= i1; i++)
            {
                if (!r.Cell())
                    continue;
                var first = Touch(face, i, j);
                for (var c = first; c < first + Sub * Sub; c++)
                {
                    var n = r.Column(s, out var fk, out var flo);
                    if (n < 0)
                        throw new EndOfStreamException();
                    if (n == 0)
                        (n, s[0], s[1]) = (1, float.NegativeInfinity, _orig[c]); // (as built, as Touch makes it)
                    if (_spans[c].Length < n * 2)
                        _spans[c] = new float[n * 2];
                    s[..(n * 2)].CopyTo(_spans[c]);
                    _count[c] = n;
                    LowerRoom(c); // (the skin's room is made with the spans, so a query never allocates)
                    _fillKind[c] = fk;
                    _fillLo[c] = flo;
                    MaxRise = MathF.Max(MaxRise, s[n * 2 - 1] - _orig[c]);
                    if (s[1] <= _inner)
                        OpenToCavity = true;
                    set++;
                }
            }
        }
        catch (EndOfStreamException)
        {
            Console.WriteLine($"[dig] REFUSED pit block {op.Key}: its blob is cut short (the cells read stay as read)");
        }
        Span<int> was = stackalloc int[9];
        var bx = i0 / DigBlocks.Cells;
        var bz = j0 / DigBlocks.Cells;
        for (var q = 0; q < 9; q++)
            was[q] = Near(q, out var k) ? Blocks.Version(k) : 0;
        Bump(face, i0 - 1, j0 - 1, i1 + 1, j1 + 1);
        for (var q = 0; q < 9; q++)
            if (q != 4 && Near(q, out var k))
                Pits.Keep(k, was[q], Blocks.Version(k)); // (the blocks beside it on its face are drawn again, their columns are as they were)
        bool Near(int q, out int k)
        {
            int x = bx + q % 3 - 1, z = bz + q / 3 - 1;
            k = (face * per + z) * per + x;
            return x >= 0 && x < per && z >= 0 && z < per;
        }
        Pits.Log(Log, in op);
        Pits.Took(op.Key, Blocks.Version(op.Key), op.Blob);
        return Math.Max(set, 1);
    }

    // ---- Bench cuts -------------------------------------------------------------------------------------------------

    /// <summary>
    /// A bench cut's ends on its floor's sphere (relative to the centre), its floor and top altitudes, and the centre and reach its
    /// footprint is looked for in. False when it isn't one this game makes.
    /// </summary>
    private bool BenchEnds(in DigOp op, out Vector3 a, out Vector3 b, out float floor, out float top, out Vector3 centre, out float reach)
    {
        var pa = op.At - _p.Center;
        var pb = op.To - _p.Center;
        floor = pa.Length() - (float)_r;
        top = pb.Length() - (float)_r;
        var mid = (float)_r + floor;
        a = pa.LengthSquared() > 1e-6f ? Vector3.Normalize(pa) * mid : pa;
        b = pb.LengthSquared() > 1e-6f ? Vector3.Normalize(pb) * mid : pb;
        centre = _p.Center + (a + b) * 0.5f;
        reach = Vector3.Distance(a, b) * 0.5f + op.Radius + 0.5f;
        return GroundShape.BenchFits(in op, Vector3.Distance(a, b), top - floor);
    }

    /// <summary>Is a column (its middle's unit direction <paramref name="d"/>) inside a bench cut's box, laid on the floor's sphere?</summary>
    private static bool InBench(Vector3 d, Vector3 a, Vector3 b, float mid, float r)
    {
        var p = d * mid;
        var e = b - a;
        var len2 = e.LengthSquared();
        if (len2 < 1e-6f)
        {
            return MaxAcross(p - a, a, r);
        }
        var along = Vector3.Dot(p - a, e);
        if (along < 0 || along > len2)
            return false;
        var x = a + e * (along / len2);
        var xl = x.Length();
        var lateral = xl > 1e-3f ? p - x * (mid / xl) : p - x; // (the run's point put on the sphere: the chord's sag isn't width)
        return lateral.LengthSquared() < r * r;

        static bool MaxAcross(Vector3 off, Vector3 up, float r)
        {
            // A point's box is a square on the ground: two axes across the up, each within the half-width.
            var u = Vector3.Normalize(up);
            var t1 = Vector3.Normalize(Vector3.Cross(u, MathF.Abs(u.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ));
            var t2 = Vector3.Cross(u, t1);
            return MathF.Abs(Vector3.Dot(off, t1)) < r && MathF.Abs(Vector3.Dot(off, t2)) < r;
        }
    }

    private int ApplyBench(in DigOp op)
    {
        if (!BenchEnds(in op, out var a, out var b, out var floor, out var top, out var centre, out var reach))
            return 0;
        var lo = MathF.Max(floor, Bedrock);
        var mid = (float)_r + floor;
        Span<int> box = stackalloc int[6 * 4];
        var changed = 0;
        for (var f = 0; f < 6; f++)
        {
            (box[f * 4], box[f * 4 + 1], box[f * 4 + 2], box[f * 4 + 3]) = (int.MaxValue, int.MaxValue, -1, -1);
            if (!Footprint(centre, reach, f, out var ci0, out var ci1, out var cj0, out var cj1))
                continue;
            for (var cj = cj0; cj <= cj1; cj++)
            for (var ci = ci0; ci <= ci1; ci++)
            {
                ColDir(f, ci, cj, out var dx, out var dy, out var dz);
                if (!InBench(new Vector3((float)dx, (float)dy, (float)dz), a, b, mid, op.Radius))
                    continue;
                var col = Col(f, ci, cj);
                if (col < 0)
                {
                    if (lo >= BaseTop(f, ci, cj))
                        continue; // (only touch a cell the cut really reaches)
                    col = Touch(f, ci / Sub, cj / Sub) + cj % Sub * Sub + ci % Sub;
                }
                var hi = TerrainEdits.RoofTop(new ReadOnlySpan<float>(_spans[col], 0, _count[col] * 2), top, TerrainEdits.MinRoof);
                if (!Subtract(col, lo, hi))
                    continue;
                changed++;
                TouchBeside(f, ci, cj);
                box[f * 4] = Math.Min(box[f * 4], ci);
                box[f * 4 + 1] = Math.Min(box[f * 4 + 1], cj);
                box[f * 4 + 2] = Math.Max(box[f * 4 + 2], ci);
                box[f * 4 + 3] = Math.Max(box[f * 4 + 3], cj);
            }
        }
        for (var f = 0; f < 6; f++)
            if (box[f * 4 + 2] >= 0)
                Bump(f, box[f * 4] / Sub - 1, box[f * 4 + 1] / Sub - 1, box[f * 4 + 2] / Sub + 1, box[f * 4 + 3] / Sub + 1);
        return changed;
    }

    private float MeasureBench(in DigOp op, ReadOnlySpan<GroundKind> surfaceGives, float stoneDepth, Span<float> byKind)
    {
        if (!BenchEnds(in op, out var a, out var b, out var floor, out var top, out var centre, out var reach))
            return 0;
        var lo = MathF.Max(floor, Bedrock);
        var mid = (float)_r + floor;
        Span<float> s = stackalloc float[(MaxSpans + 1) * 2];
        Span<float> s2 = stackalloc float[(MaxSpans + 1) * 2];
        var total = 0f;
        for (var f = 0; f < 6; f++)
        {
            if (!Footprint(centre, reach, f, out var ci0, out var ci1, out var cj0, out var cj1))
                continue;
            for (var cj = cj0; cj <= cj1; cj++)
            for (var ci = ci0; ci <= ci1; ci++)
            {
                ColDir(f, ci, cj, out var dx, out var dy, out var dz);
                if (InBench(new Vector3((float)dx, (float)dy, (float)dz), a, b, mid, op.Radius))
                    total += CutVolume(f, ci, cj, lo, TerrainEdits.RoofTop(ColumnNow(f, ci, cj, s), top, TerrainEdits.MinRoof), surfaceGives, stoneDepth, byKind, s2);
            }
        }
        return total;
    }

    /// <summary>A digest of the ground's state by place (<see cref="TerrainEdits.StateDigest"/>): equal on peers with the same ground, whatever their logs.</summary>
    public ulong StateDigest()
    {
        var cells = new List<int>(_touchedCells);
        cells.Sort();
        var h = 14695981039346656037UL;
        foreach (var k in cells)
        {
            var face = k / (_n * _n);
            var rest = k - face * _n * _n;
            var first = SlotAt(face, rest % _n, rest / _n) - 1;
            h = (h ^ (uint)k) * 1099511628211UL;
            for (var c = first; c < first + Sub * Sub; c++)
            {
                h = (h ^ (uint)_count[c] ^ ((uint)_fillKind[c] << 8)) * 1099511628211UL;
                if (_fillKind[c] != 0)
                    h = (h ^ BitConverter.SingleToUInt32Bits(_fillLo[c])) * 1099511628211UL;
                for (var q = 0; q < _count[c] * 2; q++)
                    h = (h ^ BitConverter.SingleToUInt32Bits(_spans[c][q])) * 1099511628211UL;
            }
        }
        return h;
    }
}
