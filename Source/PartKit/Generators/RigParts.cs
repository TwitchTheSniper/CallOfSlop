using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The ore extraction kit's dragline, shovel and grab pieces (brief G, Sean 2026-12-01; design page "Big scoops: dragline, shovel and
/// grab"): Constructs/Parts/Rigs. Each is the one catalogue size of a press pattern on a die there was (PressParts.Rigs.cs), which presses
/// it at any size; each is a loose part and goes on a design as a Catalogue part piece. Their working is ConstructRigs.cs:
///   Lattice Boom   a boom's section: four chords, battens and lacing, end plates. Structure (Beam die).
///   Dipper Stick   a shovel's stick: a box beam with a crowd rack along its top and pin bosses. Structure (Beam die); a piston crowds it.
///   Hoist Drum     a winch: a rope drum turning in its frame, its motor beside it; its rope leaves by its +z face over the Sheave or
///                  Fairlead it faces. Pull goes as its across squared, its rope as its blank's length (Cable die).
///   Wire Rope      a fixed pendant on a reel: a hook on a rope that leaves by its -y face (Cable die; its length is the rope's).
///   Fairlead       a swivelling guide on a base: its frame swings to face the rope (Bracket die).
///   Sheave         a grooved wheel in side plates: a rope runs over its top and it turns with it (Ring die).
///   Grab Head      a grab's head block: an eye on top, two hinge sockets under it for the Clamshell Halves' motor hinges (Actuator die).
///   Tub            a dragline's round base it sits on (Plate die).
///   Walking Shoe   a dragline's foot: a pad on a leg under a cam housing; it steps the body along (Plate die).
/// Frames: x across, y up, z along (a drum's and a sheave's axle along x). Masses are their catalogue blanks' (so a pressed piece next to
/// one weighs about what it does), at the share of the blank a piece of its kind keeps.
/// </summary>
public sealed class RigParts : IPartGenerator
{
    public string Name => "rig_parts";

    private const string Out = "Constructs/Parts/Rigs";
    private const string Steel = "#7c838c", Dark = "#30343a", Paint = "#d9a23d", Rope = "#3a3632", Bronze = "#b8864a", Pin = "#8a8f98";

    /// <summary>The pieces in the order their patterns are added (PressParts.Rigs.cs) and their Assembling rows go.</summary>
    internal static readonly string[] Names = ["Lattice Boom", "Dipper Stick", "Hoist Drum", "Wire Rope", "Fairlead", "Sheave", "Grab Head", "Tub", "Walking Shoe"];

    public void Make(PartOutput o) =>
        WriteParts(o, Out, [("", LatticeBoom()), ("", DipperStick()), ("", HoistDrum()), ("", WireRope()), ("", Fairlead()), ("", Sheave()), ("", GrabHead()), ("", Tub()), ("", WalkingShoe())]);

    private static Part New(string name, string desc, string role = "frame", string tool = "welder") =>
        new(name, Small, "Rigs", desc, role: role, tool: tool, material: "steel", color: Steel, group: "Gathering");

    /// <summary>The mass of a catalogue blank (kg) times the share a piece keeps of it.</summary>
    private static double BlankKg(string blank, double share) =>
        CallOfSlop.Pressed.VolumeMass(CallOfSlop.Pressed.ParseBlank(blank) ?? throw new InvalidOperationException($"rig_parts: {blank} isn't a blank")).Mass * share;

    private static PyDict Cyl(string front, int segments = 16) => Kw(("shape", "cylinder"), ("segments", segments), ("front", front));

    /// <summary>A bar sheared along z: its back (z1) end at (a0..a1 across, b0..b1 up) and its front (z0) end moved by <paramref name="dy"/> up and <paramref name="dx"/> across.</summary>
    private static PyDict? Lace(double x0, double x1, double y0, double y1, double z0, double z1, double dx, double dy, string colour)
    {
        var tx = x1 - x0;
        var ty = y1 - y0;
        return Box([x0, y0, z0], [x1, y1, z1], colour, detail: true, shape: Kw(("shape", "wedge"), ("taper", Py.L(1, 1)), ("shift", Py.L(Py.Round(dx / tx, 4), Py.Round(dy / ty, 4)))));
    }

