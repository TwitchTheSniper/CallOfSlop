using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Bores on flat ground (<see cref="DigKind.Bore"/>, <see cref="GroundBore"/>, docs/sandbox/TERRAIN-DIGGING.md "Bores"): each vertical column
/// loses the part of it inside the bore, down to bedrock at most, and an unheld bore's thin roof falls in. PlanetEditsBore.cs does the same
/// on a planetoid's radial columns.
/// </summary>
public sealed partial class TerrainEdits
{
    /// <summary>The bore and the columns it can reach. False when it isn't one this game makes.</summary>
    private bool BoreBox(in DigOp op, out GroundBore bore, out int ci0, out int ci1, out int cj0, out int cj1)
    {
        ci0 = ci1 = cj0 = cj1 = 0;
        if (!GroundBore.Make(in op, Vector3.Zero, Vector3.UnitY, out bore))
            return false;
        var r = op.Radius;
        ci0 = Math.Max((int)MathF.Floor((MathF.Min(op.At.X, op.To.X) - r - _t.OriginX) / Size), 0);
        ci1 = Math.Min((int)MathF.Floor((MathF.Max(op.At.X, op.To.X) + r - _t.OriginX) / Size), ColsX - 1);
        cj0 = Math.Max((int)MathF.Floor((MathF.Min(op.At.Z, op.To.Z) - r - _t.OriginZ) / Size), 0);
        cj1 = Math.Min((int)MathF.Floor((MathF.Max(op.At.Z, op.To.Z) + r - _t.OriginZ) / Size), ColsZ - 1);
        return ci0 <= ci1 && cj0 <= cj1;
    }

    /// <summary>The heights column (ci, cj)'s middle line is inside the bore (bedrock under it), false when it misses or only grazes it.</summary>
    private bool BoreSpan(in GroundBore bore, int ci, int cj, out float lo, out float hi)
    {
        double x = _t.OriginX + (ci + 0.5) * Size, z = _t.OriginZ + (cj + 0.5) * Size;
        lo = hi = 0;
        if (!bore.Cut(x, 0, z, 0, 1, 0, out var s0, out var s1))
            return false;
        lo = MathF.Max((float)s0, Bedrock);
        hi = (float)s1;
        return hi - lo >= MinSpan;
    }

    private int ApplyBore(in DigOp op)
    {
        if (!BoreBox(in op, out var bore, out var ci0, out var ci1, out var cj0, out var cj1))
            return 0;
        int changed = 0, bi0 = int.MaxValue, bj0 = int.MaxValue, bi1 = -1, bj1 = -1;
        for (var cj = cj0; cj <= cj1; cj++)
        for (var ci = ci0; ci <= ci1; ci++)
        {
            if (!BoreSpan(in bore, ci, cj, out var lo, out var hi))
                continue;
            var col = Col(ci, cj);
            if (col < 0)
            {
                if (lo >= _t.BaseGroundTop(_t.OriginX + (ci + 0.5f) * Size, _t.OriginZ + (cj + 0.5f) * Size))
                    continue; // (only touch a cell the bore really reaches)
                col = Touch(ci / Sub, cj / Sub) + cj % Sub * Sub + ci % Sub;
            }
            if (!bore.Held)
                hi = RoofTop(new ReadOnlySpan<float>(_spans[col], 0, _count[col] * 2), hi, MinRoof);
            if (!Subtract(col, lo, hi))
                continue;
            changed++;
            TouchBeside(ci, cj);
            (bi0, bj0, bi1, bj1) = (Math.Min(bi0, ci), Math.Min(bj0, cj), Math.Max(bi1, ci), Math.Max(bj1, cj));
        }
        if (changed > 0)
            Bump(bi0 / Sub - 1, bj0 / Sub - 1, bi1 / Sub + 1, bj1 / Sub + 1);
        return changed;
    }

    /// <summary>What a bore would take out (cubic metres, by kind), as <see cref="Measure"/>.</summary>
    private float MeasureBore(in DigOp op, ReadOnlySpan<GroundKind> surfaceGives, float stoneDepth, Span<float> byKind)
    {
        if (!BoreBox(in op, out var bore, out var ci0, out var ci1, out var cj0, out var cj1))
            return 0;
        Span<float> s = stackalloc float[(MaxSpans + 1) * 2];
        Span<float> s2 = stackalloc float[(MaxSpans + 1) * 2];
        var total = 0f;
        for (var cj = cj0; cj <= cj1; cj++)
        for (var ci = ci0; ci <= ci1; ci++)
        {
            if (!BoreSpan(in bore, ci, cj, out var lo, out var hi))
                continue;
            if (!bore.Held)
                hi = RoofTop(ColumnNow(ci, cj, s), hi, MinRoof);
            total += CutVolume(ci, cj, lo, hi, surfaceGives, stoneDepth, byKind, s2);
        }
        return total;
    }
}
