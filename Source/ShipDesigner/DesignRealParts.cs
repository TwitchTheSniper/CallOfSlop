using System.Text;
using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// Pieces built as the game's own parts (Sean, 2026-12-02: "where possible, I would like to use existing parts with function"; brief A of
/// /mnt/project-files/ship-designer-parts/BRIEFS.md). One table, <see cref="Table"/>: a piece kind and the game parts it may be, by name, each
/// with its file under Constructs/Parts (the web page's built-in copy, tools/ship-designer). A kind in the table keeps its name, its palette
/// group and how it is placed; only its route changes: the game builds it as the real part (DesignParts.Real.cs, <c>Element.Real</c>), which
/// works, saves, recycles and goes over the wire as the loose part does, and the designer draws that part's own shape. A kind not in the table
/// is untouched.
/// <list type="bullet">
/// <item><b>In a room</b> (<see cref="Real.Skin"/> false): placed as the room's furniture is (<see cref="DesignSeats.PlaceOf"/>: on the floor, or
/// backed onto the nearest wall, facing in), with the part's own footprint and height in place of the drawing's (<see cref="Half"/>). The part's
/// footprint's middle and lowest face stand on that point, its +Z the way the piece faces, turned to the nearest square turn
/// (<see cref="DesignCatalogue.Axes"/>).</item>
/// <item><b>On the skin</b> (<see cref="Real.Skin"/> true): the part stands square to the ship on a small designer-drawn pad (<see cref="Pad"/>)
/// that fills from the curved skin up to a flat top, as a mining bucket's pad does (DesignMining). Past <see cref="MaxTilt"/> between the skin
/// and the part's square turn the checks warn.</item>
/// <item><b>Size</b>: a real part has the sizes the game makes and no others: the piece's Size is always 1 and <see cref="Real.Sizes"/> is the
/// pick (<see cref="Piece.Part"/>, empty for the first).</item>
/// <item><b>Mirror and Pair</b>: a copy is the part turned, never mirrored, so a part that is not the same across its own x (<see cref="Symmetric"/>)
/// refuses them until a left and a right exist.</item>
/// </list>
/// </summary>
public static partial class DesignRealParts
{
    /// <summary>
    /// A kind built as a game part: the parts it may be (the first the default), each its name and file under Constructs/Parts; on the skin or
    /// in a room. <paramref name="Back"/>: the part faces its own -z (a seat's sitter: Construct.SeatForward), so it is turned half round to
    /// face the piece's way. On the skin, <paramref name="Out"/> is the part's own axis that points out of the skin ("+y" stands on its pad,
    /// "-y" hangs from it: a grapple, a cutter; "-x" a hoist's trunk going in along +x), and <paramref name="Inside"/> puts it under the skin
    /// with no pad (a magazine, an ammo socket: the part's face towards the skin just under the skin's lowest point over its footprint).
    /// </summary>
    /// <paramref name="Kit"/>: a kind made of several parts (brief E, DesignRealParts.Kits.cs): an RCS quad's four jets round a block, a leg pod's moving parts.
    public sealed record Real(string Kind, (string Part, string File)[] Sizes, bool Skin, bool Back = false, string Out = "+y", bool Inside = false, KitKind Kit = KitKind.None);

    private static readonly (string, string)[] Containers =
    [
        ("Standard Container 1m", "Containers/StandardContainer1m.json"),
        ("Standard Container 2m", "Containers/StandardContainer2m.json"),
        ("Standard Container 3m", "Containers/StandardContainer3m.json"),
    ];

    private static readonly (string, string)[] Tanks =
    [
        ("Ship Fuel Tank S", "ShipFittings/ShipFuelTankS.json"),
        ("Ship Fuel Tank L", "ShipFittings/ShipFuelTankL.json"),
    ];

    private static readonly (string, string)[] Floods =
    [
        ("Floodlight", "Systems/Lights/Floodlight.json"),
        ("Floodlight Medium", "Systems/Lights/FloodlightMedium.json"),
        ("Floodlight Large", "Systems/Lights/FloodlightLarge.json"),
    ];

    private static readonly (string, string)[] Clamps =
    [
        ("Docking Clamp", "Systems/Launch/DockingClamp.json"),
        ("Docking Clamp Medium", "Systems/Launch/DockingClampMedium.json"),
        ("Docking Clamp Large", "Systems/Launch/DockingClampLarge.json"),
        ("Docking Clamp Capital", "Systems/Launch/DockingClampCapital.json"),
    ];

