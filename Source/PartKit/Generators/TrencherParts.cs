using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The trencher's pieces (ore extraction kit, brief F, Sean 2026-12-01; design page "Trenching chains: follow a vein";
/// docs/sandbox/constructs/gathering-and-salvage.md "Trenchers"): Constructs/Parts/Trencher. Each is a loose part a player welds anywhere,
/// pressed at any size from an extrusion (PressParts.Trencher.cs), and placeable in the Ship Designer as a catalogue part piece. They make one
/// rig together, in one frame: z along the boom from its root, x across the cut, y the chain loop's height.
///   Trencher Sprocket  the drive sprocket at the boom's root: a toothed wheel on a hub. Its axle ends (+x, -x) take a hinge's leaf, so
///                      the boom swings about it as a real trencher's does; the boom welds to its +z.
///   Trencher Boom      a box girder with a wear rail along its top and bottom that the chain rides; the chain welds on its top.
///   Nose Idler         the plain wheel at the boom's tip that turns the chain back.
///   Cutter Chain       one part, the whole loop: links and picks round sprocket and idler. It is the cutter (ConstructCutters.cs): pushed
///                      through the ground with its loop running it cuts a slot its width and lays a bench cut each metre, and what it cuts
///                      rides up into its own little bin. It needs a Trencher Sprocket on its body and power (15 kW at 0.3 m, as width^1.8).
///   Spoil Auger        a flighted screw in a trough across the cut's top: the chain hands it what it cuts, and it throws it off its spout
///                      onto the ground beside the trench, into a truck under it, or onto a bulk belt or chute linked from its Spoil out.
///   Crumber Shoe       the curved shoe that trails the chain along the trench floor, scraping it clean.
///   Trencher Pick      one pick on its holder: the chain's are drawn on it; a loose one is for building with.
/// The chain's links and picks scroll round the loop while it cuts ("work": "slide", by a link's pitch), the wheels and the auger's flight
/// spin, and the auger's spout puffs dust (ConstructRender: a trencher piece shows work while any cutter on its body runs).
/// </summary>
public sealed class TrencherParts : IPartGenerator
{
    public string Name => "trencher_parts";

    private const string Out = "Constructs/Parts/Trencher";
    private const string Section = "Trenchers";
    private const string Group = "Gathering";
    private const string Body = "#7a6236"; // (the extraction kit's body tone: dusty ochre, it takes paint)
    private const string Link = "#4a4d52"; // a chain link: dark oiled steel
    private const string Carbide = "#1c1d20"; // a pick's tip
    private const string Lamp = "#3a3328"; // a lamp unlit ("glow" lights it while the chain runs)

    // The rig's measures (m): the chain loop's wheels sit Pitch apart on the boom's line, the loop's links ride at LinkR off it.
    internal const double HubR = 0.125; // the sprocket's and idler's hub: the boom's root and tip weld to its faces
    internal const double WheelR = 0.25; // the wheels' tips: the chain's inner face
    internal const double LinkT = 0.05; // a link's thickness
    internal const double PickOut = 0.075; // a pick's reach past the links
    internal const double BoomL = 3.0, BoomHalfW = 0.1, BoomHalfH = 0.25;
    internal const double Span = BoomL + 2 * HubR; // sprocket to idler (3.25)
    internal const double ChainHalfW = 0.15; // the cut's half width
    internal const double ChainPitch = 0.18; // a link's pitch (what the drawing scrolls by)

    private static PyDict Cyl(string front, int segments = 16) => Kw(("shape", "cylinder"), ("segments", segments), ("front", front));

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

    /// <summary>A wheel's teeth or spokes: <paramref name="n"/> small blocks round the axle (x) at radius <paramref name="r"/>, turning with it.</summary>
    private static void Ring(Part p, int n, double r, double size, double x0, double x1, string color, double phase = 0)
    {
        for (var k = 0; k < n; k++)
        {
            var a = phase + Math.Tau * k / n;
            double y = r * Math.Sin(a), z = r * Math.Cos(a);
            p.Add(Spin(L([x0, y - size / 2, z - size / 2], [x1, y + size / 2, z + size / 2], color), "+x"));
        }
    }

