using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The bulk belt's pieces (ore extraction kit, brief D, 2026-12-01; docs/sandbox/constructs/power-and-links.md "Bulk belts"):
/// Constructs/Parts/BulkBelt. Each is a loose part a player welds anywhere, and each is pressed at any size from an extrusion
/// (PressParts.Belt.cs): the Belt Idler Set on the Shaft die, the Belt Pulley and the Bulk Belt Drive on the Drive die, the Surge Hopper on the
/// Tank die and the Belt Sorter on the Housing die. The belt itself is a routed link (RouteType.Belt) that draws its own idlers, pulleys and
/// rubber along its run; these are the same pieces to build a belt's trestles, a hopper's stand or a vehicle's boom with.
/// <para>
/// The Surge Hopper is a bulk bin: a chute or a belt fills it at the top and its feeder meters it out at the bottom, so a shovel's bites
/// become a belt's steady stream. The Belt Sorter is a small bin with one way in and two out: its Match out takes only the material its
/// setting names and its Rest out everything else, so a belt carrying ore and spoil in runs is parted at its end. Their work boxes move
/// while they pass bulk (BulkBelts.Working): the feeder roll turns, the gate and the sorter's flap swing, the lamp lights.
/// </para>
/// </summary>
public sealed class BulkBeltParts : IPartGenerator
{
    public string Name => "bulk_belt_parts";

    private const string Out = "Constructs/Parts/BulkBelt";
    private const string Section = "Bulk belts";
    private const string Body = "#7a6236"; // (the extraction kit's body tone: dusty ochre, it takes paint)
    private const string Rubber = "#1d1d1f";
    private const string Lamp = "#3a3328"; // (a lamp unlit: "glow" lights it while the part works)

    private static PyDict Cyl(string front, int segments = 14) => Kw(("shape", "cylinder"), ("segments", segments), ("front", front));

    private static PyDict? L(double[] mn, double[] mx, string color, string? finish = null, bool paintable = false, PyDict? shape = null) =>
        MachineLook.D(mn, mx, color, finish, paintable, shape);

    private static PyDict Port(string name, string dir, double[] at, string face) =>
        Kw(("name", name), ("type", "chute"), ("dir", dir), ("at", Vec(at)), ("face", face));

    private static PyDict Kind(string kind, params (string Key, object? Value)[] more)
    {
        var d = Kw(("kind", kind));
        d.Update(more);
        return d;
    }

    // ---- Belt Idler Set: 1 x 0.5 x 0.5 m (4 x 2 x 2 cells), a troughed set of three rolls on a channel base -------------------------