    private static readonly (string, string)[] SmallShelves =
    [
        ("Shelf Bay 0.5", "Shelves/Small/ShelfBay0p5.json"),
        ("Shelf Bay 1", "Shelves/Small/ShelfBay1.json"),
        ("Tall Shelf Bay 1", "Shelves/Small/TallShelfBay1.json"),
    ];

    private static readonly (string, string)[] Racks =
    [
        ("Medium Shelf Bay 1", "Shelves/Medium/MediumShelfBay1.json"),
        ("Medium Shelf Bay 2", "Shelves/Medium/MediumShelfBay2.json"),
        ("Medium Shelf Bay 4", "Shelves/Medium/MediumShelfBay4.json"),
    ];

    /// <summary>The seat's two parts: the Helm is the Bridge Helm, every other role a Crew Station (<see cref="PartOf"/> picks by role, never by size).</summary>
    public const string Helm = "Bridge Helm", Station = "Crew Station";

    /// <summary>A kind's sizes with <paramref name="first"/> (an index into <paramref name="set"/>) first, the rest in their order.</summary>
    private static (string, string)[] First((string, string)[] set, int first) => [set[first], .. set.Where((_, i) => i != first)];

    /// <summary>
    /// The table. Brief A's proof pieces (two in rooms, a cargo container in three sizes, one on the skin); brief B the rooms' furniture (Sean,
    /// 2026-12-02); brief C adds the skin's systems; brief D its new parts (ShipFittingParts). Every file named here is built into the web page (tools/ship-designer/ShipDesigner.Web.csproj).
    /// </summary>
    public static readonly Real[] Table =
    [
        new("Locker", [("Locker", "Interior/Furniture/Locker.json")], false),
        new("Crash couch", [("Crash Couch", "CrewFittings/CrashCouch.json")], false),
        new("Container 1 m", First(Containers, 0), false),
        new("Container 2 m", First(Containers, 1), false),
        new("Container 3 m", First(Containers, 2), false),
        new("Long-range sensor", [("Long Range Sensor", "Systems/Control/LongRangeSensor.json")], true),
        // ---- brief B: the rooms' furniture
        new(DesignSeats.Kind, [(Helm, "Systems/Control/BridgeHelm.json"), (Station, "Systems/Control/CrewStation.json"), (DesignVehicles.DriverSeat, "Seat.json")], false, Back: true),
        new("Battery bank", [("Ship Battery Bank", "ShipPower/ShipBatteryBank.json")], false),
        new("Power board", [("Power Board", "Interior/Furniture/PowerBoard.json")], false),
        new("Life support unit", [("Life Support Unit", "Eva/LifeSupportUnit.json")], false),
        new("Oxygen tanks", [("Oxygen Tank", "Eva/OxygenTank.json")], false),
        new("Gravity generator", [("Gravity Generator", "Gravity/GravityGenerator.json")], false),
        new("Water tank", [("Fluid Tank", "FluidTanks/FluidTank.json")], false),
        new("Container cradle", [("Container Cradle 2x2", "Containers/ContainerCradle2x2.json")], false),
        new("Crate stack", [("Crate Stack", "Body/CrateStack.json")], false),
        new("Shelf bay 0.5", First(SmallShelves, 0), false),
        new("Shelf bay 1", First(SmallShelves, 1), false),
        new("Tall shelf bay 1", First(SmallShelves, 2), false),
        new("Store rack 1", First(Racks, 0), false),
        new("Store rack 2", First(Racks, 1), false),
        new("Store rack 4", First(Racks, 2), false),
        new("Smart terminal", [("Smart Terminal", "Shelves/SmartTerminal.json")], false),
        new("Bunk", [("Bunk", "Bunk.json")], false),
        new("Suit locker", [("Space Suit Locker", "Eva/SpaceSuitLocker.json")], false),
        new("MMU dock", [("MMU Dock", "Eva/MMUDock.json")], false),
        new("Chart table", [("Chart Table", "Interior/Furniture/ChartTable.json")], false),
        new("Engineer's panel", [("Engineer's Panel", "Interior/Furniture/EngineersPanel.json")], false),
        new("Gunnery console", [("Gunnery Console", "CrewFittings/GunneryConsole.json")], false),
        new("Mess table", [("Ship Mess Table", "Ship/ShipMessTable.json")], false),
        new("Galley range", [("Ship Galley Range", "Ship/ShipGalleyRange.json")], false),
        new("Coffee station", [("Galley Coffee Station", "CrewFittings/GalleyCoffeeStation.json")], false),
        new("Toilet", [("Ship Toilet", "Ship/ShipToilet.json")], false),
        new("Shower", [("Shower Stall", "Ship/ShowerStall.json")], false),
        new("Basin", [("Ship Basin", "Ship/ShipBasin.json")], false),
        new("Med bed", [("Medical Station", "Interior/Furniture/MedicalStation.json")], false),
        new("Medicine cabinet", [("Medicine Cabinet", "Interior/Furniture/MedicineCabinet.json")], false),
        new("Repair bench", [("Repair Station", "Interior/Furniture/RepairStation.json")], false),
        new("Tool rack", [("Tool Rack", "Interior/Furniture/ToolRack.json")], false),
        new("Gun rack", [("Gun Rack", "Interior/Furniture/GunRack.json")], false),
        new("Ammo crates", [("Ammo Crate", "Weapons/AmmoCrate.json")], false),
        new("Jump drive", [("Jump Drive", "Space/JumpDrive.json")], false),
        // Brief C, skin systems (2026-12-02): each the game's part, working as it does loose.
        new("Floodlight S", [Floods[0], Floods[1], Floods[2]], true),
        new("Floodlight M", [Floods[1], Floods[0], Floods[2]], true),
        new("Floodlight L", [Floods[2], Floods[1], Floods[0]], true),
        new("Tow eye", [("Tow Eye", "TowEye.json")], true),
        new("Tow hitch", [("Tow Hitch", "TowHitch.json")], true),
        new("Docking clamp S", [Clamps[0], Clamps[1], Clamps[2], Clamps[3]], true),
        new("Docking clamp M", [Clamps[1], Clamps[0], Clamps[2], Clamps[3]], true),
        new("Docking clamp L", [Clamps[2], Clamps[1], Clamps[3], Clamps[0]], true),
        new("Docking clamp Capital", [Clamps[3], Clamps[2], Clamps[1], Clamps[0]], true),
        new("Magnetic lock", [("Magnetic Lock", "Systems/Launch/MagneticLock.json"), ("Magnetic Lock Medium", "Systems/Launch/MagneticLockMedium.json")], true),
        new("Hull grapple", [("Hull Grapple", "Boarding/HullGrapple.json")], true, Out: "-y"),
        new("Breaching cutter", [("Breaching Cutter", "Boarding/BreachingCutter.json")], true, Out: "-y"),
        new("Ammo socket", [("Ammo Socket", "Ammo/AmmoSocket.json")], true, Inside: true),
        new("Shell magazine", [("Shell Magazine Large", "Systems/Weapons/ShellMagazineLarge.json"), ("Shell Magazine Medium", "Systems/Weapons/ShellMagazineMedium.json")], true, Inside: true),
        // Brief D's new parts (ShipFittingParts in the part kit): the designer's drawings made loose parts.
        new("Fuel tank S", [Tanks[0], Tanks[1]], false),
        new("Fuel tank L", [Tanks[1], Tanks[0]], false),
        new("Air scrubber", [("Air Scrubber", "ShipFittings/AirScrubber.json")], false),
        new("Sensor mast", [("Sensor Mast", "ShipFittings/SensorMast.json")], true),
        new(DesignFurnishings.CrewConsole, [("Crew Console", "ShipFittings/CrewConsole.json")], false),
        new(DesignFurnishings.CrewBench, [("Crew Hiring Bench", "ShipFittings/CrewHiringBench.json")], false),
        new(DesignFurnishings.SensorConsole, [("Sensor Console", "ShipFittings/SensorConsole.json")], false),
        new(DesignFurnishings.CommsConsole, [("Comms Console", "ShipFittings/CommsConsole.json")], false),
        new(DesignArmour.Console, [("Utilities Console", "ShipFittings/UtilitiesConsole.json")], false),
        new("Radiator", [("Hull Radiator", "ShipFittings/HullRadiator.json")], true),
        // Brief E (Sean, 2026-12-02): the RCS quads and the landing legs, the game's own parts (DesignRealParts.Kits.cs).
        new("RCS quad", [("RCS Thruster", "Ship/RCSThruster.json")], true, Kit: KitKind.Quad),
        new("Heavy RCS", [("Heavy RCS Thruster", "Ship/HeavyRCSThruster.json")], true, Kit: KitKind.Quad),
        new("Landing leg", [.. LegPodSizes.Select(z => ($"Leg Pod Housing {z}", $"LegPods/LegPodHousing{z}.json"))], true, Out: "-y", Kit: KitKind.LegPod),
        // The Vehicle Designer's wheels, power and fuel (Sean, 2026-12-04): DesignVehicles.
        .. DesignVehicles.Table,
    ];