    /// <summary>The Lattice Boom: 0.5 m square, 4 m long.</summary>
    private static Part LatticeBoom()
    {
        var p = New("Lattice Boom", "A lattice boom's section: four chords laced together, light for its length. Bolt sections end to end for a dragline's or a crane's boom, a Sheave at its point.");
        double lo = Small.Lo(), hi = Small.Hi(2), z0 = Small.Lo(), z1 = Small.Hi(16), c = 0.075, t = 0.035;
        // The chords at the corners, solid, stopping short of the end plates.
        foreach (var x in new[] { lo + 0.01, hi - 0.01 - c })
            foreach (var y in new[] { lo + 0.01, hi - 0.01 - c })
                p.Add(Box([x, y, z0 + 0.04], [x + c, y + c, z1 - 0.04]));
        // End plates with a bolt flange.
        p.Add(Box([lo, lo, z0], [hi, hi, z0 + 0.04], Dark));
        p.Add(Box([lo, lo, z1 - 0.04], [hi, hi, z1], Dark));
        // Battens every metre and lacing between them on each face.
        var bays = 4;
        var bay = (z1 - z0 - 0.08) / bays;
        for (var k = 0; k <= bays; k++)
        {
            var z = z0 + 0.04 + k * bay;
            if (k > 0 && k < bays)
            {
                p.Add(Box([lo + 0.02, lo + 0.015, z - t / 2], [hi - 0.02, lo + 0.015 + t, z + t / 2], Steel, detail: true)); // bottom
                p.Add(Box([lo + 0.02, hi - 0.015 - t, z - t / 2], [hi - 0.02, hi - 0.015, z + t / 2], Steel, detail: true)); // top
                p.Add(Box([lo + 0.015, lo + 0.02, z - t / 2], [lo + 0.015 + t, hi - 0.02, z + t / 2], Steel, detail: true)); // -x
                p.Add(Box([hi - 0.015 - t, lo + 0.02, z - t / 2], [hi - 0.015, hi - 0.02, z + t / 2], Steel, detail: true)); // +x
            }
            if (k == bays)
                break;
            var za = z + t / 2 + 0.005;
            var zb = z + bay - t / 2 - 0.005;
            var span = hi - lo - 2 * (0.01 + c) - 0.01;
            var sgn = k % 2 == 0 ? 1 : -1;
            // Side faces: a bar rising (or falling) across the bay, sheared in y.
            var yb = sgn > 0 ? hi - 0.01 - c - t - 0.004 : lo + 0.01 + c + 0.004;
            p.Add(Lace(lo + 0.012, lo + 0.012 + t, yb, yb + t, za, zb, 0, -sgn * span + sgn * t, Steel));
            p.Add(Lace(hi - 0.012 - t, hi - 0.012, yb, yb + t, za, zb, 0, -sgn * span + sgn * t, Steel));
            // Top and bottom: sheared in x.
            var xb = sgn > 0 ? hi - 0.01 - c - t - 0.004 : lo + 0.01 + c + 0.004;
            p.Add(Lace(xb, xb + t, lo + 0.012, lo + 0.012 + t, za, zb, -sgn * span + sgn * t, 0, Steel));
            p.Add(Lace(xb, xb + t, hi - 0.012 - t, hi - 0.012, za, zb, -sgn * span + sgn * t, 0, Steel));
        }
        var m = (lo + hi) / 2;
        p.Sock("-z", [m, m, z0], "-z");
        p.Sock("+z", [m, m, z1], "+z");
        for (var k = 0; k < 4; k++)
        {
            var z = 0.25 + k; // (a cell's middle on each face, a metre apart)
            p.Sock($"top{k}", [m, hi, z], "+y");
            p.Sock($"under{k}", [m, lo, z], "-y");
            p.Sock($"left{k}", [lo, m, z], "-x");
            p.Sock($"right{k}", [hi, m, z], "+x");
        }
        p.Set(("collider", "boxes"));
        p.Stats(BlankKg("hollow 50x50x400 steel", 0.35), 900, 20);
        return p;
    }

