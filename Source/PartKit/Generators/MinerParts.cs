using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The Magpie Power Plant (Constructs/Parts/Magpie, Module Reactor 3x3 uses it). The Magpie mining ship it was made for was deleted
/// (Karl, 2026-11-28: ships come from the Ship Designer); only this part stays. The Drill Dock went with the Drill Modules (2026-12-01).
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

    private const string FittingsOut = "Constructs/Parts/Fittings"; // (owned so the Drill Dock's file goes: it docked Drill Modules, gone for the drill kit, 2026-12-01)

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

    public void Make(PartOutput o)
    {
        var defs = new Dictionary<string, PyDict>();
        o.Own(Out);
        o.Own(FittingsOut);
        foreach (var (p, folder) in new[] { (PowerPlant(), Out) })
        {
            var d = p.Json();
            var name = (string)d["name"]!;
            defs.Add(name, d);
            o.File($"{folder}/{FileName(name)}", PyJson.Dumps(d, 2) + "\n");
        }
        BuildingParts.AddPartDefs(o, defs, Out);
    }
}
