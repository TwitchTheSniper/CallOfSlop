namespace CallOfSlop.ShipDesigner;

/// <summary>
/// A ship's interior equipment (Karl, 2026-11-27: "add all of the different parts relevant to ships"): reactors, batteries, life support,
/// tanks, cargo, bunks, lockers, the galley, the heads, the med bay, consoles, benches and racks, each drawn fresh for the designer after
/// the game part it stands for (named in its description), never converted from it. Like the seat (<see cref="DesignSeats"/>, whose
/// socket kind they share) one is dropped on the skin by a room, or linked to one, and stands on that room's floor: a floor one
/// (<see cref="Mount.Floor"/>) at the room's point nearest where it was dropped, a surface one (<see cref="Mount.Surface"/>) backed onto
/// the room's wall nearest that point, facing in. The wall fittings that are generic functions (batteries, lockers, consoles and the rest)
/// moved to the fittings catalogue (<see cref="Fittings"/>, Karl 2026-12-06); what is left here are fixtures and the floor's equipment. In the game each is
/// a solid design element (DesignParts.Pieces.cs makes every piece with a mesh one); what they do there comes later.
/// Frame: X across, Y up off the floor, Z the way it faces (a wall one's back is at -<see cref="Fur.Hz"/>, against the wall).
/// </summary>
public static partial class DesignFurnishings
{
    private const string A = PieceKinds.Armour, G = PieceKinds.Gun, P = PieceKinds.Pale, Am = PieceKinds.Amber, Gl = PieceKinds.Glow;
    private const string Steel = "#6c737b", Water = "#3a7fb0";

    /// <summary>One interior piece: its kind's name and gallery group, half its width (X) and depth (Z), its height, how it meets its room
    /// (on the floor, or backed onto a wall), its description and its drawing.</summary>
    public sealed record Fur(string Name, string Group, double Hx, double Hz, double H, Mount Mount, string Desc, Action<DesignMesh> Draw)
    {
        /// <summary>
        /// The game's storage part it is (Constructs/Parts/Shelves), or null: in a spawned ship it holds and lists as that part does, its slots
        /// and solid boxes the part's own, scaled by the piece's size (DesignParts.Storage.cs). Its drawing here is that part's boxes, the
        /// part's footprint centred on the piece's floor point.
        /// </summary>
        public string? Store { get; init; }

        /// <summary>Where the game part's origin stands in the piece's frame (at Size 1); null: the part's footprint centred on the floor point, its foot on the floor.</summary>
        public double[]? StoreAt { get; init; }

        /// <summary>A Storage Volume's box, inside its walls, in the piece's frame at Size 1 ([x0, y0, z0, x1, y1, z1]); null: not one.</summary>
        public double[]? StoreBox { get; init; }

        /// <summary>Solid boxes drawn here that the game part doesn't have (a bin's walls and floor), in the piece's frame at Size 1, each [x0, y0, z0, x1, y1, z1].</summary>
        public double[][]? StoreSolids { get; init; }
    }

    /// <summary>The gallery's inside groups, in the order they are shown.</summary>
    public static readonly string[] Groups = ["Crew", "Command", "Power", "Life support", "Tanks", "Cargo", "Storage", "Galley", "Hygiene", "Medical", "Armoury", "Drive room", GardenGroup];