    /// <summary>The Dipper Stick: a 0.5 m box beam 3 m long, a crowd rack along its top, a pin boss at each end.</summary>
    private static Part DipperStick()
    {
        var p = New("Dipper Stick", "A shovel's stick: a box beam with a crowd rack along its top. Pin a Dipper on its end, hang it off the boom on a hinge, and crowd it in and out with a piston.");
        double lo = Small.Lo(), hi = Small.Hi(2), z0 = Small.Lo(), z1 = Small.Hi(12), m = (lo + hi) / 2;
        p.Add(Box([lo + 0.02, lo, z0 + 0.12], [hi - 0.02, hi - 0.06, z1 - 0.12])); // the box
        p.Add(Box([lo, lo + 0.04, z0], [hi, hi - 0.1, z0 + 0.12], Dark)); // the heel
        p.Add(Box([lo, lo + 0.04, z1 - 0.12], [hi, hi - 0.1, z1], Dark)); // the point
        p.Add(Box([lo + 0.06, hi - 0.06, z0 + 0.3], [hi - 0.06, hi - 0.035, z1 - 0.3], Pin, detail: true)); // the rack's bed
        for (var z = z0 + 0.35; z < z1 - 0.35; z += 0.12)
            p.Add(Box([lo + 0.08, hi - 0.035, z], [hi - 0.08, hi, z + 0.05], Dark, detail: true)); // its teeth
        p.Add(Box([lo + 0.08, hi - 0.06, z0 + 0.3], [hi - 0.08, hi, z1 - 0.3], hidden: true)); // the rack's solid: what stands on its top
        foreach (var z in new[] { z0 + 0.06, z1 - 0.06 })
            p.Add(Box([lo - 0.002, m - 0.12, z - 0.055], [hi + 0.002, m - 0.01, z + 0.055], Pin, detail: true, shape: Cyl("+x"))); // the pin bosses
        p.Add(Box([lo + 0.015, lo + 0.1, z0 + 0.3], [lo + 0.02, hi - 0.15, z1 - 0.3], Paint, detail: true)); // a painted side band
        p.Add(Box([hi - 0.02, lo + 0.1, z0 + 0.3], [hi - 0.015, hi - 0.15, z1 - 0.3], Paint, detail: true));
        p.Sock("-z", [m, m, z0], "-z");
        p.Sock("+z", [m, m, z1], "+z");
        p.Sock("top", [m, hi, 1.5], "+y");
        p.Sock("under", [m, lo, 0.5], "-y");
        p.Sock("left", [lo, m, 1.5], "-x");
        p.Sock("right", [hi, m, 1.5], "+x");
        p.Sock("leftTip", [lo, m, z1 - 0.375], "-x");
        p.Sock("rightTip", [hi, m, z1 - 0.375], "+x");
        p.Set(("collider", "boxes"));
        p.Stats(BlankKg("hollow 50x50x300 steel", 0.6), 1100, 24);
        return p;
    }

