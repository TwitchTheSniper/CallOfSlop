namespace CallOfSlop.ShipDesigner;

/// <summary>
/// Starting points: the New Horizon (the Zero Day frigate's hull, decks, rooms and fittings, from TorpedoFrigateParts: its stations, its two decks along the length and
/// its rooms' widths), section shapes a station can take, and bodies to add (pods, a dorsal block, a boom). A shape is a start, never a kit:
/// every point stays the player's to move.
/// </summary>
public static class DesignTemplates
{
    private static List<(double, double)> L(params (double, double)[] p) => [.. p];

    /// <summary>Section shapes, each a half profile keel first (resampled to a body's point count when applied).</summary>
    public static readonly (string Name, List<(double H, double Y)> P)[] Sections =
    [
        ("New Horizon beam", L((2.8, -1.6), (5.3, 0.3), (6.0, 3.3), (5.0, 6.3), (2.6, 7.4))),
        ("New Horizon stern", L((3.0, -1.3), (6.0, 0.1), (6.6, 3.3), (5.7, 6.5), (3.1, 7.6))),
        ("Raked bow", L((1.5, -0.5), (3.0, 0.45), (3.8, 2.95), (3.3, 5.5), (1.6, 6.2))),
        ("Bow tip", L((0.2, 1.4), (0.45, 1.8), (0.65, 2.7), (0.5, 3.4), (0.25, 3.7))),
        ("Box hauler", L((3.0, 0.0), (3.25, 0.3), (3.25, 3.3), (3.0, 3.6), (2.2, 3.7))),
        ("Flat lander", L((3.6, 0.0), (4.2, 0.6), (4.0, 2.4), (2.8, 3.3), (1.2, 3.6))),
        ("Round", L((0.9, -0.8), (2.2, 0.0), (2.8, 1.6), (2.2, 3.2), (0.9, 4.0))),
        ("Tall keel", L((0.6, -2.5), (3.0, -0.5), (4.0, 2.5), (3.4, 5.0), (1.4, 5.8))),
        ("Pod", L((0.6, -1.0), (1.2, -0.6), (1.4, 0.0), (1.2, 0.6), (0.6, 1.0))),
        ("Wedge", L((0.3, -1.0), (2.6, 0.0), (3.6, 1.6), (2.6, 3.0), (0.4, 4.0))),
        ("Diamond", L((0.15, -2.0), (1.6, -1.0), (3.2, 1.0), (1.6, 3.0), (0.15, 4.0))),
        ("Hexagon", L((1.6, -1.3), (3.0, 0.0), (3.0, 2.6), (1.6, 3.9), (0.4, 4.0))),
        ("Octagon", L((1.2, -1.4), (2.9, -0.7), (3.3, 0.9), (3.3, 2.1), (2.9, 3.7), (1.2, 4.4))),
        ("Flat top", L((2.5, -1.0), (4.0, 0.0), (4.2, 2.0), (4.2, 3.2), (3.8, 3.4))),
        ("Stepped", L((2.0, -0.5), (4.0, 0.0), (3.2, 1.5), (3.2, 3.0), (1.5, 3.5))),
        ("Wide belly", L((4.0, 0.0), (4.2, 0.5), (3.0, 2.5), (1.5, 3.8), (0.5, 4.0))),
        ("Armoured slab", L((3.5, -0.3), (4.0, 0.0), (4.0, 2.8), (3.5, 3.1), (0.8, 3.3))),
        ("Teardrop", L((0.2, -2.0), (1.8, -0.5), (2.6, 1.2), (2.2, 2.8), (1.0, 3.6))),
        ("Tunnel", L((1.5, 0.0), (2.5, 0.2), (2.8, 2.0), (2.4, 3.6), (1.2, 4.2))),
        ("Shuttle", L((2.0, -0.2), (2.6, 0.4), (2.7, 1.6), (2.0, 2.4), (0.8, 2.7))),
        ("Tower", L((1.8, -1.0), (2.2, 0.0), (2.2, 6.0), (1.8, 7.0), (0.6, 7.3))),
        ("Low wing", L((1.5, -0.6), (6.5, 0.0), (6.0, 0.6), (2.5, 1.8), (1.2, 2.6))),
        ("Barrel", L((1.0, -1.6), (2.4, -0.9), (2.8, 0.6), (2.4, 2.1), (1.0, 2.8))),
    ];

