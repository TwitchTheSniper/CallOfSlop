using System.Text;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// A design's flight numbers for the designer's view (Karl, 2026-11-30: "ship stats in the ship designer: mass, takeoff capacity, etc."):
/// its mass, its thrust each way, what it can lift off from, its crew, air and cargo. The page and the game's editor read them from the
/// scene's <c>"flight"</c> (<see cref="Json"/>), so both show the same.
/// <para>
/// <b>The same figures as the game.</b> The mass densities and the drives' thrusts live here and nowhere else: the game's
/// <c>DesignParts</c> (which turns a design into the parts a spawned ship is made of) takes its constants from this class; its engines and
/// RCS are the game's own parts, whose thrust both read from the part files (DesignEngines, DesignRealParts.JetForce). The mass here is the sum the game makes (skin bands by area,
/// joins, pieces, room floors, seats), less the small parts it adds on its own (door leaves, ladders, lamps, hidden logic: a few percent);
/// <c>--design-check NAME</c> prints both, so a drift shows.
/// </para>
/// </summary>
public static class DesignStats
{
    // ---- Mass: plain figures (Karl's plan: skin area times a plate density, plus decks and pieces); DesignParts reads these ----
    public const float SkinKgPerM2 = 80f; // a hull plate, about 1 cm of steel with its frames
    public const float GroundSkinKgPerM2 = 30f; // a ground vehicle's body panel (Vehicle Designer, Sean 2026-12-04): about 3 mm of steel with its frame; armour goes on as plates

    /// <summary>A design's skin mass a square metre: a ship's hull plate, or a ground vehicle's body panel.</summary>
    public static float SkinKgOf(ShipDesign d) => d.Ground ? GroundSkinKgPerM2 : SkinKgPerM2;
    public const float DeckKgPerM2 = 60f; // a room's floor with its beams
    public const float PieceKgPerM2 = 150f; // a piece's drawn surface (drives, guns, legs, masts: machinery, denser than skin)
    public const float GlassKgPerM2 = 30f; // a window's drawn surface (its glass, reveal and frame: laminated glass, weaker than the skin; pressurised rooms, Karl 2026-11-29)
    public const float DoorKgPerM2 = 40f; // a door leaf's drawn surface (both its faces: about 1 cm of steel)
    public const float SeatKg = 80f, FlightKg = 50f; // a seat with its console; the flight computer

    // ---- Flight (step 3, Karl 2026-11-26; brief E, 2026-12-03): a design's thrust is its engines' (DesignEngines: the game's bells, their trains
    // and the Retro pods) and its RCS quads' (four of the game's RCS Thrusters each: DesignRealParts.Kits.cs), all the game's own parts.

    /// <summary>The game's standard gravity (World.Gravity: the Proving Ground, and every map without a planet of its own), m/s2.</summary>
    public const double StandardG = 18;

    /// <summary>
    /// The worlds a ship can land on, with their surface pull (m/s2): Frostreach's planets that have a map (Systems/Frostreach.json "gravity",
    /// the same as each planetoid's "strength"). The game puts in the loaded system's own (<see cref="SetWorlds"/>); the web page has these.
    /// </summary>
    public static (string Name, double G)[] Worlds { get; private set; } =
        [("Glacier", 14), ("Cinder", 12), ("Caledon", 11), ("Slopolis", 10), ("Tangle", 10), ("Mille", 8), ("Crumb", 1.5)];

    /// <summary>The worlds to judge a lift-off by, heaviest first (the game's star system's landable bodies).</summary>
    public static void SetWorlds(IEnumerable<(string Name, double G)> worlds)
    {
        var w = worlds.Where(x => x.G > 0).OrderByDescending(x => x.G).ToArray();
        if (w.Length > 0)
            Worlds = w;
    }

    // ---- What the view shows ----------------------------------------------------------------------------------------------------

    /// <summary>A design's numbers: its mass and what it is made of, its thrust each way, its crew, air and cargo.</summary>
    public sealed class Figures
    {
        public double Kg, SkinKg, PieceKg, DeckKg, OtherKg;
        public double Ahead, Astern, Up, Down, Side; // N each way (Side: the weaker of left and right)
        internal double Left, Right, Left2, Right2; // (each way across: x, and on a stacked design y too)
        public double UpDrives; // of Up, what the drives give (the rest is RCS)
        public int Drives, Rcs, Seats, Helms, Gunners, Guns, LifeSupport, AirTanks, Stores;
        public double Oxygen; // people the ship's gardens breathe for
        public double Volume; // m3 of its rooms
    }

