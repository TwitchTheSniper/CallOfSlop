using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// A missile box's numbers (fixed mounts brief L1, 2026-12-06): its cells across and its rows up, the station pitch (the missile's diameter
/// and a gap), the rack's length, a rack's top socket to a missile's middle, the missile's radius, the plate, the front's style (0 a flap a
/// cell, 1 two leaves a row, 2 a roller door a row, 3 open) and flags (1 blast vents, 2 a neck for the Reload Hoist). Millimetres, as its
/// run-time key carries them (LauncherPieces.cs).
/// </summary>
public readonly record struct LaunchBoxSpec(int Cols, int Rows, int PitchMm, int LenMm, int HangMm, int RMm, int PlateMm, int Doors, int Flags);

/// <summary>
/// A missile well's numbers (brief L1): its columns across (a spine and a rack each, the missiles nose up) and its cells along each column,
/// the station pitch along, the column pitch across, the missile's length, a rack's socket to a missile's middle, the missile's radius,
/// the plate, the hatch style (0 a lid a cell, 1 one sliding cover), the flange's half sides (inside the plug's corner lugs), the space
/// under the cells for the hoist and its magazine, the least inner half sides that magazine needs, and flags (2 the hoist's floor socket). Millimetres.
/// </summary>
public readonly record struct LaunchWellSpec(int Cols, int Rows, int PitchMm, int ColMm, int MissileMm, int HangMm, int RMm, int PlateMm, int Hatch, int FlangeXMm, int FlangeZMm, int ZoneMm, int MinHxMm, int MinHzMm, int Flags);

/// <summary>
/// A pop-out launcher's well (brief L2): the box it stows (half width, half length, height), the piston under it pulled in (its closed length),
/// the plate, the flange out to the plug's lugs (half sides), and flags (1 a socket on the floor for a latch). Millimetres.
/// </summary>
public readonly record struct LaunchPopSpec(int BoxHxMm, int BoxHzMm, int BoxHMm, int PistonMm, int PlateMm, int FlangeXMm, int FlangeZMm, int Flags);

/// <summary>
/// A launcher's door or hatch (brief L1): kind (0 a flap hinged on its top edge, 1 a left leaf, 2 a right leaf, 3 a roller door that slides
/// up, 4 a cover that slides across), its width, height and plate (mm), and a cover's cells along its width and across its height (a rib
/// between each, so the cells read through it; 0 for the other kinds).
/// </summary>
public readonly record struct LaunchDoorSpec(int Kind, int WMm, int HMm, int TMm, int CellsW = 0, int CellsH = 0);

/// <summary>
/// Launcher pieces made to their missile (Weapon Designer fixed mounts brief L1): the Missile Box's shell, the Missile Cells' well and their
/// doors at any size, grown from the shipped Missile Box Shell, Missile Cell Well and Missile Cell Door (MissileModuleParts.cs), which stay
/// the catalogue's for the shipped batteries. Origins and sockets as theirs, so the designer's blueprints step the same way.
/// </summary>
public static class LauncherPieceParts
{
    private const string Section = ShipWorksParts.Section, Group = ShipWorksParts.Group;
    private const string Armour = WeaponLook.Armour, Dark = WeaponLook.Frame;
    public const double SpineT = 0.03, FrameT = 0.04, HatchTop = -0.05, Neck = 0.16;

    private static double M(int mm) => mm / 1000.0;

