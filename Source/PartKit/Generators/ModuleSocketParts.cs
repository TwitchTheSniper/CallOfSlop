using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The module socket standard's parts (docs/sandbox/design/module-sockets.md 2 and 14.1): Constructs/Parts/Modules.
///
/// A Module Socket W x L is a Medium-class plate of a whole-metre footprint (W along x, L along z, its origin the middle of its
/// first metre cell) whose back carries Medium sockets at each metre cell and Small ones on a 0.5 m grid, so it bolts onto
/// Small and Medium hulls; its face carries one "module" socket in the footprint's middle, which takes only a Module Plug of
/// the same footprint. The bolts round its rim (every 0.5 m) and the hazard rim are the look that says "standard socket".
/// A Module Plug W x L is the module's base: a plate 5 mm inside the footprint (no coplanar sides) with its "module" socket under
/// it and a grid of sockets on top to weld anything onto, and a lifting lug at each corner. Its underside sits 15 mm over the plate's
/// drawn face (z-fighting rule). A Module Stand W x L is a plate on a frame, 0.9 m off the floor: a module on it is stored or
/// built (a bench), and nothing couples.
/// </summary>
public sealed partial class ModuleSocketParts : IPartGenerator
{
    public string Name => "module_sockets";

    private const string Out = "Constructs/Parts/Modules";
    private const string Group = "Ship Modules";
    private const string PlateC = "#3d444c", RimC = SocketLook.Flange, BoltC = SocketLook.Bolt, PlugC = SocketLook.Hazard, PlugTopC = "#5a6168", LugC = "#2b2f34", FrameC = "#4a525b";

    private static readonly (int W, int L)[] Sizes = [(1, 1), (1, 2), (1, 3), (2, 2), (2, 3), (3, 3)];

    private const double Back = -0.5; // a plate's back (the bottom of its first cell)
    private const double PlateTop = -0.38; // the plate's face, where its "module" socket is
    private const double Drawn = 0.003; // the drawn face stands this far under the socket (the plug's 3 mm over it)
    private const double PlugT = 0.1; // the plug's thickness
    private const double Inset = 0.005; // the plug stands this far inside the footprint

    private static string Size(int w, int l) => $"{w}x{l}";

    private static string Size(double w, double l) => $"{Fmt(w)}x{Fmt(l)}";

    private const double BlankTop = -0.003, BlankDepth = 0.012, BlankLap = 0.01; // an empty Opening socket's blanking cover: its top 3 mm under the drawn face, its edge 1 cm in under the rim, so no gap shows round it (SocketLook.Blank)
    private const double FrameW = 0.12; // a plate's or plug's frame round the hole it shows in an Opening socket (the hazard rim's width)

    /// <summary>A box inside the frame (<c>"middle"</c>): left undrawn while the plate is an Opening socket, or the plug is on one (ModuleSockets.FrameLook).</summary>
    private static PyDict? Mid(PyDict? b)
    {
        b!["middle"] = true;
        return b;
    }

    /// <summary>A slab from (x0, z0) to (x1, z1), y0 to y1, as a frame <see cref="FrameW"/> wide round its footprint's edge (ex0..ex1, ez0..ez1) and a middle.</summary>
    private static void FramedSlab(Part p, double x0, double x1, double z0, double z1, double y0, double y1, double ex0, double ex1, double ez0, double ez1, string colour)
    {
        double ix0 = ex0 + FrameW, ix1 = ex1 - FrameW, iz0 = ez0 + FrameW, iz1 = ez1 - FrameW;
        p.Add(Box([x0, y0, z0], [x1, y1, iz0], colour));
        p.Add(Box([x0, y0, iz1], [x1, y1, z1], colour));
        p.Add(Box([x0, y0, iz0], [ix0, y1, iz1], colour));
        p.Add(Box([ix1, y0, iz0], [x1, y1, iz1], colour));
        p.Add(Mid(Box([ix0, y0, iz0], [ix1, y1, iz1], colour, detail: true))); // (drawn only: the hole an Opening shows lets things through; what is behind carries the rest)
    }

    /// <summary>
    /// The pipe couplings (module-sockets.md 2.5; the table's "couplings"): where each stands in the footprint's 0..1 square, the fluid, and
    /// the smallest area that has it. The plate takes a pipe in at its back; the plug's port of the same name gives it out of its top
    /// (ModuleSockets.PassThrough): the pass-through. Coolant is carried and does nothing yet.
    /// </summary>
    private static readonly (string Name, string Fluid, double U, double V, int Area)[] Pipes =
        [("Fuel A", "fuel", 0.85, 0.15, 1), ("Fuel B", "fuel", 0.15, 0.85, 4), ("Coolant A", "coolant", 0.85, 0.5, 4), ("Coolant B", "coolant", 0.15, 0.5, 9)];