    /// <summary>The Hoist Drum: a 1 m drum in its frame, motor and brake beside it; rope out over its +z face.</summary>
    private static Part HoistDrum()
    {
        var p = New("Hoist Drum", "A dragline's or a shovel's hoist: a rope drum and its motor. Its rope leaves by its front face over the nearest Sheave or Fairlead within 60 degrees of it, and hooks the nearest eye. Wire 1 to reel in, -1 to pay out. Pull goes as its across squared. Needs power.",
            role: "hitch", tool: "wrench");
        double x0 = Small.Lo(), x1 = Small.Hi(4), y0 = Small.Lo(), y1 = Small.Hi(3), z0 = Small.Lo(), z1 = Small.Hi(3);
        double cy = 0.3, cz = 0.25, r = 0.2, cheek = 0.05;
        p.Add(Box([x0, y0, z0], [x1, y0 + 0.06, z1], Dark)); // the base
        p.Add(Box([x0, y0 + 0.06, z0 + 0.05], [x0 + cheek, y1 - 0.1, z1 - 0.05])); // the cheeks
        p.Add(Box([x1 - cheek, y0 + 0.06, z0 + 0.05], [x1, y1 - 0.1, z1 - 0.05]));
        p.Add(Box([x0 + cheek + 0.01, cy - r, cz - r], [x1 - cheek - 0.2, cy + r, cz + r], hidden: true)); // the drum's solid
        // The drum: barrel, rope wound on it, flanges; all turn with the rope (rig axle +x).
        double dx0 = x0 + cheek + 0.012, dx1 = x1 - cheek - 0.21;
        p.Add(Spin(Box([dx0 + 0.05, cy - r, cz - r], [dx1 - 0.05, cy + r, cz + r], Steel, detail: true, shape: Cyl("+x", 20))));
        p.Add(Spin(Box([dx0 + 0.06, cy - r - 0.03, cz - r - 0.03], [dx1 - 0.06, cy + r + 0.03, cz + r + 0.03], Rope, detail: true, shape: Cyl("+x", 20)))); // the wound rope
        foreach (var x in new[] { dx0, dx1 - 0.05 })
            p.Add(Spin(Box([x, cy - r - 0.08, cz - r - 0.08], [x + 0.05, cy + r + 0.08, cz + r + 0.08], Dark, detail: true, shape: Cyl("+x", 20))));
        p.Add(Spin(Box([dx0 + 0.15, cy + r + 0.03, cz - 0.03], [dx0 + 0.2, cy + r + 0.07, cz + 0.03], Paint, detail: true))); // a paint mark on the rope's end: shows it turning
        // The motor and its brake on the +x side, inside the cheek.
        p.Add(Box([dx1 + 0.012, y0 + 0.07, z0 + 0.1], [x1 - cheek - 0.005, y0 + 0.38, z1 - 0.12], Paint)); // motor
        p.Add(Box([dx1 + 0.03, y0 + 0.38, z0 + 0.15], [x1 - cheek - 0.02, y0 + 0.43, z1 - 0.17], Dark, detail: true)); // its fins' cap
        p.Add(Box([dx1 + 0.012, cy - 0.06, cz - 0.06], [x1 - cheek - 0.005, cy + 0.06, cz + 0.06], Pin, detail: true, shape: Cyl("+x"))); // the shaft into the drum
        p.Add(Box([x0 + cheek + 0.015, y1 - 0.1, z0 + 0.1], [x1 - cheek - 0.015, y1 - 0.06, z0 + 0.16], Dark, detail: true)); // a guard bar over the back
        var hm = (x0 + x1) / 2;
        p.Sock("-y", [hm, y0, cz], "-y");
        p.Sock("-x", [x0, cy, cz], "-x");
        p.Sock("+x", [x1, cy, cz], "+x");
        p.Sock("-z", [hm, cy, z0], "-z");
        p.Set(("hitch", Kw(("kind", "hook"), ("at", Vec((dx0 + dx1) / 2, cy + r, cz + r * 0.7)), ("chain", 32), ("winch", Kw(("min", 1), ("speed", 1.5), ("rating", 60000))))),
            ("power", 3000), ("rig", Kw(("kind", "drum"), ("out", "+z"), ("radius", r + 0.03), ("axle", "+x"))), ("collider", "boxes"));
        p.Stats(BlankKg("round 100x100x200 steel", 0.12), 700, 20);
        return p;
    }

