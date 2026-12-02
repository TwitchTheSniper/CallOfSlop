namespace CallOfSlop;

/// <summary>
/// Laid ground in a dug column, by kind (a material per span: docs/sandbox/TERRAIN-DIGGING.md "Material per span"). A column keeps a short
/// list of bands, each (bottom, top, <see cref="GroundKind"/>), lowest first and never overlapping: the ground a fill laid there, by what it
/// was made of. Ground outside every band is the column's own (the map's ground, read by its depth). A fill adds a band for each stretch
/// of air it closed; a dig cuts its interval out of the bands, so a band only ever covers solid ground. So stone laid under dirt digs back
/// as stone, and a heap of sand tipped on a dirt fill keeps both. Shared by flat ground (<see cref="TerrainEdits"/>) and planetoids
/// (<see cref="PlanetEdits"/>), the same maths on every peer.
/// </summary>
public static class FillBands
{
    /// <summary>Most bands a column keeps; past it the thinnest goes (its ground reads as the column's own).</summary>
    public const int Max = 8;

    /// <summary>Floats a band takes: bottom, top, kind.</summary>
    public const int Stride = 3;

    /// <summary>A height this close to a band's end (metres) still reads as that band (a face drawn at the end itself).</summary>
    public const float Touching = 0.01f;

    // Room for the work: the bands kept, plus a band and a split for each stretch of air a fill can close (MaxSpans + 1).
    private const int Room = (Max + 2 * (TerrainEdits.MaxSpans + 2)) * Stride;

    /// <summary>The kind of laid ground at height <paramref name="y"/> (a <see cref="GroundKind"/>), or -1 where the column's own ground is.</summary>
    public static int KindAt(ReadOnlySpan<float> bands, float y)
    {
        for (var k = 0; k < bands.Length; k += Stride)
            if (y >= bands[k] - Touching && y <= bands[k + 1] + Touching)
                return (int)bands[k + 2];
        return -1;
    }

    /// <summary>How much of [<paramref name="a"/>, <paramref name="b"/>] is laid ground (metres).</summary>
    public static float Overlap(ReadOnlySpan<float> bands, float a, float b)
    {
        var sum = 0f;
        for (var k = 0; k < bands.Length; k += Stride)
            sum += MathF.Max(MathF.Min(b, bands[k + 1]) - MathF.Max(a, bands[k]), 0);
        return sum;
    }

    /// <summary>
    /// Adds the laid ground in [<paramref name="a"/>, <paramref name="b"/>] to <paramref name="byKind"/> and to <paramref name="loose"/> (what digs as
    /// loose ground: GroundHardness.cs) by kind, times <paramref name="area"/>. Returns the metres laid.
    /// </summary>
    public static float Take(ReadOnlySpan<float> bands, float a, float b, Span<float> byKind, Span<float> loose, float area)
    {
        var sum = 0f;
        for (var k = 0; k < bands.Length; k += Stride)
        {
            var d = MathF.Max(MathF.Min(b, bands[k + 1]) - MathF.Max(a, bands[k]), 0);
            if (d <= 0)
                continue;
            sum += d;
            byKind[(int)bands[k + 2]] += d * area;
            loose[(int)bands[k + 2]] += d * area;
        }
        return sum;
    }

    /// <summary>
    /// A dig took [<paramref name="lo"/>, <paramref name="hi"/>] out of the column: <paramref name="bands"/> with it cut out, into
    /// <paramref name="o"/> (room for <see cref="Max"/> bands). Returns the floats written.
    /// </summary>
    public static int Cut(ReadOnlySpan<float> bands, float lo, float hi, Span<float> o)
    {
        Span<float> t = stackalloc float[Room];
        bands.CopyTo(t);
        var n = CutOut(t, bands.Length, lo, hi);
        return Finish(t, n, o);
    }