    private static Part Idler()
    {
        var c = Small;
        var p = new Part("Belt Idler Set", c, Section, "Three rolls on a channel base, the outer two raised to trough a bulk belt. Pressed at any width on the Shaft die: a belt rides on a set every metre or two.", color: Body, group: "Storage and Logistics");
        double x0 = c.Lo(), x1 = c.Hi(4), y0 = c.Lo(), y1 = c.Hi(2), z0 = c.Lo(), z1 = c.Hi(2);
        double cx = (x0 + x1) / 2, cz = (z0 + z1) / 2;
        // The channel base (solid) and its two feet plates.
        p.Add(Box([x0, y0, cz - 0.09], [x1, y0 + 0.08, cz + 0.09]));
        foreach (var fx in new[] { x0 + 0.004, x1 - 0.124 })
            p.Add(L([fx, y0 - 0.002, z0 + 0.004], [fx + 0.12, y0 + 0.02, z1 - 0.004], MachineLook.Base));
        // The stands: an end bracket each side and two inner brackets carrying the centre roll's spindle.
        var rollY = y1 - 0.11;
        const double r = 0.065;
        foreach (var sx in new[] { x0 + 0.03, x1 - 0.06, cx - 0.2, cx + 0.17 })
            p.Add(L([sx, y0 + 0.08, cz - 0.05], [sx + 0.03, rollY + (Math.Abs(sx + 0.015 - cx) > 0.3 ? 0.06 : -0.03), cz + 0.05], Body, paintable: true));
        // The centre roll, and the wing rolls stepped up outwards (a troughed set's 30 degrees, in three short drums a side).
        p.Add(MachineLook.Work(L([cx - 0.165, rollY - r, cz - r], [cx + 0.165, rollY + r, cz + r], MachineLook.Steel, "steel", shape: Cyl("+x")), "spin", "+x"));
        foreach (var sg in new[] { -1, 1 })
            for (var k = 0; k < 3; k++)
            {
                double a = cx + sg * (0.2 + k * 0.095), b = a + sg * 0.09;
                var y = rollY + 0.03 + k * 0.05;
                p.Add(MachineLook.Work(L([Math.Min(a, b), y - r, cz - r], [Math.Max(a, b), y + r, cz + r], MachineLook.Steel, "steel", shape: Cyl("+x")), "spin", "+x"));
            }
        // Grease nipples on the end brackets, a yellow guard strip along the base's front.
        foreach (var sx in new[] { x0 + 0.032, x1 - 0.058 })
            p.Add(L([sx, rollY + 0.03, cz + 0.05], [sx + 0.026, rollY + 0.056, cz + 0.07], MachineLook.Accent));
        p.Add(L([x0 + 0.13, y0 + 0.02, cz + 0.09], [x1 - 0.13, y0 + 0.06, cz + 0.104], MachineLook.Accent, "hazard paint"));
        p.Add(Box([x0, y0, z0], [x1, y1, z1], hidden: true)); // (its collision: the whole block, so a socket on any face has a solid behind it)
        BlockSockets(p, 4, 2, 2, "xyz", skip: ["+y"]);
        p.Stats(38, 260, 4, 2.0);
        p.Set(("bulkBelt", Kind("idler")), ("collider", "boxes"));
        return p;
    }

    // ---- Belt Pulley: 1.25 x 0.75 x 0.75 m, a lagged drum on a shaft between two pillow blocks ----------------------------------------

    private static Part Pulley()
    {
        var c = Small;
        var p = new Part("Belt Pulley", c, Section, "A lagged drum on its shaft between two pillow blocks: a bulk belt's head or tail. Pressed at any width on the Drive die.", color: Body, group: "Storage and Logistics");
        double x0 = c.Lo(), x1 = c.Hi(5), y0 = c.Lo(), y1 = c.Hi(3), z0 = c.Lo(), z1 = c.Hi(3);
        double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2 + 0.04, cz = (z0 + z1) / 2;
        // The base frame (solid): two sole plates joined by a channel.
        p.Add(Box([x0, y0, z0 + 0.1], [x1, y0 + 0.1, z1 - 0.1]));
        // Pillow blocks, a housing a side, bolted down.
        foreach (var sx in new[] { x0 + 0.01, x1 - 0.15 })
        {
            p.Add(L([sx, y0 + 0.1, cz - 0.15], [sx + 0.14, cy + 0.08, cz + 0.15], Body, paintable: true));
            p.Add(L([sx - 0.006, cy - 0.05, cz - 0.05], [sx + 0.146, cy + 0.05, cz + 0.05], MachineLook.Steel, "steel", shape: Cyl("+x", 12)));
            foreach (var bz in new[] { cz - 0.13, cz + 0.11 })
                p.Add(L([sx + 0.05, y0 + 0.1, bz], [sx + 0.09, y0 + 0.13, bz + 0.02], MachineLook.Steel));
        }
        // The drum (turning with the belt): a steel shell with rubber lagging and two end discs, and the shaft through it.
        const double R = 0.3;
        p.Add(MachineLook.Work(L([x0 + 0.17, cy - R, cz - R], [x1 - 0.17, cy + R, cz + R], Rubber, "rubber", shape: Cyl("+x", 20)), "spin", "+x"));
        foreach (var sg in new[] { -1, 1 })
        {
            var ex = sg < 0 ? x0 + 0.155 : x1 - 0.185;
            p.Add(MachineLook.Work(L([ex, cy - R - 0.012, cz - R - 0.012], [ex + 0.03, cy + R + 0.012, cz + R + 0.012], MachineLook.Steel, "steel", shape: Cyl("+x", 20)), "spin", "+x"));
        }
        // Bolts on the end discs, turning with the drum.
        foreach (var sg in new[] { -1, 1 })
        {
            var ex = sg < 0 ? x0 + 0.14 : x1 - 0.155;
            foreach (var (by, bz) in new[] { (0.2, 0.0), (-0.2, 0.0), (0.0, 0.2), (0.0, -0.2) })
                p.Add(MachineLook.Work(L([ex, cy + by - 0.025, cz + bz - 0.025], [ex + 0.015, cy + by + 0.025, cz + bz + 0.025], MachineLook.Accent), "spin", "+x"));
        }
        // A scraper blade under the drum on the return side, yellow.
        p.Add(L([x0 + 0.2, cy - R - 0.08, cz + 0.12], [x1 - 0.2, cy - R - 0.05, cz + 0.2], MachineLook.Accent, "hazard paint"));
        p.Add(Box([x0, y0, z0], [x1, y1, z1], hidden: true)); // (its collision: the whole block, so a socket on any face has a solid behind it)
        BlockSockets(p, 5, 3, 3, "xyz", limit: new() { ["+y"] = (2, 2), ["-y"] = (3, 3) }, skip: ["+y"]);
        p.Stats(180, 700, 8, 3.0);
        p.Set(("bulkBelt", Kind("pulley")), ("collider", "boxes"));
        return p;
    }