    /// <summary>The Wire Rope: a reel of rope in a frame, its end hanging out of the -y face on a socket and hook.</summary>
    private static Part WireRope()
    {
        var p = New("Wire Rope", "A wire rope pendant on its reel: its hook hangs out of its bottom on its whole length and takes the nearest eye. Hang a grab or a bucket off a crane or a boom. It runs over the Sheave or Fairlead its bottom faces. Its length is its rope's.",
            role: "hitch", tool: "wrench");
        double lo = Small.Lo(), hi = Small.Hi(2), m = (lo + hi) / 2;
        p.Add(Box([lo, hi - 0.05, lo], [hi, hi, hi], Dark)); // the top plate
        p.Add(Box([lo + 0.01, lo + 0.06, lo + 0.01], [lo + 0.05, hi - 0.05, hi - 0.01])); // the reel's cheeks
        p.Add(Box([hi - 0.05, lo + 0.06, lo + 0.01], [hi - 0.01, hi - 0.05, hi - 0.01]));
        p.Add(Box([lo + 0.06, m - 0.1, m - 0.1], [hi - 0.06, m + 0.1, m + 0.1], Rope, detail: true, shape: Cyl("+x", 20))); // the coil
        p.Add(Box([lo + 0.07, m - 0.16, m - 0.16], [lo + 0.1, m + 0.16, m + 0.16], Steel, detail: true, shape: Cyl("+x", 20))); // its flanges
        p.Add(Box([hi - 0.1, m - 0.16, m - 0.16], [hi - 0.07, m + 0.16, m + 0.16], Steel, detail: true, shape: Cyl("+x", 20)));
        p.Add(Box([m - 0.04, lo, m - 0.04], [m + 0.04, lo + 0.08, m + 0.04], Pin, detail: true, shape: Cyl("+y", 12))); // the socket the rope leaves by
        p.Add(Box([lo + 0.01, lo, lo + 0.01], [hi - 0.01, lo + 0.06, hi - 0.01], hidden: true)); // its base's solid
        p.Sock("+y", [m, hi, m], "+y");
        p.Sock("-x", [lo, m, m], "-x");
        p.Sock("+x", [hi, m, m], "+x");
        p.Set(("hitch", Kw(("kind", "hook"), ("at", Vec(m, lo, m)), ("chain", 12))), ("rig", Kw(("kind", "rope"), ("out", "-y"), ("radius", 0.1), ("axle", "+x"))), ("collider", "boxes"));
        p.Stats(BlankKg("round 50x50x1200 steel", 0.05), 300, 20);
        return p;
    }

    /// <summary>The Fairlead: a base and a swivelling frame of four rollers the rope runs through.</summary>
    private static Part Fairlead()
    {
        var p = New("Fairlead", "A rope's guide: a frame of rollers on a swivel. A Hoist Drum's or a Wire Rope's rope runs through the one it faces and hangs from it; the frame swings to face the rope (a dragline's drag rope, at the front of its house).");
        double x0 = Small.Lo(), x1 = Small.Hi(3), y0 = Small.Lo(), y1 = Small.Hi(2), z0 = Small.Lo(), z1 = Small.Hi(2);
        double mx = (x0 + x1) / 2, mz = (z0 + z1) / 2, ry = 0.22;
        p.Add(Box([x0, y0, z0], [x1, y0 + 0.07, z1], Dark)); // the base
        p.Add(Box([mx - 0.12, y0 + 0.07, mz - 0.12], [mx + 0.12, y0 + 0.12, mz + 0.12], Pin, detail: true, shape: Cyl("+y", 20))); // the swivel ring
        p.Add(Box([mx - 0.25, y0 + 0.12, mz - 0.1], [mx + 0.25, y1 - 0.02, mz + 0.1], hidden: true)); // the frame's solid
        // The swivelling frame: two posts, a top and bottom bar, two upright and two flat rollers; all swing about its up (work spin +y).
        void Swing(PyDict? b) => p.Add(Spin(b, "+y"));
        Swing(Box([mx - 0.3, y0 + 0.125, mz - 0.09], [mx - 0.24, y1 - 0.01, mz + 0.09], Paint, detail: true));
        Swing(Box([mx + 0.24, y0 + 0.125, mz - 0.09], [mx + 0.3, y1 - 0.01, mz + 0.09], Paint, detail: true));
        Swing(Box([mx - 0.24, y0 + 0.125, mz - 0.08], [mx + 0.24, y0 + 0.165, mz + 0.08], Paint, detail: true));
        Swing(Box([mx - 0.24, y1 - 0.05, mz - 0.08], [mx + 0.24, y1 - 0.01, mz + 0.08], Paint, detail: true));
        foreach (var x in new[] { mx - 0.2, mx + 0.13 })
            Swing(Box([x, y0 + 0.17, mz - 0.035], [x + 0.07, y1 - 0.055, mz + 0.035], Steel, detail: true, shape: Cyl("+y", 12))); // upright rollers
        foreach (var y in new[] { ry - 0.11, ry + 0.06 })
            Swing(Box([mx - 0.235, y, mz - 0.035], [mx + 0.235, y + 0.05, mz + 0.035], Steel, detail: true, shape: Cyl("+x", 12))); // flat rollers
        p.Sock("-y", [mx, y0, mz], "-y");
        p.Sock("-z", [mx, y0 + 0.125, z0], "-z");
        p.Sock("-x", [x0, y0 + 0.125, mz], "-x");
        p.Sock("+x", [x1, y0 + 0.125, mz], "+x");
        p.Set(("rig", Kw(("kind", "lead"), ("at", Vec(mx, ry + 0.035, mz)), ("radius", 0.035), ("axle", "+x"))), ("collider", "boxes"));
        p.Stats(BlankKg("solid 75x75x50 steel", 0.07), 400, 24);
        return p;
    }

