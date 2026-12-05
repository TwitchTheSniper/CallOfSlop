using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The ore extraction kit's buckets (brief B, Sean 2026-12-01; design page "Big scoops: dragline, shovel and grab" and "Bucket
/// excavators"): five more scoops, each the one catalogue size of a Bucket die pattern (PressParts.Buckets.cs), which presses it at any
/// width from 0.25 to 28.8 m. Frame as every scoop's (ScoopParts): floor at -y, back at -z, the edge at the front of the floor cutting +z.
///   Dragline Bucket  open-fronted and long, an arch over its mouth: hung by its hoist from a boom and dragged in by chains on its front
///                    lugs, it fills as it is dragged. Tipped mouth down by slacking the drag, it dumps.
///   Dipper           a shovel's box: crowded into the face mouth first on its stick. Its back is a door on a hinge across its top; its
///                    Trip wire high opens it and it empties straight down from there however it is held ("door"). The door swings open
///                    in the drawing while it pours (a "hinge" work box, ConstructRender).
///   Clamshell Half   one jaw of a grab, used in pairs on a grab head's hinges: a curved shell open on +z, its hinge eye at the top of its
///                    mouth. While another half's lip meets its lip the grab is shut and holds its load at any angle ("pair").
///   Wheel Bucket     a bucket wheel's: short and wide, a rounded back and a bolting flange for the rim; it tips out at the top of the turn.
///   Ladder Bucket    a bucket ladder's: a tub with a plain lip and two link lugs on its back for the chain's pins.
/// Mass, capacity and cut force follow the scoop kit's rules (ScoopParts.Make): the fill box's volume at a bin's 400 units a cubic metre, the
/// plate's area at the class's weight, and the cut force by the width to the power 1.5, never under 2.5 times the bucket's weight.
/// </summary>
public sealed partial class ScoopParts
{
    private const string Pin = "#8a8f98", Hazard = "#d9a23d";

    /// <summary>The five, in the order their patterns are on the Bucket die.</summary>
    internal static readonly string[] RigNames = ["Dragline Bucket", "Dipper", "Clamshell Half", "Wheel Bucket", "Ladder Bucket"];

    private static IEnumerable<Part> RigBuckets() => [Dragline(), Dipper(), Clamshell(), WheelBucket(), LadderBucket()];

    /// <summary>A pin or eye along x: a short cylinder, drawn.</summary>
    private static PyDict? PinX(double x0, double x1, double y, double z, double r, string colour = Pin) =>
        Box([x0, y - r, z - r], [x1, y + r, z + r], colour, detail: true, shape: Kw(("shape", "cylinder"), ("segments", 12), ("front", "+x")));

    /// <summary>A row of bolt heads on a face at constant x (side: -1 the -x face, +1 the +x face).</summary>
    private static void Bolts(Part p, double x, int side, double y, double z0, double z1, int n)
    {
        for (var i = 0; i < n; i++)
        {
            var z = z0 + (z1 - z0) * (i + 0.5) / n;
            p.Add(Box(side < 0 ? [x - 0.02, y - 0.018, z - 0.018] : [x, y - 0.018, z - 0.018], side < 0 ? [x, y + 0.018, z + 0.018] : [x + 0.02, y + 0.018, z + 0.018], Tooth, detail: true));
        }
    }