    /// <summary>Kinds retired by brief B, and the kind an old design's piece becomes on load (Cargo racks: the Store racks hold, list and chute; Sean, 2026-12-02).</summary>
    public static string Retired(string kind) => kind switch
    {
        "Cargo racks" => "Store rack 2",
        _ => kind,
    };

    /// <summary>Degrees between the skin and a skin part's square turn past which the checks warn (as a turret's tilt does).</summary>
    public const double MaxTilt = 15;

    /// <summary>A skin pad's margin round the part's footprint, its plate's thickness over the skin's highest point under it, and how far it sinks below the lowest (m).</summary>
    public const double PadMargin = 0.05, PadThick = 0.04, PadSink = 0.06;

    public static Real? Of(string kind) => Array.Find(Table, r => r.Kind == kind);

    public static bool Is(string kind) => Of(kind) is not null;

    /// <summary>The part a piece is built as: its pick, else its kind's first (null: not a table kind).</summary>
    public static string? PartOf(Piece p) => Of(p.Kind) is not { } r ? null : ByRole(r) ? (p.Part == DesignVehicles.DriverSeat ? p.Part : p.Role == DesignSeats.DefRole ? Helm : Station)
        : p.Part.Length > 0 && Array.Exists(r.Sizes, s => s.Part == p.Part) ? p.Part : r.Sizes[0].Part;

