using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The boring machine's pieces (terrain brief K4, Sean 2026-12-02; design page https://claude.ai/artifact/8kEhhhcDpwAbVZcjocLtVK
/// "Tunnelling heads"; docs/sandbox/constructs/gathering-and-salvage.md "Boring machines"): Constructs/Parts/BoringMachine. Each is a
/// loose part a player welds, pressed at any size (PressParts.Boring.cs), placeable in the designers as a catalogue part piece. No rig
/// generator: a machine is these three pieces, a power source, a store holding Lining Segments and, for its spoil, a bulk belt.
///   Face Wheel       the cutter, the full width of the tunnel (Ring die, grown alike): bolted to a Shield's front, with power it cuts the
///                    ground at its face and lays a bore of its radius each metre (ConstructCutters.Bore.cs). Its bin takes the spoil.
///   Shield           the tube the machine lives in, a little narrower than the bore (Tank die, stretched): its rams push the machine on.
///   Segment Erector  inside the shield's tail (Bracket die, grown alike): a ring of Lining Segments set behind the shield each segment's
///                    length, taken from any store on the machine. Without one the machine can't line.
/// Every piece's way forward is +z: weld the wheel to the shield's +z face and the erector to the back of the shield's bulkhead.
/// </summary>
public sealed class BoringMachineParts : IPartGenerator
{
    public string Name => "boring_machine_parts";

    /// <summary>Every piece: pressed only, no Assembling rows.</summary>
    internal static readonly HashSet<string> Pieces = new(["Face Wheel", "Shield", "Segment Erector"], StringComparer.Ordinal);

    private const string Out = "Constructs/Parts/BoringMachine";
    private const string Section = "Boring machines";
    private const string Group = "Gathering";
    private const string Body = "#7a6236"; // (the extraction kit's dusty ochre, it takes paint)
    private const string Carbide = "#1c1d20";
    private const string Lamp = "#3a3328";

    // The like machine bores 3 m: the wheel's lips 1.5 m round, the shield 2.9 m across and 4 m long.
    internal const double WheelR = 1.5, WheelHalfD = 0.3;
    internal const double Overcut = 1.04; // its gauge cutters cut this much wider than the wheel: room round the shield, whose new floor is never a lip
    internal const double ShieldR = 1.45, ShieldIn = 1.33, ShieldHalfL = 2.0, Bulkhead = 0.3;
    internal const double ErectorR = 1.0, ErectorHalfL = 0.5;

    private static PyDict Cyl(string front, int segments = 24) => Kw(("shape", "cylinder"), ("segments", segments), ("front", front));

    private static PyDict Tube(string front, double inner, int segments = 32) => Kw(("shape", "tube"), ("segments", segments), ("front", front), ("inner", R(inner)));

    private static PyDict? L(double[] mn, double[] mx, string color, string? finish = null, bool paintable = false, PyDict? shape = null) =>
        MachineLook.D(mn, mx, color, finish, paintable, shape);

    private static PyDict? Spin(PyDict? b) => MachineLook.Work(b, "spin", "+z");

    private static PyDict Kind(string kind, params (string Key, object? Value)[] more)
    {
        var d = Kw(("kind", kind));
        d.Update(more);
        return d;
    }

    // ---- Face Wheel: 3 x 3 x 0.6 m, its face at +z, its axle along z through the origin -------------------------------------------