    private static void Solid(Part p, double x0, double y0, double z0, double x1, double y1, double z1, string colour, string finish = "plated steel") =>
        p.Add(Box([Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1)], [Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1)], colour, shape: Kw(("finish", finish))));

    private static void Hidden(Part p, double x0, double y0, double z0, double x1, double y1, double z1) =>
        p.Add(Box([x0, y0, z0], [x1, y1, z1], hidden: true));

    // ---- the box ----------------------------------------------------------------------------------------------------------------

    /// <summary>The box's measures (m) from its numbers: half width, half length, each row's floor and ceiling, the rail over each opening, the whole height.</summary>
    public readonly record struct BoxShape(double Hx, double Hz, double T, double ShelfT, double RowIn, double Rail, double[] Floor, double[] Ceil, double H);

    public static BoxShape Shape(in LaunchBoxSpec s)
    {
        double p = M(s.PitchMm), t = M(s.PlateMm), hang = M(s.HangMm), r = M(s.RMm);
        var hx = s.Cols * p / 2 + 0.02 + t;
        var hz = M(s.LenMm) / 2 + 0.15;
        var shelfT = Math.Max(0.03, t * 0.75);
        var rowIn = hang + r + 0.05; // (a rack's top to under its missile, and a gap)
        var rail = Math.Max(0.05, hang - r - 0.04); // (the band over each opening, short of the missile's top)
        var floor = new double[s.Rows];
        var ceil = new double[s.Rows];
        var y = t;
        for (var k = 0; k < s.Rows; k++)
        {
            floor[k] = y;
            ceil[k] = y + rowIn;
            y = ceil[k] + (k == s.Rows - 1 ? t : shelfT);
        }
        return new BoxShape(hx, hz, t, shelfT, rowIn, rail, floor, ceil, y);
    }

    /// <summary>A cell's middle across (x) in a box or a well's row of <paramref name="cols"/> at pitch <paramref name="p"/>.</summary>
    public static double Col(int cols, double p, int i) => -cols * p / 2 + p * (i + 0.5);

    /// <summary>
    /// A Missile Box shell of any size (brief L1): an armoured box proud of the plug, a rack under the ceiling of each row, the front open
    /// behind its doors (none when open), a neck through the plug's hole for the hoist. Sockets: base, rack{k} (row k from the bottom),
    /// door{n} by the front's style, hoist, top. A works mount, so the hoist bolted to it loads its racks; a launch's ray passes it.
    /// </summary>
    public static Part ShellPart(string name, in LaunchBoxSpec s)
    {
        var b = Shape(s);
        double p = M(s.PitchMm), hx = b.Hx, hz = b.Hz, t = b.T;
        var style = s.Doors switch { 1 => "two leaves over the whole front", 2 => "a roller door a row", 3 => "an open front", _ => "a flap over each cell" };
        var part = new Part(name, Small, Section, $"The armoured box of a missile battery made to its missile: {s.Rows} row{(s.Rows == 1 ? "" : "s")} of {s.Cols}, {style}, {s.PlateMm} mm plate. A launch passes the box itself. A generic ship fitting: it fits any ship.",
            role: "frame", tool: "welder", material: "steel", color: Armour, group: Group);
        Hidden(part, -0.03, 0, -0.03, 0.03, 0.012, 0.03); // (its base socket's face, over the plug's hole)
        Solid(part, -hx, 0.003, -hz, hx, t, hz, Armour); // (the floor, 3 mm over the plug)
        Solid(part, -hx, b.H - t, -hz, hx, b.H, hz, Armour); // (the roof)
        foreach (var sx in new[] { -1, 1 })
            Solid(part, sx * (hx - t), t, -hz, sx * hx, b.H - t, hz, Armour);
        Solid(part, -hx + t, t, hz - t, hx - t, b.H - t, hz, Armour); // (the back)
        for (var k = 0; k < s.Rows; k++)
        {
            if (k < s.Rows - 1) // (the shelf the next row's floor is, its rack under the one above)
                Solid(part, -hx + t, b.Ceil[k], -hz, hx - t, b.Ceil[k] + b.ShelfT, hz - t, Armour);
            Solid(part, -hx + t, b.Ceil[k] - b.Rail, -hz, hx - t, b.Ceil[k], -hz + t, Armour); // (the rail over the row's opening)
            if (s.Doors == 0) // (mullions between the cells, for the flaps to shut on)
                for (var i = 1; i < s.Cols; i++)
                {
                    var x = -s.Cols * p / 2 + p * i;
                    Solid(part, x - 0.01, b.Floor[k], -hz, x + 0.01, b.Ceil[k] - b.Rail, -hz + t, Armour);
                }
            WeaponLook.HazardStripes(part, [-hx + t + 0.01, b.Ceil[k] - b.Rail * 0.7, -hz - 0.006], [hx - t - 0.01, b.Ceil[k] - b.Rail * 0.7 + Math.Min(0.03, b.Rail * 0.3), -hz + 0.003], 0, 0.08);
        }
        if ((s.Flags & 2) != 0)
        {
            foreach (var sx in new[] { -1, 1 }) // (the neck: four walls and a foot round the plug's middle; the plug's and plate's faces in the hole stay clear)
            {
                Solid(part, sx * 0.15, -Neck + 0.02, -0.17, sx * 0.17, 0.003, 0.17, Dark, "dirty steel");
                Solid(part, -0.15, -Neck + 0.02, sx * 0.15, 0.15, 0.003, sx * 0.17, Dark, "dirty steel");
            }
            Solid(part, -0.17, -Neck, -0.17, 0.17, -Neck + 0.02, 0.17, Dark, "dirty steel");
        }
        // Looks, as the shipped box's: a dark band round the roof's edge, stiffeners down the sides, bevelled corner bumpers, a launch pip,
        // and on the back a blast vent over a striped kerb when it has them.
        WeaponLook.Add(part, [-hx - 0.004, b.H - 0.04, -hz - 0.004], [hx + 0.004, b.H - 0.012, hz + 0.004], WeaponLook.Frame, "dirty steel");
        var ribs = Math.Max(2, (int)Math.Round(2 * hz / 0.7));
        for (var i = 0; i < ribs; i++)
        {
            var z = -hz + 2 * hz * (i + 0.5) / ribs;
            foreach (var sx in new[] { -1, 1 })
                WeaponLook.Add(part, [sx * hx - 0.003 * sx, t + 0.05, z - 0.03], [sx * (hx + 0.025), b.H - t - 0.05, z + 0.03], WeaponLook.Frame, "dirty steel");
        }
        foreach (var sx in new[] { -1, 1 })
            foreach (var sz in new[] { -1, 1 })
                WeaponLook.Add(part, [sx * (hx - 0.03), 0.02, sz * (hz - 0.03)], [sx * (hx + 0.012), b.H - 0.05, sz * (hz + 0.012)], WeaponLook.Frame, "dirty steel",
                    shape: Kw(("shape", "bevel"), ("radius", 0.01)));
        WeaponLook.StatusPip(part, [hx - 0.09, b.H, -hz + 0.09], 1, 1, WeaponLook.PipLaser, 0.03);
        if ((s.Flags & 1) != 0)
        {
            var vw = Math.Min(2 * hx - 0.3, 0.6 * Math.Max(1, s.Cols / 3.0));
            var vh = Math.Min(b.H - 2 * t - 0.2, 0.56 * Math.Max(1, s.Rows / 2.0));
            if (vw > 0.15 && vh > 0.15)
            {
                WeaponLook.LouverBank(part, [0, t + 0.1 + vh / 2, hz], 2, 1, vw, vh, depth: 0.06, slats: Math.Max(3, (int)(vh / 0.11)));
                WeaponLook.HazardStripes(part, [-vw / 2, t + 0.02, hz - 0.004], [vw / 2, t + 0.036, hz + 0.014], 0, 0.06);
            }
        }
        part.Sock("base", [0, 0, 0], "-y");
        for (var k = 0; k < s.Rows; k++)
            part.Sock($"rack{k}", [0, Math.Round(b.Ceil[k], 4), 0], "-y");
        foreach (var (at, n) in DoorSockets(s, b))
            part.Sock($"door{n}", at, "-z");
        if ((s.Flags & 2) != 0)
            part.Sock("hoist", [0, -Neck, 0], "-y");
        part.Sock("top", [0, Math.Round(b.H, 4), 0], "+y");
        part.Set(("worksPiece", Kw(("kind", "mount"))), ("collider", "boxes"));
        var surface = 2 * (2 * hx * 2 * hz + 2 * hx * b.H + 2 * hz * b.H) + s.Rows * 2 * hx * 2 * hz; // (its skins and shelves)
        var k40 = t / 0.04;
        return part.Stats(Math.Round(900 * surface / 18.0 * k40), Math.Round(6000 * surface / 18.0 * Math.Sqrt(k40)), Math.Round(Math.Clamp(30 * k40, 10, 120)), 8.0);
    }

    /// <summary>The box's door sockets (at, number) by its front's style: a flap a cell (row by row, from the bottom), two leaves a row, a roller a row, none open.</summary>
    public static IEnumerable<(double[] At, int N)> DoorSockets(LaunchBoxSpec s, BoxShape b)
    {
        double p = M(s.PitchMm);
        for (var k = 0; k < s.Rows; k++)
        {
            var y = Math.Round(b.Ceil[k] - b.Rail, 4);
            switch (s.Doors)
            {
                case 0:
                    for (var i = 0; i < s.Cols; i++)
                        yield return ([Math.Round(Col(s.Cols, p, i), 4), y, -b.Hz], k * s.Cols + i);
                    break;
                case 1 when k == s.Rows - 1: // (one pair over every row, hung under the top rail, hinged at the box's sides: one seam down the middle)
                    yield return ([Math.Round(-b.Hx + b.T, 4), y, -b.Hz], 0);
                    yield return ([Math.Round(b.Hx - b.T, 4), y, -b.Hz], 1);
                    break;
                case 2:
                    yield return ([0, y, -b.Hz], k);
                    break;
            }
        }
    }

    /// <summary>The door piece's numbers a box's front style puts on each of its door sockets.</summary>
    public static LaunchDoorSpec BoxDoor(in LaunchBoxSpec s)
    {
        var b = Shape(s);
        var open = b.RowIn - b.Rail; // (an opening's height)
        var t = Math.Max(20, Math.Min(80, s.PlateMm));
        return s.Doors switch
        {
            1 => new LaunchDoorSpec(1, (int)Math.Round((b.Hx - b.T) * 1000) - 5, (int)Math.Round((b.Ceil[s.Rows - 1] - b.Rail - b.Floor[0]) * 1000) - 10, t),
            2 => new LaunchDoorSpec(3, (int)Math.Round((b.Hx - b.T) * 2000) - 10, (int)Math.Round(open * 1000) - 10, t),
            _ => new LaunchDoorSpec(0, s.PitchMm - 30, (int)Math.Round(open * 1000) - 10, t),
        };
    }

    // ---- the well ---------------------------------------------------------------------------------------------------------------

    /// <summary>The well's measures (m): its inner half sides, its depth, the missiles' middle height, the spines' foot, the cells' half span along.</summary>
    public readonly record struct WellShape(double Hx, double Hz, double D, double CellY, double SpineFoot, double Span);

    public static WellShape Shape(in LaunchWellSpec s)
    {
        double t = M(s.PlateMm), half = M(s.MissileMm) / 2;
        var cellY = HatchTop - FrameT - 0.06 - half;
        var hx = Math.Max(s.Cols * M(s.ColMm) / 2 + t + 0.04, M(s.MinHxMm) + t);
        var span = s.Rows * M(s.PitchMm) / 2;
        var hz = Math.Max(span + t + 0.06, M(s.MinHzMm) + t);
        var depth = -(cellY - half - 0.03 - M(s.ZoneMm) - t);
        return new WellShape(Math.Min(hx, M(s.FlangeXMm)), Math.Min(hz, M(s.FlangeZMm)), Math.Round(depth, 3), cellY, cellY - half - 0.03, span);
    }

    /// <summary>A column's left edge (x) in the well: its spine there, its missile on the spine's +x face, its hatch hinged at its right edge.</summary>
    public static double ColEdge(in LaunchWellSpec s, int i) => -s.Cols * M(s.ColMm) / 2 + M(s.ColMm) * i;

    /// <summary>
    /// A Missile Cells well of any size (brief L1): a deep box hanging from a flange on the plug through its hole, a spine on each column's
    /// left that its rack stands on (its missiles nose up), a hatch frame over the cells under the plate's face, the floor the hoist stands
    /// on. Sockets: base, rack{i} (column i), hatch{n} (a lid a cell, or cover0), hoist, as the shipped well's.
    /// </summary>
    public static Part WellPart(string name, in LaunchWellSpec s)
    {
        var w = Shape(s);
        double t = M(s.PlateMm), col = M(s.ColMm), p = M(s.PitchMm);
        double fx = M(s.FlangeXMm), fz = M(s.FlangeZMm), hx = w.Hx, hz = w.Hz;
        var part = new Part(name, Small, Section, $"The well of a missile battery made to its missile: {s.Cols * s.Rows} cells standing nose up in {s.Cols} column{(s.Cols == 1 ? "" : "s")} of {s.Rows}, under {(s.Hatch == 1 ? "one sliding cover" : "a hatch each")}, {s.PlateMm} mm plate. A launch passes the well itself. A generic ship fitting: it fits any ship.",
            role: "frame", tool: "welder", material: "steel", color: Armour, group: Group);
        var inX = hx - t;
        var inZ = hz - t;
        Hidden(part, -0.03, 0, -0.03, 0.03, 0.012, 0.03);
        // The flange: four strips round the hole, out to the plug's lugs.
        Solid(part, -fx, 0.003, -fz, fx, t, -inZ, Armour);
        Solid(part, -fx, 0.003, inZ, fx, t, fz, Armour);
        Solid(part, -fx, 0.003, -inZ, -inX, t, inZ, Armour);
        Solid(part, inX, 0.003, -inZ, fx, t, inZ, Armour);
        foreach (var sx in new[] { -1, 1 })
        {
            Solid(part, sx * inX, -w.D + t, -hz, sx * hx, 0.003, hz, Armour);
            Solid(part, -inX, -w.D + t, sx * inZ, inX, 0.003, sx * hz, Armour);
        }
        Solid(part, -hx, -w.D, -hz, hx, -w.D + t, hz, Armour, "dirty steel"); // (the floor)
        var top = HatchTop - FrameT;
        for (var i = 0; i < s.Cols; i++)
        {
            var x0 = ColEdge(s, i);
            var zs = Math.Min(w.Span, inZ - 0.01);
            Solid(part, x0, w.SpineFoot, -zs, x0 + SpineT, -0.15, zs, Dark, "dirty steel");
            foreach (var sz in new[] { -1, 1 }) // (its top in two halves: the plug's and the plate's faces in the hole's middle stay clear)
                Solid(part, x0, -0.15, sz * 0.04, x0 + SpineT, top, sz * zs, Dark, "dirty steel");
            // The hatch frame: a hinge bar along each column's right edge, end bars across, a strut to the wall.
            var hinge = x0 + col - 0.02;
            Solid(part, hinge - FrameT / 2, top, -zs, hinge + FrameT / 2, HatchTop, zs, Dark, "dirty steel");
        }
        var fx0 = ColEdge(s, 0);
        var fx1 = ColEdge(s, s.Cols - 1) + col - 0.02 + FrameT / 2;
        foreach (var sz in new[] { -1, 1 })
        {
            var z = sz * Math.Min(w.Span, inZ - 0.01);
            Solid(part, fx0, top, z - (sz > 0 ? FrameT : 0), fx1, HatchTop, z + (sz < 0 ? FrameT : 0), Dark, "dirty steel"); // (an end bar)
            Solid(part, fx1, top, sz * 0.3 - 0.02, inX, HatchTop - 0.003, sz * 0.3 + 0.02, Dark, "dirty steel"); // (struts out to the walls)
            Solid(part, -inX, top, sz * 0.3 - 0.02, fx0, HatchTop - 0.003, sz * 0.3 + 0.02, Dark, "dirty steel");
        }
        foreach (var sx in new[] { -1, 1 })
            foreach (var sz in new[] { -1, 1 })
            {
                var (xa, xb, za, zb) = (sx * (fx - 0.2), sx * (fx - 0.04), sz * (fz - 0.2), sz * (fz - 0.04));
                if (Math.Abs(xa) > inX && Math.Abs(za) > inZ || fx - inX > 0.2 || fz - inZ > 0.2)
                    WeaponLook.HazardStripes(part, [Math.Min(xa, xb), t - 0.004, Math.Min(za, zb)], [Math.Max(xa, xb), t + 0.012, Math.Max(za, zb)], 0, 0.04);
            }
        WeaponLook.StatusPip(part, [Math.Min(inX + 0.08, fx - 0.06), t, 0], 1, 1, WeaponLook.PipLaser, 0.03);
        part.Sock("base", [0, 0, 0], "-y");
        for (var i = 0; i < s.Cols; i++)
            part.Sock($"rack{i}", [Math.Round(ColEdge(s, i) + SpineT, 4), Math.Round(w.CellY, 4), 0], "+x");
        foreach (var (at, n) in HatchSockets(s))
            part.Sock($"hatch{n}", at, "+y");
        if ((s.Flags & 2) != 0)
            part.Sock("hoist", [0, Math.Round(-w.D + t, 4), 0], "+y");
        part.Set(("worksPiece", Kw(("kind", "mount"))), ("collider", "boxes"));
        var surface = 2 * (2 * hx * w.D + 2 * hz * w.D) + 2 * hx * 2 * hz + (fx * fz * 4 - hx * hz * 4);
        var k40 = t / 0.04;
        return part.Stats(Math.Round(1600 * surface / 49.0 * k40), Math.Round(8000 * surface / 49.0 * Math.Sqrt(k40)), Math.Round(Math.Clamp(30 * k40, 10, 120)), 10.0);
    }

    /// <summary>The well's hatch sockets (at, number): a lid over each cell, hinged at its column's right edge (column by column, along -z to +z), or one cover over them all.</summary>
    public static IEnumerable<(double[] At, int N)> HatchSockets(LaunchWellSpec s)
    {
        double col = M(s.ColMm), p = M(s.PitchMm);
        if (s.Hatch == 1)
        {
            yield return ([Math.Round(ColEdge(s, s.Cols - 1) + col - 0.02, 4), HatchTop, 0], 0); // (hung as a lid is, at the last column's edge: its width along the cells, its height across them all)
            yield break;
        }
        for (var i = 0; i < s.Cols; i++)
            for (var j = 0; j < s.Rows; j++)
                yield return ([Math.Round(ColEdge(s, i) + col - 0.02, 4), HatchTop, Math.Round(Col(s.Rows, p, j), 4)], i * s.Rows + j);
    }

    /// <summary>The hatch piece's numbers a well's style puts on its hatch sockets.</summary>
    public static LaunchDoorSpec WellHatch(in LaunchWellSpec s) => s.Hatch == 1
        ? new LaunchDoorSpec(4, s.Rows * s.PitchMm - 10, (int)Math.Round((ColEdge(s, s.Cols - 1) + M(s.ColMm) - 0.02 - ColEdge(s, 0)) * 1000) - 10, Math.Max(20, Math.Min(80, s.PlateMm)), s.Rows, s.Cols)
        : new LaunchDoorSpec(0, s.PitchMm - 20, s.ColMm - (int)(SpineT * 1000) - 40, Math.Max(20, Math.Min(80, s.PlateMm)));

    // ---- the pop-out well --------------------------------------------------------------------------------------------------------

    /// <summary>A pop-out well's measures (m): its inner half sides, the stowed box's floor, the piston's foot (the floor's top), its depth.</summary>
    public readonly record struct PopShape(double InX, double InZ, double BoxBase, double FloorTop, double D);

    /// <summary>The gap round the stowed box, and how far under the plug's face its roof stows (flush, a lid on the well's mouth).</summary>
    public const double PopGap = 0.05, PopStow = 0.11, PopPad = 0.02; // (stowed, the roof just under the plug's plate, even a pressed plug's 10 cm: the plug's own marker in its hole stands in the way of anything higher)

    public static PopShape Shape(in LaunchPopSpec s)
    {
        double t = M(s.PlateMm);
        var boxBase = -PopStow - M(s.BoxHMm);
        var floorTop = boxBase - M(s.PistonMm) - PopPad; // (the piston stands on its pad)
        return new PopShape(M(s.BoxHxMm) + PopGap, M(s.BoxHzMm) + PopGap, boxBase, floorTop, Math.Round(-(floorTop - t), 3));
    }

    /// <summary>
    /// A pop-out launcher's well of any size (brief L2): a deep box hanging from a flange on the plug through its hole, with guide rails in
    /// its corners for the box to ride, and the piston's foot on its floor. Stowed, the box's roof closes the mouth just under the plug's
    /// face. Sockets: base, lift (the piston's foot, +y), latch (a corner of the floor, when flagged).
    /// </summary>
    public static Part PopWellPart(string name, in LaunchPopSpec s)
    {
        var w = Shape(s);
        double t = M(s.PlateMm), fx = M(s.FlangeXMm), fz = M(s.FlangeZMm);
        var (inX, inZ) = (w.InX, w.InZ);
        var (hx, hz) = (inX + t, inZ + t);
        var part = new Part(name, Small, Section, $"The well of a pop-out missile launcher made to its box: the box stows in it flush with the hull and a piston lifts it clear to fire, {s.PlateMm} mm plate. A generic ship fitting: it fits any ship.",
            role: "frame", tool: "welder", material: "steel", color: Armour, group: Group);
        Hidden(part, -0.03, 0, -0.03, 0.03, 0.012, 0.03);
        // The flange: four strips round the hole, out to the plug's lugs.
        Solid(part, -fx, 0.003, -fz, fx, t, -inZ, Armour);
        Solid(part, -fx, 0.003, inZ, fx, t, fz, Armour);
        Solid(part, -fx, 0.003, -inZ, -inX, t, inZ, Armour);
        Solid(part, inX, 0.003, -inZ, fx, t, inZ, Armour);
        foreach (var sx in new[] { -1, 1 })
        {
            Solid(part, sx * inX, -w.D + t, -hz, sx * hx, 0.003, hz, Armour);
            Solid(part, -inX, -w.D + t, sx * inZ, inX, 0.003, sx * hz, Armour);
        }
        Solid(part, -hx, -w.D, -hz, hx, -w.D + t, hz, Armour, "dirty steel"); // (the floor)
        // The guide rails the box rides: an angle in each corner, 3 mm off the walls, from the floor to just under the mouth.
        foreach (var sx in new[] { -1, 1 })
            foreach (var sz in new[] { -1, 1 })
            {
                var (x0, x1) = (sx * (inX - 0.003), sx * (inX - 0.043));
                var (z0, z1) = (sz * (inZ - 0.003), sz * (inZ - 0.043));
                WeaponLook.Add(part, [Math.Min(x0, x1), w.FloorTop + 0.003, Math.Min(z0, z1)], [Math.Max(x0, x1), -0.06, Math.Max(z0, z1)], Dark, "dirty steel");
            }
        // The piston's foot: a pad on the floor, and hazard stripes round the mouth.
        Solid(part, -0.3, w.FloorTop, -0.3, 0.3, w.FloorTop + PopPad, 0.3, Dark, "dirty steel");
        foreach (var sz in new[] { -1, 1 })
            WeaponLook.HazardStripes(part, [-inX, t - 0.004, sz > 0 ? inZ + 0.01 : -inZ - 0.05], [inX, t + 0.012, sz > 0 ? inZ + 0.05 : -inZ - 0.01], 0, 0.06);
        WeaponLook.StatusPip(part, [Math.Min(inX + 0.08, fx - 0.06), t, 0], 1, 1, WeaponLook.PipLaser, 0.03);
        part.Sock("base", [0, 0, 0], "-y");
        part.Sock("lift", [0, Math.Round(w.FloorTop + PopPad, 4), 0], "+y");
        if ((s.Flags & 1) != 0)
            part.Sock("latch", [Math.Round(inX - 0.15, 4), Math.Round(w.FloorTop, 4), Math.Round(inZ - 0.15, 4)], "+y");
        part.Set(("collider", "boxes"));
        var surface = 2 * (2 * hx * w.D + 2 * hz * w.D) + 2 * hx * 2 * hz + (fx * fz * 4 - hx * hz * 4);
        var k40 = t / 0.04;
        return part.Stats(Math.Round(1600 * surface / 49.0 * k40), Math.Round(8000 * surface / 49.0 * Math.Sqrt(k40)), Math.Round(Math.Clamp(30 * k40, 10, 120)), 10.0);
    }

    // ---- doors ------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A launcher door of any size (brief L1), a launch hatch (<c>"launch": true</c>) that opens by itself before its missile goes: a flap
    /// hinged on its top edge (the shipped Missile Cell Door grown), a leaf hinged at its outer edge (left or right), a roller door that slides
    /// up, or a cover that slides across. Its "hang" socket faces +z onto the box's front (or, turned, a well's hatch frame).
    /// </summary>
    public static Part DoorPart(string name, in LaunchDoorSpec s)
    {
        double w = M(s.WMm), h = M(s.HMm), t = M(s.TMm);
        var words = s.Kind switch { 1 => "a left leaf", 2 => "a right leaf", 3 => "a roller door", 4 => "a sliding cover", _ => "a flap" };
        var p = new Part(name, Small, Section, $"An armoured launch door made to its launcher: {words} {w:0.00} by {h:0.00} m. It opens by itself just before its missile launches and shuts a few seconds after the last one. F opens or shuts it by hand. A generic ship fitting: it fits any ship.",
            role: "door", tool: "welder", material: "steel", color: Armour, group: Group);
        Hidden(p, -0.02, -0.02, -0.003, 0.02, 0, 0); // (its hang socket's face)
        var (x0, x1) = s.Kind switch { 1 => (0.0, w), 2 => (-w, 0.0), _ => (-w / 2, w / 2) };
        Solid(p, x0, -h, -t - 0.003, x1, 0, -0.003, Armour, "painted plating");
        var inset = Math.Min(0.05, Math.Min(w, h) * 0.18);
        if (w - 2 * inset > 0.04 && h - 2 * inset > 0.04)
            WeaponLook.Add(p, [x0 + inset, -h + inset, -t - 0.019], [x1 - inset, -inset, -t - 0.001], WeaponLook.ArmourTrim, "worn paint", paintable: true,
                shape: Kw(("shape", "bevel"), ("radius", 0.01)));
        if (s.Kind == 3) // (a roller door's slats)
            for (var y = -0.12; y > -h + 0.06; y -= 0.12)
                WeaponLook.Add(p, [x0 + 0.01, y - 0.008, -t - 0.012], [x1 - 0.01, y + 0.008, -t - 0.001], WeaponLook.Frame, "dirty steel");
        if (s.Kind == 4) // (a cover's ribs between its cells, across and along: 3x4 reads as twelve)
        {
            for (var i = 1; i < s.CellsW; i++)
            {
                var x = x0 + (x1 - x0) * i / s.CellsW;
                WeaponLook.Add(p, [x - 0.012, -h + 0.01, -t - 0.022], [x + 0.012, -0.01, -t - 0.001], WeaponLook.Frame, "dirty steel");
            }
            for (var j = 1; j < s.CellsH; j++)
            {
                var y = -h * j / s.CellsH;
                WeaponLook.Add(p, [x0 + 0.01, y - 0.012, -t - 0.021], [x1 - 0.01, y + 0.012, -t - 0.002], WeaponLook.Frame, "dirty steel");
            }
        }
        if (s.Kind == 0) // (a flap's pin along its top edge)
            WeaponLook.Cyl(p, 0, [0, -0.024, -t - 0.006], 0.012, x0 + 0.025, x1 - 0.025, WeaponLook.Machined, "steel", segments: 8);
        if (s.Kind is 1 or 2) // (a leaf's hinge pin down its outer edge)
            WeaponLook.Cyl(p, 1, [s.Kind == 1 ? 0.024 : -0.024, 0, -t - 0.006], 0.014, -h + 0.03, -0.03, WeaponLook.Machined, "steel", segments: 8);
        if (h > 0.1 && x1 - x0 > 0.1)
            WeaponLook.HazardStripes(p, [x0 + 0.02, -h + 0.012, -t - 0.015], [x1 - 0.02, -h + 0.04, -t + 0.001], 0, 0.05);
        p.Sock("hang", [0, 0, 0], "+z");
        var door = s.Kind switch
        {
            1 => Kw(("kind", "swing"), ("axis", "+y"), ("angle", 90), ("seconds", 0.5), ("hang", "hang"), ("launch", true)),
            2 => Kw(("kind", "swing"), ("axis", "+y"), ("angle", -90), ("seconds", 0.5), ("hang", "hang"), ("launch", true)),
            3 => Kw(("kind", "slide"), ("axis", "+y"), ("travel", Math.Round(Math.Clamp(h + 0.02, 0.05, 20), 3)), ("seconds", 0.6), ("hang", "hang"), ("launch", true)),
            4 => Kw(("kind", "slide"), ("axis", "+x"), ("travel", Math.Round(Math.Clamp(w + 0.02, 0.05, 20), 3)), ("seconds", 0.8), ("hang", "hang"), ("launch", true)),
            _ => Kw(("kind", "swing"), ("axis", "+x"), ("angle", 90), ("seconds", 0.3), ("hang", "hang"), ("launch", true)),
        };
        p.Set(("door", door), ("collider", "boxes"));
        var kg = Math.Round(Math.Max(5, w * h * t * 7850 * 0.9), 1);
        return p.Stats(kg, Math.Round(Math.Max(300, 1200 * w * h / (0.26 * 0.32) * Math.Sqrt(t / 0.04))), Math.Round(Math.Clamp(25 * t / 0.04, 10, 100)), 2.0);
    }
}