    /// <summary>A kind whose part follows its role, not a pick (the seat).</summary>
    private static bool ByRole(Real r) => r.Kind == DesignSeats.Kind;

    /// <summary>A table kind's axes in its place: <see cref="DesignCatalogue.Axes"/>, turned half round for a part that faces its -z (<see cref="Real.Back"/>).</summary>
    public static (double[] X, double[] Y, double[] Z) Axes(Real r, DesignScene.Place w)
    {
        var (x, y, z) = DesignCatalogue.Axes(w);
        return r.Back ? ([-x[0], -x[1], -x[2]], y, [-z[0], -z[1], -z[2]]) : (x, y, z);
    }

    // ---- the part's shape: the game's (DesignCatalogue.Shapes) where there is a game, else the file built into the page

    /// <summary>A table part's bounds (part frame) and mass, or null when neither the game nor the page knows it.</summary>
    public static (double[] Min, double[] Max, double Kg)? Bounds(string part)
    {
        if (DesignCatalogue.Shapes?.Invoke(part) is { } s)
            return (s.Min, s.Max, s.Kg);
        if (FileOf(part) is { } file && DesignEngines.PartFile(part, file) is { Known: true } f)
            return (f.Min, f.Max, f.Kg);
        return null;
    }

    private static string? FileOf(string part)
    {
        foreach (var r in Table)
            foreach (var s in r.Sizes)
                if (s.Part == part)
                    return s.File;
        foreach (var z in LegPodSizes) // (a leg pod's moving parts: DesignRealParts.Kits.cs)
            foreach (var k in PodKit(z))
                if (k.Part == part)
                    return k.File;
        if (part.EndsWith(" Hub Motor", StringComparison.Ordinal)) // (a wheel's hub: DesignRealParts.Wheels.cs)
            return HubOf(part.StartsWith("Medium ", StringComparison.Ordinal) ? "Medium " : "").File;
        return null;
    }

    /// <summary>A piece's part's half width (X), half depth (Z) and height in its frame, for placing it in a room; null: not a table kind, or unknown.</summary>
    public static (double Hx, double Hz, double H)? Half(Piece p) =>
        PartOf(p) is { } part && Bounds(part) is { } b ? ((b.Max[0] - b.Min[0]) * 0.5, (b.Max[2] - b.Min[2]) * 0.5, b.Max[1] - b.Min[1]) : null;

    /// <summary>A piece's mass, kg (its part's; a skin part's pad is weighed as drawn surface by the caller). 0: unknown.</summary>
    public static double Kg(Piece p) => PartOf(p) is { } part && Bounds(part) is { } b ? b.Kg + KitKg(p, Of(p.Kind)!, part) : 0;

    private static readonly Dictionary<(string, int), bool> Symmetry = new();