    /// <summary>The scoop block and the store: the fill box from its corners, capacity at a bin's 400 units a cubic metre.</summary>
    private static void Store(Part p, double[] fmin, double[] fmax, double xl, double xh, double edgeY, double edgeZ, double[] rimA, double[] rimB, double[] mouth,
        double reach, double force, double bite, int bites, int spill, double pour, params (string Key, object? Value)[] more)
    {
        var volume = (fmax[0] - fmin[0]) * (fmax[1] - fmin[1]) * (fmax[2] - fmin[2]);
        var capacity = Math.Clamp(Py.RoundInt(volume * Units), 2, ConstructStoreVolume.MaxBulk);
        var scoop = new PyDict
        {
            ["edge"] = Py.L(Vec(xl, edgeY, edgeZ), Vec(xh, edgeY, edgeZ)),
            ["rim"] = Py.L(Vec(rimA), Vec(rimB)),
            ["cuts"] = Py.L(0, 0, 1),
            ["mouth"] = Vec(mouth),
            ["reach"] = R(reach),
            ["cutForce"] = (long)Py.Round(force, -1),
            ["biteRadius"] = R(Math.Max(0.3, bite)),
            ["spillDegrees"] = spill,
            ["pourSeconds"] = pour,
        };
        if (bites > 1)
            scoop["bites"] = bites;
        scoop.Update(more);
        List<object?> lo = [R(fmin[0]), R(fmin[1]), R(fmin[2])], hi = [R(fmax[0]), R(fmax[1]), R(fmax[2])];
        p.Set(("storage", Kw(("bulk", Kw(("material", "any"), ("capacity", capacity), ("min", lo), ("max", hi))), ("scoop", scoop))));
    }

    private static double MassOf(Cls c, double area, double t) => area * c.KgM2 * Math.Pow(t / c.Plate, 0.5) * 0.9;

    private static double ForceOf(double perM, double w, double mass) => Math.Max(perM * Math.Pow(w, 1.5), 2.5 * mass * 9.81);

    /// <summary>The Dragline Bucket's drag lugs' pins: this share of its height over the floor (10 cm up: a pull high over the floor rears the bucket up on its lip).</summary>
    private const double DragLug = 0.18;