    // ---- Trencher Sprocket: 0.4 x 0.5 x 0.5 m, a toothed drive wheel on its hub, the axle along x ----------------------------------------

    private static Part Sprocket()
    {
        var c = Small;
        var p = new Part("Trencher Sprocket", c, Section, "A trencher's drive sprocket: weld a hinge's leaf to an axle end and the boom to its face, so the boom swings about it. A Cutter Chain needs one on its body to run. Pressed at any size on the Drive die.",
            color: Body, group: Group);
        const double hx = 0.2, plate = 0.07;
        // The hub (solid): a short drum along x, its faces the axle ends; the boom welds to its +z.
        p.Add(Box([-hx, -HubR, -HubR], [hx, HubR, HubR], hidden: true)); // (what it collides as)
        p.Add(L([-hx, -HubR, -HubR], [hx, HubR, HubR], MachineLook.Base, shape: Cyl("+x")));
        // The wheel: a steel plate, a raised boss each side, and the teeth round its rim, all turning with the chain.
        p.Add(Spin(L([-plate, -WheelR + 0.04, -WheelR + 0.04], [plate, WheelR - 0.04, WheelR - 0.04], MachineLook.Steel, "steel", shape: Cyl("+x", 24)), "+x"));
        Ring(p, 12, WheelR - 0.025, 0.05, -plate + 0.01, plate - 0.01, MachineLook.Steel);
        foreach (var s in new[] { -1, 1 })
        {
            double a = s * plate, b = s * (plate + 0.03);
            p.Add(Spin(L([Math.Min(a, b), -0.09, -0.09], [Math.Max(a, b), 0.09, 0.09], Body, paintable: true, shape: Cyl("+x")), "+x"));
            Ring(p, 6, 0.065, 0.022, Math.Min(b, b + s * 0.018), Math.Max(b, b + s * 0.018), MachineLook.Accent, Math.PI / 6); // (its bolt heads)
        }
        // Lightening holes in the plate, dark, turning with it.
        Ring(p, 5, 0.155, 0.05, -plate - 0.004, plate + 0.004, MachineLook.Base, 0.3);
        // The axle's end caps, and a grease nipple.
        foreach (var s in new[] { -1, 1 })
        {
            double a = s * hx, b = s * (hx - 0.03);
            p.Add(L([Math.Min(a, b) - (s < 0 ? 0.004 : -0.004), -0.07, -0.07], [Math.Max(a, b) + (s > 0 ? 0.004 : -0.004), 0.07, 0.07], MachineLook.Steel, "steel", shape: Cyl("+x", 12)));
        }
        p.Add(L([0.13, HubR, -0.02], [0.17, HubR + 0.03, 0.02], MachineLook.Accent));
        p.Sock("-x", [-hx, 0, 0], "-x");
        p.Sock("+x", [hx, 0, 0], "+x");
        p.Sock("+z", [0, 0, HubR], "+z");
        p.Sock("-y", [0, -HubR, 0], "-y");
        p.Stats(85, 600, 8, 2.5);
        p.Set(("trencher", Kind("sprocket")), ("collider", "boxes"));
        return p;
    }

    // ---- Nose Idler: 0.35 x 0.5 x 0.5 m, the plain wheel at the boom's tip ------------------------------------------------------------

