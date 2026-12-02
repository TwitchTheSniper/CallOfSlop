using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>What a node of the service network is (docs/sandbox/SERVICE-NETWORK.md). A wire and save byte from B2 on: new kinds go at the end.</summary>
public enum NetNodeKind : byte
{
    Junction = 0,
    Hatch = 1,        // a machine's or hull piece's service hatch
    Nook = 2,         // a shell bay: Micro pods and a spares bin
    FlapValve = 3,    // a pair of sprung flaps and a tube gate where the network crosses a compartment boundary (placed by the routing alone)
    TubeDiverter = 4, // a pneumatic tube's branch
    Port = 5,         // a room's wall tube port and skirting flap
    Hutch = 6,        // a wall spares drop hutch
}

/// <summary>What an edge of the service network is. A wire and save byte from B2 on: new classes go at the end.</summary>
public enum NetEdgeClass : byte
{
    KeelCrawlway = 0, // 0.90 x 0.80 m under the lowest deck, rail to port, tube in the upper starboard corner
    DoubleBottom = 1, // the floors' lightening holes (0.35 m): across the ship, or along it under a deck too low for a crawlway; the tube runs through them
    SideGallery = 2,  // 0.30 x 0.30 m duct outboard of a deck's rooms (0.90 x 0.80 m crawlway when marked)
    SoffitDuct = 3,   // 0.30 x 0.30 m over a corridor's dropped ceiling, with grilles
    DorsalDuct = 4,   // 0.30 x 0.30 m over the top deck (a spine crawlway with a rail where there is room and a gun to feed)
    Riser = 5,        // a shaft between levels, rungs every 0.25 m
    Chase = 6,        // behind a cabinet run's base tier, about 0.29 m (hull cabinets, B3)
    Ledge = 7,        // behind shallower cabinets, 0.15 m (B3)
    SillDuct = 8,     // under a doorway, 0.30 x 0.22 m, with a flap valve
    PortBranch = 9,   // a short spur into a hatch, a port or a nook
}

/// <summary>A node of the service network, in the ship's frame (metres).</summary>
public sealed class NetNode
{
    public byte Id;
    public double X, Y, Z;
    public NetNodeKind Kind;
    public int RoomId;          // the room it serves or stands in (0: none)
    public int PieceId;         // the piece a hatch serves (0: none)
    public byte CompA, CompB;   // a flap valve's two sides' zones (0xFF: void)
    public bool UserPlaced;     // from the design's overrides (a nook, a riser's foot)
    public string Label = "";   // ASCII: "Main nook", "Main drive", ...
}

/// <summary>An edge of the service network: a run of duct, crawlway or shaft between two nodes.</summary>
public sealed class NetEdge
{
    public byte Id;
    public byte A, B;
    public NetEdgeClass Class;
    public float Width, Height; // its clear section, metres
    public float Length;        // metres
    public bool HasRail;        // a rail or hoist (20 kg totes)
    public bool HasTube;        // the pneumatic tube (3 kg carriers)
    public bool Shielded;       // shielded where it passes a reactor
    public bool UserOverride;   // marked a crawlway or given a rail by the player
    public bool Power, Data;    // it carries a power cable, a data cable (DesignNetwork.Cables.cs: on wall-edge brackets, never trays)
    public bool Trunk;          // a doubled critical trunk's (the reactor's power to the bridge and guns, the bridge's data): two cables
}

/// <summary>
/// A design's service network as routed (<see cref="DesignNetwork.Route"/>): at most <see cref="MaxNodes"/> nodes and
/// <see cref="MaxEdges"/> edges, so every index is a byte; the checks' findings and the stats with it. Made again from the design whenever
/// it changes, the same on every peer, so nothing of it goes on the wire.
/// </summary>
public sealed class ShipNetwork
{
    public const int MaxNodes = 128, MaxEdges = 128;
    public const double WalkSpeed = 2.0, ServiceSeconds = 5.0;

    public readonly List<NetNode> Nodes = [];
    public readonly List<NetEdge> Edges = [];
    /// <summary>The network checks' findings: level ("error", "warn"), text, and the frame (along the ship) it is at.</summary>
    public readonly List<(string Level, string Text)> Issues = [];
    public double LengthM, LongestTripS, RoundTimeS;
    public int HatchesReached, HatchesTotal;
    /// <summary>Edges whose loss cuts a room or hatch off from the power or data source (the single-path check), by index.</summary>
    public readonly HashSet<int> SinglePath = [];
    /// <summary>How long the routing and checks took, ms (for --design-check).</summary>
    public double Ms;
    /// <summary>Past <see cref="MaxNodes"/> or <see cref="MaxEdges"/> as routed (the rest cut off).</summary>
    public bool Overflow;
    /// <summary>The cables' sources (DesignNetwork.Cables.cs): the nodes power comes from (the reactor's or engine room's port) and data from
    /// (the bridge's), by node id. Every port and hatch is a load of both; the run time (ShipNetworkState) finds what an uncut cable still reaches.</summary>
    public readonly List<byte> PowerSources = [], DataSources = [];
    /// <summary>The doorways between rooms (and a socket's way aboard) as boxes in the ship's frame (x0, x1, y0, y1, z0, z1), from the checks
    /// the routing ran: a run's mesh never shows in one (its walls are cut there), and a room's port is laid clear of them. Not routed data:
    /// nothing in the hash or on the wire.</summary>
    public readonly List<double[]> Doorways = [];