    /// <summary>The Dragline Bucket: 2 m across, 2.25 m long, 1.25 m deep, an arch over its mouth carrying the hoist.</summary>
    private static Part Dragline()
    {
        var c = Small;
        const int n = 8;
        var w = n * c.Cell;
        double z0 = c.Lo(), z1 = c.Hi(CellsFor(c, w * 1.1)), y0 = c.Lo(), y1 = c.Hi(CellsFor(c, w * 0.55));
        double lng = z1 - z0, high = y1 - y0, xl = -w / 2, xh = w / 2, t = 0.08;
        var p = new Part("Dragline Bucket", c, "Scoops", "A dragline's bucket: hang it from a boom by the hoist on its arch and drag it in by chains on its front lugs. It fills as it is dragged; slack the drag and it tips mouth down and dumps.",
            role: "storage", material: "steel", color: Shell, group: "Gathering");
        p.Add(Box([xl, y0, z0 + t], [xh, y0 + t, z1])); // the floor
        p.Add(Box([xl, y0, z0], [xh, y1, z0 + t])); // the back
        var front = z1 - lng * 0.3;
        foreach (var (a, b) in new[] { (xl, xl + t), (xh - t, xh) })
        {
            p.Add(Box([a, y0, z0 + t], [b, y1, front])); // the sides, full height behind the arch
            p.Add(Box([a, y0, front], [b, y0 + high * 0.62, z1])); // ...and lower ahead of it
        }
        p.Add(Box([xl, y0, z1 - t * 3], [xh, y0 + t * 1.4, z1], Wear)); // the wear lip
        Teeth(p, 5, w, z1 + 0.002, y0, y0 + t * 1.1, w * 0.1);
        // The arch: two legs off the sides' tops, a bar across, the hoist's eye on it.
        var (ax0, ax1) = (front - 0.16, front);
        foreach (var (a, b) in new[] { (xl, xl + t), (xh - t, xh) })
            p.Add(Box([a, y1, ax0], [b, y1 + 0.5, ax1], Bar));
        p.Add(Box([xl, y1 + 0.5, ax0], [xh, y1 + 0.62, ax1], Bar));
        p.Add(PinX(-0.12, 0.12, y1 + 0.7, (ax0 + ax1) / 2, 0.07, Pin)); // the hoist eye
        p.Add(Box([-0.1, y1 + 0.62, ax0 + 0.02], [0.1, y1 + 0.66, ax1 - 0.02], Tooth, detail: true)); // its saddle
        // The drag lugs on the sides' fronts, and the dump block's eye on the back.
        foreach (var (a, b, s) in new[] { (xl - 0.07, xl, -1), (xh, xh + 0.07, 1) })
        {
            p.Add(Box([a, y0 + high * 0.03, z1 - 0.35], [b, y0 + high * 0.33, z1 - 0.05], Bar)); // (low on the sides: a pull high over the floor rears the bucket up on its lip)
            p.Add(PinX(s < 0 ? a - 0.02 : b - 0.006, s < 0 ? a + 0.006 : b + 0.02, y0 + high * DragLug, z1 - 0.2, 0.05));
            Bolts(p, s < 0 ? xl : xh, s, y0 + high * 0.8, z0 + 0.15, front - 0.1, 4);
        }
        p.Add(Box([-0.15, y1 - 0.25, z0 - 0.08], [0.15, y1 - 0.05, z0], Bar)); // the dump block's lug
        p.Add(Box([xl + t, y0 + t, z0 + t], [xh - t, y0 + t + 0.04, z0 + lng * 0.7], Wear, detail: true)); // the floor's liner
        p.Add(Box([xl + 0.2, y1 - 0.12, z0 - 0.012], [xh - 0.2, y1 - 0.06, z0], Hazard, detail: true)); // a painted band on the back
        p.Sock("back", [0, y0 + high / 2, z0], "-z");
        p.Sock("under", [0, y0, 0], "-y");
        p.Sock("hoist", [0, y1 + 0.62, (ax0 + ax1) / 2], "+y");
        p.Sock("dragL", [xl - 0.07, y0 + high * DragLug, z1 - 0.2], "-x");
        p.Sock("dragR", [xh + 0.07, y0 + high * DragLug, z1 - 0.2], "+x");
        var area = w * lng + w * high + 2 * lng * high * 0.85;
        var mass = MassOf(c, area, t) + 40; // (and the arch)
        Store(p, [xl + t + 0.005, y0 + t + 0.005, z0 + t + 0.005], [xh - t - 0.005, y0 + high * 0.6, z0 + lng * 0.8], xl, xh, y0 + 0.01, z1, [xl, y1, z0], [xh, y1, z0],
            [0, lng, high], high * 0.6, ForceOf(3000, w, mass), w * 0.15, 3, 100, 2.5, ("drag", true));
        p.Stats(mass, area * c.HealthM2 * 1.5, c.Armour);
        return p;
    }

