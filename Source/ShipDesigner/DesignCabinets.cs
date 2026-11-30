using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// One hull cabinet column (phase B3, Karl 2026-11-30; docs/sandbox/CABINETS.md): a 0.5 m column against a room's side wall, placed one at
/// a time, sized to the hull. Its tiers (base, mid, top) each take a fill (<see cref="DesignCabinets.Fills"/>) or stand empty; a 0.25 m
/// filler closes an odd gap and takes none. Saved in the design's <c>"cabinets"</c> (only when there are any, so older designs keep their hash).
/// </summary>
public sealed class Cabinet
{
    public int Id, Room;
    /// <summary>+1: against the room's +x wall (starboard); -1: its -x wall (port).</summary>
    public int Side = 1;
    /// <summary>The column's middle along the deck (world z on a deck along the length).</summary>
    public double Z;
    public bool Filler, CutToHull;
    /// <summary>"" the ship's own (Traders), or one of <see cref="DesignCabinets.Finishes"/>.</summary>
    public string Finish = "";
    /// <summary>Each tier's fill key (base, mid, top; "" empty) and its front ("" the fill's own, or the narrow aisle's).</summary>
    public readonly string[] Fill = ["", "", ""], Front = ["", "", ""];

    public double Width => Filler ? DesignCabinets.FillerWidth : DesignCabinets.ColumnWidth;
    public double Z0 => Z - Width / 2;
    public double Z1 => Z + Width / 2;

    public JsonObject ToJson(ShipDesign d)
    {
        var o = new JsonObject { ["id"] = Id, ["room"] = d.Rooms.FindIndex(r => r.Id == Room), ["side"] = Side, ["z"] = ShipDesign.R(Z) };
        if (Filler) o["filler"] = true;
        if (CutToHull) o["cutToHull"] = true;
        if (Finish.Length > 0) o["finish"] = Finish;
        for (var t = 0; t < 3; t++)
            if (Fill[t].Length > 0 || Front[t].Length > 0)
            {
                var j = new JsonObject { ["key"] = Fill[t] };
                if (Front[t].Length > 0) j["front"] = Front[t];
                o[DesignCabinets.TierNames[t]] = j;
            }
        return o;
    }

    public static Cabinet? FromJson(ShipDesign d, JsonObject o, int id)
    {
        var ri = (int?)o["room"] ?? -1;
        if (ri < 0 || ri >= d.Rooms.Count)
            return null;
        var c = new Cabinet
        {
            Id = id, Room = d.Rooms[ri].Id, Side = (int?)o["side"] is < 0 ? -1 : 1, Z = ShipDesign.F(o["z"], 0),
            Filler = (bool?)o["filler"] ?? false, CutToHull = (bool?)o["cutToHull"] ?? false,
            Finish = DesignCabinets.Finishes.Contains((string?)o["finish"]) ? (string)o["finish"]! : "",
        };
        for (var t = 0; t < 3; t++)
            if (o[DesignCabinets.TierNames[t]] is JsonObject j)
            {
                var k = (string?)j["key"] ?? "";
                c.Fill[t] = DesignCabinets.FillOf(k) is { } f && (f.Tiers & (1 << t)) != 0 ? k : "";
                c.Front[t] = DesignCabinets.Fronts.Contains((string?)j["front"]) ? (string)j["front"]! : "";
            }
        return c;
    }
}

/// <summary>
/// Hull cabinets (phase B3, Karl 2026-11-30; the design is docs/sandbox/design/four-concepts/neon/08-hull-cabinets.md and cabinets.md on
/// the project-thread branch, the guide docs/sandbox/CABINETS.md). Single 0.5 m columns that fill the sloped space along a hull's sides with
/// working ship systems. This file is the shared part, compiled into the game and the web designer alike: the fills' table, a column's
/// layout against the hull (<see cref="Lay"/>), its drawing (<see cref="Frame"/>, <see cref="FillMesh"/>), the editor's commands
/// (<see cref="Edit"/>), the checks and the stats. The game's side is Constructs/DesignParts.Cabinets.cs.
/// <para>
/// Geometry (the artifact's constants): a column is <see cref="ColumnWidth"/> wide on a <see cref="PlinthH"/> plinth; its tiers are base
/// 0.6 m, mid 0.5 m and top 0.4 m, then a sloped trim close-out to the ceiling. The fronts stand on the head line, where a 1.9 m person stands
/// upright under the inner skin (on a straight wall a column stands proud of it by a base's depth). Each tier takes the deepest standard
/// depth (<see cref="Depths"/>) that clears the inner skin by <see cref="Clear"/>; under the shallowest it is trim. Cut to hull, a column's
/// backs follow the skin instead (more inside, the chase behind it closed). The wedge behind the boxes is the service chase.
/// </para>
/// </summary>
public static class DesignCabinets
{
    public const double ColumnWidth = 0.5, FillerWidth = 0.25, PlinthH = 0.12, Head = 1.9, Clear = 0.05, Aisle = 0.7;
    public const int MaxCabinets = 160;
    public static readonly double[] Depths = [0.30, 0.45, 0.60, 0.75];
    /// <summary>Each tier's floor and top over the room's floor top (base, mid, top); the trim close-out goes on to the ceiling.</summary>
    public static readonly (double Y0, double Y1)[] Tiers = [(0.12, 0.72), (0.72, 1.22), (1.22, 1.62)];
    public static readonly string[] TierNames = ["base", "mid", "top"];
    public static readonly string[] Fronts = ["SlideOut", "FlipDown", "FlipUp", "SwingAside"];
    public static readonly string[] Finishes = ["Traders", "Militia", "Salvagers"];
    public const int Base = 1, Mid = 2, Top = 4, Any = 7;
    public const int AirIn = 1, AirOut = 2, Water = 4, Fuel = 8; // the plinth spine's channels (a fill's Spine)
    public const int Power = 1, Data = 2; // the rear plug panel's (a fill's Plug)

    /// <summary>
    /// One fill: its key and name, the tiers it fits (<see cref="Base"/>, <see cref="Mid"/>, <see cref="Top"/>), its own front, the spine
    /// channels and plug it takes, what it adds to the ship (kWh, fuel L, water L, oxygen in air units, air turnover m3/h, store slots),
    /// its catalogue part (what a player holds to fit it with F: Constructs/Parts/Cabinets, CabinetParts.cs) and what it does in the game.
    /// </summary>
    public sealed record Fill(string Key, string Name, int Tiers, string Front, int Spine, int Plug, string Desc,
        double Kwh = 0, double FuelL = 0, double WaterL = 0, double O2 = 0, double Air = 0, int Slots = 0)
    {
        public string Part => "Cabinet " + Name;
    }

