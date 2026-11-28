using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The Magpie Power Plant (Constructs/Parts/Magpie, Module Reactor 3x3 uses it) and the Drill Dock (Fittings). The Magpie mining ship
/// they were made for was deleted (Karl, 2026-11-28: ships come from the Ship Designer); only these parts stay.
/// </summary>
public sealed class MinerParts : IPartGenerator
{
    public string Name => "miner_parts";

    private const string Out = "Constructs/Parts/Magpie";
    private const string Group = "Ship";
    private const string Section = "Magpie miner";

    // The paint: a working ship. Weathered grey skin under mining-yellow plate (worn), a dark frame, hazard orange on what moves and
    // where people go in, primer red where the paint has gone, warm work lights. Inside: pale green-grey panels over a dark dado.
    private const string Yellow2 = "#a97c24", Frame = "#26241f", 
        Hazard = "#e0a020", Orange = "#d8661c", 
        
        PipeRed = "#a8402c", PipeBlue = "#2f6a9a";

    private readonly record struct Sec(double Z, (double H, double Y)[] Pts);

    /// <summary>A convex solid between two outlines (drawn only).</summary>
    private static void Prism(Part p, double[][] a, double[][] b, string color, string finish, bool glow = false)
    {
        var both = a.Concat(b).Select(q => q.Select(x => Py.Round(x, 4)).ToArray()).ToList();
        double[] mn = [.. Enumerable.Range(0, 3).Select(k => both.Min(q => q[k]))];
        double[] mx = [.. Enumerable.Range(0, 3).Select(k => both.Max(q => q[k]))];
        var shape = Kw(("shape", "hull"), ("points", both.Select(q => (object?)q.Select(x => (object?)x).ToList()).ToList()), ("paintable", false));
        if (glow)
            shape["glow"] = true;
        else
            shape["finish"] = finish;
        p.Add(Box(mn, mx, color, detail: true, shape: shape));
    }

    private readonly record struct Rect(double X0, double Z0, double X1, double Z1);

    /// <summary>A gap in a wall: from A, W wide, open from sill to head over the floor (a doorway: sill 0).</summary>
    private readonly record struct Gap(double A, double W, double Sill, double Head, bool Glass = false);

    private const string DockName = "Drill Dock", FittingsOut = "Constructs/Parts/Fittings";

    private static Part DrillDock()
    {
        // A fitting any ship can use (Karl, 2026-11-16): a name that names no ship, in "Ship fittings", in a folder of its own.
        var p = new Part(DockName, Small, "Ship fittings", "A wall dock for a Drill Module (any tier), for any ship or base: weld it to a wall or bulkhead. F lets the drill go, to carry outside with the physics gun; F with a loose drill close by clips it back on, square.",
            role: "frame", tool: "welder", material: "steel", color: Frame, group: Group);
        // Its frame: the wall at z 0, the dock's face at z 0.12 (the drill's back socket meets it there).
        Rugged(p, -0.46, -0.45, 0, 0.46, 0.45, 0.06, "#3f433f", "dirty steel", detail: false); // (the backplate)
        p.Add(Box([-0.14, -0.14, 0.06], [0.14, 0.14, 0.12], "#5c615d")); // (the clamp's face)
        foreach (var x in new[] { -0.39, 0.39 })
        {
            Rugged(p, x - 0.04, -0.3, 0.06, x + 0.04, 0.3, 0.2, Hazard, "hazard paint"); // (the jaws, either side of a docked drill)
            Rugged(p, x - 0.05, -0.32, 0.055, x + 0.05, -0.26, 0.21, "#2a2d2b", "steel");
        }
        foreach (var x in new[] { -0.3, 0.3 })
            foreach (var y in new[] { -0.4, 0.4 })
                Rugged(p, x - 0.02, y - 0.02, 0.06, x + 0.02, y + 0.02, 0.075, "#9a9c98", "steel"); // (bolts)
        Rugged(p, -0.08, 0.3, 0.06, 0.08, 0.4, 0.1, Orange, "worn paint"); // (the release button)
        p.Add(Box([-0.25, 0.32, 0.06], [-0.15, 0.38, 0.085], "#40e070", detail: true, shape: Kw(("glow", true), ("paintable", false)))); // (its lamp)
        p.Sock("wall", [0, 0, 0], "-z");
        p.Sock("dock", [0, 0, 0.12], "+z");
        p.Set(("toolDock", "Drill Module"));
        return p.Stats(35, 600, 8, 3.0);
    }

