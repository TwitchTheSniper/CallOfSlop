using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// Ship fittings (Constructs/Parts/Ship: RCS thrusters, the washroom, galley, couch, grow rack and engine block, which the Zero Day,
/// its Shuttle and Limpet use) and the module designs (Module*.json), with the shared helpers ShipFlight, ModuleSocket and
/// FittedModule. The Rust Bucket this generator drew was deleted (Karl, 2026-11-28: ships come from the Ship Designer).
/// </summary>
public sealed class ShipParts : IPartGenerator
{
    public string Name => "ship_parts";

    private const string Out = "Constructs/Parts/Ship";
    private const string BpOut = "Constructs/Blueprints";
    private const string Group = "Ship";
    private const double T = 0.04; // a facet's thickness

    // The hull's colours: a rust bucket is patched with whatever was to hand. Base: the tan paint; trim: the dark plate and frames;
    // accent (under a tenth): hazard ochre, primer red, the lamps.
    private const string Patch = "#5d7468", Rust = "#6e3f26", 
        Stripe = "#b08a2e", Frame = "#2c2a28", 
        
        Grow = "#4f8a3a", Leaf = "#6fb04a";

    private static double[] Sub(double[] a, double[] b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];

    private static double[] Cross(double[] a, double[] b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];

    private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

    private static double[] Unit(double[] a)
    {
        var l = Math.Sqrt(Dot(a, a));
        return [a[0] / l, a[1] / l, a[2] / l];
    }

    private static void Put(Part p, PyDict? b) => p.Add(b!);

    /// <summary>A flat plate through the points (a convex polygon), T thick about them: a "hull" shape, drawn only.</summary>
    private static void Plate(Part p, double[][] pts, string color, string finish = "rusty paint", bool glass = false, bool paint = false, bool glow = false, double thick = T)
    {
        double[]? n = null;
        for (var i = 2; i < pts.Length && n == null; i++)
        {
            var c = Cross(Sub(pts[1], pts[0]), Sub(pts[i], pts[0]));
            if (Dot(c, c) > 1e-8)
                n = Unit(c);
        }
        if (n == null)
            return;
        var both = new List<double[]>();
        foreach (var q in pts)
            foreach (var s in new[] { -1, 1 })
                both.Add([.. Enumerable.Range(0, 3).Select(k => Py.Round(q[k] + s * n[k] * thick / 2, 4))]);
        double[] mn = [.. Enumerable.Range(0, 3).Select(k => both.Min(q => q[k]))];
        double[] mx = [.. Enumerable.Range(0, 3).Select(k => both.Max(q => q[k]))];
        var shape = Kw(("shape", "hull"), ("points", both.Select(q => (object?)q.Select(x => (object?)x).ToList()).ToList()));
        if (!paint)
            shape["paintable"] = false;
        if (!glass && !glow)
            shape["finish"] = finish;
        if (glow)
            shape["glow"] = true;
        Put(p, Box(mn, mx, color, detail: true, glass: glass, shape: shape));
    }

    /// <summary>A quad as one plate when flat, else as two triangles.</summary>
    private static void Quad(Part p, double[] a, double[] b, double[] c, double[] d, string color, string finish = "rusty paint", bool glass = false, bool paint = false)
    {
        var n = Cross(Sub(b, a), Sub(c, a));
        var flat = Dot(n, n) < 1e-10 || Math.Abs(Dot(Unit(n), Sub(d, a))) < 0.002;
        if (flat)
            Plate(p, [a, b, c, d], color, finish, glass, paint);
        else
        {
            Plate(p, [a, b, c], color, finish, glass, paint);
            Plate(p, [a, c, d], color, finish, glass, paint);
        }
    }

    /// <summary>A convex solid between two outlines (drawn only).</summary>
    private static void Prism(Part p, double[][] a, double[][] b, string color, string finish, bool glow = false, bool paint = false)
    {
        var both = a.Concat(b).Select(q => q.Select(x => Py.Round(x, 4)).ToArray()).ToList();
        double[] mn = [.. Enumerable.Range(0, 3).Select(k => both.Min(q => q[k]))];
        double[] mx = [.. Enumerable.Range(0, 3).Select(k => both.Max(q => q[k]))];
        var shape = Kw(("shape", "hull"), ("points", both.Select(q => (object?)q.Select(x => (object?)x).ToList()).ToList()));
        if (!paint)
            shape["paintable"] = false;
        if (glow)
            shape["glow"] = true;
        else
            shape["finish"] = finish;
        Put(p, Box(mn, mx, color, detail: true, shape: shape));
    }