    private static List<object?> PipePorts(double w, double l, double y, string dir, string face)
    {
        var list = Py.L();
        foreach (var c in Pipes)
        {
            if (w * l < c.Area)
                continue;
            var at = Py.L(Py.Round(-0.5 + c.U * w, 3), y, Py.Round(-0.5 + c.V * l, 3));
            var port = c.Fluid == "coolant"
                ? Kw(("name", c.Name), ("type", "pipe"), ("dir", dir), ("fluid", c.Fluid), ("at", at), ("face", face), ("noEffect", true))
                : Kw(("name", c.Name), ("type", "pipe"), ("dir", dir), ("fluid", c.Fluid), ("at", at), ("face", face));
            list.Add(port);
        }
        // Ammo and chutes (phase 3): after the pipes; each type counts its own port bytes, so the pipes' stay as they were.
        foreach (var c in Others)
        {
            if (w * l < c.Area)
                continue;
            list.Add(Kw(("name", c.Name), ("type", c.Type), ("dir", dir), ("at", Py.L(Py.Round(-0.5 + c.U * w, 3), y, Py.Round(-0.5 + c.V * l, 3))), ("face", face)));
        }
        return list;
    }

    /// <summary>The ammo feed and the chutes (module-sockets.md 2.5): Ammo A at every size (a 1x1 turret module is fed too), Chute A from 2x2, Chute B at 3x3.</summary>
    private static readonly (string Name, string Type, double U, double V, int Area)[] Others =
        [("Ammo A", "feed", 0.5, 0.15, 1), ("Chute A", "chute", 0.5, 0.85, 4), ("Chute B", "chute", 0.85, 0.85, 9)];

    /// <summary>
    /// Where a footprint's grid of sockets goes (a plate's back, a plug's top): Medium ones at whole metre cells <see cref="Pitch"/> metres
    /// apart (the cells that fit wholly inside it), and with <see cref="Smalls"/> Small ones on the 0.5 m grid inside it. A part file has at
    /// most 64 sockets, so a big footprint drops the Small grid, then widens the Medium pitch (sized sockets, 2026-12-02); the six file
    /// sizes keep every socket at a 1 m pitch, as before.
    /// </summary>
    private readonly record struct Grid(double W, double L, int Pitch, bool Smalls)
    {
        public int Mediums => Along(W) * Along(L);
        public int SmallCount => Smalls ? Halves(W) * Halves(L) : 0;
        private int Along(double n) => n < 1 - 1e-9 ? 0 : (int)Math.Floor((n - 1) / Pitch + 1e-9) + 1;
        public static int Halves(double n) => (int)Math.Floor(n * 2 + 1e-9);
        public int Cells(double n) => (int)Math.Ceiling(n - 1e-9);
        public bool Medium(int i, int j) => i % Pitch == 0 && j % Pitch == 0 && i <= W - 1 + 1e-9 && j <= L - 1 + 1e-9;
        public bool Small(int k, int m) => Smalls && k < Halves(W) && m < Halves(L);
    }

    /// <summary>The grid for a footprint whose part has <paramref name="total"/>(Mediums, Smalls) sockets in all.</summary>
    private static Grid GridOf(double w, double l, Func<Grid, int> total)
    {
        for (var pitch = 1; ; pitch *= 2)
        {
            var g = new Grid(w, l, pitch, true);
            if (total(g) <= MaxPartSockets)
                return g;
            g = g with { Smalls = false };
            if (g.Mediums > 0 && total(g) <= MaxPartSockets)
                return g;
        }
    }

    private const double MostSeconds = 60; // (a part's attach seconds, at most: a big sized plate)
    private const int MaxPartSockets = 64; // (a part kit part's sockets: Part.Json)

    /// <summary>The back's sockets: Medium at each metre cell, Small on the 0.5 m grid inside each (as many as <paramref name="g"/> keeps).</summary>
    private static void BackSockets(Part p, Grid g, double y, string dir)
    {
        for (var i = 0; i < g.Cells(g.W); i++)
            for (var j = 0; j < g.Cells(g.L); j++)
            {
                if (g.Medium(i, j))
                    p.Sock($"back.{i}.{j}", [i, y, j], dir);
                for (var a = 0; a < 2; a++)
                    for (var b = 0; b < 2; b++)
                        if (g.Small(i * 2 + a, j * 2 + b))
                            p.Sock($"b{i}{a}.{j}{b}", [i - 0.25 + a * 0.5, y, j - 0.25 + b * 0.5], dir, Small);
            }
    }