    /// <summary>
    /// A design's numbers. <paramref name="pieceKg"/> gives a piece's mass (all its copies: its drawn surface, as <see cref="PieceKg"/>),
    /// <paramref name="joinKg"/> a connection's: the scene keeps both with its meshes, so a drag doesn't make them again.
    /// </summary>
    public static Figures Of(ShipDesign d, Func<Piece, double> pieceKg, Func<HullJoin, double> joinKg)
    {
        var f = new Figures();
        foreach (var h in d.Hulls)
            f.SkinKg += SkinArea(h) * h.Copies * SkinKgOf(d);
        foreach (var j in d.Joins)
            f.SkinKg += joinKg(j);
        foreach (var r in d.Rooms)
        {
            var b = d.Box(r);
            f.DeckKg += (b[1] - b[0]) * (d.Stacked ? b[3] - b[2] : b[5] - b[4]) * DeckKgPerM2; // (the game's floor: its box's plan, DesignParts.Rooms.cs)
            f.Volume += DesignScene.Area(d, r) * d.DeckOf(r).Height;
        }
        var thrust = false;
        foreach (var p in d.Pieces)
        {
            if (d.Hull(p.Hull) is not { } h || PieceKinds.Find(p.Kind) is null)
                continue;
            var copies = (p.Mirror ? 2 : 1) * (p.Pair && h.Copies == 2 ? 2 : 1);
            if (p.Kind == DesignSeats.Kind)
            {
                f.OtherKg += (DesignRealParts.Kg(p) is var skg and > 0 ? skg : SeatKg * p.Size) * copies; // (the seat's part's own mass: DesignRealParts)
                f.Seats += copies;
                if (p.Role == "Helm")
                    f.Helms += copies;
                else if (p.Role == "Gunner")
                    f.Gunners += copies;
                continue;
            }
            f.PieceKg += DesignReactors.Kg(p) is var xkg and > 0 ? xkg * copies : DesignEngines.Is(p.Kind) ? (DesignEngines.Kg(p) + DesignShrouds.Kg(d, p)) * copies : DesignRealParts.Of(p.Kind) is { } rp && DesignRealParts.Kg(p) is var rkg and > 0 ? (rkg + (rp.Skin ? DesignRealParts.PadKg(d, p) : 0)) * copies : pieceKg(p); // (a real part's own mass, and a skin one's pad: DesignRealParts) // (an engine is the game's parts: their own masses)
            if (PieceWeapons.IsModuleSocket(p.Kind) && p.Module.Length > 0)
                f.Guns += copies; // (a socket with its weapon module: an empty mount or socket is no gun)
            if (p.Kind == "Life support unit")
                f.LifeSupport += copies;
            else if (p.Kind == "Oxygen tanks")
                f.AirTanks += copies;
            if (DesignFurnishings.Oxygen(p.Kind) is var ox and > 0)
                f.Oxygen += ox * p.Size * p.Size * copies;
            if (DesignFurnishings.Of(p.Kind)?.Store is not null)
                f.Stores += copies;
            if (DesignEngines.Is(p.Kind))
            {
                // An engine (DesignEngines): the game's bell, held back as its train's works let it be, pushing out of the skin, square to the ship.
                thrust = true;
                f.Drives += copies;
                var ax = DesignCatalogue.Axes(DesignScene.Where(h, p));
                var ey = DesignEngines.IsPod(p.Kind) ? ax.Z : ax.Y; // (a Retro pod's bell faces the piece's Z, the bow's way: it pushes astern)
                var push = DesignEngines.Thrust(p).Force;
                for (var c = 0; c < copies; c++)
                {
                    var flip = (p.Mirror && (c & 1) == 1) != (c >= (p.Mirror ? 2 : 1));
                    Push(d, f, flip ? [-ey[0], ey[1], ey[2]] : ey, push, false);
                }
                continue;
            }
            // An RCS quad (DesignRealParts.Kits.cs): four of the game's jets on its block's sides, square to the ship, along its frame's X and Z.
            var jet = DesignRealParts.JetForce(p);
            if (jet <= 0)
                continue;
            thrust = true;
            f.Rcs += copies;
            var (qx, _, qz) = DesignCatalogue.Axes(DesignScene.Where(h, p));
            for (var c = 0; c < copies; c++)
            {
                // (copy 0 is the piece; a mirror's twin flips x, and the pair's copies flip each of those again: DesignParts.Pieces.cs sets)
                var flip = (p.Mirror && (c & 1) == 1) != (c >= (p.Mirror ? 2 : 1));
                double[] X(double[] v) => flip ? [-v[0], v[1], v[2]] : v;
                var (x, z) = (X(qx), X(qz));
                Push(d, f, x, jet, true);
                Push(d, f, [-x[0], -x[1], -x[2]], jet, true);
                Push(d, f, z, jet, true);
                Push(d, f, [-z[0], -z[1], -z[2]], jet, true);
            }
        }
        if (thrust && f.Seats > 0)
            f.OtherKg += FlightKg;
        f.Kg = f.SkinKg + f.PieceKg + f.DeckKg + f.OtherKg;
        return f;
    }