    /// <summary>
    /// Whether a part is the same across its own x (each visible box but its details has its twin at -x, the same colour): a turned copy is then a true mirror.
    /// Unknown parts count as symmetric (nothing to refuse by).
    /// </summary>
    public static bool Symmetric(string part, int axis = 0)
    {
        lock (Symmetry)
            if (Symmetry.TryGetValue((part, axis), out var have))
                return have;
        List<(double X0, double Y0, double Z0, double X1, double Y1, double Z1, string C)> boxes = [];
        if (DesignCatalogue.Shapes?.Invoke(part) is { } s)
            boxes.AddRange(s.Boxes.Select(b => (b.X0, b.Y0, b.Z0, b.X1, b.Y1, b.Z1, b.Colour)));
        else if (FileOf(part) is { } file && DesignEngines.PartFile(part, file) is { Known: true } f)
            boxes.AddRange(f.Boxes.Select(b => (b.X0, b.Y0, b.Z0, b.X1, b.Y1, b.Z1, b.Colour)));
        else
            return true;
        // (a detail is left out: a box under a litre, a bolt head, or a plate under 2 cm thick and 5 litres, a label or a stencil; a
        // turned copy may keep one on the other side. A Standard Container's name plate is on one end's left only.)
        const double Tol = 0.002;
        static bool Detail(double dx, double dy, double dz) => dx * dy * dz < 0.001 || Math.Min(dx, Math.Min(dy, dz)) < 0.02 && dx * dy * dz < 0.005;
        boxes.RemoveAll(b => Detail(b.X1 - b.X0, b.Y1 - b.Y0, b.Z1 - b.Z0));
        // (across its own x, or its y for a part that lies with its y across the ship: Real.Out "-x" or "+x")
        if (axis == 1)
            boxes = boxes.Select(b => (b.Y0, b.X0, b.Z0, b.Y1, b.X1, b.Z1, b.C)).ToList();
        var same = boxes.All(a => boxes.Any(b => Math.Abs(b.X0 + a.X1) < Tol && Math.Abs(b.X1 + a.X0) < Tol && Math.Abs(b.Y0 - a.Y0) < Tol && Math.Abs(b.Y1 - a.Y1) < Tol
            && Math.Abs(b.Z0 - a.Z0) < Tol && Math.Abs(b.Z1 - a.Z1) < Tol && b.C == a.C));
        lock (Symmetry)
            Symmetry[(part, axis)] = same;
        return same;
    }

    /// <summary>Why a piece can't be mirrored or paired (its part isn't the same across its x), or null.</summary>
    /// A leg pod is exempt (brief E): its turned copy works as it does, its nose aft, its canopies and leg hung on its own sockets.
    public static string? NoMirror(Piece p) =>
        Of(p.Kind) is not { Kit: KitKind.LegPod or KitKind.Wheel } && PartOf(p) is { } part && !Symmetric(part, Of(p.Kind) is { Out: "-x" or "+x" } ? 1 : 0) ? $"the {part} is not the same on both sides: a mirrored copy would be it turned, so mirror and pair wait for a left and a right one" : null;

    // ---- the pad on the skin

    /// <summary>
    /// A skin part's pad in its square frame (<see cref="DesignCatalogue.Axes"/> of the piece's place, origin the piece's foot on the skin): its
    /// half sizes, its bottom and top (the part's foot stands on the top), and the angle between the skin and the square turn (degrees).
    /// The skin under it is taken as the plane at the foot; the pad sinks <see cref="PadSink"/> past its lowest point and stands
    /// <see cref="PadThick"/> over its highest. (The part's bounds as it stands upright: <see cref="Stand"/> for any other way up.)
    /// </summary>
    public static (double Hx, double Hz, double Bottom, double Top, double Tilt) Pad(DesignScene.Place w, double[] min, double[] max) =>
        PadOf(w, (max[0] - min[0]) * 0.5 + PadMargin, (max[2] - min[2]) * 0.5 + PadMargin);

    private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

    private static double[] Neg(double[] a) => [-a[0], -a[1], -a[2]];

    private static (double Hx, double Hz, double Bottom, double Top, double Tilt) PadOf(DesignScene.Place w, double hx, double hz)
    {
        var (x, y, z) = DesignCatalogue.Axes(w);
        var n = w.Y;
        var ny = Math.Max(0.2, Dot(n, y));
        double lo = 0, hi = 0;
        for (var i = 0; i < 4; i++)
        {
            double u = (i & 1) == 0 ? -hx : hx, v = (i & 2) == 0 ? -hz : hz;
            var h = -(u * Dot(n, x) + v * Dot(n, z)) / ny; // (the skin plane's height over the square frame's floor at that corner)
            (lo, hi) = (Math.Min(lo, h), Math.Max(hi, h));
        }
        var tilt = Math.Acos(Math.Clamp(Dot(n, y) / Math.Max(1e-9, Math.Sqrt(Dot(n, n))), -1, 1)) * 180 / Math.PI;
        return (hx, hz, lo - PadSink, hi + PadThick, tilt);
    }

    /// <summary>How far an inside part's face towards the skin stands under the skin's lowest point over its footprint (m).</summary>
    public const double InsideGap = 0.03;