    /// <summary>A length to the centimetre (a sized footprint's middle: socket offsets are whole centimetres).</summary>
    private static double Cm(double v) => Math.Round(v * 100, MidpointRounding.AwayFromZero) / 100;

    /// <summary>
    /// The bolts round a plate's rim, every 0.5 m (wider on a big plate: at most 48), standing on its drawn face (detail): round, sized by
    /// the plate's span (SocketLook), none where an index tick, a size pip or the lamp stands.
    /// </summary>
    private static void Bolts(Part p, SocketLook.Face f, double w, double l, List<(double U, double V)> clear)
    {
        double x0 = -0.5 + BoltIn, x1 = w - 0.5 - BoltIn, z0 = -0.5 + BoltIn, z1 = l - 0.5 - BoltIn;
        var r = SocketLook.BoltR(Math.Min(w, l));
        void Bolt(double x, double z)
        {
            if (!SocketLook.Near(x, z, clear, r + 0.03))
                SocketLook.BoltAt(p, f, x, z, r); // (6 mm over the face: under the plug, which stands 15 mm over it)
        }
        var pitch = 0.5;
        int Segs(double n) => Math.Max(1, (int)Math.Round(n / pitch, MidpointRounding.AwayFromZero));
        while (2 * (Segs(w) + 1) + 2 * (Segs(l) - 1) > 48)
            pitch *= 2;
        int nw = Segs(w), nl = Segs(l);
        for (var k = 0; k <= nw; k++)
        {
            var x = x0 + (x1 - x0) * k / nw;
            Bolt(x, z0);
            Bolt(x, z1);
        }
        for (var k = 1; k < nl; k++)
        {
            var z = z0 + (z1 - z0) * k / nl;
            Bolt(x0, z);
            Bolt(x1, z);
        }
    }

    private const double BoltIn = 0.06; // the bolt row's middle, in from the plate's edge
    private const double LineIn = 0.1; // the hazard line's middle, in from the edge (inside the frame's 12 cm)

    /// <summary>A plate's face (+y) for the socket kit: u along x, v along z, h over the drawn face at <paramref name="face"/>.</summary>
    private static SocketLook.Face FaceOf(double face) => new((u, v, h) => [u, face + h, v], "+y");