    public static readonly Fill[] Fills =
    [
        new("BAT", "Battery Drawer", Base, "SlideOut", 0, Power | Data, "Two LiFe modules, 10 kWh: the ship's battery, charged from the plug and feeding it back.", Kwh: 10),
        new("PDB", "Power Board", Mid, "FlipDown", 0, Power | Data, "The breaker panel for its stretch of wall and a shore-power inlet: isolate and reset a group of columns from the aisle."),
        new("COL", "Coolant Pump", Base, "SwingAside", Water, Power | Data, "Pump, header tank and heat exchanger on the coolant loop."),
        new("FUL", "Fuel Cabinet", Base, "SwingAside", Fuel, Data, "A 150 L bladder in a sealed steel box, a gauge window and a shut-off valve; its channel drains to an overboard vent.", FuelL: 150),
        new("H2O", "Water Tank", Base, "SwingAside", Water, Data, "160 L of water on the loop (it shields the cabin a little), a fill point on its front.", WaterL: 160),
        new("H2F", "Water Reclaimer", Mid, "FlipDown", Water, Power | Data, "Filter and UV lamp: grey water back into the loop."),
        new("O2", "Oxygen Bottles", Base, "SlideOut", AirIn, Data, "Three high-pressure bottles on a regulator: the ship's oxygen stock.", O2: 1500),
        new("SCR", "CO2 Scrubber", Mid, "FlipDown", AirIn | AirOut, Power | Data, "A fan through two filter cassettes: scrubs the cabin's air. With oxygen bottles and an air handler in its run it is the ship's life support.", Air: 120),
        new("FAN", "Air Handler", Mid | Top, "FlipUp", AirIn, Power | Data, "Fan, dust filter and grille: moves the cabin's air.", Air: 240),
        new("AVX", "Flight Computer", Base | Mid, "FlipDown", 0, Power | Data, "Three card slots: guidance and navigation."),
        new("COM", "Comms Rack", Mid, "FlipDown", 0, Power | Data, "Radio, transponder and short-range sensors; its antenna lead runs up the chase."),
        new("STO", "Stowage Locker", Any, "SwingAside", 0, Data, "Shelves and bins: a store the Smart terminal lists.", Slots: 1),
        new("FOD", "Food Stores", Base, "SlideOut", 0, Data, "Ration packs: a food store.", Slots: 1),
        new("MED", "First Aid", Mid, "SwingAside", 0, Data, "Med kits and stimpacks: a store for them.", Slots: 1),
        new("TLS", "Tools and Spares", Base | Mid, "SlideOut", 0, Data, "Spare cassettes, filters, seals and cable: a spares store.", Slots: 1),
        new("SBY", "Shell Bay", Base, "SwingAside", 0, Power | Data, "Two Micro Shell pods at the back, a Tiny one at the front and a spares bin: a nook of the service network, its riser up to the ledge."),
        new("TRM", "Trim Panel", Top, "FlipUp", 0, 0, "A close-out with a grab rail and a warm light strip: lifts off for the chase."),
    ];

    public static Fill? FillOf(string key) => Array.Find(Fills, f => f.Key == key);

    public static Fill? FillByPart(string part) => Array.Find(Fills, f => f.Part == part);

    /// <summary>What a front needs clear in front of it to open: a slide-out its depth and a person (0.6 m), a flap or a door 0.5 m.</summary>
    public static double FrontRoom(string front, double depth) => front switch { "SlideOut" => depth + 0.6, "FlipUp" => 0, _ => 0.5 };

    // ---- the layout --------------------------------------------------------------------------------------------------------

    /// <summary>One tier as laid: its heights (over the room's floor top), depth, room to its back, whether it is only trim, its fill and front.</summary>
    public struct TierLay
    {
        public bool On; // it stands under the ceiling
        public double Y0, Y1, Depth, Avail;
        public bool Trim; // too shallow for a working cabinet: a sloped close-out
        public string Fill, Front;
        public double Back0, Back1; // its back's x at Y0 and Y1 (a cut-to-hull column's follows the skin)
    }

    /// <summary>A column laid against its room's wall: the deck frame's x across, along v, up over the room's floor top (world y = Floor + up).</summary>
    public sealed class Lay
    {
        public Cabinet C = null!;
        public Room R = null!;
        public int Side;
        public double Floor; // world y of the room's floor top
        public double Ceil; // up of the ceiling
        public double Front; // x of the front plane
        public double SkinCeil; // x of the inner skin at the ceiling
        public readonly TierLay[] T = new TierLay[3];
        public double Chase, Ledge; // the clear width behind the base and the mid tier (m)
        public double AisleRoom = double.MaxValue; // what is clear in front of it (to the facing column's front or the far wall), m
        public string Finish = "Traders";
        public string Why = ""; // why it can't stand (empty: it can)
        public double Top => T[2].On ? T[2].Y1 : T[1].On ? T[1].Y1 : T[0].Y1;
        public bool Ok => Why.Length == 0;
    }

    /// <summary>Where the inner skin (the room's lining face) is at height <paramref name="up"/> over the deck, across the column's length: the most inboard of three samples.</summary>
    private static double Skin(ShipDesign d, Room r, int side, double z0, double z1, double up)
    {
        var sd = DesignScene.ShellDepth(r);
        var best = side > 0 ? double.MaxValue : double.MinValue;
        foreach (var v in new[] { z0 + 0.02, (z0 + z1) / 2, z1 - 0.02 })
        {
            var (l, rr) = DesignScene.Edges(d, r, v, up);
            best = side > 0 ? Math.Min(best, rr - sd) : Math.Max(best, l + sd);
        }
        return best;
    }