    private static double[] Lo(double x0, double y0, double z0, double x1, double y1, double z1) => [Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1)];

    private static double[] Hi(double x0, double y0, double z0, double x1, double y1, double z1) => [Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1)];

    private static void LBox(Part p, double x0, double y0, double z0, double x1, double y1, double z1, string? color, string? finish = null, bool detail = false, bool hidden = false, bool glow = false)
    {
        PyDict? shape = null;
        if (finish != null || glow)
        {
            shape = new PyDict();
            if (finish != null)
                shape["finish"] = finish;
            if (glow)
                shape["glow"] = true;
        }
        p.Add(hidden ? Box(Lo(x0, y0, z0, x1, y1, z1), Hi(x0, y0, z0, x1, y1, z1), hidden: true) : Box(Lo(x0, y0, z0, x1, y1, z1), Hi(x0, y0, z0, x1, y1, z1), color!, detail: detail, shape: shape));
    }

    // The stern pods' and the saddle tanks' middles and sizes (Sx metres), the main drives' and lift jets' pushes (N).
    private const double JetBurn = 3.0; // (l/s per MN, as the shipped jets)
    internal const double RcsForce = 80000, HeavyRcsForce = 250000; // N: the attitude jets (Karl, 2026-11-15: a ship needs thrusters pointing every way to turn every way)

    /// <summary>
    /// An attitude jet: a small housing with a hazard band and a bell, its exhaust away from its base. One part, hung on sockets facing every way: a flight stabilizer
    /// works out what each does, so a ship with them round its ends turns about any axis and stops any way (the Rust Bucket and the Magpie carry them).
    /// </summary>
    internal static Part Rcs(string name, double force, double k)
    {
        var p = new Part(name, Small, "Ship fittings", $"An attitude jet: {force / 1000:0} kN out of a small bell. Fit them round a ship's ends pointing every way, and a flight stabilizer turns it about any axis and stops it any way.", role: "thruster", tool: "wrench", material: "steel", color: Frame, group: Group);
        p.Add(Box([-0.15 * k, -0.16 * k, -0.15 * k], [0.15 * k, -0.003, 0.15 * k], "#3a3836", shape: Kw(("finish", "dirty steel"))));
        p.Add(Box([-0.154 * k, -0.12 * k, -0.154 * k], [0.154 * k, -0.09 * k, 0.154 * k], Stripe, detail: true, shape: Kw(("finish", "hazard paint"))));
        for (var i = 0; i < 8; i++)
            Quad(p, RingY(0.06 * k, -0.16 * k, i), RingY(0.06 * k, -0.16 * k, i + 1), RingY(0.11 * k, -0.3 * k, i + 1), RingY(0.11 * k, -0.3 * k, i), "#2a2624", "soot");
        Plate(p, [.. Enumerable.Range(0, 8).Select(i => RingY(0.055 * k, -0.17 * k, i))], "#ff8a3a", glow: true);
        p.Add(Box([-0.11 * k, -0.3 * k, -0.11 * k], [0.11 * k, -0.16 * k, 0.11 * k], hidden: true));
        p.Sock("base", [0, 0, 0], "+y");
        p.Set(("thruster", Kw(("force", force), ("spool", 0.25), ("exhaust", "-y"), ("at", Py.L(0, Py.Round(-0.3 * k, 4), 0)), ("burnRate", Py.Round(force / 1e6 * JetBurn, 4)), ("rcs", true))), ("ports", Py.L(BigDriveParts.PipePort("Fuel in", "in", [Math.Round(0.15 * k, 3), Math.Round(-0.05 * k, 3), 0], "+x", "fuel"))));
        p.Set(("flame", Py.L(Kw(("at", Py.L(0, Py.Round(-0.3 * k, 4), 0)), ("dir", "-y"), ("radius", Py.Round(0.08 * k, 4)), ("length", Py.Round(1.1 * k, 4)), ("kind", "Rocket")))));
        return p.Stats(Math.Round(90 * k * k * k), 1500, 12, 3.0);
    }

    /// <summary>An octagon's corner (part-local, about the origin) at radius rr, height y in the xz plane (a ring across y).</summary>
    private static double[] RingY(double rr, double y, int i)
    {
        var a = Math.PI / 8 + i * Math.PI / 4;
        return [Py.Round(rr * Math.Cos(a), 4), y, Py.Round(rr * Math.Sin(a), 4)];
    }

    private static Part Fitting(string name, string desc, string role = "frame") =>
        new(name, Small, "Ship fittings", desc, role: role, tool: "wrench", material: "steel", color: "#c8ccc6", group: Group);

    /// <summary>Furniture sockets: on the floor, against a wall (its back at local -z, 0.125 m up, as the colony's furniture).</summary>
    private static void FurnitureSockets(Part p, double back, double top)
    {
        p.Sock("bottom", [0, 0, 0], "-y");
        p.Sock("top", [0, top, 0], "+y");
        p.Sock("wall", [0, 0.125, -back], "-z");
    }

    private static Part Toilet()
    {
        var p = Fitting("Ship Toilet", "A steel toilet with a vacuum flush. Rinse before use.");
        p.Add(Box([-0.2, 0, -0.35], [0.2, 0.4, 0.15], "#c8ccc6", shape: Kw(("finish", "chrome"))));
        p.Add(Box([-0.22, 0.4, -0.3], [0.22, 0.44, 0.2], "#30302e", detail: true, shape: Kw(("finish", "plastic"))));
        p.Add(Box([-0.22, 0.4, -0.35], [0.22, 0.85, -0.2], "#c8ccc6", shape: Kw(("finish", "chrome"))));
        p.Add(Box([0.12, 0.7, -0.2], [0.2, 0.76, -0.12], "#d03020", detail: true, shape: Kw(("finish", "plastic"))));
        FurnitureSockets(p, 0.35, 0.85);
        return p.Stats(30, 120, 4, 2.0);
    }

    private static Part Basin()
    {
        var p = Fitting("Ship Basin", "A small steel basin with a mirror. The cold tap works.");
        p.Add(Box([-0.3, 0.75, -0.22], [0.3, 0.9, 0.18], "#c8ccc6", shape: Kw(("finish", "chrome"))));
        p.Add(Box([-0.05, 0, -0.22], [0.05, 0.75, -0.12], "#8a8e8a", shape: Kw(("finish", "steel"))));
        p.Add(Box([-0.25, 0.86, -0.17], [0.25, 0.91, 0.13], "#5c6a70", detail: true, shape: Kw(("finish", "steel"))));
        p.Add(Box([-0.03, 0.9, -0.2], [0.03, 1.05, -0.12], "#c8ccc6", detail: true, shape: Kw(("finish", "chrome"))));
        p.Add(Box([-0.28, 1.15, -0.22], [0.28, 1.7, -0.19], "#a8c0c8", detail: true, glass: true));
        p.Add(Box([-0.05, 0, -0.22], [0.05, 0.02, -0.12], "#8a8e8a", detail: true));
        FurnitureSockets(p, 0.22, 0.9);
        return p.Stats(20, 80, 3, 2.0);
    }

    private static Part Shower()
    {
        var p = Fitting("Shower Stall", "A one-person shower: a tray, a curtain rail and a head that spits.");
        p.Add(Box([-0.45, 0, -0.45], [0.45, 0.08, 0.45], "#c8ccc6", shape: Kw(("finish", "ceramic tiles"))));
        p.Add(Box([-0.45, 0.08, -0.45], [-0.42, 2.1, 0.45], "#c8ccc6", shape: Kw(("finish", "ceramic tiles"))));
        p.Add(Box([0.42, 0.08, -0.45], [0.45, 2.1, 0.45], "#c8ccc6", shape: Kw(("finish", "ceramic tiles"))));
        p.Add(Box([-0.42, 2.06, 0.4], [0.42, 2.1, 0.44], "#8a8e8a", detail: true, shape: Kw(("finish", "chrome"))));
        p.Add(Box([-0.42, 0.3, 0.41], [-0.1, 2.06, 0.43], "#9fb8a8", detail: true, shape: Kw(("finish", "fabric"))));
        p.Add(Box([-0.06, 1.9, -0.43], [0.06, 1.98, -0.3], "#c8ccc6", detail: true, shape: Kw(("finish", "chrome"))));
        p.Add(Box([-0.1, 0.081, -0.1], [0.1, 0.095, 0.1], "#30302e", detail: true));
        FurnitureSockets(p, 0.45, 2.1);
        return p.Stats(60, 150, 3, 3.0);
    }

    /// <summary>Sockets of the building kit's furniture (Interior: bottom, top, back at half height, the sides), so a ship's own fitting
    /// takes a stock one's place in the blueprint.</summary>
    private static void StockSockets(Part p, double w, double h, double d)
    {
        p.Sock("bottom", [0, 0, 0], "-y");
        p.Sock("top", [0, h, 0], "+y");
        p.Sock("back", [0, h / 2, -d / 2], "-z");
        p.Sock("+x", [w / 2, h / 2, 0], "+x");
        p.Sock("-x", [-w / 2, h / 2, 0], "-x");
    }

    private static PyDict Shelf(double[] mn, double[] mx, string label) => new()
    {
        ["slots"] = new List<object?> { new PyDict { ["min"] = mn.Select(v => (object?)Py.Round(v, 3)).ToList(), ["max"] = mx.Select(v => (object?)Py.Round(v, 3)).ToList(), ["label"] = label } },
    };

    /// <summary>The galley's range, built for a ship that pitches (Karl, 2026-11-15: the stock stove was a house's): bolted to the
    /// bulkhead on a plinth, two induction plates with pan clamps and a fiddle rail, a pot strapped down, a dogged oven door, a grab
    /// bar to hold in a bad burn, an extractor hood. The stock Galley Stove's size and sockets, so it hangs where that did.</summary>
    private static Part GalleyRange()
    {
        double w = 1.0, h = 0.9, d = 0.7;
        var p = Fitting("Ship Galley Range", "A galley range bolted to the bulkhead: two plates with pan clamps, a dogged oven and a grab bar for when the drive coughs.", role: "storage");
        const string Dark = "#2a2826", Chrome = "#8a8e8a";
        // The plinth (set back, dark), the carcass in the hull's green, the hob plate.
        LBox(p, -0.46, 0, -0.33, 0.46, 0.1, 0.31, Dark, "dirty steel");
        // (a shell round the oven, so the oven's slot has room: back, sides, floor, the band under the hob, the stiles round the door)
        LBox(p, -0.5, 0.1, -0.35, 0.5, 0.72, -0.31, Patch, "rusty paint");
        foreach (var sx in new[] { -1, 1 })
        {
            LBox(p, sx * 0.46, 0.1, -0.31, sx * 0.5, 0.72, 0.35, Patch, "rusty paint");
            LBox(p, sx * 0.38, 0.14, 0.33, sx * 0.46, 0.72, 0.35, Patch, "rusty paint");
        }
        LBox(p, -0.46, 0.1, -0.31, 0.46, 0.14, 0.35, Patch, "rusty paint");
        LBox(p, -0.38, 0.14, 0.33, 0.38, 0.17, 0.35, Patch, "rusty paint");
        LBox(p, -0.5, 0.72, -0.35, 0.5, 0.86, 0.35, Patch, "rusty paint");
        LBox(p, -0.505, 0.86, -0.35, 0.505, 0.9, 0.355, "#3a3836", "steel");
        // Two induction plates, the right one warm; a pot on the left one under a clamp bar on posts.
        LBox(p, -0.42, 0.9, -0.22, -0.04, 0.904, 0.16, "#1c1b1a", "steel", detail: true);
        LBox(p, 0.04, 0.9, -0.22, 0.42, 0.904, 0.16, "#1c1b1a", "steel", detail: true);
        LBox(p, 0.12, 0.904, -0.14, 0.34, 0.907, 0.08, "#ff7a2a", detail: true, glow: true);
        LBox(p, -0.36, 0.904, -0.17, -0.1, 1.06, 0.11, Chrome, "steel");
        LBox(p, -0.375, 1.06, -0.185, -0.085, 1.08, 0.125, Dark, "dirty steel", detail: true);
        LBox(p, -0.4, 1.08, -0.045, -0.06, 1.095, -0.015, Stripe, "hazard paint", detail: true);
        foreach (var x in new[] { -0.415, -0.06 })
            LBox(p, x - 0.012, 0.904, -0.05, x + 0.012, 1.095, -0.01, Frame, "dirty steel", detail: true);
        // The fiddle rail round the front and sides, on posts.
        LBox(p, -0.48, 0.975, 0.315, 0.48, 0.995, 0.335, Chrome, "chrome", detail: true);
        foreach (var sx in new[] { -1, 1 })
        {
            LBox(p, sx * 0.462, 0.972, -0.3, sx * 0.482, 0.992, 0.312, Chrome, "chrome", detail: true);
            LBox(p, sx * 0.47 - 0.008, 0.9, 0.318, sx * 0.47 + 0.008, 0.975, 0.332, Chrome, "chrome", detail: true);
        }
        // The control strip (knobs, a red ready light), the oven door with its window, dogs at the corners, a lever latch.
        LBox(p, -0.45, 0.74, 0.35, 0.45, 0.84, 0.372, Dark, "dirty steel", detail: true);
        foreach (var x in new[] { -0.3, -0.15, 0.0 })
            LBox(p, x - 0.025, 0.765, 0.372, x + 0.025, 0.815, 0.392, "#c8ccc6", "plastic", detail: true);
        LBox(p, 0.28, 0.775, 0.372, 0.32, 0.805, 0.38, "#ff3020", detail: true, glow: true);
        LBox(p, -0.4, 0.17, 0.35, 0.4, 0.7, 0.374, "#3a3f45", "painted steel", detail: true);
        LBox(p, -0.25, 0.36, 0.374, 0.25, 0.56, 0.378, "#3a3020", detail: true);
        foreach (var x in new[] { -0.37, 0.37 })
            foreach (var y in new[] { 0.2, 0.67 })
                LBox(p, x - 0.025, y - 0.02, 0.374, x + 0.025, y + 0.02, 0.392, Frame, "dirty steel", detail: true);
        LBox(p, 0.22, 0.6, 0.374, 0.34, 0.64, 0.41, Stripe, "hazard paint", detail: true);
        // The grab bar on stand-offs; bolts through the plinth's flange; a rust streak from a bolt.
        LBox(p, -0.42, 0.875, 0.43, 0.42, 0.9, 0.455, Chrome, "chrome", detail: true);
        foreach (var x in new[] { -0.4, 0.4 })
            LBox(p, x - 0.012, 0.876, 0.355, x + 0.012, 0.899, 0.43, Chrome, "chrome", detail: true);
        foreach (var x in new[] { -0.42, 0.42 })
        {
            LBox(p, x - 0.03, 0.03, 0.31, x + 0.03, 0.07, 0.33, Frame, "dirty steel", detail: true);
            LBox(p, x - 0.01, 0.1, 0.35, x + 0.01, 0.3, 0.354, Rust, "rust", detail: true);
        }
        // The splashback up the bulkhead and the extractor hood over the plates, its grille and hazard edge.
        LBox(p, -0.5, 0.9, -0.35, 0.5, 1.5, -0.32, Chrome, "steel");
        LBox(p, 0.18, 0.93, -0.319, 0.22, 1.45, -0.316, Rust, "rust", detail: true);
        LBox(p, -0.5, 1.5, -0.35, 0.5, 1.75, 0.05, Frame, "dirty steel");
        LBox(p, -0.4, 1.496, -0.28, 0.4, 1.5, 0.0, "#1c1b1a", "dirty steel", detail: true);
        LBox(p, -0.505, 1.51, 0.05, 0.505, 1.55, 0.056, Stripe, "hazard paint", detail: true);
        p.Set(("storage", Shelf([-0.37, 0.18, -0.3], [0.37, 0.7, 0.32], "oven")));
        StockSockets(p, w, h, d);
        return p.Stats(120, 300, 4, 2.0);
    }

    /// <summary>The galley's table: a laminate top with a raised lip so nothing slides off, on two posts bolted to the deck, a shelf
    /// between them. The stock Mess Table's size and sockets.</summary>
    private static Part MessTable()
    {
        double w = 1.8, h = 0.75, d = 0.9;
        var p = Fitting("Ship Mess Table", "A crew table bolted to the deck, with a lip round the edge: what is set on it stays on it.", role: "storage");
        LBox(p, -0.9, 0.7, -0.45, 0.9, 0.75, 0.45, "#6b7068", "plastic");
        LBox(p, -0.9, 0.75, 0.42, 0.9, 0.775, 0.45, Frame, "dirty steel", detail: true);
        LBox(p, -0.9, 0.75, -0.45, 0.9, 0.775, -0.42, Frame, "dirty steel", detail: true);
        foreach (var sx in new[] { -1, 1 })
        {
            LBox(p, sx * 0.87, 0.75, -0.42, sx * 0.9, 0.772, 0.42, Frame, "dirty steel", detail: true);
            var x = sx * 0.55;
            LBox(p, x - 0.06, 0.05, -0.06, x + 0.06, 0.7, 0.06, Frame, "dirty steel");
            LBox(p, x - 0.18, 0, -0.18, x + 0.18, 0.05, 0.18, "#2a2826", "dirty steel");
            foreach (var bx in new[] { -0.13, 0.13 })
                foreach (var bz in new[] { -0.13, 0.13 })
                    LBox(p, x + bx - 0.02, 0.05, bz - 0.02, x + bx + 0.02, 0.07, bz + 0.02, "#8a8e8a", "steel", detail: true);
            // A worn patch where elbows go.
            LBox(p, sx * 0.3 - 0.2, 0.75, 0.12, sx * 0.3 + 0.2, 0.752, 0.38, "#7d8279", "worn paint", detail: true);
        }
        LBox(p, -0.49, 0.3, -0.3, 0.49, 0.33, 0.3, Frame, "dirty steel");
        p.Set(("storage", Shelf([-0.45, 0.34, -0.28], [0.45, 0.66, 0.28], "shelf")));
        StockSockets(p, w, h, d);
        return p.Stats(70, 200, 3, 2.0);
    }

    /// <summary>The rust bucket's flight couch (Karl, 2026-11-15: "incredibly worn ... spring coming out from the bottom, worn fabric.
    /// I'm thinking winnebago vibe"): an old camper's captain's chair on a swivel pedestal, in faded mustard with brown, orange and cream
    /// stripes, a split cushion showing its foam, duct tape on the backrest, a headrest knocked askew, padded armrests (one worn through),
    /// a taped stick and a frayed lap belt. One spring has come up through the cushion. The Seat's
    /// sockets and seat height, so it stands where a Seat did.</summary>
    private static Part WornCouch()
    {
        var p = Fitting("Worn Flight Couch", "A camper's old captain's chair bolted to a swivel post. A spring is coming through the seat, the fabric is older than you, and it is the most comfortable seat aboard. Link it to a Driving or Turret Module.", role: "seat");
        const string Fabric = "#a8875a", Brown = "#6b4226", Orange = "#b8602e", Cream = "#d6c69c", Foam = "#dcc77a", Tape = "#9a9c98", Chrome = "#8a8e8a", Dark = "#2a2826";
        // The pedestal: a foot plate bolted down, the post with a rust streak, the swivel plate, two side rails left of the seat pan.
        LBox(p, -0.26, 0, -0.26, 0.26, 0.04, 0.26, Dark, "dirty steel");
        foreach (var bx in new[] { -0.21, 0.21 })
            foreach (var bz in new[] { -0.21, 0.21 })
                LBox(p, bx - 0.02, 0.04, bz - 0.02, bx + 0.02, 0.055, bz + 0.02, Chrome, "steel", detail: true);
        LBox(p, -0.07, 0.04, -0.07, 0.07, 0.3, 0.07, Chrome, "steel");
        LBox(p, -0.02, 0.06, -0.074, 0.0, 0.26, -0.07, Rust, "rust", detail: true);
        LBox(p, -0.2, 0.3, -0.2, 0.2, 0.33, 0.2, Frame, "dirty steel");
        foreach (var sx in new[] { -1, 1 })
            LBox(p, sx * 0.27, 0.33, -0.28, sx * 0.3, 0.366, 0.3, Frame, "dirty steel");
        // The cushion, sagging at the front, a worn patch where you sit and a split with the foam showing.
        LBox(p, -0.3, 0.37, -0.3, 0.3, 0.52, 0.28, Fabric, "fabric");
        LBox(p, -0.18, 0.508, -0.2, 0.16, 0.525, 0.12, "#c4a878", "fabric", detail: true);
        LBox(p, 0.04, 0.51, -0.285, 0.17, 0.527, -0.21, Foam, "rubber", detail: true);
        LBox(p, -0.12, 0.33, -0.306, 0.1, 0.368, -0.292, Fabric, "fabric", detail: true); // (the torn bottom hanging at the front)
        // The lap belt lies across the cushion, its buckle undone, the other end hanging down the side.
        LBox(p, -0.302, 0.51, -0.13, 0.2, 0.53, -0.07, "#7a2f2a", "fabric", detail: true);
        LBox(p, 0.2, 0.512, -0.14, 0.26, 0.536, -0.06, Chrome, "chrome", detail: true);
        LBox(p, -0.316, 0.24, -0.13, -0.299, 0.527, -0.07, "#7a2f2a", "fabric", detail: true);
        // The backrest with the camper's stripes across its face, duct tape over a split, a patch on its back.
        LBox(p, -0.3, 0.52, 0.2, 0.3, 1.2, 0.38, Fabric, "fabric");
        foreach (var (y0, y1, c) in new[] { (0.68, 0.74, Brown), (0.74, 0.79, Orange), (0.79, 0.83, Cream), (0.83, 0.88, Orange), (0.88, 0.94, Brown) })
            LBox(p, -0.297, y0, 0.194, 0.297, y1, 0.2, c, "fabric", detail: true);
        LBox(p, -0.27, 1.0, 0.184, -0.07, 1.04, 0.2, Tape, "plastic", detail: true);
        LBox(p, -0.19, 0.945, 0.18, -0.15, 1.12, 0.197, Tape, "plastic", detail: true);
        LBox(p, 0.1, 0.56, 0.38, 0.26, 0.8, 0.384, "#5a6a4a", "fabric", detail: true);
        // The headrest on two posts, knocked to one side.
        foreach (var x in new[] { -0.07, 0.13 })
            LBox(p, x - 0.012, 1.19, 0.285, x + 0.012, 1.215, 0.309, Chrome, "chrome", detail: true);
        LBox(p, -0.14, 1.207, 0.23, 0.2, 1.39, 0.36, Fabric, "fabric");
        LBox(p, -0.137, 1.27, 0.226, 0.197, 1.31, 0.23, Orange, "fabric", detail: true);
        // The armrests on their brackets; the right one worn through to the foam, a stick on the left with tape round its grip.
        foreach (var sx in new[] { -1, 1 })
        {
            LBox(p, sx * 0.32 - 0.015, 0.37, -0.18, sx * 0.32 + 0.015, 0.665, -0.14, Chrome, "steel", detail: true);
            LBox(p, sx * 0.31, 0.66, -0.25, sx * 0.37, 0.72, 0.18, Brown, "fabric");
        }
        LBox(p, 0.315, 0.72, -0.1, 0.365, 0.724, 0.06, Foam, "rubber", detail: true);
        LBox(p, -0.355, 0.72, -0.235, -0.325, 0.9, -0.205, Dark, "rubber", detail: true);
        LBox(p, -0.358, 0.79, -0.238, -0.322, 0.82, -0.202, Tape, "plastic", detail: true);
        LBox(p, -0.348, 0.9, -0.228, -0.332, 0.906, -0.212, "#ff3020", detail: true, glow: true);
        // One spring come up through the split in the cushion, right where you sit (Karl: "just one spring").
        for (var i = 0; i < 4; i++)
        {
            double x = 0.105 + i * 0.006, z = -0.2475, y = 0.545 + i * 0.03;
            if (i % 2 == 0)
                LBox(p, x - 0.04, y - 0.01, z - 0.01, x + 0.04, y + 0.01, z + 0.01, Chrome, "steel", detail: true);
            else
                LBox(p, x - 0.01, y - 0.01, z - 0.03, x + 0.01, y + 0.01, z + 0.03, Chrome, "steel", detail: true);
            // (the wire between rings: a detail box grows to 16 mm, so the rings are 20 mm and no face lines up)
            if (i < 3)
                LBox(p, x - 0.008, y - 0.006 - (i == 0 ? 0.035 : 0), z - 0.008, x + 0.008, y + 0.03, z + 0.008, Rust, "rust", detail: true);
        }
        p.Sock("bottom", [0, 0, 0], "-y");
        p.Sock("back", [0, 0.6, 0.38], "+z");
        p.Set(("seat", Kw(("at", Py.L(0, -0.03, 0)))));
        return p.Stats(40, 140, 3, 2.0);
    }

    private static Part GrowRack()
    {
        var p = Fitting("Grow Rack 2 m", "Three trays of hydroponic greens under lamps, fed from a drip line. Lettuce, mostly.");
        p.Add(Box([-1.0, 0, -0.3], [-0.95, 2.0, 0.3], "#8a8e8a", shape: Kw(("finish", "steel"))));
        p.Add(Box([0.95, 0, -0.3], [1.0, 2.0, 0.3], "#8a8e8a", shape: Kw(("finish", "steel"))));
        foreach (var y in new[] { 0.3, 0.95, 1.6 })
        {
            p.Add(Box([-0.95, y, -0.28], [0.95, y + 0.1, 0.28], "#e0e0d8", shape: Kw(("finish", "plastic"))));
            for (var i = 0; i < 6; i++)
            {
                var x = -0.8 + i * 0.32;
                var h = 0.16 + 0.05 * ((i * 7 + (int)(y * 10)) % 3);
                p.Add(Box([x - 0.12, y + 0.1, -0.2], [x + 0.12, y + 0.1 + h, 0.2], i % 2 == 0 ? Leaf : Grow, detail: true, shape: Kw(("finish", "fabric"))));
            }
            p.Add(Box([-0.9, y + 0.5, -0.08], [0.9, y + 0.53, 0.08], "#f0b0f0", detail: true, shape: Kw(("glow", true))));
        }
        p.Add(Box([-0.95, 1.95, -0.3], [0.95, 1.98, -0.26], "#3a6080", detail: true, shape: Kw(("finish", "rubber"))));
        FurnitureSockets(p, 0.3, 2.0);
        return p.Stats(70, 200, 3, 3.0);
    }

    private static Part EngineBlock()
    {
        var p = Fitting("Ship Engine Block", "The rust bucket's main drive core: a fusion bottle older than its pilot, held together with clamps and hope.", role: "frame");
        p.Set(("tool", "welder"));
        p.Add(Box([-1.0, 0, -0.9], [1.0, 0.3, 0.9], "#2c2a28", shape: Kw(("finish", "dirty steel"))));
        // The bottle: an octagonal drum on its side, along z, banded.
        double[] O(double z, double r, int i)
        {
            var a = Math.PI / 8 + i * Math.PI / 4;
            return [r * Math.Cos(a), 1.15 + r * Math.Sin(a), z];
        }
        Prism(p, [.. Enumerable.Range(0, 8).Select(i => O(-0.85, 0.8, i))], [.. Enumerable.Range(0, 8).Select(i => O(0.85, 0.8, i))], "#6a5a48", "rusty paint");
        p.Add(Box([-0.55, 0.3, -0.55], [0.55, 1.95, 0.55], hidden: true));
        foreach (var z in new[] { -0.5, 0.0, 0.5 })
            Prism(p, [.. Enumerable.Range(0, 8).Select(i => O(z - 0.05, 0.84, i))], [.. Enumerable.Range(0, 8).Select(i => O(z + 0.05, 0.84, i))], Stripe, "hazard paint");
        p.Add(Box([-0.2, 1.9, -0.2], [0.2, 2.25, 0.2], "#3a3836", shape: Kw(("finish", "steel"))));
        p.Add(Box([-0.08, 2.25, -0.08], [0.08, 2.48, 0.08], "#8a8e8a", shape: Kw(("finish", "steel")))); // (2.48: on its 3x3 module plug, 0.22 m up, it clears the deck over it)
        p.Add(Box([-0.9, 0.6, 0.86], [-0.5, 1.0, 0.9], "#40ff90", detail: true, shape: Kw(("glow", true))));
        p.Add(Box([0.5, 0.6, 0.86], [0.9, 0.7, 0.9], "#ffb030", detail: true, shape: Kw(("glow", true))));
        p.Sock("bottom", [0, 0, 0], "-y");
        return p.Stats(3000, 2500, 30, 12.0);
    }

    /// <summary>A ship's flight stabilizer settings: Ship keys (FlightPattern.Ship), the nose on the mouse.</summary>
    /// <summary>A ship's stabilizer on Ship keys, the nose on the mouse. <paramref name="pitchDamping"/> (percent, 0 the default) for a light ship on long-levered lift jets:
    /// pointed down past what its jets can hold up, it sinks and comes back level slowly unless its pitch loop is stiffer (the Magpie, the Satchel).</summary>
    internal static PyDict ShipFlight(int pitchDamping = 0)
    {
        var d = new PyDict { ["keys"] = "Ship", ["mouseAim"] = true };
        if (pitchDamping > 0)
            d["pitchDamping"] = pitchDamping;
        return d;
    }

    /// <summary>A Module Socket W x L centred on step <paramref name="on"/>'s socket, with its kind (the table's order) and keying. Its step.</summary>
    internal static int ModuleSocket(BuildingParts.Blueprint bp, int on, string sock, int w, int l, int kind = 0, bool keyed = false, double above = 0)
    {
        var s = bp.Hang($"Module Socket {w}x{l}", on, sock, "bc");
        var cfg = new PyDict();
        if (kind != 0)
            cfg["modKind"] = kind;
        if (keyed)
            cfg["modKeyed"] = 1;
        if (above > 0)
            cfg["modAbove"] = above;
        if (cfg.Count > 0)
            bp.Steps[s]["config"] = cfg;
        return s;
    }

    /// <summary>A module fitted to a plate: its plug, then <paramref name="part"/> by <paramref name="by"/> on the plug's middle, unturned in the ship as it stood before the retrofit. The part's step.</summary>
    internal static int FittedModule(BuildingParts.Blueprint bp, int plate, int w, int l, string part, string by)
    {
        var plug = bp.Hang($"Module Plug {w}x{l}", plate, "module", "module");
        return bp.HangTurned(part, plug, ModuleSocketParts.CentreTop(w, l), by, BuildingParts.R0);
    }

    /// <summary>The rust bucket's module designs (module-sockets.md 11): what its sockets hold, to fit again or swap in.</summary>
    internal static readonly (string File, string Name, int W, int L, string Primary, string Part, string By, string About)[] Designs =
    [
        ("LongRangeSensor1x1", "Module Long Range Sensor 1x1", 1, 1, "sensor", "Long Range Sensor", "-y", "a Long Range Sensor: the radar's scope in every seat"),
    ];

    public void Make(PartOutput o)
    {
        List<Part> parts =
        [
            Rcs("RCS Thruster", RcsForce, 1.0), Rcs("Heavy RCS Thruster", HeavyRcsForce, 1.6),
            Toilet(), Basin(), Shower(), GalleyRange(), MessTable(), WornCouch(), GrowRack(), EngineBlock(),
        ];
        var defs = new Dictionary<string, PyDict>();
        o.Own(Out);
        foreach (var p in parts)
        {
            var d = p.Json();
            var name = (string)d["name"]!;
            defs.Add(name, d);
            o.File($"{Out}/{FileName(name)}", PyJson.Dumps(d, 2) + "\n");
        }
        BuildingParts.AddPartDefs(o, defs, Out);
        foreach (var m in Designs)
            o.File($"{BpOut}/Module{m.File}.json", ModuleSocketParts.DesignText(m.Name, m.W, m.L, m.Primary, [m.Primary], m.About, "ship", [(m.Part, 0, ModuleSocketParts.CentreTop(m.W, m.L), m.By, 0)]));
    }
}