    private static Part Wheel()
    {
        var p = new Part("Face Wheel", Medium, Section, "A boring machine's cutter, the full width of the tunnel: weld it to a Shield's front (+z). With power and the Shield on its body it cuts the ground at its face, a bore of its radius each metre, held while the machine has Lining Segments for a ring; its spoil goes on by a bulk belt linked from its Out, or off its spout. 0.1 m a second in dirt at any size. Pressed at any size on the Ring die, up to a 12 m bore.",
            role: "storage", color: Body, group: Group);
        const double h = WheelHalfD;
        // What it collides as (hidden, solid): an octagon of three boxes inside the wheel.
        p.Add(Box([-WheelR * 0.92, -WheelR * 0.38, -h], [WheelR * 0.92, WheelR * 0.38, h], hidden: true));
        p.Add(Box([-WheelR * 0.38, -WheelR * 0.92, -h], [WheelR * 0.38, WheelR * 0.92, h], hidden: true));
        p.Add(Box([-WheelR * 0.7, -WheelR * 0.7, -h], [WheelR * 0.7, WheelR * 0.7, h], hidden: true));
        p.Add(Box([-WheelR, -0.05, -h], [WheelR, 0.05, h], hidden: true)); // (its full width across x: a pressed wheel grows by its across over this)
        // The drum behind the face, the face plate, the rim band.
        p.Add(Spin(L([-WheelR + 0.06, -WheelR + 0.06, -h], [WheelR - 0.06, WheelR - 0.06, 0.12], MachineLook.Base, shape: Cyl("+z", 32))));
        p.Add(Spin(L([-WheelR + 0.02, -WheelR + 0.02, 0.12], [WheelR - 0.02, WheelR - 0.02, 0.2], Body, paintable: true, shape: Cyl("+z", 32))));
        p.Add(Spin(L([-WheelR, -WheelR, 0.04], [WheelR, WheelR, 0.18], MachineLook.Steel, "steel", shape: Tube("+z", (WheelR - 0.1) / WheelR, 32))));
        // Four spokes across the face, the muck openings between them, the centre cone.
        foreach (var (x, y) in new[] { (WheelR - 0.1, 0.12), (0.12, WheelR - 0.1) })
            p.Add(Spin(L([-x, -y, 0.2], [x, y, 0.25], MachineLook.Base)));
        foreach (var (x, y) in new[] { (0.7, 0.7), (-0.7, 0.7), (0.7, -0.7), (-0.7, -0.7) })
            p.Add(Spin(L([x * WheelR - 0.25, y * WheelR - 0.12, 0.2], [x * WheelR + 0.25, y * WheelR + 0.12, 0.215], Carbide)));
        p.Add(Spin(L([-0.3, -0.3, 0.2], [0.3, 0.3, h], MachineLook.Steel, "steel", shape: Cyl("+z", 16))));
        // Disc cutters along the spokes and round the gauge (the rim).
        for (var k = 0; k < 4; k++)
            foreach (var at in new[] { 0.45, 0.8, 1.15 })
            {
                var a = Math.PI / 2 * k + 0.2;
                double x = at * WheelR / 1.5 * Math.Cos(a), y = at * WheelR / 1.5 * Math.Sin(a);
                p.Add(Spin(L([x - 0.08, y - 0.08, 0.25], [x + 0.08, y + 0.08, h], Carbide, "steel", shape: Cyl("+z", 10))));
            }
        for (var k = 0; k < 8; k++)
        {
            var a = Math.PI / 4 * k + 0.4;
            double x = (WheelR - 0.12) * Math.Cos(a), y = (WheelR - 0.12) * Math.Sin(a);
            p.Add(Spin(L([x - 0.07, y - 0.07, 0.2], [x + 0.07, y + 0.07, 0.28], Carbide, "steel", shape: Cyl("+z", 10))));
        }
        // The muck ring at the back the spoil falls into, its Out at the bottom, and a lamp lit while it bores.
        p.Add(L([-0.5, -WheelR + 0.15, -h], [0.5, -WheelR + 0.45, -0.1], MachineLook.Base));
        p.Add(MachineLook.Work(L([-0.06, WheelR - 0.4, -h], [0.06, WheelR - 0.3, -h + 0.04], Lamp), "glow"));
        p.Sock("-z", [0, 0, -h], "-z");
        p.Stats(9000, 12000, 16, 8.0);
        p.Set(("power", 247000),
            ("ports", Py.L(Kw(("name", "Out"), ("type", "chute"), ("dir", "out"), ("at", Vec(0, -WheelR * 0.7, -h)), ("face", "-z")))),
            ("storage", Kw(("bulk", Kw(("material", "any"), ("capacity", 1600), ("chuteLoad", 800),
                ("min", Vec(-0.6, -0.6, -0.25)), ("max", Vec(0.6, 0.6, 0.1)))))),
            ("trencher", Kind("facewheel", ("root", Vec(0, 0, 0)), ("axis", Vec(0, 0, 1)), ("half", R(WheelR * Overcut)), ("width", R(2 * h)), ("throw", Vec(0, -WheelR * 0.7, -h - 0.4)))),
            ("collider", "boxes"));
        return p;
    }

