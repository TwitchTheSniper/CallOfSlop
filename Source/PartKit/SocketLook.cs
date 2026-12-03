using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit;

/// <summary>
/// The socket look kit (socket visuals brief S1, Sean 2026-12-02/03): one look every socket generator calls, so a Hull Mount, a Turret
/// Ring, a Module Socket (square, round, sized from plate) and whatever comes later read as one family. A dark flange metal; one hazard
/// yellow, used only as a thin 2 cm line and four index ticks (choice 1); round 8-sided bolts sized by the socket's span; one status lamp
/// in the same place on every socket (its +x end, its -z side: by the side controls); and size pips at the keyed corner (choice 4): one
/// per size class on a mount or ring, one per whole metre on a module socket, a longer bar for each five.
/// <para>
/// Every piece is drawn on a <see cref="Face"/>: a map from (u across, v along, h out of the face) to the part's frame, so a socket whose
/// face is +y and a mount whose face is +z share the same code. Heights over the face are fixed so no two colours share a plane
/// (the z-fighting rule): the line's top 2 mm over it, the pips' 3 mm, the ticks' 4 mm, the bolts' <c>rise</c> (6 mm under a plug),
/// the lamp's bezel 8 mm and its lens 10 mm. Each piece is at least 16 mm deep (PartScale.DetailMin), so none is grown about its middle.
/// </para>
/// </summary>
public static class SocketLook
{
    public const string Flange = WeaponLook.Frame, FlangeFinish = "dirty steel"; // the flange and rim metal
    public const string Hazard = WeaponLook.HazardY, HazardFinish = "hazard paint"; // the one hazard yellow
    public const string Bolt = WeaponLook.Machined, BoltFinish = "steel";
    public const string Bezel = WeaponLook.HazardK; // the lamp's dark bezel
    public const string Lens = "#4a3a22"; // a module socket's lamp lens, unlit: the game lights it by the socket's state (ConstructRender.Sockets)
    public const string Glow = WeaponLook.PipSlew; // a plain lamp's glow (a mount's, a ring's: they have no fitted state)

    public const double Line = 0.02; // the hazard line's width (m)
    public const double TickW = 0.02, TickL = 0.05; // an index tick across the line
    public const double PipW = 0.028, PipPitch = 0.05, BarL = 0.1; // a pip's side, the pitch along the row, a five's bar
    public const double LampSide = 0.03, BezelSide = 0.05; // the lamp's lens and bezel, square

    private const double Deep = 0.016; // each piece's depth into what it stands on (at least PartScale.DetailMin)
    private const double LineTop = 0.002, PipTop = 0.003, TickTop = 0.004, BezelTop = 0.008, LensTop = 0.010;

    /// <summary>A bolt head's radius for a socket <paramref name="span"/> metres across: 1.5 cm on a small one, up to 5 cm.</summary>
    public static double BoltR(double span) => Math.Round(Math.Clamp(0.012 + 0.008 * span, 0.015, 0.05), 4);

    /// <summary>How many whole-metre marks a side of <paramref name="metres"/> gets: (bars of five, single pips), at most six bars.</summary>
    public static (int Fives, int Ones) Tally(double metres)
    {
        var n = Math.Clamp((int)Math.Floor(metres + 1e-6), 0, 34);
        return (n / 5, n % 5);
    }

    /// <summary>
    /// A socket's face in its part's frame: <paramref name="at"/> takes (u, v, h) to a point, h out of the face from its plane;
    /// <paramref name="front"/> is the face's normal as a shape's <c>"front"</c> (a bolt's cylinder stands along it).
    /// </summary>
    public sealed class Face(Func<double, double, double, double[]> at, string front)
    {
        public string Front => front;

        public double[] At(double u, double v, double h) => at(u, v, h);

        /// <summary>A box from (u0, v0, h0) to (u1, v1, h1) on the face, its corners sorted per axis from both ends as given.</summary>
        public PyDict? Box(double u0, double v0, double h0, double u1, double v1, double h1, string colour, PyDict shape, bool detail = true)
        {
            var a = at(u0, v0, h0);
            var b = at(u1, v1, h1);
            double[] mn = [Math.Min(a[0], b[0]), Math.Min(a[1], b[1]), Math.Min(a[2], b[2])];
            double[] mx = [Math.Max(a[0], b[0]), Math.Max(a[1], b[1]), Math.Max(a[2], b[2])];
            return PartKitMath.Box(mn, mx, colour, detail: detail, shape: shape);
        }
    }