    /// <summary>
    /// The plate itself: its slab from <paramref name="y0"/> up to the drawn face, the dark flange rim with the kit's hazard line and four
    /// index ticks, the size pips at the keyed corner (a pip a whole metre: W along the -z edge, L along the -x edge when it differs), the
    /// bolts, the keying notch and the pad under its socket.
    /// </summary>
    private static void Plate(Part p, double w, double l, double y0, double top)
    {
        var face = top - Drawn;
        FramedSlab(p, -0.5, w - 0.5, -0.5, l - 0.5, y0, face - 0.016, -0.5, w - 0.5, -0.5, l - 0.5, PlateC); // (its middle left out in an Opening socket: a frame)
        // The face: a dark flange rim round a plain middle, one slab high.
        p.Add(Mid(Box([-0.5 + 0.12, face - 0.016, -0.5 + 0.12], [w - 0.5 - 0.12, face, l - 0.5 - 0.12], PlateC, detail: true)));
        p.Add(Box([-0.5 + 0.004, face - 0.016, -0.5 + 0.004], [w - 0.5 - 0.004, face, -0.5 + 0.12], RimC));
        p.Add(Box([-0.5 + 0.004, face - 0.016, l - 0.5 - 0.12], [w - 0.5 - 0.004, face, l - 0.5 - 0.004], RimC));
        p.Add(Box([-0.5 + 0.004, face - 0.016, -0.5 + 0.12], [-0.5 + 0.12, face, l - 0.5 - 0.12], RimC));
        p.Add(Box([w - 0.5 - 0.12, face - 0.016, -0.5 + 0.12], [w - 0.5 - 0.004, face, l - 0.5 - 0.12], RimC));
        var f = FaceOf(face);
        double lx0 = -0.5 + LineIn, lx1 = w - 0.5 - LineIn, lz0 = -0.5 + LineIn, lz1 = l - 0.5 - LineIn;
        SocketLook.LineRect(p, f, lx0, lx1, lz0, lz1);
        // The index ticks across the line at each side's middle, reaching out over the bolt row's line.
        double mx = Cm((w - 1) * 0.5), mz = Cm((l - 1) * 0.5);
        var clear = new List<(double U, double V)> { (mx, lz0), (mx, lz1), (lx0, mz), (lx1, mz) };
        SocketLook.Tick(p, f, mx, lz0, 0, -1, 0.01, Math.Max(w, l));
        SocketLook.Tick(p, f, mx, lz1, 0, 1, 0.01, Math.Max(w, l));
        SocketLook.Tick(p, f, lx0, mz, -1, 0, 0.01, Math.Max(w, l));
        SocketLook.Tick(p, f, lx1, mz, 1, 0, 0.01, Math.Max(w, l));
        // The size pips on the bolt row from the keyed (-x -z) corner: W's along -z, L's along -x when it is another size.
        var (fw, ow) = SocketLook.Tally(w);
        clear.AddRange(SocketLook.Pips(p, f, -0.5 + PipFrom, -0.5 + BoltIn, 1, 0, fw, ow));
        if (Math.Abs(w - l) > 1e-6)
        {
            var (fl, ol) = SocketLook.Tally(l);
            clear.AddRange(SocketLook.Pips(p, f, -0.5 + BoltIn, -0.5 + PipFrom, 0, 1, fl, ol));
        }
        Bolts(p, f, w, l, clear);
        // The keying notch: a dark corner block (a keyed socket takes its module with the notched corners together).
        p.Add(Mid(Box([-0.5 + 0.13, face - 0.01, -0.5 + 0.13], [-0.5 + 0.25, face + 0.006, -0.5 + 0.25], LugC, detail: true)));
        double cx = Cm((w - 1) * 0.5), cz = Cm((l - 1) * 0.5);
        p.Add(Box([cx - 0.03, top - 0.012, cz - 0.03], [cx + 0.03, top, cz + 0.03], hidden: true)); // (the socket's solid face; never drawn: small, as it stands in an Opening's hole)
        p.Sock("module", [cx, top, cz], "+y", kind: "module");
    }

    private const double PipFrom = 0.13; // where a plate's pip row starts, from its keyed corner along the bolt row (clear of the corner bolt)

    private static Part Socket(double w, double l)
    {
        var p = new Part($"Module Socket {Size(w, l)}", Medium, "Module sockets",
            $"A standard {Size(w, l)} m socket: a Module Plug of its size fits it. F with a module near fits it; F again takes it off.",
            role: "frame", color: PlateC, group: Group);
        Plate(p, w, l, Back, PlateTop);
        Controls(p, (z, out x) => x = w - 0.5);
        var lamp = ModuleSockets.LampAt(false, w, l);
        SocketLook.Lamp(p, FaceOf(PlateTop - Drawn), lamp.X, lamp.Z, glow: false); // (on the frame at the +x end, the -z side, by the side controls: lit by its state, ConstructRender.Sockets)
        SocketLook.Blank(p, FaceOf(PlateTop - Drawn), Cm((w - 1) * 0.5), Cm((l - 1) * 0.5), BlankTop, BlankDepth, "module", w: w - 2 * (FrameW - BlankLap), l: l - 2 * (FrameW - BlankLap)); // (the blanking cover an empty Opening socket shows, 3 mm under the face, its edge under the rim: brief S2)
        BackSockets(p, GridOf(w, l, g => 2 + g.Mediums + g.SmallCount), Back, "-y");
        p.Sock("bc", [Cm((w - 1) * 0.5), Back, Cm((l - 1) * 0.5)], "-y", Small); // (phase 6: the back's middle, so a plate goes centred on a Small mount: after every older socket)
        var area = w * l;
        p.Stats(area * 85, 120 + area * Medium.HealthM2, Medium.Armour, seconds: Math.Min(MostSeconds, 3.0 + area));
        p.Set(("onBreak", "detach"), ("moduleSocket", Dims(w, l)), ("ports", PipePorts(w, l, Back, "in", "-y")));
        return p;
    }

    private const string ButtonC = "#c8372d";

    private delegate void SideAt(double z, out double x);