    /// <summary>The part's own axes in the ship for a skin kind: the square turn (<see cref="DesignCatalogue.Axes"/>) with its <see cref="Real.Out"/> axis out of the skin.</summary>
    public static (double[] X, double[] Y, double[] Z) PartAxes(Real r, DesignScene.Place w)
    {
        var (x, y, z) = DesignCatalogue.Axes(w);
        return r.Out switch
        {
            "-y" => (Neg(x), Neg(y), z),
            "-x" => (Neg(y), x, z),
            "+x" => (y, Neg(x), z),
            _ => (x, y, z),
        };
    }

    /// <summary>
    /// How a skin kind's part stands at a place: its axes in the ship (<see cref="PartAxes"/>), the point of the part (its frame) that goes on
    /// the skin's side (on the pad: its face towards the hull; inside: its face towards the skin; the middle across both other axes), how far
    /// that point is from the piece's foot along the square frame's up (the pad's top; inside, under the skin: negative), and the pad
    /// (<see cref="Pad"/>; for an inside part only its bottom and tilt are read, it draws none).
    /// </summary>
    public static (double[] X, double[] Y, double[] Z, double[] Foot, double Lift, (double Hx, double Hz, double Bottom, double Top, double Tilt) Pad) Stand(Real r, DesignScene.Place w, double[] min, double[] max)
    {
        var (px, py, pz) = PartAxes(r, w);
        var (x, _, z) = DesignCatalogue.Axes(w);
        double[] sz = [max[0] - min[0], max[1] - min[1], max[2] - min[2]];
        double Ext(double[] a) => (Math.Abs(Dot(px, a)) * sz[0] + Math.Abs(Dot(py, a)) * sz[1] + Math.Abs(Dot(pz, a)) * sz[2]) * 0.5;
        var pad = PadOf(w, Ext(x) + PadMargin, Ext(z) + PadMargin);
        var ax = r.Out[1] - 'x';
        double[] foot = [(min[0] + max[0]) * 0.5, (min[1] + max[1]) * 0.5, (min[2] + max[2]) * 0.5];
        foot[ax] = (r.Out[0] == '+') == r.Inside ? max[ax] : min[ax];
        return (px, py, pz, foot, r.Inside ? pad.Bottom + PadSink - InsideGap : pad.Top, pad);
    }

    /// <summary>A skin part's pad's mass (its surface at <see cref="DesignStats.PieceKgPerM2"/>, as the game weighs a piece's drawn surface); 0 for any other.</summary>
    public static double PadKg(ShipDesign d, Piece p)
    {
        if (Of(p.Kind) is not { Skin: true, Inside: false } r || PartOf(p) is not { } part || Bounds(part) is not { } b || d.Hull(p.Hull) is not { } h)
            return 0;
        var where = DesignScene.Where(h, p);
        var pad = r.Kit == KitKind.Wheel && WheelStand(p, where) is { } ws ? ws.Pad : Stand(r, where, b.Min, b.Max).Pad; // (a wheel's pad is its hub's: DesignRealParts.Wheels.cs)
        double w = 2 * pad.Hx, l = 2 * pad.Hz, t = pad.Top - pad.Bottom;
        if (Quad(p, where) is { } q)
            (w, l, t) = (2 * q.Half, 2 * q.Half, q.Pad.Top + q.H - q.Pad.Bottom); // (a quad's block)
        return 2 * (w * l + w * t + l * t) * DesignStats.PieceKgPerM2;
    }

    /// <summary>What keeps hull cladding clear round a skin part: its pad's half sizes (null: not a skin table kind).</summary>
    public static (double Hx, double Hz, bool Round)? FootprintOf(Piece p)
    {
        if (Of(p.Kind) is not { Skin: true } r || PartOf(p) is not { } part || Bounds(part) is not { } b)
            return null;
        if (r.Inside)
            return (0.05, 0.05, false); // (under the skin: nothing on it to keep cladding off)
        // (a place with no slope: the part's turn on it gives its footprint's half sizes)
        var flat = new DesignScene.Place([0, 0, 0], [1, 0, 0], [0, 1, 0], [0, 0, 1]);
        if (Quad(p, flat) is { } q)
            return (q.Half + 0.05, q.Half + 0.05, false); // (a quad's block: its jets stand out over the cladding)
        var pad = Stand(r, flat, b.Min, b.Max).Pad;
        return (pad.Hx + 0.05, pad.Hz + 0.05, false);
    }

    // ---- drawing