    private static PyDict Fin(string finish) => Kw(("finish", finish));

    /// <summary>A bolt head at (u, v), from 1 cm under the face to <paramref name="rise"/> over it: an 8-sided cylinder.</summary>
    public static void BoltAt(Part p, Face f, double u, double v, double r, double rise = 0.006) =>
        p.Add(f.Box(u - r, v - r, rise - Deep, u + r, v + r, rise, Bolt, Kw(("shape", "cylinder"), ("segments", 8), ("front", f.Front), ("finish", BoltFinish))));

    /// <summary>The hazard line round a rectangle (its middle line from u0..u1, v0..v1): four strips, 2 cm wide.</summary>
    public static void LineRect(Part p, Face f, double u0, double u1, double v0, double v1)
    {
        var h = Line * 0.5;
        p.Add(f.Box(u0 - h, v0 - h, LineTop - Deep, u1 + h, v0 + h, LineTop, Hazard, Fin(HazardFinish)));
        p.Add(f.Box(u0 - h, v1 - h, LineTop - Deep, u1 + h, v1 + h, LineTop, Hazard, Fin(HazardFinish)));
        p.Add(f.Box(u0 - h, v0 + h, LineTop - Deep, u0 + h, v1 - h, LineTop, Hazard, Fin(HazardFinish)));
        p.Add(f.Box(u1 - h, v0 + h, LineTop - Deep, u1 + h, v1 - h, LineTop, Hazard, Fin(HazardFinish)));
    }

    /// <summary>The hazard line as a ring round (cu, cv), its middle at radius <paramref name="r"/>, the face being +y (a round plate's).</summary>
    public static void LineRing(Part p, Face f, double cu, double cv, double r, int segments)
    {
        var w = Math.Max(Line, (r + Line * 0.5) * 0.021); // (2 cm, a little wider on a ring over 2.5 m across: a tube's inner share is at most 0.98)
        double ro = r + w * 0.5, ri = r - w * 0.5;
        p.Add(f.Box(cu - ro, cv - ro, LineTop - Deep, cu + ro, cv + ro, LineTop, Hazard,
            Kw(("shape", "tube"), ("segments", segments), ("inner", Py.Round(ri / ro, 4)), ("front", f.Front), ("finish", HazardFinish))));
    }

    /// <summary>
    /// An index tick's length (across the line) and width (along it) for a socket <paramref name="span"/> metres across: 5 by 2 cm on a
    /// small one, growing so the ticks still read from a few metres off on a big one (brief F's look check, 2026-12-03), at most 10 by 3.5 cm.
    /// </summary>
    public static (double L, double W) TickSize(double span) => (Math.Round(Math.Clamp(TickL + 0.015 * span, TickL, 0.1), 3), Math.Round(Math.Clamp(TickW + 0.004 * span, TickW, 0.035), 3));

    /// <summary>
    /// An index tick across the line at (u, v): <see cref="TickSize"/> long along (<paramref name="du"/>, <paramref name="dv"/>), the line's
    /// normal in the face, and wide; <paramref name="outward"/> shifts it that far along the normal (off something inside the line).
    /// </summary>
    public static void Tick(Part p, Face f, double u, double v, double du, double dv, double outward = 0, double span = 0)
    {
        var len = Math.Sqrt(du * du + dv * dv);
        (du, dv) = (du / len, dv / len);
        var (tl, tw) = TickSize(span);
        double mu = u + du * outward, mv = v + dv * outward;
        double hu = Math.Abs(du) * tl * 0.5 + Math.Abs(dv) * tw * 0.5, hv = Math.Abs(dv) * tl * 0.5 + Math.Abs(du) * tw * 0.5;
        p.Add(f.Box(mu - hu, mv - hv, TickTop - Deep, mu + hu, mv + hv, TickTop, Hazard, Fin(HazardFinish)));
    }