    /// <summary>The Dipper: a 1.5 m box, mouth forward with teeth on its lip, its back a door hinged across its top.</summary>
    private static Part Dipper()
    {
        var c = Small;
        const int n = 6;
        var w = n * c.Cell;
        double z0 = c.Lo(), z1 = c.Hi(CellsFor(c, w * 0.9)), y0 = c.Lo(), y1 = c.Hi(CellsFor(c, w));
        double lng = z1 - z0, high = y1 - y0, xl = -w / 2, xh = w / 2, t = 0.09;
        var p = new Part("Dipper", c, "Scoops", "A shovel's dipper: crowd it into the face mouth first on its stick and hoist it through. Its back is a door: wire its Trip high and the door drops open and it empties straight down, over a hopper or a truck.",
            role: "storage", material: "steel", color: Shell, group: "Gathering");
        p.Add(Box([xl, y0, z0 + t], [xh, y0 + t, z1])); // the floor
        var roof = z1 - lng * 0.2;
        p.Add(Box([xl + t, y1 - t, z0 + t], [xh - t, y1, roof])); // the roof, set back from the mouth
        foreach (var (a, b) in new[] { (xl, xl + t), (xh - t, xh) })
            p.Add(Box([a, y0, z0], [b, y1, z1])); // the sides
        p.Add(Box([xl + t, y0 + t, z0], [xh - t, y1 - t, z0 + t], hidden: true)); // the door's solid (the drawn door swings)
        p.Add(Box([xl, y0, z1 - t * 3], [xh, y0 + t * 1.4, z1], Wear)); // the wear lip
        Teeth(p, 4, w, z1 + 0.002, y0, y0 + t * 1.15, w * 0.12);
        p.Add(Box([xl + t, y1 - t - 0.06, roof - 0.12], [xh - t, y1 - t, roof], Wear, detail: true)); // the roof's lip
        // The door: a plate across the back, ribs and a latch bar on it, swinging out and down about its top edge.
        var pivot = Py.L(0, R(y1 - t), R(z0));
        PyDict Door(double[] mn, double[] mx, string colour) =>
            Box(mn, mx, colour, detail: true)!.Update(("work", "hinge"), ("pivot", pivot), ("axis", "+z"), ("travel", 75));
        p.Add(Door([xl + t + 0.004, y0 + t + 0.004, z0 - 0.006], [xh - t - 0.004, y1 - t - 0.004, z0 + t - 0.004], Shell));
        foreach (var x in new[] { -0.3, 0.0, 0.3 })
            p.Add(Door([x - 0.03, y0 + t + 0.05, z0 - 0.05], [x + 0.03, y1 - t - 0.05, z0 - 0.006], Bar)); // its ribs
        p.Add(Door([xl + t + 0.1, y0 + t + 0.12, z0 - 0.09], [xh - t - 0.1, y0 + t + 0.2, z0 - 0.05], Tooth)); // the latch bar
        p.Add(Door([0.25, y0 + t + 0.08, z0 - 0.13], [0.35, y0 + t + 0.24, z0 - 0.09], Hazard)); // the trip lever
        p.Add(PinX(xl + t, xh - t, y1 - t, z0 - 0.02, 0.035)); // the hinge pin
        // The stick's padlock on the roof and the bail.
        p.Add(Box([-0.3, y1, z0 + lng * 0.15], [0.3, y1 + 0.2, z0 + lng * 0.55], Bar)); // the padlock (the stick's seat)
        p.Add(PinX(-0.36, 0.36, y1 + 0.1, z0 + lng * 0.35, 0.05));
        foreach (var x in new[] { xl, xh - 0.06 })
            p.Add(Box([x, y1 - 0.4, z1 - 0.22], [x + 0.06, y1 + 0.18, z1 - 0.1], Bar, detail: true)); // the bail's legs
        p.Add(PinX(xl, xh, y1 + 0.2, z1 - 0.16, 0.045)); // the bail
        foreach (var (x, s) in new[] { (xl, -1), (xh, 1) })
            Bolts(p, x, s, y0 + high * 0.5, z0 + 0.15, z1 - 0.15, 4);
        p.Sock("stick", [0, y1 + 0.2, z0 + lng * 0.35], "+y");
        p.Sock("under", [0, y0, 0], "-y");
        var area = w * lng * 2 + w * high + 2 * lng * high;
        var mass = MassOf(c, area, t);
        Store(p, [xl + t + 0.005, y0 + t + 0.005, z0 + t + 0.005], [xh - t - 0.005, y1 - t - 0.005, z0 + lng * 0.8], xl, xh, y0 + 0.01, z1, [xl + t, y1 - t, roof], [xh - t, y1 - t, roof],
            [0, 0, 1], high * 0.5, ForceOf(5000, w, mass), w * 0.25, 2, 105, 3.0, ("door", Vec(0, y0 + high / 2, z0)));
        p.Stats(mass, area * c.HealthM2 * 1.5, c.Armour);
        return p;
    }