    // ---- Shield: 2.9 x 2.9 x 4 m, a tube along z, the bulkhead at its front (+z) --------------------------------------------------

    private static Part Shield()
    {
        var p = new Part("Shield", Medium, Section, "A boring machine's shield: the tube it lives in, a little narrower than its bore. Weld a Face Wheel to its front (+z) and a Segment Erector to the back of its bulkhead; its rams push the machine on into the cut, and the erector sets each lining ring behind its tail. Pressed at any size on the Tank die.",
            color: Body, group: Group);
        const double l = ShieldHalfL;
        // Solid: the shell as eight blocks round it, every corner inside its radius (those on the axes flat on their outside: its sockets), the bulkhead.
        for (var k = 0; k < 8; k++)
        {
            var a = Math.PI / 4 * k;
            if (k % 2 == 0)
            {
                double cx = Math.Round(Math.Cos(a)), cy = Math.Round(Math.Sin(a));
                double[] mn = [cx != 0 ? Math.Min(cx * ShieldIn, cx * ShieldR) : -0.2, cy != 0 ? Math.Min(cy * ShieldIn, cy * ShieldR) : -0.2, -l];
                double[] mx = [cx != 0 ? Math.Max(cx * ShieldIn, cx * ShieldR) : 0.2, cy != 0 ? Math.Max(cy * ShieldIn, cy * ShieldR) : 0.2, l];
                p.Add(Box(mn, mx, hidden: true));
            }
            else
            {
                double m = ShieldR * 0.95 / Math.Sqrt(2) - 0.2, x = Math.Sign(Math.Cos(a)) * m, y = Math.Sign(Math.Sin(a)) * m; // (its outer corner at 0.95 of the radius: a round bore's wall is faceted)
                p.Add(Box([x - 0.2, y - 0.2, -l], [x + 0.2, y + 0.2, l], hidden: true));
            }
        }
        p.Add(Box([-0.9, -0.9, l - Bulkhead], [0.9, 0.9, l], hidden: true));
        // The skin, a darker band at each end, the bulkhead and its main bearing.
        p.Add(L([-ShieldR, -ShieldR, -l + 0.12], [ShieldR, ShieldR, l - 0.12], Body, paintable: true, shape: Tube("+z", ShieldIn / ShieldR, 40)));
        foreach (var (z0, z1) in new[] { (-l, -l + 0.12), (l - 0.12, l) })
            p.Add(L([-ShieldR, -ShieldR, z0], [ShieldR, ShieldR, z1], MachineLook.Base, shape: Tube("+z", (ShieldIn - 0.02) / ShieldR, 40)));
        p.Add(L([-ShieldIn + 0.01, -ShieldIn + 0.01, l - Bulkhead], [ShieldIn - 0.01, ShieldIn - 0.01, l - 0.02], MachineLook.Base, shape: Cyl("+z", 40)));
        p.Add(L([-0.7, -0.7, l - 0.02], [0.7, 0.7, l], MachineLook.Steel, "steel", shape: Cyl("+z", 24)));
        // The thrust rams round the inside, from the bulkhead back to the tail, their shoes at the tail.
        for (var k = 0; k < 8; k++)
        {
            var a = Math.PI / 4 * k + Math.PI / 8;
            double x = (ShieldIn - 0.16) * Math.Cos(a), y = (ShieldIn - 0.16) * Math.Sin(a);
            p.Add(L([x - 0.1, y - 0.1, -l + 0.3], [x + 0.1, y + 0.1, l - Bulkhead], MachineLook.Base, shape: Cyl("+z", 12)));
            p.Add(MachineLook.Work(L([x - 0.06, y - 0.06, -l + 0.06], [x + 0.06, y + 0.06, -l + 0.3], MachineLook.Steel, "steel", shape: Cyl("+z", 12)), "glow"));
            p.Add(L([x - 0.14, y - 0.14, -l + 0.02], [x + 0.14, y + 0.14, -l + 0.06], MachineLook.Accent));
        }
        p.Add(L([-0.5, ShieldR - 0.02, -1.2], [0.5, ShieldR + 0.01, 1.2], MachineLook.Accent, "hazard paint"));
        p.Sock("+z", [0, 0, l], "+z");
        p.Sock("erector", [0, 0, l - Bulkhead], "-z");
        p.Sock("-y", [0, -ShieldR, 0], "-y");
        p.Sock("+y", [0, ShieldR, 0], "+y");
        p.Sock("-x", [-ShieldR, 0, 0], "-x");
        p.Sock("+x", [ShieldR, 0, 0], "+x");
        p.Stats(14000, 20000, 24, 10.0);
        p.Set(("trencher", Kind("shield", ("force", 1500000), ("axis", Vec(0, 0, 1)))), ("collider", "boxes"));
        return p;
    }