    /// <summary>
    /// A fill of kind <paramref name="kind"/> over [<paramref name="lo"/>, <paramref name="hi"/>] went into a column whose spans were
    /// <paramref name="before"/>: every stretch of air it closed becomes a band of that kind (over what a band said was there), into
    /// <paramref name="o"/> (room for <see cref="Max"/> bands). Returns the floats written.
    /// </summary>
    public static int Lay(ReadOnlySpan<float> bands, ReadOnlySpan<float> before, float lo, float hi, GroundKind kind, Span<float> o)
    {
        Span<float> t = stackalloc float[Room];
        bands.CopyTo(t);
        var n = bands.Length;
        var spans = before.Length / 2;
        for (var k = 0; k < spans; k++)
        {
            // The air over span k: up to the next span's bottom (over the top span, for ever).
            var a = MathF.Max(before[2 * k + 1], lo);
            var b = MathF.Min(k + 1 < spans ? before[2 * k + 2] : float.PositiveInfinity, hi);
            if (b - a <= 0)
                continue;
            n = CutOut(t, n, a, b);
            t[n] = a;
            t[n + 1] = b;
            t[n + 2] = (float)kind;
            n += Stride;
        }
        return Finish(t, n, o);
    }

    /// <summary>Bands from a pit block of layout 1 or 2 (one fill, from <paramref name="fillLo"/> up): one band up to the column's top.</summary>
    public static int FromOldLayout(byte fillKind, float fillLo, ReadOnlySpan<float> spans, Span<float> o)
    {
        if (fillKind == 0 || spans.Length < 2 || spans[^1] <= fillLo)
            return 0;
        o[0] = fillLo;
        o[1] = spans[^1];
        o[2] = fillKind - 1;
        return Stride;
    }

    /// <summary>A hash of the bands bit for bit (equal on peers that applied the same ops).</summary>
    public static ulong Hash(ulong h, ReadOnlySpan<float> bands)
    {
        h = (h ^ (uint)(bands.Length / Stride) << 8) * 1099511628211UL;
        foreach (var f in bands)
            h = (h ^ BitConverter.SingleToUInt32Bits(f)) * 1099511628211UL;
        return h;
    }

    // Takes [lo, hi] out of the first n floats of t (a band can split in two: t has room). Returns the floats left.
    private static int CutOut(Span<float> t, int n, float lo, float hi)
    {
        var m = n;
        for (var k = 0; k < n; k += Stride)
        {
            float b = t[k], e = t[k + 1];
            if (e <= lo || b >= hi)
                continue;
            if (b < lo && e > hi)
            {
                t[k + 1] = lo; // (the lower piece stays here, the upper goes on the end)
                t[m] = hi;
                t[m + 1] = e;
                t[m + 2] = t[k + 2];
                m += Stride;
            }
            else if (b < lo)
                t[k + 1] = lo;
            else if (e > hi)
                t[k] = hi;
            else
                t[k + 1] = t[k]; // (all of it: emptied, dropped by Finish)
        }
        return m;
    }

    // Drops slivers, sorts by bottom, joins touching bands of a kind and keeps at most Max (the thinnest go): into o.
    private static int Finish(Span<float> t, int n, Span<float> o)
    {
        var m = 0;
        for (var k = 0; k < n; k += Stride)
            if (t[k + 1] - t[k] >= TerrainEdits.MinSpan)
            {
                t[m] = t[k];
                t[m + 1] = t[k + 1];
                t[m + 2] = t[k + 2];
                m += Stride;
            }
        for (var k = Stride; k < m; k += Stride) // (insertion sort: a handful of bands)
        {
            float b = t[k], e = t[k + 1], kind = t[k + 2];
            var q = k - Stride;
            for (; q >= 0 && t[q] > b; q -= Stride)
            {
                t[q + Stride] = t[q];
                t[q + Stride + 1] = t[q + 1];
                t[q + Stride + 2] = t[q + 2];
            }
            t[q + Stride] = b;
            t[q + Stride + 1] = e;
            t[q + Stride + 2] = kind;
        }
        var j = 0;
        for (var k = 0; k < m; k += Stride)
        {
            if (j > 0 && t[j - 1] == t[k + 2] && t[k] - t[j - 2] <= Touching)
            {
                t[j - 2] = MathF.Max(t[j - 2], t[k + 1]);
                continue;
            }
            t[j] = t[k];
            t[j + 1] = t[k + 1];
            t[j + 2] = t[k + 2];
            j += Stride;
        }
        while (j > Max * Stride)
        {
            var thin = 0;
            for (var k = Stride; k < j; k += Stride)
                if (t[k + 1] - t[k] < t[thin + 1] - t[thin])
                    thin = k;
            t[(thin + Stride)..j].CopyTo(t[thin..]);
            j -= Stride;
        }
        t[..j].CopyTo(o);
        return j;
    }
}