    /// <summary>A Clamshell Half: 1.5 m across, a curved shell open on +z, its lip at the bottom of the mouth and its hinge eye at the top.</summary>
    private static Part Clamshell()
    {
        var c = Small;
        const int n = 6;
        var w = n * c.Cell;
        double z0 = c.Lo(), z1 = c.Hi(CellsFor(c, w * 0.75)), y0 = c.Lo(), y1 = c.Hi(CellsFor(c, w));
        double lng = z1 - z0, high = y1 - y0, xl = -w / 2, xh = w / 2, t = 0.07;
        var p = new Part("Clamshell Half", c, "Scoops", "One jaw of a grab: hang two face to face on a grab head's hinges by their top eyes. Open, they bite into a heap; shut, their lips meet and the grab holds its load at any angle until it opens again.",
            role: "storage", material: "steel", color: Shell, group: "Gathering");
        // The shell in four steps from the top (at the mouth) round the back to the lip, as a quarter of a round.
        const int steps = 4;
        for (var i = 0; i < steps; i++)
        {
            var a0 = Math.PI / 2 * i / steps;
            var a1 = Math.PI / 2 * (i + 1) / steps;
            var za = z1 - lng * Math.Sin(a1);
            var zb = z1 - lng * Math.Sin(a0);
            var yb = y0 + high * 0.5 + high * 0.5 * Math.Cos(a0);
            p.Add(Box([xl, yb - t, za], [xh, yb, zb])); // the top, curving down the back
            var ya = y0 + high * 0.5 - high * 0.5 * Math.Sin(a1);
            var yb2 = y0 + high * 0.5 - high * 0.5 * Math.Sin(a0);
            p.Add(Box([xl, ya, z0 + lng * (1 - Math.Cos(a0)) * 0.5], [xh, yb2, z0 + lng * (1 - Math.Cos(a0)) * 0.5 + t])); // the back
        }
        p.Add(Box([xl, y0, z0 + lng * 0.45], [xh, y0 + t, z1])); // the floor under the lip
        foreach (var (a, b) in new[] { (xl, xl + t), (xh - t, xh) })
        {
            p.Add(Box([a, y0, z0 + lng * 0.25], [b, y1 - t, z1])); // the sides
            p.Add(Box([a, y0 + high * 0.2, z0], [b, y1 - high * 0.2, z0 + lng * 0.25]));
        }
        p.Add(Box([xl, y0, z1 - t * 3], [xh, y0 + t * 1.4, z1], Wear)); // the lip
        Teeth(p, 4, w, z1 + 0.002, y0, y0 + t * 1.1, w * 0.06);
        foreach (var x in new[] { -0.35, 0.35 })
            p.Add(Box([x - 0.03, y0 + 0.1, z0 - 0.04], [x + 0.03, y1 - 0.1, z0 + 0.002], Bar, detail: true)); // stiffeners down the back
        foreach (var (x, s) in new[] { (xl, -1), (xh, 1) })
        {
            p.Add(Box(s < 0 ? [x - 0.03, y0 + 0.15, z0 + lng * 0.35] : [x, y0 + 0.15, z0 + lng * 0.35], s < 0 ? [x, y1 - 0.25, z1 - 0.12] : [x + 0.03, y1 - 0.25, z1 - 0.12], Wear, detail: true)); // side wear plates
            Bolts(p, x + s * 0.03, s, y1 - 0.18, z0 + lng * 0.4, z1 - 0.1, 3);
        }
        // The hinge eyes at the top of the mouth, and the closing rope's lug on the back.
        foreach (var x in new[] { -0.45, 0.3 })
            p.Add(Box([x, y1 - t, z1 - 0.26], [x + 0.15, y1 + 0.16, z1 - 0.04], Bar));
        p.Add(PinX(-0.5, 0.5, y1 + 0.06, z1 - 0.15, 0.05));
        p.Add(Box([-0.12, y1 - 0.35, z0 - 0.12], [0.12, y1 - 0.15, z0 + 0.02], Bar)); // the lug on the back
        p.Add(Box([xl + 0.1, y0 + high * 0.55, z0 - 0.012], [xh - 0.1, y0 + high * 0.62, z0 + 0.004], Hazard, detail: true)); // a painted band
        p.Sock("hinge", [0, y1 + 0.16, z1 - 0.15], "+y");
        p.Sock("back", [0, y1 - 0.25, z0 - 0.12], "-z");
        p.Sock("under", [0, y0, 0], "-y");
        var area = w * lng * 1.6 + 2 * lng * high * 0.8;
        var mass = MassOf(c, area, t);
        Store(p, [xl + t + 0.005, y0 + t + 0.005, z0 + lng * 0.3], [xh - t - 0.005, y1 - t - 0.05, z1 - 0.02], xl, xh, y0 + 0.01, z1, [xl, y1 - t, z1], [xh, y1 - t, z1],
            [0, 0, 1], high * 0.4, ForceOf(3500, w, mass), w * 0.2, 2, 100, 2.0, ("pair", true));
        p.Stats(mass, area * c.HealthM2 * 1.5, c.Armour);
        return p;
    }