    // ---- Segment Erector: 2 x 2 x 1 m, a turning ring with a gripper arm, bolted by its +z face -------------------------------------

    private static Part Erector()
    {
        var p = new Part("Segment Erector", Medium, Section, "A boring machine's erector: weld it to the back of a Shield's bulkhead. Each segment's length the machine goes, it sets a ring of Lining Segments (the Panel Former's Lining segment preset) behind the shield's tail, taking as many as go round its bore from any store on the machine. Without lining a machine bores only where the roof stands by depth, under the top 6 m. Pressed at any size on the Bracket die.",
            color: Body, group: Group);
        const double l = ErectorHalfL;
        p.Add(Box([-0.35, -0.35, -l], [0.35, 0.35, l], MachineLook.Base)); // the hub through it
        p.Add(Box([-0.45, -0.45, l - 0.1], [0.45, 0.45, l], MachineLook.Steel)); // its mounting plate
        p.Add(Box([-ErectorR, -0.05, -0.2], [ErectorR, 0.05, 0.1], hidden: true)); // (its ring's width across x: a pressed erector grows by its across over this)
        // The turning ring and its spokes, the radial arm and its grip pad, all turning together.
        p.Add(Spin(L([-ErectorR, -ErectorR, -0.2], [ErectorR, ErectorR, 0.1], Body, paintable: true, shape: Tube("+z", 0.84, 36))));
        p.Add(Spin(L([-ErectorR + 0.05, -0.08, -0.15], [ErectorR - 0.05, 0.08, 0.05], MachineLook.Base)));
        p.Add(Spin(L([-0.08, -ErectorR + 0.05, -0.15], [0.08, ErectorR - 0.05, 0.05], MachineLook.Base)));
        p.Add(Spin(L([-0.12, 0.35, -l], [0.12, ErectorR - 0.1, -0.2], MachineLook.Accent)));
        p.Add(Spin(L([-0.35, ErectorR - 0.12, -l], [0.35, ErectorR - 0.02, -0.25], MachineLook.Steel, "steel")));
        p.Add(Spin(MachineLook.Work(L([-0.04, ErectorR - 0.2, -l], [0.04, ErectorR - 0.14, -l + 0.03], Lamp), "glow")));
        p.Sock("+z", [0, 0, l], "+z");
        p.Sock("-z", [0, 0, -l], "-z");
        p.Stats(2500, 5000, 12, 6.0);
        p.Set(("trencher", Kind("erector")), ("collider", "boxes"));
        return p;
    }

    public void Make(PartOutput o) => WriteParts(o, Out, [("", Wheel()), ("", Shield()), ("", Erector())]);
}