    /// <summary>The part in the mesh's current frame with its point <paramref name="foot"/> at the frame's origin: the game's own shapes where there is a game, else its file's boxes.</summary>
    private static void DrawPart(DesignMesh m, string part, double[] foot)
    {
        var drawn = false;
        if (DesignEngines.GameMesh is not null)
            m.Within(-foot[0], -foot[1], -foot[2], [1, 0, 0], [0, 1, 0], [0, 0, 1], () => drawn = DesignEngines.DrawGame(m, part));
        if (drawn)
            return;
        if (DesignCatalogue.Shapes?.Invoke(part) is { } s)
        {
            if (s.Boxes.Count == 0)
                m.Box(s.Min[0] - foot[0], s.Min[1] - foot[1], s.Min[2] - foot[2], s.Max[0] - foot[0], s.Max[1] - foot[1], s.Max[2] - foot[2], PieceKinds.Gun);
            foreach (var bx in s.Boxes)
                m.Box(bx.X0 - foot[0], bx.Y0 - foot[1], bx.Z0 - foot[2], bx.X1 - foot[0], bx.Y1 - foot[1], bx.Z1 - foot[2], bx.Colour);
            return;
        }
        if (FileOf(part) is { } file)
            m.Within(-foot[0], -foot[1], -foot[2], [1, 0, 0], [0, 1, 0], [0, 0, 1], () => DesignEngines.DrawPart(m, DesignEngines.PartFile(part, file)));
    }

    // ---- saving, the page's fields

    /// <summary>A new piece of a table kind: its Size 1, and no mirror or pair on a part that isn't the same on both sides.</summary>
    public static void Init(Piece p)
    {
        if (!Is(p.Kind))
            return;
        p.Size = 1;
        if (NoMirror(p) is not null)
            (p.Mirror, p.Pair) = (false, false);
    }

    /// <summary>What this module does in every piece's life: saving, reading, drawing, the page's fields, keys and checks (<see cref="PieceFamily"/>).</summary>
    internal sealed class Family : PieceFamily
    {
        public override void Init(ShipDesign d, Piece p) => DesignRealParts.Init(p); // (a piece built as a game part: its own size)

        public override bool DrawsGameParts => true;

        /// <summary>Draws a table kind's piece at its place (its frame set here, at the part's own size); false for any other kind.</summary>
        public override bool Draw(ShipDesign d, Piece p, DesignScene.Place w, DesignMesh m, bool shut)
        {
            if (Of(p.Kind) is not { } r || PartOf(p) is not { } part)
                return false;
            var (x, y, z) = Axes(r, w);
            double[] o = [w.O[0] - w.Y[0] * p.Recess, w.O[1] - w.Y[1] * p.Recess, w.O[2] - w.Y[2] * p.Recess];
            m.Frame(o[0], o[1], o[2], x, y, z);
            double[] In(double[] a) => [Dot(a, x), Dot(a, y), Dot(a, z)];
            if (Bounds(part) is not { } b)
            {
                m.Box(-0.4, 0, -0.4, 0.4, 0.8, 0.4, PieceKinds.Gun); // (no game and no file: a marked crate, as a catalogue piece's)
                m.Box(-0.43, 0.3, -0.43, 0.43, 0.36, 0.43, PieceKinds.Amber);
                return true;
            }
            double[] foot = [(b.Min[0] + b.Max[0]) * 0.5, b.Min[1], (b.Min[2] + b.Max[2]) * 0.5];
            if (r.Kit == KitKind.Quad && DrawQuad(p, w, m, part, b.Min, b.Max))
                return true;
            if (r.Kit == KitKind.Wheel && DrawWheel(p, w, m, part))
                return true;
            if (r.Skin)
            {
                var st = Stand(r, w, b.Min, b.Max);
                void Part() => m.Within(0, st.Lift, 0, In(st.X), In(st.Y), In(st.Z), () =>
                {
                    DrawPart(m, part, st.Foot);
                    if (r.Kit == KitKind.LegPod)
                        DrawPodKit(m, part, st.Foot); // (its moving parts, stowed, in the housing's frame)
                });
                if (r.Inside)
                    Part(); // (under the skin, no pad: in the game the piece's element is the part, as in a room)
                else
                {
                    m.Box(-st.Pad.Hx, st.Pad.Bottom, -st.Pad.Hz, st.Pad.Hx, st.Pad.Top, st.Pad.Hz, PieceKinds.Armour);
                    // (the part is the pad's leaf: in the game it is its own real part, so the pad's element leaves it out: DesignParts.Real.cs)
                    m.Leaf(0, Part);
                }
            }
            else
                DrawPart(m, part, foot);
            return true;
        }

        /// <summary>The pick is written only when it isn't the kind's first, so older pieces' files and hashes are unchanged.</summary>
        public override JsonObject Write(Piece p, JsonObject o)
        {
            var r = Of(p.Kind);
            if (r is not null && !ByRole(r) && PartOf(p) is { } part && part != r.Sizes[0].Part)
                o["part"] = part;
            else if (r is not null && ByRole(r) && p.Part == DesignVehicles.DriverSeat)
                o["part"] = p.Part; // (a ground vehicle's seat: the plain Seat whatever its role, DesignVehicles)
            return o;
        }