    public static readonly Fur[] All =
    [
        // ---- Power
        // (one Ship reactor takes any Reactor Designer design, sized by it, Sean 2026-12-03: DesignReactors; it replaces Reactor S, M and L,
        // read as it on load. Its sizes here are the stand-in's, drawn where there is no game.)
        new(DesignReactors.Kind, "Power", 1.1, 1.1, 2.4, Mount.Floor, "A modular reactor built from a Reactor Designer design: pick a ready design or one of your own in its panel. It is built as the design's own stacks, steam pipes and radiators, its size the design's. Give it a Reactor room.", StandIn),
        // ---- Life support
        new("Gravity generator", "Life support", 1.3, 1.3, 2.2, Mount.Floor, "A deck gravity generator (the game's Gravity Generator): a ring of coils over a lit core.", Real),
        // ---- Tanks
        new("Fuel tank S", "Tanks", 0.8, 0.8, 1.9, Mount.Floor, "A 1.4 m upright fuel tank in its frame (after the Small Fluid Tank).", m => UprightTank(m, 0.7, 1.9, Am)),
        new("Fuel tank L", "Tanks", 1.4, 1.4, 3.0, Mount.Floor, "A 2.6 m upright fuel bunker in its frame (after the Large Fluid Bunker).", m => UprightTank(m, 1.3, 3.0, Am)),
        new("Water tank", "Tanks", 0.7, 1.3, 1.5, Mount.Floor, "A water tank (the game's Fluid Tank).", Real),
        // ---- Cargo
        new("Container 1 m", "Cargo", 0.5, 0.5, 1.0, Mount.Floor, "A 1 m standard container (the game's Standard Container 1m).", Real),
        new("Container 2 m", "Cargo", 1.0, 1.0, 2.0, Mount.Floor, "A 2 m standard container (the game's Standard Container 2m).", Real),
        new("Container 3 m", "Cargo", 1.5, 1.5, 3.0, Mount.Floor, "A 3 m standard container (the game's Standard Container 3m).", Real),
        new("Container cradle", "Cargo", 1.3, 1.3, 0.35, Mount.Floor, "A deck cradle with corner clamps that a 2 m container locks into (the game's Container Cradle 2x2).", Real),
        new("Crate stack", "Cargo", 0.8, 0.6, 1.4, Mount.Floor, "Strapped crates stacked on a pallet (the game's Crate Stack).", Real),
        // ---- Storage (Karl, 2026-11-29: the game's own storage system as pieces): the modular Shelf Bays and the Smart Terminal, each the game part
        new("Storage bin", "Storage", BinHx, BinHz, BinH + 0.4, Mount.Floor, "A walled Storage Volume: one bulk material, or loose parts by kind, up to its brim; its hopper's chutes on the back wall (the game's Storage Volume, walled). Its size scales the bin.", StorageBin)
        {
            Store = "Storage Volume",
            StoreAt = [0, BinH + 0.2, -BinHz + 0.2],
            StoreBox = [-BinHx + BinWall, BinWall, -BinHz + BinWall, BinHx - BinWall, BinH, BinHz - BinWall],
            StoreSolids = [.. BinWalls()],
        },
        // ---- Crew
        new("Crash couch", "Crew", 0.45, 1.05, 1.0, Mount.Floor, "An acceleration couch, padded and harnessed (the game's Crash Couch).", Real),
        // ---- Command
        new("Chart table", "Command", 0.8, 0.5, 1.0, Mount.Floor, "A lit chart table for plotting (the game's Chart Table).", Real),
        // ---- Galley
        new("Mess table", "Galley", 1.2, 0.95, 0.9, Mount.Floor, "A mess table with a bench either side (the game's Ship Mess Table).", Real),
        // ---- Hygiene
        new("Toilet", "Hygiene", 0.25, 0.35, 0.9, Mount.Surface, "A vacuum toilet (the game's Ship Toilet).", Real),
        new("Shower", "Hygiene", 0.45, 0.45, 2.1, Mount.Surface, "A shower stall with a screen (the game's Shower Stall).", Real),
        new("Basin", "Hygiene", 0.3, 0.25, 1.4, Mount.Surface, "A wash basin with a mirror over it (the game's Ship Basin).", Real),
        // ---- Medical
        new("Med bed", "Medical", 0.5, 1.1, 1.5, Mount.Floor, "A treatment bed (the game's Medical Station): it heals whoever lies in it.", Real),
        // ---- Armoury
        new("Ammo crates", "Armoury", 0.7, 0.45, 1.0, Mount.Floor, "An ammunition crate (the game's Ammo Crate).", Real),
        // ---- Drive room
        new("Jump drive", "Drive room", 1.8, 1.8, 3.2, Mount.Floor, "A jump drive (the game's Jump Drive): it jumps the ship between systems.", Real),
        // ---- Hydroponics (Karl, 2026-11-29: DesignFurnishings.Hydroponics.cs)
        .. Gardens,
    ];