    /// <summary>A column laid against its room: null when its room is gone. <see cref="Lay.Why"/> says why one can't stand.</summary>
    public static Lay? LayOf(ShipDesign d, Cabinet c)
    {
        if (d.RoomById(c.Room) is not { } r || r.Deck < 0 || r.Deck >= d.Decks.Count)
            return null;
        var dk = d.Decks[r.Deck];
        var room = d.DeckOf(r);
        var l = new Lay { C = c, R = r, Side = c.Side, Finish = c.Finish.Length > 0 ? c.Finish : "Traders" };
        var up0 = DesignScene.FloorTop(r) + (room.Floor - dk.Floor) * (d.Stacked ? -1 : 1);
        l.Floor = dk.Floor + up0;
        var ceil = room.Height - DesignScene.ShellDepth(r) - up0;
        l.Ceil = ceil;
        if (d.Stacked)
        {
            l.Why = "hull cabinets stand on decks along the ship, not on a stacked (tower) design's";
            return l;
        }
        var (s0, s1) = r.ToHull ? DesignScene.Span(d, r) : (r.Z0, r.Z1);
        if (c.Z0 < s0 + DesignScene.ShellDepth(r) - 0.01 || c.Z1 > s1 - DesignScene.ShellDepth(r) + 0.01)
            l.Why = $"it runs past the end of {DesignScene.Name(r)}";
        double S(double up) => Skin(d, r, c.Side, c.Z0, c.Z1, up0 + up);
        var head = Math.Min(Head, ceil - 0.01);
        var front = S(head);
        // On a wall that stays upright to the head line the front would be on the wall: the column stands proud of it by a base's depth.
        var baseAvail = Math.Abs(S(Tiers[0].Y1) - front);
        if (baseAvail < Depths[1] + Clear)
            front = S(Tiers[0].Y1) - c.Side * (Depths[1] + Clear);
        l.Front = front;
        l.SkinCeil = S(ceil - 0.01);
        for (var t = 0; t < 3; t++)
        {
            var (y0, y1) = Tiers[t];
            ref var tl = ref l.T[t];
            tl.Fill = "";
            tl.Front = "";
            if (y1 > ceil - 0.03 || c.Filler && t > 0 && false)
                continue;
            tl.On = true;
            (tl.Y0, tl.Y1) = (y0, y1);
            double a0 = (S(y0) - front) * c.Side, a1 = (S(y1) - front) * c.Side, am = (S((y0 + y1) / 2) - front) * c.Side;
            tl.Avail = Math.Min(a0, Math.Min(a1, am));
            if (c.CutToHull)
            {
                tl.Depth = Math.Max(0, tl.Avail - Clear);
                (tl.Back0, tl.Back1) = (front + c.Side * Math.Max(0, a0 - Clear), front + c.Side * Math.Max(0, a1 - Clear));
                tl.Trim = tl.Depth < Depths[0];
            }
            else
            {
                tl.Depth = 0;
                foreach (var dd in Depths)
                    if (dd <= tl.Avail - Clear + 1e-6)
                        tl.Depth = dd;
                tl.Trim = tl.Depth < Depths[0];
                tl.Back0 = tl.Back1 = front + c.Side * tl.Depth;
            }
            if (c.Filler)
                continue;
            var f = FillOf(c.Fill[t]);
            if (f is null || tl.Trim && f.Key != "TRM")
                continue;
            tl.Fill = f.Key;
        }
        if (!l.T[0].On || l.T[0].Trim)
            l.Why = l.Why.Length > 0 ? l.Why : l.T[0].On ? $"the hull leaves under {Depths[0]:0.00} m for its base (needs {Depths[0] + Clear:0.00} m)" : "the room is too low for a cabinet";
        l.Chase = Math.Max(0, (S(PlinthH + 0.22) - (l.T[0].Back0 + l.T[0].Back1) / 2) * c.Side);
        l.Ledge = l.T[1].On ? Math.Max(0, (S(Tiers[1].Y0 + 0.22) - (l.T[1].Back0 + l.T[1].Back1) / 2) * c.Side) : 0;
        return l;
    }

    /// <summary>Every column laid, with what each has clear in front of it (the facing column's front, else the room's far wall) and each tier's front.</summary>
    public static List<Lay> LayAll(ShipDesign d)
    {
        var all = new List<Lay>();
        foreach (var c in d.Cabinets)
            if (LayOf(d, c) is { } l)
                all.Add(l);
        foreach (var l in all)
        {
            if (!l.Ok)
                continue;
            var far = double.NaN;
            foreach (var o in all)
                if (o != l && o.Ok && o.R == l.R && o.Side == -l.Side && o.C.Z1 > l.C.Z0 + 0.05 && o.C.Z0 < l.C.Z1 - 0.05)
                    far = double.IsNaN(far) ? o.Front : l.Side > 0 ? Math.Max(far, o.Front) : Math.Min(far, o.Front);
            if (double.IsNaN(far))
                far = Skin(d, l.R, -l.Side, l.C.Z0, l.C.Z1, DesignScene.FloorTop(l.R) + 1.0);
            l.AisleRoom = Math.Abs(l.Front - far);
            for (var t = 0; t < 3; t++)
            {
                ref var tl = ref l.T[t];
                if (FillOf(tl.Fill) is not { } f)
                    continue;
                var want = Fronts.Contains(l.C.Front[t]) ? l.C.Front[t] : f.Front;
                // A narrow aisle takes the flip-down (mid) or swing-aside (base) front of the same cabinet.
                if (FrontRoom(want, tl.Depth) > l.AisleRoom - 0.05 && want == "SlideOut")
                    want = t == 0 ? "SwingAside" : "FlipDown";
                tl.Front = want;
            }
        }
        return all;
    }

    // ---- the drawing (world frame; the game's DesignParts.Cabinets.cs and the designer use the same) ----------------------

    private sealed record Look(string Front, string Carcass, string Plinth, string Label, string Latch, string Light);

    private static Look LookOf(string finish, int seed) => finish switch
    {
        "Militia" => new("#6b7178", "#4a4f55", "#2a2e33", "#d8d8cc", "#c0392b", "#9fb0bf"),
        "Salvagers" => new(SalvageFronts[(seed & 0x7fffffff) % SalvageFronts.Length], "#3d3a34", "#2b2925", "#e0b020", "#c87a20", "#ffcc88"),
        _ => new("#e6e9ec", "#9aa1a8", "#2a2e33", "#2a2e33", "#55606a", "#ffd9a0"),
    };

    private static readonly string[] SalvageFronts = ["#8a6f4e", "#5d6448", "#7c838c", "#a9a59a", "#6a4a3a"];

    /// <summary>A box in the deck frame: x across (x0..x1 either way round), up over the room's floor top, along z.</summary>
    private static void Bx(DesignMesh m, Lay l, double xa, double xb, double y0, double y1, double z0, double z1, string col) =>
        m.Box(Math.Min(xa, xb), l.Floor + y0, z0, Math.Max(xa, xb), l.Floor + y1, z1, col);

