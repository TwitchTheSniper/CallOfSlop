using System.Text;
using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// Decorative engine shrouds (Sean, 2026-12-06: "build everything, the 6 styles plus the join shroud plus the trailing edge options"; design by
/// the thread "Design decorative engine shrouds", drawings https://claude.ai/artifact/PiDUx1kyDX6k3D82a75YLN, briefs in the project's
/// engine-shrouds/BRIEFS.md). A shroud is a setting on a socketed engine piece (<see cref="DesignEngines.Socketed"/>), not a piece of its own:
/// a ring of hull skin round the engine's socket, made with the hull, so it stays on the ship when the engine module is ejected. Looks only:
/// a little mass (its area at the skin's mass a square metre), no change to thrust, heat or armour.
/// <para>
/// Sizing (every number a share of D, the socket's diameter): T is how far the bell's lip stands off the skin (plate, plug top and bell); each
/// style's length at 100% is a share of T (or of D for the Collar), times the Length setting. Every still style keeps a clear hole of
/// <see cref="Hole"/> D round the axis, so the plug and the whole engine pull out through it. The base follows the socket plate (a tilted one
/// too: <see cref="DesignSocketPads"/>) and runs on down to the skin wherever the skin falls away from it, so no gap shows.
/// </para>
/// <para>
/// Drawn by <see cref="Draw"/> in the ship's frame, for the designer (DesignScene.PieceMesh) and for the game (DesignParts.Shrouds.cs: one
/// element of its own, welded to the hull band under it). The page's controls are index.html's shroudControls, the game's UiShipDesignerEngines.
/// </para>
/// </summary>
public static partial class DesignShrouds
{
    public const string None = "None", Collar = "Collar", Cowl = "Cowl", Boat = "Boat-tail", Petals = "Petals", Cage = "Cage", Box = "Armoured box";

    /// <summary>The styles offered, None first (the default).</summary>
    public static readonly string[] Styles = [None, Collar, Cowl, Boat, Petals, Cage, Box];

    public const string Plain = "Plain", Chevron = "Chevron", Scarf = "Scarf cut";
    public static readonly string[] Edges = [Plain, Chevron, Scarf];

    public const string HullPaint = "Hull paint", Trim = "Trim colour", Bare = "Bare metal";
    public static readonly string[] Paints = [HullPaint, Trim, Bare];

    /// <summary>The Length setting (%): its range, step and default.</summary>
    public const int MinLen = 30, MaxLen = 150, LenStep = 5, DefLen = 100;

    /// <summary>The clear hole's radius, as a share of D: the plug and the whole engine pull out through it.</summary>
    public const double Hole = 0.51;

    /// <summary>How far the base runs on into the skin (m), so no crack shows where it meets a curve between samples.</summary>
    private const double Sink = 0.03;

    /// <summary>The longest facet round a shroud (m): bigger sockets get more sides.</summary>
    private const double Facet = 0.25;

    /// <summary>Bare metal's colour: unpainted steel.</summary>
    private const string BareColour = "#8e9398";

    /// <summary>Whether a piece kind takes a shroud: every socketed engine (not a Retro pod).</summary>
    public static bool Takes(string kind) => DesignEngines.Socketed(kind);

    /// <summary>Whether a piece has a shroud to draw.</summary>
    public static bool Has(Piece p) => Takes(p.Kind) && p.Shroud != None && Array.IndexOf(Styles, p.Shroud) > 0;

    /// <summary>Whether a style takes the Edge setting (the skinned still styles).</summary>
    public static bool HasEdge(string style) => style is Collar or Cowl or Boat or Box;

    /// <summary>The socket's diameter (m): its round plate's.</summary>
    public static double Diameter(Piece p) => DesignEngines.SocketDiameter(p) is var d and > 0 ? d : 1;

    /// <summary>What keeps the hull's cladding clear round a shrouded engine: its base's outer outline (per unit of the piece's size and hole, as a
    /// footprint is), so the plates don't bury it; null without a shroud.</summary>
    public static (double Hx, double Hz, bool Round)? FootprintOf(Piece p)
    {
        if (!Has(p))
            return null;
        var r = Diameter(p) * (p.Shroud switch { Collar => 0.67, Cowl => 0.60, Boat => 0.86, Petals => 0.61, Cage => 0.61, Box => 0.72 * Math.Sqrt(1 + BoxFlat * BoxFlat), _ => 0.5 }) + 0.02;
        var hs = Math.Max(0.05, p.Size * p.Hole);
        return (r / hs, r / hs, true);
    }

    /// <summary>How far the bell's lip stands off the skin (m): the farthest out of the plate, plug and bell.</summary>
    public static double Lip(Piece p) => DesignEngines.LipOut(p) is var t and > 0 ? t : 0.82 * Diameter(p);