    /// <summary>A profile resampled to n points by distance along it (ends kept).</summary>
    public static List<(double H, double Y)> Resample(List<(double H, double Y)> p, int n)
    {
        if (p.Count == n)
            return [.. p];
        var cum = new double[p.Count];
        for (var i = 1; i < p.Count; i++)
            cum[i] = cum[i - 1] + Math.Sqrt(Math.Pow(p[i].H - p[i - 1].H, 2) + Math.Pow(p[i].Y - p[i - 1].Y, 2));
        var o = new List<(double, double)>();
        for (var k = 0; k < n; k++)
        {
            var want = cum[^1] * k / (n - 1);
            var i = 0;
            while (i < p.Count - 2 && cum[i + 1] < want)
                i++;
            var seg = cum[i + 1] - cum[i];
            var t = seg < 1e-9 ? 0 : (want - cum[i]) / seg;
            o.Add((Math.Round(p[i].H + (p[i + 1].H - p[i].H) * t, 3), Math.Round(p[i].Y + (p[i + 1].Y - p[i].Y) * t, 3)));
        }
        return o;
    }

    public static readonly string[] Bodies = ["Main hull", "Pod pair", "Dorsal block", "Boom"];

    public static HullBody Body(ShipDesign d, string name)
    {
        var h = new HullBody { Id = d.NewId(), Name = name };
        Station S(double z, string sec, double scale = 1) =>
            new() { Z = z, P = [.. Array.Find(Sections, s => s.Name == sec).P.Select(q => (q.H * scale, q.Y * scale))] };
        switch (name)
        {
            case "Pod pair":
                h.X = 7.5; h.Y = 3.3; h.Z = 30; h.Mirror = true;
                h.Stations = [S(0, "Pod", 0.5), S(2, "Pod"), S(9, "Pod"), S(10.5, "Pod", 0.7)];
                break;
            case "Dorsal block":
                h.Y = 6.0; h.Z = 26;
                h.Stations = [S(0, "Box hauler", 0.6), S(1.5, "Box hauler", 0.8), S(10, "Box hauler", 0.8), S(11, "Box hauler", 0.65)];
                break;
            case "Boom":
                h.Y = 2.5; h.Z = 46;
                h.Stations = [S(0, "Round", 0.35), S(14, "Round", 0.3)];
                break;
            default:
                h.Stations = [S(0, "Raked bow", 0.8), S(4, "Box hauler"), S(16, "Box hauler"), S(19, "Box hauler", 0.9)];
                break;
        }
        foreach (var s in h.Stations)
            s.P = Resample(s.P, 5);
        h.Tidy();
        return h;
    }

    /// <summary>
    /// A body made to a size (Karl, 2026-11-24: the second object a connection reaches): a section shape fitted to a width and a height, a
    /// length cut into segments, its end stations drawn in a little.
    /// </summary>
    public static HullBody Sized(ShipDesign d, string section, double w, double h, double len, int segments)
    {
        var sec = Array.Find(Sections, s => s.Name == section).P ?? Sections[0].P;
        double sw = sec.Max(q => q.H), y0 = sec.Min(q => q.Y), y1 = sec.Max(q => q.Y);
        List<(double H, double Y)> fit = [.. sec.Select(q => (Math.Round(q.H / sw * w / 2, 3), Math.Round((q.Y - y0) / Math.Max(1e-6, y1 - y0) * h, 3)))];
        segments = Math.Clamp(segments, 1, ShipDesign.MaxStations - 1);
        len = Math.Clamp(len, 0.5, 200);
        var body = new HullBody { Id = d.NewId(), Name = section };
        for (var i = 0; i <= segments; i++)
        {
            var end = i == 0 || i == segments;
            body.Stations.Add(new Station { Z = Math.Round(len * i / segments, 3), P = end && segments > 1 ? Scale(fit, 0.7) : [.. fit] });
        }
        body.Tidy();
        return body;
    }

