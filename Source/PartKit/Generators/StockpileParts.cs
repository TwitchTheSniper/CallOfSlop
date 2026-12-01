using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The stockpile's pieces (ore extraction kit, brief I, Sean 2026-12-01; design page "Hoppers, stockpiles, sorters"; docs/sandbox/constructs/
/// gathering-and-salvage.md "Stockpiles"): Constructs/Parts/Stockpile. Each is a loose part a player welds anywhere, pressed at any size from
/// an extrusion (PressParts.Stockpile.cs), and placeable in the Ship Designer as a catalogue part piece. No stacker generator: a stacker is a
/// sized Turret Ring, a Box Boom hinged on it and a bulk belt along the boom to a Stacker Head at its tip; a reclaimer is a bucket wheel on
/// the same.
///   Stockpile Pad   a kerbed slab that holds one material as a heap (ConstructStockpiles.cs): a 12 m pad 173 m3, 10,400 iron ore. Bulk dropped on
///                   it piles from its middle; a belt into its Chute in (on its +z kerb) fills it, a belt or chute from its Chute out (the
///                   reclaim feeder under its -z kerb) takes from it, and a turning bucket wheel in its heap reclaims. Its corner lamps light
///                   and their beacons turn while it changes. Pressed at any size on the Plate die.
///   Stacker Head    a boom tip's discharge: a hood over a head pulley and a nose chute with rubber curtains. What comes in by its Chute in
///                   drops from its nose onto the pad under it, else a bin, else the ground. While it drops, the pulley turns, the
///                   curtains sway, dust puffs off the nose and its lamp lights. Pressed at any size on the Housing die.
/// </summary>
public sealed class StockpileParts : IPartGenerator
{
    public string Name => "stockpile_parts";

    /// <summary>Every piece: pressed only, no Assembling rows (Assembling.PressedNow; rows are append-only).</summary>
    internal static readonly HashSet<string> Pieces = new(["Stockpile Pad", "Stacker Head"], StringComparer.Ordinal);

    private const string Out = "Constructs/Parts/Stockpile";
    private const string Section = "Stockpiles";
    private const string Group = "Storage and Logistics";
    private const string Body = "#7a6236"; // (the extraction kit's body tone: dusty ochre, it takes paint)
    private const string Concrete = "#8a8780";
    private const string Rubber = "#1d1d1f";
    private const string Lamp = "#3a3328"; // (a lamp unlit: "glow" lights it while the part works)

    private static PyDict Cyl(string front, int segments = 14) => Kw(("shape", "cylinder"), ("segments", segments), ("front", front));

    private static PyDict? L(double[] mn, double[] mx, string color, string? finish = null, bool paintable = false, PyDict? shape = null) =>
        MachineLook.D(mn, mx, color, finish, paintable, shape);

    private static PyDict Port(string name, string dir, double[] at, string face) =>
        Kw(("name", name), ("type", "chute"), ("dir", dir), ("at", Vec(at)), ("face", face));

    // ---- Stockpile Pad: 12 x 0.75 x 12 m, a concrete slab in a steel kerb ---------------------------------------------------------

    internal const double PadHalf = 6.0, SlabTop = 0.4, KerbTop = 0.75, KerbW = 0.3;

