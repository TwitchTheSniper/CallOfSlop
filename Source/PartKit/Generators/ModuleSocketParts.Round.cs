using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// Round module sockets (module-sockets.md 2.7, Sean 2026-11-21): a Round Module Socket, Plug and Stand of 1, 2 and 3 m across, for
/// round hulls (engine nacelles, pods, drums). The same standard as the square ones (W = L = the diameter, the "module" socket in the
/// footprint's middle, the plug 15 mm over the plate's drawn face, the same pass-through ports pulled in towards the middle), with
/// <c>"round": true</c>: a round plate takes only a round plug of its diameter, at any turn when it is not keyed. Sockets on the back and
/// the top stand only where a part's cell is inside the disc.
/// </summary>
public sealed partial class ModuleSocketParts
{
    private static readonly int[] RoundSizes = [1, 2, 3, 4]; // (4 m: a Drive Nozzle L's engine socket on a ship design, Sean 2026-12-03)

    private const string GasketC = "#24282d";

    private static string RoundSize(double d) => Whole(d) ? $"{(int)Math.Round(d)} m" : FormattableString.Invariant($"{d:0.0} m");

    private static int Segs(double d) => d <= 1 + 1e-9 ? 24 : d <= 2 + 1e-9 ? 32 : d <= 6 + 1e-9 ? 40 : 48; // (48: a part file's most segments)

    /// <summary>The cells along a round footprint's side (its whole metres, and a part one).</summary>
    private static int RoundCells(double d) => (int)Math.Ceiling(d - 1e-9);

    /// <summary>
    /// The cell pitch of a round footprint's socket grid (sized round sockets, Dynamic Engine 2026-12-06): 1 up to 4 m (the four files, every
    /// cell), else the least pitch that keeps the part at most <see cref="MaxPartSockets"/> sockets, <paramref name="others"/> of them not the
    /// grid's and <paramref name="perCell"/> a kept cell.
    /// </summary>
    private static int RoundPitch(double d, int perCell, int others)
    {
        if (d <= RoundSizes[^1] + 1e-9)
            return 1;
        for (var pitch = 1; ; pitch++)
        {
            var n = 0;
            for (var i = 0; i < RoundCells(d); i += pitch)
                for (var j = 0; j < RoundCells(d); j += pitch)
                    n += Inside(d, i, j, 0.25) ? 1 : 0;
            if (others + n * perCell <= MaxPartSockets)
                return pitch;
        }
    }

    private static PyDict Cyl(int segs) => Kw(("shape", "cylinder"), ("segments", segs), ("front", "+y"));

    private static PyDict Tube(int segs, double inner) => Kw(("shape", "tube"), ("segments", segs), ("inner", Py.Round(inner, 4)), ("front", "+y"));

    /// <summary>A disc round (<paramref name="cx"/>, <paramref name="cz"/>), radius <paramref name="r"/>, from y0 up to y1.</summary>
    private static PyDict? Disc(double cx, double cz, double r, double y0, double y1, string colour, int segs, bool detail = false) =>
        Box([cx - r, y0, cz - r], [cx + r, y1, cz + r], colour, detail: detail, shape: Cyl(segs));

    /// <summary>
    /// A disc's solid for collision (a shaped box is drawn only, ConstructParts): three hidden boxes, a square and a cross, whose corners
    /// stay inside the circle.
    /// </summary>
    private static void SolidDisc(Part p, double cx, double cz, double r, double y0, double y1)
    {
        p.Add(Box([cx - 0.7 * r, y0, cz - 0.7 * r], [cx + 0.7 * r, y1, cz + 0.7 * r], hidden: true));
        p.Add(Box([cx - 0.92 * r, y0, cz - 0.38 * r], [cx + 0.92 * r, y1, cz + 0.38 * r], hidden: true));
        p.Add(Box([cx - 0.38 * r, y0, cz - 0.92 * r], [cx + 0.38 * r, y1, cz + 0.92 * r], hidden: true));
    }