    // ---- Belt Drive: 1 x 0.5 x 0.75 m, a motor and a shaft-mounted gearbox on a base --------------------------------------------------

    private static Part Drive()
    {
        var c = Small;
        var p = new Part("Bulk Belt Drive", c, Section, "An electric motor and a right-angle gearbox on one base: what turns a bulk belt's head pulley. Pressed at any size on the Drive die.", color: Body, group: "Storage and Logistics");
        double x0 = c.Lo(), x1 = c.Hi(4), y0 = c.Lo(), y1 = c.Hi(2), z0 = c.Lo(), z1 = c.Hi(3);
        double cz = (z0 + z1) / 2;
        p.Add(Box([x0, y0, z0], [x1, y0 + 0.08, z1])); // (the base plate)
        // The motor: a ribbed drum along x with its fan cowl at the back, and its terminal box on top.
        const double mr = 0.16;
        var my = y0 + 0.08 + mr + 0.02;
        p.Add(L([x0 + 0.04, my - mr, cz - mr], [x0 + 0.5, my + mr, cz + mr], Body, paintable: true, shape: Cyl("+x", 16)));
        for (var k = 0; k < 5; k++)
        {
            var rx = x0 + 0.08 + k * 0.08;
            p.Add(L([rx, my - mr - 0.012, cz - mr - 0.012], [rx + 0.016, my + mr + 0.012, cz + mr + 0.012], MachineLook.Base, shape: Cyl("+x", 16)));
        }
        p.Add(L([x0 + 0.004, my - mr + 0.01, cz - mr + 0.01], [x0 + 0.04, my + mr - 0.01, cz + mr - 0.01], MachineLook.Base, shape: Cyl("+x", 16)));
        p.Add(L([x0 + 0.2, my + mr - 0.01, cz - 0.07], [x0 + 0.34, my + mr + 0.08, cz + 0.07], MachineLook.Base));
        p.Add(MachineLook.Work(L([x0 + 0.24, my + mr + 0.08, cz - 0.02], [x0 + 0.3, my + mr + 0.1, cz + 0.02], Lamp), "glow"));
        // The coupling (turning, guarded in yellow mesh) and the gearbox, its output shaft out of the +z face.
        p.Add(MachineLook.Work(L([x0 + 0.5, my - 0.07, cz - 0.07], [x0 + 0.6, my + 0.07, cz + 0.07], MachineLook.Steel, "steel", shape: Cyl("+x", 12)), "spin", "+x"));
        p.Add(L([x0 + 0.49, my - 0.11, cz - 0.11], [x0 + 0.61, my + 0.11, cz - 0.09], MachineLook.Accent, "hazard paint"));
        p.Add(L([x0 + 0.61, y0 + 0.08, cz - 0.22], [x1 - 0.03, y1 - 0.02, cz + 0.2], Body, paintable: true));
        p.Add(L([x0 + 0.6, y1 - 0.05, cz - 0.24], [x1 - 0.01, y1 - 0.016, cz + 0.22], MachineLook.Base));
        p.Add(MachineLook.Work(L([x0 + 0.72, my - 0.06, cz + 0.2], [x0 + 0.84, my + 0.06, z1 - 0.01], MachineLook.Steel, "steel", shape: Cyl("+z", 12)), "spin", "+z"));
        // A plate with the rating and an orange arrow for the way it turns.
        p.Add(L([x0 + 0.65, y0 + 0.16, cz + 0.2], [x0 + 0.71, y0 + 0.26, cz + 0.214], MachineLook.In));
        p.Add(L([x1 - 0.12, y0 + 0.16, cz + 0.2], [x1 - 0.06, y0 + 0.26, cz + 0.214], MachineLook.Out));
        p.Add(Box([x0, y0, z0], [x1, y1, z1], hidden: true)); // (its collision: the whole block, so a socket on any face has a solid behind it)
        BlockSockets(p, 4, 2, 3, "xyz", skip: ["+y"]);
        p.Stats(160, 600, 6, 3.0);
        p.Set(("bulkBelt", Kind("drive")), ("collider", "boxes"));
        return p;
    }