    /// <summary>The style's length at the piece's Length setting (m).</summary>
    public static double Length(Piece p)
    {
        var d = Diameter(p);
        var t = Lip(p);
        var k = p.ShroudLen / 100.0;
        return k * p.Shroud switch
        {
            Collar => 0.26 * d,
            Cowl => t,
            Boat => 0.8 * t,
            Box => 0.6 * t,
            Petals => 0.88 * t,
            Cage => 0.93 * t,
            _ => 0,
        };
    }

    /// <summary>A shroud's mass (kg): its drawn area at the hull skin's mass a square metre (0 for none).</summary>
    public static double Kg(ShipDesign d, Piece p)
    {
        if (!Has(p) || d.Hull(p.Hull) is not { } h)
            return 0;
        var m = new DesignMesh();
        Draw(d, h, p, DesignScene.Where(h, p), m);
        return DesignStats.SkinKg(m) / 2; // (a shell drawn inside and out: one skin's plate)
    }

    // ---- saving and the panels' fields

    private static int Snap(int len) => Math.Clamp((int)Math.Round(len / (double)LenStep) * LenStep, MinLen, MaxLen);

    /// <summary>The catalogue's lists for the panels.</summary>
    public static JsonObject CatalogueJson() => new()
    {
        ["styles"] = new JsonArray([.. Styles.Select(s => (JsonNode)s)]),
        ["edges"] = new JsonArray([.. Edges.Select(s => (JsonNode)s)]),
        ["paints"] = new JsonArray([.. Paints.Select(s => (JsonNode)s)]),
        ["minLen"] = MinLen, ["maxLen"] = MaxLen, ["lenStep"] = LenStep, ["defLen"] = DefLen,
    };

    // ---- the shape

    /// <summary>One station of a style's profile, out from the skin: its distance (D), outer and inner radii (D), and whether it is laid from
    /// the trailing edge back (Off: how far before it), so a chevron or scarf cut moves it with the edge.</summary>
    private readonly record struct Station(double X, double Ro, double Ri, bool FromEnd = false, double Off = 0);

    /// <summary>A style's profile (all in D) at length <paramref name="l"/> (D).</summary>
    private static Station[] Profile(string style, double l) => style switch
    {
        Collar => [new(0, 0.67, Hole), new(0.4 * l, 0.63, Hole), new(l, 0.555, Hole, true)],
        Cowl => [new(0, 0.60, Hole), new(l - 0.06, 0.60, Hole, true, 0.06), new(l - 0.06, 0.625, 0.505, true, 0.06), new(l, 0.625, 0.505, true)],
        Boat => [new(0, 0.86, Hole), new(0.4 * l, 0.75, Hole), new(l, 0.565, Hole, true)],
        Box => [new(0, 0.72, Hole), new(l - 0.1, 0.72, Hole, true, 0.1), new(l, 0.62, Hole, true)],
        Petals => [new(0, PetalBaseR, Hole), new(Math.Min(PetalHingeX, l), PetalBaseR, Hole)], // (the base ring only: the petals move, drawn on their own: DrawPetals, ConstructRender.DrawPetals)
        _ => [],
    };

    /// <summary>The Armoured box's outline: across flats 2 (a half width of 1), its corners cut so each flat runs to <see cref="BoxFlat"/>.</summary>
    private const double BoxFlat = 0.58;

    /// <summary>How far out along angle <paramref name="a"/> (from U, towards V: V the ship's up) the unit octagon is.</summary>
    private static double Oct(double a)
    {
        double c = Math.Cos(a), s = Math.Sin(a);
        var r = double.MaxValue;
        if (Math.Abs(c) > 1e-9)
            r = Math.Min(r, 1 / Math.Abs(c));
        if (Math.Abs(s) > 1e-9)
            r = Math.Min(r, 1 / Math.Abs(s));
        var h = (1 + BoxFlat) / Math.Sqrt(2);
        var k = (Math.Abs(c) + Math.Abs(s)) / Math.Sqrt(2);
        if (k > 1e-9)
            r = Math.Min(r, h / k);
        return r;
    }

    /// <summary>Where a shroud is drawn: its foot on the skin, its axis out of it, U across and V the ship's up (both square to the axis), and
    /// the plate's tilt, if any, every point is turned by.</summary>
    private readonly record struct Frame(double[] O, double[] A, double[] U, double[] V, DesignSocketPads.Tilt? Tilt)
    {
        public double[] At(double x, double r, double a)
        {
            double c = Math.Cos(a) * r, s = Math.Sin(a) * r;
            double[] p = [O[0] + A[0] * x + U[0] * c + V[0] * s, O[1] + A[1] * x + U[1] * c + V[1] * s, O[2] + A[2] * x + U[2] * c + V[2] * s];
            return Tilt is { Moves: true } t ? DesignSocketPads.Apply(t, p) : p;
        }

        /// <summary>A direction (x along the axis, r out at angle a) as the tilt turns it.</summary>
        public double[] Dir(double x, double r, double a)
        {
            double c = Math.Cos(a) * r, s = Math.Sin(a) * r;
            double[] v = [A[0] * x + U[0] * c + V[0] * s, A[1] * x + U[1] * c + V[1] * s, A[2] * x + U[2] * c + V[2] * s];
            if (Tilt is not { Moves: true } t)
                return v;
            var m = t.R;
            return [m[0] * v[0] + m[1] * v[1] + m[2] * v[2], m[3] * v[0] + m[4] * v[1] + m[5] * v[2], m[6] * v[0] + m[7] * v[1] + m[8] * v[2]];
        }
    }

