using static CallOfSlop.PartKit.PartKitMath;
using static CallOfSlop.PartKit.MachineLookShort;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The Works Generator (Constructs/Parts/WorksPower; docs/sandbox/constructs/power-and-links.md "The Works Generator"): one big, slow
/// V16 engine and its alternator on one bedplate, a power plant (role <c>generator</c>, on fuel) that gives a whole works' power on the
/// body it stands on. Sean, 2026-12-01: "look into building a single large generator instead of having these smaller high-pitched ones
/// all over the place": four Engine Kit sets (small pieces, high revs, a body each on a heavy power cable) became this one machine.
/// It runs as the circuit asks, as any plant does (ConstructPlant.cs); while it gives power its flywheel and radiator fans turn, its
/// rocker gear works, its exhaust manifold and turbo housings glow and both stacks smoke (ConstructRender: a plant's "work" boxes), and
/// it is heard as a slow 16-cylinder engine (its "rpm" and "cylinders": EngineSounds). Medium class, 5 x 15 m, 8 m to the stack tops.
/// Read docs/sandbox/constructs/look.md "Machine look" before changing it.
/// </summary>
public sealed class WorksGeneratorParts : IPartGenerator
{
    public string Name => "works_generator";

    private const string Out = "Constructs/Parts/WorksPower";
    private const string Section = "Power plants";

    public const string PartName = "Works Generator";
    public const int RateKw = 3000, Rpm = 375, Cylinders = 16;

    // The machine's tones: a dark bedplate and frames, an engine green body, bare steel, copper, the hot parts (dull until it runs).
    public const string BodyColour = "#3f5a48";

    private const string Bed = "#2a2e32", Body = BodyColour, BodyDark = "#30463a", Steel = MachineLook.Steel, Copper = "#b8733e",
        Plate = "#d9c27a", Hot = MachineLook.Hot, Lamp = "#3fd26a", Lagging = "#9a948a";

    // Where things are (part frame, metres; the floor is y -0.5, x across, z along: the alternator at -z, the radiator at +z).
    private const double Floor = -0.5, BedTop = -0.1;
    private const double X = 2.5, Z = 7.5, Top = 7.5;
    private const double AltZ0 = -7.2, AltZ1 = -5.6, AltHalf = 2.1, AltTop = 3.4; // the alternator's housing
    private const double FlyZ0 = -4.56, FlyZ1 = -4.26, FlyY = 1.75, FlyR = 1.58; // the flywheel, between them
    private const double EngZ0 = -4.08, EngZ1 = 4.92, EngHalf = 1.8, CaseTop = 1.9; // the crankcase
    private const double BankZ0 = -3.9, BankZ1 = 4.1, BankIn = 0.42, BankOut = 1.74, BankTop = 2.9; // each cylinder bank
    private const double TurboZ0 = 4.28, TurboZ1 = 4.88, TurboX = 0.92; // the turbos at the engine's free end, under the stacks
    private const double RadZ0 = 5.4, RadZ1 = 7.4, RadHalf = 2.3, RadTop = 2.6; // the radiator block

    private static PyDict Cyl(string front, int segments = 16) => Kw2(("shape", "cylinder"), ("segments", segments), ("front", front));

    private static PyDict Kw2(params (string Key, object? Value)[] kv) => PartKitMath.Kw(kv);

    private static PyDict? Work(PyDict? b, string kind, string? axis = null, double travel = 0) => MachineLook.Work(b, kind, axis, travel);