    /// <summary>The Sheave: a 0.75 m grooved wheel between side plates, its rope over the top.</summary>
    private static Part Sheave()
    {
        var p = New("Sheave", "A grooved rope wheel between side plates, for a boom's point. A Hoist Drum's or a Wire Rope's rope runs over the one it faces and hangs from its top; the wheel turns with the rope.");
        double x0 = Small.Lo(), x1 = Small.Hi(1), y0 = Small.Lo(), y1 = Small.Hi(3), z0 = Small.Lo(), z1 = Small.Hi(3);
        double cy = 0.3, cz = (z0 + z1) / 2, r = 0.3, mx = (x0 + x1) / 2;
        p.Add(Box([x0, y0, z0], [x1, y0 + 0.05, z1], Dark)); // the base
        p.Add(Box([x0, y0 + 0.05, z0 + 0.1], [x0 + 0.03, y1 - 0.02, z1 - 0.1])); // side plates
        p.Add(Box([x1 - 0.03, y0 + 0.05, z0 + 0.1], [x1, y1 - 0.02, z1 - 0.1]));
        p.Add(Box([x0 + 0.035, cy - r, cz - r], [x1 - 0.035, cy + r, cz + r], hidden: true)); // the wheel's solid
        p.Add(Spin(Box([x0 + 0.04, cy - r, cz - r], [x1 - 0.04, cy + r, cz + r], Bronze, detail: true, shape: Cyl("+x", 24)))); // the wheel
        p.Add(Spin(Box([mx - 0.035, cy - r - 0.006, cz - r - 0.006], [mx + 0.035, cy + r + 0.006, cz + r + 0.006], Dark, detail: true, shape: Cyl("+x", 24)))); // its groove
        foreach (var a in new[] { 0.0, Math.PI / 2 })
        {
            double s = Math.Sin(a), c = Math.Cos(a);
            p.Add(Spin(Box([x0 + 0.045 - 0.004, cy - (c > 0.5 ? 0.05 : r - 0.06), cz - (c > 0.5 ? r - 0.06 : 0.05)], [x1 - 0.045 + 0.004, cy + (c > 0.5 ? 0.05 : r - 0.06), cz + (c > 0.5 ? r - 0.06 : 0.05)], Steel, detail: true))); // spokes
        }
        p.Add(Box([x0 - 0.004, cy - 0.06, cz - 0.06], [x1 + 0.004, cy + 0.06, cz + 0.06], Pin, detail: true, shape: Cyl("+x", 12))); // the pin
        p.Sock("-y", [mx, y0, cz], "-y");
        p.Sock("-x", [x0, cy, cz], "-x");
        p.Sock("+x", [x1, cy, cz], "+x");
        p.Set(("rig", Kw(("kind", "lead"), ("at", Vec(mx, cy + r, cz)), ("radius", r), ("axle", "+x"))), ("collider", "boxes"));
        p.Stats(BlankKg("round 75x75x25 steel", 0.6), 350, 24);
        return p;
    }

