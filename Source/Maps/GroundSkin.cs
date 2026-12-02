using System.Runtime.CompilerServices;

namespace CallOfSlop;

/// <summary>
/// The joined skin over dug ground, stage 1 (docs/sandbox/TERRAIN-DIGGING.md, "Every surface slopes"): every span end
/// (each top and each underside of each span) has corner heights shared with the columns beside it, the way the highest
/// top has had since the smooth tops (<see cref="GroundTops"/>). A ledge, a cave's floor and a tunnel's roof then slope
/// across columns as one surface instead of standing as level squares. Nothing is stored, sent or saved for it: it is
/// worked out from the spans alone, the same on every peer, and is the ground for drawing, collision and queries alike.
/// <para>
/// A span end's corner height is the mean of the ends of the same kind (top with top, underside with underside) that
/// stand side by side with it at the corner: their spans overlap in height and so does the air beside them, so nothing
/// solid in either column lies between the two ends. A lower top beside a column's open (highest) top takes that open
/// top's height, so a tunnel's floor runs out into the pit it opens on. The highest top keeps its own rules
/// (<see cref="GroundTops.Corner"/>: the ground as built, untouched ground pinning it). A column's ends then stay in
/// order at every corner (<see cref="Order"/>), and its middle is the span's own end, held within
/// <see cref="GroundTops.MiddleSlack"/> of its corners (<see cref="Middle"/>), so volumes and depths stay as dug.
/// </para>
/// <para>Walls between two columns (<see cref="Walls"/>) are what one column's solid leaves uncovered by the other's,
/// measured from the corner heights at both ends of their shared edge: where two surfaces share both corners the wall
/// has no height and is not drawn.</para>
/// </summary>
public static class GroundSkin
{
    /// <summary>The most span ends one column holds (<see cref="TerrainEdits.MaxSpans"/> spans).</summary>
    public const int MaxEnds = TerrainEdits.MaxSpans * 2;

    /// <summary>How close (metres) two corners of the same kind must be to count as one surface for shading.</summary>
    public const float SameSurface = 0.03f;

    /// <summary>
    /// The corner heights of every end of up to four columns at the corner they share. <paramref name="all"/> holds the
    /// columns' span ends one after another (column k's from <paramref name="off"/>[k], <paramref name="len"/>[k] of them,
    /// 0: no column there); <paramref name="use"/>[k] is false where a column keeps its own ends level (not dug, a smoothed
    /// rim's, a floating island's); <paramref name="open"/>[k] is column k's highest top at the corner
    /// (<see cref="GroundTops.Corner"/>'s). Writes <paramref name="into"/> in the same layout. The lowest end (the bottom of
    /// the lowest span, bedrock) is never a surface and stays where it is.
    /// </summary>
    public static void Corner(ReadOnlySpan<float> all, ReadOnlySpan<int> off, ReadOnlySpan<int> len, ReadOnlySpan<bool> use, ReadOnlySpan<float> open, Span<float> into)
    {
        for (var k = 0; k < 4; k++)
        {
            if (len[k] == 0)
                continue;
            var s = all.Slice(off[k], len[k]);
            var o = into.Slice(off[k], len[k]);
            s.CopyTo(o);
            if (!use[k])
                continue;
            o[^1] = open[k];
            for (var e = 1; e < s.Length - 1; e++)
            {
                float sum = s[e], openSum = 0;
                int w = 1, openN = 0;
                for (var m = 0; m < 4; m++)
                {
                    if (m == k || len[m] == 0 || !use[m])
                        continue;
                    var t = all.Slice(off[m], len[m]);
                    var f = Match(s, e, t);
                    if (f < 0)
                        continue;
                    if (f == t.Length - 1)
                    {
                        openSum += open[m]; // (another column's open top: this lower top runs out into it)
                        openN++;
                    }
                    else
                    {
                        sum += t[f];
                        w++;
                    }
                }
                o[e] = openN > 0 ? openSum / openN : sum / w;
            }
            Order(o);
        }
    }