    /// <summary>
    /// A ring's solid (a plate's or plug's frame, whose middle an Opening leaves open): hidden strips across the ring, <see cref="RingStrips"/>
    /// of them, each inside the circle of radius <paramref name="r"/> and outside the round hole of radius <paramref name="hole"/>, so the
    /// solid (and the look's highlight, which shows it) is round like the frame and nothing pokes out past it at the footprint's corners
    /// (Sean, 2026-12-03: four bars round a square hole stood out square round a round socket). The middle is drawn only, so things pass
    /// through the hole.
    /// </summary>
    private static void SolidRing(Part p, double cx, double cz, double hole, double r, double y0, double y1)
    {
        for (var k = 0; k < RingStrips; k++)
        {
            double z0 = -r + 2 * r * k / RingStrips, z1 = -r + 2 * r * (k + 1) / RingStrips;
            var near = z0 < 0 && z1 > 0 ? 0 : Math.Min(Math.Abs(z0), Math.Abs(z1));
            var outer = Math.Sqrt(Math.Max(0, r * r - near * near)); // (out to the disc's widest in the strip: a strip stands a little past the rim at its far edge, never short of it)
            if (outer < MinStrip)
                continue;
            if (near >= hole)
            {
                p.Add(Box([cx - outer, y0, cz + z0], [cx + outer, y1, cz + z1], hidden: true));
                continue;
            }
            var inner = Math.Sqrt(hole * hole - near * near);
            if (outer - inner < MinStrip)
                continue;
            p.Add(Box([cx - outer, y0, cz + z0], [cx - inner, y1, cz + z1], hidden: true));
            p.Add(Box([cx + inner, y0, cz + z0], [cx + outer, y1, cz + z1], hidden: true));
        }
    }

    private const int QuarterSocketsUpTo = 3; // m: a round plug this wide or narrower has a Small socket at each quarter of each cell
    private const int MostBolts = 48; // a big sized plate's or plug's bolt circle, at most (a part holds 256 boxes; the four files have up to 40)
    private const int RingStrips = 24; // strips across a round frame's solid
    private const double MinStrip = 0.02; // m: a strip thinner than this is left out

    /// <summary>A ring round (<paramref name="cx"/>, <paramref name="cz"/>) from radius <paramref name="r0"/> out to <paramref name="r1"/>.</summary>
    private static PyDict? Ring(double cx, double cz, double r0, double r1, double y0, double y1, string colour, int segs, bool detail = false) =>
        Box([cx - r1, y0, cz - r1], [cx + r1, y1, cz + r1], colour, detail: detail, shape: Tube(segs, Math.Min(MostInner, r0 / r1)));

    private const double MostInner = 0.98; // (a tube's inner share, as a part file takes it: the 4 m gasket ring is thinner than that)

    /// <summary>Is a point <paramref name="reach"/> m round (x, z) inside a disc of diameter <paramref name="d"/> (the footprint's middle its centre)?</summary>
    private static bool Inside(double d, double x, double z, double reach)
    {
        var c = (d - 1) * 0.5;
        return Math.Sqrt((x - c) * (x - c) + (z - c) * (z - c)) + reach <= d * 0.5 + 1e-9;
    }

    /// <summary>The back's sockets of a round plate: a Medium one at each metre cell whose middle is a quarter metre inside the rim, Small ones on the 0.5 m grid 12 cm inside it (the square plate's names).</summary>
    private static void RoundBackSockets(Part p, double d, double y, string dir, int others)
    {
        var pitch = RoundPitch(d, 1, others);
        for (var i = 0; i < RoundCells(d); i++)
            for (var j = 0; j < RoundCells(d); j++)
            {
                if (Inside(d, i, j, 0.25) && i % pitch == 0 && j % pitch == 0)
                    p.Sock($"back.{i}.{j}", [i, y, j], dir);
                for (var a = 0; a < 2 && d <= QuarterSocketsUpTo; a++) // (a bigger plug keeps its cells' sockets only: a part file holds at most 64)
                    for (var b = 0; b < 2; b++)
                        if (Inside(d, i - 0.25 + a * 0.5, j - 0.25 + b * 0.5, 0.12))
                            p.Sock($"b{i}{a}.{j}{b}", [i - 0.25 + a * 0.5, y, j - 0.25 + b * 0.5], dir, Small);
            }
    }

    /// <summary>The pass-through ports of a round size: the square table's places pulled in towards the middle (three quarters), so every one is on the disc.</summary>
    private static List<object?> RoundPorts(double d, double y, string dir, string face)
    {
        var list = PipePorts(d, d, y, dir, face);
        var c = (d - 1) * 0.5;
        foreach (var o in list)
        {
            var port = (PyDict)o!;
            var at = (List<object?>)port["at"]!;
            at[0] = Py.Round(c + (Convert.ToDouble(at[0]) - c) * 0.75, 3);
            at[2] = Py.Round(c + (Convert.ToDouble(at[2]) - c) * 0.75, 3);
        }
        return list;
    }