    /// <summary>The Grab Head: a block with an eye on top and two hinge sockets under its ends for the Clamshell Halves' motor hinges.</summary>
    private static Part GrabHead()
    {
        var p = New("Grab Head", "A clamshell grab's head: hang it by its eye from a drum or a rope. Hang a Clamshell Half under each end on a motor hinge, mirrored, and wire its output to both: each time the grab is set down it changes over, so set down open it shuts as it lifts, set down shut it opens. A wire held high keeps it open.",
            role: "hitch", tool: "wrench");
        double x0 = Small.Lo(), x1 = Small.Hi(3), y0 = Small.Lo(), y1 = Small.Hi(2), z0 = Small.Lo(), z1 = Small.Hi(3);
        double mx = (x0 + x1) / 2, mz = (z0 + z1) / 2;
        p.Add(Box([x0, y0, z0], [x1, y0 + 0.2, z1])); // the head block
        p.Add(Box([x0 + 0.05, y0 + 0.2, z0 + 0.08], [x1 - 0.05, y0 + 0.3, z1 - 0.08], Paint)); // the weights on it
        p.Add(Box([mx - 0.05, y0 + 0.3, mz - 0.15], [mx + 0.05, y1 - 0.06, mz + 0.15], Dark)); // the eye's plate
        p.Add(Box([mx - 0.06, y1 - 0.12, mz - 0.06], [mx + 0.06, y1 - 0.004, mz + 0.06], Pin, detail: true, shape: Cyl("+x", 12))); // the eye
        foreach (var z in new[] { z0 + 0.05, z1 - 0.12 })
            p.Add(Box([x0 + 0.04, y0 - 0.002, z], [x1 - 0.04, y0 + 0.06, z + 0.07], Dark, detail: true)); // the hinge lugs under its ends
        p.Add(Box([x0 - 0.002, y0 + 0.08, z0 + 0.1], [x0 + 0.01, y0 + 0.14, z1 - 0.1], Dark, detail: true)); // a hazard band each side
        p.Add(Box([x1 - 0.01, y0 + 0.08, z0 + 0.1], [x1 + 0.002, y0 + 0.14, z1 - 0.1], Dark, detail: true));
        p.Sock("jawFront", [mx, y0, z1 - 0.125], "-y");
        p.Sock("jawBack", [mx, y0, z0 + 0.125], "-y");
        p.Sock("-x", [x0, y0 + 0.125, mz], "-x");
        p.Sock("+x", [x1, y0 + 0.125, mz], "+x");
        p.Set(("hitch", Kw(("kind", "eye"), ("at", Vec(mx, y1 - 0.06, mz)))), ("rig", Kw(("kind", "grab"))), ("collider", "boxes"));
        p.Stats(BlankKg("solid 75x75x75 steel", 0.17), 600, 28);
        return p;
    }

    /// <summary>The Tub: a 2 m round base (an octagon of plates), its ring stiffener and centre pin.</summary>
    private static Part Tub()
    {
        var p = New("Tub", "A dragline's tub: the round base it sits and turns on. While its Walking Shoes push the shoes carry it, and it lifts off and slides along the ground.");
        double lo = Small.Lo(), hi = Small.Hi(8), y0 = Small.Lo(), y1 = Small.Hi(1), m = (lo + hi) / 2, half = (hi - lo) / 2;
        var cut = half * 0.414; // (an octagon: each corner cut off at 45 degrees as two steps)
        p.Add(Box([lo, y0, m - cut], [hi, y1 - 0.05, m + cut]));
        p.Add(Box([m - cut, y0, lo], [m + cut, y1 - 0.05, hi]));
        p.Add(Box([lo + cut * 0.5, y0, lo + cut * 0.5], [hi - cut * 0.5, y1 - 0.05, hi - cut * 0.5]));
        p.Add(Box([lo + 0.1, y1 - 0.05, lo + 0.1], [hi - 0.1, y1, hi - 0.1], Dark)); // the deck
        p.Add(Box([m - 0.3, y1 - 0.004, m - 0.3], [m + 0.3, y1 + 0.02, m + 0.3], Pin, detail: true, shape: Cyl("+y", 24))); // the centre pin's ring
        p.Add(Box([lo + 0.25, y1 - 0.004, lo + 0.25], [hi - 0.25, y1 + 0.012, hi - 0.25], Steel, detail: true, shape: Kw(("shape", "tube"), ("segments", 32), ("inner", 0.92), ("front", "+y")))); // the roller path
        p.Sock("top", [m, y1, m], "+y");
        foreach (var (n, x, z) in new[] { ("frontTop", m, hi - 0.375), ("backTop", m, lo + 0.375), ("leftTop", lo + 0.375, m), ("rightTop", hi - 0.375, m) })
            p.Sock(n, [x, y1, z], "+y");
        p.Sock("-x", [lo, 0.0, m], "-x");
        p.Sock("+x", [hi, 0.0, m], "+x");
        p.Sock("-z", [m, 0.0, lo], "-z");
        p.Sock("+z", [m, 0.0, hi], "+z");
        p.Set(("collider", "boxes")); // (the pin and roller path are looks: the octagon of plates is its collider)
        p.Stats(BlankKg("plate 200x25x200 steel", 0.7), 2500, 32);
        return p;
    }