    /// <summary>
    /// The end of column <paramref name="t"/> that stands side by side with end <paramref name="e"/> of column
    /// <paramref name="s"/> (the same kind: a top, odd, or an underside, even), or -1. Two ends stand side by side when the
    /// solid under (over) each overlaps the other's and so does the air over (under) each: at most one end of a column can.
    /// </summary>
    public static int Match(ReadOnlySpan<float> s, int e, ReadOnlySpan<float> t)
    {
        const float m = TerrainEdits.MinSpan;
        var top = (e & 1) == 1;
        // Below the end and above it, in s: solid then air for a top, air then solid for an underside.
        float below = s[e - 1], at = s[e], above = e + 1 < s.Length ? s[e + 1] : float.PositiveInfinity;
        for (var f = top ? 1 : 2; f < t.Length; f += 2)
        {
            float tBelow = t[f - 1], tAt = t[f], tAbove = f + 1 < t.Length ? t[f + 1] : float.PositiveInfinity;
            if (tAt <= below)
                continue;
            if (tAt >= above)
                break;
            if (below < tAt - m && tBelow < at - m && at < tAbove - m && tAt < above - m)
                return f;
        }
        return -1;
    }

    /// <summary>
    /// Keeps a column's ends in order at a corner: a span at least <see cref="TerrainEdits.MinSpan"/> thick (a thin span's
    /// underside never rises past its top: both go to their mean less and plus half of it), and air between spans never
    /// less than nothing (a tunnel's floor and roof may meet at a corner, pinching it shut there, but never cross). The
    /// lowest end stays put.
    /// </summary>
    public static void Order(Span<float> o)
    {
        const float m = TerrainEdits.MinSpan;
        for (var pass = 0; pass < o.Length; pass++)
        {
            var changed = false;
            for (var e = 0; e + 1 < o.Length; e++)
            {
                var gap = (e & 1) == 0 ? m : 0f; // (e even: o[e]..o[e + 1] is a span; odd: the air over it)
                if (o[e + 1] - o[e] >= gap - 1e-5f)
                    continue;
                if (e == 0)
                    o[1] = o[0] + gap;
                else
                {
                    var mid = (o[e] + o[e + 1]) * 0.5f;
                    o[e] = mid - gap * 0.5f;
                    o[e + 1] = mid + gap * 0.5f;
                }
                changed = true;
            }
            if (!changed)
                break;
        }
    }

    /// <summary>A lower end's middle: the span's own end, held within <see cref="GroundTops.MiddleSlack"/> of the mean of its corners (the first four of <paramref name="t"/>).</summary>
    public static float Middle(ReadOnlySpan<float> t, float end)
    {
        var mean = (t[0] + t[1] + t[2] + t[3]) * 0.25f;
        return Math.Clamp(end, mean - GroundTops.MiddleSlack, mean + GroundTops.MiddleSlack);
    }

    /// <summary>One piece of wall along an edge: from u0 to u1 along it, between a lower and an upper line (heights at both ends).</summary>
    public struct WallPiece
    {
        public float U0, U1, Lo0, Lo1, Hi0, Hi1;

        /// <summary>The span of the solid column the piece is on, and the span of the other column just under it (-1: none).</summary>
        public int Span, Under;
    }

    /// <summary>The most pieces one edge gives; past it the rest of an edge's wall is left out (a pathological stack of spans).</summary>
    public const int MaxPieces = 96;