    /// <summary>A nozzle whose exhaust leaves along <paramref name="exhaust"/> pushes the ship the other way: its share each way.</summary>
    private static void Push(ShipDesign d, Figures f, double[] exhaust, double force, bool rcs)
    {
        var len = Math.Sqrt(exhaust[0] * exhaust[0] + exhaust[1] * exhaust[1] + exhaust[2] * exhaust[2]);
        if (len < 1e-9)
            return;
        // The push in the ship's frame: ahead is -Z (a skin piece's place has Z aft, a fore end's Y is -Z); up is +Y, or -Z on a stacked design.
        double px = -exhaust[0] / len * force, py = -exhaust[1] / len * force, pz = -exhaust[2] / len * force;
        double up, along, across1, across2;
        if (d.Stacked)
            (up, along, across1, across2) = (-pz, 0, px, py);
        else
            (up, along, across1, across2) = (py, -pz, px, 0);
        if (up > 0) { f.Up += up; if (!rcs) f.UpDrives += up; } else f.Down -= up;
        if (along > 0) f.Ahead += along; else f.Astern -= along;
        if (across1 > 0) f.Right += across1; else f.Left -= across1;
        if (across2 > 0) f.Right2 += across2; else f.Left2 -= across2;
        f.Side = Math.Min(f.Left, f.Right);
        if (d.Stacked)
            f.Side = Math.Min(f.Side, Math.Min(f.Left2, f.Right2));
    }

    /// <summary>A body copy's skin area (m2) as the game's bands measure it (DesignParts.Hull.cs Bands): each band's facets both sides, and the keel's and spine's.</summary>
    public static double SkinArea(HullBody h)
    {
        var rings = h.Ring;
        Span<double> ah = stackalloc double[HullBody.MaxLoft], ay = stackalloc double[HullBody.MaxLoft];
        Span<double> bh = stackalloc double[HullBody.MaxLoft], by = stackalloc double[HullBody.MaxLoft];
        var area = 0.0;
        for (var i = 0; i + 1 < rings.Count; i++)
            area += BandArea(h, i, ah, ay, bh, by);
        return area;
    }

    /// <summary>Band <paramref name="i"/>'s skin area (between rings i and i+1), the game's and the view's: the scratch spans are <see cref="HullBody.MaxLoft"/> long.</summary>
    public static float BandArea(HullBody h, int i, Span<double> ah, Span<double> ay, Span<double> bh, Span<double> by)
    {
        var rings = h.Ring;
        var za = (float)rings[i].Z;
        var zb = (float)rings[i + 1].Z;
        var n = h.Pair(i, ah, ay, bh, by);
        var area = 0f;
        for (var k = 0; k + 1 < n; k++)
            area += 2 * Quad(ah[k], ay[k], za, ah[k + 1], ay[k + 1], za, bh[k + 1], by[k + 1], zb, bh[k], by[k], zb);
        if (n > 0)
        {
            area += Quad(-ah[0], ay[0], za, ah[0], ay[0], za, bh[0], by[0], zb, -bh[0], by[0], zb);
            area += Quad(-ah[n - 1], ay[n - 1], za, ah[n - 1], ay[n - 1], za, bh[n - 1], by[n - 1], zb, -bh[n - 1], by[n - 1], zb);
        }
        return area;
    }

    /// <summary>A quad's area as half its diagonals' cross product (the game's: DesignParts.Hull.cs Quad).</summary>
    private static float Quad(double ax, double ay, float az, double bx, double by, float bz, double cx, double cy, float cz, double dx, double dy, float dz)
    {
        float ux = (float)(cx - ax), uy = (float)(cy - ay), uz = cz - az;
        float vx = (float)(dx - bx), vy = (float)(dy - by), vz = dz - bz;
        float x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx;
        return 0.5f * MathF.Sqrt(x * x + y * y + z * z);
    }