    private static Part Idler()
    {
        var c = Small;
        var p = new Part("Nose Idler", c, Section, "The plain wheel at a trencher boom's tip that turns the cutter chain back: weld it to the boom's end by its -z. Pressed at any size on the Drive die.",
            color: Body, group: Group);
        const double hx = 0.175, rim = 0.06;
        p.Add(Box([-hx + 0.03, -HubR, -HubR], [hx - 0.03, HubR, HubR], hidden: true)); // (the hub, solid: what it collides as)
        p.Add(L([-hx + 0.03, -HubR, -HubR], [hx - 0.03, HubR, HubR], MachineLook.Base, shape: Cyl("+x")));
        // The fork's cheeks either side, the boom's end slides into them; a tension screw on top.
        foreach (var s in new[] { -1, 1 })
        {
            double a = s * hx, b = s * (hx - 0.03);
            p.Add(Box([Math.Min(a, b), -0.16, -HubR - 0.004], [Math.Max(a, b), 0.16, 0.1], Body));
        }
        p.Add(L([-0.04, 0.16, -HubR - 0.004], [0.04, 0.2, -0.02], MachineLook.Accent));
        // The wheel: a smooth rim between two flanges, spokes, turning.
        p.Add(Spin(L([-rim, -WheelR + 0.015, -WheelR + 0.015], [rim, WheelR - 0.015, WheelR - 0.015], MachineLook.Steel, "steel", shape: Cyl("+x", 24)), "+x"));
        foreach (var s in new[] { -1, 1 })
        {
            double a = s * rim, b = s * (rim + 0.02);
            p.Add(Spin(L([Math.Min(a, b), -WheelR, -WheelR], [Math.Max(a, b), WheelR, WheelR], Body, paintable: true, shape: Cyl("+x", 24)), "+x"));
        }
        Ring(p, 4, 0.14, 0.05, -rim - 0.024, rim + 0.024, MachineLook.Base, Math.PI / 4);
        p.Sock("-z", [0, 0, -HubR], "-z");
        p.Sock("-x", [-hx + 0.03, 0, 0], "-x");
        p.Sock("+x", [hx - 0.03, 0, 0], "+x");
        p.Stats(55, 420, 8, 2.5);
        p.Set(("trencher", Kind("idler")), ("collider", "boxes"));
        return p;
    }

    // ---- Trencher Boom: 0.2 x 0.5 x 3 m, a box girder with the chain's wear rails --------------------------------------------------

