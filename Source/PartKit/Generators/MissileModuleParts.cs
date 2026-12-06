using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// Missile batteries (weapon assemblies, phase 4; design https://claude.ai/artifact/REAYNt3ZJtZa9WxEH5uPfq sheet 08b, Sean 2026-11-29):
/// a launcher, its Reload Hoist and its magazine racks whole on one Module Plug, fitted to a square Module Socket in Opening style
/// (kind any) and lifted out as one body. Two kinds:
/// <list type="bullet">
/// <item>the <b>Missile Box</b> on a 2x3 plug: an armoured box proud of the hull holding two stacked Ordnance Racks of three
/// (a grid: a salvo lets every loaded station go, a tick apart), a <b>Missile Cell Door</b> over each cell that opens for its launch,
/// and under the plate, through the hole, a Reload Hoist hanging from the box's neck with two magazine racks bolted to it;</item>
/// <item>the <b>Missile Cells</b> on a 3x3 plug: a deep well hanging through the hole with four cells standing nose up round a spine
/// (two racks of two), a hatch over each flush under the plate's face, and the hoist and its magazine racks on the well's floor.</item>
/// </list>
/// The box and the well are works mounts (<c>"worksPiece": mount</c>), so the hoist bolted to them loads their racks
/// (ConstructWorks.Hoists), and a launch's ray passes them (ConstructOrdnance.Blocked: the part the rack hangs in). The ship fills the
/// magazine through the socket (Sean 2026-11-30: from the ship's side): a Reload Hoist beside the socket with its Chute out linked
/// into the plate's Chute A hands missiles up from its own racks or a store chuted into it (ConstructHoists.Handoffs).
/// </summary>
public sealed class MissileModuleParts : IPartGenerator
{
    public string Name => "missile_module";

    private const string Out = "Constructs/Parts/MissileBatteries", BpOut = "Constructs/Blueprints", Section = ShipWorksParts.Section, Group = ShipWorksParts.Group;
    private const string Armour = WeaponLook.Armour, Dark = WeaponLook.Frame, DoorC = WeaponLook.Armour; // (Neon's palette: weapon looks step 7)

    /// <summary>The missile the shipped batteries carry: a 25 cm radar-guided ship killer, about 2.15 m and 67 kg (OrdnanceParts' sections).</summary>
    public const string Missile = "Ordnance:M25:Radar Seeker+Impact Fuse+Warhead HE+Reaction Jets+Solid Motor";

    /// <summary>The racks: a station 28 cm across (a 25 cm missile and 3 cm between), 2.4 m long. A grid of one row: a missile ahead of another would stop its launch.</summary>
    private const int RackDiaMm = 280, RackLenMm = 2400;
    private static string Rack(int columns) => $"Ord Rack (1x{columns} grid {RackDiaMm}x{RackLenMm})";
    private const double Pitch = RackDiaMm / 1000.0;

    // A grid rack's own numbers (ModularRack.Json): its top socket over its origin, its stations under it, a missile's middle under its lug.
    private static readonly double Sc = Math.Max(0.4, RackDiaMm / 250.0);
    private static readonly double RackTop = 0.08 * Sc, StationY = -0.04 * Sc;
    private const double MissileR = 0.125, Lug = 0.05, MissileHalf = 1.075;
    /// <summary>From a rack's top socket to the middle of a missile on it.</summary>
    private static double Hang => RackTop - StationY + Lug + MissileR;

    // ---- the box (2x3): its half width, height and half length, the roof's and shelf's under-faces, the cells' rows -------------------

    private const double BoxX = 0.48, BoxH = 1.02, BoxZ = 1.35, Wall = 0.04, Roof = 0.98, Shelf = 0.50, ShelfT = 0.03, TopRail = 0.84, MidRail = 0.34;
    private const double Neck = 0.16; // the neck's foot under the box's base: down through the plug's hole, the hoist hangs from it
    private const double DoorW = 0.26, DoorH = 0.32, DoorT = 0.04;

