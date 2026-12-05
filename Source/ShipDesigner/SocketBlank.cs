namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The blanking cover an empty socket shows (socket visuals brief S2, Sean's choice 2, 2026-12-02): a bolted lid of the flange metal across
/// an empty Module Socket's open middle, an empty Turret Ring's bore and a Hull Mount with nothing through it. Its numbers are the part
/// file's <c>"blank"</c> (written by the part kit's SocketLook.Blank); this class lays it out the same way for the Ship Designer
/// (<see cref="DesignEngines.DrawBlank"/>) and for the game (ConstructRender.Sockets), so the two draw one cover. Drawn only.
/// <para>
/// In its own frame: u and v across (the two axes other than its normal, in x, y, z order), h along the normal, 0 at the lid's top.
/// </para>
/// </summary>
public static class SocketBlank
{
    /// <summary>How far a bolt head stands over the lid's top, and how far it goes down into it.</summary>
    public const double BoltRise = 0.006, BoltSink = 0.004;

    /// <summary>The lid's segments when round (a 24-sided disc: the rings it sits in are 24 to 32 sided).</summary>
    public const int Segments = 24;

    /// <summary>Bolt <paramref name="i"/> of <paramref name="n"/>'s middle (u, v) on a lid of radius <paramref name="r"/> (round) or
    /// <paramref name="w"/> by <paramref name="l"/>, a bolt of radius <paramref name="br"/>: on a circle (or a rectangle's edge) a bolt's
    /// width and 1.5 cm in from the lid's edge.</summary>
    public static (double U, double V) Bolt(int i, int n, double r, double w, double l, double br)
    {
        var inset = 2 * br + 0.015;
        if (r > 0)
        {
            var a = 2 * Math.PI * (i + 0.5) / Math.Max(1, n);
            var rr = Math.Max(0.02, r - inset);
            return (rr * Math.Cos(a), rr * Math.Sin(a));
        }
        // (round the rectangle's edge, spread by its perimeter, starting at a corner)
        double hu = Math.Max(0.02, w * 0.5 - inset), hv = Math.Max(0.02, l * 0.5 - inset);
        var per = 4 * (hu + hv);
        var s = per * i / Math.Max(1, n);
        if (s < 2 * hu)
            return (-hu + s, -hv);
        s -= 2 * hu;
        if (s < 2 * hv)
            return (hu, -hv + s);
        s -= 2 * hv;
        if (s < 2 * hu)
            return (hu - s, hv);
        s -= 2 * hu;
        return (-hu, hv - s);
    }

    /// <summary>The axes (u, v, the normal) of a cover facing socket direction <paramref name="dir"/> (0 +x, 1 -x, 2 +y, 3 -y, 4 +z, 5 -z).</summary>
    public static (int U, int V, int N, double Sign) Axes(int dir)
    {
        var n = dir >> 1;
        var (u, v) = n switch { 0 => (1, 2), 1 => (0, 2), _ => (0, 1) };
        return (u, v, n, (dir & 1) == 0 ? 1 : -1);
    }
}