    private static void Rugged(Part p, double x0, double y0, double z0, double x1, double y1, double z1, string color, string finish, bool detail = true) =>
        p.Add(Box([x0, y0, z0], [x1, y1, z1], color, detail: detail, shape: Kw(("finish", finish))));

    /// <summary>The power plant: a squat stack of fuel-cell drums in a frame, coolant loops round it. Makes the ship's power, no fuel.</summary>
    private static Part PowerPlant()
    {
        var p = new Part("Magpie Power Plant", Small, Section, "The Magpie's power plant: a stack of cells in a cage, 400 kW for the drills, the rams and the lights. No fuel.", role: "generator", tool: "welder", material: "steel", color: Yellow2, group: Group);
        double[] O(double x, double y, double z, double r, int i, int n = 8)
        {
            var a = Math.PI / n + i * 2 * Math.PI / n;
            return [Py.Round(x + r * Math.Cos(a), 4), y, Py.Round(z + r * Math.Sin(a), 4)];
        }
        p.Add(Box([-0.85, 0, -0.85], [0.85, 0.2, 0.85], Frame, shape: Kw(("finish", "dirty steel"))));
        foreach (var (x, z) in new[] { (-0.4, -0.4), (0.4, -0.4), (-0.4, 0.4), (0.4, 0.4) })
        {
            Prism(p, [.. Enumerable.Range(0, 8).Select(i => O(x, 0.2, z, 0.34, i))], [.. Enumerable.Range(0, 8).Select(i => O(x, 1.7, z, 0.34, i))], Yellow2, "worn paint");
            Prism(p, [.. Enumerable.Range(0, 8).Select(i => O(x, 1.0, z, 0.36, i))], [.. Enumerable.Range(0, 8).Select(i => O(x, 1.08, z, 0.36, i))], "#ffb060", "glass", glow: true);
        }
        foreach (var (x, z) in new[] { (-0.82, -0.82), (0.82, -0.82), (-0.82, 0.82), (0.82, 0.82) })
            p.Add(Box([x - 0.04, 0.2, z - 0.04], [x + 0.04, 1.9, z + 0.04], Frame, detail: true, shape: Kw(("finish", "dirty steel"))));
        p.Add(Box([-0.86, 1.86, -0.86], [0.86, 1.94, 0.86], Frame, detail: true, shape: Kw(("finish", "dirty steel"))));
        foreach (var (x, col) in new[] { (-0.1, PipeRed), (0.1, PipeBlue) })
            p.Add(Box([x - 0.05, 1.7, -0.05], [x + 0.05, 2.6, 0.05], col, detail: true, shape: Kw(("finish", "painted steel"))));
        p.Add(Box([-0.78, 0.2, -0.78], [0.78, 1.7, 0.78], hidden: true));
        p.Add(Box([-0.84, 0.2, -0.862], [-0.5, 0.45, -0.84], Hazard, detail: true, shape: Kw(("finish", "hazard paint"))));
        p.Sock("bottom", [0, 0, 0], "-y");
        p.Set(("generator", Kw(("rate", 400), ("spool", 6), ("fuel", "none"))), ("ports", Py.L(Kw(("name", "Power out"), ("type", "power"), ("dir", "out"), ("at", Py.L(0, 0.1, 0.85)), ("face", "+z")))));
        return p.Stats(2500, 3000, 25, 10.0);
    }

    /// <summary>The Drill Module the ship carries: tier 1 (iron, stone, sand); a later tier is the same socket.</summary>
    public const string DrillPart = "Drill Module";

    public void Make(PartOutput o)
    {
        var defs = new Dictionary<string, PyDict>();
        o.Own(Out);
        o.Own(FittingsOut);
        foreach (var (p, folder) in new[] { (PowerPlant(), Out), (DrillDock(), FittingsOut) })
        {
            var d = p.Json();
            var name = (string)d["name"]!;
            defs.Add(name, d);
            o.File($"{folder}/{FileName(name)}", PyJson.Dumps(d, 2) + "\n");
        }
        BuildingParts.AddPartDefs(o, defs, Out);
    }
}