    private static List<(double H, double Y)> Scale(List<(double, double)> p, double f)
    {
        var mid = (p.Min(q => q.Item2) + p.Max(q => q.Item2)) / 2;
        return [.. p.Select(q => (q.Item1 * f, mid + (q.Item2 - mid) * f))];
    }

    /// <summary>The "New from..." list: the New Horizon, the plain blank hull, then the blank hulls (DesignHulls.cs, Karl 2026-11-29).</summary>
    public static readonly string[] Starts = ["New Horizon", "Blank hull", .. DesignHulls.All.Select(h => h.Name)];

    /// <summary>A start's line under its picture in the drop-down.</summary>
    public static string StartRole(string name) => name switch
    {
        "New Horizon" => "Militia frigate, 50 m, rooms and fittings",
        "Blank hull" => "One plain body, 19 m, one deck",
        _ => Array.Find(DesignHulls.All, h => h.Name == name)?.Role ?? "",
    };

    /// <summary>New Horizon's lift engines on its belly (brief E): the game's bell that holds it up, two mirrored pairs either side of its centre of mass.</summary>
    private const string LiftDrive = "Drive Nozzle M";


    public static ShipDesign Start(string name)
    {
        if (DesignVehicles.Start(name) is { } vehicle)
            return vehicle; // (the Vehicle Designer's starts, Sean 2026-12-04)
        if (DesignHulls.Start(name) is { } blank)
            return blank;
        var d = new ShipDesign();
        if (name != "New Horizon")
        {
            d.Name = "New ship";
            d.Hulls.Add(Body(d, "Main hull"));
            d.Decks.Add(new Deck { Floor = 0.25, Height = 2.75 });
            return d;
        }
        d.Name = "New Horizon (copy)";
        var mid = L((2.8, -1.6), (5.3, 0.3), (6.0, 3.3), (5.0, 6.3), (2.6, 7.4));
        var hull = new HullBody { Id = d.NewId(), Name = "New Horizon hull", Skin = "#c9cdd2" };
        void St(double z, List<(double, double)> p) => hull.Stations.Add(new Station { Z = z, P = p });
        St(-3.5, L((0.2, 1.4), (0.45, 1.8), (0.65, 2.7), (0.5, 3.4), (0.25, 3.7)));
        St(2.0, L((1.5, -0.5), (3.0, 0.45), (3.8, 2.95), (3.3, 5.5), (1.6, 6.2)));
        St(8.0, L((2.3, -1.1), (4.4, 0.3), (5.2, 3.1), (4.4, 6.2), (2.4, 7.1)));
        St(14, [.. mid]); St(20, [.. mid]); St(30, [.. mid]); St(38, [.. mid]);
        St(42, L((3.0, -1.7), (5.6, 0.2), (6.3, 3.3), (5.3, 6.4), (2.8, 7.5)));
        St(44, L((3.0, -1.3), (6.0, 0.1), (6.6, 3.3), (5.7, 6.5), (3.1, 7.6)));
        St(46.5, L((2.6, -0.5), (5.6, 0.5), (6.4, 3.3), (5.5, 6.3), (3.0, 7.3)));
        d.Hulls.Add(hull);

        // The two decks along the length (floors 0.25 and 3.5, 3 m clear).
        d.Decks.Add(new Deck { Floor = 0.25, Height = 3.0 });
        d.Decks.Add(new Deck { Floor = 3.5, Height = 3.0 });

        void R(int deck, double x0, double x1, double z0, double z1, string kind, string label = "")
        { var r = new Room { Id = d.NewId(), Deck = deck, X0 = x0, X1 = x1, Z0 = z0, Z1 = z1, Kind = kind, Label = label }; r.KindDefaults(); d.Rooms.Add(r); }
        R(0, -1, 1, 8.5, 13, "Corridor");
        R(0, -3.5, -1, 9, 13, "Airlock room");
        R(0, 1, 3.5, 9, 13, "Armoury");
        R(0, -1, 1, 13, 15, "Shaft", "Ladder");
        R(0, -1, 1, 15, 33, "Corridor");
        R(0, -3.5, -1, 15, 27, "Hold", "Port hold"); // (both 1 m short of the side: the missile boxes' works behind it, brief F)
        R(0, 1, 3.5, 15, 27, "Armoury", "Missile room");
        R(0, -4.5, -1, 27, 33, "Workshop");
        R(0, 1, 4.5, 27, 33, "Med bay");
        R(0, -4.5, 4.5, 33, 42, "Engineering");
        R(1, -2.5, 2.5, 9, 13, "Bridge");
        R(1, -1, 1, 13, 36, "Corridor");
        R(1, -3.5, -1, 15, 21, "Cabin");
        R(1, -3.5, -1, 21, 27, "Cabin");
        R(1, 1, 3.5, 15, 21, "Cabin");
        R(1, 1, 3.5, 21, 30, "Mess");
        R(1, -3.5, -1, 27, 36, "Cabin", "Captain");
        R(1, 1, 3.5, 30, 36, "Workshop", "Spares");
        R(1, -3.5, 3.5, 36, 42, "Reactor");

        void Aft(string kind, double u, double v)
        {
            d.Pieces.Add(new Piece { Id = d.NewId(), Kind = kind, Hull = hull.Id, Surface = "aft", U = u, V = v });
            DesignEngines.Init(d.Pieces[^1]); // (an engine's working train)
        }
        void At(string kind, double z, int side, double y, bool mirror = false, double turn = 0) =>
            d.Pieces.Add(new Piece { Id = d.NewId(), Kind = kind, Hull = hull.Id, Z = z, Side = side, T = hull.NearestT(side * Math.Max(0.01, hull.SkinHalf(z, y)), y, z), Mirror = mirror, Turn = turn });
        void Top(string kind, double z) => d.Pieces.Add(new Piece { Id = d.NewId(), Kind = kind, Hull = hull.Id, Z = z, T = 1 });
        void Keel(string kind, double z, double t = 0, bool mirror = false)
        {
            d.Pieces.Add(new Piece { Id = d.NewId(), Kind = kind, Hull = hull.Id, Z = z, T = t, Mirror = mirror });
            DesignEngines.Init(d.Pieces[^1]);
        }

        // Its drives are the game's engines (brief E, Sean 2026-12-02: the stand-in drives retired): three Drive Nozzle M (5 MN each) and two
        // Drive Nozzle S on the stern, their trains in the void aft of Engineering.
        Aft("Drive Nozzle M", -3.6, 3.3); Aft("Drive Nozzle M", 0, 3.3); Aft("Drive Nozzle M", 3.6, 3.3);
        Aft("Drive Nozzle S", -2.0, 0.6); Aft("Drive Nozzle S", 2.0, 0.6);
        Top("Hardpoint socket M", 22); // (its weapons the Weapon Designer's modules, Sean 2026-12-02: the old railgun, torpedo and PDC sockets retired)
        Top("Sensor mast", 37);
        At("Missile box socket", 25.2, 1, 3.3, mirror: true); // (aft of the cargo hatch's well)
        At("Module socket S", 11, 1, 6.0, mirror: true);
        At("Module socket S", 41, 1, -0.6, mirror: true); // (aft of the lift bells at 38: at 39 its plate stood in their bores)
        At("Radiator", 40, 1, 5.0, mirror: true);
        // Its RCS (brief E: each quad four of the game's Heavy RCS Thrusters, 250 kN): a pair high and a pair low at each end, so D turns it 37 deg
        // in the sortie's 5 s (one pair at each end turned it 30).
        At("Heavy RCS", 4, 1, 4.5, mirror: true);
        At("Heavy RCS", 44.5, 1, 6.0, mirror: true);
        At("Heavy RCS", 6, 1, 1.5, mirror: true);
        At("Heavy RCS", 44.5, 1, 1.0, mirror: true);
        // Its legs well out on the belly (Karl, 2026-11-29: at t 0.08 its pads stood 2.1 m either side of a centre of mass 7.6 m up and it tipped
        // past 16 deg). Brief E's leg pods hang straight down from a pad, so on the belly's flat (t 0.13) they stood only 2 m out (15 deg); at 0.25,
        // on the slope (a deep pad), 3.8 m (28 deg). Further up (0.3) the pads end above the lift bells, and it stood on those with its legs up.
        Keel("Landing leg", 18.2, 0.25, mirror: true);
        Keel("Landing leg", 31.0, 0.25, mirror: true);
        // Its lift drives (Karl, 2026-11-29): two mirrored pairs on the belly, forward of the airlock and the armoury and under Engineering, either
        // side of its centre of mass, so their throttles alone hold it level (on the keel line alone it had no roll but the RCS's, and rolled over).
        // The forward pair stands in the void before the rooms (z 6.5): at 10 a Drive Nozzle M's train stood in the airlock's and armoury's doorways.
        Keel(LiftDrive, 6.5, 0.12, mirror: true);
        Keel(LiftDrive, 38, 0.12, mirror: true);
        // Its retros (brief E): eight Retro Pods, each a Drive Nozzle XS (240 kN) with its train and an Igniter, on the flanks at its centre of
        // mass's height (2.2 m), their bells ahead: what it brakes on. The third pair stands at 29: at 27.5 its bells (two metres ahead) stood in the
        // missile box sockets' rooms (z 23.7 to 26.7) and their boxes were refused.
        At(DesignEngines.RetroPod, 10.5, 1, 2.2, mirror: true);
        DesignEngines.Init(d.Pieces[^1]);
        foreach (var z in (ReadOnlySpan<double>)[15.5, 29, 32.5])
        {
            At(DesignEngines.RetroPod, z, 1, 2.2, mirror: true);
            DesignEngines.Init(d.Pieces[^1]);
        }
        At("Cargo hatch", 21, -1, 1.5);
        Keel("Docking collar", 29);
        Keel("Boarding hatch", 14);
        d.Pieces[^1].Segments = 2; // (its drop in two sections: on its leg pods' full reach its belly stands 4 m up, past one section's 1.95 m well)
        foreach (var p in d.Pieces)
            p.Module = p.Kind switch { "Hardpoint socket M" => PieceWeapons.HardpointM, "Missile box socket" => PieceWeapons.Box, _ => p.Module }; // its modules (brief F)
        // The bridge's seats (Karl, 2026-11-26: step 3, a design flies from its helm): the helm forward, the captain behind it and to starboard
        // (2026-12-02: on the middle line it stood in the bridge's door aft, and nobody could get past it).
        var bridge = d.Rooms.First(r => r.Kind == "Bridge").Id;
        void Seat(double z, string role, double[]? at = null) => d.Pieces.Add(new Piece { Id = d.NewId(), Kind = DesignSeats.Kind, Hull = hull.Id, Z = z, T = 1, Room = bridge, Role = role, At = at });
        Seat(10, "Helm");
        Seat(12, "Captain", [1.5, 3.6, 11.6]);
        // Its fuel (brief E: the game's engines and RCS burn it): two Ship Fuel Tank L in Engineering's after corners, as the Horizon Freighter's.
        var eng = d.Rooms.First(r => r.Kind == "Engineering").Id;
        foreach (var (x, z) in (ReadOnlySpan<(double, double)>)[(-3.6, 35.5), (3.6, 35.5), (-3.6, 40.9), (3.6, 40.9)])
            d.Pieces.Add(new Piece { Id = d.NewId(), Kind = "Fuel tank S", Hull = hull.Id, Z = z, T = 0.24, Side = x < 0 ? -1 : 1, Room = eng, At = [x, 0.25, z], Pair = false });
        return d;
    }
}