    // ---- Surge Hopper: 2 x 2.5 x 2 m, a bulk bin on legs with a metered feeder at its foot --------------------------------------------

    private static Part Hopper()
    {
        var c = Small;
        var p = new Part("Surge Hopper", c, Section, "A bulk bin on legs: a chute or belt fills it at the top, and its feeder meters it out at the foot as a steady stream. Evens a shovel's bites into a belt. Pressed at any size on the Tank die.", role: "storage", color: Body, group: "Storage and Logistics");
        double x0 = c.Lo(), x1 = c.Hi(8), y0 = c.Lo(), y1 = c.Hi(10), z0 = c.Lo(), z1 = c.Hi(8);
        double cx = (x0 + x1) / 2, cz = (z0 + z1) / 2;
        var waist = y0 + 1.1; // (where the sloped bottom meets the straight sides)
        // The bin (solid): the straight box over the waist, and the sloped bottom stepped in to the throat.
        p.Add(Box([x0 + 0.05, waist, z0 + 0.05], [x1 - 0.05, y1 - 0.05, z1 - 0.05]));
        for (var k = 0; k < 4; k++)
        {
            var inset = 0.15 + k * 0.17;
            p.Add(Box([x0 + inset, waist - 0.15 * (k + 1), z0 + inset], [x1 - inset, waist - 0.15 * k, z1 - inset], Body));
        }
        // The rim: a dark flange round the top, a grizzly grid over the mouth (bars across, so a big lump doesn't fall in).
        p.Add(L([x0, y1 - 0.08, z0], [x1, y1 - 0.02, z0 + 0.06], MachineLook.Base));
        p.Add(L([x0, y1 - 0.08, z1 - 0.06], [x1, y1 - 0.02, z1], MachineLook.Base));
        p.Add(L([x0, y1 - 0.08, z0 + 0.06], [x0 + 0.06, y1 - 0.02, z1 - 0.06], MachineLook.Base));
        p.Add(L([x1 - 0.06, y1 - 0.08, z0 + 0.06], [x1, y1 - 0.02, z1 - 0.06], MachineLook.Base));
        for (var gx = x0 + 0.3; gx < x1 - 0.2; gx += 0.3)
            p.Add(L([gx, y1 - 0.045, z0 + 0.06], [gx + 0.04, y1 - 0.016, z1 - 0.06], MachineLook.Steel, "steel"));
        // Stiffening ribs on the sides, and the level marks (white to orange) on the front face.
        foreach (var rz in new[] { z0 + 0.6, z1 - 0.64 })
        {
            p.Add(L([x0 + 0.026, waist, rz], [x0 + 0.05, y1 - 0.08, rz + 0.04], MachineLook.Base));
            p.Add(L([x1 - 0.05, waist, rz], [x1 - 0.026, y1 - 0.08, rz + 0.04], MachineLook.Base));
        }
        for (var k = 0; k < 4; k++)
        {
            var my = waist + 0.2 + k * 0.28;
            p.Add(L([cx - 0.5, my, z1 - 0.05], [cx - 0.3, my + 0.05, z1 - 0.034], k == 3 ? MachineLook.Out : MachineLook.In));
        }
        // Four legs and their braces.
        foreach (var (lx, lz) in new[] { (x0 + 0.05, z0 + 0.05), (x1 - 0.2, z0 + 0.05), (x0 + 0.05, z1 - 0.2), (x1 - 0.2, z1 - 0.2) })
        {
            p.Add(Box([lx, y0, lz], [lx + 0.15, waist, lz + 0.15], MachineLook.Base));
            p.Add(L([lx - 0.03, y0, lz - 0.03], [lx + 0.18, y0 + 0.03, lz + 0.18], MachineLook.Steel));
        }
        p.Add(L([x0 + 0.08, y0 + 0.35, z0 + 0.06], [x1 - 0.08, y0 + 0.42, z0 + 0.14], MachineLook.Base));
        p.Add(L([x0 + 0.08, y0 + 0.35, z1 - 0.14], [x1 - 0.08, y0 + 0.42, z1 - 0.06], MachineLook.Base));
        // The throat and the feeder: a short trough out to the +z side over a turning feed roll, its gate swinging up while it feeds.
        var throatY = waist - 0.6;
        p.Add(L([cx - 0.3, throatY - 0.25, cz - 0.3], [cx + 0.3, throatY, cz + 0.3], Body, paintable: true));
        p.Add(L([cx - 0.3, throatY - 0.3, cz + 0.3], [cx + 0.3, throatY - 0.22, z1 - 0.15], MachineLook.Base)); // (the trough's floor)
        p.Add(L([cx - 0.34, throatY - 0.3, cz + 0.3], [cx - 0.3, throatY - 0.05, z1 - 0.15], MachineLook.Base));
        p.Add(L([cx + 0.3, throatY - 0.3, cz + 0.3], [cx + 0.34, throatY - 0.05, z1 - 0.15], MachineLook.Base));
        p.Add(MachineLook.Work(L([cx - 0.28, throatY - 0.22, cz + 0.35], [cx + 0.28, throatY - 0.1, cz + 0.47], MachineLook.Steel, "steel", shape: Cyl("+x", 12)), "spin", "+x"));
        var gate = L([cx - 0.29, throatY - 0.22, z1 - 0.2], [cx + 0.29, throatY + 0.02, z1 - 0.17], MachineLook.Accent, "hazard paint");
        if (gate != null)
        {
            gate["work"] = "hinge";
            gate["pivot"] = Vec(cx, throatY + 0.02, z1 - 0.185);
            gate["axis"] = "+z";
            gate["travel"] = 55;
            p.Add(gate);
        }
        // The feeder's gear motor on the side, and the lamp over it that lights while it feeds.
        p.Add(L([cx + 0.34, throatY - 0.3, cz + 0.2], [cx + 0.62, throatY - 0.05, cz + 0.5], Body, paintable: true));
        p.Add(MachineLook.Work(L([cx + 0.42, throatY - 0.05, cz + 0.3], [cx + 0.52, throatY - 0.01, cz + 0.4], Lamp), "glow"));
        // The ports: Chute in on the top's middle (under the grid), Chute out at the trough's lip.
        var outAt = new[] { cx, throatY - 0.2, z1 };
        p.Add(Box([x0, y0, z0], [x1, y1, z1], hidden: true)); // (its collision: the whole block, so a socket on any face has a solid behind it)
        BlockSockets(p, 8, 10, 8, "xz", limit: new() { ["+x"] = (2, 2), ["-x"] = (2, 2), ["+z"] = (2, 1), ["-z"] = (2, 2) });
        p.Sock("-y", [cx, y0, cz], "-y");
        p.Stats(620, 2400, 10, 4.0);
        p.Set(("ports", Py.L(Port("Chute in", "in", [cx, y1, cz], "+y"), Port("Chute out", "out", outAt, "+z"))),
            ("storage", Kw(("bulk", Kw(("material", "any"), ("capacity", 2400), ("chuteLoad", 160), ("gauge", true),
                ("min", Vec(x0 + 0.1, waist - 0.5, z0 + 0.1)), ("max", Vec(x1 - 0.1, y1 - 0.1, z1 - 0.1)))))),
            ("bulkBelt", Kind("hopper")), ("collider", "boxes"));
        return p;
    }