    /// <summary>The Wheel Bucket: 1 m across, short and wide with a rounded back and a bolting flange for a wheel's rim.</summary>
    private static Part WheelBucket()
    {
        var c = Small;
        const int n = 4;
        var w = n * c.Cell;
        double z0 = c.Lo(), z1 = c.Hi(CellsFor(c, w * 0.8)), y0 = c.Lo(), y1 = c.Hi(CellsFor(c, w * 0.7));
        double lng = z1 - z0, high = y1 - y0, xl = -w / 2, xh = w / 2, t = 0.05;
        var p = new Part("Wheel Bucket", c, "Scoops", "A bucket wheel's bucket: bolt it to a wheel's rim by its flange, mouth to the way the wheel turns. It cuts at the bottom of the turn and tips out at the top.",
            role: "storage", material: "steel", color: Shell, group: "Gathering");
        p.Add(Box([xl, y0, z0 + lng * 0.3], [xh, y0 + t, z1])); // the floor
        // The rounded back in three steps.
        for (var i = 0; i < 3; i++)
        {
            var za = z0 + lng * 0.1 * i;
            var ya = y0 + high * 0.33 * i;
            p.Add(Box([xl, ya, za], [xh, ya + high * 0.34 + t, za + t + lng * 0.1]));
        }
        p.Add(Box([xl, y0, z0 + lng * 0.1], [xh, y0 + t, z0 + lng * 0.3 + 0.001]));
        foreach (var (a, b) in new[] { (xl, xl + t), (xh - t, xh) })
            p.Add(Box([a, y0, z0 + lng * 0.1], [b, y1, z1 - lng * 0.25])); // the sides
        p.Add(Box([xl, y0, z1 - t * 3], [xh, y0 + t * 1.4, z1], Wear)); // the wear lip
        Teeth(p, 4, w, z1 + 0.002, y0, y0 + t * 1.1, w * 0.1);
        // The flange across its back that bolts to the rim, with its bolts.
        p.Add(Box([xl - 0.05, y1 - 0.08, z0 - 0.06], [xh + 0.05, y1 + 0.02, z0 + lng * 0.35], Bar));
        for (var i = 0; i < 5; i++)
        {
            var x = xl + w * (i + 0.5) / 5;
            p.Add(Box([x - 0.022, y1 + 0.02, z0 + 0.04], [x + 0.022, y1 + 0.05, z0 + 0.08], Tooth, detail: true));
            p.Add(Box([x - 0.022, y1 + 0.02, z0 + lng * 0.24], [x + 0.022, y1 + 0.05, z0 + lng * 0.28], Tooth, detail: true));
        }
        foreach (var x in new[] { -0.2, 0.2 })
            p.Add(Box([x - 0.025, y0 - 0.03, z0 + lng * 0.35], [x + 0.025, y0 + 0.002, z1 - 0.15], Bar, detail: true)); // the wear bars under it
        p.Sock("rim", [0, y1 + 0.02, z0 + lng * 0.15], "+y");
        p.Sock("under", [0, y0, 0], "-y");
        var area = w * lng + w * high + 2 * lng * high * 0.7;
        var mass = MassOf(c, area, t);
        Store(p, [xl + t + 0.005, y0 + t + 0.005, z0 + lng * 0.25], [xh - t - 0.005, y0 + high * 0.72, z0 + lng * 0.85], xl, xh, y0 + 0.01, z1, [xl, y1, z0 + lng * 0.2], [xh, y1, z0 + lng * 0.2],
            [0, lng, high], high * 0.6, ForceOf(3200, w, mass), w * 0.3, 2, 95, 1.2);
        p.Stats(mass, area * c.HealthM2 * 1.5, c.Armour);
        return p;
    }