    /// <summary>The Walking Shoe: a 2 m pad on a leg under its cam housing; the pad and leg step (work "stroke").</summary>
    private static Part WalkingShoe()
    {
        var p = New("Walking Shoe", "A dragline's walking foot: a pad on a cam-driven leg. Wire a seat or a lever into it, 1 to walk forward along its +z, -1 back: every shoe on the body steps together, carrying the body off its Tub and pushing it a step. Needs power.");
        double x0 = Small.Lo(), x1 = Small.Hi(3), y0 = Small.Lo(), y1 = Small.Hi(4), z0 = Small.Lo(), z1 = Small.Hi(8);
        double mx = (x0 + x1) / 2, mz = (z0 + z1) / 2, top = y1 - 0.45;
        p.Add(Box([x0, top, mz - 0.45], [x1, y1, mz + 0.45], Paint)); // the cam housing
        p.Add(Box([x0 + 0.06, top - 0.06, mz - 0.38], [x1 - 0.06, top, mz + 0.38], Dark, detail: true)); // its sump
        p.Add(Box([x0 - 0.002, top + 0.1, mz - 0.2], [x1 + 0.002, top + 0.32, mz + 0.2], Pin, detail: true, shape: Cyl("+x", 16))); // the cam shaft's bosses
        // The leg and the pad: they step (moved by ConstructRigs.ShoeOffset).
        Stroke(p, Box([mx - 0.12, y0 + 0.12, mz - 0.14], [mx + 0.12, top - 0.065, mz + 0.14], Steel, detail: true));
        Stroke(p, Box([x0 + 0.01, y0, z0], [x1 - 0.01, y0 + 0.1, z1], Steel, detail: true)); // the pad
        Stroke(p, Box([x0 + 0.03, y0 + 0.1, z0 + 0.1], [x1 - 0.03, y0 + 0.13, z1 - 0.1], Dark, detail: true)); // its top plate
        foreach (var z in new[] { z0 + 0.3, mz - 0.55, mz + 0.45, z1 - 0.4 })
            Stroke(p, Box([x0 + 0.05, y0 + 0.13, z], [x1 - 0.05, y0 + 0.2, z + 0.1], Dark, detail: true)); // its ribs
        p.Add(Box([x0, y0, z0], [x1, y0 + 0.1, z1], hidden: true)); // the pad's solid at rest
        p.Add(Box([x0, y0 + 0.1, mz - 0.14], [x1, top, mz + 0.14], hidden: true)); // the leg's frame: carries the side sockets
        // Hung by its top under a beam, or by a side on a Tub's side socket: then its pad stands 2 cm over the Tub's bottom, so the Tub
        // rests on the ground until the shoes push (ConstructRigs.Step carries the weight while they do).
        p.Sock("+y", [mx, y1, mz], "+y");
        p.Sock("-x", [x0, y0 + 0.145, mz], "-x");
        p.Sock("+x", [x1, y0 + 0.145, mz], "+x");
        p.Set(("power", 5000), ("rig", Kw(("kind", "shoe"), ("step", 0.8), ("cycle", 12))), ("collider", "boxes"));
        p.Stats(BlankKg("plate 75x25x200 steel", 0.6), 900, 28);
        return p;
    }

    private static PyDict? Spin(PyDict? b, string axis = "+x")
    {
        if (b != null)
        {
            b["work"] = "spin";
            b["axis"] = axis;
            b["paintable"] = false;
        }
        return b;
    }

    private static void Stroke(Part p, PyDict? b)
    {
        if (b == null)
            return;
        b["work"] = "stroke";
        b["axis"] = "+z";
        b["paintable"] = false;
        p.Add(b);
    }
}