    /// <summary>Points round a circle: <paramref name="n"/> of them, the first at <paramref name="start"/> degrees from +x towards +z.</summary>
    private static IEnumerable<(double X, double Z)> Circle(double cx, double cz, double r, int n, double start = 0)
    {
        for (var k = 0; k < n; k++)
        {
            var a = (start + 360.0 * k / n) * Math.PI / 180;
            yield return (cx + r * Math.Cos(a), cz + r * Math.Sin(a));
        }
    }

    /// <summary>
    /// A round plate from <paramref name="y0"/> up to its socket at <paramref name="top"/>: a dark base flange, the plate's body, its face (a
    /// hazard ring with four index ticks round a plain middle), the bolt circle, the seal gasket under the plug's rim, the keying notch
    /// (at the -x -z side, as the square plate's corner) and the hidden socket face.
    /// </summary>
    private static void RoundPlate(Part p, double d, double y0, double top)
    {
        var segs = Segs(d);
        double c = (d - 1) * 0.5, r = d * 0.5, face = top - Drawn;
        SolidRing(p, c, c, r - FrameW - 0.01, r, y0, face); // (nothing solid inside the round hole)
        // The base flange (full width, dark) and the body, each a ring round a middle that an Opening socket leaves out (a frame).
        var hole = r - FrameW - 0.01;
        p.Add(Ring(c, c, hole, r, y0, y0 + 0.035, LugC, segs, detail: true));
        p.Add(Mid(Disc(c, c, hole, y0, y0 + 0.035, LugC, segs, detail: true)));
        p.Add(Ring(c, c, hole, r - 0.02, y0 + 0.035, face - 0.016, PlateC, segs, detail: true));
        p.Add(Mid(Disc(c, c, hole, y0 + 0.035, face - 0.016, PlateC, segs, detail: true)));
        // The face: the dark flange ring round a plain middle, one slab high (the same segments, so their shared edge meets), with the
        // socket kit's hazard line and four index ticks on it (brief S1).
        p.Add(Ring(c, c, r - 0.13, r - 0.024, face - 0.016, face, RimC, segs, detail: true));
        p.Add(Mid(Disc(c, c, r - 0.13, face - 0.016, face, PlateC, segs, detail: true)));
        var f = FaceOf(face);
        var lineR = r - LineIn - 0.015; // (inside the bolt circle at r - 0.077)
        SocketLook.LineRing(p, f, c, c, lineR, segs);
        var clear = new List<(double U, double V)>();
        foreach (var (x, z) in Circle(c, c, lineR, 4))
        {
            SocketLook.Tick(p, f, x, z, x - c, z - c, 0.012, d);
            clear.Add((c + (x - c) * (r - 0.077) / lineR, c + (z - c) * (r - 0.077) / lineR));
        }
        // The size pips on the bolt circle from the keyed side (-x -z), one a whole metre, stepping towards -z.
        var (fives, ones) = SocketLook.Tally(d);
        var step = SocketLook.PipPitch / (r - 0.077) * 180 / Math.PI;
        for (var j = 0; j < fives + ones; j++)
        {
            var a2 = (225 + step * (j + 1.2)) * Math.PI / 180;
            double px = c + (r - 0.077) * Math.Cos(a2), pz = c + (r - 0.077) * Math.Sin(a2);
            var bar = j < fives;
            clear.AddRange(SocketLook.Pips(p, f, px - (bar ? SocketLook.BarL : SocketLook.PipW) * 0.5, pz, 1, 0, bar ? 1 : 0, bar ? 0 : 1));
        }
        var lamp = ModuleSockets.LampAt(true, d, d);
        clear.Add((lamp.X, lamp.Z));
        // The bolt circle on the ring, between the ticks (6 mm over the face: under the plug, 15 mm over it), none where a tick, a pip or the lamp is.
        var bolts = Math.Clamp((int)Math.Round(2 * Math.PI * (r - 0.077) / 0.35 / 4) * 4, 8, MostBolts);
        var br = SocketLook.BoltR(d);
        foreach (var (x, z) in Circle(c, c, r - 0.077, bolts, 180.0 / bolts))
            if (!SocketLook.Near(x, z, clear, br + 0.035))
                SocketLook.BoltAt(p, f, x, z, br);
        // The seal gasket the plug's rim lands on, and the centre's locating boss (both under the plug).
        p.Add(Mid(Ring(c, c, r - 0.2, r - 0.165, face - 0.01, face + 0.004, GasketC, segs, detail: true)));
        p.Add(Mid(Ring(c, c, 0.06, 0.1, face - 0.01, face + 0.004, BoltC, 16, detail: true)));
        // The keying notch: a dark block on the -x -z side (a keyed socket takes its module with the notches together).
        var k = c - (r - 0.27) * Math.Sqrt(0.5);
        p.Add(Mid(Box([k - 0.05, face - 0.01, k - 0.05], [k + 0.05, face + 0.006, k + 0.05], LugC, detail: true)));
        p.Add(Mid(Box([c - 0.03, top - 0.012, c - 0.03], [c + 0.03, top, c + 0.03], hidden: true))); // (the socket's solid face; never drawn: small, as it stands in an Opening's hole; a middle box, so what passes back through the hole isn't placed into it: ConstructBuild.Blocked)
        p.Sock("module", [c, top, c], "+y", kind: "module");
    }