    private static Part Make()
    {
        var p = new Part(PartName, Medium, Section,
            $"One big, slow V16 and its alternator on one bedplate: up to {RateKw / 1000} MW into the circuit of the body it stands on, burning fuel piped to its Fuel in. " +
            "A whole works' power in one machine. It runs as the circuit asks.",
            role: "generator", tool: "wrench", color: Body, group: "Medium");

        // ---- Solid boxes: the bedplate, the alternator, the crankcase and banks, the radiator, the stacks, the cable box, the fuel filter, the cabinet.
        p.Add(Box([-X, Floor, -Z], [X, BedTop, Z], Bed));
        p.Add(Box([-AltHalf, BedTop, AltZ0], [AltHalf, AltTop, AltZ1], Body));
        p.Add(Box([-EngHalf, BedTop, EngZ0], [EngHalf, CaseTop, EngZ1], Body));
        foreach (var s in new[] { -1, 1 })
            p.Add(Box(Lo(s, BankIn, BankOut, CaseTop, BankTop, BankZ0, BankZ1), Hi(s, BankIn, BankOut, CaseTop, BankTop, BankZ0, BankZ1), Body));
        p.Add(Box([-RadHalf, BedTop, RadZ0], [RadHalf, RadTop, RadZ1], BodyDark));
        foreach (var s in new[] { -1, 1 })
            p.Add(Box([s * TurboX - 0.24, 3.02, TurboZ0 + 0.06], [s * TurboX + 0.24, Top - 0.2, TurboZ1 - 0.06], Lagging)); // (a stack, inside its round look)
        p.Add(Box([AltHalf, 0.55, -6.9], [X, 1.65, -5.8], Bed)); // (the cable box: Power out on its face)
        p.Add(Box([-X, BedTop, 1.0], [-EngHalf, 1.05, 2.0], Bed)); // (the fuel filter housing: Fuel in on its face)
        p.Add(Box([EngHalf, BedTop, -3.4], [2.45, 2.2, -2.0], Bed)); // (the control cabinet)

        // ---- The bedplate: a dark kerb, hazard paint round the flywheel pit, anchor bolts.
        MachineLook.Skirt(p, -X + 0.06, X - 0.06, -Z + 0.06, Z - 0.06, Floor + 0.02, BedTop + 0.04, 0.004);
        MachineLook.Hazard(p, [-X + 0.2, BedTop, FlyZ0 - 0.12], [X - 0.2, BedTop + 0.014, FlyZ1 + 0.12]);
        foreach (var bx in new[] { -2.25, 2.25 })
            for (var bz = -7.0; bz <= 7.01; bz += 2.0)
                p.Add(L([bx - 0.07, BedTop, bz - 0.07], [bx + 0.07, BedTop + 0.06, bz + 0.07], Steel));

        // ---- The alternator: cooling fins down both sides, ribs over the top, the exciter on its end, the terminal box, the rating plate.
        for (var k = 0; k < 9; k++)
        {
            var z = AltZ0 + 0.18 + k * (AltZ1 - AltZ0 - 0.41) / 8;
            foreach (var s in new[] { -1, 1 })
                p.Add(L(s < 0 ? [-AltHalf - 0.06, 0.25, z] : [AltHalf - 0.004, 0.25, z], s < 0 ? [-AltHalf + 0.004, AltTop - 0.35, z + 0.05] : [AltHalf + 0.06, AltTop - 0.35, z + 0.05], BodyDark));
        }
        foreach (var z in new[] { AltZ0 + 0.3, (AltZ0 + AltZ1) / 2, AltZ1 - 0.3 })
            p.Add(L([-AltHalf + 0.1, AltTop - 0.004, z - 0.08], [AltHalf - 0.1, AltTop + 0.08, z + 0.08], BodyDark));
        p.Add(L([-1.0, 0.75, -Z + 0.002], [1.0, 2.75, AltZ0 + 0.004], BodyDark, shape: Cyl("-z"))); // (the exciter's drum)
        p.Add(L([-0.35, 1.4, -Z + 0.004], [0.35, 2.1, -Z + 0.08], Steel, shape: Cyl("-z"))); // (its bearing cap)
        p.Add(L([-0.75, AltTop + 0.08, -6.9], [0.75, AltTop + 0.75, -5.9], Bed)); // (the terminal box)
        foreach (var x in new[] { -0.45, 0.0, 0.45 })
            p.Add(L([x - 0.06, AltTop + 0.746, -6.46], [x + 0.06, AltTop + 0.92, -6.34], Copper));
        p.Add(L([AltHalf + 0.002, 2.2, -7.0], [AltHalf + 0.03, 2.9, -6.95 + 0.9], Plate));

        // ---- The flywheel: a heavy disc between alternator and engine, two spokes that turn with it, its guard's posts and rail.
        p.Add(L([-FlyR, FlyY - FlyR, FlyZ0], [FlyR, FlyY + FlyR, FlyZ1], Steel, shape: Cyl("+z", 24)));
        p.Add(Work(L([-FlyR + 0.12, FlyY - 0.11, FlyZ0 - 0.04], [FlyR - 0.12, FlyY + 0.11, FlyZ0 + 0.005], MachineLook.Accent), "spin", "+z"));
        p.Add(Work(L([-0.11, FlyY - FlyR + 0.12, FlyZ0 - 0.045], [0.11, FlyY + FlyR - 0.12, FlyZ0 + 0.004], MachineLook.Accent), "spin", "+z"));
        p.Add(L([-0.32, FlyY - 0.32, FlyZ1 - 0.004], [0.32, FlyY + 0.32, EngZ0 + 0.004], Steel, shape: Cyl("+z"))); // (the coupling)
        p.Add(L([-0.26, FlyY - 0.26, AltZ1 - 0.004], [0.26, FlyY + 0.26, FlyZ0 + 0.004], Steel, shape: Cyl("+z"))); // (the alternator's shaft, in the open between them)
        p.Add(Work(L([-0.36, FlyY - 0.36, AltZ1 + 0.3], [0.36, FlyY + 0.36, AltZ1 + 0.42], MachineLook.Accent), "spin", "+z")); // (its square drive flange: turns)
        foreach (var s in new[] { -1, 1 })
            p.Add(L([s * 1.86 - 0.05, BedTop, FlyZ0 - 0.06], [s * 1.86 + 0.05, FlyY + FlyR + 0.15, FlyZ1 + 0.06], MachineLook.Base));
        p.Add(L([-1.91, FlyY + FlyR + 0.15, FlyZ0 - 0.06], [1.91, FlyY + FlyR + 0.25, FlyZ1 + 0.06], MachineLook.Accent));

        // ---- The engine: crankcase doors, two banks of eight heads, rocker covers with their rocker gear (it works), the manifolds.
        for (var k = 0; k < 8; k++)
        {
            var z0 = BankZ0 + 0.1 + k * 1.0;
            var z1 = z0 + 0.82;
            foreach (var s in new[] { -1, 1 })
            {
                p.Add(L(s < 0 ? [-EngHalf - 0.03, 0.35, z0 + 0.06] : [EngHalf - 0.004, 0.35, z0 + 0.06], s < 0 ? [-EngHalf + 0.004, 1.45, z1 - 0.06] : [EngHalf + 0.03, 1.45, z1 - 0.06], BodyDark)); // (a crankcase door)
                p.Add(L(Lo(s, BankIn + 0.04, BankOut - 0.04, BankTop - 0.004, BankTop + 0.32, z0, z1), Hi(s, BankIn + 0.04, BankOut - 0.04, BankTop - 0.004, BankTop + 0.32, z0, z1), BodyDark)); // (a head)
                p.Add(L(Lo(s, BankIn + 0.12, BankOut - 0.12, BankTop + 0.316, BankTop + 0.48, z0 + 0.08, z1 - 0.08), Hi(s, BankIn + 0.12, BankOut - 0.12, BankTop + 0.316, BankTop + 0.48, z0 + 0.08, z1 - 0.08), Body, paintable: true)); // (its rocker cover)
                foreach (var dz in new[] { 0.25, 0.57 })
                    p.Add(Work(L(Lo(s, BankIn + 0.3, BankOut - 0.3, BankTop + 0.476, BankTop + 0.56, z0 + dz - 0.04, z0 + dz + 0.04), Hi(s, BankIn + 0.3, BankOut - 0.3, BankTop + 0.476, BankTop + 0.56, z0 + dz - 0.04, z0 + dz + 0.04), Steel), "stroke", "+y", 0.05)); // (a rocker's top: it works)
                p.Add(L(Lo(s, BankOut - 0.004, BankOut + 0.16, CaseTop + 0.2, CaseTop + 0.5, z0 + 0.25, z1 - 0.25), Hi(s, BankOut - 0.004, BankOut + 0.16, CaseTop + 0.2, CaseTop + 0.5, z0 + 0.25, z1 - 0.25), Steel)); // (a fuel pump)
            }
        }
        foreach (var s in new[] { -1, 1 })
        {
            p.Add(L(Lo(s, BankOut + 0.16, BankOut + 0.34, CaseTop + 0.05, CaseTop + 0.42, BankZ0 + 0.2, BankZ1 - 0.1), Hi(s, BankOut + 0.16, BankOut + 0.34, CaseTop + 0.05, CaseTop + 0.42, BankZ0 + 0.2, BankZ1 - 0.1), MachineLook.Base)); // (the fuel rail)
            p.Add(L(Lo(s, BankIn - 0.004, BankIn + 0.26, BankTop + 0.6, BankTop + 0.9, BankZ0 + 0.2, TurboZ0 + 0.08), Hi(s, BankIn - 0.004, BankIn + 0.26, BankTop + 0.6, BankTop + 0.9, BankZ0 + 0.2, TurboZ0 + 0.08), Lagging)); // (the charge air pipe)
        }
        p.Add(Work(L([-0.36, CaseTop + 0.4, BankZ0 + 0.15], [0.36, CaseTop + 0.86, TurboZ0 + 0.02], Hot), "glow")); // (the exhaust manifold, down the vee)
        for (var k = 0; k < 8; k++)
        {
            var z = BankZ0 + 0.5 + k * 1.0;
            foreach (var s in new[] { -1, 1 })
                p.Add(Work(L(Lo(s, 0.36 - 0.004, BankIn + 0.004, CaseTop + 0.52, CaseTop + 0.74, z - 0.12, z + 0.12), Hi(s, 0.36 - 0.004, BankIn + 0.004, CaseTop + 0.52, CaseTop + 0.74, z - 0.12, z + 0.12), Hot), "glow")); // (each head's exhaust stub)
        }

        // ---- The turbos at the free end, under the stacks: hot housings that glow, the compressor's cold side, the stacks with their bands and caps.
        foreach (var s in new[] { -1, 1 })
        {
            var cx = s * TurboX;
            p.Add(Work(L([cx - 0.5, CaseTop + 0.1, TurboZ0], [cx + 0.5, CaseTop + 1.1, TurboZ1 - 0.2], Hot, shape: Cyl("+z")), "glow"));
            p.Add(L([cx - 0.42, CaseTop + 0.18, TurboZ1 - 0.2], [cx + 0.42, CaseTop + 1.02, TurboZ1 + 0.24], Steel, shape: Cyl("+z")));
            p.Add(L([cx - 0.36, 3.0, TurboZ0 - 0.04], [cx + 0.36, Top - 0.12, TurboZ1 + 0.04], Lagging, shape: Cyl("+y")));
            foreach (var y in new[] { 3.8, 5.0, 6.2 })
                p.Add(L([cx - 0.4, y, TurboZ0 - 0.08], [cx + 0.4, y + 0.12, TurboZ1 + 0.08], MachineLook.Base, shape: Cyl("+y")));
            p.Add(L([cx - 0.42, Top - 0.12, TurboZ0 - 0.1], [cx + 0.42, Top - 0.004, TurboZ1 + 0.1], MachineLook.Base, shape: Cyl("+y"))); // (the cap ring)
            p.Add(Work(L([cx - 0.2, Top - 0.02, (TurboZ0 + TurboZ1) / 2 - 0.2], [cx + 0.2, Top + 0.02, (TurboZ0 + TurboZ1) / 2 + 0.2], MachineLook.Base), "smoke")); // (the smoke leaves here)
        }

        // ---- The radiator: grilles down both sides, two fans on top that turn, their shrouds, the header tank, coolant pipes to the engine.
        for (var k = 0; k < 6; k++)
        {
            var z = RadZ0 + 0.18 + k * 0.3;
            foreach (var s in new[] { -1, 1 })
                p.Add(L(s < 0 ? [-RadHalf - 0.04, 0.2, z] : [RadHalf - 0.004, 0.2, z], s < 0 ? [-RadHalf + 0.004, RadTop - 0.2, z + 0.06] : [RadHalf + 0.04, RadTop - 0.2, z + 0.06], MachineLook.Base));
        }
        foreach (var s in new[] { -1, 1 })
        {
            var cx = s * 1.12;
            const double cz = 6.42;
            p.Add(L([cx - 0.92, RadTop - 0.004, cz - 0.92], [cx + 0.92, RadTop + 0.06, cz + 0.92], MachineLook.Base, shape: Cyl("+y", 20))); // (the shroud)
            p.Add(Work(L([cx - 0.8, RadTop + 0.1, cz - 0.09], [cx + 0.8, RadTop + 0.16, cz + 0.09], Steel), "spin", "+y")); // (a fan's blades)
            p.Add(Work(L([cx - 0.09, RadTop + 0.105, cz - 0.8], [cx + 0.09, RadTop + 0.155, cz + 0.8], Steel), "spin", "+y"));
            p.Add(L([cx - 0.12, RadTop + 0.056, cz - 0.12], [cx + 0.12, RadTop + 0.1, cz + 0.12], MachineLook.Accent, shape: Cyl("+y"))); // (its hub)
            p.Add(L([s * 1.2 - 0.1, 0.4, EngZ1 - 0.004], [s * 1.2 + 0.1, 0.6, RadZ0 + 0.004], Steel)); // (a coolant pipe)
        }
        p.Add(L([-0.5, RadTop - 0.004, RadZ1 - 0.5], [0.5, RadTop + 0.4, RadZ1 - 0.1], Body, paintable: true)); // (the header tank)

        // ---- The control cabinet: its doors, three lamps that show it giving power, a gauge plate; the fuel filter's pipe stubs.
        p.Add(L([2.45 - 0.004, 0.2, -3.3], [2.48, 2.0, -2.72], BodyDark));
        p.Add(L([2.45 - 0.004, 0.2, -2.68], [2.48, 2.0, -2.1], BodyDark));
        foreach (var y in new[] { 1.55, 1.7, 1.85 })
            p.Add(Work(L([2.476, y - 0.05, -2.98], [2.52, y + 0.05, -2.88], Lamp), "glow"));
        p.Add(L([2.476, 1.15, -2.62], [2.5, 1.45, -2.2], Plate));
        p.Add(L([-EngHalf - 0.004, 1.05 - 0.004, 1.3], [-EngHalf + 0.004, 1.35, 1.7], Steel));

        // ---- Sockets: its feet (it stands on a floor or is welded down), and the two ports' points on their boxes' faces.
        p.Sock("bottom", [0, Floor, 0], "-y");
        p.Sock("-y+", [0, Floor, 4], "-y");
        p.Sock("-y-", [0, Floor, -4], "-y");
        p.Stats(60000, 30000, 24);
        p.Set(("collider", "boxes"),
            ("generator", PartKitMath.Kw(("rate", RateKw), ("spool", 8), ("burnRate", 0.6), ("rpm", Rpm), ("cylinders", Cylinders))),
            ("ports", Py.L(
                BigDriveParts.PowerPort("Power out", "out", [X, 1.1, -6.35], "+x"),
                BigDriveParts.PipePort("Fuel in", "in", [-X, 0.5, 1.5], "-x", "fuel"))));
        return p;
    }

    // A box on side s (-1 the -x bank, +1 the +x bank) from a and b out from the middle.
    private static double[] Lo(int s, double a, double b, double y0, double y1, double z0, double z1) => s < 0 ? [-b, y0, z0] : [a, y0, z0];

    private static double[] Hi(int s, double a, double b, double y0, double y1, double z0, double z1) => s < 0 ? [-a, y1, z1] : [b, y1, z1];

    public void Make(PartOutput o) => WriteParts(o, Out, [("", Make())]);
}