    private static Part Boom()
    {
        var c = Small;
        var p = new Part("Trencher Boom", c, Section, "A trencher's boom: a box girder the cutter chain runs round. Weld a Trencher Sprocket to its root (-z), a Nose Idler to its tip (+z) and the Cutter Chain on its top. Its angle sets the trench's depth (0.87 of its length at 60 degrees). Pressed at any size on the Beam die.",
            color: Body, group: Group);
        double x0 = -BoomHalfW, x1 = BoomHalfW, y0 = -BoomHalfH, y1 = BoomHalfH, rail = 0.03;
        p.Add(Box([x0, y0 + rail, 0], [x1, y1 - rail, BoomL])); // the girder
        p.Add(Box([-0.06, y1 - rail, 0.02], [0.06, y1, BoomL - 0.02], MachineLook.Steel)); // the wear rails the chain rides
        p.Add(Box([-0.06, y0, 0.02], [0.06, y0 + rail, BoomL - 0.02], MachineLook.Steel));
        // Flanges either side of each rail, and the guide shoes that keep the chain on.
        foreach (var y in new[] { y1 - rail - 0.02, y0 + rail })
        {
            p.Add(L([x0 - 0.012, y, 0.05], [x0, y + 0.02, BoomL - 0.05], MachineLook.Base));
            p.Add(L([x1, y, 0.05], [x1 + 0.012, y + 0.02, BoomL - 0.05], MachineLook.Base));
        }
        // Lightening holes down each side, and the stiffeners between them.
        for (var k = 0; k < 6; k++)
        {
            var z = 0.3 + k * 0.45;
            foreach (var s in new[] { -1, 1 })
            {
                double a = s * BoomHalfW, b = s * (BoomHalfW + 0.012);
                p.Add(L([Math.Min(a, b), -0.1, z], [Math.Max(a, b), 0.1, z + 0.28], MachineLook.Base, shape: Kw(("shape", "cylinder"), ("segments", 12), ("front", s < 0 ? "-x" : "+x"))));
                p.Add(L([Math.Min(a, b), y0 + rail + 0.02, z + 0.33], [Math.Max(a, b), y1 - rail - 0.02, z + 0.37], Body, paintable: true));
            }
        }
        // The root's flange plate, the tip's tension block, and a hazard band near the root.
        p.Add(L([x0 - 0.02, y0 + rail, 0], [x1 + 0.02, y1 - rail, 0.03], MachineLook.Base));
        p.Add(L([x0 - 0.02, y0 + rail, BoomL - 0.03], [x1 + 0.02, y1 - rail, BoomL], MachineLook.Base));
        p.Add(L([x0 - 0.016, 0.06, 0.08], [x1 + 0.016, 0.12, 0.24], MachineLook.Accent, "hazard paint"));
        p.Add(L([-0.03, -0.03, BoomL - 0.2], [0.03, 0.03, BoomL - 0.03], MachineLook.Steel, "steel", shape: Cyl("+z", 10))); // the tension screw's end
        p.Sock("-z", [0, 0, 0], "-z");
        p.Sock("+z", [0, 0, BoomL], "+z");
        p.Sock("+y", [0, y1, Span / 2 - HubR], "+y"); // (the chain's: under its top run's middle)
        foreach (var (z, n) in new[] { (0.5, "-y.0"), (1.5, "-y.1"), (2.5, "-y.2") })
            p.Sock(n, [0, y0, z], "-y");
        foreach (var (z, n) in new[] { (0.75, "0"), (2.25, "1") })
        {
            p.Sock("-x." + n, [x0, 0, z], "-x");
            p.Sock("+x." + n, [x1, 0, z], "+x");
        }
        p.Stats(260, 1500, 10, 4.0);
        p.Set(("trencher", Kind("boom")), ("collider", "boxes"));
        return p;
    }

    // ---- Cutter Chain: 0.3 x 0.75 x 4 m, the whole loop of links and picks round sprocket and idler ---------------------------------

