using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The Roamer Stair (Constructs/Parts/Roamer): an open stair the Zero Day works use. The Roamer ship it was made for was deleted
/// (Karl, 2026-11-28: ships come from the Ship Designer); only this part stays, under its old name.
/// </summary>
public sealed class RoamerParts : IPartGenerator
{
    public string Name => "roamer_parts";

    private const string Out = "Constructs/Parts/Roamer";
    private const string Group = "Ship";

    private static void Put(Part p, PyDict? b) => p.Add(b!);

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

    // The stair hall, inside the rooms' starboard wall: the opening runs from just aft of the bathroom's wall to the Wide Stair's head,
    // and the floor is whole from there to the galley's wall, a landing level with the deck to step off onto (Karl, 2026-11-17: the
    // flight ran on to the far wall past where the floor was open beside it). The stair's foot is StairLead fore of the opening, under
    // the deck, low enough there that a standing head clears the opening's edge.
    // The Roamer Stair is steeper than the Wide Stair (Karl, 2026-11-20: its head where the hall's rail ends, the deck whole beyond):
    // 10 steps rise 3 m over 2.9 m, 8.15 - 0.05 + 2.9 = 11.0, and the landing runs 1 m to the galley's wall.
    private const double StairRun = 2.9;

    /// <summary>The Roamer's stair (Karl, 2026-11-20): the Wide Stair's width, 10 steps over a shorter run (StairRun), open, a ship's companionway
    /// of steel treads with hazard-striped nosings on two sloped stringers, hand rails on posts, and nothing under the flight, so the
    /// space beneath is somewhere to shove things. The treads are the solid boxes a person walks up (0.25 m a step, World.StepHeight).</summary>
    private static Part OpenStair()
    {
        var p = new Part("Roamer Stair", Small, "Roamer", "The Roamer's open stair: 10 striped steel treads up a storey, and the space under it for whatever doesn't fit anywhere else.", role: "frame", tool: "welder", material: "steel", color: "#6f767f", group: Group);
        const int n = 10; // (0.3 m a step over 0.29 m treads: as deep as the Wide Stair's, which a standing body climbs; 12 shallower ones stuck it)
        const double run = StairRun / n, rise = 3.0 / n, z0 = -0.125, foot = -0.125;
        const double slope = rise / run; // (along the nosings)
        const string treadC = "#7d848c", stringerC = "#7a8088", railC = "#a4aab0", yellow = "#d8b62a", black = "#1e1e1c";
        double Nose(double z) => foot + rise + slope * (z - z0); // (the nosings' line: tread k's front edge is on it)
        // The treads (solid: what is walked on), a dark angle under each one's nose.
        for (var k = 0; k < n; k++)
        {
            double a = z0 + run * k, b = a + run - 0.03, top = foot + rise * (k + 1);
            LBox(p, -0.05, top - 0.05, a, 1.55, top, b, treadC, "steel");
            LBox(p, -0.05, top - rise + 0.003, a + 0.002, 1.55, top - 0.05, a + run - 0.002, null, hidden: true); // (a step's depth for the feet: the open riser isn't stepped into)
            LBox(p, -0.015, top - 0.085, a + 0.004, 1.515, top - 0.045, a + 0.045, stringerC, "dirty steel", detail: true);
            // The nosing: a yellow strip, black slashes across it.
            double s0 = a + 0.012, s1 = a + 0.092;
            LBox(p, 0.0, top - 0.002, s0, 1.5, top + 0.004, s1, yellow, "hazard paint", detail: true);
            for (var x = 0.02; x + 0.1 <= 1.49; x += 0.1)
            {
                double[][] Slash(double y) => [[x, y, s0 + 0.004], [x + 0.04, y, s0 + 0.004], [x + 0.09, y, s1 - 0.004], [x + 0.05, y, s1 - 0.004]];
                Prism(p, Slash(top + 0.002), Slash(top + 0.007), black, "hazard paint");
            }
        }
        // The stringers: slim sloped steel channels either side, level with the nosings, the treads' ends let into them; cut level at the head.
        var zh = z0 + StairRun - 0.005;
        double Top(double z) => Nose(z) + 0.015;
        var cap = foot + rise * n + 0.01;
        var zc = z0 + (cap - Top(z0)) / slope;
        foreach (var (x0, x1) in new[] { (-0.09, -0.03), (1.53, 1.59) })
        {
            double zs = z0 + 0.015, ys = foot + 0.02; // (standing on the kick plate, just aft of its front)
            double[][] Side(double x) => [[x, ys, zs], [x, Top(zs), zs], [x, cap, zc], [x, cap, zh], [x, Top(zh) - (Top(zs) - ys), zh]];
            Prism(p, Side(x0), Side(x1), stringerC, "dirty steel");
        }
        // The hand rails: square tube 0.9 m over the nosings on three posts a side, stopping short of the deck's edge.
        double Rail(double z) => Nose(z) + 0.9;
        const double ra = 0.05, rb = z0 + StairRun - 0.42;
        foreach (var x in new[] { -0.06, 1.56 })
        {
            double[][] End(double z) => [[x - 0.022, Rail(z) - 0.022, z], [x + 0.022, Rail(z) - 0.022, z], [x + 0.022, Rail(z) + 0.022, z], [x - 0.022, Rail(z) + 0.022, z]];
            Prism(p, End(ra), End(rb), railC, "steel");
            foreach (var z in new[] { 0.1, (0.1 + rb) / 2, rb - 0.05 })
                LBox(p, x - 0.016, Top(z) - 0.03, z - 0.016, x + 0.016, Rail(z) - 0.01, z + 0.016, railC, "steel", detail: true);
        }
        // Steel foot plates under the stringers, bolted to the floor: what the stair stands on. The sockets: its foot either side, its head.
        foreach (var (x0, x1) in new[] { (-0.11, -0.01), (1.51, 1.61) })
            LBox(p, x0, foot, z0 + 0.008, x1, foot + 0.02, 0.15, stringerC, "dirty steel");
        // The header angle under the top tread's back edge, and on it the "head" socket: a Steel Catwalk's open end meets it level
        // with the top tread (Sean, 2026-11-21: CatwalkParts; the socket is added after the old ones).
        LBox(p, -0.05, foot + rise * n - 0.11, z0 + StairRun - 0.075, 1.55, foot + rise * n - 0.05, z0 + StairRun - 0.005, stringerC, "dirty steel");
        foreach (var x in new[] { 0.0, 1.5 })
        {
            p.Sock($"b{x * 4:0}_0", [x, foot, 0], "-y");
            p.Sock($"t{x * 4:0}", [x, foot + rise * n, z0 + StairRun - 0.125], "+y");
        }
        p.Sock("head", [0.75, foot + rise * n - 0.075, z0 + StairRun - 0.005], "+z"); // (last: saves and the wire hold a link's socket by index)
        p.Set(("walk", "stairs"), ("collider", "boxes")); // (the stringers and rails are looks: a hull round them would fill the space under the flight)
        return p.Stats(420, 671, 20, 3.0);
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

    public void Make(PartOutput o)
    {
        var defs = new Dictionary<string, PyDict>();
        o.Own(Out);
        var d = OpenStair().Json();
        var name = (string)d["name"]!;
        defs.Add(name, d);
        o.File($"{Out}/{FileName(name)}", PyJson.Dumps(d, 2) + "\n");
        BuildingParts.AddPartDefs(o, defs, Out);
    }
}