    private static double[] Cross(double[] a, double[] b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
    private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

    private static double[] Unit(double[] v)
    {
        var l = Math.Sqrt(Dot(v, v));
        return l < 1e-12 ? v : [v[0] / l, v[1] / l, v[2] / l];
    }

    /// <summary>The frame a piece's shroud is drawn on at a place of it (its own or a mirror's).</summary>
    private static Frame FrameOf(ShipDesign d, HullBody h, Piece p, DesignScene.Place w)
    {
        var (_, _, a) = DesignEngines.PartAxes(w); // (the parts' +z: out of the skin, square to the ship, as the engine stands)
        double[] o = [w.O[0] - w.Y[0] * p.Recess, w.O[1] - w.Y[1] * p.Recess, w.O[2] - w.Y[2] * p.Recess];
        double[] up = d.Stacked ? [0, 0, 1] : [0, 1, 0];
        var v = Sub(up, Dot(up, a), a);
        if (Dot(v, v) < 0.01)
            v = Sub(w.Z, Dot(w.Z, a), a); // (an engine pointing straight up or down: its "up" is the bow)
        v = Unit(v);
        var u = Unit(Cross(v, a));
        return new Frame(o, a, u, v, DesignSocketPads.Of(h, p, w));
    }

    private static double[] Sub(double[] v, double k, double[] a) => [v[0] - k * a[0], v[1] - k * a[1], v[2] - k * a[2]];

    /// <summary>The shroud's colour by its Paint setting.</summary>
    private static (byte, byte, byte) Colour(HullBody h, Piece p, DesignScene.Place w) => p.ShroudPaint switch
    {
        Trim => DesignMesh.Hex(h.Accent),
        Bare => DesignMesh.Hex(BareColour),
        _ => h.Paint(w.O[2] - h.Z, 0.5, 1, 0, plain: true),
    };

    /// <summary>
    /// Draws a piece's shroud at a place of it (its own, or a mirror's) in the ship's frame (<paramref name="m"/>'s frame is left as it was,
    /// its points written unmapped). Nothing for a piece without one.
    /// </summary>
    /// <param name="petals">Draw a Petals shroud's petals too, shut (the designer); the game draws them itself as the engine runs
    /// (<see cref="PetalsOf"/>), so its element's look is the base ring only.</param>
    public static void Draw(ShipDesign d, HullBody h, Piece p, DesignScene.Place w, DesignMesh m, bool petals = true)
    {
        if (!Has(p))
            return;
        var f = FrameOf(d, h, p, w);
        var dm = Diameter(p);
        var col = Colour(h, p, w);
        var l = Length(p) / dm;
        if (GroupOf(d, h, p, f, dm) is { } g)
        {
            DrawJoined(h, p, f, dm, g, col, m); // (its share of a shroud joined with its neighbours': DesignShrouds.Join.cs)
            return;
        }
        if (p.Shroud == Cage)
            DrawCage(h, f, dm, l, col, m);
        else
            DrawShell(h, p, f, dm, l, col, m);
        if (p.Shroud == Petals && petals)
            DrawPetals(f, dm, l, col, m);
    }

    // ---- Petals (brief 2): twelve petals hinged on a base ring, shut on the bell at idle, opening with the throttle and swung wide for an
    // eject or a pull. The base ring is hull skin as the other styles are; the petals are drawn as the engine runs (the game's
    // ConstructRender.DrawPetals), from the numbers here, so the designer and the game draw the same petal.

    /// <summary>The base ring's outer radius and where its petals are hinged (out along the axis, and round it), in D.</summary>
    public const double PetalBaseR = 0.61, PetalHingeX = 0.14, PetalHingeR = 0.60;

    /// <summary>A shut petal's tip: its middle's radius (between outer 0.45 and inner 0.405 D) and its thickness (D).</summary>
    public const double PetalTipR = 0.4275, PetalThick = 0.045;

    /// <summary>How many petals, and how wide each is (degrees round the axis).</summary>
    public const int PetalCount = 12;
    public const double PetalDeg = 26;

    /// <summary>How far a petal swings out at full throttle (degrees).</summary>
    public const double PetalThrottleDeg = 12;

    /// <summary>A petal's width at its hinge and at its tip (D): rigid, so its tip keeps its shut width as it opens.</summary>
    public static double PetalHingeW => 2 * PetalHingeR * Math.Sin(PetalDeg * Math.PI / 360);
    public static double PetalTipW => 2 * PetalTipR * Math.Sin(PetalDeg * Math.PI / 360);

    /// <summary>How far (radians) a petal of shroud length <paramref name="l"/> (D) swings out to stand fully open: its tip's outer face at
    /// 0.72 D, clear of the 0.70 D the brief asks, and its inner face past the 0.51 D hole, so the engine comes out between the petals.</summary>
    public static double PetalOpenFull(double l)
    {
        double vx = Math.Max(0.02, l - PetalHingeX), vr = PetalTipR - PetalHingeR;
        var len = Math.Sqrt(vx * vx + vr * vr);
        var want = 0.72 - PetalThick / 2 - PetalHingeR; // (the tip's middle out from the hinge's radius)
        var at = want >= len ? Math.PI / 2 : Math.Asin(want / len);
        return Math.Max(0, at - Math.Atan2(vr, vx));
    }

    /// <summary>A petal's tip (along the axis, out from it; D) swung out <paramref name="theta"/> radians from shut, for a shroud of length <paramref name="l"/> (D).</summary>
    public static (double X, double R) PetalTip(double l, double theta)
    {
        double vx = Math.Max(0.02, l - PetalHingeX), vr = PetalTipR - PetalHingeR;
        double c = Math.Cos(theta), s = Math.Sin(theta);
        return (PetalHingeX + vx * c - vr * s, PetalHingeR + vx * s + vr * c);
    }

    /// <summary>The petals shut, for the designer: each a rigid slab from its hinge to its tip.</summary>
    private static void DrawPetals(Frame f, double dm, double l, (byte, byte, byte) col, DesignMesh m)
    {
        var (tx, tr) = PetalTip(l, 0);
        double hw = PetalHingeW / 2, tw = PetalTipW / 2, th = PetalThick / 2;
        var dx = tx - PetalHingeX;
        var dr = tr - PetalHingeR;
        var len = Math.Sqrt(dx * dx + dr * dr);
        double nx = -dr / len, nr = dx / len; // (the slab's outward normal in the x, r plane)
        var shade = DesignMesh.Tone(col, 0.94);
        for (var k = 0; k < PetalCount; k++)
        {
            var a = Math.PI / 2 + 2 * Math.PI * k / PetalCount;
            double[] Pt(double x, double r, double side, double off)
            {
                // (x, r along the petal's middle line; side across it, m along the tangent; off along its normal)
                double xx = x + nx * off, rr = r + nr * off;
                var p = f.At(xx * dm, rr * dm, a);
                var t = f.Dir(0, 1, a + Math.PI / 2);
                return [p[0] + t[0] * side * dm, p[1] + t[1] * side * dm, p[2] + t[2] * side * dm];
            }
            var corners = new double[8][];
            for (var c = 0; c < 8; c++)
            {
                var tip = (c & 1) != 0;
                var w = (tip ? tw : hw) * ((c & 2) != 0 ? 1 : -1);
                var o = (c & 4) != 0 ? th : -th;
                corners[c] = tip ? Pt(tx, tr, w, o) : Pt(PetalHingeX, PetalHingeR, w, o);
            }
            var outN = f.Dir(nx, nr, a);
            var along = f.Dir(dx, dr, a);
            var tan = f.Dir(0, 1, a + Math.PI / 2);
            double[] Neg(double[] v) => [-v[0], -v[1], -v[2]];
            Face(m, corners[4], corners[6], corners[7], corners[5], outN, col); // (outer)
            Face(m, corners[0], corners[2], corners[3], corners[1], Neg(outN), shade); // (inner)
            Face(m, corners[1], corners[3], corners[7], corners[5], along, shade); // (tip)
            Face(m, corners[2], corners[3], corners[7], corners[6], tan, shade); // (sides)
            Face(m, corners[0], corners[1], corners[5], corners[4], Neg(tan), shade);
        }
    }

    /// <summary>
    /// A Petals shroud's frame for the game to draw its petals by, in the ship's frame (the plate's tilt applied): the axis's foot on the skin,
    /// the axis out, the way to the first petal (the ship's up), D and L (m) and its colour; null for any other shroud.
    /// </summary>
    public static (double[] O, double[] A, double[] U, double D, double L, (byte, byte, byte) Colour)? PetalsOf(ShipDesign d, HullBody h, Piece p, DesignScene.Place w)
    {
        if (!Has(p) || p.Shroud != Petals)
            return null;
        var f = FrameOf(d, h, p, w) with { Tilt = null }; // (square: a tilted plate's part stands on a freeform weld that turns it, DesignParts.TiltPlate)
        return (f.At(0, 0, 0), Unit(f.Dir(1, 0, 0)), Unit(f.Dir(0, 1, Math.PI / 2)), Diameter(p), Length(p), Colour(h, p, w));
    }

    /// <summary>The angles round a shroud, from U towards V: evenly, with every angle named in <paramref name="must"/>.</summary>
    private static List<double> Angles(int n, IEnumerable<double> must)
    {
        var all = new List<double>(n + 32);
        for (var i = 0; i < n; i++)
            all.Add(2 * Math.PI * i / n);
        foreach (var a in must)
            all.Add(a - 2 * Math.PI * Math.Floor(a / (2 * Math.PI)));
        all.Sort();
        var keep = new List<double>(all.Count);
        foreach (var a in all)
            if (keep.Count == 0 || a - keep[^1] > 1e-6)
                keep.Add(a);
        if (keep.Count > 1 && 2 * Math.PI - keep[^1] + keep[0] < 1e-6)
            keep.RemoveAt(keep.Count - 1);
        return keep;
    }

    /// <summary>How many sides a shroud of radius <paramref name="r"/> (m) gets: at least 24, facets under <see cref="Facet"/>, a multiple of <paramref name="of"/>.</summary>
    private static int Sides(double r, int of)
    {
        var n = Math.Max(24, (int)Math.Ceiling(2 * Math.PI * r / Facet));
        return Math.Min(400, (n + of - 1) / of * of);
    }

    /// <summary>How far down (m, along the axis; at most 0) the base must run at a point of it to meet the skin, plus <see cref="Sink"/>.</summary>
    private static double Foot(HullBody h, Frame f, double r, double a, double dm)
    {
        var p = f.At(0, r, a);
        var n = Unit(f.Dir(1, 0, 0));
        var s = DesignSocketPads.Skin(h, p, n);
        // (no deeper than MaxFoot D: past a hull's edge or a sharp shoulder the skin under it is another side's, metres off, and the base
        // stood as a tall wall into the hull's silhouette, New Horizon's belly engines)
        return Math.Max(-MaxFoot * dm, Math.Min(0, s ?? 0)) - Sink;
    }

    /// <summary>How far down (in D) the base runs at most to meet a skin that falls away under it.</summary>
    private const double MaxFoot = 0.3;

    /// <summary>A quad wound so its face looks along <paramref name="hint"/>, shaded by the way it faces.</summary>
    private static void Face(DesignMesh m, double[] a, double[] b, double[] c, double[] e, double[] hint, (byte, byte, byte) col)
    {
        var n = Cross([b[0] - a[0], b[1] - a[1], b[2] - a[2]], [c[0] - a[0], c[1] - a[1], c[2] - a[2]]);
        if (Dot(n, n) < 1e-18)
            n = Cross([c[0] - a[0], c[1] - a[1], c[2] - a[2]], [e[0] - a[0], e[1] - a[1], e[2] - a[2]]);
        var len = Math.Sqrt(Dot(n, n));
        if (len < 1e-12)
            return;
        var flip = Dot(n, hint) < 0;
        var k = (flip ? -1 : 1) / len;
        var shade = DesignMesh.Tone(col, 0.78 + 0.22 * Math.Abs(n[0] * k * 0.3 + n[1] * k * 0.9 + n[2] * k * 0.3));
        (double, double, double) T(double[] v) => (v[0], v[1], v[2]);
        if (flip)
            m.Quad(T(e), T(c), T(b), T(a), shade, false);
        else
            m.Quad(T(a), T(b), T(c), T(e), shade, false);
    }

    /// <summary>
    /// A skinned shroud (Collar, Cowl, Boat-tail, Armoured box): its profile turned round the axis, the outer face (an octagon for the box),
    /// the inner face round the clear hole, the trailing edge's face (cut plain, in chevrons or on a slant) and the base run on to the skin.
    /// </summary>
    private static void DrawShell(HullBody h, Piece p, Frame f, double dm, double l, (byte, byte, byte) col, DesignMesh m)
    {
        var st = Profile(p.Shroud, l);
        if (st.Length < 2)
            return;
        var box = p.Shroud == Box;
        var edge = HasEdge(p.Shroud) ? p.ShroudEdge : Plain;
        var must = new List<double>();
        if (box)
        {
            var va = Math.Atan2(BoxFlat, 1);
            foreach (var q in new[] { va, Math.PI / 2 - va })
                for (var k = 0; k < 4; k++)
                    must.Add(q + k * Math.PI / 2);
        }
        // Seam lines: the Cowl's four, the Boat-tail's eight panel lines, each a narrow strip of the outer face a shade darker.
        var seams = p.Shroud switch { Cowl => 4, Boat => 8, _ => 0 };
        var seamHalf = 0.006;
        var seamAt = new List<double>();
        for (var k = 0; k < seams; k++)
        {
            var a = Math.PI / seams + 2 * Math.PI * k / seams;
            var half = seamHalf / st[0].Ro;
            seamAt.Add(a);
            must.Add(a - half);
            must.Add(a + half);
        }
        // Chevrons (the Fable look check, 2026-12-06: twenty teeth from 0.85 to 1.08 L read as a gear): 12 teeth round, the Armoured box 8
        // (a point at each flat's middle), points ChevronOut D past the edge and valleys ChevronIn D before it, cut in the end band only: every
        // station but the last stays where a plain edge has it, and a ring at the valleys' line keeps the body smooth above them.
        var teeth = box ? 8 : 12;
        if (edge == Chevron)
        {
            for (var k = 0; k < 2 * teeth; k++)
                must.Add(Math.PI / 2 + Math.PI * k / teeth); // (a tooth's point at the top, a valley between each two)
            st = Toothed(st, l);
        }
        var rMax = st.Max(s => s.Ro) * (box ? Math.Sqrt(1 + BoxFlat * BoxFlat) : 1);
        var angles = Angles(Sides(rMax * dm, 8), must);
        var n = angles.Count;
        var endR = st[^1].Ro * (box ? Math.Sqrt(1 + BoxFlat * BoxFlat) : 1);
        // Where the trailing edge is at an angle and radius (D): plain at l, chevrons between l - ChevronIn and l + ChevronOut, or a slant from 0.7 l at the bottom to 1.15 l at the top.
        double End(double a, double r)
        {
            if (edge == Chevron)
            {
                var t = (a - Math.PI / 2) / (2 * Math.PI / teeth);
                var fr = t - Math.Floor(t);
                return l + ChevronOut - (ChevronOut + ChevronIn) * (1 - Math.Abs(2 * fr - 1));
            }
            if (edge == Scarf)
                return l * (0.925 + 0.225 * r * Math.Sin(a) / endR);
            return l;
        }
        double OuterR(Station s, double a) => box ? s.Ro * Oct(a) : s.Ro;
        // Each angle's ring of stations, base first (on the skin), as (x, outer r, inner r) in D.
        var rows = st.Length + 1;
        var xo = new double[n, rows];
        var xi = new double[n, rows];
        var ro = new double[n, rows];
        var ri = new double[n, rows];
        for (var j = 0; j < n; j++)
        {
            var a = angles[j];
            for (var k = 0; k < st.Length; k++)
            {
                var s = st[k];
                ro[j, k + 1] = OuterR(s, a);
                ri[j, k + 1] = s.Ri;
                (xo[j, k + 1], xi[j, k + 1]) = s.FromEnd ? (End(a, ro[j, k + 1]) - s.Off, End(a, s.Ri) - s.Off) : (s.X, s.X);
                if (k > 0)
                {
                    // (never before the station under it: a short shroud cut on a slant)
                    xo[j, k + 1] = Math.Max(xo[j, k + 1], xo[j, k] + 1e-4);
                    xi[j, k + 1] = Math.Max(xi[j, k + 1], xi[j, k] + 1e-4);
                }
            }
            // The base: run down to the skin under its outer and inner edges, whichever is lower.
            var foot = Math.Min(Foot(h, f, ro[j, 1] * dm, a, dm), Foot(h, f, ri[j, 1] * dm, a, dm)) / dm;
            (xo[j, 0], xi[j, 0], ro[j, 0], ri[j, 0]) = (foot, foot, ro[j, 1], ri[j, 1]);
        }
        double[] P(double x, double r, double a) => f.At(x * dm, r * dm, a);
        var seam = DesignMesh.Tone(col, 0.72);
        for (var j = 0; j < n; j++)
        {
            var j2 = (j + 1) % n;
            double a0 = angles[j], a1 = angles[j2] + (j2 == 0 ? 2 * Math.PI : 0), am = (a0 + a1) / 2;
            var inSeam = seamAt.Exists(s => Math.Abs(Math.IEEERemainder(am - s, 2 * Math.PI)) < seamHalf / st[0].Ro);
            for (var k = 0; k + 1 < rows; k++)
            {
                // Outer face: looks out, square to the profile's run (a step out faces back towards the skin).
                double dx = xo[j, k + 1] - xo[j, k], dr = ro[j, k + 1] - ro[j, k];
                var hint = f.Dir(-dr, dx, am);
                Face(m, P(xo[j, k], ro[j, k], a0), P(xo[j2, k], ro[j2, k], a1), P(xo[j2, k + 1], ro[j2, k + 1], a1), P(xo[j, k + 1], ro[j, k + 1], a0), hint, inSeam ? seam : col);
                // Inner face: looks in, towards the axis.
                double ix = xi[j, k + 1] - xi[j, k], ir = ri[j, k + 1] - ri[j, k];
                var ihint = f.Dir(ir, -ix, am);
                Face(m, P(xi[j, k], ri[j, k], a0), P(xi[j2, k], ri[j2, k], a1), P(xi[j2, k + 1], ri[j2, k + 1], a1), P(xi[j, k + 1], ri[j, k + 1], a0), ihint, col);
            }
            // The trailing edge's face, from the outer face to the inner.
            var e = rows - 1;
            Face(m, P(xo[j, e], ro[j, e], a0), P(xo[j2, e], ro[j2, e], a1), P(xi[j2, e], ri[j2, e], a1), P(xi[j, e], ri[j, e], a0), f.Dir(1, 0, am), DesignMesh.Tone(col, 0.92));
        }
    }

    /// <summary>How far past the plain edge a chevron's points reach, and how far before it its valleys are (D).</summary>
    private const double ChevronOut = 0.04, ChevronIn = 0.06;

    /// <summary>A profile for a chevron edge: every station fixed where a plain edge puts it but the last (laid from the edge), and a ring at
    /// the valleys' line (radii taken along the profile) unless a station stands there, so only the end band is toothed.</summary>
    private static Station[] Toothed(Station[] st, double l)
    {
        var list = st.Select((s, k) => k == st.Length - 1 ? s with { FromEnd = true, Off = 0 } : s with { X = s.FromEnd ? l - s.Off : s.X, FromEnd = false }).ToList();
        var v = l - ChevronIn;
        if (list.Exists(s => Math.Abs(s.X - v) < 1e-3))
            return [.. list];
        for (var k = 0; k + 1 < list.Count; k++)
        {
            var (a, b) = (list[k], list[k + 1]);
            var bx = k + 1 == list.Count - 1 ? l : b.X;
            if (a.X < v && bx > v)
            {
                var t = (v - a.X) / (bx - a.X);
                list.Insert(k + 1, new Station(v, a.Ro + (b.Ro - a.Ro) * t, a.Ri + (b.Ri - a.Ri) * t));
                break;
            }
        }
        return [.. list];
    }

    /// <summary>The Cage: three hoops of 0.07 D square section at r 0.575 D (at 10%, 50% and 100% of its length) on eight struts 0.03 D thick, no skin.</summary>
    private static void DrawCage(HullBody h, Frame f, double dm, double l, (byte, byte, byte) col, DesignMesh m)
    {
        const double R = 0.575, HoopHalf = 0.035, StrutHalf = 0.015;
        var n = Sides(R * dm, 8);
        double[] P(double x, double r, double a) => f.At(x * dm, r * dm, a);
        foreach (var at in new[] { 0.1, 0.5, 1.0 })
        {
            var c = Math.Clamp(at * l, HoopHalf + 0.01, Math.Max(HoopHalf + 0.01, l - HoopHalf));
            double x0 = c - HoopHalf, x1 = c + HoopHalf, r0 = R - HoopHalf, r1 = R + HoopHalf;
            for (var j = 0; j < n; j++)
            {
                double a0 = 2 * Math.PI * j / n, a1 = 2 * Math.PI * (j + 1) / n, am = (a0 + a1) / 2;
                Face(m, P(x0, r1, a0), P(x0, r1, a1), P(x1, r1, a1), P(x1, r1, a0), f.Dir(0, 1, am), col);
                Face(m, P(x0, r0, a0), P(x0, r0, a1), P(x1, r0, a1), P(x1, r0, a0), f.Dir(0, -1, am), col);
                Face(m, P(x1, r0, a0), P(x1, r0, a1), P(x1, r1, a1), P(x1, r1, a0), f.Dir(1, 0, am), col);
                Face(m, P(x0, r0, a0), P(x0, r0, a1), P(x0, r1, a1), P(x0, r1, a0), f.Dir(-1, 0, am), col);
            }
        }
        var strut = DesignMesh.Tone(col, 0.9);
        var top = Math.Max(HoopHalf + 0.01, l - HoopHalf); // (into the last hoop, not through it)
        for (var k = 0; k < 8; k++)
        {
            var a = Math.PI / 8 + k * Math.PI / 4;
            var da = StrutHalf / R;
            var foot = Math.Min(Foot(h, f, (R + StrutHalf) * dm, a, dm), Foot(h, f, (R - StrutHalf) * dm, a, dm)) / dm;
            double r0 = R - StrutHalf, r1 = R + StrutHalf, al = a - da, ar = a + da;
            // (a strut's four sides, square in section: out, in, and its two sides round)
            Face(m, P(foot, r1, al), P(foot, r1, ar), P(top, r1, ar), P(top, r1, al), f.Dir(0, 1, a), strut);
            Face(m, P(foot, r0, al), P(foot, r0, ar), P(top, r0, ar), P(top, r0, al), f.Dir(0, -1, a), strut);
            var side = f.Dir(0, 1, a - Math.PI / 2);
            Face(m, P(foot, r0, al), P(foot, r1, al), P(top, r1, al), P(top, r0, al), side, strut);
            Face(m, P(foot, r0, ar), P(foot, r1, ar), P(top, r1, ar), P(top, r0, ar), [-side[0], -side[1], -side[2]], strut);
        }
    }

    /// <summary>
    /// The shroud's colliders (DesignParts.Shrouds.cs), as point sets in the ship's frame: one round each of <paramref name="sectors"/> arcs,
    /// from the skin to its length, its inner corners set out so the hull between them stays outside the clear hole. Empty for none.
    /// </summary>
    public static List<List<double[]>> Hulls(ShipDesign d, HullBody h, Piece p, DesignScene.Place w, int sectors = 12)
    {
        var all = new List<List<double[]>>();
        if (!Has(p))
            return all;
        var f = FrameOf(d, h, p, w);
        var dm = Diameter(p);
        var l = Length(p) / dm;
        if (GroupOf(d, h, p, f, dm) is { } g)
            return JoinedHulls(p, f, dm, g, sectors);
        var st = Profile(p.Shroud, l);
        double ro = p.Shroud == Cage ? 0.61 : st.Max(s => s.Ro) * (p.Shroud == Box ? Math.Sqrt(1 + BoxFlat * BoxFlat) : 1);
        double hi = p.Shroud == Petals ? Math.Min(PetalHingeX, l) : p.Shroud == Cage ? l : HasEdge(p.Shroud) && p.ShroudEdge == Scarf ? 1.15 * l : HasEdge(p.Shroud) && p.ShroudEdge == Chevron ? l + ChevronOut : l;
        var half = Math.PI / sectors;
        var ri = (p.Shroud == Cage ? 0.54 : Hole) / Math.Cos(half); // (the chord between two inner corners at the clear hole, not inside it)
        var roC = ro / Math.Cos(half);
        for (var k = 0; k < sectors; k++)
        {
            double a0 = 2 * Math.PI * k / sectors, a1 = a0 + 2 * half;
            var pts = new List<double[]>(8);
            foreach (var x in new[] { -Sink / dm, hi })
                foreach (var (r, a) in new[] { (ri, a0), (ri, a1), (roC, a0), (roC, a1) })
                    pts.Add(f.At(x * dm, r * dm, a));
            all.Add(pts);
        }
        return all;
    }

    /// <summary>What this module does in every piece's life: saving, reading, drawing, the page's fields, keys and checks (<see cref="PieceFamily"/>).</summary>
    internal sealed class Family : PieceFamily
    {
        /// <summary>Written only on a piece with a shroud, so an older design's text and hash stay as they were.</summary>
        public override JsonObject Write(Piece p, JsonObject o)
        {
            if (!Has(p))
                return o;
            o["shroud"] = p.Shroud;
            if (p.ShroudLen != DefLen)
                o["shroudLen"] = p.ShroudLen;
            if (p.ShroudEdge != Plain)
                o["shroudEdge"] = p.ShroudEdge;
            if (p.ShroudPaint != HullPaint)
                o["shroudPaint"] = p.ShroudPaint;
            if (!p.ShroudJoin)
                o["shroudJoin"] = false;
            return o;
        }

        public override Piece Read(JsonObject o, Piece p)
        {
            if (!Takes(p.Kind) || (string?)o["shroud"] is not { } s || Array.IndexOf(Styles, s) < 0)
                return p;
            p.Shroud = s;
            p.ShroudLen = Snap(o["shroudLen"] is { } l ? (int)Math.Round((double)l) : DefLen);
            p.ShroudEdge = (string?)o["shroudEdge"] is { } e && Array.IndexOf(Edges, e) >= 0 ? e : Plain;
            p.ShroudPaint = (string?)o["shroudPaint"] is { } c && Array.IndexOf(Paints, c) >= 0 ? c : HullPaint;
            p.ShroudJoin = o["shroudJoin"] is not { } j || (bool)j;
            return p;
        }

        /// <summary>The page's fields of an engine that takes a shroud.</summary>
        public override string SceneJson(ShipDesign d, Piece p, DesignScene.Place w)
        {
            if (!Takes(p.Kind))
                return "";
            var sb = new StringBuilder();
            sb.Append(",\"shroud\":").Append(DesignScene.Q(p.Shroud)).Append(",\"shroudLen\":").Append(p.ShroudLen);
            sb.Append(",\"shroudEdge\":").Append(DesignScene.Q(p.ShroudEdge)).Append(",\"shroudPaint\":").Append(DesignScene.Q(p.ShroudPaint));
            sb.Append(",\"shroudJoin\":").Append(p.ShroudJoin ? "true" : "false");
            sb.Append(",\"shroudD\":").Append(ShipDesign.S(Diameter(p))).Append(",\"shroudL\":").Append(ShipDesign.S(Has(p) ? Length(p) : 0));
            return sb.ToString();
        }

        /// <summary>The page's setPiece fields shroud, shroudLen, shroudEdge, shroudPaint and shroudJoin; an error text, or empty.</summary>
        public override string Set(ShipDesign d, Piece p, JsonObject o)
        {
            if (o["shroud"] is null && o["shroudLen"] is null && o["shroudEdge"] is null && o["shroudPaint"] is null && o["shroudJoin"] is null)
                return "";
            if (!Takes(p.Kind))
                return "only an engine through the skin takes a shroud";
            if (o["shroud"] is { } sn)
            {
                if ((string?)sn is not { } s || Array.IndexOf(Styles, s) < 0)
                    return "no such shroud";
                p.Shroud = s;
            }
            if (o["shroudLen"] is { } ln)
                p.ShroudLen = Snap((int)Math.Round((double)ln));
            if (o["shroudEdge"] is { } en)
            {
                if ((string?)en is not { } e || Array.IndexOf(Edges, e) < 0)
                    return "no such edge";
                p.ShroudEdge = e;
            }
            if (o["shroudPaint"] is { } pn)
            {
                if ((string?)pn is not { } c || Array.IndexOf(Paints, c) < 0)
                    return "no such paint";
                p.ShroudPaint = c;
            }
            if (o["shroudJoin"] is { } jn)
                p.ShroudJoin = (bool)jn;
            return "";
        }
    }
}