    private static Part Chain()
    {
        var c = Small;
        var p = new Part("Cutter Chain", c, Section, "A trencher's cutter chain, one part for the whole loop: weld it on a Trencher Boom's top. With power and a Trencher Sprocket on its body it runs, and pushed into the ground it cuts a slot its width and as deep as it reaches; what it cuts rides up to its Spoil out, or to a Spoil Auger. 15 kW at 0.3 m wide. Pressed at any width and length on the Drive die.",
            role: "storage", color: Link, group: Group);
        double inner = WheelR, mid = WheelR + LinkT / 2, outer = WheelR + LinkT, tip = outer + PickOut;
        double z0 = 0, z1 = Span;
        // The runs (solid): a strip under the top run's links and one over the bottom run's, riding the boom's rails.
        p.Add(Box([-ChainHalfW, inner, z0], [ChainHalfW, outer, z1], Link)); // (as wide as the cut: a pressed chain's blank across is its width)
        p.Add(Box([-ChainHalfW, -outer, z0], [ChainHalfW, -inner, z1], Link));
        // The links along each run, a pick on every other one, scrolling the run's way (top run to the nose, bottom back to the root).
        var n = (int)Math.Floor((z1 - z0) / ChainPitch);
        for (var k = 0; k < n; k++)
        {
            var z = z0 + (k + 0.5) * ChainPitch;
            foreach (var (s, axis) in new[] { (1, "+z"), (-1, "-z") })
            {
                double ya = s * (outer + 0.004), yb = s * (outer + 0.016);
                p.Add(MachineLook.Work(L([-ChainHalfW, Math.Min(ya, yb), z - 0.07], [ChainHalfW, Math.Max(ya, yb), z + 0.07], MachineLook.Steel, "steel"), "slide", axis, ChainPitch)); // a link's plate
                if (k % 2 == 0)
                {
                    var x = (k / 2 % 3 - 1) * (ChainHalfW - 0.05); // (picks lace across the cut: left, middle, right)
                    double pa = s * (outer + 0.016), pb = s * (tip - 0.025);
                    p.Add(MachineLook.Work(L([x - 0.03, Math.Min(pa, pb), z - 0.04], [x + 0.03, Math.Max(pa, pb), z + 0.03], MachineLook.Accent), "slide", axis, ChainPitch)); // the holder
                    double ta = s * (tip - 0.025), tb = s * tip;
                    p.Add(MachineLook.Work(L([x - 0.016, Math.Min(ta, tb), z - 0.02], [x + 0.016, Math.Max(ta, tb), z + 0.012], Carbide), "slide", axis, ChainPitch)); // its carbide tip
                }
            }
        }
        // Round each wheel: links on the half circle, each scrolling the way the loop goes there, nearest axis.
        foreach (var (zc, s) in new[] { (z0, -1), (z1, 1) })
            for (var k = 1; k < 6; k++)
            {
                var a = Math.PI * k / 6; // 0 at the top, pi at the bottom
                double y = mid * Math.Cos(a), z = zc + s * mid * Math.Sin(a);
                // The loop runs to the nose on top, down round the nose, back along the bottom, up round the root.
                var axis = s > 0 ? (k < 3 ? "+z" : k == 3 ? "-y" : "-z") : (k < 3 ? "+z" : k == 3 ? "+y" : "-z");
                p.Add(MachineLook.Work(L([-ChainHalfW, y - 0.035, z - 0.035], [ChainHalfW, y + 0.035, z + 0.035], MachineLook.Steel, "steel"), "slide", axis, ChainPitch));
                if (k % 2 == 1)
                {
                    double py = (tip - 0.03) * Math.Cos(a), pz = zc + s * (tip - 0.03) * Math.Sin(a);
                    p.Add(MachineLook.Work(L([-0.016, py - 0.028, pz - 0.028], [0.016, py + 0.028, pz + 0.028], Carbide), "slide", axis, ChainPitch));
                }
            }
        // The spoil it carries up rides at the root: the bin's heap shows there; a lamp on the top run's guard lights while it cuts.
        p.Add(L([-0.05, outer + 0.02, z0 + 0.25], [0.05, outer + 0.05, z0 + 0.4], MachineLook.Base));
        p.Add(MachineLook.Work(L([-0.03, outer + 0.05, z0 + 0.28], [0.03, outer + 0.07, z0 + 0.37], Lamp), "glow"));
        p.Sock("-y", [0, inner, Span / 2], "-y"); // (onto the boom's top)
        p.Sock("+y", [0, outer, Span / 2], "+y");
        p.Stats(140, 900, 12, 4.0);
        p.Set(("power", 15000),
            ("ports", Py.L(Port("Spoil out", "out", [0, outer, z0], "+y"))),
            ("storage", Kw(("bulk", Kw(("material", "any"), ("capacity", 60), ("chuteLoad", 40),
                ("min", Vec(-0.12, -inner + 0.02, z0 + 0.3)), ("max", Vec(0.12, inner - 0.02, z0 + 1.0)))))),
            ("trencher", Kind("chain", ("root", Vec(0, 0, z0)), ("nose", Vec(0, 0, z1)), ("half", R(tip)), ("width", R(2 * ChainHalfW)), ("throw", Vec(2 * ChainHalfW + 0.25, outer, z0)), ("pitch", ChainPitch))),
            ("collider", "boxes"));
        return p;
    }

    // ---- Spoil Auger: 1.5 x 0.5 x 0.5 m, a flighted screw in a trough, its spout at -x ------------------------------------------------