    // ---- Belt Sorter: 1.5 x 1.25 x 1.5 m, a junction box with a flap: one way in, Match out and Rest out --------------------------------

    private static Part Sorter(List<object?> materials)
    {
        var c = Small;
        var p = new Part("Belt Sorter", c, Section, "A belt junction that parts runs by material: what its setting names leaves by Match out, everything else by Rest out. Chain two for three ways. Pressed at any size on the Housing die.", role: "storage", color: Body, group: "Storage and Logistics");
        double x0 = c.Lo(), x1 = c.Hi(6), y0 = c.Lo(), y1 = c.Hi(5), z0 = c.Lo(), z1 = c.Hi(6);
        double cx = (x0 + x1) / 2, cz = (z0 + z1) / 2;
        // The box (solid) on its plinth, open at the top under a hood.
        p.Add(Box([x0 + 0.05, y0 + 0.15, z0 + 0.05], [x1 - 0.05, y1 - 0.3, z1 - 0.05]));
        p.Add(L([x0, y0, z0], [x1, y0 + 0.15, z1], MachineLook.Base));
        p.Add(L([x0 + 0.02, y1 - 0.3, z0 + 0.02], [x1 - 0.02, y1 - 0.26, z1 - 0.02], MachineLook.Base)); // (the rim)
        // The flap over the split: a steel vane on a pivot across z, swinging toward Rest out (+x) or Match out (+z) side as runs pass.
        var flap = L([cx - 0.03, y1 - 0.26, z0 + 0.25], [cx + 0.03, y1 - 0.02, z1 - 0.25], MachineLook.Steel, "steel");
        if (flap != null)
        {
            flap["work"] = "hinge";
            flap["pivot"] = Vec(cx, y1 - 0.26, cz);
            flap["axis"] = "+x";
            flap["travel"] = 30;
            p.Add(flap);
        }
        p.Add(L([cx - 0.06, y1 - 0.3, z0 + 0.2], [cx + 0.06, y1 - 0.2, z0 + 0.25], MachineLook.Base)); // (its pivot's bearing posts)
        p.Add(L([cx - 0.06, y1 - 0.3, z1 - 0.25], [cx + 0.06, y1 - 0.2, z1 - 0.2], MachineLook.Base));
        // The sensor arm over the way in (a hooded eye that reads each run), its lamp lighting while it passes bulk.
        p.Add(L([x0 + 0.1, y1 - 0.26, cz - 0.04], [x0 + 0.14, y1 - 0.02, cz + 0.04], MachineLook.Base));
        p.Add(L([x0 + 0.1, y1 - 0.06, cz - 0.04], [cx - 0.2, y1 - 0.02, cz + 0.04], MachineLook.Base));
        p.Add(L([cx - 0.3, y1 - 0.14, cz - 0.08], [cx - 0.18, y1 - 0.06, cz + 0.08], MachineLook.Accent));
        p.Add(MachineLook.Work(L([cx - 0.27, y1 - 0.16, cz - 0.04], [cx - 0.21, y1 - 0.14, cz + 0.04], Lamp), "glow"));
        // The two ways out marked: Match out an orange band, Rest out a white one; a striped corner where the flap swings.
        p.Add(L([cx - 0.3, y0 + 0.3, z1 - 0.05], [cx + 0.3, y0 + 0.36, z1 - 0.034], MachineLook.Out));
        p.Add(L([x1 - 0.05, y0 + 0.3, cz - 0.3], [x1 - 0.034, y0 + 0.36, cz + 0.3], MachineLook.In));
        p.Add(L([x1 - 0.2, y1 - 0.3, z1 - 0.2], [x1 - 0.03, y1 - 0.25, z1 - 0.03], MachineLook.Accent, "hazard paint"));
        var portY = y0 + 0.6;
        MachineLook.Port(p, [cx, portY, z1 - 0.05], 2, 1, 0.22, 0.1, false);
        MachineLook.Port(p, [x1 - 0.05, portY, cz], 0, 1, 0.22, 0.1, false);
        p.Add(Box([x0, y0, z0], [x1, y1, z1], hidden: true)); // (its collision: the whole block, so a socket on any face has a solid behind it)
        BlockSockets(p, 6, 5, 6, "xz", limit: new() { ["+x"] = (2, 1), ["+z"] = (2, 1) });
        p.Sock("-y", [cx, y0, cz], "-y");
        p.Stats(240, 900, 6, 3.0);
        p.Set(("ports", Py.L(Port("Chute in", "in", [cx, y1, cz], "+y"), Port("Match out", "out", [cx, portY, z1], "+z"), Port("Rest out", "out", [x1, portY, cz], "+x"))),
            ("storage", Kw(("bulk", Kw(("material", "any"), ("capacity", 400), ("chuteLoad", 40),
                ("min", Vec(x0 + 0.1, y0 + 0.2, z0 + 0.1)), ("max", Vec(x1 - 0.1, y1 - 0.32, z1 - 0.1)))))),
            ("bulkBelt", Kind("sorter", ("materials", materials))), ("collider", "boxes"));
        return p;
    }