    private static Part RoundSocket(double d)
    {
        var p = new Part($"Round Module Socket {RoundSize(d)}", Medium, "Module sockets",
            $"A standard round socket {RoundSize(d)} across, for round hulls (nacelles, pods): a Round Module Plug of its size fits it. F with a module near fits it; F again takes it off.",
            role: "frame", color: PlateC, group: Group);
        RoundPlate(p, d, Back, PlateTop);
        double c = (d - 1) * 0.5, r = d * 0.5;
        Controls(p, (double z, out double x) => x = c + Math.Sqrt(Math.Max(0, r * r - (z - c) * (z - c))) - 0.004); // (on the side's circle, a little in)
        var lamp = ModuleSockets.LampAt(true, d, d);
        SocketLook.Lamp(p, FaceOf(PlateTop - Drawn), lamp.X, lamp.Z, glow: false); // (on the bolt circle at +x -z, by the side controls: lit by its state, ConstructRender.Sockets)
        SocketLook.Blank(p, FaceOf(PlateTop - Drawn), c, c, BlankTop, BlankDepth, "module", r: r - 0.13 + BlankLap); // (the blanking cover an empty Opening socket shows, 3 mm under the face, its edge under the rim: brief S2)
        RoundBackSockets(p, d, Back, "-y", 2);
        p.Sock("bc", [c, Back, c], "-y", Small); // (the back's middle, so a plate goes centred on a Small mount)
        var area = Math.PI / 4 * d * d;
        p.Stats(Math.Round(area * 85), Math.Round(120 + area * Medium.HealthM2), Medium.Armour, seconds: Math.Min(MostSeconds, Math.Round(3.0 + area, 1)));
        p.Set(("onBreak", "detach"), ("moduleSocket", RoundDims(d)));
        if (RoundPorts(d, Back, "in", "-y") is { Count: > 0 } ports)
            p.Set(("ports", ports)); // (a sized one under a square metre has none)
        return p;
    }

    /// <summary>A Round Module Plug's hole, half its side (m): its solid frame is four bars round a square of this half (SolidRing), so a turret's works pass inside it.</summary>
    public static double PlugHole(double d) => d * 0.5 - FrameW - 0.01;