        /// <summary>A table kind's pick, and its Size put back to 1 (a design saved before its kind was real: the part has its own size).</summary>
        public override Piece Read(JsonObject o, Piece p)
        {
            if (Of(p.Kind) is not { } r)
                return p;
            p.Part = ByRole(r) ? ((string?)o["part"] == DesignVehicles.DriverSeat ? DesignVehicles.DriverSeat : "")
                : (string?)o["part"] is { } part && Array.Exists(r.Sizes, s => s.Part == part) && part != r.Sizes[0].Part ? part : "";
            ReadOld(o, p); // (a Landing leg saved before brief E: the pod nearest its old size)
            p.Size = 1;
            return p;
        }

        /// <summary>The page's fields: the part it is built as, the sizes to pick from, and whether it may be mirrored.</summary>
        public override string SceneJson(ShipDesign d, Piece p, DesignScene.Place w)
        {
            if (Of(p.Kind) is not { } r || PartOf(p) is not { } part)
                return "";
            var sb = new StringBuilder();
            sb.Append(",\"realPart\":").Append(DesignScene.Q(part)).Append(",\"realSizes\":[");
            if (ByRole(r))
                sb.Append(DesignScene.Q(part)); // (a seat's part follows its role: no pick)
            else
                for (var i = 0; i < r.Sizes.Length; i++)
                    sb.Append(i > 0 ? "," : "").Append(DesignScene.Q(r.Sizes[i].Part));
            sb.Append(']');
            if (Bounds(part) is { } b)
                sb.Append(",\"realSize\":[").Append(ShipDesign.S(b.Max[0] - b.Min[0])).Append(',').Append(ShipDesign.S(b.Max[1] - b.Min[1])).Append(',')
                  .Append(ShipDesign.S(b.Max[2] - b.Min[2])).Append("],\"realKg\":").Append(ShipDesign.S(b.Kg));
            if (NoMirror(p) is { } why)
                sb.Append(",\"realNoMirror\":").Append(DesignScene.Q(why));
            return sb.ToString();
        }

        /// <summary>The checks: a part neither the game nor the page knows, a mirrored copy of a part that isn't symmetric, and a skin part tilted past <see cref="MaxTilt"/>.</summary>
        public override void Check(ShipDesign d, DesignScene.Check c)
        {
            foreach (var p in d.Pieces)
            {
                if (Of(p.Kind) is not { } r || PartOf(p) is not { } part)
                    continue;
                if (Bounds(part) is not { } b)
                {
                    if (DesignCatalogue.Shapes is not null)
                        c.Issues.Add(new("warn", $"The game has no part \"{part}\": the {p.Kind} is made as structure", $"piece:{p.Id}"));
                    continue;
                }
                if (Placement.Count(d, p) > 1 && NoMirror(p) is { } why)
                    c.Issues.Add(new("warn", $"The {p.Kind}'s mirrored copy is turned, not mirrored: {why}", $"piece:{p.Id}", DesignFixes.Op("setPiece", ("id", p.Id), ("mirror", false), ("pair", false)), "Make it one piece"));
                if (r.Skin && !r.Inside && r.Kit != KitKind.Wheel && d.Hull(p.Hull) is { } h && Stand(r, DesignScene.Where(h, p), b.Min, b.Max).Pad.Tilt is var tilt and > MaxTilt)
                    c.Issues.Add(new("warn", $"The {p.Kind} stands {tilt:0} degrees off the skin there (it turns in square steps only): its pad is deep; a flatter spot fits it better", $"piece:{p.Id}"));
            }
        }

        /// <summary>The page's setPiece fields of a table kind ("part": one of its sizes; mirror and pair refused on a part that isn't symmetric); an error text, or empty.</summary>
        public override string Set(ShipDesign d, Piece p, JsonObject o)
        {
            if (Of(p.Kind) is not { } r)
                return "";
            if ((string?)o["part"] is { } part && !ByRole(r))
            {
                if (!Array.Exists(r.Sizes, s => s.Part == part))
                    return $"a {p.Kind} is one of {string.Join(", ", r.Sizes.Select(s => s.Part))}";
                p.Part = part == r.Sizes[0].Part ? "" : part;
            }
            p.Size = 1;
            if ((p.Mirror || p.Pair && (bool?)o["pair"] == true) && NoMirror(p) is { } why)
            {
                (p.Mirror, p.Pair) = (false, false);
                return why;
            }
            return "";
        }
    }
}