    public void Make(PartOutput o)
    {
        // The sorter's choices are the bulk materials a bin holds (Recycling.json's list, in its order; the game reads them by name).
        var recycling = (PyDict)o.ReadJson("Constructs/Recycling.json")!;
        var all = (List<object?>)recycling["materials"]!;
        static bool Belted(object? m) => m is string s && s is not ("ammo" or "hydrogen" or "helium" or "oxidiser" or "water");
        // A sorter's setting is saved as an index into these choices, so they only ever grow at the end: the belted materials up to "ice"
        // (Recycling.json's last when ammo and hydrogen were added), then bulk ammo and hydrogen (2026-12-06, the Tangle Depot's sorters:
        // a Foundry's rounds to the sentries' Ammo Container, a Smelter's hydrogen to the genset's Gas Compressor), then any material
        // Recycling.json gains after "ice".
        var frozen = all.IndexOf("ice") + 1;
        var materials = all.Take(frozen).Where(Belted).ToList();
        materials.AddRange(all.Where(m => m is "ammo" or "hydrogen"));
        materials.AddRange(all.Skip(frozen).Where(Belted));
        WriteParts(o, Out, [("", Idler()), ("", Pulley()), ("", Drive()), ("", Hopper()), ("", Sorter(materials))]);
    }
}
