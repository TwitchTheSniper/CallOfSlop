using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The modular shelves and the Smart Terminal: Constructs/Parts/Shelves, and the Smart Depot blueprint (docs/sandbox/CONSTRUCTS.md,
/// "Modular shelves" and "The Smart Terminal"). Was tools/constructs/shelf_parts.py.
///
/// A Shelf Bay is open racking (four corner posts, side beams, boards, a low back rail; Hexkey's bays stay cabinets) with one or two tiers
/// of boards, open at the front, on its class's lattice, so bays snap on each other up, along and back to back. Its room is "rack" slots: a
/// slot takes as many of one part as really fit, in rows and layers, and holds them in place on anything that moves. Its slots are "heavy"
/// (storage brief D, Sean 2026-12-05): physics-only parts go on too, by the physics gun or a chute, never by hand. The Large Shelf Bay 4
/// is on the medium lattice (4 x 4 x 2 m), its 2 m slots for engines and gearboxes.
/// </summary>
public sealed class ShelfParts : IPartGenerator
{
    public string Name => "shelf_parts";

    private const string Out = "Constructs/Parts/Shelves";
    public const string LargeBay = "Large Shelf Bay 4"; // (Assembling's Tail and AfterCloche name it)
    private const string BoardC = "#8a6b45", PostC = "#46525e", Brace = "#5a6672", Lip = "#c9a21c";
    private const string Case = "#3f4c5a", Dark = "#2a3036", Screen = "#14323a", Lamp = "#39465a";
    private const double Gap = 0.015; // slots stand this clear of the boxes round them
    private const string HexWhite = "#eceeea", HexBirch = "#d6bf96", HexAsh = "#b5b9b7", HexChar = "#2b2e30", HexPine = "#3e6b5a", HexRubber = "#1e2022"; // (SpaceStationHexkey's palette)

    /// <summary>
    /// The Hexkey Trolley: a flatbed shop trolley, 2 x 1 m, a birch bed on four castors with a pine-gripped handle at one end. Its bed is two
    /// shelf slots, so a part set on it from the hands or let go over it from the physics gun stays put while the trolley moves; it is
    /// pushed with the physics gun (or walked into). Hexkey Orbital stands a row of them at Arrivals.
    /// </summary>
    private static Part Trolley()
    {
        var p = new Part("Hexkey Trolley", Medium, "Shelves", "Hexkey Orbital's flatbed shop trolley: set parts on its bed, push it with the physics gun, through a trade arch to pay.",
            role: "storage", tool: "welder", color: HexChar, group: "Storage");
        const double hx = 1.0, hz = 0.5, deck0 = 0.16, deck1 = 0.22;
        foreach (var x in new[] { -hx + 0.1, hx - 0.1 }) // castors: a fork and a black wheel under each corner, solid, so it stands on them
            foreach (var z in new[] { -hz + 0.1, hz - 0.1 })
            {
                p.Add(Box([x - 0.05, 0.004, z - 0.03], [x + 0.05, 0.1, z + 0.03], HexRubber));
                p.Add(Box([x - 0.04, 0.104, z - 0.045], [x + 0.04, deck0 - 0.004, z + 0.045], HexChar));
            }
        p.Add(Box([-hx, deck0, -hz], [hx, deck1, hz], HexChar)); // the frame
        p.Add(Box([-hx + 0.02, deck1 + 0.004, -hz + 0.02], [hx - 0.02, deck1 + 0.024, hz - 0.02], HexBirch)); // the bed
        foreach (var z in new[] { -hz + 0.02, hz - 0.05 }) // the handle: two uprights, a pine grip
            p.Add(Box([hx - 0.06, deck1 + 0.004, z], [hx - 0.03, 0.996, z + 0.03], HexChar));
        p.Add(Box([hx - 0.075, 1.0, -hz + 0.004], [hx - 0.015, 1.06, hz - 0.004], HexPine));
        p.Sock("bottom", [0, 0, 0], "-y");
        p.Stats(32, 150, 3, seconds: 3.0);
        double floor = deck1 + 0.024 + Gap, roof = 1.04; // (inside the part: its handle is its top)
        p.Set(("storage", Kw(("slots", Py.L(
            Kw(("min", Py.L(-hx + 0.03, floor, -hz + 0.03)), ("max", Py.L(-0.01, roof, hz - 0.03)), ("rack", true), ("heavy", true), ("label", "bed")),
            Kw(("min", Py.L(0.01, floor, -hz + 0.03)), ("max", Py.L(hx - 0.09, roof, hz - 0.03)), ("rack", true), ("heavy", true), ("label", "bed")))))));
        return p;
    }

    /// <summary>
    /// One bay: nx x ny x nz cells of its class, with tiers boards inside. Each tier has slots split evenly across it; the bottom tier's slots
    /// come first, so a save from before the tiers keeps its stacks where they were.
    ///
    /// Open (storage brief D, Sean 2026-12-05): warehouse racking, four corner posts with a beam along each side at every board, the boards
    /// between them and a low rail along each board's back, no back or side panels, so what stands on it is seen from three sides. Closed
    /// (Hexkey's own look): a cabinet of two sides, a back and a top. Either way the slots are the same boxes in the same places (the posts
    /// stand where the sides stood, the back rail where the back stood), so saves and blueprints keep their stacks. Every slot is "heavy":
    /// it takes physics-only parts too (ConstructStorage.RackHolds), set on with the physics gun or by chute.
    /// </summary>
    private static Part Bay(string name, Cls cls, int nx, int ny, int nz, int slots, string desc, int tiers = 1,
        string postC = PostC, string boardC = BoardC, string braceC = Brace, string lipC = Lip, bool open = true, bool big = false)
    {
        var p = new Part(name, cls, "Shelves", desc, role: "storage", tool: "welder", color: postC, group: "Storage");
        double x0 = cls.Lo(), x1 = cls.Hi(nx), y0 = cls.Lo(), y1 = cls.Hi(ny), z0 = cls.Lo(), z1 = cls.Hi(nz);
        var small = cls == Small;
        var board = big ? 0.06 : small ? 0.03 : 0.05;
        var side = big ? 0.08 : small ? 0.03 : 0.05; // the side panels, or the posts' width across
        var back = small ? 0.015 : 0.025; // the back panel, or the back rail's depth
        var inset = small ? 0.01 : 0.02; // boards stand this far behind the sides' front edge, so the sides frame them
        if (!open)
        {
            // The carcass: two sides the full height and depth, a back between them, open only at the front.
            p.Add(Box([x0, y0, z0], [x0 + side, y1, z1]));
            p.Add(Box([x1 - side, y0, z0], [x1, y1, z1]));
            p.Add(Box([x0 + side, y0, z0], [x1 - side, y1, z0 + back], braceC));
        }
        else
        {
            // Four corner posts the full height, each with a foot plate (a detail on the post's outer faces, so it never leaves the part).
            var pd = big ? 0.12 : small ? 0.04 : 0.07; // a post's depth front to back
            foreach (var (xa, xb) in new[] { (x0, x0 + side), (x1 - side, x1) })
                foreach (var front in new[] { false, true })
                {
                    // (the post stands 5 mm in from the bay's face, and a darker punched strip down its outer face stands 4 mm proud of it,
                    // still inside the part: bays back to back never overlap)
                    double za = front ? z1 - pd : z0 + 0.005, zb = front ? z1 - 0.005 : z0 + pd;
                    p.Add(Box([xa, y0, za], [xb, y1, zb]));
                    if (!small)
                        p.Add(front
                            ? Box([xa + side * 0.3, y0 + 0.1, zb - 0.01], [xb - side * 0.3, y1 - 0.1, z1 - 0.001], Dark, detail: true)
                            : Box([xa + side * 0.3, y0 + 0.1, z0 + 0.001], [xb - side * 0.3, y1 - 0.1, za + 0.01], Dark, detail: true));
                }
        }
        double bx0 = x0 + side, bx1 = x1 - side, bz0 = z0 + back, bz1 = z1 - inset;
        // Boards: one at the bottom, one under the top, and one between each pair of tiers.
        var floors = new List<(double Lo, double Hi)>(); // (top of the board under a tier, bottom of the board over it)
        for (var k = 0; k <= tiers; k++)
        {
            var y = y0 + (y1 - y0) * k / tiers;
            var lo0 = k == 0 ? y : (k == tiers ? y - board : y - board / 2);
            var hi0 = lo0 + board;
            p.Add(Box([bx0, lo0, open ? z0 + 0.004 : bz0], [bx1, hi0, bz1], boardC));
            if (k < tiers) // a lip along the board's front that a stack sits behind
                p.Add(Box([bx0, hi0, bz1 - 0.02], [bx1, hi0 + 0.03, bz1 - 0.005], lipC, detail: true));
            if (open)
            {
                // A beam along each open side at the board (the racking's yellow), its ends in the posts; under the top board too.
                foreach (var (xa, xb) in new[] { (x0 + 0.004, bx0 - 0.004), (bx1 + 0.004, x1 - 0.004) })
                    p.Add(Box([xa, lo0 + 0.004, z0 + 0.01], [xb, hi0 - 0.004, z1 - 0.01], lipC));
                if (k < tiers) // a low rail along the board's back, where the back panel stood (behind the slots)
                    p.Add(Box([bx0, hi0 + 0.003, z0 + 0.006], [bx1, hi0 + (small ? 0.05 : big ? 0.14 : 0.09), bz0 - 0.004], braceC));
            }
            floors.Add((lo0, hi0));
        }
        BlockSockets(p, nx, ny, nz, skip: ["+z"], limit: new() { ["-y"] = (4, 2), ["+y"] = (4, 2), ["-x"] = (2, 2), ["+x"] = (2, 2), ["-z"] = (4, 2) });
        double lo = bx0 + Gap, hi = bx1 - Gap;
        var each = (hi - lo) / slots;
        var room = new List<object?>();
        for (var t = 0; t < tiers; t++)
        {
            double floor = floors[t].Hi, roof = floors[t + 1].Lo;
            for (var k = 0; k < slots; k++)
                room.Add(new PyDict
                {
                    ["min"] = Vec(lo + k * each + (k != 0 ? Gap : 0), floor + Gap, bz0 + Gap),
                    ["max"] = Vec(lo + (k + 1) * each - (k < slots - 1 ? Gap : 0), roof - Gap, bz1 - 0.025),
                    ["rack"] = true,
                    ["heavy"] = true,
                    ["label"] = "shelf",
                });
        }
        double wide = nx * cls.Cell, deep = nz * cls.Cell, high = ny * cls.Cell;
        var mass = (wide * deep * (small ? 8 : 16)) * (tiers + 1) / 2 + high * (deep + wide) * (small ? 6 : 14);
        p.Stats(mass, 80 + 60 * wide * deep * (small ? 1 : 0.5), 3);
        p.Set(("storage", Kw(("slots", room))));
        return p;
    }

    /// <summary>A cabinet with a screen over a tray: chutes read through Network, and what is pulled lands on the tray.</summary>
    private static Part Terminal()
    {
        var p = new Part("Smart Terminal", Small, "Beacons and recycling", "Lists its chute network's stores. Pulls an item to its tray, a chute or your hands. Needs power.",
            role: "storage", tool: "welder", color: Case, group: "Storage");
        double w = 0.45, d = 0.35;
        p.Add(Box([-w - 0.04, 0, -d - 0.04], [w + 0.04, 0.07, d + 0.04], Dark));
        p.Add(Box([-w, 0.06, -d], [w, 0.3, d])); // the plinth; the tray's floor is its top
        p.Add(Box([-w, 0.3, -d], [w, 1.3, -0.02])); // the cabinet
        p.Add(Box([-w, 0.3, -0.02], [-w + 0.03, 0.76, d])); // the tray's cheeks
        p.Add(Box([w - 0.03, 0.3, -0.02], [w, 0.76, d]));
        p.Add(Box([-w, 0.76, -0.02], [w, 1.3, 0.1])); // the hood the screen stands in
        p.Add(Box([-0.4, 0.82, 0.094], [0.4, 1.26, 0.106], Screen, detail: true)); // what its panel stands on
        p.Add(Box([-0.34, 0.31, 0.32], [0.34, 0.34, 0.345], "#c9a21c", detail: true));
        p.Add(Box([-0.05, 1.3, -0.1], [0.05, 1.38, 0.0], Lamp, detail: true)); // the lamp: the last box, lit while it works
        p.Sock("bottom", [0, 0, 0], "-y");
        p.Sock("back", [0, 0.6, -d], "-z");
        p.Sock("+x", [w, 0.6, -0.15], "+x");
        p.Sock("-x", [-w, 0.6, -0.15], "-x");
        p.Stats(70, 200, 3, seconds: 4.0);
        p.Set(("power", 60), ("onBreak", "disable"));
        p.Set(("panels", Py.L(Kw(("source", "terminal"), ("at", Py.L(0, 1.04, 0.112)), ("size", Py.L(0.78, 0.42)), ("face", "+z"), ("up", "+y"), ("rows", 6), ("range", 16)))));
        p.Set(("ports", Py.L(
            Kw(("name", "Network"), ("type", "chute"), ("dir", "both"), ("at", Py.L(-0.25, 1.3, -0.15)), ("face", "+y")),
            Kw(("name", "Chute out"), ("type", "chute"), ("dir", "out"), ("at", Py.L(w, 0.5, 0.15)), ("face", "+x")))));
        p.Set(("storage", Kw(("slots", Py.L(Kw(("min", Py.L(-0.41, 0.315, 0.0)), ("max", Py.L(0.41, 0.745, 0.315)), ("rack", true), ("label", "tray")))), ("terminal", true))));
        return p;
    }

    private static string Say(int slots, int tiers)
    {
        var n = slots * tiers;
        return $"{n} shelf slot{(n > 1 ? "s" : "")}" + (tiers > 1 ? $" on {tiers} tiers" : "");
    }

    private static List<(string, Part)> Everything()
    {
        (string, int, int, int, int, int)[] small =
        [
            ("Shelf Bay 0.5", 2, 2, 2, 1, 1),
            ("Shelf Bay 1", 4, 2, 2, 2, 1),
            ("Tall Shelf Bay 1", 4, 4, 2, 2, 2),
        ];
        (string, int, int, int, int, int)[] medium =
        [
            ("Medium Shelf Bay 1", 1, 1, 1, 1, 1),
            ("Medium Shelf Bay 2", 2, 1, 1, 2, 1),
            ("Medium Shelf Bay 4", 4, 2, 1, 4, 2),
        ];
        var parts = new List<(string, Part)>();
        foreach (var (name, nx, ny, nz, slots, tiers) in small)
            parts.Add(("Small", Bay(name, Small, nx, ny, nz, slots, $"Snaps to more bays. {Say(slots, tiers)}: parts stack as they fit, heavy ones by physics gun.", tiers)));
        foreach (var (name, nx, ny, nz, slots, tiers) in medium)
            parts.Add(("Medium", Bay(name, Medium, nx, ny, nz, slots, $"Rack for a store room. {Say(slots, tiers)}: parts stack as they fit, heavy ones by physics gun.", tiers)));
        // The warehouse's big bay (storage brief D): 4 x 4 x 2 m on the medium lattice, two 2 m slots a tier, for engines, gearboxes and wheels.
        parts.Add(("Medium", Bay(LargeBay, Medium, 4, 4, 2, 2, $"Warehouse rack for engines, gearboxes, wheels. {Say(2, 2)}: set on by physics gun or chute.", 2, big: true)));
        parts.Add(("", Terminal()));
        // Hexkey Orbital's own (the Traders' flat-pack store, phase 5): white gondolas in the market hall, charcoal racks in the warehouse, the trolley
        parts.Add(("Hexkey", Bay("Hexkey Gondola Bay", Small, 4, 4, 2, 2, "Hexkey Orbital's market-hall shelf: white, birch boards. 4 shelf slots on 2 tiers: parts stack as they fit.", 2,
            postC: HexWhite, boardC: HexBirch, braceC: HexAsh, lipC: HexPine, open: false)));
        parts.Add(("Hexkey", Bay("Hexkey Rack Bay", Medium, 4, 2, 1, 4, "Hexkey Orbital's warehouse rack: charcoal uprights, birch boards. 8 shelf slots on 2 tiers: parts stack as they fit.", 2,
            postC: HexChar, boardC: HexBirch, braceC: HexAsh, lipC: HexPine, open: false)));
        parts.Add(("Hexkey", Trolley()));
        return parts;
    }

    /// <summary>A terminal reading two shelves and a bin, and a Chest its Chute out feeds.</summary>
    private static PyDict Depot() => new()
    {
        ["format"] = "call-of-slop-construct-blueprint/1",
        ["name"] = "Smart Depot",
        ["description"] = "A Smart Terminal reading stacked shelves and a bin, feeding a Chest.",
        ["steps"] = Py.L(
            Kw(("part", "Foundation")),
            Kw(("part", "Smart Terminal"), ("on", 0), ("socket", "top03"), ("by", "bottom")), // at the front edge: nothing stands or runs before its screen
            Kw(("part", "Battery"), ("on", 0), ("socket", "top30"), ("by", "-y")),
            Kw(("part", "Shelf Bay 1"), ("on", 0), ("socket", "top00"), ("by", "-y.0.0")),
            Kw(("part", "Shelf Bay 1"), ("on", 3), ("socket", "+y.0.0"), ("by", "-y.0.0")),
            Kw(("part", "Materials Bin"), ("on", 0), ("socket", "top31"), ("by", "bottom")),
            Kw(("part", "Chest"), ("on", 0), ("socket", "top33"), ("by", "bottom"))),
        ["links"] = Py.L(
            Kw(("type", "chute"), ("from", 1), ("to", 3)),
            Kw(("type", "chute"), ("from", 1), ("to", 4)),
            Kw(("type", "chute"), ("from", 1), ("to", 5)),
            Kw(("type", "chute"), ("from", 1), ("fromPort", "Chute out"), ("to", 6))),
    };

    public void Make(PartOutput o)
    {
        WriteParts(o, Out, Everything());
        o.File("Constructs/Blueprints/SmartDepot.json", PyJson.Dumps(Depot(), 2) + "\n");
    }
}