    /// <summary>
    /// The size pips: from (u, v) along (du, dv) (a unit step in the face, one of the axes), first a bar for each five, then a pip for
    /// each one. Returns where each mark's middle is, so the caller's bolts keep clear of them.
    /// </summary>
    public static List<(double U, double V)> Pips(Part p, Face f, double u, double v, double du, double dv, int fives, int ones)
    {
        var at = new List<(double, double)>();
        var s = 0.0;
        void Mark(double len)
        {
            double mu = u + du * (s + len * 0.5), mv = v + dv * (s + len * 0.5);
            double hu = Math.Abs(du) * len * 0.5 + Math.Abs(dv) * PipW * 0.5, hv = Math.Abs(dv) * len * 0.5 + Math.Abs(du) * PipW * 0.5;
            p.Add(f.Box(mu - hu, mv - hv, PipTop - Deep, mu + hu, mv + hv, PipTop, Hazard, Fin(HazardFinish)));
            at.Add((mu, mv));
            s += len + (PipPitch - PipW);
        }
        for (var k = 0; k < fives; k++)
            Mark(BarL);
        for (var k = 0; k < ones; k++)
            Mark(PipW);
        return at;
    }

    /// <summary>How far a row of pips reaches from its start (m).</summary>
    public static double PipsLength(int fives, int ones) => fives + ones == 0 ? 0 : fives * (BarL + PipPitch - PipW) + ones * PipPitch - (PipPitch - PipW);

    /// <summary>
    /// The status lamp at (u, v): a dark bezel and a lens over it. <paramref name="glow"/>: a plain amber glow (a mount's, a ring's);
    /// else an unlit lens that the game lights by the socket's state (ModuleSockets.LampAt).
    /// </summary>
    public static void Lamp(Part p, Face f, double u, double v, bool glow, string? side = null)
    {
        double b = BezelSide * 0.5, l = LampSide * 0.5;
        var bezel = f.Box(u - b, v - b, BezelTop - Deep, u + b, v + b, BezelTop, Bezel, Fin(FlangeFinish));
        var lens = f.Box(u - l, v - l, LensTop - Deep, u + l, v + l, LensTop, glow ? Glow : Lens, glow ? Kw(("glow", true)) : Fin("glass"));
        lens!["paintable"] = false;
        if (side != null)
        {
            bezel!["side"] = side;
            lens["side"] = side;
        }
        p.Add(bezel);
        p.Add(lens);
    }

    /// <summary>
    /// The blanking cover an empty socket shows (socket visuals brief S2, Sean's choice 2, 2026-12-02): a lid of the flange metal across
    /// the socket's open middle, its top <paramref name="top"/> over the face at (u, v), round (<paramref name="r"/>) or <paramref name="w"/>
    /// by <paramref name="l"/> along u and v, <paramref name="depth"/> thick, with a ring of <paramref name="bolts"/> bolt heads. Written as
    /// the part's <c>"blank"</c> (ConstructParts, PartBlank), not as boxes: it is drawn only, and only while <paramref name="socket"/> is
    /// unused ("module": while no module is seated in an Opening socket), by ConstructRender.Sockets in game and by the Ship Designer
    /// (DesignEngines.DrawBlank). No collider, nothing on the wire. u and v are the two axes besides the face's normal, in x, y, z order.
    /// </summary>
    public static void Blank(Part p, Face f, double u, double v, double top, double depth, string socket, double r = 0, double w = 0, double l = 0)
    {
        var span = r > 0 ? 2 * r : Math.Min(w, l);
        var br = Math.Round(Math.Min(BoltR(span) * 0.8, 0.03), 4);
        var bolts = r > 0 ? Math.Clamp((int)Math.Round(2 * Math.PI * r / 0.3 / 4) * 4, 8, 32) : Math.Clamp((int)Math.Round((w + l) / 0.3 / 2) * 2, 4, 32);
        var at = f.At(u, v, top);
        var o = new PyDict { ["at"] = Py.L(Py.Round(at[0], 4), Py.Round(at[1], 4), Py.Round(at[2], 4)), ["dir"] = f.Front };
        if (r > 0)
            o["r"] = Py.Round(r, 4);
        else
        {
            o["w"] = Py.Round(w, 4);
            o["l"] = Py.Round(l, 4);
        }
        o["depth"] = Py.Round(depth, 4);
        o["bolts"] = bolts;
        o["boltR"] = br;
        o["socket"] = socket;
        o["color"] = Flange;
        p.Set(("blank", o));
    }

    /// <summary>Is (u, v) within <paramref name="clear"/> of any of <paramref name="marks"/>?</summary>
    public static bool Near(double u, double v, IEnumerable<(double U, double V)> marks, double clear) =>
        marks.Any(m => Math.Abs(m.U - u) < clear && Math.Abs(m.V - v) < clear);
}