    public int Errors => Issues.Count(i => i.Level == "error");
}

/// <summary>One change the player made to the routing (the design's "network" block): kept in the design and applied on every route.</summary>
public sealed class NetOverride
{
    public static readonly string[] Ops = ["nook", "riser", "noRiser", "crawlway", "rail"];
    public string Op = "nook";
    public double X, Y, Z, Z0, Z1;
    public int Side, Deck, FromDeck, ToDeck;
    public string Label = "", EdgeHint = "";
    public bool On = true;
}

/// <summary>The design's "network" block: the player's overrides (nooks added, risers moved, galleries made crawlways, rails) and the
/// autonomous shells it is fitted for. The network itself is routed from the design, so only these are saved.</summary>
public sealed class NetworkSpec
{
    public const int MaxOverrides = 64, MaxShells = 64;
    public static readonly string[] EdgeHints = ["keel", "gallery", "soffit", "dorsal", "riser", "underfloor"];
    public readonly List<NetOverride> Overrides = [];
    public int Shells; // autonomous Service Shells the ship carries (the pod capacity check)

    public bool IsDefault => Overrides.Count == 0 && Shells == 0;

    public JsonObject ToJson()
    {
        var a = new JsonArray();
        foreach (var o in Overrides)
        {
            var j = new JsonObject { ["op"] = o.Op };
            switch (o.Op)
            {
                case "nook":
                    j["x"] = ShipDesign.R(o.X); j["y"] = ShipDesign.R(o.Y); j["z"] = ShipDesign.R(o.Z); j["label"] = o.Label;
                    break;
                case "riser":
                    j["x"] = ShipDesign.R(o.X); j["z"] = ShipDesign.R(o.Z); j["fromDeck"] = o.FromDeck; j["toDeck"] = o.ToDeck;
                    break;
                case "noRiser":
                    j["z"] = ShipDesign.R(o.Z);
                    break;
                case "crawlway":
                    j["side"] = o.Side; j["deck"] = o.Deck; j["z0"] = ShipDesign.R(o.Z0); j["z1"] = ShipDesign.R(o.Z1);
                    break;
                case "rail":
                    j["edgeHint"] = o.EdgeHint; j["on"] = o.On;
                    break;
            }
            a.Add(j);
        }
        var r = new JsonObject { ["overrides"] = a };
        if (Shells > 0)
            r["shells"] = Shells;
        return r;
    }

    public static NetworkSpec FromJson(JsonObject? o)
    {
        var s = new NetworkSpec();
        if (o is null)
            return s;
        s.Shells = Math.Clamp((int?)o["shells"] ?? 0, 0, MaxShells);
        foreach (var n in o["overrides"]?.AsArray() ?? [])
        {
            if (n is not JsonObject j || !NetOverride.Ops.Contains((string?)j["op"]))
            {
                Console.WriteLine($"[network] an override isn't one the network knows (op {(n as JsonObject)?["op"]?.ToJsonString() ?? "none"}): left out");
                continue;
            }
            if (s.Overrides.Count >= MaxOverrides)
            {
                Console.WriteLine($"[network] more than {MaxOverrides} overrides: the rest are left out");
                break;
            }
            var v = new NetOverride
            {
                Op = (string)j["op"]!,
                X = ShipDesign.F(j["x"], 0), Y = ShipDesign.F(j["y"], 0), Z = ShipDesign.F(j["z"], 0), Z0 = ShipDesign.F(j["z0"], 0), Z1 = ShipDesign.F(j["z1"], 0),
                Side = Math.Sign((int?)j["side"] ?? 1), Deck = (int?)j["deck"] ?? 0, FromDeck = (int?)j["fromDeck"] ?? 0, ToDeck = (int?)j["toDeck"] ?? 1,
                Label = Ascii((string?)j["label"] ?? ""), EdgeHint = EdgeHints.Contains((string?)j["edgeHint"]) ? (string)j["edgeHint"]! : "keel", On = (bool?)j["on"] ?? true,
            };
            if (v.Side == 0)
                v.Side = 1;
            s.Overrides.Add(v);
        }
        return s;
    }

    /// <summary>A label as player-visible text: printable ASCII, at most 24 characters.</summary>
    public static string Ascii(string t)
    {
        var c = t.Where(ch => ch >= ' ' && ch <= '~').Take(24).ToArray();
        return new string(c);
    }
}