    /// <summary>The cells' middles across (x) and the door hinges' heights (y) of the box's upper and lower rows.</summary>
    private static readonly double[] BoxCols = [-Pitch, 0, Pitch];
    private const double UpperHinge = 0.85, LowerHinge = 0.345;

    // ---- the cells (3x3): the well's half side and depth, the spine, the cells' middles, the hatch frame's top -----------------------

    private const double WellX = 1.34, WellD = 4.0, SpineT = 0.03, HatchTop = -0.05, FrameT = 0.04, FrameX = 0.54, FrameZ = 0.36;
    /// <summary>The socket depth each battery needs, as --weapon-check measures it: its lowest box (the hoist and magazines under the plate) and 0.1 m, up to the
    /// socket table's 0.25 m step. Change these with the geometry; the check prints both and says when the stand is shallower than the module.</summary>
    private const double BoxDepth = 2.25, CellsDepth = 4.5;
    private static double CellY => HatchTop - FrameT - 0.06 - MissileHalf; // (a missile's middle under the hatch frame)

    // ---- parts -------------------------------------------------------------------------------------------------------------------

    private static void Solid(Part p, double x0, double y0, double z0, double x1, double y1, double z1, string colour, string finish = "plated steel") =>
        p.Add(Box([Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1)], [Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1)], colour, shape: Kw(("finish", finish))));

    private static void Look(Part p, double x0, double y0, double z0, double x1, double y1, double z1, string colour, string finish = "plated steel", bool glow = false) =>
        p.Add(Box([Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1)], [Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1)], colour, detail: true,
            shape: glow ? Kw(("glow", true), ("paintable", false)) : Kw(("finish", finish))));

    private static void Hidden(Part p, double x0, double y0, double z0, double x1, double y1, double z1) =>
        p.Add(Box([x0, y0, z0], [x1, y1, z1], hidden: true));

    /// <summary>
    /// The Missile Box's armoured shell (a works mount): a box proud of the plug, open at the front behind six cell doors, a shelf
    /// between its two racks, and a hollow neck down through the plug's hole that the Reload Hoist hangs from. Origin: its base's middle.
    /// </summary>
    private static Part BoxShell()
    {
        var p = new Part("Missile Box Shell", Small, Section, "The armoured box of a Missile Box battery: two Ordnance Racks of three hang in it, one under its roof and one under its shelf, each cell behind a Missile Cell Door that opens for its launch; a Reload Hoist hangs from its neck under the socket's plate. A launch passes the box itself. A generic ship fitting: it fits any ship.",
            role: "frame", tool: "welder", material: "steel", color: Armour, group: Group);
        Hidden(p, -0.03, 0, -0.03, 0.03, 0.012, 0.03); // (its base socket's face, over the plug's hole)
        Solid(p, -BoxX, 0.003, -BoxZ, BoxX, Wall, BoxZ, Armour); // (the floor, 3 mm over the plug)
        Solid(p, -BoxX, Roof, -BoxZ, BoxX, BoxH, BoxZ, Armour);
        foreach (var sx in new[] { -1, 1 })
            Solid(p, sx * (BoxX - Wall), Wall, -BoxZ, sx * BoxX, Roof, BoxZ, Armour);
        Solid(p, -BoxX + Wall, Wall, BoxZ - Wall, BoxX - Wall, Roof, BoxZ, Armour); // (the back)
        Solid(p, -BoxX + Wall, Shelf, -BoxZ, BoxX - Wall, Shelf + ShelfT, BoxZ - Wall, Armour); // (the shelf the lower rack hangs from)
        Solid(p, -BoxX + Wall, TopRail, -BoxZ, BoxX - Wall, Roof, -BoxZ + Wall, Armour); // (the front's rails over each row)
        Solid(p, -BoxX + Wall, MidRail, -BoxZ, BoxX - Wall, Shelf, -BoxZ + Wall, Armour);
        foreach (var sx in new[] { -1, 1 }) // (the mullions between the cells)
            Solid(p, sx * (Pitch / 2 - 0.01), Wall, -BoxZ, sx * (Pitch / 2 + 0.01), TopRail, -BoxZ + Wall, Armour);
        // The neck: four walls and a foot round the plug's middle (the plug's and plate's faces in the hole stay clear).
        foreach (var sx in new[] { -1, 1 })
        {
            Solid(p, sx * 0.15, -Neck + 0.02, -0.17, sx * 0.17, 0.003, 0.17, Dark, "dirty steel");
            Solid(p, -0.15, -Neck + 0.02, sx * 0.15, 0.15, 0.003, sx * 0.17, Dark, "dirty steel");
        }
        Solid(p, -0.17, -Neck, -0.17, 0.17, -Neck + 0.02, 0.17, Dark, "dirty steel");
        // Looks (weapon looks step 7, Neon's sheet 8b): a striped band over the doors, a dark band round the roof's edge, stiffeners down
        // the sides, bevelled corner bumpers, lifting eyes on the roof, a framed launch pip, an ordnance bar and a bolted umbilical hatch
        // on the +x flank, and an exhaust vent over a striped kerb on the back.
        WeaponLook.HazardStripes(p, [-BoxX + Wall + 0.01, TopRail + 0.1, -BoxZ - 0.006], [BoxX - Wall - 0.01, TopRail + 0.13, -BoxZ + 0.003], 0, 0.08);
        WeaponLook.Add(p, [-BoxX - 0.004, BoxH - 0.04, -BoxZ - 0.004], [BoxX + 0.004, BoxH - 0.012, BoxZ + 0.004], WeaponLook.Frame, "dirty steel");
        foreach (var z in new[] { -0.7, 0.0, 0.7 })
            foreach (var sx in new[] { -1, 1 })
                WeaponLook.Add(p, [sx * BoxX - 0.003 * sx, Wall + 0.05, z - 0.03], [sx * (BoxX + 0.025), Roof - 0.05, z + 0.03], WeaponLook.Frame, "dirty steel");
        foreach (var sx in new[] { -1, 1 })
            foreach (var sz in new[] { -1, 1 })
            {
                WeaponLook.Add(p, [sx * (BoxX - 0.03), 0.02, sz * (BoxZ - 0.03)], [sx * (BoxX + 0.012), BoxH - 0.05, sz * (BoxZ + 0.012)], WeaponLook.Frame, "dirty steel",
                    shape: Kw(("shape", "bevel"), ("radius", 0.01))); // (a corner bumper)
                WeaponLook.Cyl(p, 0, [0, BoxH + 0.035, sz * (BoxZ - 0.25)], 0.04, sx * (BoxX - 0.16), sx * (BoxX - 0.136), WeaponLook.Machined, "steel", inner: 0.5, segments: 12); // (a lifting eye)
            }
        WeaponLook.StatusPip(p, [BoxX - 0.09, BoxH, -BoxZ + 0.09], 1, 1, WeaponLook.PipLaser, 0.03); // (the launch pip)
        WeaponLook.AmmoBandBox(p, [BoxX, 0.62, -0.64], [BoxX, 0.7, -0.06], 0, 1); // (the ordnance bar)
        WeaponLook.Add(p, [BoxX - 0.004, 0.2, 0.08], [BoxX + 0.016, 0.52, 0.62], WeaponLook.ArmourTrim, "worn paint", paintable: true); // (the umbilical hatch...)
        foreach (var by in new[] { 0.23, 0.49 })
            WeaponLook.BoltRow(p, [BoxX + 0.016, by, 0.11], [BoxX + 0.016, by, 0.59], 0, 1, pitch: 0.16, boltRadius: 0.014, height: 0.016); // (...and its bolts)
        WeaponLook.LouverBank(p, [0, 0.56, BoxZ], 2, 1, 0.6, 0.56, depth: 0.06, slats: 5); // (the exhaust vent)
        WeaponLook.HazardStripes(p, [-0.3, 0.2, BoxZ - 0.004], [0.3, 0.216, BoxZ + 0.014], 0, 0.06); // (its blast kerb)
        p.Sock("base", [0, 0, 0], "-y");
        p.Sock("rack0", [0, Roof, 0], "-y");
        p.Sock("rack1", [0, Shelf, 0], "-y");
        for (var k = 0; k < 6; k++)
            p.Sock($"door{k}", [BoxCols[k % 3], k < 3 ? UpperHinge : LowerHinge, -BoxZ], "-z");
        p.Sock("hoist", [0, -Neck, 0], "-y");
        p.Sock("top", [0, BoxH, 0], "+y");
        p.Set(("worksPiece", Kw(("kind", "mount"))), ("collider", "boxes")); // (its round eyes and bolts are looks: the boxes collide)
        return p.Stats(900, 6000, 30, 8.0);
    }

    /// <summary>
    /// A missile cell's door: an armoured flap hinged on its top edge (its "hang" socket, facing +z onto the box's front), a launch
    /// hatch that swings out a quarter turn when the missile behind it goes and shuts a few seconds after the last one.
    /// </summary>
    private static Part Door()
    {
        var p = new Part("Missile Cell Door", Small, Section, "An armoured door over one missile cell, hinged on its top edge. It swings open by itself just before its missile launches and shuts a few seconds after the last one. F opens or shuts it by hand. A generic ship fitting: it fits any ship.",
            role: "door", tool: "welder", material: "steel", color: DoorC, group: Group);
        double w = DoorW / 2;
        Hidden(p, -0.02, -0.02, -0.003, 0.02, 0, 0); // (its hang socket's face)
        Solid(p, -w, -DoorH, -DoorT - 0.003, w, 0, -0.003, WeaponLook.Armour, "painted plating");
        // (weapon looks step 7: a raised centre pad, three hinge knuckles on a pin along the top edge, a striped lip)
        WeaponLook.Add(p, [-w + 0.05, -DoorH + 0.08, -DoorT - 0.019], [w - 0.05, -0.07, -DoorT - 0.001], WeaponLook.ArmourTrim, "worn paint", paintable: true,
            shape: Kw(("shape", "bevel"), ("radius", 0.01)));
        WeaponLook.Cyl(p, 0, [0, -0.024, -DoorT - 0.006], 0.012, -w + 0.025, w - 0.025, WeaponLook.Machined, "steel", segments: 8); // (the pin)
        foreach (var x in new[] { -w + 0.045, 0.0, w - 0.045 })
            WeaponLook.Cyl(p, 0, [0, -0.024, -DoorT - 0.006], 0.02, x - 0.025, x + 0.025, WeaponLook.Frame, "dirty steel", segments: 10); // (a knuckle)
        WeaponLook.HazardStripes(p, [-w + 0.02, -DoorH + 0.012, -DoorT - 0.015], [w - 0.02, -DoorH + 0.04, -DoorT + 0.001], 0, 0.05); // (its lip)
        p.Sock("hang", [0, 0, 0], "+z");
        p.Set(("door", Kw(("kind", "swing"), ("axis", "+x"), ("angle", 90), ("seconds", 0.3), ("hang", "hang"), ("launch", true))), ("collider", "boxes")); // (its pin and knuckles are looks: a shut hatch stays flush to walk on)
        return p.Stats(40, 1200, 25, 2.0);
    }

    /// <summary>
    /// The Missile Cells' well (a works mount): a deep box hanging from a flange on the plug through its hole, a spine down its middle
    /// that two racks of two stand on nose up, a hatch frame over the cells flush under the plate's face, and the floor the Reload
    /// Hoist stands on. Origin: its base's middle (the plug's top).
    /// </summary>
    private static Part Well()
    {
        var p = new Part("Missile Cell Well", Small, Section, "The well of a Missile Cells battery: four cells stand nose up round its spine, under a hatch each, flush under the socket's plate, and the Reload Hoist and its magazine racks stand on its floor. A launch passes the well itself. A generic ship fitting: it fits any ship.",
            role: "frame", tool: "welder", material: "steel", color: Armour, group: Group);
        const double inner = WellX - Wall, flange = 1.40; // (the flange stops short of the plug's corner lugs)
        Hidden(p, -0.03, 0, -0.03, 0.03, 0.012, 0.03); // (its base socket's face, over the plug's hole)
        Solid(p, -flange, 0.003, -flange, flange, Wall, -inner, Armour);
        Solid(p, -flange, 0.003, inner, flange, Wall, flange, Armour);
        Solid(p, -flange, 0.003, -inner, -inner, Wall, inner, Armour);
        Solid(p, inner, 0.003, -inner, flange, Wall, inner, Armour);
        foreach (var sx in new[] { -1, 1 })
        {
            Solid(p, sx * inner, -WellD + Wall, -WellX, sx * WellX, 0.003, WellX, Armour);
            Solid(p, -inner, -WellD + Wall, sx * inner, inner, 0.003, sx * WellX, Armour);
        }
        Solid(p, -WellX, -WellD, -WellX, WellX, -WellD + Wall, WellX, Armour, "dirty steel"); // (the floor)
        // The spine and the hatch frame over the cells, tied to the walls by struts.
        var spineFoot = CellY - MissileHalf - 0.03;
        Solid(p, -SpineT, spineFoot, -0.3, SpineT, -0.15, 0.3, Dark, "dirty steel");
        foreach (var sz in new[] { -1, 1 }) // (its top in two halves: the plug's and the plate's faces in the hole's middle stay clear)
            Solid(p, -SpineT, -0.15, sz * 0.04, SpineT, HatchTop - FrameT, sz * 0.3, Dark, "dirty steel");
        Solid(p, -FrameX, HatchTop - FrameT, -0.03, FrameX, HatchTop, 0.03, Dark, "dirty steel"); // (the cross bar over the spine)
        foreach (var sx in new[] { -1, 1 })
        {
            Solid(p, sx * (FrameX - FrameT), HatchTop - FrameT, -FrameZ, sx * FrameX, HatchTop, FrameZ, Dark, "dirty steel"); // (the hinge bars)
            Solid(p, -FrameX + FrameT, HatchTop - FrameT, sx * (FrameZ - FrameT), FrameX - FrameT, HatchTop, sx * FrameZ, Dark, "dirty steel"); // (the end bars)
            Solid(p, sx * FrameX, HatchTop - FrameT, -0.02, sx * inner, HatchTop - 0.003, 0.02, Dark, "dirty steel"); // (the struts out to the walls)
        }
        // Looks (weapon looks step 7): striped marks on the flange's corners, a framed launch pip.
        foreach (var sx in new[] { -1, 1 })
            foreach (var sz in new[] { -1, 1 })
            {
                var (xa, xb, za, zb) = (sx * (flange - 0.2), sx * (flange - 0.04), sz * (flange - 0.2), sz * (flange - 0.04));
                WeaponLook.HazardStripes(p, [Math.Min(xa, xb), Wall - 0.004, Math.Min(za, zb)], [Math.Max(xa, xb), Wall + 0.012, Math.Max(za, zb)], 0, 0.04);
            }
        WeaponLook.StatusPip(p, [inner - 0.08, Wall, 0], 1, 1, WeaponLook.PipLaser, 0.03);
        p.Sock("base", [0, 0, 0], "-y");
        p.Sock("rack0", [SpineT, Math.Round(CellY, 3), 0], "+x");
        p.Sock("rack1", [-SpineT, Math.Round(CellY, 3), 0], "-x");
        var k = 0;
        foreach (var sx in new[] { 1, -1 })
            foreach (var sz in new[] { -1, 1 })
                p.Sock($"hatch{k++}", [sx * (FrameX - FrameT / 2), HatchTop, sz * Pitch / 2], "+y");
        p.Sock("hoist", [0, -WellD + Wall, 0], "+y");
        p.Set(("worksPiece", Kw(("kind", "mount"))), ("collider", "boxes"));
        return p.Stats(1600, 8000, 30, 10.0);
    }

    // ---- blueprints --------------------------------------------------------------------------------------------------------------

    private sealed class Steps
    {
        public readonly List<string> Lines = [];
        public int Add(string json)
        {
            Lines.Add("    " + json);
            return Lines.Count - 1;
        }
        public int Part(string part, int on, string socket, string by, int spin = 0, string? config = null) =>
            Add($"{{ \"part\": \"{part}\", \"on\": {on}, \"socket\": \"{socket}\", \"by\": \"{by}\"{(spin != 0 ? $", \"spin\": {spin}" : "")}{(config != null ? $", \"config\": {{ {config} }}" : "")} }}");
        public void Load(int rack, int count, string missile, int spin = 0)
        {
            for (var k = 0; k < count; k++)
                Part(missile, rack, $"lug{k}", "lug", spin);
        }
    }

    /// <summary>The plug's primary: Missile (1 + ModTag.Missile), so its rounds and hoist never outweigh the racks into a Utility module.</summary>
    private static string Primary => $"\"modPrimary\": {1 + (int)ModTag.Missile}";

    private static string Text(string name, int w, int l, string about, string by, Steps s, IEnumerable<int> launchers) =>
        "{\n" +
        "  \"format\": \"call-of-slop-construct-blueprint/1\",\n" +
        $"  \"name\": \"{name}\",\n" +
        $"  \"description\": \"{about}{(by.Length > 0 ? " " + by : "")}\",\n" +
        $"  \"module\": {{ \"w\": {w}, \"l\": {l}, \"primary\": \"missile\", \"tags\": [\"missile\"] }},\n" +
        "  \"steps\": [\n" + string.Join(",\n", s.Lines) + "\n  ],\n" +
        // the trigger: the plug's Data 1 into each launcher rack, so the ship's fire signal into the plate's Data 1 lets the salvo go
        "  \"wires\": [ " + string.Join(", ", launchers.Select(r => $"[0, {r}]")) + " ]\n" +
        "}\n";

    private const string By = "Written by the part kit (missile_module).";

    /// <summary>The most missiles a magazine rack under a battery's hoist holds (a grid of one row of four).</summary>
    public const int MagazineMost = 4;

    /// <summary>
    /// The Missile Box battery's blueprint (the shipped one with the defaults; the Weapon Designer's launchers with their own choices,
    /// WeaponDesign.cs): <paramref name="missile"/> on every station, a Reload Hoist and two magazine racks of <paramref name="magFill"/>
    /// each when <paramref name="hoist"/>. <paramref name="about"/> null: the shipped description.
    /// </summary>
    public static string BoxBlueprint(string name = "Module Missile Box 2x3", string missile = Missile, bool hoist = true, int magFill = 2, string? about = null, string by = By)
    {
        var s = new Steps();
        s.Add($"{{ \"part\": \"Module Plug 2x3\", \"config\": {{ {Primary} }} }}");
        var shell = s.Part("Missile Box Shell", 0, "tc", "base");
        var upper = s.Part(Rack(3), shell, "rack0", "top", config: "\"fireOrder\": 1");
        var lower = s.Part(Rack(3), shell, "rack1", "top", config: "\"fireOrder\": 1");
        s.Load(upper, 3, missile);
        s.Load(lower, 3, missile);
        for (var k = 0; k < 6; k++)
            s.Part("Missile Cell Door", shell, $"door{k}", "hang");
        if (hoist)
            Magazine(s, s.Part("Reload Hoist S", shell, "hoist", "back", spin: BoxHoistSpin), missile, magFill);
        return Text(name, 2, 3,
            about ?? $"A 2x3 missile battery: six radar-guided missiles in an armoured box proud of the hull, two racks of three behind a door each, fired as a salvo by the plug's Data 1 (each door opens for its missile), with a Reload Hoist and two magazine racks of four (half full) hanging under the plate that load the box again. Fit it to a Module Socket 2x3 in Opening style at least {BoxDepth:0.0#} m deep, the box's front clear: it fires along the socket's -z. A Reload Hoist beside the socket with its Chute out into the plate's Chute A fills the magazine from the ship.",
            by, s, [upper, lower]);
    }

    /// <summary>The Missile Cells battery's blueprint, as <see cref="BoxBlueprint"/>.</summary>
    public static string CellsBlueprint(string name = "Module Missile Cells 3x3", string missile = Missile, bool hoist = true, int magFill = 2, string? about = null, string by = By)
    {
        var s = new Steps();
        s.Add($"{{ \"part\": \"Module Plug 3x3\", \"config\": {{ {Primary} }} }}");
        var well = s.Part("Missile Cell Well", 0, "s1.1", "base");
        var a = s.Part(Rack(2), well, "rack0", "top", spin: CellRackSpin, config: "\"fireOrder\": 1");
        var b = s.Part(Rack(2), well, "rack1", "top", spin: CellRackSpin, config: "\"fireOrder\": 1");
        s.Load(a, 2, missile, CellMissileSpin);
        s.Load(b, 2, missile, CellMissileSpin);
        for (var k = 0; k < 4; k++)
            s.Part("Missile Cell Door", well, $"hatch{k}", "hang", spin: k < 2 ? HatchSpinPlus : HatchSpinMinus);
        if (hoist)
            Magazine(s, s.Part("Reload Hoist S", well, "hoist", "back", spin: CellHoistSpin), missile, magFill);
        return Text(name, 3, 3,
            about ?? $"A 3x3 vertical-launch missile battery: four radar-guided missiles standing nose up in a deep well, flush under the hull behind a hatch each, fired as a salvo by the plug's Data 1 (each hatch opens for its missile; each runs straight out on its motor before it turns), with a Reload Hoist and two magazine racks of four (half full) on the well's floor that load the cells again. Fit it to a Module Socket 3x3 in Opening style at least {CellsDepth:0.0#} m deep. A Reload Hoist beside the socket with its Chute out into the plate's Chute A fills the magazine from the ship.",
            by, s, [a, b]);
    }

    /// <summary>A hoist's two magazine racks of four, <paramref name="fill"/> missiles on each.</summary>
    private static void Magazine(Steps s, int hoist, string missile, int fill)
    {
        var magA = s.Part(Rack(MagazineMost), hoist, "+x", "top", spin: MagSpin);
        var magB = s.Part(Rack(MagazineMost), hoist, "-x", "top", spin: MagSpin);
        s.Load(magA, fill, missile);
        s.Load(magB, fill, missile);
    }

    /// <summary>An open launcher rack's name: one row of <paramref name="columns"/> stations, as the batteries' (a pylon's rack).</summary>
    public static string RackName(int columns) => Rack(columns);

    /// <summary>An open launcher rack made to its missile (Weapon Designer brief L1): one row of <paramref name="columns"/> stations <paramref name="pitchMm"/> across and <paramref name="lengthMm"/> long.</summary>
    public static string RackName(int columns, int pitchMm, int lengthMm) => $"Ord Rack (1x{columns} grid {pitchMm}x{lengthMm})";

    /// <summary>The batteries' step turns, for the Weapon Designer's launchers made to their missile (WeaponDesign.Launch.cs), which step the same way.</summary>
    public const int BoxHoistSpinOf = BoxHoistSpin, CellHoistSpinOf = CellHoistSpin, CellRackSpinOf = CellRackSpin, CellMissileSpinOf = CellMissileSpin, HatchSpinPlusOf = HatchSpinPlus;

    // The turns about each step's socket (ConstructBuild's spin) that put a part the way round its battery wants it.
    private const int BoxHoistSpin = 0, CellHoistSpin = 0, MagSpin = 0, CellRackSpin = 2, HatchSpinPlus = 1, HatchSpinMinus = 2, CellMissileSpin = 2;

    public void Make(PartOutput o)
    {
        if (CellY + MissileHalf > HatchTop - FrameT - 0.02 || CellY - MissileHalf < -WellD + Wall + 1.6)
            throw new InvalidOperationException($"Missile Cell Well: its cells ({CellY - MissileHalf:0.00} to {CellY + MissileHalf:0.00} m) must stand under the hatch frame and over the hoist and its magazine");
        WriteParts(o, Out, [("", BoxShell()), ("", Door()), ("", Well())]);
        o.File($"{BpOut}/ModuleMissileBox.json", BoxBlueprint());
        o.File($"{BpOut}/ModuleMissileCells.json", CellsBlueprint());
    }
}
