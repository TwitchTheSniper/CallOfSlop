using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The bucket wheel's and the bucket ladder's pieces (ore extraction kit, brief H, Sean 2026-12-01; design page "Bucket excavators: the
/// wheel and the ladder"; docs/sandbox/constructs/gathering-and-salvage.md "Bucket wheels and ladders"): Constructs/Parts/BucketWheel. Each
/// is a loose part a player welds anywhere, pressed at any size from an extrusion (PressParts.Wheel.cs), and placeable in the Ship Designer
/// as a catalogue part piece. No rig generator: a rig is these pieces on any carrier, slewed on a sized Turret Ring, its spoil on a bulk belt.
///   Bucket Wheel        the wheel, one pressing up to 28.8 m: rim, spokes and buckets round a boss. It is the cutter (ConstructCutters.cs):
///                       turning, with a Bucket Wheel Hub on its body and power, it cuts the face it is slewed or crowded into, a bench cut a
///                       slice, at 0.000374 D^3 cubic metres a second; what it cuts tips into its bin and on to a Ring Chute.
///   Rim Arc             a quarter of a wheel past 28.8 m (joined at a Building Station): four welded end to end round one hub cut as one wheel.
///   Bucket Wheel Hub    the drive on the boom's tip: a gearbox and motor that stand, a flange that turns with the wheel.
///   Ring Chute          the chute inside the rim the buckets tip onto: it hands what it holds to a bulk belt or chute linked from its Out,
///                       or drops it off its lip.
///   Box Boom            the wheel's boom: a box girder with belt idlers along its top and a walkway down its side.
///   Counterweight       a steel slab for the counterweight boom: stack them to balance a long wheel boom on its slew ring.
///   Ladder Frame        the bucket ladder's frame: the chain of buckets runs round it between two tumblers.
///   Tumbler             a five-sided tumbler, top (it drives) or bottom (it turns the chain back).
///   Bucket Ladder Chain one part, the whole loop of buckets round the frame: the ladder's cutter, at 0.105 b^2 cubic metres a second.
/// While a cutter on the body runs the wheel, its hub's flange and the tumblers turn about their axles, the ladder's buckets climb their
/// frame, lumps slide down the chute and dust puffs off its lip.
/// </summary>
public sealed class BucketWheelParts : IPartGenerator
{
    public string Name => "bucket_wheel_parts";

    /// <summary>Every piece: pressed only, no Assembling rows (Assembling.PressedNow; rows are append-only).</summary>
    internal static readonly HashSet<string> Pieces = new(["Bucket Wheel", "Rim Arc", "Bucket Wheel Hub", "Ring Chute", "Box Boom", "Counterweight", "Tumbler", "Ladder Frame", "Bucket Ladder Chain"], StringComparer.Ordinal);

    private const string Out = "Constructs/Parts/BucketWheel";
    private const string Section = "Bucket wheels";
    private const string Group = "Gathering";
    private const string Body = "#7a6236"; // (the extraction kit's body tone: dusty ochre, it takes paint)
    private const string Link = "#4a4d52";
    private const string Carbide = "#1c1d20";
    private const string Lamp = "#3a3328";
    private const string Spoil = "#8c7a5c";

    // The wheel's measures (m): the like wheel is 6 m across its bucket lips.
    internal const double WheelR = 3.0; // the buckets' lips
    internal const double RimR = 2.45; // the rim's outside
    internal const double RimIn = 2.15; // its inside
    internal const double WheelHalfW = 0.5; // half the cut's width (the buckets')
    internal const double ArcR = 6.0; // a Rim Arc's lips (a 12 m wheel's quarter)
    internal const double ArcRim = 5.2, ArcRimIn = 4.8, ArcHalfW = 0.8;
    // The ladder's measures: tumblers Span apart on the frame's line, buckets 1 m wide.
    internal const double TumblerR = 0.45, TumblerHub = 0.2;
    internal const double FrameL = 6.0, FrameHalfW = 0.2, FrameHalfH = 0.35;
    internal const double LadderSpan = FrameL + 2 * TumblerHub;
    internal const double LadderHalfW = 0.5, LinkT = 0.08, BucketOut = 0.55, LadderPitch = 0.9;

    private static PyDict Cyl(string front, int segments = 16) => Kw(("shape", "cylinder"), ("segments", segments), ("front", front));

    private static PyDict Tube(string front, double inner, int segments = 32) => Kw(("shape", "tube"), ("segments", segments), ("front", front), ("inner", R(inner)));

    private static PyDict? L(double[] mn, double[] mx, string color, string? finish = null, bool paintable = false, PyDict? shape = null) =>
        MachineLook.D(mn, mx, color, finish, paintable, shape);

    private static PyDict? Spin(PyDict? b, string axis) => MachineLook.Work(b, "spin", axis);

    private static PyDict Kind(string kind, params (string Key, object? Value)[] more)
    {
        var d = Kw(("kind", kind));
        d.Update(more);
        return d;
    }

    private static PyDict Port(string name, string dir, double[] at, string face) =>
        Kw(("name", name), ("type", "chute"), ("dir", dir), ("at", Vec(at)), ("face", face));

    /// <summary>
    /// A ring sector about the x axis through the origin, from radius <paramref name="r0"/> to <paramref name="r1"/>, centred on
    /// <paramref name="deg"/> (0 = +y, 90 = +z) and <paramref name="span"/> degrees wide, <paramref name="x0"/> to <paramref name="x1"/>
    /// across: its box is the sector's bounds and its shape the game's "arc" (whose 0 is down and 90 is -z, so it points at deg + 180).
    /// </summary>
    private static PyDict? Sector(double r0, double r1, double deg, double span, double x0, double x1, string color, string? finish = null, bool paintable = false)
    {
        double ylo = double.MaxValue, yhi = double.MinValue, zlo = double.MaxValue, zhi = double.MinValue;
        for (var i = 0; i <= 64; i++)
        {
            var a = (deg - span / 2 + span * i / 64) * Math.PI / 180;
            foreach (var r in new[] { r0, r1 })
            {
                double y = r * Math.Cos(a), z = r * Math.Sin(a);
                (ylo, yhi, zlo, zhi) = (Math.Min(ylo, y), Math.Max(yhi, y), Math.Min(zlo, z), Math.Max(zhi, z));
            }
        }
        var shape = Kw(("shape", "arc"), ("angle", R(span)), ("dir", R(((deg + 180) % 360 + 360) % 360)), ("inner", R(r0 / r1)), ("segments", Math.Clamp((int)Math.Ceiling(span / 10), 3, 24)));
        return L([x0, ylo, zlo], [x1, yhi, zhi], color, finish, paintable, shape);
    }

    /// <summary>One bucket on a wheel at <paramref name="deg"/>: its back and floor as a ring sector, its side cheeks, its carbide lip leading the turn (+deg).</summary>
    private static void WheelBucket(Part p, double deg, double rIn, double rOut, double halfW, double span)
    {
        p.Add(Spin(Sector(rIn, rOut - 0.1 * (rOut - rIn), deg, span, -halfW, halfW, Body, paintable: true), "+x"));
        foreach (var s in new[] { -1, 1 })
            p.Add(Spin(Sector(rIn, rOut - 0.06 * (rOut - rIn), deg, span * 0.92, s < 0 ? -halfW - 0.03 : halfW, s < 0 ? -halfW : halfW + 0.03, MachineLook.Base), "+x"));
        p.Add(Spin(Sector(rOut - Math.Max(0.12 * (rOut - rIn), 0.05 * rOut), rOut, deg + span * 0.32, span * 0.36, -halfW + 0.02, halfW - 0.02, Carbide), "+x")); // (the lip and its teeth)
    }

    // ---- Bucket Wheel: 1.2 x 6 x 6 m, rim, spokes, buckets, the axle along x through the origin -----------------------------------------

    private static Part Wheel()
    {
        var c = Medium;
        var p = new Part("Bucket Wheel", c, Section, "A bucket wheel, rim, spokes and buckets in one pressing: weld it to a Bucket Wheel Hub's flange by its boss. With power and the hub on its body it turns, and slewed or crowded into a face it cuts it, a bench a slice, 0.000374 D^3 cubic metres a second; its buckets tip onto a Ring Chute. Pressed at any size up to 28.8 m on the Plate die.",
            role: "storage", color: Body, group: Group);
        const double hw = WheelHalfW + 0.1;
        // What it collides as: the boss, and the rim as eight blocks round it (solid, hidden).
        p.Add(Box([-hw, -0.5, -0.5], [hw, 0.5, 0.5], hidden: true));
        for (var k = 0; k < 8; k++)
        {
            var a = Math.PI / 4 * k;
            double y = (RimR + RimIn) / 2 * Math.Cos(a), z = (RimR + RimIn) / 2 * Math.Sin(a), h = k % 2 == 0 ? 0.45 : 0.6;
            p.Add(Box([-hw + 0.1, y - h, z - h], [hw - 0.1, y + h, z + h], hidden: true));
        }
        // The rim: a tube round x, a flange ring each side.
        p.Add(Spin(L([-WheelHalfW, -RimR, -RimR], [WheelHalfW, RimR, RimR], Body, paintable: true, shape: Tube("+x", RimIn / RimR, 48)), "+x"));
        foreach (var s in new[] { -1, 1 })
        {
            double a = s * WheelHalfW, b = s * (WheelHalfW + 0.05);
            p.Add(Spin(L([Math.Min(a, b), -RimR - 0.06, -RimR - 0.06], [Math.Max(a, b), RimR + 0.06, RimR + 0.06], MachineLook.Base, shape: Tube("+x", (RimR - 0.08) / (RimR + 0.06), 48)), "+x")); // (a dark band at the rim's edge)
        }
        // The spokes, both ways across, and the boss (its flange bolts to the hub).
        foreach (var (ymax, zmax) in new[] { (RimIn + 0.02, 0.09), (0.09, RimIn + 0.02) })
            foreach (var s in new[] { -1, 1 })
            {
                double x0 = s * 0.12, x1 = s * 0.32;
                p.Add(Spin(L([Math.Min(x0, x1), -ymax, -zmax], [Math.Max(x0, x1), ymax, zmax], Body, paintable: true), "+x"));
            }
        p.Add(Spin(L([-hw, -0.5, -0.5], [hw, 0.5, 0.5], MachineLook.Base, shape: Cyl("+x", 24)), "+x"));
        foreach (var s in new[] { -1, 1 })
            p.Add(Spin(L([s < 0 ? -hw - 0.03 : hw, -0.35, -0.35], [s < 0 ? -hw : hw + 0.03, 0.35, 0.35], MachineLook.Steel, "steel", shape: Cyl("+x", 16)), "+x"));
        for (var k = 0; k < 6; k++) // (bolt heads round the boss's face)
        {
            var a = Math.Tau * k / 6;
            double y = 0.25 * Math.Cos(a), z = 0.25 * Math.Sin(a);
            p.Add(Spin(L([hw + 0.03, y - 0.03, z - 0.03], [hw + 0.06, y + 0.03, z + 0.03], MachineLook.Accent), "+x"));
        }
        // The buckets round the rim, every 45 degrees.
        for (var k = 0; k < 8; k++)
            WheelBucket(p, 45 * k, RimR - 0.05, WheelR, WheelHalfW, 30);
        p.Sock("+x", [hw, 0, 0], "+x");
        p.Sock("-x", [-hw, 0, 0], "-x");
        p.Stats(4200, 9000, 14, 8.0);
        p.Set(("power", 28000),
            ("ports", Py.L(Port("Out", "out", [0, (RimR + RimIn) / 2 + 0.45, 0], "+y"))), // (on its top rim block's face: a link leaves straight up)
            ("storage", Kw(("bulk", Kw(("material", "any"), ("capacity", 1920), ("chuteLoad", 960), // (loose ground packs a quarter of a bin's units: 4.8 m3)
                
                ("min", Vec(-0.4, -0.4, -0.4)), ("max", Vec(0.4, 0.4, 0.4)))))),
            ("trencher", Kind("wheel", ("root", Vec(0, 0, 0)), ("axis", Vec(1, 0, 0)), ("half", R(WheelR)), ("width", R(2 * WheelHalfW)), ("share", 1.0), ("throw", Vec(0, RimIn - 0.4, 0)))),
            ("collider", "boxes"));
        return p;
    }

    // ---- Rim Arc: a 12 m wheel's quarter, from +y round to +z, the wheel's centre at the origin -------------------------------------

    private static Part Arc()
    {
        var c = Medium;
        var p = new Part("Rim Arc", c, Section, "A quarter of a bucket wheel too big for one pressing: weld four end to end round a Bucket Wheel Hub and they turn and cut as one wheel (each draws a quarter of its power). Joined at a Building Station; pressed at any radius on the Beam die.",
            role: "storage", color: Body, group: Group);
        const double hw = ArcHalfW + 0.1;
        // Solid: the boss's quarter at the centre, the web and rim as blocks along the quarter.
        p.Add(Box([-hw, 0, 0], [hw, 0.6, 0.6], hidden: true));
        foreach (var deg in new[] { 10.0, 45, 80 })
        {
            var a = deg * Math.PI / 180;
            double y = (ArcRim + ArcRimIn) / 2 * Math.Cos(a), z = (ArcRim + ArcRimIn) / 2 * Math.Sin(a);
            p.Add(Box([-hw + 0.1, y - 0.5, z - 0.5], [hw - 0.1, y + 0.5, z + 0.5], hidden: true));
        }
        p.Add(Spin(Sector(0.6, ArcRimIn + 0.02, 45, 90, -0.04, 0.04, MachineLook.Base), "+x")); // the web
        p.Add(Spin(Sector(ArcRimIn, ArcRim, 45, 90, -ArcHalfW, ArcHalfW, Body, paintable: true), "+x")); // the rim
        foreach (var s in new[] { -1, 1 })
            p.Add(Spin(Sector(ArcRim - 0.12, ArcRim + 0.08, 45, 90, s < 0 ? -ArcHalfW - 0.06 : ArcHalfW, s < 0 ? -ArcHalfW : ArcHalfW + 0.06, MachineLook.Base), "+x"));
        // Spokes along the quarter's two edges and its middle (stiffeners on the web), and the boss's quarter.
        p.Add(Spin(L([-0.12, 0.6, -0.002], [0.12, ArcRimIn, 0.16], Body, paintable: true), "+x"));
        p.Add(Spin(L([-0.12, -0.002, 0.6], [0.12, 0.16, ArcRimIn], Body, paintable: true), "+x"));
        p.Add(Spin(Sector(0, 0.6, 45, 90, -hw, hw, MachineLook.Steel, "steel"), "+x"));
        // The joint flanges at each end, bolted, reaching the lips (the quarter's bounds are the wheel's radius both ways).
        p.Add(Spin(L([-hw, ArcRimIn - 0.1, 0.002], [hw, ArcR, 0.12], MachineLook.Accent), "+x"));
        p.Add(Spin(L([-hw, 0.002, ArcRimIn - 0.1], [hw, 0.12, ArcR], MachineLook.Accent), "+x"));
        // Two buckets on the quarter.
        foreach (var deg in new[] { 22.5, 67.5 })
            WheelBucket(p, deg, ArcRim - 0.05, ArcR - 0.12, ArcHalfW, 26);
        p.Sock("-z", [0, (ArcRim + ArcRimIn) / 2, 0], "-z"); // (the +y end's face: its neighbour's -y end meets it)
        p.Sock("-y", [0, 0, (ArcRim + ArcRimIn) / 2], "-y");
        p.Sock("+x", [hw, 0.3, 0.3], "+x");
        p.Sock("-x", [-hw, 0.3, 0.3], "-x");
        p.Stats(7500, 12000, 14, 10.0);
        p.Set(("power", 59000),
            ("ports", Py.L(Port("Out", "out", [0, (ArcRim + ArcRimIn) / 2 * Math.Cos(Math.PI / 18) + 0.5, (ArcRim + ArcRimIn) / 2 * Math.Sin(Math.PI / 18)], "+y"))), // (on the top of its first rim block)
            ("storage", Kw(("bulk", Kw(("material", "any"), ("capacity", 3200), ("chuteLoad", 1600),
                ("min", Vec(-0.3, 0.1, 0.1)), ("max", Vec(0.3, 0.5, 0.5)))))),
            ("trencher", Kind("wheel", ("root", Vec(0, 0, 0)), ("axis", Vec(1, 0, 0)), ("half", R(ArcR)), ("width", R(2 * ArcHalfW)), ("share", 0.25), ("mid", Vec(0, 0.7071, 0.7071)), ("throw", Vec(0, 1.0, 1.0)))),
            ("collider", "boxes"));
        return p;
    }

    // ---- Bucket Wheel Hub: 1.7 x 1.2 x 1.2 m, a turning flange at -x, the gearbox and motor that stand at +x -----------------------------

    private static Part Hub()
    {
        var c = Medium;
        var p = new Part("Bucket Wheel Hub", c, Section, "A bucket wheel's drive: weld its gearbox (+x) to a Box Boom's tip and the wheel to its flange (-x). A Bucket Wheel or Rim Arcs need one on their body to turn. Pressed at any size on the Drive die.",
            color: Body, group: Group);
        // The drum (solid) along x; the gearbox block at +x.
        p.Add(Box([-0.5, -0.45, -0.45], [0.4, 0.45, 0.45], hidden: true));
        p.Add(L([-0.45, -0.45, -0.45], [0.4, 0.45, 0.45], MachineLook.Base, shape: Cyl("+x", 24)));
        p.Add(Box([0.4, -0.6, -0.55], [1.2, 0.6, 0.55], Body));
        // The flange that turns with the wheel, its bolts, and a seal ring.
        p.Add(Spin(L([-0.5, -0.6, -0.6], [-0.42, 0.6, 0.6], MachineLook.Steel, "steel", shape: Cyl("+x", 24)), "+x"));
        for (var k = 0; k < 8; k++)
        {
            var a = Math.Tau * k / 8;
            double y = 0.5 * Math.Cos(a), z = 0.5 * Math.Sin(a);
            p.Add(Spin(L([-0.42, y - 0.03, z - 0.03], [-0.39, y + 0.03, z + 0.03], MachineLook.Accent), "+x"));
        }
        p.Add(Spin(L([-0.39, -0.48, -0.48], [-0.34, 0.48, 0.48], MachineLook.Accent, shape: Tube("+x", 0.85, 24)), "+x"));
        // The gearbox's ribs, the motor on top, its fan cowl, a lamp lit while the wheel cuts.
        foreach (var k in new[] { 0, 1, 2, 3 })
            p.Add(L([0.48 + k * 0.18, -0.62, -0.57], [0.52 + k * 0.18, 0.62, 0.57], MachineLook.Base));
        p.Add(L([0.5, 0.6, -0.3], [1.15, 0.95, 0.3], Body, paintable: true, shape: Cyl("+x", 16)));
        p.Add(L([1.15, 0.62, -0.28], [1.2, 0.93, 0.28], MachineLook.Base, shape: Cyl("+x", 16)));
        for (var k = 0; k < 4; k++)
            p.Add(L([0.58 + k * 0.14, 0.94, -0.2], [0.62 + k * 0.14, 0.98, 0.2], MachineLook.Base));
        p.Add(MachineLook.Work(L([1.0, 0.6, 0.38], [1.1, 0.68, 0.48], Lamp), "glow"));
        p.Add(L([0.42, -0.4, 0.55], [1.18, -0.3, 0.57], MachineLook.Accent, "hazard paint"));
        p.Sock("-x", [-0.5, 0, 0], "-x");
        p.Sock("+x", [1.2, 0, 0], "+x");
        p.Sock("-y", [0.8, -0.6, 0], "-y");
        p.Sock("+z", [0.8, 0, 0.55], "+z");
        p.Sock("-z", [0.8, 0, -0.55], "-z");
        p.Stats(2600, 6000, 12, 6.0);
        p.Set(("trencher", Kind("hub")), ("collider", "boxes"));
        return p;
    }

    // ---- Ring Chute: 0.8 x 1.4 x 2 m, a stepped chute falling to +z, its lip the Out port --------------------------------------------

    private static Part Chute()
    {
        var c = Medium;
        var p = new Part("Ring Chute", c, Section, "The chute inside a bucket wheel's rim: the buckets tip onto it, and it hands what it holds to a bulk belt or chute linked from its Out (its +z lip), or drops it off the lip. A belt may end on its In over its back (a road header's tail chute). Weld it beside the wheel, inside the rim. Pressed at any size on the Plate die.",
            role: "storage", color: Body, group: Group);
        const double hw = 0.4;
        // The floor falling in five steps from the back (-z, high) to the lip (+z, low), and its side walls (solid).
        for (var k = 0; k < 5; k++)
        {
            double z0 = -1.0 + 0.4 * k, y = 1.0 - 0.22 * k;
            p.Add(Box([-hw, 0.08, z0], [hw, y - 0.05, Math.Min(z0 + 0.42, 1.0)], Body)); // (the step's body, solid down to the base)
            p.Add(L([-hw + 0.004, y - 0.05, z0 + 0.004], [hw - 0.004, y, Math.Min(z0 + 0.42, 1.0) - 0.004], MachineLook.Steel, "steel")); // its wear liner
        }
        foreach (var s in new[] { -1, 1 })
        {
            p.Add(Box([s < 0 ? -hw - 0.04 : hw, 0.06, -1.0], [s < 0 ? -hw : hw + 0.04, 1.3, 0.0], Body)); // the side walls, stepping down with the floor
            p.Add(Box([s < 0 ? -hw - 0.04 : hw, 0.06, 0.0], [s < 0 ? -hw : hw + 0.04, 0.85, 1.0], Body));
        }
        p.Add(Box([-hw - 0.04, 0.0, -1.0], [hw + 0.04, 0.08, 1.0], MachineLook.Base)); // its base plate, the mount
        p.Add(L([-hw, 0.94, -1.04], [hw, 1.3, -1.0], Body, paintable: true)); // the back wall
        // Lumps sliding down the floor, the lip's wear bar and hazard band, and the dust off the lip.
        for (var k = 0; k < 4; k++)
        {
            double z = -0.8 + 0.45 * k, y = 1.0 - 0.22 * (k + 0.5);
            p.Add(MachineLook.Work(L([-0.2 + 0.1 * (k % 2), y, z], [0.0 + 0.1 * (k % 2), y + 0.1, z + 0.16], Spoil), "slide", "+z", 0.45));
        }
        p.Add(L([-hw, 0.0, 0.96], [hw, 0.16, 0.99], MachineLook.Steel, "steel"));
        p.Add(L([-hw - 0.056, 0.45, 0.6], [-hw - 0.04, 0.75, 0.95], MachineLook.Accent, "hazard paint"));
        p.Add(L([hw + 0.04, 0.45, 0.6], [hw + 0.056, 0.75, 0.95], MachineLook.Accent, "hazard paint"));
        p.Add(MachineLook.Work(L([-0.3, -0.3, 1.04], [0.3, 0.1, 1.3], Spoil), "smoke"));
        p.Sock("-y", [0, 0, 0], "-y");
        p.Sock("-x", [-hw - 0.04, 0.7, 0], "-x");
        p.Sock("+x", [hw + 0.04, 0.7, 0], "+x");
        p.Stats(650, 2200, 10, 4.0);
        p.Set(("ports", Py.L(Port("Out", "out", [0, 0.2, 1.0], "+z"), Port("In", "in", [0, 1.3, -0.5], "+y"))), // (In: a belt drops onto its high step from over its back, a road header's tail; Out stays the first chute port)
            ("storage", Kw(("bulk", Kw(("material", "any"), ("capacity", 3200), ("chuteLoad", 1600),
                ("min", Vec(-hw + 0.04, 0.3, -0.9)), ("max", Vec(hw - 0.04, 0.9, 0.5)))))),
            ("trencher", Kind("chute", ("throw", Vec(0, 0.0, 1.1)))),
            ("collider", "boxes"));
        return p;
    }

    // ---- Box Boom: 1.2 x 1.5 x 12 m, a box girder with belt idlers on top and a walkway ---------------------------------------------

    private static Part Boom()
    {
        var c = Medium;
        var p = new Part("Box Boom", c, Section, "A bucket wheel's boom: a box girder with belt idlers along its top for the boom belt and a walkway down its side. Hinge its root to a deck on a slew ring and weld the wheel's hub to its tip. Pressed at any size on the Beam die.",
            color: Body, group: Group);
        const double L0 = 12.0, hx = 0.6, hy = 0.75;
        p.Add(Box([-hx, -hy, 0], [hx, hy - 0.2, L0])); // the girder
        p.Add(L([-hx - 0.012, -hy + 0.06, 0.04], [hx + 0.012, -hy + 0.12, L0 - 0.04], MachineLook.Base)); // its bottom flange line
        // Idler sets along the top: a trough of three rollers each 1.2 m, turning when the wheel cuts.
        for (var k = 0; k < 10; k++)
        {
            var z = 0.6 + k * 1.2;
            p.Add(L([-hx + 0.04, hy - 0.2, z - 0.06], [hx - 0.04, hy - 0.12, z + 0.06], MachineLook.Base)); // the idlers' frame
            p.Add(Spin(L([-0.3, hy - 0.12, z - 0.07], [0.3, hy - 0.0, z + 0.07], MachineLook.Steel, "steel", shape: Cyl("+x", 10)), "+x"));
            foreach (var s in new[] { -1, 1 })
            {
                double a = s * 0.31, b = s * 0.5;
                p.Add(Spin(L([Math.Min(a, b), hy - 0.08, z - 0.06], [Math.Max(a, b), hy + 0.06, z + 0.06], MachineLook.Steel, "steel", shape: Cyl("+x", 10)), "+x"));
            }
        }
        // Lightening holes and stiffeners down each side; the walkway, its grating and rail along +x.
        for (var k = 0; k < 8; k++)
        {
            var z = 0.6 + k * 1.45;
            foreach (var s in new[] { -1, 1 })
            {
                double a = s * hx, b = s * (hx + 0.012);
                p.Add(L([Math.Min(a, b), -0.4, z], [Math.Max(a, b), 0.2, z + 0.7], MachineLook.Base, shape: Kw(("shape", "cylinder"), ("segments", 12), ("front", s < 0 ? "-x" : "+x"))));
                p.Add(L([Math.Min(a, b), -hy + 0.14, z + 0.95], [Math.Max(a, b), hy - 0.24, z + 1.05], Body, paintable: true));
            }
        }
        p.Add(L([hx + 0.02, -0.12, 0.1], [hx + 0.62, -0.06, L0 - 0.1], MachineLook.Base)); // the walkway's grating
        for (var k = 0; k <= 8; k++)
            p.Add(L([hx + 0.58, -0.06, 0.1 + k * 1.47], [hx + 0.62, 0.95, 0.14 + k * 1.47], MachineLook.Accent)); // its posts
        p.Add(L([hx + 0.57, 0.9, 0.1], [hx + 0.63, 0.96, L0 - 0.1], MachineLook.Accent)); // the hand rail
        p.Add(L([-hx - 0.016, 0.0, 0.1], [hx + 0.016, 0.3, 0.6], MachineLook.Accent, "hazard paint"));
        p.Sock("-z", [0, 0, 0], "-z");
        p.Sock("+z", [0, 0, L0], "+z");
        foreach (var (z, n) in new[] { (1.5, "0"), (6.0, "1"), (10.5, "2") })
        {
            p.Sock("+y." + n, [0, hy - 0.2, z], "+y");
            p.Sock("-y." + n, [0, -hy, z], "-y");
            p.Sock("-x." + n, [-hx, 0, z], "-x");
        }
        p.Stats(9000, 16000, 14, 10.0);
        p.Set(("trencher", Kind("boxboom")), ("collider", "boxes"));
        return p;
    }

    // ---- Counterweight: 2 x 0.5 x 2 m of steel slab ------------------------------------------------------------------------------

    private static Part Counterweight()
    {
        var c = Medium;
        var p = new Part("Counterweight", c, Section, "A slab of steel for a bucket wheel's counterweight boom: weld or stack as many as balance the wheel boom on its slew ring. Pressed at any size on the Plate die.",
            color: Body, group: Group);
        p.Add(Box([-1.0, 0, -1.0], [1.0, 0.5, 1.0]));
        p.Add(L([-1.012, 0.24, -1.012], [1.012, 0.26, 1.012], MachineLook.Base)); // the joint between its two pours
        foreach (var (x, z) in new[] { (-0.7, -0.7), (0.7, -0.7), (-0.7, 0.7), (0.7, 0.7) })
        {
            p.Add(L([x - 0.08, 0.5, z - 0.03], [x + 0.08, 0.62, z + 0.03], MachineLook.Accent)); // lifting lugs
            p.Add(L([x - 0.03, 0.56, z - 0.035], [x + 0.03, 0.6, z + 0.035], MachineLook.Base));
        }
        for (var k = 0; k < 5; k++)
            p.Add(L([-1.0 + 0.4 * k + 0.02, 0.05, 1.0], [-1.0 + 0.4 * k + 0.2, 0.2, 1.016], MachineLook.Accent, "hazard paint"));
        p.Sock("-y", [0, 0, 0], "-y");
        p.Sock("+y", [0, 0.5, 0], "+y");
        p.Sock("-x", [-1.0, 0.25, 0], "-x");
        p.Sock("+x", [1.0, 0.25, 0], "+x");
        p.Sock("-z", [0, 0.25, -1.0], "-z");
        p.Sock("+z", [0, 0.25, 1.0], "+z");
        p.Stats(15700, 20000, 20, 6.0);
        p.Set(("trencher", Kind("counterweight")));
        return p;
    }

    // ---- Tumbler: 0.6 x 0.9 x 0.9 m, a five-sided tumbler on its hub, the axle along x through the origin ---------------------------

    private static Part Tumbler()
    {
        var c = Small;
        var p = new Part("Tumbler", c, Section, "A bucket ladder's tumbler: the five-sided wheel its chain of buckets turns round. Weld one to each end of a Ladder Frame (its hub's face to the frame's end); a Bucket Ladder Chain needs one on its body to run. Pressed at any size on the Drive die.",
            color: Body, group: Group);
        const double hx = 0.3, plate = 0.22;
        p.Add(Box([-hx, -TumblerHub, -TumblerHub], [hx, TumblerHub, TumblerHub], hidden: true));
        p.Add(L([-hx, -TumblerHub, -TumblerHub], [hx, TumblerHub, TumblerHub], MachineLook.Base, shape: Cyl("+x")));
        p.Add(Spin(L([-plate, -TumblerR, -TumblerR], [plate, TumblerR, TumblerR], Body, paintable: true, shape: Cyl("+x", 5)), "+x")); // (the five flats the chain's links sit on)
        foreach (var s in new[] { -1, 1 })
        {
            double a = s * plate, b = s * (plate + 0.03);
            p.Add(Spin(L([Math.Min(a, b), -TumblerR - 0.04, -TumblerR - 0.04], [Math.Max(a, b), TumblerR + 0.04, TumblerR + 0.04], MachineLook.Steel, "steel", shape: Cyl("+x", 5)), "+x")); // its guide flanges
        }
        foreach (var s in new[] { -1, 1 })
        {
            double a = s * hx, b = s * (hx - 0.03);
            p.Add(L([Math.Min(a, b) - (s < 0 ? 0.004 : -0.004), -0.12, -0.12], [Math.Max(a, b) + (s > 0 ? 0.004 : -0.004), 0.12, 0.12], MachineLook.Steel, "steel", shape: Cyl("+x", 12)));
        }
        p.Add(L([0.1, TumblerHub, -0.03], [0.16, TumblerHub + 0.04, 0.03], MachineLook.Accent));
        p.Sock("-x", [-hx, 0, 0], "-x");
        p.Sock("+x", [hx, 0, 0], "+x");
        p.Sock("+z", [0, 0, TumblerHub], "+z");
        p.Sock("-z", [0, 0, -TumblerHub], "-z");
        p.Stats(320, 1400, 10, 3.0);
        p.Set(("trencher", Kind("tumbler")), ("collider", "boxes"));
        return p;
    }

    // ---- Ladder Frame: 0.4 x 0.7 x 6 m, the frame the bucket chain runs round ----------------------------------------------------

    private static Part Frame()
    {
        var c = Small;
        var p = new Part("Ladder Frame", c, Section, "A bucket ladder's frame: a girder the chain of buckets runs round. Weld a Tumbler to each end (-z the top, +z the bottom) and the Bucket Ladder Chain on its top; hang it from a hinge or a hoist rope, its angle setting how deep it digs (0.7 of its length). Pressed at any size on the Beam die.",
            color: Body, group: Group);
        double x0 = -FrameHalfW, x1 = FrameHalfW, y0 = -FrameHalfH, y1 = FrameHalfH, rail = 0.04;
        p.Add(Box([x0, y0 + rail, 0], [x1, y1 - rail, FrameL]));
        p.Add(Box([-0.12, y1 - rail, 0.02], [0.12, y1, FrameL - 0.02], MachineLook.Steel));
        p.Add(Box([-0.12, y0, 0.02], [0.12, y0 + rail, FrameL - 0.02], MachineLook.Steel));
        // Rollers along the top run carry the loaded buckets; lattice bracing down each side.
        for (var k = 0; k < 7; k++)
        {
            var z = 0.5 + k * 0.85;
            p.Add(Spin(L([-0.16, y1 - rail - 0.02, z - 0.05], [0.16, y1 - rail + 0.02, z + 0.05], MachineLook.Steel, "steel", shape: Cyl("+x", 10)), "+x"));
            foreach (var s in new[] { -1, 1 })
            {
                double a = s * FrameHalfW, b = s * (FrameHalfW + 0.014);
                p.Add(L([Math.Min(a, b), y0 + 0.08, z - 0.3], [Math.Max(a, b), y1 - 0.08, z - 0.24], MachineLook.Base));
                p.Add(L([Math.Min(a, b), -0.03, z - 0.42], [Math.Max(a, b), 0.03, z + 0.42], Body, paintable: true));
            }
        }
        p.Add(L([x0 - 0.02, y0 + rail, 0], [x1 + 0.02, y1 - rail, 0.03], MachineLook.Base));
        p.Add(L([x0 - 0.02, y0 + rail, FrameL - 0.03], [x1 + 0.02, y1 - rail, FrameL], MachineLook.Base));
        p.Add(L([x0 - 0.016, 0.1, 0.1], [x1 + 0.016, 0.2, 0.3], MachineLook.Accent, "hazard paint"));
        p.Sock("-z", [0, 0, 0], "-z");
        p.Sock("+z", [0, 0, FrameL], "+z");
        p.Sock("+y", [0, y1, LadderSpan / 2 - TumblerHub], "+y");
        foreach (var (z, n) in new[] { (0.75, "0"), (3.0, "1"), (5.25, "2") })
        {
            p.Sock("-y." + n, [0, y0, z], "-y");
            p.Sock("-x." + n, [x0, 0, z], "-x");
            p.Sock("+x." + n, [x1, 0, z], "+x");
        }
        p.Stats(1100, 4000, 10, 5.0);
        p.Set(("trencher", Kind("ladderframe")), ("collider", "boxes"));
        return p;
    }

    // ---- Bucket Ladder Chain: 1 x 2.2 x 7.3 m, the loop of buckets round both tumblers ----------------------------------------------

    private static Part LadderChain()
    {
        var c = Small;
        var p = new Part("Bucket Ladder Chain", c, Section, "A bucket ladder's chain, one part for the whole loop of buckets: weld it on a Ladder Frame's top. With power and a Tumbler on its body it runs, and lowered into the ground or a bench's edge it digs, 0.105 b^2 cubic metres a second for buckets b wide; each bucket upends over the top tumbler into its bin, on to a Ring Chute or its Out. Pressed at any width and length on the Drive die.",
            role: "storage", color: Link, group: Group);
        double inner = TumblerR, mid = TumblerR + LinkT / 2, outer = TumblerR + LinkT, tip = outer + BucketOut;
        double z0 = 0, z1 = LadderSpan, hw = LadderHalfW;
        p.Add(Box([-hw, inner, z0], [hw, outer, z1], Link));
        p.Add(Box([-hw, -outer, z0], [hw, -inner, z1], Link));
        // The buckets along each run, scrolling the run's way (top run down to the nose: the loaded buckets climb the bottom run back up).
        var n = (int)Math.Floor((z1 - z0) / LadderPitch);
        for (var k = 0; k < n; k++)
        {
            var z = z0 + (k + 0.5) * LadderPitch;
            foreach (var (s, axis) in new[] { (1, "+z"), (-1, "-z") })
            {
                double ya = s * (outer + 0.004), yb = s * (outer + 0.04);
                p.Add(MachineLook.Work(L([-hw, Math.Min(ya, yb), z - 0.3], [hw, Math.Max(ya, yb), z + 0.3], MachineLook.Steel, "steel"), "slide", axis, LadderPitch)); // the link's plate
                double ba = s * (outer + 0.04), bb = s * (tip - 0.06);
                p.Add(MachineLook.Work(L([-hw + 0.04, Math.Min(ba, bb), z - 0.26], [hw - 0.04, Math.Max(ba, bb), z + 0.06], Body, paintable: true), "slide", axis, LadderPitch)); // the bucket's tub
                double la = s * (tip - 0.06), lb = s * tip;
                p.Add(MachineLook.Work(L([-hw + 0.06, Math.Min(la, lb), z - 0.26], [hw - 0.06, Math.Max(la, lb), z - 0.18], Carbide), "slide", axis, LadderPitch)); // its lip
            }
        }
        // Round each tumbler: links and buckets on the half circle.
        foreach (var (zc, s) in new[] { (z0, -1), (z1, 1) })
            for (var k = 1; k < 6; k++)
            {
                var a = Math.PI * k / 6;
                double y = mid * Math.Cos(a), z = zc + s * mid * Math.Sin(a);
                var axis = s > 0 ? (k < 3 ? "+z" : k == 3 ? "-y" : "-z") : (k < 3 ? "+z" : k == 3 ? "+y" : "-z");
                p.Add(MachineLook.Work(L([-hw, y - 0.06, z - 0.06], [hw, y + 0.06, z + 0.06], MachineLook.Steel, "steel"), "slide", axis, LadderPitch));
                if (k % 2 == 1)
                {
                    double by = (outer + BucketOut / 2) * Math.Cos(a), bz = zc + s * (outer + BucketOut / 2) * Math.Sin(a);
                    p.Add(MachineLook.Work(L([-hw + 0.04, by - 0.22, bz - 0.22], [hw - 0.04, by + 0.22, bz + 0.22], Body, paintable: true), "slide", axis, LadderPitch));
                }
            }
        // The dump lip at the top tumbler, and a lamp lit while it digs.
        p.Add(L([-hw, outer + 0.06, z0 - 0.02], [hw, outer + 0.12, z0 + 0.3], MachineLook.Base));
        p.Add(MachineLook.Work(L([-0.04, outer + 0.12, z0 + 0.4], [0.04, outer + 0.16, z0 + 0.5], Lamp), "glow"));
        p.Sock("-y", [0, inner, LadderSpan / 2], "-y");
        p.Sock("+y", [0, outer, LadderSpan / 2], "+y");
        p.Stats(1400, 3500, 12, 5.0);
        p.Set(("power", 36750),
            ("ports", Py.L(Port("Out", "out", [0, outer, z0], "+y"))),
            ("storage", Kw(("bulk", Kw(("material", "any"), ("capacity", 1280), ("chuteLoad", 640),
                ("min", Vec(-0.3, -inner + 0.05, z0 + 0.3)), ("max", Vec(0.3, inner - 0.05, z0 + 1.4)))))),
            ("trencher", Kind("chain", ("root", Vec(0, 0, z0)), ("nose", Vec(0, 0, z1)), ("half", R(tip)), ("width", R(2 * hw)), ("throw", Vec(2 * hw + 0.3, outer, z0)), ("pitch", LadderPitch), ("rate", 0.105))),
            ("collider", "boxes"));
        return p;
    }

    public void Make(PartOutput o) =>
        WriteParts(o, Out, [("", Wheel()), ("", Arc()), ("", Hub()), ("", Chute()), ("", Boom()), ("", Counterweight()), ("", Tumbler()), ("", Frame()), ("", LadderChain())]);
}