    private static Part Auger()
    {
        var c = Small;
        var p = new Part("Spoil Auger", c, Section, "A trencher's spoil auger: the chain hands it what it cuts and it throws it off its spout (-x end): onto the ground beside the trench, into a truck or bin under the spout, or onto a bulk belt or chute linked from its Spoil out. Pressed at any size on the Shaft die.",
            role: "storage", color: Body, group: Group);
        double x0 = -0.75, x1 = 0.75, r = 0.25;
        // The trough (solid): a floor and two sides, end plates.
        p.Add(Box([x0 + 0.05, -r, -r], [x1 - 0.2, -r + 0.05, r]));
        p.Add(Box([x0 + 0.05, -r + 0.05, -r], [x1 - 0.2, 0.05, -r + 0.04], Body));
        p.Add(Box([x0 + 0.05, -r + 0.05, r - 0.04], [x1 - 0.2, 0.05, r], Body));
        p.Add(Box([x1 - 0.2, -r, -r], [x1 - 0.17, r - 0.05, r], MachineLook.Base)); // the drive end's plate
        // The screw: its shaft and the flight's turns (discs), spinning; bearings at each end.
        p.Add(Spin(L([x0 + 0.02, -0.04, -0.04], [x1 - 0.2, 0.04, 0.04], MachineLook.Steel, "steel", shape: Cyl("+x", 12)), "+x"));
        for (var k = 0; k < 9; k++)
        {
            var fx = x0 + 0.1 + k * 0.13;
            p.Add(Spin(L([fx, -0.19, -0.19], [fx + 0.03, 0.19, 0.19], MachineLook.Steel, "steel", shape: Cyl("+x", 16)), "+x"));
        }
        p.Add(L([x0 + 0.02, -0.07, -0.07], [x0 + 0.06, 0.07, 0.07], MachineLook.Base, shape: Cyl("+x", 12)));
        // The drive: a gear motor at +x, body tone, a lamp that lights while it throws.
        p.Add(Box([x1 - 0.17, -0.18, -0.16], [x1, 0.14, 0.16], Body));
        foreach (var k in new[] { 0, 1, 2 })
            p.Add(L([x1 - 0.14 + k * 0.05, 0.14, -0.15], [x1 - 0.12 + k * 0.05, 0.16, 0.15], MachineLook.Base));
        p.Add(MachineLook.Work(L([x1 - 0.06, 0.14, 0.1], [x1 - 0.02, 0.17, 0.14], Lamp), "glow"));
        // The spout: a short chute down at the -x end, a hazard band, and the dust it throws.
        p.Add(L([x0, -r - 0.1, -0.16], [x0 + 0.04, -r + 0.05, 0.16], MachineLook.Base));
        p.Add(L([x0 + 0.06, -r - 0.012, -r - 0.004], [x0 + 0.26, -r, r + 0.004], MachineLook.Accent, "hazard paint"));
        p.Add(MachineLook.Work(L([x0 - 0.12, -r - 0.25, -0.12], [x0 + 0.04, -r - 0.05, 0.12], "#8c7a5c"), "smoke"));
        p.Sock("-y", [0, -r, 0], "-y");
        p.Sock("+x", [x1, 0, 0], "+x");
        p.Sock("-z", [0, -0.1, -r], "-z");
        p.Sock("+z", [0, -0.1, r], "+z");
        p.Stats(120, 700, 8, 3.0);
        p.Set(("ports", Py.L(Port("Spoil out", "out", [x0 + 0.05, -0.1, 0], "-x"))),
            ("storage", Kw(("bulk", Kw(("material", "any"), ("capacity", 120), ("chuteLoad", 60),
                ("min", Vec(x0 + 0.08, -r + 0.06, -r + 0.05)), ("max", Vec(x1 - 0.22, 0.02, r - 0.05)))))),
            ("trencher", Kind("auger", ("throw", Vec(x0 - 0.1, -r - 0.05, 0)))),
            ("collider", "boxes"));
        return p;
    }