    /// <summary>
    /// The frame's controls on the plate's +x side, its -z end (Sean 2026-11-21; ModuleSockets.ControlAt, where F finds them): the eject
    /// button, a red cap in a dark housing, and the lock slider's dark track (its knob is drawn by its state, ConstructRender.Sockets). They
    /// stand out of the side a little (detail: drawn only, nothing collides with them).
    /// </summary>
    private static void Controls(Part p, SideAt side)
    {
        double y = ModuleSockets.CtlY;
        side(-0.5 + ModuleSockets.EjectZ, out var bx);
        var bz = -0.5 + ModuleSockets.EjectZ;
        p.Add(Box([bx - 0.004, y - 0.034, bz - 0.034], [bx + 0.01, y + 0.034, bz + 0.034], LugC, detail: true));
        p.Add(Box([bx + 0.008, y - 0.022, bz - 0.022], [bx + 0.02, y + 0.022, bz + 0.022], ButtonC, detail: true));
        // The track: short pieces along the side (a round plate's side curves).
        const int pieces = 4;
        for (var k = 0; k < pieces; k++)
        {
            double z0 = -0.5 + ModuleSockets.LockZ0 - 0.02 + (ModuleSockets.LockZ1 - ModuleSockets.LockZ0 + 0.04) * k / pieces;
            double z1 = -0.5 + ModuleSockets.LockZ0 - 0.02 + (ModuleSockets.LockZ1 - ModuleSockets.LockZ0 + 0.04) * (k + 1) / pieces;
            side((z0 + z1) * 0.5, out var tx);
            p.Add(Box([tx - 0.006, y - 0.016 - 0.001 * k, z0], [tx + 0.007 + 0.001 * (k & 1), y + 0.016 + 0.001 * k, z1 - 0.002], LugC, detail: true));
        }
    }

    private static Part Plug(double w, double l)
    {
        var p = new Part($"Module Plug {Size(w, l)}", Medium, "Module sockets",
            $"The base of a {Size(w, l)} m module: weld anything onto it, then fit it to a Module Socket of its size. Its lugs are where arms grip it.",
            role: "frame", color: PlugC, group: Group);
        double y0 = Back + 0.012, y1 = Back + PlugT; // (its underside 12 mm over its socket: 15 mm over the plate's drawn face, clear of its bolts)
        double x0 = -0.5 + Inset, x1 = w - 0.5 - Inset, z0 = -0.5 + Inset, z1 = l - 0.5 - Inset;
        FramedSlab(p, x0, x1, z0, z1, y0, y1 - 0.02, -0.5, w - 0.5, -0.5, l - 0.5, PlugC); // (a frame on an Opening socket, so the module passes back through it)
        FramedSlab(p, x0 + 0.03, x1 - 0.03, z0 + 0.03, z1 - 0.03, y1 - 0.02, y1, -0.5, w - 0.5, -0.5, l - 0.5, PlugTopC);
        double cx = Cm((w - 1) * 0.5), cz = Cm((l - 1) * 0.5);
        p.Add(Box([cx - 0.03, Back, cz - 0.03], [cx + 0.03, Back + 0.012, cz + 0.03], hidden: true)); // (the socket's solid face: small, as it stands in an Opening's hole)
        // The lifting lugs: a block at each corner with an eye over it (inside the footprint, so never out of the room).
        // (each 7.5 cm square, 1 cm in from the plug's edge: a part 1.8 m across, as a Zero Day Reactor, stands between a 2x2 plug's lugs)
        foreach (var (lx, lz) in new[] { (x0 + 0.01, z0 + 0.01), (x1 - 0.085, z0 + 0.01), (x0 + 0.01, z1 - 0.085), (x1 - 0.085, z1 - 0.085) })
        {
            p.Add(Box([lx, y1, lz], [lx + 0.075, y1 + 0.06, lz + 0.075], LugC));
            p.Add(Box([lx + 0.02, y1 + 0.06, lz + 0.025], [lx + 0.055, y1 + 0.1, lz + 0.05], BoltC, detail: true));
        }
        // The keying notch, matching the plate's corner.
        p.Add(Mid(Box([-0.5 + 0.13, y1 - 0.02, -0.5 + 0.13], [-0.5 + 0.25, y1 + 0.004, -0.5 + 0.25], LugC, detail: true)));
        p.Sock("module", [cx, Back, cz], "-y", kind: "module");
        var g = GridOf(w, l, g => 1 + g.Mediums + g.SmallCount + (g.Smalls ? g.Mediums : 0) + 1 + 4);
        for (var i = 0; i < g.Cells(w); i++)
            for (var j = 0; j < g.Cells(l); j++)
            {
                if (g.Medium(i, j))
                    p.Sock($"top.{i}.{j}", [i, y1, j], "+y");
                for (var a = 0; a < 2; a++)
                    for (var b = 0; b < 2; b++)
                        if (g.Small(i * 2 + a, j * 2 + b))
                            p.Sock($"t{i}{a}.{j}{b}", [i - 0.25 + a * 0.5, y1, j - 0.25 + b * 0.5], "+y", Small);
            }
        // A Small part in each cell's middle (one 0.5 m wide clears the corner lugs): after every older socket, since saves keep links by socket index.
        for (var i = 0; g.Smalls && i < g.Cells(w); i++)
            for (var j = 0; j < g.Cells(l); j++)
                if (g.Medium(i, j))
                    p.Sock($"s{i}.{j}", [i, y1, j], "+y", Small);
        if (!(g.Smalls && g.Pitch == 1 && OddWhole(w) && OddWhole(l)))
            p.Sock("tc", [Cm((w - 1) * 0.5), y1, Cm((l - 1) * 0.5)], "+y", Small); // (phase 6: the top's middle where no cell's is, so one part stands centred: last)
        RimSockets(p, w, l, y1);
        var area = w * l;
        p.Stats(area * 60, 100 + area * Medium.HealthM2, Medium.Armour, seconds: Math.Min(MostSeconds, 3.0 + area));
        p.Set(("onBreak", "detach"), ("modulePlug", Dims(w, l)), ("ports", PipePorts(w, l, y1, "out", "+y")));
        return p;
    }

