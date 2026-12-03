using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Bores on a planetoid (<see cref="DigKind.Bore"/>, <see cref="GroundBore"/>, docs/sandbox/TERRAIN-DIGGING.md "Bores"): each radial column
/// (a line out from the centre) loses the part of it inside the bore, as altitudes, down to bedrock at most. "Down" is towards the centre, so
/// a shaft is radial and a flat floor lies level with the ground's up at the bore's middle. Across a cube face's seam the bore cuts both
/// faces' columns. TerrainEditsBore.cs does the same on flat ground.
/// </summary>
public sealed partial class PlanetEdits
{
    /// <summary>The bore relative to the centre (false: not one this game makes), and the middle and reach its footprint is looked for in.</summary>
    private bool BoreOf(in DigOp op, out GroundBore bore, out Vector3 middle, out float reach)
    {
        var mid = (op.At + op.To) * 0.5f - _p.Center;
        var up = mid.LengthSquared() > 1e-6f ? Vector3.Normalize(mid) : Vector3.UnitY;
        middle = _p.Center + mid;
        reach = 0;
        if (!GroundBore.Make(in op, _p.Center, up, out bore))
            return false;
        reach = bore.Reach + 0.5f;
        return true;
    }

    /// <summary>The altitudes column (face, ci, cj)'s line is inside the bore (bedrock under it), false when it misses or only grazes it.</summary>
    private bool BoreSpan(in GroundBore bore, int f, int ci, int cj, out float lo, out float hi)
    {
        lo = hi = 0;
        ColDir(f, ci, cj, out var dx, out var dy, out var dz);
        if (!bore.Cut(0, 0, 0, dx, dy, dz, out var s0, out var s1) || s1 <= 0)
            return false;
        lo = (float)Math.Max(s0 - _r, Bedrock);
        hi = (float)(s1 - _r);
        return hi - lo >= MinSpan;
    }

    private int ApplyBore(in DigOp op)
    {
        if (!BoreOf(in op, out var bore, out var middle, out var reach))
            return 0;
        Span<int> box = stackalloc int[6 * 4];
        var changed = 0;
        for (var f = 0; f < 6; f++)
        {
            (box[f * 4], box[f * 4 + 1], box[f * 4 + 2], box[f * 4 + 3]) = (int.MaxValue, int.MaxValue, -1, -1);
            if (!Footprint(middle, reach, f, out var ci0, out var ci1, out var cj0, out var cj1))
                continue;
            for (var cj = cj0; cj <= cj1; cj++)
            for (var ci = ci0; ci <= ci1; ci++)
            {
                if (!BoreSpan(in bore, f, ci, cj, out var lo, out var hi))
                    continue;
                var col = Col(f, ci, cj);
                if (col < 0)
                {
                    if (lo >= BaseTop(f, ci, cj))
                        continue; // (only touch a cell the bore really reaches)
                    col = Touch(f, ci / Sub, cj / Sub) + cj % Sub * Sub + ci % Sub;
                }
                if (!bore.Held)
                    hi = TerrainEdits.RoofTop(new ReadOnlySpan<float>(_spans[col], 0, _count[col] * 2), hi, TerrainEdits.MinRoof);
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

    /// <summary>What a bore would take out (cubic metres, by kind), as <see cref="TerrainEdits.Measure"/>.</summary>
    private float MeasureBore(in DigOp op, ReadOnlySpan<GroundKind> surfaceGives, float stoneDepth, Span<float> byKind)
    {
        if (!BoreOf(in op, out var bore, out var middle, out var reach))
            return 0;
        Span<float> s = stackalloc float[(MaxSpans + 1) * 2];
        Span<float> s2 = stackalloc float[(MaxSpans + 1) * 2];
        var total = 0f;
        for (var f = 0; f < 6; f++)
        {
            if (!Footprint(middle, reach, f, out var ci0, out var ci1, out var cj0, out var cj1))
                continue;
            for (var cj = cj0; cj <= cj1; cj++)
            for (var ci = ci0; ci <= ci1; ci++)
            {
                if (!BoreSpan(in bore, f, ci, cj, out var lo, out var hi))
                    continue;
                if (!bore.Held)
                    hi = TerrainEdits.RoofTop(ColumnNow(f, ci, cj, s), hi, TerrainEdits.MinRoof);
                total += CutVolume(f, ci, cj, lo, hi, surfaceGives, stoneDepth, byKind, s2);
            }
        }
        return total;
    }
}