    /// <summary>
    /// The wall along an edge from p (u = 0) to q (u = 1) where column a is solid and column b is not: a's span ends at
    /// both ends of the edge (<paramref name="aP"/>, <paramref name="aQ"/>, each a straight line along it) less b's.
    /// Where lines cross the edge is cut, so each piece lies between two straight lines. Returns the pieces written.
    /// </summary>
    [SkipLocalsInit] // (stack scratch, written before it is read)
    public static int Walls(ReadOnlySpan<float> aP, ReadOnlySpan<float> aQ, ReadOnlySpan<float> bP, ReadOnlySpan<float> bQ, Span<WallPiece> into)
    {
        // Where any of a's lines crosses any of b's: the edge is cut there.
        Span<float> us = stackalloc float[258]; // (more than two 16-span columns cross in practice)
        var nu = 0;
        us[nu++] = 0;
        for (var i = 0; i < aP.Length; i++)
        {
            float aLo = MathF.Min(aP[i], aQ[i]), aHi = MathF.Max(aP[i], aQ[i]);
            for (var j = 0; j < bP.Length && nu < us.Length - 1; j++)
            {
                if (MathF.Max(bP[j], bQ[j]) < aLo || MathF.Min(bP[j], bQ[j]) > aHi)
                    continue;
                float dp = aP[i] - bP[j], dq = aQ[i] - bQ[j];
                if (!(dp > 0 && dq < 0 || dp < 0 && dq > 0))
                    continue;
                var u = dp / (dp - dq);
                if (u > 1e-4f && u < 1 - 1e-4f)
                    us[nu++] = u;
            }
        }
        us[nu++] = 1;
        if (nu > 3)
            us[1..(nu - 1)].Sort();
        var n = 0;
        for (var r = 0; r + 1 < nu && n < into.Length; r++)
        {
            float u0 = us[r], u1 = us[r + 1];
            if (u1 - u0 < 1e-5f)
                continue;
            var um = (u0 + u1) * 0.5f;
            for (var k = 0; k + 1 < aP.Length && n < into.Length; k += 2)
            {
                var hi = At(aP, aQ, k + 1, um);
                // y: the line the open face starts from (a's or b's, by index; b's are offset by 1000).
                var y = k;
                var yv = At(aP, aQ, k, um);
                if (hi - yv <= 1e-6f)
                    continue;
                var under = -1;
                for (var m = 0; m + 1 < bP.Length; m += 2)
                {
                    var bHi = At(bP, bQ, m + 1, um);
                    if (bHi <= yv)
                    {
                        under = m / 2;
                        continue;
                    }
                    var bLo = At(bP, bQ, m, um);
                    if (bLo >= hi)
                        break;
                    if (bLo > yv)
                        Add(into, ref n, aP, aQ, bP, bQ, u0, u1, y, 1000 + m, k / 2, under);
                    if (bHi > yv)
                    {
                        y = 1000 + m + 1;
                        yv = bHi;
                        under = m / 2;
                    }
                    if (n >= into.Length)
                        break;
                }
                if (hi > yv && n < into.Length)
                    Add(into, ref n, aP, aQ, bP, bQ, u0, u1, y, k + 1, k / 2, under);
            }
        }
        return n;
    }

    private static float At(ReadOnlySpan<float> p, ReadOnlySpan<float> q, int i, float u) => p[i] + (q[i] - p[i]) * u;

    private static float Line(ReadOnlySpan<float> aP, ReadOnlySpan<float> aQ, ReadOnlySpan<float> bP, ReadOnlySpan<float> bQ, int id, float u) =>
        id >= 1000 ? At(bP, bQ, id - 1000, u) : At(aP, aQ, id, u);

    private static void Add(Span<WallPiece> into, ref int n, ReadOnlySpan<float> aP, ReadOnlySpan<float> aQ, ReadOnlySpan<float> bP, ReadOnlySpan<float> bQ,
        float u0, float u1, int lo, int hi, int span, int under)
    {
        float lo0 = Line(aP, aQ, bP, bQ, lo, u0), lo1 = Line(aP, aQ, bP, bQ, lo, u1);
        float hi0 = MathF.Max(Line(aP, aQ, bP, bQ, hi, u0), lo0), hi1 = MathF.Max(Line(aP, aQ, bP, bQ, hi, u1), lo1);
        if (hi0 - lo0 <= 0.001f && hi1 - lo1 <= 0.001f)
            return;
        into[n++] = new WallPiece { U0 = u0, U1 = u1, Lo0 = lo0, Lo1 = lo1, Hi0 = hi0, Hi1 = hi1, Span = span, Under = under };
    }
}