    /// <summary>The column itself: plinth, side frames, each tier's carcass (an empty one open, with its rear plug panel), the trim close-out.</summary>
    public static DesignMesh Frame(Lay l)
    {
        var m = new DesignMesh();
        if (!l.Ok)
            return m;
        var s = l.Side;
        var c = l.C;
        var lk = LookOf(l.Finish, c.Id);
        double f = l.Front, z0 = c.Z0, z1 = c.Z1;
        var b0 = l.T[0];
        // The plinth (a toe kick 30 mm back), 3 mm off the floor and 3 mm in from each end.
        Bx(m, l, f + s * 0.03, f + s * Math.Max(0.1, Math.Min(0.5, b0.Depth)), 0.003, PlinthH - 0.004, z0 + 0.006, z1 - 0.006, lk.Plinth);
        // The side frames: a stile at the front and one at the back of each tier, 2 cm thick, 3 mm in from the column's ends (neighbours' frames
        // stand 6 mm apart), so the gaps between them are the mouse-holes the shells walk through behind a run.
        foreach (var (za, zb) in new[] { (z0 + 0.003, z0 + 0.02), (z1 - 0.02, z1 - 0.003) })
        {
            Bx(m, l, f + s * 0.002, f + s * 0.04, PlinthH, l.Top + 0.002, za, zb, lk.Carcass);
            for (var t = 0; t < 3; t++)
                if (l.T[t].On && !l.T[t].Trim)
                    Bx(m, l, l.T[t].Back0 - s * 0.04, l.T[t].Back0 - s * 0.003, l.T[t].Y0 + 0.002, l.T[t].Y1 - 0.002, za, zb, lk.Carcass);
        }
        for (var t = 0; t < 3; t++)
        {
            var tl = l.T[t];
            if (!tl.On)
                continue;
            if (tl.Trim)
            {
                if (!c.Filler)
                    TrimPanel(m, l, tl.Y0, tl.Y1, lk);
                continue;
            }
            // The carcass: its back, top and bottom shelves (an open bay until a fill goes in), 2 cm in from the side frames.
            double za = z0 + 0.022, zb = z1 - 0.022;
            var back = tl.Back0;
            if (c.CutToHull && Math.Abs(tl.Back1 - tl.Back0) > 0.005)
                Slant(m, l, f + s * 0.02, tl.Back0, tl.Back1, tl.Y0, tl.Y1, za, zb, lk.Carcass);
            else
                Bx(m, l, back - s * 0.012, back, tl.Y0 + 0.004, tl.Y1 - 0.004, za, zb, lk.Carcass);
            Bx(m, l, f + s * 0.04, back - s * 0.015, tl.Y0 + 0.004, tl.Y0 + 0.02, za, zb, lk.Carcass); // its floor
            if (t == 0 || !l.T[t - 1].On)
                continue;
            // A riser in the back corner from the tier below (the feeds of a mid or top tier).
            Bx(m, l, back - s * 0.08, back - s * 0.04, tl.Y0 - 0.1, tl.Y0 + 0.1, zb - 0.06, zb - 0.025, "#3a3f46");
        }
        // The rear plug panel in the base's back hatch (0.22 m square, centred 0.41 m up): power and data come in here, from the network's
        // cables on the wall brackets behind (the hatch yellow, the 0.16 m plug panel dark with its two sockets).
        if (!c.Filler)
        {
            var bk = b0.Back0;
            const double hy = 0.41;
            double zm = (z0 + z1) / 2;
            Bx(m, l, bk + s * 0.003, bk + s * 0.009, hy - 0.11, hy + 0.11, zm - 0.11, zm + 0.11, "#e0b020");
            Bx(m, l, bk + s * 0.009, bk + s * 0.017, hy - 0.08, hy + 0.08, zm - 0.08, zm + 0.08, "#23272c");
            Bx(m, l, bk + s * 0.017, bk + s * 0.035, hy + 0.02, hy + 0.05, zm - 0.05, zm - 0.02, "#c0392b"); // power
            Bx(m, l, bk + s * 0.017, bk + s * 0.035, hy - 0.05, hy - 0.02, zm + 0.02, zm + 0.05, "#2f6a9a"); // data
        }
        // Over the last tier: the sloped trim close-out to the ceiling, its grab rail and its light strip.
        if (l.Ceil - l.Top > 0.08)
            TrimPanel(m, l, l.Top, l.Ceil - 0.01, lk, close: true);
        return m;
    }

    /// <summary>A sloped close-out from the front plane at <paramref name="y0"/> to the inner skin at <paramref name="y1"/>, with a grab rail and a lit strip.</summary>
    private static void TrimPanel(DesignMesh m, Lay l, double y0, double y1, Look lk, bool close = false)
    {
        var s = l.Side;
        double z0 = l.C.Z0 + 0.004, z1 = l.C.Z1 - 0.004;
        double xa = l.Front + s * 0.004, xb = close ? l.SkinCeil - s * 0.01 : l.Front + s * Math.Max(0.05, l.T[0].Depth * 0.4);
        if ((xb - xa) * s < 0.02)
            xb = xa + s * 0.02;
        var col = DesignMesh.Hex(lk.Front);
        (double, double, double) P(double x, double y, double z) => (x, l.Floor + y, z);
        m.Quad(P(xa, y0, z0), P(xa, y0, z1), P(xb, y1, z1), P(xb, y1, z0), col, false);
        m.Quad(P(xa, y0, z1), P(xa, y0, z0), P(xb, y1, z0), P(xb, y1, z1), DesignMesh.Tone(col, 0.6), false); // (its back, so the chase side reads)
        if (!close)
            return;
        // The grab rail under its lower edge and the warm strip along it.
        Bx(m, l, l.Front - s * 0.05, l.Front - s * 0.02, y0 - 0.06, y0 - 0.035, z0 + 0.04, z1 - 0.04, "#7c838c");
        m.Glowing(() => Bx(m, l, l.Front + s * 0.006, l.Front + s * 0.02, y0 + 0.01, y0 + 0.03, z0 + 0.03, z1 - 0.03, lk.Light));
    }

    /// <summary>A cut-to-hull tier's back: a slab whose outboard face leans with the skin.</summary>
    private static void Slant(DesignMesh m, Lay l, double xin, double xb0, double xb1, double y0, double y1, double z0, double z1, string colour)
    {
        var col = DesignMesh.Hex(colour);
        var s = l.Side;
        (double, double, double) P(double x, double y, double z) => (x, l.Floor + y, z);
        double a0 = xb0 - s * 0.012, a1 = xb1 - s * 0.012;
        // the leaning back plate (two faces) and its two ends
        m.Quad(P(xb0, y0, z0), P(xb1, y1, z0), P(xb1, y1, z1), P(xb0, y0, z1), DesignMesh.Tone(col, 0.7), false);
        m.Quad(P(a0, y0, z0), P(a0, y0, z1), P(a1, y1, z1), P(a1, y1, z0), col, false);
        m.Quad(P(a0, y0, z0), P(a1, y1, z0), P(xb1, y1, z0), P(xb0, y0, z0), DesignMesh.Tone(col, 0.8), false);
        m.Quad(P(a0, y0, z1), P(xb0, y0, z1), P(xb1, y1, z1), P(a1, y1, z1), DesignMesh.Tone(col, 0.8), false);
    }

    /// <summary>A tier's fill: its front (by kind), handle, label plate and what shows of its insides; or, for an empty tier, nothing.</summary>
    public static DesignMesh FillMesh(Lay l, int t) => FillMesh(l, t, l.T[t].Fill, l.T[t].Front);

