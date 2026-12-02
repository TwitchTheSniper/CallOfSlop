using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Ground ops at scale on flat ground (docs/sandbox/TERRAIN-DIGGING.md "Bench cuts" and "Pit blocks"): the bench cut
/// (<see cref="DigKind.BenchCut"/>: a level floor cut in one op) and the pit blocks that hold the dug ground as state by block
/// (<see cref="PitBlocks"/>). PlanetEditsPits.cs does the same on a planetoid.
/// </summary>
public sealed partial class TerrainEdits
{
    /// <summary>The ground's state by block (<see cref="PitBlocks"/>): each dug block's blob, kept ready, and the bounded log.</summary>
    public readonly PitBlocks Pits = new();

    private Func<int, byte[]?>? _writeBlock;
    private Func<int, Vector3>? _blockCentre;

    /// <summary>Logs an op that changed <paramref name="changed"/> columns (none: nothing logged).</summary>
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
        BlockCells(key, out var i0, out var j0, out var i1, out var j1);
        float x = _t.OriginX + (i0 + i1 + 1) * 0.5f * _t.Cell, z = _t.OriginZ + (j0 + j1 + 1) * 0.5f * _t.Cell;
        return new Vector3(x, _t.BaseGroundTop(x, z), z);
    }

    private void BlockCells(int key, out int i0, out int j0, out int i1, out int j1)
    {
        var per = BlocksX;
        i0 = key % per * DigBlocks.Cells;
        j0 = key / per * DigBlocks.Cells;
        i1 = Math.Min(i0 + DigBlocks.Cells, _cellsX) - 1;
        j1 = Math.Min(j0 + DigBlocks.Cells, _cellsZ) - 1;
    }

    /// <summary>Block <paramref name="key"/>'s columns as they stand, as a pit block's blob (null: no dug cell in it).</summary>
    private byte[]? WriteBlock(int key)
    {
        BlockCells(key, out var i0, out var j0, out var i1, out var j1);
        if (_slot == null)
            return null;
        var any = false;
        for (var j = j0; j <= j1 && !any; j++)
        for (var i = i0; i <= i1 && !any; i++)
            any = SlotAt(i, j) != 0;
        if (!any)
            return null;
        var w = new PitBlocks.Writer(Sub, DigBlocks.Cells);
        for (var j = j0; j <= j1; j++)
        for (var i = i0; i <= i1; i++)
        {
            var slot = SlotAt(i, j);
            w.Cell(slot != 0);
            if (slot == 0)
                continue;
            for (var c = slot - 1; c < slot - 1 + Sub * Sub; c++)
                if (AsBuilt(c, i, j))
                    w.AsBuilt();
                else
                    w.Column(new ReadOnlySpan<float>(_spans[c], 0, _count[c] * 2), _fillKind[c], _fillLo[c]);
        }
        return w.Done();
    }

    /// <summary>
    /// Is column <paramref name="c"/> of cell (<paramref name="i"/>, <paramref name="j"/>) still the map's own ground, as <see cref="Touch"/> made it:
    /// one span from bedrock to its top as built, no fill, in a cell with no cave (whose ground is two spans)? Reads no terrain query: those
    /// answer from the dug columns.
    /// </summary>
    private bool AsBuilt(int c, int i, int j)
    {
        if (_count[c] != 1 || _fillKind[c] != 0 || _spans[c][0] != float.NegativeInfinity || _spans[c][1] != _orig[c])
            return false;
        return _t.Voids is not { } v || v.Kinds[j * _cellsX + i] != TerrainVoids.Cave;
    }

    /// <summary>Applies a pit block: its cells' columns set to the blob's (logged). Returns the columns set (0: a blob this ground can't read).</summary>
    private int ApplyPitBlock(in DigOp op)
    {
        var r = PitBlocks.Reader.Open(op.Blob);
        if (r == null || r.Sub != Sub || r.Cells != DigBlocks.Cells || op.Key < 0 || op.Key >= BlocksX * ((_cellsZ + DigBlocks.Cells - 1) / DigBlocks.Cells))
        {
            Console.WriteLine($"[dig] REFUSED pit block {op.Key}: its blob isn't one this ground reads");
            return 0;
        }
        BlockCells(op.Key, out var i0, out var j0, out var i1, out var j1);
        Span<float> s = stackalloc float[(MaxSpans + 1) * 2];
        var set = 0;
        try
        {
            for (var j = j0; j <= j1; j++)
            for (var i = i0; i <= i1; i++)
            {
                if (!r.Cell())
                    continue;
                var first = Touch(i, j);
                for (var c = first; c < first + Sub * Sub; c++)
                {
                    var n = r.Column(s, out var fk, out var flo);
                    if (n < 0)
                        throw new EndOfStreamException();
                    if (n == 0)
                        (n, s[0], s[1]) = (1, float.NegativeInfinity, _orig[c]); // (as built: AsBuilt)
                    if (_spans[c].Length < n * 2)
                        _spans[c] = new float[n * 2];
                    s[..(n * 2)].CopyTo(_spans[c]);
                    _count[c] = n;
                    LowerRoom(c); // (the skin's room is made with the spans, so a query never allocates)
                    _fillKind[c] = fk;
                    _fillLo[c] = flo;
                    Highest = MathF.Max(Highest, s[n * 2 - 1]);
                    set++;
                }
            }
        }
        catch (EndOfStreamException)
        {
            Console.WriteLine($"[dig] REFUSED pit block {op.Key}: its blob is cut short (the cells read stay as read)");
        }
        Span<int> was = stackalloc int[9];
        var per = BlocksX;
        int bx = op.Key % per, bz = op.Key / per, rows = (_cellsZ + DigBlocks.Cells - 1) / DigBlocks.Cells;
        for (var q = 0; q < 9; q++)
            was[q] = Near(q, out var k) ? Blocks.Version(k) : 0;
        Bump(i0 - 1, j0 - 1, i1 + 1, j1 + 1);
        for (var q = 0; q < 9; q++)
            if (q != 4 && Near(q, out var k))
                Pits.Keep(k, was[q], Blocks.Version(k)); // (the blocks beside it are drawn again, their columns are as they were)
        bool Near(int q, out int k)
        {
            int x = bx + q % 3 - 1, z = bz + q / 3 - 1;
            k = z * per + x;
            return x >= 0 && x < per && z >= 0 && z < rows;
        }
        Pits.Log(Log, in op);
        Pits.Took(op.Key, Blocks.Version(op.Key), op.Blob);
        return Math.Max(set, 1);
    }

    // ---- Bench cuts ---------------------------------------------------------------------------------------------

    /// <summary>The columns a bench cut can reach and its run (level length). False when it isn't one this game makes.</summary>
    private bool BenchBox(in DigOp op, out int ci0, out int ci1, out int cj0, out int cj1)
    {
        ci0 = ci1 = cj0 = cj1 = 0;
        float ex = op.To.X - op.At.X, ez = op.To.Z - op.At.Z;
        if (!GroundShape.BenchFits(in op, MathF.Sqrt(ex * ex + ez * ez), op.To.Y - op.At.Y))
            return false;
        var r = op.Radius;
        ci0 = Math.Max((int)MathF.Floor((MathF.Min(op.At.X, op.To.X) - r - _t.OriginX) / Size), 0);
        ci1 = Math.Min((int)MathF.Floor((MathF.Max(op.At.X, op.To.X) + r - _t.OriginX) / Size), ColsX - 1);
        cj0 = Math.Max((int)MathF.Floor((MathF.Min(op.At.Z, op.To.Z) - r - _t.OriginZ) / Size), 0);
        cj1 = Math.Min((int)MathF.Floor((MathF.Max(op.At.Z, op.To.Z) + r - _t.OriginZ) / Size), ColsZ - 1);
        return ci0 <= ci1 && cj0 <= cj1;
    }

    /// <summary>Is column (ci, cj)'s middle inside a bench cut's box (square ends; a point's box is a square)? Products and compares only.</summary>
    private bool InBench(in DigOp op, int ci, int cj)
    {
        float x = _t.OriginX + (ci + 0.5f) * Size - op.At.X, z = _t.OriginZ + (cj + 0.5f) * Size - op.At.Z;
        float ex = op.To.X - op.At.X, ez = op.To.Z - op.At.Z;
        var len2 = ex * ex + ez * ez;
        var r = op.Radius;
        if (len2 < 1e-6f)
            return MathF.Abs(x) < r && MathF.Abs(z) < r;
        var along = x * ex + z * ez;
        if (along < 0 || along > len2)
            return false;
        var cross = x * ez - z * ex;
        return cross * cross < r * r * len2;
    }

    private int ApplyBench(in DigOp op)
    {
        if (!BenchBox(in op, out var ci0, out var ci1, out var cj0, out var cj1))
            return 0;
        var floor = MathF.Max(op.At.Y, Bedrock);
        int changed = 0, bi0 = int.MaxValue, bj0 = int.MaxValue, bi1 = -1, bj1 = -1;
        for (var cj = cj0; cj <= cj1; cj++)
        for (var ci = ci0; ci <= ci1; ci++)
        {
            if (!InBench(in op, ci, cj))
                continue;
            var col = Col(ci, cj);
            if (col < 0)
            {
                if (floor >= _t.BaseGroundTop(_t.OriginX + (ci + 0.5f) * Size, _t.OriginZ + (cj + 0.5f) * Size))
                    continue; // (only touch a cell the cut really reaches)
                col = Touch(ci / Sub, cj / Sub) + cj % Sub * Sub + ci % Sub;
            }
            var hi = RoofTop(new ReadOnlySpan<float>(_spans[col], 0, _count[col] * 2), op.To.Y, MinRoof);
            if (!Subtract(col, floor, hi))
                continue;
            changed++;
            TouchBeside(ci, cj);
            (bi0, bj0, bi1, bj1) = (Math.Min(bi0, ci), Math.Min(bj0, cj), Math.Max(bi1, ci), Math.Max(bj1, cj));
        }
        if (changed > 0)
            Bump(bi0 / Sub - 1, bj0 / Sub - 1, bi1 / Sub + 1, bj1 / Sub + 1);
        return changed;
    }

    /// <summary>What a bench cut would take out (cubic metres, by kind), as <see cref="Measure"/>.</summary>
    private float MeasureBench(in DigOp op, ReadOnlySpan<GroundKind> surfaceGives, float stoneDepth, Span<float> byKind)
    {
        if (!BenchBox(in op, out var ci0, out var ci1, out var cj0, out var cj1))
            return 0;
        var floor = MathF.Max(op.At.Y, Bedrock);
        Span<float> s = stackalloc float[(MaxSpans + 1) * 2];
        Span<float> s2 = stackalloc float[(MaxSpans + 1) * 2];
        var total = 0f;
        for (var cj = cj0; cj <= cj1; cj++)
        for (var ci = ci0; ci <= ci1; ci++)
            if (InBench(in op, ci, cj))
                total += CutVolume(ci, cj, floor, RoofTop(ColumnNow(ci, cj, s), op.To.Y, MinRoof), surfaceGives, stoneDepth, byKind, s2);
        return total;
    }

    /// <summary>
    /// A digest of the ground's state: every dug cell (by its place, not the order it was dug) and its columns' spans and fills bit for bit.
    /// Equal on peers whose ground is the same, whatever their logs (a joiner's folded replay against the server's ops).
    /// </summary>
    public ulong StateDigest()
    {
        var cells = new List<int>(_touchedCells);
        cells.Sort();
        var h = 14695981039346656037UL;
        foreach (var k in cells)
        {
            var first = SlotAt(k % _cellsX, k / _cellsX) - 1;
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