    /// <summary>The interior kinds as piece kinds, appended to <see cref="PieceKinds.All"/> (the seat's socket: they stand in a room).</summary>
    public static PieceKind[] Kinds => [.. All.Select(f => new PieceKind(f.Name, f.Group, "skin", "seat", "any room",
        f.Desc + (f.Mount == Mount.Surface ? " Drop it by a room: it stands against the room's nearest wall." : " Drop it by a room: it stands on the room's floor."), f.Draw))];

    /// <summary>A piece built as the game's own part (DesignRealParts): the designer draws the part's own shape, never a drawing of its own.</summary>
    private static void Real(DesignMesh m)
    {
    }

    public static Fur? Of(string kind) => Array.Find(All, f => f.Name == kind);

    /// <summary>A piece's interior record: a catalogue fitting's (its variant's, <see cref="Fittings.FurOf"/>), else its kind's.</summary>
    public static Fur? Of(Piece p) => Fittings.FurOf(p) ?? Of(p.Kind);

    /// <summary>Whether a kind stands in a room as interior equipment: one of these, or a catalogue function.</summary>
    public static bool Is(string kind) => Of(kind) is not null || Fittings.IsFunction(kind);

    /// <summary>A seat with its console as a footprint for <see cref="InDoorway"/>: the chair behind its frame's origin, the desk 0.78 m ahead (DesignSeats.Draw).</summary>
    private static readonly Fur SeatFoot = new(DesignSeats.Kind, "Crew", 0.45, 0.6, 1.3, Mount.Floor, "", _ => { });