    /// <summary><see cref="FillMesh(Lay, int)"/> for another fill (a swap in the game: DesignParts.Cabinets.cs).</summary>
    public static DesignMesh FillMesh(Lay l, int t, string key, string front)
    {
        var m = new DesignMesh();
        var tl = l.T[t];
        if (!l.Ok || !tl.On || tl.Trim || FillOf(key) is not { } f)
            return m;
        if (f.Key == "TRM")
        {
            TrimPanel(m, l, tl.Y0, tl.Y1, LookOf(l.Finish, l.C.Id));
            return m;
        }
        if (front.Length == 0)
            front = f.Front;
        var s = l.Side;
        var lk = LookOf(l.Finish, l.C.Id + 7 * t);
        double fr = l.Front, z0 = l.C.Z0 + 0.025, z1 = l.C.Z1 - 0.025, y0 = tl.Y0 + 0.01, y1 = tl.Y1 - 0.01, zm = (z0 + z1) / 2, d = tl.Depth;
        var missing = l.Finish == "Salvagers" && (l.C.Id * 31 + t * 7) % 5 == 0; // (a salvager's: now and then a door leaf gone)
        // The insides, behind the front: a block 2 cm inside each face of the bay.
        var inner = Inside(f.Key);
        Bx(m, l, fr + s * 0.03, fr + s * (d - 0.03), y0 + 0.02, y1 - 0.03, z0 + 0.01, z1 - 0.01, inner);
        if (!missing)
        {
            // The front: 12 mm, standing 3 mm proud of the carcass's front (the carcass starts 15 mm back).
            Bx(m, l, fr - s * 0.009, fr + s * 0.003, y0, y1, z0, z1, lk.Front);
            Handle(m, l, front, y0, y1, z0, z1, lk);
            // The label plate (printed: a dark plate a Trader's; a militia's stencil a pale one).
            Bx(m, l, fr - s * 0.013, fr - s * 0.009, y1 - 0.09, y1 - 0.05, zm - 0.1, zm + 0.1, lk.Label);
        }
        Detail(m, l, f.Key, fr - s * (missing ? -0.03 : 0.009), y0, y1, z0, z1, missing);
        if (l.Finish == "Militia" && f.Key is "FUL" or "O2" && !missing)
        {
            // An armoured plate over the front, bolted at its corners.
            Bx(m, l, fr - s * 0.03, fr - s * 0.013, y0 + 0.06, y1 - 0.12, z0 + 0.03, z1 - 0.03, "#4a4f55");
            foreach (var (yy, zz) in new[] { (y0 + 0.08, z0 + 0.05), (y0 + 0.08, z1 - 0.05), (y1 - 0.14, z0 + 0.05), (y1 - 0.14, z1 - 0.05) })
                Bx(m, l, fr - s * 0.045, fr - s * 0.03, yy - 0.01, yy + 0.01, zz - 0.01, zz + 0.01, "#2a2e33");
        }
        if (l.Finish == "Salvagers" && f.Key is "STO" or "FOD")
            foreach (var yy in new[] { y0 + (y1 - y0) * 0.33, y0 + (y1 - y0) * 0.66 }) // (cargo straps across it)
                Bx(m, l, fr - s * 0.03, fr - s * 0.014, yy - 0.025, yy + 0.025, z0 - 0.004, z1 + 0.004, "#c87a20");
        return m;
    }

    private static string Inside(string key) => key switch
    {
        "BAT" => "#2f4a3a", "FUL" => "#6a5a30", "H2O" => "#2f5a7a", "O2" => "#3f6a48", "SCR" or "FAN" => "#4e5a66", "MED" => "#dfe4e2",
        "SBY" => "#3a3f46", "COL" => "#2f6a9a", _ => "#5a6068",
    };

    /// <summary>The handle a front opens by: a slide-out's bar along its top, a flip-down's at its top edge, a flip-up's under its foot, a swing door's upright at its free edge.</summary>
    private static void Handle(DesignMesh m, Lay l, string front, double y0, double y1, double z0, double z1, Look lk)
    {
        var s = l.Side;
        double fr = l.Front - s * 0.009, zm = (z0 + z1) / 2;
        switch (front)
        {
            case "SlideOut":
                Bx(m, l, fr - s * 0.035, fr - s * 0.004, y1 - 0.06, y1 - 0.035, zm - 0.12, zm + 0.12, "#7c838c");
                break;
            case "FlipDown":
                Bx(m, l, fr - s * 0.03, fr - s * 0.004, y1 - 0.035, y1 - 0.015, z0 + 0.05, z1 - 0.05, "#7c838c");
                break;
            case "FlipUp":
                Bx(m, l, fr - s * 0.03, fr - s * 0.004, y0 + 0.015, y0 + 0.035, z0 + 0.05, z1 - 0.05, "#7c838c");
                break;
            default:
                Bx(m, l, fr - s * 0.035, fr - s * 0.004, (y0 + y1) / 2 - 0.1, (y0 + y1) / 2 + 0.1, z1 - 0.05, z1 - 0.03, "#7c838c");
                break;
        }
        // Its latch tag: a militia's red quick-release, a trader's grey.
        Bx(m, l, fr - s * 0.02, fr - s * 0.004, y0 + 0.02, y0 + 0.05, z0 + 0.02, z0 + 0.05, lk.Latch);
    }