    /// <summary>
    /// A piece's mass from its drawing (all its copies), as the game weighs its parts: its surface at <see cref="PieceKgPerM2"/> (a window's at
    /// <see cref="GlassKgPerM2"/>), its door leaves at <see cref="DoorKgPerM2"/>.
    /// </summary>
    public static double PieceKg(Piece p, DesignMesh m)
    {
        var glass = PieceKinds.Find(p.Kind)?.Socket == "window";
        double solid = 0, leaf = 0;
        var tris = m.Tris;
        var leaves = m.Leaves;
        for (var t = 0; t < tris; t++)
        {
            var a = TriArea(m.P, t);
            if (leaves is not null && leaves.Exists(l => t >= l.From && t < l.To))
                leaf += a;
            else
                solid += a;
        }
        if (p.Kind == DesignVehicles.Skip)
            return solid * PieceKgPerM2 + DesignVehicles.SkipKg * (p.Mirror ? 2 : 1); // (its skip is the game's Tipper Body, not a door leaf: DesignParts.Skips.cs)
        return solid * (glass ? GlassKgPerM2 : PieceKgPerM2) + leaf * DoorKgPerM2;
    }

    /// <summary>A mesh's drawn area at the skin's density (a connection's mass).</summary>
    public static double SkinKg(DesignMesh m, double perM2 = SkinKgPerM2)
    {
        var a = 0.0;
        for (var t = 0; t < m.Tris; t++)
            a += TriArea(m.P, t);
        return a * perM2;
    }

    private static double TriArea(List<double> p, int t)
    {
        var i = t * 9;
        double ux = p[i + 3] - p[i], uy = p[i + 4] - p[i + 1], uz = p[i + 5] - p[i + 2];
        double vx = p[i + 6] - p[i], vy = p[i + 7] - p[i + 1], vz = p[i + 8] - p[i + 2];
        double x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx;
        return 0.5 * Math.Sqrt(x * x + y * y + z * z);
    }

    /// <summary>
    /// The scene's <c>"flight"</c>: the figures, and the view's lines as the page and the game's editor show them (<see cref="Lines"/>), so
    /// the two read alike. <paramref name="hold"/> (m3) and <paramref name="bunks"/> are the scene's own stats'.
    /// </summary>
    public static void Json(Figures f, double hold, double bunks, StringBuilder sb)
    {
        static string S(double v) => ShipDesign.S(Math.Round(v, 1));
        sb.Append("{\"kg\":").Append(S(f.Kg)).Append(",\"up\":").Append(S(f.Up)).Append(",\"ahead\":").Append(S(f.Ahead)).Append(",\"lines\":[");
        var lines = Lines(f, hold, bunks);
        for (var i = 0; i < lines.Count; i++)
            sb.Append(i > 0 ? "," : "").Append("{\"k\":").Append(DesignScene.Q(lines[i].Key)).Append(",\"v\":").Append(DesignScene.Q(lines[i].Value))
              .Append(",\"tip\":").Append(DesignScene.Q(lines[i].Tip)).Append(",\"level\":").Append(DesignScene.Q(lines[i].Level)).Append('}');
        sb.Append("]}");
    }

    /// <summary>One line of the stats view: its name, its value, what it means (the hover's text) and "ok", "bad" or "" for its colour.</summary>
    public readonly record struct Line(string Key, string Value, string Tip, string Level = "");