    /// <summary>
    /// Small sockets on a plug's frame (Sean 2026-11-21, the Opening style): the middle of its rim on each side, so a part such as a piston's
    /// base stands on the frame while what it moves passes through the hole. After every older socket (saves keep links by index).
    /// </summary>
    private static void RimSockets(Part p, double w, double l, double y)
    {
        double e = FrameW * 0.5, cx = Cm((w - 1) * 0.5), cz = Cm((l - 1) * 0.5);
        p.Sock("rz0", [cx, y, -0.5 + e], "+y", Small);
        p.Sock("rz1", [cx, y, l - 0.5 - e], "+y", Small);
        p.Sock("rx0", [-0.5 + e, y, cz], "+y", Small);
        p.Sock("rx1", [w - 0.5 - e, y, cz], "+y", Small);
    }

    private static Part Stand(double w, double l)
    {
        var p = new Part($"Module Stand {Size(w, l)}", Medium, "Module stands",
            $"A {Size(w, l)} m plate on a frame, 0.9 m up: a module stands on it, stored (nothing couples), or is built on it as on a bench.",
            role: "frame", color: FrameC, group: Group);
        const double top = 0.42, slab = 0.3;
        Plate(p, w, l, slab, top);
        // The frame: a leg at each corner and a foot rail round the floor.
        foreach (var (lx, lz) in new[] { (-0.5, -0.5), (w - 0.5 - 0.1, -0.5), (-0.5, l - 0.5 - 0.1), (w - 0.5 - 0.1, l - 0.5 - 0.1) })
            p.Add(Box([lx + 0.01, Back, lz + 0.01], [lx + 0.09, slab, lz + 0.09], FrameC));
        p.Add(Box([-0.5 + 0.1, Back, -0.5 + 0.02], [w - 0.5 - 0.1, Back + 0.08, -0.5 + 0.08], FrameC));
        p.Add(Box([-0.5 + 0.1, Back, l - 0.5 - 0.08], [w - 0.5 - 0.1, Back + 0.08, l - 0.5 - 0.02], FrameC));
        BackSockets(p, GridOf(w, l, g => 1 + g.Mediums + g.SmallCount), Back, "-y"); // (its feet: on a Medium or a Small floor)
        var area = w * l;
        p.Stats(area * 110, 120 + area * Medium.HealthM2, Medium.Armour, seconds: Math.Min(MostSeconds, 3.0 + area));
        p.Set(("moduleSocket", Dims(w, l).Update(("stand", true))));
        return p;
    }

    /// <summary>Is n a whole odd number of metres?</summary>
    private static bool OddWhole(double n) => Math.Abs(n - Math.Round(n)) < 1e-9 && (int)Math.Round(n) % 2 == 1;

    /// <summary>
    /// A footprint's <c>"moduleSocket"</c> / <c>"modulePlug"</c> sides: whole metres, or 10 cm steps with <c>"fine": true</c> when a side
    /// isn't a whole metre (sized sockets, Sean 2026-12-02: ModuleSockets.Parse).
    /// </summary>
    private static PyDict Dims(double w, double l) =>
        Whole(w) && Whole(l)
            ? Kw(("w", (int)Math.Round(w)), ("l", (int)Math.Round(l)))
            : Kw(("w", (int)Math.Round(w * 10)), ("l", (int)Math.Round(l * 10)), ("fine", true));