    /// <summary>What marks a fill on its front: gauges, lamps, grilles, a cross; seen straight on an open bay.</summary>
    private static void Detail(DesignMesh m, Lay l, string key, double fr, double y0, double y1, double z0, double z1, bool missing)
    {
        var s = l.Side;
        double zm = (z0 + z1) / 2, ym = (y0 + y1) / 2;
        void D(double xin, double xout, double ya, double yb, double za, double zb, string col) => Bx(m, l, fr - s * xin, fr - s * xout, ya, yb, za, zb, col);
        void G(double ya, double yb, double za, double zb, string col) => m.Glowing(() => D(0.008, 0.004, ya, yb, za, zb, col));
        switch (key)
        {
            case "BAT": // four charge lamps over a vent
                for (var k = 0; k < 4; k++)
                    G(y1 - 0.15, y1 - 0.13, z0 + 0.08 + k * 0.05, z0 + 0.11 + k * 0.05, "#5ad070");
                for (var k = 0; k < 4; k++)
                    D(0.008, 0.004, y0 + 0.08 + k * 0.05, y0 + 0.1 + k * 0.05, z0 + 0.06, z1 - 0.06, "#23272c");
                break;
            case "FUL": // the gauge window and the shut-off valve
                G(ym - 0.12, ym + 0.12, zm - 0.03, zm + 0.03, "#f0a830");
                D(0.05, 0.004, y0 + 0.07, y0 + 0.13, z1 - 0.13, z1 - 0.07, "#a8402c");
                break;
            case "H2O": // its gauge window and fill point
                G(ym - 0.12, ym + 0.12, zm - 0.03, zm + 0.03, "#5ac8ff");
                D(0.04, 0.004, y1 - 0.16, y1 - 0.1, z1 - 0.12, z1 - 0.06, "#2f6a9a");
                break;
            case "O2": // three bottle shoulders through the window
                for (var k = -1; k <= 1; k++)
                    D(0.012, 0.004, ym - 0.03, ym + 0.05, zm + k * 0.12 - 0.04, zm + k * 0.12 + 0.04, "#5ad070");
                break;
            case "SCR" or "FAN" or "COL": // a grille
                for (var k = 0; k < 6; k++)
                    D(0.008, 0.004, y0 + 0.06 + k * (y1 - y0 - 0.16) / 6, y0 + 0.08 + k * (y1 - y0 - 0.16) / 6, z0 + 0.05, z1 - 0.05, "#23272c");
                break;
            case "AVX" or "COM": // card slots and their lamps
                for (var k = 0; k < 3; k++)
                {
                    D(0.008, 0.004, y0 + 0.05, y1 - 0.12, z0 + 0.08 + k * 0.12, z0 + 0.1 + k * 0.12, "#23272c");
                    G(y1 - 0.1, y1 - 0.08, z0 + 0.08 + k * 0.12, z0 + 0.1 + k * 0.12, key == "AVX" ? "#5ac8ff" : "#5ad070");
                }
                break;
            case "PDB": // rows of breakers
                for (var r = 0; r < 2; r++)
                    for (var k = 0; k < 6; k++)
                        D(0.02, 0.004, y0 + 0.08 + r * 0.14, y0 + 0.14 + r * 0.14, z0 + 0.05 + k * 0.065, z0 + 0.09 + k * 0.065, r == 0 ? "#23272c" : "#e0402c");
                break;
            case "MED": // a red cross on a pale plate
                D(0.008, 0.004, ym - 0.08, ym + 0.08, zm - 0.025, zm + 0.025, "#c0392b");
                D(0.008, 0.004, ym - 0.025, ym + 0.025, zm - 0.08, zm + 0.08, "#c0392b");
                break;
            case "SBY": // a yellow hatch frame round the pods' door
                D(0.008, 0.004, y0 + 0.04, y1 - 0.04, z0 + 0.03, z0 + 0.05, "#e0b020");
                D(0.008, 0.004, y0 + 0.04, y1 - 0.04, z1 - 0.05, z1 - 0.03, "#e0b020");
                G(y1 - 0.08, y1 - 0.06, zm - 0.02, zm + 0.02, "#5ad070");
                break;
            case "STO" or "FOD" or "TLS": // louvres
                for (var k = 0; k < 3; k++)
                    D(0.008, 0.004, y0 + 0.06 + k * 0.05, y0 + 0.08 + k * 0.05, zm - 0.12, zm + 0.12, "#23272c");
                break;
            case "H2F":
                G(ym - 0.02, ym + 0.02, z0 + 0.06, z1 - 0.06, "#b48cff"); // its UV lamp's window
                break;
        }
    }

    // ---- the editor's commands --------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>addCabinet</c> (room, side, z: snapped to the 0.5 m grid along the room and to a neighbour's end, filler), <c>setCabinet</c> (id,
    /// tier and key or front, cutToHull, finish, filler), <c>delCabinet</c> (id). Returns "" or why not.
    /// </summary>
    public static string Edit(ShipDesign d, JsonObject o)
    {
        var op = (string?)o["op"] ?? "";
        switch (op)
        {
            case "addCabinet":
            {
                if (d.Cabinets.Count >= MaxCabinets)
                    return $"a design has at most {MaxCabinets} cabinet columns";
                Room r;
                int? side = (int?)o["side"];
                if (o["room"] is null && o["x"] is not null)
                {
                    // A click on the deck (the designers' Add column tool): the room under it, against its nearer wall.
                    if (d.Stacked)
                        return "hull cabinets stand on decks along the ship, not on a stacked (tower) design's";
                    double px = ShipDesign.F(o["x"], 0), pz = ShipDesign.F(o["z"], 0);
                    var deck = (int?)o["deck"] ?? 0;
                    var hit = d.Rooms.Where(k => k.Deck == deck && DesignScene.Outer(d, k) is var b && px >= b[0] && px <= b[1] && pz >= b[4] && pz <= b[5]).ToList();
                    if (hit.Count == 0)
                        return "click inside a room, near the wall the column goes against";
                    r = hit[0];
                    var ob = DesignScene.Outer(d, r);
                    side ??= px > (ob[0] + ob[1]) / 2 ? 1 : -1;
                }
                else
                    r = d.RoomById((int?)o["room"] ?? 0) ?? throw new InvalidOperationException("no such room");
                var c = new Cabinet { Id = d.NewId(), Room = r.Id, Side = side is < 0 ? -1 : 1, Filler = (bool?)o["filler"] ?? false };
                var z = ShipDesign.F(o["z"], (r.Z0 + r.Z1) / 2);
                c.Z = Snap(d, c, z);
                if ((string?)o["key"] is { Length: > 0 } key && FillOf(key) is { } f)
                    c.Fill[(f.Tiers & Base) != 0 ? 0 : (f.Tiers & Mid) != 0 ? 1 : 2] = f.Key;
                for (var t = 0; t < 3; t++)
                    if ((string?)o[TierNames[t]] is { Length: > 0 } tk)
                    {
                        if (FillOf(tk) is not { } tf || (tf.Tiers & (1 << t)) == 0)
                            return $"a {tk} doesn't go in a {TierNames[t]} tier";
                        c.Fill[t] = tk;
                    }
                if (o["cutToHull"] is not null) c.CutToHull = (bool)o["cutToHull"]!;
                if (o["finish"] is not null) c.Finish = Finishes.Contains((string?)o["finish"]) ? (string)o["finish"]! : "";
                if (Overlaps(d, c) is { } why)
                    return why;
                d.Cabinets.Add(c);
                if (LayOf(d, c) is { Ok: false } bad)
                {
                    d.Cabinets.Remove(c);
                    return "no column there: " + bad.Why;
                }
                o["id"] = c.Id;
                return "";
            }
            case "setCabinet":
            {
                var c = d.Cabinets.Find(k => k.Id == ((int?)o["id"] ?? 0)) ?? throw new InvalidOperationException("no such cabinet");
                if (o["cutToHull"] is not null) c.CutToHull = (bool)o["cutToHull"]!;
                if (o["filler"] is not null) c.Filler = (bool)o["filler"]!;
                if (o["finish"] is not null) c.Finish = Finishes.Contains((string?)o["finish"]) ? (string)o["finish"]! : "";
                if (o["side"] is not null) c.Side = (int)o["side"]! < 0 ? -1 : 1;
                if (o["z"] is not null) c.Z = Snap(d, c, (double)o["z"]!);
                if ((int?)o["tier"] is int t && t is >= 0 and < 3)
                {
                    if (o["key"] is not null)
                    {
                        var k = (string?)o["key"] ?? "";
                        if (k.Length > 0 && (FillOf(k) is not { } f || (f.Tiers & (1 << t)) == 0))
                            return $"a {FillOf(k)?.Name ?? k} doesn't go in a {TierNames[t]} tier";
                        if (k.Length > 0 && LayOf(d, c) is { } l && (!l.T[t].On || l.T[t].Trim && k != "TRM"))
                            return l.T[t].On ? $"the {TierNames[t]} tier is {l.T[t].Avail:0.00} m deep to the hull: trim only" : $"no {TierNames[t]} tier under this ceiling";
                        c.Fill[t] = k;
                    }
                    if (o["front"] is not null)
                        c.Front[t] = Fronts.Contains((string?)o["front"]) ? (string)o["front"]! : "";
                }
                if (Overlaps(d, c) is { } why)
                    return why;
                return LayOf(d, c) is { Ok: false } bad ? "no column there: " + bad.Why : "";
            }
            case "delCabinet":
                return d.Cabinets.RemoveAll(k => k.Id == ((int?)o["id"] ?? 0)) > 0 ? "" : "no such cabinet";
        }
        return "unknown command " + op;
    }