    /// <summary>The stats view's lines, the page's and the game's.</summary>
    public static List<Line> Lines(Figures f, double hold, double bunks)
    {
        var l = new List<Line>();
        var kg = f.Kg;
        l.Add(new("Mass", Mass(kg), $"Skin and connections {Mass(f.SkinKg)}, pieces {Mass(f.PieceKg)}, floors {Mass(f.DeckKg)}, seats and flight computer {Mass(f.OtherKg)}. "
            + "Weighed as the game weighs a spawned ship (plates, floors and machinery by area); door leaves, ladders, lamps and hidden logic add a few percent."));
        var (take, ok) = Takeoff(f);
        l.Add(new("Takeoff", take, $"Lift over weight, on each world: {string.Join(", ", Worlds.Select(w => $"{w.Name} {w.G:0.#} m/s2 {(kg > 1 ? Accel(f.Up, kg) / w.G : 0):0.0}x"))}; "
            + $"the Proving Ground {StandardG:0} m/s2 {(kg > 1 ? Accel(f.Up, kg) / StandardG : 0):0.0}x. Over 1x it can lift off; the host's gravity setting scales them all.", ok ? "ok" : "bad"));
        l.Add(new("Lift", f.Up > 0 ? $"{Force(f.Up)}, {Accel(f.Up, kg):0.0} m/s2" : "none",
            f.Up > 0 ? $"Everything that pushes up: drives {Force(f.UpDrives)}, RCS {Force(f.Up - f.UpDrives)}. Engines on the belly do most of it." : "No drive or RCS nozzle pushes up: add Lift drives on the belly.", f.Up > 0 ? "" : "bad"));
        if (f.Ahead > 0 || f.Astern > 0 || f.Drives > 0)
        {
            l.Add(new("Ahead", $"{Force(f.Ahead)}, {Accel(f.Ahead, kg):0.0} m/s2", "Full thrust forward (main and small drives, and the RCS)."));
            l.Add(new("Braking", $"{Force(f.Astern)}, {Accel(f.Astern, kg):0.0} m/s2", "Full thrust astern (retro drives and the RCS): how hard it stops without turning round.", f.Astern > 0 ? "" : "bad"));
            l.Add(new("Sideways", $"{Accel(f.Side, kg):0.0} m/s2", $"Its weaker side's thrust ({Force(f.Side)}), and down {Accel(f.Down, kg):0.0} m/s2: RCS, unless a drive points that way."));
        }
        l.Add(new("Drives", $"{f.Drives} drives, {f.Rcs} RCS", "Drive and RCS pieces, counting every mirrored and paired copy."));
        l.Add(new("Fuel", "none needed", "A design's drives and RCS run unfed for now (no tanks yet), so it has no delta-v limit and no fuel to plan.", "ok"));
        l.Add(new("Crew", $"{f.Seats} seats, {bunks:0} bunks", $"{f.Helms} helm, {f.Gunners} gunner seat(s); bunks are one per 6 m2 of cabin floor.{(f.Helms == 0 ? " With no helm seat nobody can fly it." : "")}", f.Helms > 0 ? "" : "bad"));
        if (f.Guns > 0)
            l.Add(new("Guns", $"{f.Guns}", "Weapon mounts, every copy counted."));
        l.Add(new("Air", $"{f.Volume:0} m3 of rooms", $"{f.LifeSupport} life support unit(s), {f.AirTanks} oxygen tank(s); its plants breathe for {f.Oxygen:0.#} people."
            + (f.LifeSupport == 0 ? " With no life support unit its rooms' air isn't refreshed." : ""), f.LifeSupport > 0 ? "" : "bad"));
        l.Add(new("Cargo", $"{hold:0} m3 hold, {f.Stores} stores", "Hold rooms' volume, and storage pieces (shelf bays, racks, bins, terminals)."));
        return l;
    }

    // ---- Shared wording: the page and the game's editor show these lines -------------------------------------------------------

    /// <summary>Thrust over mass (m/s2), 0 for a ship of no mass.</summary>
    public static double Accel(double n, double kg) => kg > 1 ? n / kg : 0;

    /// <summary>"12.3 t", "850 kg".</summary>
    public static string Mass(double kg) => kg >= 1000 ? $"{Fmt(kg / 1000)} t" : $"{kg:0} kg";

    /// <summary>"3.0 MN", "450 kN".</summary>
    public static string Force(double n) => n >= 1e6 ? $"{n / 1e6:0.0} MN" : $"{n / 1e3:0} kN";

    private static string Fmt(double v) => v >= 100 ? v.ToString("0", System.Globalization.CultureInfo.InvariantCulture) : v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The take-off line: the heaviest world whose pull its lift beats, or what it can't leave. Lift over weight must pass 1 (the flight
    /// computer holds it level on all its thrusters that push up, drives and RCS).
    /// </summary>
    public static (string Text, bool Ok) Takeoff(Figures f)
    {
        var a = Accel(f.Up, f.Kg);
        if (f.Kg <= 1)
            return ("Nothing to lift", false);
        if (a <= 0)
            return ("Can't lift off: no thrust pushes up", false);
        if (a > StandardG)
            return ($"Lifts off anywhere ({a / StandardG:0.0}x the standard {StandardG:0} m/s2)", true);
        var can = Worlds.Where(w => a > w.G).ToArray();
        var cant = Worlds.Where(w => a <= w.G).ToArray();
        if (cant.Length == 0)
            return ($"Lifts off every world (heaviest {Worlds[0].Name}, {a / Worlds[0].G:0.0}x its weight)", true);
        if (can.Length == 0)
            return ($"Can't lift off any world (lift {a:0.0} m/s2, lightest needs {Worlds[^1].G:0.#})", false);
        return ($"Lifts off {string.Join(", ", can.Select(w => w.Name))}; not {string.Join(", ", cant.Select(w => w.Name))}", false);
    }
}