    private static bool Whole(double n) => Math.Abs(n - Math.Round(n)) < 1e-9;

    /// <summary>
    /// A sized Module Socket, Plug or Stand (Sean 2026-12-02: sockets pressed from sized plate stock, docs/sandbox/design/module-sockets.md
    /// 2.1): the same part the six file sizes are, at <paramref name="w"/> x <paramref name="l"/> metres (10 cm steps), as a part file's
    /// text for ConstructParts.Parse (the game's Pressed.cs makes it at run time and names it by its key).
    /// </summary>
    public static string SizedText(ModPart kind, bool stand, double w, double l)
    {
        var p = kind == ModPart.Plug ? Plug(w, l) : stand ? Stand(w, l) : Socket(w, l);
        return PyJson.Dumps(p.Json());
    }

    public void Make(PartOutput o)
    {
        var parts = new List<(string, Part)>();
        foreach (var (w, l) in Sizes)
        {
            parts.Add(("", Socket(w, l)));
            parts.Add(("", Plug(w, l)));
            parts.Add(("", Stand(w, l)));
        }
        WriteParts(o, Out, parts);
        // (the Module Fitter S went, 2026-11-24: the Kit Module Fitter preset stands for it; its folder Fitters is empty)
        WriteParts(o, Out + "/Round", RoundParts()); // (round sockets, Sean 2026-11-21: their own folder, rows at the Assembling tail's end)
        foreach (var a in Adapters)
            o.File($"Constructs/Blueprints/ModuleAdapter{Size(a.W, a.L)}to{Size(a.SW, a.SL)}.json", AdapterText(a));
        foreach (var m in Shipped)
            o.File($"Constructs/Blueprints/Module{m.File}.json", ShippedText(m));
    }

    /// <summary>
    /// The shipped module designs (module-sockets.md 9 and 10, phase 5): a plug of a size with stock parts welded on, one or two of
    /// each kind, so faction choice (ModuleChoice) has candidates with trade-offs to weigh and players have modules to buy and fit.
    /// Each part is (name, the plug's socket, its own socket). Later: --gen-module's faction-styled designs.
    /// </summary>
    private static readonly (string File, string Name, int W, int L, string Primary, string[] Tags, string About, (string Part, string On, string By)[] Parts)[] Shipped =
    [
        ("Rcs1x1", "Module RCS 1x1", 1, 1, "engine", ["engine"], "one RCS Thruster: a small push, a small draw", [("RCS Thruster", "s0.0", "base")]),
        ("RcsQuad2x2", "Module RCS Quad 2x2", 2, 2, "engine", ["engine"], "four RCS Thrusters: four times the push and the mass", [("RCS Thruster", "s0.0", "base"), ("RCS Thruster", "s1.0", "base"), ("RCS Thruster", "s0.1", "base"), ("RCS Thruster", "s1.1", "base")]),
        ("Gun1x1", "Module Gun 1x1", 1, 1, "turret", ["turret"], "an AA Gun: feed it through the socket's Ammo A", [("AA Gun", "s0.0", "bottom")]),
        ("TwinGun2x2", "Module Twin Gun 2x2", 2, 2, "turret", ["turret"], "two AA Guns side by side", [("AA Gun", "s0.1", "bottom"), ("AA Gun", "s1.1", "bottom")]), // (side by side on the back row, their barrels out over the front one: Neon's look review, step 6)
        ("Tank1x1", "Module Tank 1x1", 1, 1, "cargo", ["cargo"], "a Fuel Tank", [("Fuel Tank", "s0.0", "-y")]),
        ("Battery1x1", "Module Battery 1x1", 1, 1, "power-store", ["power-store"], "a Battery", [("Battery", "s0.0", "-y")]),
        ("Reactor3x3", "Module Reactor 3x3", 3, 3, "reactor", ["reactor"], "a Magpie Power Plant: 400 kW", [("Magpie Power Plant", "s1.1", "bottom")]),
        ("BigReactor3x3", "Module Big Reactor 3x3", 3, 3, "reactor", ["reactor"], "a Zero Day Reactor: 3 MW, heavy", [("Zero Day Reactor", "s1.1", "bottom")]),
    ];

    /// <summary>A plug's Small socket in its top's middle: a cell's middle when both sides are odd, else "tc".</summary>
    public static string CentreTop(int w, int l) => w % 2 == 1 && l % 2 == 1 ? $"s{w / 2}.{l / 2}" : "tc";