    private static Part Pad()
    {
        var c = Medium;
        var p = new Part("Stockpile Pad", c, Section, "A kerbed slab that holds one material as a heap: bulk dropped on it piles from its middle (a Stacker Head over it, a scoop, a chute, a belt into its Chute in). A belt or chute from its Chute out reclaims under its kerb, and a turning bucket wheel in its heap reclaims at its own rate. Holds its heap's volume. Pressed at any size on the Plate die.",
            role: "storage", color: Concrete, group: Group);
        const double h = PadHalf;
        // The slab (solid), poured in four bays: dark joints between them.
        p.Add(Box([-h, 0, -h], [h, SlabTop, h], Concrete));
        p.Add(L([-h + KerbW, SlabTop - 0.008, -0.03], [h - KerbW, SlabTop + 0.004, 0.03], MachineLook.Base));
        p.Add(L([-0.03, SlabTop - 0.008, -h + KerbW], [0.03, SlabTop + 0.004, -0.04], MachineLook.Base));
        p.Add(L([-0.03, SlabTop - 0.008, 0.04], [0.03, SlabTop + 0.004, h - KerbW], MachineLook.Base));
        // The kerb: a steel wall round the slab (solid, so a loader's bucket finds the edge), striped on its outer faces.
        p.Add(Box([-h, SlabTop, -h], [h, KerbTop, -h + KerbW], Body));
        p.Add(Box([-h, SlabTop, h - KerbW], [h, KerbTop, h], Body));
        p.Add(Box([-h, SlabTop, -h + KerbW], [-h + KerbW, KerbTop, h - KerbW], Body));
        p.Add(Box([h - KerbW, SlabTop, -h + KerbW], [h, KerbTop, h - KerbW], Body));
        for (var k = 0; k < 6; k++)
        {
            var a = -h + 0.6 + k * 2.0;
            foreach (var (z0, z1) in new[] { (-h - 0.014, -h - 0.002), (h + 0.002, h + 0.014) })
                p.Add(L([a, SlabTop + 0.06, z0], [a + 0.8, KerbTop - 0.06, z1], MachineLook.Accent, "hazard paint"));
            foreach (var (x0, x1) in new[] { (-h - 0.014, -h - 0.002), (h + 0.002, h + 0.014) })
                p.Add(L([x0, SlabTop + 0.06, a], [x1, KerbTop - 0.06, a + 0.8], MachineLook.Accent, "hazard paint"));
        }
        // A corner post each corner: a steel mast with a lamp that lights while the pile changes, a beacon vane turning in it.
        foreach (var (sx, sz) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
        {
            double x = sx * (h - KerbW / 2), z = sz * (h - KerbW / 2);
            p.Add(L([x - 0.08, KerbTop, z - 0.08], [x + 0.08, KerbTop + 2.0, z + 0.08], MachineLook.Steel, "steel"));
            p.Add(L([x - 0.14, KerbTop + 2.0, z - 0.14], [x + 0.14, KerbTop + 2.06, z + 0.14], MachineLook.Base));
            p.Add(MachineLook.Work(L([x - 0.11, KerbTop + 2.07, z - 0.11], [x + 0.11, KerbTop + 2.3, z + 0.11], Lamp, shape: Cyl("+y", 12)), "glow"));
            p.Add(MachineLook.Work(L([x - 0.1, KerbTop + 2.12, z - 0.015], [x + 0.1, KerbTop + 2.25, z + 0.015], MachineLook.Accent), "spin", "+y"));
            p.Add(L([x - 0.12, KerbTop + 2.31, z - 0.12], [x + 0.12, KerbTop + 2.35, z + 0.12], MachineLook.Base));
        }
        // Level stakes at two inner corners: a white pole banded orange each metre, to read the heap's height by.
        foreach (var (sx, sz) in new[] { (-1, 1), (1, -1) })
        {
            double x = sx * (h - KerbW - 0.25), z = sz * (h - KerbW - 0.25);
            p.Add(L([x - 0.04, SlabTop, z - 0.04], [x + 0.04, SlabTop + 4.0, z + 0.04], MachineLook.In));
            for (var m = 1; m <= 4; m++)
                p.Add(L([x - 0.052, SlabTop + m - 0.12, z - 0.052], [x + 0.052, SlabTop + m - 0.02, z + 0.052], MachineLook.Out));
        }
        // The reclaim feeder under the -z kerb: a housing out over the edge, its feed roll turning while the pile changes, and its gate.
        double fz0 = -h - 0.7, fz1 = -h + 0.02;
        p.Add(Box([-0.7, 0.05, fz0], [0.7, KerbTop + 0.1, fz1], Body)); // (solid: the chute's port is on its face)
        p.Add(L([-0.74, KerbTop + 0.1, fz0 - 0.02], [0.74, KerbTop + 0.16, fz1], MachineLook.Base));
        p.Add(MachineLook.Work(L([-0.55, 0.32, fz0 - 0.1], [0.55, 0.52, fz0 + 0.1], MachineLook.Steel, "steel", shape: Cyl("+x", 12)), "spin", "+x"));
        p.Add(L([0.7, 0.2, fz0 + 0.1], [0.98, 0.5, fz0 + 0.5], Body, paintable: true)); // (its gear motor)
        foreach (var m in MachineLook.Mouth([0, 0.22, fz0], 2, -1, 0.15, 0.2, input: false))
            p.Add(m);
        // The way in on the +z kerb's top: a mouth a belt's head pours over.
        foreach (var m in MachineLook.Mouth([0, KerbTop, h - 0.15], 1, 1, 0.1, 0.03, input: true))
            p.Add(m);
        p.Add(Box([-h, 0, -h], [h, KerbTop, h], hidden: true)); // (its collision: the slab and kerb as one, so a socket on any face has a solid behind it)
        foreach (var (x, z, n) in new[] { (0.0, 0.0, "0"), (-4.0, -4.0, "1"), (4.0, -4.0, "2"), (-4.0, 4.0, "3"), (4.0, 4.0, "4") })
            p.Sock("-y." + n, [x, 0, z], "-y");
        foreach (var (a, n) in new[] { (-3.0, "0"), (3.0, "1") })
        {
            p.Sock("-x." + n, [-h, KerbTop / 2, a], "-x");
            p.Sock("+x." + n, [h, KerbTop / 2, a], "+x");
            p.Sock("+z." + n, [a, KerbTop / 2, h], "+z");
            p.Sock("-z." + n, [a, KerbTop / 2, -h], "-z");
        }
        p.Stats(14000, 30000, 12, 10.0);
        p.Set(("ports", Py.L(Port("Chute in", "in", [0, KerbTop, h - 0.15], "+y"), Port("Chute out", "out", [0, 0.22, fz0], "-z"))),
            ("storage", Kw(("bulk", Kw(("material", "any"), ("capacity", 60000), ("chuteLoad", 160),
                ("min", Vec(-h + KerbW, SlabTop, -h + KerbW)), ("max", Vec(h - KerbW, KerbTop - 0.05, h - KerbW)))))),
            ("stockpile", Kw(("kind", "pad"), ("slope", 35))), ("collider", "boxes"));
        return p;
    }

    // ---- Stacker Head: 1.5 x 1.5 x 2 m, a hood over a head pulley with a nose chute at +z ---------------------------------------------

    private static Part Head()
    {
        var c = Small;
        var p = new Part("Stacker Head", c, Section, "A stacker boom's tip: a belt or chute brings bulk into its Chute in (-z) and it drops it from its nose (+z) onto whatever is under it, a Stockpile Pad first, else a bin, else the ground as a heap. Over a full pad it waits. Pressed at any size on the Housing die.",
            role: "storage", color: Body, group: Group);
        double x0 = c.Lo(), x1 = c.Hi(6), y0 = c.Lo(), y1 = c.Hi(6), z0 = c.Lo(), z1 = c.Hi(8);
        double cx = (x0 + x1) / 2;
        // The base frame (solid) the boom's tip welds to, and the hood over the pulley.
        p.Add(Box([x0, y0, z0], [x1, y0 + 0.2, z1 - 0.6]));
        p.Add(Box([x0 + 0.05, y0 + 0.2, z0 + 0.2], [x1 - 0.05, y1 - 0.05, z1 - 0.8], Body));
        p.Add(L([x0 + 0.02, y1 - 0.08, z0 + 0.18], [x1 - 0.02, y1 - 0.02, z1 - 0.78], MachineLook.Base)); // (the hood's roof flange)
        // The head pulley through the hood's sides: its shaft ends and pillow blocks outside, turning while it drops.
        var py = y0 + 0.75;
        var pz = z1 - 1.1;
        p.Add(MachineLook.Work(L([x0 - 0.002, py - 0.08, pz - 0.08], [x1 + 0.002, py + 0.08, pz + 0.08], MachineLook.Steel, "steel", shape: Cyl("+x", 12)), "spin", "+x"));
        foreach (var sx in new[] { x0 - 0.1, x1 - 0.02 })
            p.Add(L([sx, py - 0.16, pz - 0.18], [sx + 0.12, py + 0.12, pz + 0.18], MachineLook.Base));
        foreach (var sg in new[] { -1, 1 })
        {
            var ex = sg < 0 ? x0 - 0.115 : x1 + 0.1;
            foreach (var (by, bz) in new[] { (0.05, 0.0), (-0.05, 0.0), (0.0, 0.05), (0.0, -0.05) })
                p.Add(MachineLook.Work(L([ex, py + by - 0.018, pz + bz - 0.018], [ex + 0.014, py + by + 0.018, pz + bz + 0.018], MachineLook.Accent), "spin", "+x"));
        }
        // The nose chute: a steel box sloping down out of the hood's front, its mouth over the pile, a hazard band round it.
        p.Add(L([x0 + 0.2, y0 + 0.1, z1 - 0.8], [x1 - 0.2, y0 + 1.1, z1 - 0.04], MachineLook.Base));
        p.Add(L([x0 + 0.18, y0 + 0.9, z1 - 0.82], [x1 - 0.18, y0 + 0.98, z1 - 0.02], MachineLook.Accent, "hazard paint"));
        // Rubber dust curtains hung at the mouth, swaying while it drops.
        for (var k = 0; k < 4; k++)
        {
            var a = x0 + 0.26 + k * 0.25;
            var flap = L([a, y0 - 0.3, z1 - 0.12], [a + 0.22, y0 + 0.1, z1 - 0.1], Rubber, "rubber");
            if (flap != null)
            {
                flap["work"] = "hinge";
                flap["pivot"] = Vec(a + 0.11, y0 + 0.1, z1 - 0.11);
                flap["axis"] = "+z";
                flap["travel"] = 14;
                p.Add(flap);
            }
        }
        // The dust off the nose, and the lamp on the hood that lights while it drops.
        p.Add(MachineLook.Work(L([cx - 0.15, y0 - 0.5, z1 - 0.45], [cx + 0.15, y0 - 0.32, z1 - 0.25], Concrete), "smoke"));
        p.Add(MachineLook.Work(L([cx - 0.06, y1 - 0.02, z0 + 0.4], [cx + 0.06, y1 + 0.1, z0 + 0.52], Lamp, shape: Cyl("+y", 10)), "glow"));
        // The way in: a mouth on the back face where the boom's belt ends.
        var inAt = new[] { cx, y0 + 0.6, z0 };
        foreach (var m in MachineLook.Mouth(inAt, 2, -1, 0.18, 0.15, input: true))
            p.Add(m);
        p.Add(Box([x0, y0, z0], [x1, y1, z1], hidden: true)); // (its collision: the whole block, so a socket on any face has a solid behind it)
        BlockSockets(p, 6, 6, 8, "xyz", skip: ["+z", "-z"]);
        p.Stats(520, 1800, 8, 4.0);
        p.Set(("ports", Py.L(Port("Chute in", "in", inAt, "-z"))),
            ("storage", Kw(("bulk", Kw(("material", "any"), ("capacity", 400), ("chuteLoad", 160),
                ("min", Vec(x0 + 0.15, y0 + 0.25, z0 + 0.25)), ("max", Vec(x1 - 0.15, y0 + 0.65, z1 - 0.9)))))),
            ("stockpile", Kw(("kind", "head"), ("pour", Vec(cx, y0 - 0.35, z1 - 0.35)))), ("collider", "boxes"));
        return p;
    }

    public void Make(PartOutput o) => WriteParts(o, Out, [("", Pad()), ("", Head())]);
}
