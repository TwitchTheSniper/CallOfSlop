namespace CallOfSlop.ShipDesigner;

/// <summary>
/// Where a piece's copies stand: the one place the designer works out a piece's mirror twin and its pair's twins (the wall-mounted
/// fittings plan, phase 1: before it, 27 mirror checks and 17 pair loops in 12 files did it each their own way). Everything that draws,
/// cuts, checks, weighs or builds a piece loops over <see cref="Copies(HullBody, Piece)"/>, or mirrors its own things with
/// <see cref="Of{T}"/> and the one mirror, <see cref="Mirror(DesignScene.Place, double)"/>.
/// <para>
/// A piece's copies, always in this order: 0 the piece itself; then, when it is mirrored (<see cref="Piece.Mirror"/>), 1 its twin across
/// its own body copy's middle (<see cref="MirrorX"/>); then, when it is on both bodies of a mirrored pair (<see cref="Paired"/>), each of
/// those again across the ship's middle (x = 0). A copy is <see cref="Copy.Flip"/>ped when it was mirrored an odd number of times.
/// </para>
/// </summary>
public static class Placement
{
    /// <summary>One copy of a piece: where it stands, which copy it is (in the order above), and whether it is turned inside out (mirrored once).</summary>
    public readonly record struct Copy(DesignScene.Place W, int Index, bool Flip, bool Twin);

    /// <summary>The x of the plane a piece's mirror twin is reflected in: the middle of the body copy it is on.</summary>
    public static double MirrorX(HullBody h, Piece p) => h.CopyX(Math.Min(p.Copy, h.Copies - 1));

    /// <summary>Whether the piece stands on both bodies of a mirrored pair.</summary>
    public static bool Paired(HullBody h, Piece p) => p.Pair && h.Copies == 2;

    /// <summary>The body copy (0 or 1) copy <paramref name="index"/> of the piece stands on: its own, or for the pair's, the other.</summary>
    public static int BodyOf(HullBody h, Piece p, int index)
    {
        var own = Math.Min(p.Copy, h.Copies - 1);
        return index < (p.Mirror ? 2 : 1) ? own : 1 - own;
    }

    /// <summary>How many copies of the piece there are: 1, 2 or 4.</summary>
    public static int Count(HullBody h, Piece p) => (p.Mirror ? 2 : 1) * (Paired(h, p) ? 2 : 1);

    /// <summary>How many copies of the piece there are (1 when its body is gone).</summary>
    public static int Count(ShipDesign d, Piece p) => d.Hull(p.Hull) is { } h ? Count(h, p) : 1;

    /// <summary>Whether copy <paramref name="index"/> (in the order above) is mirrored an odd number of times.</summary>
    public static bool Flipped(Piece p, int index) => (p.Mirror && (index & 1) == 1) != (index >= (p.Mirror ? 2 : 1));

    /// <summary>The piece's copies on its skin (<see cref="DesignScene.Where"/>), each moved <paramref name="inward"/> metres back along its normal.</summary>
    public static List<Copy> Copies(HullBody h, Piece p, double inward = 0)
    {
        var w = DesignScene.Where(h, p);
        if (inward != 0)
            w = w with { O = [w.O[0] - w.Y[0] * inward, w.O[1] - w.Y[1] * inward, w.O[2] - w.Y[2] * inward] };
        return Copies(h, p, w);
    }

    /// <summary>The copies of a piece standing at <paramref name="w"/>.</summary>
    public static List<Copy> Copies(HullBody h, Piece p, DesignScene.Place w)
    {
        var o = new List<Copy>(4);
        var i = 0;
        foreach (var c in Of(h, p, w, Mirror))
        {
            o.Add(new Copy(c, i, Flipped(p, i), i > 0));
            i++;
        }
        return o;
    }

    /// <summary>The places of a piece's copies on its skin, in the order above.</summary>
    public static List<DesignScene.Place> Places(HullBody h, Piece p) => Of(h, p, DesignScene.Where(h, p), Mirror);

    /// <summary>
    /// Any thing of a piece's (a frame, a beam, a cut, a point) and its copies, in the order above: <paramref name="mirror"/> reflects one in
    /// the plane x = its second argument.
    /// </summary>
    public static List<T> Of<T>(HullBody h, Piece p, T thing, Func<T, double, T> mirror) => Of(h, p, thing, (t, mx, _) => mirror(t, mx));

    /// <summary>As <see cref="Of{T}(HullBody, Piece, T, Func{T, double, T})"/>, the mirror told whether it is the pair's (across the ship,
    /// onto the other body) or the piece's own twin (on the same body).</summary>
    public static List<T> Of<T>(HullBody h, Piece p, T thing, Func<T, double, bool, T> mirror)
    {
        var o = new List<T>(4) { thing };
        if (p.Mirror)
            o.Add(mirror(thing, MirrorX(h, p), false));
        if (Paired(h, p))
            for (int k = 0, n = o.Count; k < n; k++)
                o.Add(mirror(o[k], 0, true));
        return o;
    }

    /// <summary>Each of <paramref name="things"/> (a piece's own) and their copies: all the things, then all their mirror twins, then the pair's.</summary>
    public static List<T> All<T>(HullBody h, Piece p, IEnumerable<T> things, Func<T, double, T> mirror)
    {
        var o = new List<T>(things);
        if (p.Mirror)
            for (int k = 0, n = o.Count; k < n; k++)
                o.Add(mirror(o[k], MirrorX(h, p)));
        if (Paired(h, p))
            for (int k = 0, n = o.Count; k < n; k++)
                o.Add(mirror(o[k], 0));
        return o;
    }

    // ---- the one mirror: across the plane x = mx

    public static DesignScene.Place Mirror(DesignScene.Place w, double mx) => new(Point(w.O, mx), Dir(w.X), Dir(w.Y), Dir(w.Z));

    /// <summary>A point reflected in the plane x = <paramref name="mx"/>.</summary>
    public static double[] Point(double[] v, double mx) => [2 * mx - v[0], v[1], v[2]];

    /// <summary>A direction reflected in any plane across x.</summary>
    public static double[] Dir(double[] v) => [-v[0], v[1], v[2]];
}