    /// <summary>The Ladder Bucket: a 1 m tub with a plain lip and two link lugs on its back for the chain's pins.</summary>
    private static Part LadderBucket()
    {
        var c = Small;
        const int n = 4;
        var w = n * c.Cell;
        double z0 = c.Lo(), z1 = c.Hi(CellsFor(c, w * 0.75)), y0 = c.Lo(), y1 = c.Hi(CellsFor(c, w * 0.6));
        double lng = z1 - z0, high = y1 - y0, xl = -w / 2, xh = w / 2, t = 0.05;
        var p = new Part("Ladder Bucket", c, "Scoops", "A bucket ladder's bucket: pin it into a chain by the two lugs on its back. It climbs the ladder full and upends over the top tumbler.",
            role: "storage", material: "steel", color: Shell, group: "Gathering");
        p.Add(Box([xl, y0, z0 + t], [xh, y0 + t, z1])); // the floor
        p.Add(Box([xl, y0, z0], [xh, y1, z0 + t])); // the back
        foreach (var (a, b) in new[] { (xl, xl + t), (xh - t, xh) })
            p.Add(Box([a, y0, z0 + t], [b, y1, z1])); // the sides, full height: a tub
        p.Add(Box([xl, y0, z1 - t * 3], [xh, y0 + t * 1.4, z1], Wear)); // the lip
        p.Add(Box([xl - 0.004, y0 - 0.004, z1 - 0.02], [xh + 0.004, y0 + t * 0.6, z1 + w * 0.012], Tooth, detail: true)); // the lip's hard edge
        p.Add(Box([xl + t, y1 - 0.06, z1 - 0.05], [xh - t, y1, z1], Wear, detail: true)); // a rolled rim on the mouth's top
        // The link lugs and their pin bosses on the back.
        foreach (var x in new[] { -0.3, 0.3 })
        {
            p.Add(Box([x - 0.05, y0 + high * 0.15, z0 - 0.18], [x + 0.05, y1 - high * 0.15, z0], Bar));
            p.Add(PinX(x - 0.08, x + 0.08, y0 + high * 0.3, z0 - 0.11, 0.045));
            p.Add(PinX(x - 0.08, x + 0.08, y1 - high * 0.3, z0 - 0.11, 0.045));
        }
        foreach (var (x, s) in new[] { (xl, -1), (xh, 1) })
            Bolts(p, x, s, y1 - 0.08, z0 + 0.1, z1 - 0.1, 3);
        p.Sock("linkL", [-0.3, y0 + high / 2, z0 - 0.18], "-z");
        p.Sock("linkR", [0.3, y0 + high / 2, z0 - 0.18], "-z");
        p.Sock("under", [0, y0, 0], "-y");
        var area = w * lng + w * high + 2 * lng * high;
        var mass = MassOf(c, area, t);
        Store(p, [xl + t + 0.005, y0 + t + 0.005, z0 + t + 0.005], [xh - t - 0.005, y0 + high * 0.8, z0 + lng * 0.85], xl, xh, y0 + 0.01, z1, [xl, y1, z1], [xh, y1, z1],
            [0, 0.4, 1], high * 0.5, ForceOf(2400, w, mass), w * 0.3, 2, 100, 1.0, ("flat", true));
        p.Stats(mass, area * c.HealthM2 * 1.5, c.Armour);
        return p;
    }
}