    /// <summary>The doorway (a door's foot, or a hatch or shaft through the floor or ceiling) whose clearance an interior piece's footprint
    /// takes, or null: a person needs the door's width and 0.9 m in from its wall (2026-11-27: furniture blocked doors in a walk).</summary>
    private static Opening? InDoorway(ShipDesign d, DesignScene.Check c, Piece p, Fur f, Room r, double height)
    {
        if (DesignSeats.PlaceOf(d, p) is not { } w)
            return null;
        int a = 0, l = d.Stacked ? 1 : 2, u = d.Stacked ? 2 : 1;
        var s = Math.Max(0.25, p.Size);
        // Its footprint's box on the plan: the four corners of its frame's X by Z.
        double a0 = double.MaxValue, a1 = double.MinValue, l0 = double.MaxValue, l1 = double.MinValue;
        foreach (var (cx, cz) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
        {
            double x = cx * f.Hx * s, z = cz * f.Hz * s;
            double pa = w.O[a] + w.X[a] * x + w.Z[a] * z, pl = w.O[l] + w.X[l] * x + w.Z[l] * z;
            (a0, a1, l0, l1) = (Math.Min(a0, pa), Math.Max(a1, pa), Math.Min(l0, pl), Math.Max(l1, pl));
        }
        var floor = w.O[u];
        foreach (var q in c.Doors)
        {
            if (q.IsWindow)
                continue; // (a window's opening)
            var dy = d.Stacked ? floor - q.At[u] : q.At[u] - floor;
            if (DesignScene.IsHole(q) ? dy < -0.5 || dy > height + 0.5 : Math.Abs(dy) > DesignScene.HoleLevel)
                continue; // (a door in this room's walls is at its floor; a hatch or shaft opens in its floor or ceiling)
            // Along its wall, the door's own half; into the room, 0.9 m from the wall (a hole: its half every way).
            double ra = DesignScene.DoorHalf(q), rl = ra;
            if (!DesignScene.IsHole(q))
            {
                var b = d.Box(r);
                var acrossWall = Math.Min(Math.Abs(q.At[a] - b[2 * a]), Math.Abs(q.At[a] - b[2 * a + 1])) < Math.Min(Math.Abs(q.At[l] - b[2 * l]), Math.Abs(q.At[l] - b[2 * l + 1]));
                if (acrossWall) ra = 0.9; else rl = 0.9;
            }
            if (q.At[a] + ra > a0 && q.At[a] - ra < a1 && q.At[l] + rl > l0 && q.At[l] - rl < l1)
                return q;
        }
        return null;
    }

    // ================================================================ drawings
    // (Every box that meets another runs into it by 4 mm or more, so no two faces share a plane; feet stand 4 mm off the floor.)

    /// <summary>A ship reactor drawn where its design isn't built (the web page has no reactor kit): the old Reactor S's drawing.</summary>
    public static void StandIn(DesignMesh m) => Reactor(m, 0.9, 2.4);

    private static void Reactor(DesignMesh m, double r, double h)
    {
        var plinth = 0.3 * h / 2.4;
        m.Box(-r - 0.2, 0.004, -r - 0.2, r + 0.2, plinth, r + 0.2, A);
        m.Frustum(plinth - 0.01, r, h - 0.35 * r, r, 20, G);
        m.Frustum(h - 0.35 * r - 0.01, r, h, r * 0.55, 20, A);
        for (var y = plinth + 0.25 * h; y < h - 0.5 * r; y += 0.22 * h)
            m.Frustum(y, r + 0.08, y + 0.08 * h, r + 0.08, 20, Am);
        m.Frustum(plinth + 0.12 * h, r + 0.03, plinth + 0.18 * h, r + 0.03, 20, Gl, cap0: false, cap1: false); // its lit window band
        foreach (var sx in new[] { -1, 1 }) // coolant pipes down to the plinth
            m.Box(sx * (r + 0.02) - 0.08, plinth - 0.01, -0.08, sx * (r + 0.02) + 0.08, h - 0.6 * r, 0.08, Steel);
    }

    private static void UprightTank(DesignMesh m, double r, double h, string band)
    {
        var f = r + 0.1;
        m.Box(-f, 0.004, -f, f, 0.12, f, A);
        m.Frustum(0.116, r, h - 0.3 * r, r, 18, P);
        m.Frustum(h - 0.3 * r - 0.004, r, h - 0.08, r * 0.4, 18, P);
        m.Frustum(h - 0.084, 0.12, h, 0.12, 8, Steel); // its valve
        m.Frustum(0.4 * h, r + 0.02, 0.4 * h + 0.12, r + 0.02, 18, band, cap0: false, cap1: false);
        foreach (var (sx, sz) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
            m.Box(sx * (f - 0.05) - 0.04, 0.116, sz * (f - 0.05) - 0.04, sx * (f - 0.05) + 0.04, 0.6 * h, sz * (f - 0.05) + 0.04, G);
    }

    private const string ShelfLip = "#c9a21c";

    // A storage bin at Size 1: 2 x 2 m, 1.2 m to its brim, walls and floor as thick as a walled Storage Volume's (ConstructStoreVolume.WallT)
    private const double BinHx = 1.0, BinHz = 1.0, BinH = 1.2, BinWall = 0.15;

    /// <summary>A storage bin's floor and four walls (the floor 4 mm in from the walls, the walls 4 mm in from each other's faces where they meet).</summary>
    private static IEnumerable<double[]> BinWalls()
    {
        double x = BinHx, z = BinHz, t = BinWall, g = 0.004;
        yield return [-x + t + g, 0, -z + t + g, x - t - g, t, z - t - g]; // the floor
        yield return [-x, 0, -z, -x + t, BinH, z]; // the sides, the length of the bin
        yield return [x - t, 0, -z, x, BinH, z];
        yield return [-x + t + g, 0, -z, x - t - g, BinH - g, -z + t]; // the ends, between them
        yield return [-x + t + g, 0, z - t, x - t - g, BinH - g, z];
    }

    /// <summary>A walled Storage Volume: its floor and walls, and the game part's hopper (a 0.4 m box with its chute plates) on the back wall.</summary>
    private static void StorageBin(DesignMesh m)
    {
        const string Wall = "#5d6660", Floor = "#4a524d", Hop = "#46524a";
        var k = 0;
        foreach (var b in BinWalls())
            m.Box(b[0], b[1], b[2], b[3], b[4], b[5], k++ == 0 ? Floor : Wall);
        m.Box(-BinHx + 0.004, BinH, -BinHz + 0.004, BinHx - 0.004, BinH + 0.03, -BinHz + BinWall - 0.004, ShelfLip); // the back wall's cap
        double y = BinH + 0.2, z = -BinHz + 0.2;
        m.Box(-0.2, y - 0.2 + 0.03, z - 0.2, 0.2, y + 0.2, z + 0.2, Hop); // the hopper (its foot on the cap)
        m.Box(-0.19, y + 0.195, z - 0.07, -0.05, y + 0.215, z + 0.07, "#4f9f5a"); // Chute in
        m.Box(0.05, y + 0.195, z - 0.07, 0.19, y + 0.215, z + 0.07, "#c8863a"); // Chute out
    }

    /// <summary>What this module does in every piece's life: saving, reading, drawing, the page's fields, keys and checks (<see cref="PieceFamily"/>).</summary>
    internal sealed class Family : PieceFamily
    {
        /// <summary>A room's interior pieces: too big for their room (warnings, with the room's size).</summary>
        public override void Check(ShipDesign d, DesignScene.Check c)
        {
            foreach (var p in d.Pieces)
            {
                if (DesignSeats.IsSeat(p.Kind) && DesignSeats.RoomOf(d, p) is { } sr)
                {
                    // A seat and its console in a doorway (2026-12-02: the Horizon Freighter's captain's seat stood in the bridge's door, so
                    // nobody could walk through it): the same warning as an interior piece's.
                    var sb = d.Box(sr);
                    if (InDoorway(d, c, p, SeatFoot, sr, d.Stacked ? sb[5] - sb[4] : sb[3] - sb[2]) is { } sq)
                        c.Issues.Add(new("warn", $"The {p.Role} seat stands in {(DesignScene.IsHole(sq) ? "the way of a hatch or ladder" : "a doorway")} of {DesignScene.Name(sr)}: move or turn it, nobody gets past", $"piece:{p.Id}",
                            Fit: Fit.Region(sq.At, DesignScene.DoorHalf(sq))));
                    continue;
                }
                if (Of(p) is not { } f || DesignSeats.RoomOf(d, p) is not { } r)
                    continue;
                var name = Fittings.NameOf(p);
                if ((DesignRealParts.Half(p) ?? DesignReactors.Half(p)) is { } rh)
                    f = f with { Hx = rh.Hx, Hz = rh.Hz, H = rh.H }; // (built as a game part: its own size, DesignRealParts)
                var b = d.Box(r);
                var sd = DesignScene.ShellDepth(r);
                var up = d.Stacked ? b[5] - b[4] : b[3] - b[2];
                var clearUp = Math.Max(0, up - DesignScene.FloorTop(r) - sd);
                double w = Math.Max(0, b[1] - b[0] - (r.ToHull ? 0 : 2 * sd)), l = Math.Max(0, (d.Stacked ? b[3] - b[2] : b[5] - b[4]) - 2 * sd);
                var s = Math.Max(0.25, p.Size);
                var at = PieceFamilies.PlaceOf(d, d.Hull(p.Hull)!, p).O;
                if (p.Up == 0 && f.H * s > clearUp - Tolerances.FitGap) // (a fitting lifted off its floor: its own check, Fittings)
                    c.Issues.Add(new("warn", $"{name} is {f.H * s:0.0} m tall and {DesignScene.Name(r)} is {clearUp:0.0} m clear: make it {(DesignRealParts.Is(p.Kind) ? "a smaller size" : "smaller")} or the room taller", $"piece:{p.Id}",
                        Fit: Fit.Near(f.H * s, clearUp - Tolerances.FitGap, "m tall", true, at, Math.Max(f.Hx, f.Hz) * s)));
                else if (2 * Math.Min(f.Hx, f.Hz) * s > Math.Min(w, l) || 2 * Math.Max(f.Hx, f.Hz) * s > Math.Max(w, l))
                    c.Issues.Add(new("warn", $"{name} doesn't fit on {DesignScene.Name(r)}'s floor ({w:0.0} x {l:0.0} m clear): make it smaller or the room bigger", $"piece:{p.Id}",
                        Fit: Fit.Near(2 * Math.Max(f.Hx, f.Hz) * s, Math.Max(w, l), "m long", true, at, Math.Max(f.Hx, f.Hz) * s)));
                else if (InDoorway(d, c, p, f, r, up) is { } q)
                    c.Issues.Add(new("warn", $"{name} stands in {(DesignScene.IsHole(q) ? "the way of a hatch or ladder" : "a doorway")} of {DesignScene.Name(r)}: move or turn it, nobody gets past", $"piece:{p.Id}",
                        Fit: Fit.Region(q.At, DesignScene.DoorHalf(q))));
            }
        }
    }
}