    /// <summary>A column's place along its wall: on the room's 0.5 m grid, or against a neighbour's end within 0.2 m.</summary>
    private static double Snap(ShipDesign d, Cabinet c, double z)
    {
        var half = c.Width / 2;
        var r = d.RoomById(c.Room)!;
        var (s0, _) = r.ToHull ? DesignScene.Span(d, r) : (r.Z0, r.Z1);
        var sd = DesignScene.ShellDepth(r);
        var start = s0 + sd;
        var best = start + half + Math.Round((z - half - start) / ColumnWidth) * ColumnWidth;
        var bestD = 0.2;
        foreach (var o in d.Cabinets)
            if (o != c && o.Room == c.Room && o.Side == c.Side)
                foreach (var cand in new[] { o.Z1 + half, o.Z0 - half })
                    if (Math.Abs(cand - z) < bestD)
                        (best, bestD) = (cand, Math.Abs(cand - z));
        return Math.Round(best, 3);
    }

    /// <summary>Why a column can't stand there: on another column, or in a doorway of its wall.</summary>
    private static string? Overlaps(ShipDesign d, Cabinet c)
    {
        foreach (var o in d.Cabinets)
            if (o != c && o.Room == c.Room && o.Side == c.Side && o.Z0 < c.Z1 - 0.005 && o.Z1 > c.Z0 + 0.005)
                return "another column stands there";
        if (DoorIn(d, c) is { } door)
            return $"the doorway at {door:0.0} m is in the way";
        return null;
    }

    /// <summary>A way out of the column's wall that it would stand in (a door, a hatch's way aboard): where it is along the deck, or null.</summary>
    private static double? DoorIn(ShipDesign d, Cabinet c)
    {
        if (d.RoomById(c.Room) is not { } r)
            return null;
        var chk = DesignScene.Run(d);
        var wall = c.Side > 0 ? DesignScene.Outer(d, r)[1] : DesignScene.Outer(d, r)[0];
        foreach (var w in chk.Ways)
        {
            if (w.Kind is "window" or "glass" || (w.A != r.Id && w.B != r.Id) || w.At.Length < 3)
                continue;
            double x = w.At[0], z = w.At[2];
            var half = Math.Max(0.45, Math.Sqrt(Math.Max(0.01, w.Area)) / 2);
            if (Math.Abs(x - wall) < 0.6 && Math.Abs(x - (r.X0 + r.X1) / 2) > 0.2 && z + half > c.Z0 && z - half < c.Z1)
                return z;
        }
        return null;
    }

    // ---- checks and stats --------------------------------------------------------------------------------------------------

    /// <summary>The designer's cabinet checks: columns that can't stand, fuel by a battery or a door, a narrow aisle, a broken shell road, life support.</summary>
    public static void Check(ShipDesign d, DesignScene.Check c)
    {
        if (d.Cabinets.Count == 0)
            return;
        var all = LayAll(d);
        foreach (var l in all)
        {
            var what = $"cabinet:{l.C.Id}";
            if (!l.Ok)
            {
                c.Issues.Add(new("error", $"Cabinet column at frame {l.C.Z:0.0}: {l.Why}", what));
                continue;
            }
            if (l.AisleRoom < Aisle - 0.005)
                c.Issues.Add(new("error", $"Cabinet aisle under 0.7 m at frame {l.C.Z:0.0} ({l.AisleRoom:0.00} m)", what));
            for (var t = 0; t < 3; t++)
                if (FillOf(l.T[t].Fill) is { } f && FrontRoom(l.T[t].Front, l.T[t].Depth) > l.AisleRoom + 0.005)
                    c.Issues.Add(new("warn", $"The {f.Name.ToLowerInvariant()}'s {l.T[t].Front} front at frame {l.C.Z:0.0} needs {FrontRoom(l.T[t].Front, l.T[t].Depth):0.00} m to open, the aisle has {l.AisleRoom:0.00}", what));
            if (l.T[0].Fill == "FUL")
            {
                foreach (var o in all)
                    if (o != l && o.Ok && o.R == l.R && o.Side == l.Side && Has(o, "BAT") && Math.Abs(o.C.Z - l.C.Z) <= (o.C.Width + l.C.Width) / 2 + 0.01)
                        c.Issues.Add(new("error", $"Fuel cabinet next to Battery at frame {l.C.Z:0.0}: put a water tank or stowage between them", what));
                if (DoorNear(c, l, 1.5) is { } dz)
                    c.Issues.Add(new("error", $"Fuel cabinet too close to door at frame {l.C.Z:0.0} ({Math.Abs(dz - l.C.Z):0.0} m from the doorway at {dz:0.0})", what));
            }
            if (l.C.CutToHull && l.Chase < 0.22)
                c.Issues.Add(new("warn", $"Broken shell road behind cabinets at frame {l.C.Z:0.0}: cut to the hull, it fills the chase", what));
        }
        // Each run (columns of one room and side, end to end) wants a shell bay a shell can reach, and life support wants all three.
        foreach (var run in Runs(all))
        {
            var bay = all.Any(o => o.Ok && Has(o, "SBY") && o.R == run[0].R);
            if (!bay && run.Count >= 4)
                c.Issues.Add(new("warn", $"Broken shell road behind cabinets at frame {run[0].C.Z:0.0}: no Shell bay in {DesignScene.Name(run[0].R)} for its run of {run.Count}", $"cabinet:{run[0].C.Id}"));
        }
        bool o2 = all.Any(l => Has(l, "O2")), scr = all.Any(l => Has(l, "SCR")), fan = all.Any(l => Has(l, "FAN"));
        if (scr && !(o2 && fan))
            c.Issues.Add(new("warn", $"The CO2 scrubber needs {(o2 ? "" : "oxygen bottles")}{(!o2 && !fan ? " and " : "")}{(fan ? "" : "an air handler")} in its cabinets to be a life support unit", ""));
    }

    private static bool Has(Lay l, string key) => l.T[0].Fill == key || l.T[1].Fill == key || l.T[2].Fill == key;