    // ---- Crumber Shoe: 0.4 x 0.3 x 0.6 m, a curved shoe on a stalk, trailing the chain along the floor --------------------------------

    private static Part Crumber()
    {
        var c = Small;
        var p = new Part("Crumber Shoe", c, Section, "The curved shoe that trails a trencher's chain along the trench floor and scrapes it clean: weld it under the boom near its root. Pressed at any width on the Plate die.",
            color: Body, group: Group);
        double hw = 0.2, t = 0.03;
        // The shoe: a curved mouldboard in four steps from the floor up its back, its front edge a wear lip.
        for (var k = 0; k < 4; k++)
        {
            double a0 = Math.PI / 2 * k / 4, a1 = Math.PI / 2 * (k + 1) / 4;
            double z = 0.05 + 0.22 * (1 - Math.Cos(a1)), y = 0.2 * Math.Sin(a0);
            p.Add(Box([-hw, y, z], [hw, y + 0.06, z + t + 0.03], Body));
        }
        p.Add(Box([-hw, 0, 0.05], [hw, t, 0.6])); // its floor plate (solid), along the trench
        p.Add(L([-hw - 0.004, 0, 0.5], [hw + 0.004, t + 0.012, 0.6], "#5d5f62", "steel")); // the wear lip
        foreach (var s in new[] { -1, 1 })
            p.Add(L([s < 0 ? -hw - 0.012 : hw, 0.01, 0.1], [s < 0 ? -hw : hw + 0.012, 0.2, 0.45], MachineLook.Base)); // its side cheeks
        // The stalk up to its mount, braced.
        p.Add(Box([-0.05, 0.2, 0.0], [0.05, 0.3, 0.12], MachineLook.Base));
        p.Add(L([-0.03, 0.12, 0.12], [0.03, 0.27, 0.3], MachineLook.Base));
        p.Add(L([-0.05, 0.27, 0.03], [0.05, 0.3, 0.09], MachineLook.Accent));
        p.Sock("+y", [0, 0.3, 0.06], "+y");
        p.Sock("-y", [0, 0, 0.3], "-y");
        p.Stats(185, 600, 8, 2.5);
        p.Set(("trencher", Kind("crumber")), ("collider", "boxes"));
        return p;
    }

    // ---- Trencher Pick: 0.1 x 0.1 x 0.25 m, a conical pick in its holder --------------------------------------------------------------

    private static Part Pick()
    {
        var c = Small;
        var p = new Part("Trencher Pick", c, Section, "One pick in its holder, as a cutter chain carries them: the small-parts cell presses them by the hundred. Weld one on to build a toothed edge. Pressed at any size on the Bracket die.",
            color: MachineLook.Accent, group: Group);
        p.Add(Box([-0.05, 0, 0], [0.05, 0.05, 0.12], MachineLook.Accent)); // the holder's base (solid)
        p.Add(L([-0.035, 0.05, 0.01], [0.035, 0.09, 0.11], MachineLook.Accent));
        p.Add(L([-0.03, 0.025, 0.12], [0.03, 0.085, 0.17], MachineLook.Steel, "steel", shape: Cyl("+z", 12))); // the shank's collar
        p.Add(L([-0.018, 0.037, 0.17], [0.018, 0.073, 0.25], Carbide, shape: Kw(("shape", "cylinder"), ("segments", 12), ("front", "+z"), ("taper", Py.L(0.2, 0.2))))); // its carbide tip
        p.Sock("-y", [0, 0, 0.06], "-y");
        p.Sock("-z", [0, 0.025, 0], "-z");
        p.Stats(4, 60, 6, 1.0);
        p.Set(("trencher", Kind("pick")));
        return p;
    }

    public void Make(PartOutput o) =>
        WriteParts(o, Out, [("", Sprocket()), ("", Boom()), ("", Idler()), ("", Chain()), ("", Auger()), ("", Crumber()), ("", Pick())]);
}