    /// <summary>
    /// A module design's blueprint text for another generator (the ships' retrofits, module-sockets.md 11): a plug of W x L, then each
    /// part (name, the step it goes on, that step's socket, its own socket, spin), the plug being step 0.
    /// </summary>
    public static string DesignText(string name, int w, int l, string primary, string[] tags, string about, string by, (string Part, int On, string Socket, string By, int Spin)[] parts)
    {
        var steps = new List<string> { $"    {{ \"part\": \"Module Plug {Size(w, l)}\" }}" };
        foreach (var (part, on, sock, own, spin) in parts)
            steps.Add($"    {{ \"part\": \"{part}\", \"on\": {on}, \"socket\": \"{sock}\", \"by\": \"{own}\"{(spin != 0 ? $", \"spin\": {spin}" : "")} }}");
        return "{\n" +
            "  \"format\": \"call-of-slop-construct-blueprint/1\",\n" +
            $"  \"name\": \"{name}\",\n" +
            $"  \"description\": \"A {Size(w, l)} module: {about}. Written by the part kit ({by}).\",\n" +
            $"  \"module\": {{ \"w\": {w}, \"l\": {l}, \"primary\": \"{primary}\", \"tags\": [{string.Join(", ", tags.Select(t => $"\"{t}\""))}] }},\n" +
            "  \"steps\": [\n" + string.Join(",\n", steps) + "\n  ]\n" +
            "}\n";
    }

    private static string ShippedText((string File, string Name, int W, int L, string Primary, string[] Tags, string About, (string Part, string On, string By)[] Parts) m)
    {
        var steps = new List<string> { $"    {{ \"part\": \"Module Plug {Size(m.W, m.L)}\" }}" };
        foreach (var (part, on, by) in m.Parts)
            steps.Add($"    {{ \"part\": \"{part}\", \"on\": 0, \"socket\": \"{on}\", \"by\": \"{by}\" }}");
        return "{\n" +
            "  \"format\": \"call-of-slop-construct-blueprint/1\",\n" +
            $"  \"name\": \"{m.Name}\",\n" +
            $"  \"description\": \"A {Size(m.W, m.L)} module: {m.About}. Written by the part kit (module_sockets).\",\n" +
            $"  \"module\": {{ \"w\": {m.W}, \"l\": {m.L}, \"primary\": \"{m.Primary}\", \"tags\": [{string.Join(", ", m.Tags.Select(t => $"\"{t}\""))}] }},\n" +
            "  \"steps\": [\n" + string.Join(",\n", steps) + "\n  ]\n" +
            "}\n";
    }

    /// <summary>
    /// The shipped adapters (module-sockets.md 4.4): a plug of one size with a Module Socket of a smaller one on its top, so a small
    /// module goes in a bigger socket. Each is a module blueprint: the plug, then the plate on the plug's Small grid where its middle
    /// lands on the plug's (<c>Plug</c> the plug's top socket, <c>By</c> the plate's back one).
    /// </summary>
    private static readonly (int W, int L, int SW, int SL, string Plug, string By)[] Adapters =
        [(2, 2, 1, 1, "t01.01", "b00.00"), (2, 2, 1, 2, "t01.00", "b00.00"), (3, 3, 1, 1, "t10.10", "b00.00"), (3, 3, 2, 2, "t01.01", "b00.00")];

    private static string AdapterText((int W, int L, int SW, int SL, string Plug, string By) a) =>
        "{\n" +
        "  \"format\": \"call-of-slop-construct-blueprint/1\",\n" +
        $"  \"name\": \"Module Adapter {Size(a.W, a.L)} to {Size(a.SW, a.SL)}\",\n" +
        $"  \"description\": \"A {Size(a.W, a.L)} module whose top is a {Size(a.SW, a.SL)} Module Socket: fit it, then fit a {Size(a.SW, a.SL)} module on it. Written by the part kit (module_sockets).\",\n" +
        $"  \"module\": {{ \"w\": {a.W}, \"l\": {a.L}, \"primary\": \"utility\", \"tags\": [\"utility\"] }},\n" +
        "  \"steps\": [\n" +
        $"    {{ \"part\": \"Module Plug {Size(a.W, a.L)}\" }},\n" +
        $"    {{ \"part\": \"Module Socket {Size(a.SW, a.SL)}\", \"on\": 0, \"socket\": \"{a.Plug}\", \"by\": \"{a.By}\" }}\n" +
        "  ]\n" +
        "}\n";
}