    /// <summary>The runs: columns of one room and one side whose ends meet (within 5 cm), each in order along.</summary>
    public static List<List<Lay>> Runs(List<Lay> all)
    {
        var runs = new List<List<Lay>>();
        foreach (var l in all.Where(k => k.Ok).OrderBy(k => k.R.Id).ThenBy(k => k.Side).ThenBy(k => k.C.Z0))
        {
            var last = runs.Count > 0 ? runs[^1] : null;
            if (last != null && last[^1].R == l.R && last[^1].Side == l.Side && l.C.Z0 - last[^1].C.Z1 < 0.05)
                last.Add(l);
            else
                runs.Add([l]);
        }
        return runs;
    }

    private static double? DoorNear(DesignScene.Check chk, Lay l, double reach)
    {
        double? best = null;
        foreach (var w in chk.Ways)
            if (w.Kind is not ("window" or "glass") && (w.A == l.R.Id || w.B == l.R.Id) && w.At.Length >= 3 && Math.Abs(w.At[2] - l.C.Z) <= reach + l.C.Width / 2
                && (best is null || Math.Abs(w.At[2] - l.C.Z) < Math.Abs(best.Value - l.C.Z)))
                best = w.At[2];
        return best;
    }

    /// <summary>What the cabinets add to the ship: battery kWh, fuel and water L, oxygen (air units), air turnover m3/h, store slots, columns.</summary>
    public static (double Kwh, double Fuel, double Water, double O2, double Air, int Slots, int Columns, bool LifeSupport) Totals(ShipDesign d)
    {
        double kwh = 0, fuel = 0, water = 0, o2 = 0, air = 0;
        int slots = 0, cols = 0;
        bool hasO2 = false, hasScr = false, hasFan = false;
        foreach (var c in d.Cabinets)
        {
            if (LayOf(d, c) is not { Ok: true } l)
                continue;
            cols++;
            for (var t = 0; t < 3; t++)
                if (FillOf(l.T[t].Fill) is { } f)
                {
                    kwh += f.Kwh; fuel += f.FuelL; water += f.WaterL; o2 += f.O2; air += f.Air; slots += f.Slots;
                    hasO2 |= f.Key == "O2"; hasScr |= f.Key == "SCR"; hasFan |= f.Key == "FAN";
                }
        }
        return (kwh, fuel, water, o2, air, slots, cols, hasO2 && hasScr && hasFan);
    }

    /// <summary>The scene's "cabinets" block: each column's place, layout, fills and its meshes (frame and each tier's fill).</summary>
    public static void Json(ShipDesign d, System.Text.StringBuilder sb, Func<string, string, Func<DesignMesh>, string> meshPart, string plans, string shapes)
    {
        sb.Append(",\"cabinets\":[");
        var first = true;
        foreach (var l in LayAll(d))
        {
            sb.Append(first ? "" : ",");
            first = false;
            var c = l.C;
            var key = c.ToJson(d).ToJsonString() + "|" + l.T[0].Front + l.T[1].Front + l.T[2].Front + "|" + plans + "|" + shapes;
            sb.Append("{\"id\":").Append(c.Id).Append(",\"room\":").Append(c.Room).Append(",\"side\":").Append(c.Side).Append(",\"z\":").Append(ShipDesign.S(c.Z))
              .Append(",\"w\":").Append(ShipDesign.S(c.Width)).Append(",\"x\":").Append(ShipDesign.S(l.Front)).Append(",\"y\":").Append(ShipDesign.S(l.Floor))
              .Append(",\"ok\":").Append(l.Ok ? "true" : "false").Append(",\"why\":").Append(DesignScene.Q(l.Why))
              .Append(",\"cut\":").Append(c.CutToHull ? "true" : "false").Append(",\"filler\":").Append(c.Filler ? "true" : "false").Append(",\"finish\":").Append(DesignScene.Q(c.Finish))
              .Append(",\"chase\":").Append(ShipDesign.S(l.Chase)).Append(",\"ledge\":").Append(ShipDesign.S(l.Ledge)).Append(",\"aisle\":").Append(ShipDesign.S(Math.Min(9, l.AisleRoom)))
              .Append(",\"tiers\":[");
            for (var t = 0; t < 3; t++)
            {
                var tl = l.T[t];
                sb.Append(t > 0 ? "," : "").Append("{\"on\":").Append(tl.On ? "true" : "false").Append(",\"trim\":").Append(tl.Trim ? "true" : "false")
                  .Append(",\"depth\":").Append(ShipDesign.S(tl.Depth)).Append(",\"avail\":").Append(ShipDesign.S(tl.Avail))
                  .Append(",\"key\":").Append(DesignScene.Q(c.Fill[t])).Append(",\"fill\":").Append(DesignScene.Q(tl.Fill)).Append(",\"front\":").Append(DesignScene.Q(tl.Front))
                  .Append(",\"y0\":").Append(ShipDesign.S(l.Floor + tl.Y0)).Append(",\"y1\":").Append(ShipDesign.S(l.Floor + tl.Y1)).Append('}');
            }
            sb.Append("],\"mesh\":").Append(meshPart("cb" + c.Id, key, () =>
            {
                var m = Frame(l);
                for (var t = 0; t < 3; t++)
                {
                    var fm = FillMesh(l, t);
                    Append(m, fm);
                }
                return m;
            })).Append('}');
        }
        sb.Append("],\"cabinetFills\":[");
        for (var i = 0; i < Fills.Length; i++)
        {
            var f = Fills[i];
            sb.Append(i > 0 ? "," : "").Append("{\"key\":").Append(DesignScene.Q(f.Key)).Append(",\"name\":").Append(DesignScene.Q(f.Name)).Append(",\"tiers\":").Append(f.Tiers)
              .Append(",\"front\":").Append(DesignScene.Q(f.Front)).Append(",\"desc\":").Append(DesignScene.Q(f.Desc)).Append('}');
        }
        var tot = Totals(d);
        sb.Append("],\"cabinetTotals\":{\"kwh\":").Append(ShipDesign.S(tot.Kwh)).Append(",\"fuel\":").Append(ShipDesign.S(tot.Fuel)).Append(",\"water\":").Append(ShipDesign.S(tot.Water))
          .Append(",\"o2\":").Append(ShipDesign.S(tot.O2)).Append(",\"air\":").Append(ShipDesign.S(tot.Air)).Append(",\"slots\":").Append(tot.Slots).Append(",\"columns\":").Append(tot.Columns)
          .Append(",\"lifeSupport\":").Append(tot.LifeSupport ? "true" : "false").Append('}');
    }

    /// <summary>Appends one mesh's triangles (and its lit runs) to another.</summary>
    public static void Append(DesignMesh to, DesignMesh from)
    {
        var off = to.Tris;
        to.P.AddRange(from.P);
        to.C.AddRange(from.C);
        if (from.Glows is { } gs)
            foreach (var (a, b) in gs)
                (to.Glows ??= []).Add((a + off, b + off));
    }
}