    private static Part RoundPlug(double d)
    {
        var p = new Part($"Round Module Plug {RoundSize(d)}", Medium, "Module sockets",
            $"The base of a round module {RoundSize(d)} across: weld anything onto it (an engine unit, a pod), then fit it to a Round Module Socket of its size. Its lugs are where arms grip it.",
            role: "frame", color: PlugC, group: Group);
        var segs = Segs(d);
        double c = (d - 1) * 0.5, r = d * 0.5 - Inset;
        double y0 = Back + 0.012, y1 = Back + PlugT; // (its underside 12 mm over its socket: 15 mm over the plate's drawn face, clear of its bolts)
        SolidRing(p, c, c, PlugHole(d), r, y0, y1);
        // The body (its rim a ledge round the top) and the top where parts weld, each a ring round a middle left out on an Opening socket.
        var hole = PlugHole(d);
        p.Add(Ring(c, c, hole, r, y0, y1 - 0.02, PlugC, segs, detail: true));
        p.Add(Mid(Disc(c, c, hole, y0, y1 - 0.02, PlugC, segs, detail: true)));
        p.Add(Ring(c, c, hole, r - 0.06, y1 - 0.02, y1, PlugTopC, segs, detail: true));
        p.Add(Mid(Disc(c, c, hole, y1 - 0.02, y1, PlugTopC, segs, detail: true)));
        // The ledge's bolt circle.
        var bolts = Math.Clamp((int)Math.Round(2 * Math.PI * (r - 0.03) / 0.3 / 4) * 4, 8, MostBolts);
        foreach (var (x, z) in Circle(c, c, r - 0.03, bolts, 180.0 / bolts))
            p.Add(Disc(x, z, 0.013, y1 - 0.02, y1 - 0.008, BoltC, 8, detail: true));
        // The lifting lugs on the ledge at the four quarters (outside the top, so a part as wide as the top stands between them), each with its eye.
        foreach (var (x, z) in Circle(c, c, r - 0.03, 4))
        {
            var alongX = Math.Abs(x - c) > 0.01;
            double hx = alongX ? 0.022 : 0.04, hz = alongX ? 0.04 : 0.022;
            p.Add(Box([x - hx, y1 - 0.02, z - hz], [x + hx, y1 + 0.05, z + hz], LugC));
            p.Add(Box([x - (alongX ? 0.01 : 0.025), y1 + 0.05, z - (alongX ? 0.025 : 0.01)], [x + (alongX ? 0.01 : 0.025), y1 + 0.09, z + (alongX ? 0.025 : 0.01)], BoltC, detail: true));
        }
        // The keying notch on the ledge, matching the plate's (-x -z).
        var k = c - (r - 0.03) * Math.Sqrt(0.5);
        p.Add(Box([k - 0.018, y1 - 0.02, k - 0.018], [k + 0.018, y1 + 0.004, k + 0.018], LugC, detail: true));
        p.Add(Mid(Box([c - 0.03, Back, c - 0.03], [c + 0.03, Back + 0.012, c + 0.03], hidden: true))); // (the socket's solid face: small, as it stands in an Opening's hole; a middle box, so a turret's trunk or an engine's train passes it: ConstructBuild.Blocked)
        p.Sock("module", [c, Back, c], "-y", kind: "module");
        var pitch = RoundPitch(d, 2, 6); // (a kept cell: its top and its Small; the module face, the middle's tc and four on the rim)
        bool Kept(int i, int j) => Inside(d, i, j, 0.25) && i % pitch == 0 && j % pitch == 0;
        for (var i = 0; i < RoundCells(d); i++)
            for (var j = 0; j < RoundCells(d); j++)
            {
                if (Kept(i, j))
                    p.Sock($"top.{i}.{j}", [i, y1, j], "+y");
                for (var a = 0; a < 2 && d <= QuarterSocketsUpTo; a++) // (a bigger plug keeps its cells' sockets only: a part file holds at most 64)
                    for (var b = 0; b < 2; b++)
                        if (Inside(d, i - 0.25 + a * 0.5, j - 0.25 + b * 0.5, 0.12))
                            p.Sock($"t{i}{a}.{j}{b}", [i - 0.25 + a * 0.5, y1, j - 0.25 + b * 0.5], "+y", Small);
            }
        for (var i = 0; i < RoundCells(d); i++)
            for (var j = 0; j < RoundCells(d); j++)
                if (Kept(i, j))
                    p.Sock($"s{i}.{j}", [i, y1, j], "+y", Small);
        if (!(OddWhole(d) && Kept((int)Math.Round(c), (int)Math.Round(c))))
            p.Sock("tc", [Cm(c), y1, Cm(c)], "+y", Small); // (the top's middle where no cell's is, so one part stands centred: an engine's bell)
        // The frame's sockets (an Opening socket: a piston's base on the frame, what it moves through the hole): four round the top ring.
        var k2 = 0;
        foreach (var (x, z) in Circle(c, c, (hole + r - 0.06) * 0.5, 4, 45))
            p.Sock($"r.{k2++}", [Py.Round(x, 3), y1, Py.Round(z, 3)], "+y", Small);
        var area = Math.PI / 4 * d * d;
        p.Stats(Math.Round(area * 60), Math.Round(100 + area * Medium.HealthM2), Medium.Armour, seconds: Math.Min(MostSeconds, Math.Round(3.0 + area, 1)));
        p.Set(("onBreak", "detach"), ("modulePlug", RoundDims(d)));
        if (RoundPorts(d, y1, "out", "+y") is { Count: > 0 } ports)
            p.Set(("ports", ports));
        return p;
    }

    private static Part RoundStand(double d)
    {
        var p = new Part($"Round Module Stand {RoundSize(d)}", Medium, "Module stands",
            $"A round plate {RoundSize(d)} across on a pedestal, 0.9 m up: a round module stands on it, stored (nothing couples), or is built on it as on a bench.",
            role: "frame", color: FrameC, group: Group);
        const double top = 0.42, slab = 0.3;
        var segs = Segs(d);
        double c = (d - 1) * 0.5, r = d * 0.5;
        RoundPlate(p, d, slab, top);
        // The pedestal: a foot disc on the floor, a column and four ribs under the plate.
        var col = 0.1 + 0.06 * d;
        SolidDisc(p, c, c, r - 0.08, Back, Back + 0.05);
        SolidDisc(p, c, c, col, Back + 0.05, slab);
        p.Add(Disc(c, c, r - 0.08, Back, Back + 0.05, FrameC, segs, detail: true));
        p.Add(Disc(c, c, col, Back + 0.05, slab, FrameC, 20, detail: true));
        foreach (var (x, z) in Circle(c, c, (col + r - 0.14) * 0.5, 4))
        {
            var alongX = Math.Abs(x - c) > 0.01;
            double half = (r - 0.14 - col) * 0.5 + 0.02;
            p.Add(alongX
                ? Box([x - half, Back + 0.05, z - 0.02], [x + half, slab - 0.003, z + 0.02], FrameC)
                : Box([x - 0.02, Back + 0.05, z - half], [x + 0.02, slab - 0.003, z + half], FrameC));
        }
        // The anchor bolts round the foot.
        foreach (var (x, z) in Circle(c, c, r - 0.12, 8, 22.5))
            p.Add(Disc(x, z, 0.018, Back + 0.04, Back + 0.065, BoltC, 8, detail: true));
        RoundBackSockets(p, d, Back, "-y", 0); // (its feet: on a Medium or a Small floor)
        var area = Math.PI / 4 * d * d;
        p.Stats(Math.Round(area * 110), Math.Round(120 + area * Medium.HealthM2), Medium.Armour, seconds: Math.Min(MostSeconds, Math.Round(3.0 + area, 1)));
        p.Set(("moduleSocket", Whole(d) ? Kw(("w", (int)Math.Round(d)), ("l", (int)Math.Round(d)), ("stand", true), ("round", true))
            : Kw(("w", (int)Math.Round(d * 10)), ("l", (int)Math.Round(d * 10)), ("stand", true), ("round", true), ("fine", true))));
        return p;
    }

    private static List<(string, Part)> RoundParts()
    {
        var parts = new List<(string, Part)>();
        foreach (var d in RoundSizes)
        {
            parts.Add(("", RoundSocket(d)));
            parts.Add(("", RoundPlug(d)));
            parts.Add(("", RoundStand(d)));
        }
        return parts;
    }

    /// <summary>
    /// A round footprint's <c>"moduleSocket"</c> / <c>"modulePlug"</c>: its diameter in whole metres, or in 10 cm steps with <c>"fine": true</c>
    /// (sized round sockets, the Dynamic Engine, Sean 2026-12-06: as the square ones, ModuleSockets.Parse). The keys' order is the files'.
    /// </summary>
    private static PyDict RoundDims(double d) =>
        Whole(d) ? Kw(("w", (int)Math.Round(d)), ("l", (int)Math.Round(d)), ("round", true))
            : Kw(("w", (int)Math.Round(d * 10)), ("l", (int)Math.Round(d * 10)), ("round", true), ("fine", true));

    /// <summary>
    /// A sized Round Module Socket, Plug or Stand (the Dynamic Engine, Sean 2026-12-06: an engine socket of any diameter): the same part the
    /// four files are, <paramref name="d"/> metres across (10 cm steps), as a part file's text for ConstructParts.Parse (the game's Pressed.cs
    /// makes it at run time and names it by its key, as it does a square sized socket).
    /// </summary>
    public static string SizedRoundText(ModPart kind, bool stand, double d)
    {
        var p = kind == ModPart.Plug ? RoundPlug(d) : stand ? RoundStand(d) : RoundSocket(d);
        return PyJson.Dumps(p.Json());
    }
}
