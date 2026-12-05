using System.Numerics;

namespace CallOfSlop;

/// <summary>What a routed link carries (decision 20; docs/sandbox/CONSTRUCTS.md, "Routed links"). The ids are wire bytes: add new ones at the end.</summary>
public enum RouteType : byte
{
    Data, // a small oval cable: on/off and number signals (milestone 2's wires)
    Power, // a larger oval cable: electricity from batteries and alternators to what draws it
    Pipe, // a round pipe with flanges: fluids from tanks to engines (the fuel line part moved here)
    Shaft, // a solid drive shaft: torque from the engine and gearboxes to gearboxes, differentials and hubs
    Chute, // a square duct: items between storage parts
    Feed, // an ammo feed: rounds from boxes, crates and containers through Ammo Switches to guns. Loaded, it burns (ConstructAmmo.cs)
    Conveyor, // a roller conveyor: whole pieces from an Extruder or a Former to a Piece Rack, set to a width and height (ConstructConveyor.cs)
    Belt, // a bulk belt: loose bulk in runs of one material from a bin, a hopper or a machine's output to a bin or a machine's input, set to a width (BulkBelts.cs; protocol 539)
    COUNT,
}

/// <summary>What a pipe can carry: a fuel tank's <c>"fluid"</c>, a Fluid Tank's setting and the fluid a pipe port names. One pipe carries any of them (decision 28). Add new ones at the end: a Fluid Tank's setting is 1 + this.</summary>
public enum Fluid : byte
{
    Fuel,
    Water,
    Oil,
    Steam,
    Coolant,
    Exhaust,
    Hydrogen, // lift gas (ConstructLift.cs): burns and blows up
    Helium, // lift gas: safe, rarer
    HotAir, // what a burner keeps in a cell: its fill is the cell's heat, and no pipe carries it
    Vacuum, // what a Vacuum Cell's pump leaves: its fill is how empty it is, and no pipe carries it
    Oxidiser, // what a rocket burns its fuel with (ConstructBoost.cs)
}

/// <summary>A node of a routed link: where it sits (the rest frame of its host part's segment, on the 1 cm grid), the part it sits on, and the health of the segment that arrives at it.</summary>
public struct CRouteNode
{
    public Vector3 Pos;
    public ushort Host; // the part it is fixed to (its segment carries it: links on jointed parts move with them)
    public float Health; // the segment from the previous point to this node
    public bool Buried; // rebuilt: that segment lies in a wall (ConstructRoutes.SegmentBuried: hidden, and a bullet doesn't find it)
}

/// <summary>
/// One routed link (decision 20): a polyline from an output (a part's port, or a junction node on another link of the
/// same type) through its nodes to an input. Segment <c>k</c> ends at node <c>k</c>; the last one (index
/// <see cref="Count"/>) ends at the input. Nodes are in <see cref="Construct.RouteNodes"/> from <see cref="Start"/>.
/// </summary>
public struct CRoute
{
    public RouteType Type;
    public ushort From, To; // parts (From is the branch's source part once rebuilt; while Parent is set, From is unused: 255)
    public byte FromPort, ToPort; // a socket of the part (shafts), a named data port (DataPortBase | k, the spawners), or 255: the part itself
    public ushort Parent; // a branch: the link it starts on (NoParent: from a part; a byte, 255 none, before protocol 487)
    public const ushort NoParent = ushort.MaxValue; // Parent: a link from a part, not a branch
    public ushort ParentNode; // ... and its node there
    public ushort Start;
    public ushort Count;
    public float EndHealth; // the last segment (last node -> the input)
    public uint Paint; // the paint tool's colour for its segments (0: the type's own; else 0x01000000 | 0xRRGGBB; ConstructPaint.cs)
    public ushort ConvW, ConvH; // a conveyor: its set width and height (cm), within both ends' openings (ConstructConveyor.cs); a bulk belt: its width (BulkBelts.cs)

    // A bulk belt's load (BulkBelts.cs): the server's, and a client's copy as last heard
    public CBeltRuns Runs; // head first
    public byte RunCount;
    public bool BeltMoving;
    public float BeltTravel; // metres it has run (mod 1,000: its rubber's marks and its rolls turn by it)
    public float BeltLength; // metres, as last stepped
    public float BeltCarry; // server: units owed to the next load (a part of a unit a step)

    // Rebuilt with the caches (Construct.Rebuild -> ConstructRoutes.Rebuild)
    public ushort Source; // the output part at the root of its tree
    public byte SourcePort; // the port it leaves that part by (the root link's FromPort)
    public ushort FirstCut; // the first destroyed segment (Count + 1: none)
    public bool Fed; // its start is fed (every segment from the source to it intact)
    public float Share0; // its share where it starts (1 from a part; at a junction, the parent's flow there split evenly)
    public float Share; // its share of the source's flow at its input (data copies: 1)
    public ushort Bends; // segments meeting at an angle (a shaft's U joints)
    public bool EndBuried; // the last segment lies in a wall (ConstructRoutes.SegmentBuried)
    public float RayRun; // the longest run of ConstructRoutes.RayStride segments (0: too short to matter): rays skip a run they can't touch

    // Server state
    public float Timer; // seconds: a chute's next move
    public byte Cursor; // a chute junction's round robin

    public readonly bool FedEnd => Fed && FirstCut > Count;
}

/// <summary>Routed links on a construct (fixed arrays, like everything else here: nothing allocates).</summary>
public sealed partial class Construct
{
    public const int MaxRoutes = 1000; // (a route's index is a u16: CRoute.NoParent and CRider.NoRoute, 65535, are none)
    public const int MaxRouteNodes = 32768; // a construct's storage for link nodes (grown as used; Start is a u16): 1,000 links at Zero Day Works II's 13 nodes each fit (it was 8,192 with 254 links)
    public const int MaxNodesPerRoute = 8192; // one link's nodes, 65 km at a full span each (the tool's buffers and a probe's stackalloc are this size)

    public CRoute[] Routes = [];
    public int RouteCount;
    public CRouteNode[] RouteNodes = [];
    public int RouteNodeCount;

    // Rebuilt: what the links connect (the drive line's shafts, the circuit's cables).
    public CLink[] ShaftEdges = [];
    public float[] ShaftEff = [];
    public int ShaftEdgeCount;
    public CLink[] PowerEdges = [];
    public int PowerEdgeCount;
    public bool Sparking; // client and server: a cut power cable sparks (drawn)

    public ref CRouteNode Node(int route, int k) => ref RouteNodes[Routes[route].Start + k];

    /// <summary>Routed links into one input port of part <paramref name="part"/>.</summary>
    public int RoutesInto(int part, RouteType type, byte port)
    {
        var n = 0;
        for (var k = 0; k < RouteCount; k++)
            if (Routes[k].To == part && Routes[k].Type == type && Routes[k].ToPort == port)
                n++;
        return n;
    }

    /// <summary>Routed links into part <paramref name="part"/> of a type (data: its inputs).</summary>
    public int RoutesInto(int part, RouteType type)
    {
        var n = 0;
        for (var k = 0; k < RouteCount; k++)
            if (Routes[k].To == part && Routes[k].Type == type)
                n++;
        return n;
    }
}

/// <summary>
/// Routed links (decision 20; docs/sandbox/CONSTRUCTS.md, "Routed links"): the linking tool's physical connections,
/// routed node by node over a construct. One system for five types (data and power cables, one pipe for any fluid,
/// drive shafts and chutes), each drawn by one segment piece and one elbow piece (ConstructRender), each with its
/// routing rule (<see cref="Check"/>), health and what it carries. A link is a graph edge, never a physics body: the
/// data links are the logic's wires (<see cref="Construct.Wires"/> is rebuilt from them), power links join the
/// circuit, pipes feed engines, shafts are drive-line edges, chutes move stored items. Nodes sit in the rest frame of the
/// part they are on, so links on jointed parts move with them (a cable flexes across a joint; a shaft may not cross one).
/// Server-authoritative: the client proposes a route (CAct.Route), the server checks it with the same rules.
/// </summary>
public static partial class ConstructRoutes
{
    // ---- Tunable constants (the developer's answers of 2026-10-30, and the proposals) ------------------------------

    public const float PipeStepDeg = 15f; // a pipe bends in 15 degree steps
    public const float ChuteStepDeg = 45f; // a chute bends in 45 degree steps (developer, 2026-10-30)
    public const float ShaftMaxBendDeg = 45f; // a shaft bends at most this much at a node, at a U joint (developer, 2026-10-30)
    public const bool ShaftJunctionNeedsTBox = true; // a shaft branches only through a T gearbox device (developer, 2026-10-30)
    public const float AngleSlackDeg = 3.5f; // nodes sit on the 1 cm grid: a snapped bend is within this of its step
    public const float Grid = 0.05f; // the node grid on a construct (rest frame)
    public const float MinSegment = 0.08f; // a segment at least this long
    public const float MinEndSegment = 0.02f; // ... but the one into a device or out of it (a cable's dip from a switch into the wall behind it)
    public const float MaxSegment = 8f; // and at most this long: the only limit on a link's length is between its nodes (user, 2026-11-04)
    public const float LeakLitres = 0.5f; // a cut fuel pipe loses this much a second while the tank holds any
    public const float ChuteSeconds = 1f; // a chute moves one item (or a load of bulk) a second
    public const int ChuteLoad = 10; // bulk per move (a higher tier machine at either end moves more: its "chuteLoad")
    public const float ShaftBendEff = 0.99f; // what each U joint of a shaft link keeps

    public static float Radius(RouteType t) => t switch
    {
        RouteType.Data => 0.02f,
        RouteType.Power => 0.035f,
        RouteType.Pipe => 0.05f,
        RouteType.Shaft => 0.05f,
        RouteType.Feed => 0.06f,
        RouteType.Conveyor => 0.1f, // (the routing's clearance; the bed drawn is the link's set width: ConstructConveyor)
        RouteType.Belt => 0.15f, // (as a chute's; the belt drawn is the link's set width: BulkBelts)
        _ => 0.15f,
    };

    /// <summary>A segment's health by type: cables weak, pipes and chutes medium, shafts strong.</summary>
    public static float Health(RouteType t) => t switch
    {
        RouteType.Data => 20f,
        RouteType.Power => 40f,
        RouteType.Pipe => 80f,
        RouteType.Shaft => 250f,
        RouteType.Feed => 60f,
        RouteType.Conveyor => 120f,
        RouteType.Belt => 150f,
        _ => 80f,
    };

    private static readonly string[] TypeNames = ["data cable", "power cable", "pipe", "drive shaft", "chute", "ammo feed", "conveyor", "bulk belt"];

    public static string Name(RouteType t) => TypeNames[Math.Min((int)t, TypeNames.Length - 1)];

    public static string TypeKey(RouteType t) => t switch { RouteType.Data => "data", RouteType.Power => "power", RouteType.Pipe => "pipe", RouteType.Shaft => "shaft", RouteType.Feed => "feed", RouteType.Conveyor => "conveyor", RouteType.Belt => "belt", _ => "chute" };

    public static RouteType? TypeOf(string key) => key.ToLowerInvariant() switch
    {
        "data" => RouteType.Data,
        "power" => RouteType.Power,
        "pipe" => RouteType.Pipe,
        "shaft" => RouteType.Shaft,
        "chute" => RouteType.Chute,
        "feed" => RouteType.Feed,
        "conveyor" => RouteType.Conveyor,
        "belt" => RouteType.Belt,
        _ => null,
    };

    /// <summary>The fluid a part puts out (a fuel tank's fuel), or null.</summary>
    public static Fluid? FluidOf(ConstructPartDef d) => d.Role == PartRole.FuelTank ? d.TankFluid : null;

    // ---- What plugs in where ------------------------------------------------------------------------------------

    /// <summary>The port type a link of type <paramref name="t"/> meets a part by: a bulk belt uses the chute ports (BulkBelts.cs: it ends at any bulk store, machine input or chute port).</summary>
    public static RouteType PortType(RouteType t) => t == RouteType.Belt ? RouteType.Chute : t;

    /// <summary>Is part type <paramref name="d"/> an output of links of type <paramref name="t"/>?</summary>
    public static bool IsOutput(ConstructPartDef d, RouteType t) => t switch
    {
        RouteType.Belt => IsOutput(d, RouteType.Chute),
        RouteType.Data => d.HasOutput,
        RouteType.Power or RouteType.Pipe or RouteType.Shaft or RouteType.Feed or RouteType.Conveyor => HasPort(d, t, input: false),
        _ => HasPort(d, t, input: false) || d.Role == PartRole.Storage && !HasPort(d, t, input: true), // (a part naming its chute ports means them: a Drill Module's is out only; a cargo hose's inlet: a chute carries on from it)
    };

    /// <summary>Is part type <paramref name="d"/> an input of links of type <paramref name="t"/>?</summary>
    public static bool IsInput(ConstructPartDef d, RouteType t) => t switch
    {
        RouteType.Belt => IsInput(d, RouteType.Chute),
        RouteType.Data => d.MaxInputs > 0,
        RouteType.Power or RouteType.Pipe or RouteType.Shaft or RouteType.Feed or RouteType.Conveyor => HasPort(d, t, input: true),
        _ => HasPort(d, t, input: true) || d.Role == PartRole.Storage && !HasPort(d, t, input: false), // (a cargo hose's reel: a chute feeds it)
    };

    /// <summary>Does the part file name a port of type <paramref name="t"/> a link can start at (<paramref name="input"/> false) or end at?</summary>
    public static bool HasPort(ConstructPartDef d, RouteType t, bool input)
    {
        t = PortType(t);
        foreach (var p in d.NamedPorts)
            if (p.Type == t && (input ? p.In : p.Out))
                return true;
        return false;
    }

    /// <summary>The port a chute with none named uses: the part's own chute port that way, else the part itself (255).</summary>
    public static byte FirstChutePort(ConstructPartDef d, bool input)
    {
        foreach (var p in d.NamedPorts)
            if (p.Type == RouteType.Chute && (input ? p.In : p.Out))
                return p.Byte;
        return 255;
    }

    /// <summary>The named port of type <paramref name="t"/> whose link byte is <paramref name="port"/>, or null.</summary>
    public static NamedPort? PortOf(ConstructPartDef d, RouteType t, byte port)
    {
        t = PortType(t);
        foreach (var p in d.NamedPorts)
            if (p.Type == t && p.Byte == port)
                return p;
        return null;
    }

    /// <summary>The named port of type <paramref name="t"/> called <paramref name="name"/> (any case), or null.</summary>
    public static NamedPort? PortNamed(ConstructPartDef d, RouteType t, string name)
    {
        t = PortType(t);
        foreach (var p in d.NamedPorts)
            if (p.Type == t && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                return p;
        return null;
    }

    /// <summary>
    /// The named port of type <paramref name="t"/> nearest to an old directional shaft port (a socket of the part), that can
    /// start (or end) a link: a socket that is itself a port, else the port facing the same way, else the nearest one.
    /// Null when the part has no such port.
    /// </summary>
    public static NamedPort? NearestPort(ConstructPartDef d, RouteType t, int socket, bool input)
    {
        t = PortType(t);
        NamedPort? best = null;
        var bestD = float.MaxValue;
        foreach (var p in d.NamedPorts)
        {
            if (p.Type != t || !(input ? p.In : p.Out))
                continue;
            if (p.Socket == socket)
                return p;
            var dist = socket >= 0 && socket < d.Sockets.Length ? Vector3.DistanceSquared(p.At, d.Sockets[socket].At) : 0f;
            if (socket >= 0 && socket < d.Sockets.Length && p.Face == d.Sockets[socket].Dir)
                dist -= 100f;
            if (dist < bestD)
            {
                bestD = dist;
                best = p;
            }
        }
        return best;
    }

    /// <summary>
    /// Does a click on part <paramref name="part"/> end a link of type <paramref name="type"/> being routed from part
    /// <paramref name="from"/> (<paramref name="parent"/> CRoute.NoParent; else a branch)? On an input of its type, not back on its own
    /// output (a logic part may feed itself). Never with <paramref name="free"/> routing (board item ls01: the device is
    /// then only a surface for an ordinary node, so a link can run along a device with a matching port).
    /// </summary>
    public static bool ClickEnds(Construct c, RouteType type, int from, int parent, int part, bool free, byte fromPort = 255)
    {
        if (free || part < 0 || part >= c.PartCount)
            return false;
        var d = c.DefOf(part);
        if (type == RouteType.Data && parent == CRoute.NoParent && IsWatch(c.DefOf(from), fromPort))
            return part != from;
        return IsInput(d, type) && !(part == from && parent == CRoute.NoParent && !(type == RouteType.Data && d.Role == PartRole.Logic));
    }

    public static string OutputHint(RouteType t) => t switch
    {
        RouteType.Data => "start a data cable at a seat, a control, a sensor or a gate",
        RouteType.Power => "start a power cable at a battery or an alternator",
        RouteType.Pipe => "start a pipe at a tank",
        RouteType.Shaft => "start a drive shaft at an engine, a gearbox, a transfer part or a differential",
        RouteType.Feed => "start an ammo feed at an ammo box, a crate, a container or an Ammo Switch's output",
        RouteType.Conveyor => "start a conveyor at an Extruder's or a Former's Piece out, or a splitter's or join's",
        RouteType.Belt => "start a bulk belt at a bin, a hopper or a machine's chute out",
        _ => "start a chute at a storage part",
    };

    public static string InputHint(RouteType t) => t switch
    {
        RouteType.Data => "end it at a part that takes an input",
        RouteType.Power => "end it at a part that draws power",
        RouteType.Pipe => "end it at an engine",
        RouteType.Shaft => "end it at a gearbox, a transfer part, a differential, a suspension's Drive in or a drill",
        RouteType.Feed => "end it at a gun or an Ammo Switch's input",
        RouteType.Conveyor => "end it at a Piece in: a Piece Rack, a splitter or a join",
        RouteType.Belt => "end it at a bin, a hopper, a sorter or a machine's chute in",
        _ => "end it at a storage part",
    };

    /// <summary>Why a part can't start (or end) a link of type <paramref name="t"/>: it declares no such port (shown red).</summary>
    public static string NoPortWhy(ConstructPartDef d, RouteType t, bool input)
    {
        var key = TypeKey(t);
        var has = HasPort(d, t, input: !input);
        return has
            ? $"the {d.Name} has no {key} {(input ? "input" : "output")} port ({(input ? InputHint(t) : OutputHint(t))})"
            : $"the {d.Name} has no {key} port ({(input ? InputHint(t) : OutputHint(t))})";
    }

    /// <summary>A Level or Damage Sensor's second output, "watch": its link ends at any part at all (at <see cref="WatchPort"/>), the one it reads. It carries no signal.</summary>
    public const string WatchName = "watch";
    public const byte WatchPort = DataPortBase | 15;

    public static bool IsWatch(ConstructPartDef d, byte fromPort) => d.Watches && fromPort == DataPortByte(1);

    /// <summary>The one port a watch link can end at, on any part.</summary>
    public static LinkPort WatchEnd => new() { Type = RouteType.Data, Byte = WatchPort, Name = "Watch this part", In = true, FreeIn = true, Fluid = "" };

    /// <summary>A named data port's byte in a link (<see cref="CRoute.FromPort"/>, <see cref="CRoute.ToPort"/>): port 0 is 255 (the part itself), port k is this | k.</summary>
    public const byte DataPortBase = 0x80;
    public const int MaxDataPorts = 32; // (a part's output ports; an input port's 15 is the watch link's, WatchPort)

    /// <summary>The byte for data port <paramref name="k"/> (0: the part itself, 255).</summary>
    public static byte DataPortByte(int k) => k <= 0 ? (byte)255 : (byte)(DataPortBase | k);

    /// <summary>A data link's port byte as a port index (255: 0), or -1 for a byte that names no data port.</summary>
    public static int DataPort(byte port) => port == 255 ? 0 : (port & DataPortBase) != 0 && (port & 0x7F) < MaxDataPorts ? port & 0x7F : -1;

    /// <summary>
    /// The ports of part <paramref name="part"/> a link of type <paramref name="t"/> can use (shafts: its free drive
    /// sockets; a data link at a part with named data ports, the spawners: each of its inputs, or outputs when
    /// <paramref name="input"/> is false; the others: the part itself, port 255). Returns how many were written into <paramref name="ports"/>.
    /// </summary>
    public static int Ports(Construct c, int part, RouteType t, Span<byte> ports, bool input = true)
    {
        if (part < 0 || part >= c.PartCount || ports.Length == 0)
            return 0;
        var d = c.DefOf(part);
        t = PortType(t);
        if (t == RouteType.Data)
        {
            var names = input ? d.DataIn : d.DataOut;
            if (names.Length <= 1)
            {
                ports[0] = 255;
                return 1;
            }
            var k = 0;
            for (; k < names.Length && k < ports.Length; k++)
                ports[k] = DataPortByte(k);
            return k;
        }
        if (t == RouteType.Chute && !HasPort(d, t, true) && !HasPort(d, t, false))
        {
            ports[0] = 255; // (a storage part with no chute ports of its own: the part itself, both ways)
            return 1;
        }
        var n = 0;
        foreach (var p in d.NamedPorts)
        {
            if (p.Type != t || !(input ? p.In : p.Out) || n >= ports.Length)
                continue;
            if (t == RouteType.Shaft && (c.SocketUsed(part, p.Socket) || ShaftOnPort(c, part, p.Socket)))
                continue;
            ports[n++] = p.Byte;
        }
        return n;
    }

    /// <summary>A port's name for the picker and blueprints: a named port's ("Fuel in"), a named data port's ("spawn now"), or "" for the part itself.</summary>
    public static string PortName(ConstructPartDef d, RouteType t, byte port, bool input)
    {
        if (t == RouteType.Data)
        {
            var names = input ? d.DataIn : d.DataOut;
            if (input && port == WatchPort)
                return WatchName;
            if (port == 255)
                return names is { Length: > 1 } named ? named[0] : "";
            var k = DataPort(port);
            return k >= 0 && k < names.Length ? names[k] : "";
        }
        return PortOf(d, t, port)?.Name ?? "";
    }

    /// <summary>
    /// The ports of <paramref name="part"/> a link of type <paramref name="t"/> can end at, for the picker: when the pipe
    /// carries a known <paramref name="fluid"/> and some port wants exactly that (or anything), only those, so a fuel
    /// pipe to an engine has just "Fuel in"; when none does, all of them (the link then warns about the mismatch).
    /// </summary>
    public static int EndPorts(Construct c, int part, RouteType t, string fluid, Span<byte> ports)
    {
        var n = Ports(c, part, t, ports, input: true);
        var d = c.DefOf(part);
        var k = 0;
        if (t == RouteType.Data && ConstructModules.BusPort(d) is var bus and >= 0)
        {
            // (a drive link has only the drive port, and every other data link all but it)
            for (var i = 0; i < n; i++)
                if (ports[i] == DataPortByte(bus) == (fluid == ConstructModules.Bus))
                    ports[k++] = ports[i];
            return k;
        }
        if (t != RouteType.Pipe || fluid.Length == 0 || n <= 1)
            return n;
        for (var i = 0; i < n; i++)
            if (PortOf(d, t, ports[i]) is { } p && (p.Fluid.Length == 0 || p.Fluid == fluid))
                ports[k++] = ports[i];
        if (k > 0)
            return k;
        return n;
    }

    /// <summary>One link port of a part, of any type, for the all-ports picker (board item dev-link-auto-type-at01).</summary>
    public struct LinkPort
    {
        public RouteType Type;
        public byte Byte; // the port byte a link records
        public string Name; // "Fuel in", "Drive out", "Data in"
        public bool In, Out; // may a link end here / start here
        public bool FreeIn, FreeOut; // ... and is it free to (a shaft socket in use is not)
        public string Fluid; // pipes
        public bool NoEffect;
    }

    /// <summary>The most ports a part lists in the picker.</summary>
    public const int MaxLinkPorts = 32; // (a Flight Stabilizer: 13 in, 16 out)

    /// <summary>Does the part have a link port of any type (so the linking tool has something to act on)?</summary>
    public static bool HasAnyPort(ConstructPartDef d) => d.NamedPorts.Length > 0 || d.HasOutput || d.MaxInputs > 0 || d.Role == PartRole.Storage;

    /// <summary>
    /// Every link port of <paramref name="part"/>, all types, inputs and outputs, by name (the linking tool has no type
    /// choice: the port gives the link's type). Named ports first (shafts, pipes, power), then the data inputs and outputs,
    /// then a storage part's chute. Returns how many were written into <paramref name="list"/>.
    /// </summary>
    public static int AllPorts(Construct c, int part, Span<LinkPort> list, bool all = true)
    {
        if (part < 0 || part >= c.PartCount)
            return 0;
        var d = c.DefOf(part);
        var n = 0;
        Span<byte> tmp = stackalloc byte[MaxLinkPorts];
        foreach (var p in d.NamedPorts)
        {
            if (n >= list.Length || p.Type == RouteType.Data)
                continue;
            var fo = false;
            var fi = false;
            if (p.Out)
                fo = Has(tmp, Ports(c, part, p.Type, tmp, false), p.Byte);
            if (p.In)
                fi = Has(tmp, Ports(c, part, p.Type, tmp, true), p.Byte);
            list[n++] = new LinkPort { Type = p.Type, Byte = p.Byte, Name = p.Name, In = p.In, Out = p.Out, FreeIn = fi, FreeOut = fo, Fluid = p.Fluid, NoEffect = p.NoEffect };
        }
        for (var dir = 0; dir < 2; dir++)
        {
            var input = dir == 1;
            if (input ? d.MaxInputs <= 0 : !d.HasOutput)
                continue;
            var names = input ? d.DataIn : d.DataOut;
            var count = Math.Max(1, names.Length);
            for (var k = 0; k < count && n < list.Length; k++)
            {
                var nm = names.Length > 0 ? names[k] : input ? "Data in" : "Data out";
                if (!all && d.Logic == CLogic.FlightStabilizer && ConstructFlight.Advanced(nm, input) && !Wired(c, part, DataPortByte(names.Length <= 1 ? 0 : k), input))
                    continue; // (the rest of a stabilizer's ports are for wiring by hand: shown while the key is held, or once something is on them)
                list[n++] = new LinkPort { Type = RouteType.Data, Byte = DataPortByte(names.Length <= 1 ? 0 : k), Name = nm, In = input, Out = !input, FreeIn = input, FreeOut = !input, Fluid = "" };
            }
        }
        if (d.Role == PartRole.Storage && n < list.Length && !HasPort(d, RouteType.Chute, true) && !HasPort(d, RouteType.Chute, false))
            list[n++] = new LinkPort { Type = RouteType.Chute, Byte = 255, Name = "Chute", In = true, Out = true, FreeIn = true, FreeOut = true, Fluid = "" };
        // A bulk belt meets a part by its chute ports (BulkBelts.cs): each chute port again as a belt's, so the picker offers either.
        for (int i = 0, m = n; i < m && n < list.Length; i++)
            if (list[i].Type == RouteType.Chute)
                list[n++] = list[i] with { Type = RouteType.Belt, Name = list[i].Name + " (belt)" };
        return n;
    }

    /// <summary>Is a data link on this port of the part already?</summary>
    private static bool Wired(Construct c, int part, byte port, bool input)
    {
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref var r = ref c.Routes[k];
            if (r.Type == RouteType.Data && (input ? r.To == part && r.ToPort == port : r.Source == part && r.SourcePort == port))
                return true;
        }
        return false;
    }

    private static bool Has(Span<byte> a, int n, byte v)
    {
        for (var i = 0; i < n; i++)
            if (a[i] == v)
                return true;
        return false;
    }

    /// <summary>
    /// Why a link can't start at port <paramref name="p"/> (greyed in the picker), or null. With no <paramref name="from"/> a free
    /// input may start one too (the link is then made from the device it comes from, Karl 2026-11-22: several controls for one
    /// device); with <paramref name="from"/> (an input already picked) only a free output of that type may.
    /// </summary>
    public static string? StartWhy(in LinkPort p, RouteType? from)
    {
        if (from is { } t)
            return p.Type != t ? $"a {Name(t)} can't come from {p.Name}" : !p.Out ? $"{p.Name} is an input: pick an output" : !p.FreeOut ? $"{p.Name} is already used" : null;
        return p.Out && p.FreeOut || p.In && p.FreeIn ? null : $"{p.Name} is already used";
    }

    /// <summary>
    /// Why a link of type <paramref name="t"/> (carrying <paramref name="fluid"/>, a pipe) can't end at port
    /// <paramref name="p"/> of <paramref name="part"/> (greyed, with this reason: "a drive shaft can't connect to Fuel in"), or null.
    /// </summary>
    public static string? EndWhy(Construct c, int part, RouteType t, string fluid, in LinkPort p)
    {
        if (p.Type != t)
            return $"a {Name(t)} can't connect to {p.Name}";
        if (!p.In)
            return $"{p.Name} is an output: a {Name(t)} ends at an input";
        if (!p.FreeIn)
            return $"{p.Name} is already used";
        if (t == RouteType.Data && ConstructModules.BusPort(c.DefOf(part)) >= 0 && (p.Name == ConstructModules.Bus) != (fluid == ConstructModules.Bus))
            return fluid == ConstructModules.Bus ? $"the drive output ends at the drive port" : "only a Driving Module's drive output ends at the drive port";
        if (t == RouteType.Pipe && fluid.Length > 0 && p.Fluid.Length > 0 && p.Fluid != fluid)
        {
            Span<byte> ok = stackalloc byte[MaxLinkPorts];
            if (!Has(ok, EndPorts(c, part, t, fluid, ok), p.Byte))
                return $"this pipe carries {fluid}, {p.Name} takes {p.Fluid}";
        }
        return null;
    }

    /// <summary>The picker's line under a port's name: its type, in or out, the fluid, "(no effect yet)".</summary>
    public static string PortLine(in LinkPort p)
    {
        var dir = p.In && p.Out ? "in/out" : p.In ? "in" : "out";
        return $"{Name(p.Type)}, {dir}{(p.Fluid.Length > 0 ? ", " + p.Fluid : "")}{(p.NoEffect ? " (no effect yet)" : "")}";
    }

    /// <summary>What a pipe leaving <paramref name="part"/> by <paramref name="port"/> carries (fuel, exhaust...), or "".</summary>
    public static string CarriedFluid(Construct c, int part, byte port) => part >= 0 && part < c.PartCount && PortOf(c.DefOf(part), RouteType.Pipe, port) is { } p ? ConstructFluid.Carried(c, part, p.Fluid) : "";

    /// <summary>What a port of a pipe, power cable or shaft says in the picker: "in", "out" or both, the fluid, and "(no effect yet)".</summary>
    public static string PortNote(ConstructPartDef d, RouteType t, byte port)
    {
        if (PortOf(d, t, port) is not { } p)
            return "";
        var dir = p.In && p.Out ? "in/out" : p.In ? "in" : "out";
        return $"{dir}{(p.Fluid.Length > 0 ? ", " + p.Fluid : "")}{(p.NoEffect ? " (no effect yet)" : "")}";
    }

    /// <summary>The port byte a name stands for on a part (a socket, or a named data port for a data link), or 255 when there's no such port.</summary>
    public static byte PortByName(ConstructPartDef d, RouteType t, string name, bool input)
        => TryPortByName(d, t, name, input, out var b) ? b : (byte)255;

    /// <summary>
    /// The port byte for a blueprint's port name: a named data port or a named port of the part; an old directional
    /// shaft port (a socket's name, from before named ports) maps to the nearest named port that fits (migration), and
    /// a name that is none of those is false.
    /// </summary>
    public static bool TryPortByName(ConstructPartDef d, RouteType t, string name, bool input, out byte port)
    {
        port = 255;
        if (t == RouteType.Data)
        {
            var names = input ? d.DataIn : d.DataOut;
            if (input && name == WatchName)
            {
                port = WatchPort;
                return true;
            }
            var k = Array.IndexOf(names, name);
            if (k > 0)
                port = DataPortByte(k);
            return k > 0;
        }
        if (PortNamed(d, t, name) is { } p)
        {
            port = p.Byte;
            return true;
        }
        if (t == RouteType.Shaft)
        {
            var s = Array.FindIndex(d.Sockets, x => x.Name == name);
            if (s >= 0 && NearestPort(d, t, s, input) is { } near)
            {
                port = near.Byte;
                return true;
            }
        }
        return false;
    }

    /// <summary>Does a part have a data port named <paramref name="name"/> (an input, or an output)?</summary>
    public static bool HasDataPort(ConstructPartDef d, string name, bool input) => Array.IndexOf(input ? d.DataIn : d.DataOut, name) >= 0;

    private static bool ShaftOnPort(Construct c, int part, int socket)
    {
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref var r = ref c.Routes[k];
            if (r.Type == RouteType.Shaft && (r.From == part && r.FromPort == socket || r.To == part && r.ToPort == socket))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Where a link meets a part: its named port's declared point (the middle of a face, with a flange there), else a
    /// socket, else the part's centre. Rest frame of the part's segment. <paramref name="t"/>: the link's type (a pipe or
    /// power port is told apart from the shaft sockets by it; null: a socket or the centre).
    /// </summary>
    public static Vector3 PortPoint(Construct c, int part, byte port, RouteType? t = null)
    {
        if (t == RouteType.Belt)
            t = RouteType.Chute;
        var d = c.DefOf(part);
        if (port != 255 && port < d.Sockets.Length && (t == null || t == RouteType.Shaft))
        {
            if (PortOf(d, RouteType.Shaft, port) is { } sp && port < d.Sockets.Length)
                return c.Parts[part].Pos + Rot24.Apply(c.Parts[part].Rot, sp.At * c.ScaleOf(part));
            c.SocketAt(part, port, out var at, out _);
            return at;
        }
        if (t == RouteType.Feed && c.MergeLead(part) && Array.FindIndex(d.Sockets, s => s.Name == "left") is var mag and >= 0)
        {
            ConstructMerge.CentreSocket(c, c.Merges[c.MergeOf[part] - 1], mag, out var merged, out _); // (a merged receiver: the port is on its big magazine socket)
            return merged;
        }
        if (t is RouteType.Pipe or RouteType.Power or RouteType.Chute or RouteType.Feed or RouteType.Conveyor && PortOf(d, t.Value, port) is { } np)
            return np.OnBed && (!d.IsPress || MachineBlocks.TryOf(c, part, out var pa) && pa.LowBed) && MachineBlocks.BedMiddle(c, part, out var bed) ? bed : // (a bed Core's Bed in or out: the bed's middle at a run's line; a Press's only on a low bed, else its own face)
                c.Parts[part].Pos + Rot24.Apply(c.Parts[part].Rot, np.At * c.ScaleOf(part));
        if (t == RouteType.Data && DataSeat(d) is { } seat)
            return c.Parts[part].Pos + Rot24.Apply(c.Parts[part].Rot, seat * c.ScaleOf(part)); // (its middle is in the air: the link ends on the body)
        c.PartBounds(part, out var mn, out var mx);
        var mid = (mn + mx) * 0.5f;
        if (t == RouteType.Data && mx.Y - mn.Y > 2 * MaxSegment * 0.9f)
            mid.Y = mx.Y; // (a capital part's data port is on its top face: its middle is further in than a link's last segment reaches)
        return mid;
    }

    /// <summary>
    /// Where a data link meets a part, in the part's own frame and unscaled: the middle of its bounds, or the top of a
    /// capital part (as <see cref="PortPoint"/> has it; <c>--check-ports</c> measures it).
    /// </summary>
    public static Vector3 DataPortAt(ConstructPartDef d)
    {
        var mid = (d.BoundsMin + d.BoundsMax) * 0.5f;
        if (d.BoundsMax.Y - d.BoundsMin.Y > 2 * MaxSegment * 0.9f)
            mid.Y = d.BoundsMax.Y;
        return mid;
    }

    /// <summary>
    /// A data link's end on a part whose middle is in the air (<see cref="PortMounts.SeatData"/>), in the part's own frame
    /// and unscaled; null for the rest. Worked out once per def, from its boxes alone, so every peer has the same point.
    /// </summary>
    public static Vector3? DataSeat(ConstructPartDef d)
    {
        if (!d.DataSeatKnown)
        {
            d.DataSeatAt = PortMounts.SeatData(d, DataPortAt(d));
            d.DataSeatKnown = true;
        }
        return d.DataSeatAt;
    }

    /// <summary>The direction a port faces (outward), or zero for a part's centre.</summary>
    public static Vector3 PortDir(Construct c, int part, byte port, RouteType? t = null)
    {
        if (t == RouteType.Belt)
            t = RouteType.Chute;
        var d = c.DefOf(part);
        if (port == 255 || port >= d.Sockets.Length)
        {
            if (t is RouteType.Pipe or RouteType.Power or RouteType.Chute or RouteType.Feed or RouteType.Conveyor && PortOf(d, t.Value, port) is { } np)
                return ConstructParts.DirVector(Rot24.ApplyDir(c.Parts[part].Rot, np.Face));
            return Vector3.Zero;
        }
        if (PortOf(d, RouteType.Shaft, port) is { } sp)
            return ConstructParts.DirVector(Rot24.ApplyDir(c.Parts[part].Rot, sp.Face));
        c.SocketAt(part, port, out _, out var dir);
        return ConstructParts.DirVector(dir);
    }

    /// <summary>
    /// Point <paramref name="i"/> of link <paramref name="r"/>: -1 its start (the output's port, or the junction node it
    /// branches from), 0..Count-1 its nodes, Count its end (the input's port). Rest frame of segment <paramref name="seg"/>.
    /// </summary>
    public static Vector3 Point(Construct c, int r, int i, out int seg)
    {
        ref var rt = ref c.Routes[r];
        if (i < 0)
        {
            if (rt.Parent != CRoute.NoParent && rt.Parent < c.RouteCount)
            {
                ref var pn = ref c.Node(rt.Parent, rt.ParentNode);
                seg = pn.Host < c.PartCount ? c.Parts[pn.Host].Seg : 0;
                return pn.Pos;
            }
            seg = rt.From < c.PartCount ? c.Parts[rt.From].Seg : 0;
            if (rt.From < c.PartCount && rt.Type == RouteType.Conveyor && c.Parts[rt.From].D.IsExtruder && RollerRuns.IsRun(c, r)
                && ConstructExtruder.BlockDieOut(c, rt.From, out var die))
                return c.Parts[rt.From].Pos + Rot24.Apply(c.Parts[rt.From].Rot, die * c.ScaleOf(rt.From)); // (a roller run off a block die's tables: under the die's middle, where its sheet lies)
            return rt.From < c.PartCount ? PortPoint(c, rt.From, rt.FromPort, rt.Type) : Vector3.Zero;
        }
        if (i < rt.Count)
        {
            ref var n = ref c.RouteNodes[rt.Start + i];
            seg = n.Host < c.PartCount ? c.Parts[n.Host].Seg : 0;
            return n.Pos;
        }
        seg = rt.To < c.PartCount ? c.Parts[rt.To].Seg : 0;
        return rt.To < c.PartCount ? PortPoint(c, rt.To, rt.ToPort, rt.Type) : Vector3.Zero;
    }

    /// <summary>Point <paramref name="i"/> of link <paramref name="r"/> in the world (its segment as it is now).</summary>
    public static Vector3 WorldPoint(Construct c, int r, int i)
    {
        var p = LivePoint(c, r, i, out var seg);
        c.WorldFrame(seg, out var q, out var t);
        return t + Vector3.Transform(p, q);
    }

    public static float SegmentHealth(Construct c, int r, int k) => k < c.Routes[r].Count ? c.RouteNodes[c.Routes[r].Start + k].Health : c.Routes[r].EndHealth;

    // ---- The caches ----------------------------------------------------------------------------------------------

    /// <summary>
    /// With the caches (before the drive line and the circuit): each link's source, whether it is fed, its share at a
    /// junction (split evenly for power, fluids, torque and items; data copies); the data links
    /// become the logic's wires, the shafts drive-line edges, the power cables circuit edges. Branches always come after
    /// the link they branch from, so one pass in order does it.
    /// </summary>
    public static void Rebuild(Construct c)
    {
        c.WireCount = 0;
        for (var i = 0; i < c.PartCount; i++)
            c.Parts[i].Watch = 0;
        c.ShaftEdgeCount = 0;
        c.PowerEdgeCount = 0;
        RebuildFlex(c);
        RebuildBuried(c); // (which cable and pipe segments lie in a wall: ConstructRoutesWalls.cs)
        BulkBelts.Count(c); // (its bulk belts: the belt step skips a body with none)
        ConstructStockpiles.Count(c); // (its stockpile pieces: the stockpile step skips a body with none)
        Span<byte> branches = stackalloc byte[c.RouteNodeCount + 1];
        branches.Clear();
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref var r = ref c.Routes[k];
            if (r.Parent != CRoute.NoParent && r.Parent < k && r.ParentNode < c.Routes[r.Parent].Count)
                branches[c.Routes[r.Parent].Start + r.ParentNode]++;
        }
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref var r = ref c.Routes[k];
            r.FirstCut = (ushort)(r.Count + 1);
            for (var s = 0; s <= r.Count; s++)
                if (SegmentHealth(c, k, s) <= 0)
                {
                    r.FirstCut = (ushort)s;
                    break;
                }
            r.Bends = 0;
            r.RayRun = 0;
            if (r.Count >= RayStride)
            {
                var run = 0f;
                var prior = RestPoint(c, k, -1);
                for (var i = 0; i <= r.Count; i++)
                {
                    var next = RestPoint(c, k, i);
                    run += Vector3.Distance(prior, next);
                    prior = next;
                    if (i % RayStride == RayStride - 1)
                    {
                        r.RayRun = MathF.Max(r.RayRun, run);
                        run = 0;
                    }
                }
            }
            var split = r.Type != RouteType.Data;
            float arrive;
            if (r.Parent != CRoute.NoParent && r.Parent < k)
            {
                ref var p = ref c.Routes[r.Parent];
                r.Source = p.Source;
                r.SourcePort = p.SourcePort;
                r.Fed = p.Fed && p.FirstCut > r.ParentNode;
                // The flow reaching the junction node, shared between the parent's way on and every branch there.
                arrive = p.Share0;
                for (var j = 0; j < r.ParentNode; j++)
                    if (split && branches[p.Start + j] > 0)
                        arrive /= 1 + branches[p.Start + j];
                arrive = split ? arrive / (1 + branches[p.Start + r.ParentNode]) : arrive;
            }
            else
            {
                r.Source = r.From;
                r.SourcePort = r.FromPort;
                r.Fed = r.From < c.PartCount;
                arrive = 1f;
            }
            r.Share0 = arrive;
            var end = arrive;
            if (split)
                for (var j = 0; j < r.Count; j++)
                    if (branches[r.Start + j] > 0)
                        end /= 1 + branches[r.Start + j];
            r.Share = end;
            if (r.Type == RouteType.Shaft)
            {
                var prev = Vector3.Zero;
                for (var i = -1; i < r.Count; i++)
                {
                    var d = RestPoint(c, k, i + 1) - RestPoint(c, k, i);
                    if (d.LengthSquared() < 1e-8f)
                        continue;
                    d = Vector3.Normalize(d);
                    if (prev != Vector3.Zero && Vector3.Dot(prev, d) < 0.9998f)
                        r.Bends++;
                    prev = d;
                }
            }
            if (!r.FedEnd || r.To >= c.PartCount || r.Source >= c.PartCount)
                continue;
            switch (r.Type)
            {
                case RouteType.Data:
                    var dup = false;
                    if (r.ToPort == WatchPort)
                    {
                        c.Parts[r.Source].Watch = (ushort)(r.To + 1); // (a sensor's watch link: no signal)
                        break;
                    }
                    var fromK = (byte)Math.Max(0, DataPort(r.SourcePort));
                    var toK = (byte)Math.Max(0, DataPort(r.ToPort));
                    for (var w = 0; w < c.WireCount && !dup; w++)
                        dup = c.Wires[w].From == r.Source && c.Wires[w].To == r.To && c.Wires[w].FromPort == fromK && c.Wires[w].ToPort == toK;
                    if (!dup && c.WireCount == c.Wires.Length && c.WireCount < Construct.MaxWires)
                        Array.Resize(ref c.Wires, Math.Min(Construct.MaxWires, Math.Max(8, c.WireCount * 2)));
                    if (!dup && c.WireCount < Construct.MaxWires)
                        c.Wires[c.WireCount++] = new CWire { From = r.Source, To = r.To, FromPort = fromK, ToPort = toK };
                    break;
                case RouteType.Shaft:
                    if (r.Parent == CRoute.NoParent && c.ShaftEdgeCount < Construct.MaxRoutes)
                    {
                        c.ShaftEdges[c.ShaftEdgeCount] = new CLink { A = r.From, SA = r.FromPort, B = r.To, SB = r.ToPort };
                        c.ShaftEff[c.ShaftEdgeCount++] = MathF.Pow(ShaftBendEff, r.Bends);
                    }
                    break;
                case RouteType.Power:
                    if (c.PowerEdgeCount < Construct.MaxRoutes)
                        c.PowerEdges[c.PowerEdgeCount++] = new CLink { A = r.Source, B = r.To };
                    break;
            }
        }
        ModuleSockets.PassThrough(c); // (a fitted module's plug passes on what reaches its plate's pipe ports: module-sockets.md 2.5)
    }

    /// <summary>Does an intact pipe carry fuel from a working tank to engine <paramref name="engine"/>?</summary>
    public static bool PipeFeeds(Construct c, int engine)
    {
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref var r = ref c.Routes[k];
            if (r.Type == RouteType.Pipe && r.To == engine && r.FedEnd && r.Source < c.PartCount && c.Parts[r.Source].D.Role is PartRole.FuelTank or PartRole.FluidTank && c.Parts[r.Source].Working
                && PortOf(c.DefOf(engine), RouteType.Pipe, r.ToPort) is { NoEffect: false, Fluid: "" or "fuel" })
                return true; // (only into the engine's fuel inlet: its coolant and exhaust ports do nothing yet)
        }
        return false;
    }

    /// <summary>
    /// One end of a link on its look line (user, 2026-11-17: aiming at a cable shows what it connects): the device and the port,
    /// "Battery #2: Power out". The device is numbered among the parts of its kind on the construct, in part order, only when
    /// there are two or more; a port with no name (the part itself) gives the device alone. Allocates: call it when the look changes.
    /// </summary>
    public static string EndLabel(Construct c, int part, RouteType t, byte port, bool input)
    {
        if (part < 0 || part >= c.PartCount)
            return "?";
        var d = c.DefOf(part);
        int number = 0, same = 0;
        for (var i = 0; i < c.PartCount; i++)
        {
            var di = c.DefOf(i);
            if (ReferenceEquals(di, d) || string.Equals(di.Name, d.Name, StringComparison.Ordinal))
            {
                same++;
                if (i <= part)
                    number++;
            }
        }
        var device = same >= 2 ? $"{d.Name} #{number}" : d.Name;
        var pn = PortName(d, t, port, input);
        return pn.Length > 0 ? $"{device}: {pn}" : device;
    }

    /// <summary>
    /// A pipe carries what its output port produces: when the input port it ends at wants another fluid ("exhaust into a
    /// fuel inlet") this says so, else null. A warning on the link, not a refusal.
    /// </summary>
    public static string? FluidWarning(Construct c, int route)
    {
        if (route < 0 || route >= c.RouteCount)
            return null;
        ref var r = ref c.Routes[route];
        if (r.Type != RouteType.Pipe || r.Source >= c.PartCount || r.To >= c.PartCount)
            return null;
        var fluid = CarriedFluid(c, r.Source, r.SourcePort);
        if (c.Parts[r.To].D is { Role: PartRole.FluidTank } td)
            return fluid.Length > 0 && ConstructFluid.Held(c.Parts[r.To], td) is { } held && ConstructFluid.Name(held) != fluid ? $"{fluid} refused, the tank holds {ConstructFluid.Name(held)}" : null;
        var want = PortOf(c.DefOf(r.To), RouteType.Pipe, r.ToPort) is { } ip ? ip.Fluid : "";
        return fluid.Length > 0 && want.Length > 0 && fluid != want ? $"{fluid} into a {want} inlet" : null;
    }

    /// <summary>The note on a link's look line about its ends: a fluid mismatch, or a port that does nothing yet.</summary>
    public static string? EndNote(Construct c, int route)
    {
        if (route < 0 || route >= c.RouteCount)
            return null;
        ref var r = ref c.Routes[route];
        if (HalfShaftNote(c, route) is { } hs)
            return hs;
        var warn = FluidWarning(c, route);
        var idle = r.Type is RouteType.Pipe or RouteType.Power && (r.To < c.PartCount && PortOf(c.DefOf(r.To), r.Type, r.ToPort) is { NoEffect: true }
                   || r.Source < c.PartCount && PortOf(c.DefOf(r.Source), r.Type, r.SourcePort) is { NoEffect: true });
        if (warn == null && !idle)
            return FlexNote(c, route);
        return warn != null ? idle ? $"WARNING: {warn} (no effect yet)" : $"WARNING: {warn}" : idle ? "(no effect yet)" : null;
    }

    // ---- The routing rules ---------------------------------------------------------------------------------------

    /// <summary>
    /// Can this link go on construct <paramref name="c"/>? Null when it can, else the reason (the preview shows it in red).
    /// <paramref name="parent"/> 255: from part <paramref name="from"/>'s port; otherwise a branch from link
    /// <paramref name="parent"/>'s segment <paramref name="parentSeg"/> at <paramref name="junction"/> (rest frame).
    /// <paramref name="nodes"/>: the nodes (rest frame, quantised, and the part each sits on). <paramref name="straight"/>:
    /// a migrated wire or fuel line (no nodes, checked for reach only). <paramref name="checkFrom"/>: see <see cref="PathRule"/>.
    /// </summary>
    public static string? Check(ConstructWorld? world, Construct c, RouteType type, int from, byte fromPort, int parent, int parentSeg, Vector3 junction,
        ReadOnlySpan<CRouteNode> nodes, int to, byte toPort, bool straight = false, int checkFrom = 1, bool tidy = false)
    {
        if (CheckEnds(world, c, type, from, fromPort, parent, parentSeg, junction, nodes.Length, to, toPort) is { } why)
            return why;
        if (tidy && Unfixed(c, type, parent != CRoute.NoParent ? -1 : from, to, nodes, Math.Max(0, checkFrom - 1)) is { } loose)
            return loose;
        if (type == RouteType.Conveyor && parent != CRoute.NoParent)
            return "a conveyor doesn't branch: a piece can't split";
        if (type == RouteType.Belt && parent != CRoute.NoParent)
            return "a bulk belt doesn't branch: part its runs with a Belt Sorter";
        // The geometry: every point in the rest frame (each segment at joint angle 0), checked by the one path rule the
        // client's preview uses too (PathRule).
        var count = nodes.Length + 2;
        Span<Vector3> pts = count <= OnStack ? stackalloc Vector3[OnStack] : new Vector3[count];
        Span<int> hosts = count <= OnStack ? stackalloc int[OnStack] : new int[count];
        var n = 0;
        if (parent != CRoute.NoParent)
        {
            pts[n] = junction;
            hosts[n++] = HostOf(c, parent, parentSeg);
        }
        else
        {
            pts[n] = PortPoint(c, from, fromPort, type);
            hosts[n++] = from;
        }
        for (var i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Host >= c.PartCount)
                return "a node must sit on this construct";
            if (!float.IsFinite(nodes[i].Pos.X + nodes[i].Pos.Y + nodes[i].Pos.Z))
                return "bad node";
            pts[n] = nodes[i].Pos;
            hosts[n++] = nodes[i].Host;
        }
        pts[n] = PortPoint(c, to, toPort, type);
        hosts[n++] = to;
        return PathRule(c, type, pts[..n], hosts[..n], parent != CRoute.NoParent, parent != CRoute.NoParent ? (byte)255 : fromPort, true, toPort, straight, checkFrom)
            ?? (type == RouteType.Conveyor ? ConveyorTurns(c, pts[..n], hosts[..n]) : null); // (ConstructRoutesEnds.cs)
    }

    /// <summary>A path of up to this many points is worked on the stack; a longer one, which is rare and made once, on the heap (a whole link's arrays would be half a megabyte of stack).</summary>
    private const int OnStack = 64;

    /// <summary>
    /// The part of <see cref="Check"/> that no route can change: the ports, what the parts take, the caps. The auto-router looks
    /// here first: when this says no there is nothing to search for. Null when the ends are fine, else the reason.
    /// </summary>
    public static string? CheckEnds(ConstructWorld? world, Construct c, RouteType type, int from, byte fromPort, int parent, int parentSeg, Vector3 junction,
        int nodes, int to, byte toPort)
    {
        if (type >= RouteType.COUNT)
            return "no such link type";
        if (to < 0 || to >= c.PartCount)
            return "no such part";
        if (c.RouteCount >= Construct.MaxRoutes)
            return $"at most {Construct.MaxRoutes} links a construct";
        if (nodes > Construct.MaxNodesPerRoute)
            return $"a link has at most {Construct.MaxNodesPerRoute} nodes";
        if (c.RouteNodeCount + nodes + 1 > Construct.MaxRouteNodes)
            return "this construct has all the link nodes it can take";
        if (world != null && world.TotalRoutes >= world.WireCap)
            return "the world has all the links it can take";
        int source;
        if (parent != CRoute.NoParent)
        {
            if (parent < 0 || parent >= c.RouteCount)
                return "that link is gone";
            ref var p = ref c.Routes[parent];
            if (p.Type != type)
                return $"a {Name(type)} can't branch off a {Name(p.Type)}";
            if (type == RouteType.Shaft && ShaftJunctionNeedsTBox)
                return "a drive shaft branches only through a T gearbox: end the shaft at one and start the branch from its other port";
            if (parentSeg < 0 || parentSeg > p.Count)
                return "no such segment";
            if (SegmentHealth(c, parent, parentSeg) <= 0)
                return "that segment is cut: repair it first";
            if (c.Routes[parent].Count + 1 > Construct.MaxNodesPerRoute)
                return $"a link has at most {Construct.MaxNodesPerRoute} nodes";
            source = p.Source;
            // The junction must lie on that segment.
            var a = Point(c, parent, parentSeg - 1, out _);
            var b = Point(c, parent, parentSeg, out _);
            Geometry.ClosestSegmentSegment(a, b, junction, junction, out var on, out _);
            if (Vector3.Distance(on, junction) > 0.03f)
                return "the branch must start on the link";
        }
        else
        {
            if (from < 0 || from >= c.PartCount)
                return "no such part";
            source = from;
        }
        var fd = c.DefOf(source);
        var td = c.DefOf(to);
        if (c.Parts[source].Broken || c.Parts[to].Broken)
            return "that part is wrecked";
        if (parent == CRoute.NoParent && !IsOutput(fd, type))
            return NoPortWhy(fd, type, input: false);
        var watch = type == RouteType.Data && IsWatch(fd, parent != CRoute.NoParent ? c.Routes[parent].SourcePort : fromPort);
        if (watch != (type == RouteType.Data && toPort == WatchPort))
            return watch ? "a watch link ends at the part it watches" : "only a sensor's watch output ends there";
        if (!watch && !IsInput(td, type))
            return NoPortWhy(td, type, input: true);
        if (parent == CRoute.NoParent && from == to && !(type == RouteType.Data && td.Role == PartRole.Logic))
            return "a part can't be linked to itself";
        if (type == RouteType.Data && !watch)
        {
            if (td.Logic == CLogic.Reader && fd.Role != PartRole.Seat)
                return "an input reader reads a seat: wire it from one";
            if (ConstructModules.LinkWhy(c.DefOf(source), parent != CRoute.NoParent ? c.Routes[parent].SourcePort : fromPort, td, toPort) is { } moduleWhy)
                return moduleWhy;
            if (c.RoutesInto(to, RouteType.Data) >= td.MaxInputs)
                return $"a {td.Name} takes at most {td.MaxInputs} input{(td.MaxInputs == 1 ? "" : "s")}";
        }
        var srcPort = parent != CRoute.NoParent ? c.Routes[parent].SourcePort : fromPort;
        for (var k = 0; k < c.RouteCount; k++)
            if (c.Routes[k].Type == type && c.Routes[k].Source == source && c.Routes[k].To == to && (type != RouteType.Data || c.Routes[k].SourcePort == srcPort && c.Routes[k].ToPort == toPort))
                return "those are already linked";
        if (type == RouteType.Shaft)
        {
            if (fromPort == 255 || toPort == 255 || fromPort >= fd.Sockets.Length || toPort >= td.Sockets.Length)
                return "a drive shaft goes into a drive port";
            Span<byte> ports = stackalloc byte[16];
            if (!Contains(ports[..Ports(c, from, type, ports, input: false)], fromPort))
                return $"that port of the {fd.Name} is taken or is not a shaft output";
            if (!Contains(ports[..Ports(c, to, type, ports, input: true)], toPort))
                return $"that port of the {td.Name} is taken or is not a shaft input";
        }
        else if (type is RouteType.Pipe or RouteType.Power or RouteType.Chute or RouteType.Feed or RouteType.Conveyor or RouteType.Belt)
        {
            Span<byte> ports = stackalloc byte[16];
            if (parent == CRoute.NoParent && !Contains(ports[..Ports(c, from, type, ports, input: false)], fromPort))
                return $"the {fd.Name} has no such {TypeKey(type)} output port";
            if (!Contains(ports[..Ports(c, to, type, ports, input: true)], toPort))
                return $"the {td.Name} has no such {TypeKey(type)} input port";
        }
        else if (type == RouteType.Data && (fromPort != 255 || toPort != 255))
        {
            // Named data ports (the spawners): an output port of the source, an input port of the part it goes into.
            var fk = DataPort(fromPort);
            var tk = DataPort(toPort);
            if (fk < 0 || fromPort != 255 && (parent != CRoute.NoParent || fk >= fd.DataOut.Length) || tk < 0 || toPort != 255 && toPort != WatchPort && tk >= td.DataIn.Length)
                return "that part has no such data port";
        }
        else if (fromPort != 255 || toPort != 255)
            return "only a drive shaft, a pipe or a power cable goes into a named port";
        return null;
    }

    /// <summary>
    /// The routing rule for a path (rest frame), one rule for the server's <see cref="Check"/> and the client's preview:
    /// <paramref name="pts"/>[0] is the start (the output's port point, or a junction on a parent link when
    /// <paramref name="junctionStart"/>), then the nodes, then, when <paramref name="closed"/>, the input's port point
    /// (an open path is a link still being routed: its last point is the candidate node). <paramref name="hosts"/>: the
    /// part each point is on (the start's: the output, or the parent segment's host; the end's: the input). Checks the
    /// segment lengths, a shaft crossing a joint, nodes sinking into parts and segments passing through them (with the
    /// clipping grace at the ends and the embedding forgiveness: <see cref="Grace"/>, <see cref="EmbedFraction"/>), and
    /// the type's angle rule. A shaft ending on a suspension is a half shaft (ConstructHalfShaft.cs): its own reach, and its
    /// end may cross the suspension's travel and a steering pivot. <paramref name="checkFrom"/>: the first segment to check for
    /// clipping and bends: a preview passes the last ones, since the rest were checked as they were laid and a long link
    /// is checked as the player moves the crosshair; the server checks it all. Null when it is fine, else the reason.
    /// A short path allocates nothing.
    /// </summary>
    public static string? PathRule(Construct c, RouteType type, ReadOnlySpan<Vector3> ptsIn, ReadOnlySpan<int> hosts, bool junctionStart, byte fromPort, bool closed, byte toPort,
        bool straight = false, int checkFrom = 1)
    {
        var n = ptsIn.Length;
        if (n < 2 || hosts.Length < n)
            return null;
        checkFrom = Math.Clamp(checkFrom, 1, n - 1);
        Span<Vector3> restPts = n <= OnStack ? stackalloc Vector3[OnStack] : new Vector3[n];
        scoped ReadOnlySpan<Vector3> pts = ptsIn;
        for (var i = 0; i < n; i++)
            if (hosts[i] < 0 || hosts[i] >= c.PartCount)
                return "a node must sit on this construct";
        var radius = Radius(type);
        var half = closed && type == RouteType.Shaft && IsHalfShaft(c, hosts[n - 1]);
        var reach = half ? HalfShaftReach(c.DefOf(hosts[n - 1])) : float.PositiveInfinity; // (a half shaft's reach is its own, from its arm; any other link has none, only its spans' limit)
        Span<float> along = n <= OnStack ? stackalloc float[OnStack] : new float[n];
        // Frames (board item fd01): a freeform (fixed-pose) segment is rigidly part of its parent, so a link may cross the
        // seam. Its points are each in their host's frame; across frames they are all taken into the body's rest frame, and
        // only the parts of that frame are checked for clipping (the freeform pieces' boxes are turned off its axes).
        var frame = 0;
        var inRest = false;
        if (c.FreeformCount > 0)
        {
            frame = c.FrameOf(c.Parts[hosts[0]].Seg);
            for (var i = 1; i < n && !inRest; i++)
                inRest = c.FrameOf(c.Parts[hosts[i]].Seg) != frame;
            if (inRest)
            {
                frame = 0;
                for (var i = 0; i < n; i++)
                    restPts[i] = c.ToRest(c.Parts[hosts[i]].Seg, pts[i]);
                pts = restPts[..n];
            }
        }
        along[0] = 0;
        for (var i = 1; i < n; i++)
        {
            var len = Vector3.Distance(pts[i - 1], pts[i]);
            if (!straight && len < (i == 1 && !junctionStart || closed && i == n - 1 ? MinEndSegment : MinSegment))
                return "those nodes are too close together";
            along[i] = along[i - 1] + len;
            if (half && along[i] > reach)
                return $"too far: half shaft reaches {reach:0.#} m";
            if (len > MaxSegment && !half)
                return $"a segment reaches at most {MaxSegment:0} m: add a node";
        }
        var length = along[n - 1];
        if (straight)
            return null;
        if (half && HalfShaftCross(c, hosts[0], hosts[n - 1]) is { } crossWhy)
            return crossWhy;
        if (type == RouteType.Shaft)
            for (var i = 1; i < (half || c.Parts[hosts[n - 1]].D.Rotor != null ? n - 1 : n); i++) // (a tilting rotor's shaft ends over its joint: a flexible drive, ConstructRotor.cs)
                if (c.MoveSeg(c.Parts[hosts[i]].Seg) != c.MoveSeg(c.Parts[hosts[0]].Seg))
                    return "a drive shaft can't cross a joint: fit a U joint or CV joint there";
        // The clipping grace (board item lg01): from where the link leaves its output (or from its junction) and up to
        // where it enters its input, nothing clips it for Grace(radius).
        var graceStart = Grace(radius) + (junctionStart ? 0f : ExitAlongIn(c, hosts[0], pts[0], pts[1], inRest));
        var graceEnd = closed ? half ? HalfShaftGrace(c, hosts[n - 1], toPort, pts[n - 1], pts[n - 2], inRest) : Grace(radius) + ExitAlongIn(c, hosts[n - 1], pts[n - 1], pts[n - 2], inRest) : 0f;
        // Nodes don't sink into a part (deeper than the embedding forgiveness), outside the grace.
        var last = closed ? n - 1 : n;
        var walls = Buryable(type); // (a cable or pipe may run inside walls, floors and frames: ConstructRoutesWalls.cs)
        for (var i = checkFrom; i < last; i++)
        {
            if (along[i] <= graceStart || closed && length - along[i] <= graceEnd)
                continue;
            if (NodeSinks(c, pts[i], radius, frame: frame, walls: walls) is { } inside)
                return $"that node would sink into the {c.DefOf(inside).Name} (node {i} at {pts[i].X:0.0} {pts[i].Y:0.0} {pts[i].Z:0.0}): place it on the surface";
        }
        // Segments don't pass through solid parts (the output and input themselves excepted on the end segments, where it
        // plugs in), outside the grace.
        for (var i = checkFrom; i < n; i++)
        {
            var a = pts[i - 1];
            var b = pts[i];
            var len = along[i] - along[i - 1];
            var t0 = MathF.Max(0f, graceStart - along[i - 1]);
            var t1 = len - (closed ? MathF.Max(0f, graceEnd - (length - along[i])) : 0f);
            if (t1 <= t0 || len < 1e-6f || Flexes(c, type, c.Parts[hosts[i - 1]].Seg, c.Parts[hosts[i]].Seg))
                continue; // (a chute's flexible section moves with its joint: where it runs at rest clips nothing)
            var d = (b - a) / len;
            var skipA = i == 1 ? hosts[0] : -1;
            var skipB = closed && i == n - 1 && !half ? hosts[n - 1] : -1; // (a half shaft ends on the hub: the rest of its suspension, the mount, is in the way like any part)
            if (SegmentBlocked(c, a + d * t0, a + d * t1, radius, skipA, skipB, frame, walls) is { } wall)
                return $"it would pass through the {c.DefOf(wall).Name} (segment {i}, {a.X:0.0} {a.Y:0.0} {a.Z:0.0} to {b.X:0.0} {b.Y:0.0} {b.Z:0.0}): route it round (or through an opening)";
        }
        // The type's angle rule.
        var prev = type == RouteType.Shaft && !junctionStart ? PortDirIn(c, hosts[0], fromPort, inRest) : Vector3.Zero;
        var bendFrom = Math.Max(1, checkFrom - 1);
        if (bendFrom > 1)
            prev = Vector3.Zero; // (the segment before the first one checked only gives the way in)
        for (var i = bendFrom; i < n; i++)
        {
            var d = Vector3.Normalize(pts[i] - pts[i - 1]);
            if (prev != Vector3.Zero && !(Flexes(c, type, c.Parts[hosts[i - 1]].Seg, c.Parts[hosts[i]].Seg) || i >= 2 && Flexes(c, type, c.Parts[hosts[i - 2]].Seg, c.Parts[hosts[i - 1]].Seg)))
            {
                var bend = MathF.Acos(Math.Clamp(Vector3.Dot(prev, d), -1f, 1f)) * 180f / MathF.PI;
                if (BendRule(type, prev, d) is { } why)
                    return i == 1 && prev == PortDirIn(c, hosts[0], fromPort, inRest) && type == RouteType.Shaft && c.FrameOf(c.Parts[hosts[0]].Seg) != 0 && bend <= 80f
                        ? $"the {c.DefOf(hosts[0]).Name}'s output is {bend:0} degrees off the shaft (at most {ShaftMaxBendDeg:0}): add a U joint" : why;
            }
            prev = d;
        }
        if (type == RouteType.Shaft && closed)
        {
            var into = -PortDirIn(c, hosts[n - 1], toPort, inRest);
            var bend = MathF.Acos(Math.Clamp(Vector3.Dot(prev, into), -1f, 1f)) * 180f / MathF.PI;
            if (half)
                return HalfShaftAngle(c, hosts[n - 1], pts[n - 2], pts[n - 1], into, bend, inRest);
            if (bend > ShaftMaxBendDeg + AngleSlackDeg)
                return c.FrameOf(c.Parts[hosts[n - 1]].Seg) != 0
                    ? $"the {c.DefOf(hosts[n - 1]).Name}'s input is {bend:0} degrees off the shaft (at most {ShaftMaxBendDeg:0}): add a U joint"
                    : $"a drive shaft goes into a port at most {ShaftMaxBendDeg:0} degrees off its line ({bend:0} here)";
        }
        return null;
    }

    private static bool Contains(ReadOnlySpan<byte> s, byte v)
    {
        foreach (var x in s)
            if (x == v)
                return true;
        return false;
    }

    /// <summary>Why a bend of <paramref name="deg"/> degrees breaks a type's rule, or null.</summary>
    public static string? BendRule(RouteType type, float deg)
    {
        switch (type)
        {
            case RouteType.Pipe:
            case RouteType.Chute:
            case RouteType.Conveyor:
            case RouteType.Belt:
            {
                var step = type == RouteType.Pipe ? PipeStepDeg : ChuteStepDeg;
                var off = MathF.Abs(deg - MathF.Round(deg / step) * step);
                if (off > AngleSlackDeg)
                    return $"a {Name(type)} bends in {step:0} degree steps ({deg:0} here)";
                return null;
            }
            case RouteType.Shaft:
                if (deg > 80f)
                    return "a drive shaft can't turn a corner: fit a right-angle gearbox there";
                if (deg > ShaftMaxBendDeg + AngleSlackDeg)
                    return $"a drive shaft bends at most {ShaftMaxBendDeg:0} degrees at a U joint ({deg:0} here)";
                return null;
            default:
                return null;
        }
    }

    /// <summary>
    /// Why a bend from way <paramref name="from"/> to way <paramref name="to"/> (unit vectors) breaks a type's rule, or null. A chute's or a
    /// conveyor's change of grade alone (both ways in one upright plane, the same way along it, up to a right angle) may be any angle: an
    /// incline climbs straight and its crest and foot are drawn as curves (docs/sandbox/design/conveyor-inclines.md, the user's answer: the
    /// look and the laying only, nothing about what the link carries). Plan turns keep their steps.
    /// </summary>
    public static string? BendRule(RouteType type, Vector3 from, Vector3 to)
    {
        var deg = MathF.Acos(Math.Clamp(Vector3.Dot(from, to), -1f, 1f)) * 180f / MathF.PI;
        if (type == RouteType.Belt && MathF.Max(BulkBelts.Grade(from), BulkBelts.Grade(to)) > BulkBelts.MaxClimbSin)
            return $"a bulk belt climbs at most {BulkBelts.MaxClimbDeg:0} degrees: its load slides back";
        if (type is RouteType.Chute or RouteType.Conveyor or RouteType.Belt && deg <= 90f + AngleSlackDeg && GradeOnly(from, to))
            return null;
        return BendRule(type, deg);
    }

    /// <summary>True when two ways differ only in grade: in one upright plane, the same way along it (or one of them straight up or down).</summary>
    public static bool GradeOnly(Vector3 from, Vector3 to)
    {
        var a = new Vector2(from.X, from.Z);
        var b = new Vector2(to.X, to.Z);
        var la = a.Length();
        var lb = b.Length();
        if (la < 0.03f || lb < 0.03f)
            return true;
        return Vector2.Dot(a, b) / (la * lb) > GradePlaneCos;
    }

    private static readonly float GradePlaneCos = MathF.Cos(4f * MathF.PI / 180f); // (a node on the 1 cm grid turns a 0.25 m segment's plan up to about 2.3 degrees)

    /// <summary>The part a segment of a link is fixed to at its far end (a junction on it sits there).</summary>
    public static int HostOf(Construct c, int route, int seg)
    {
        ref var r = ref c.Routes[route];
        return seg < r.Count ? c.RouteNodes[r.Start + seg].Host : r.To;
    }

    // ---- Clipping grace and embedding forgiveness (board item dev-sandbox-link-clip-grace-lg01) -------------------

    public const float GraceDiameters = 2f; // the clipping grace at each end: this many of the link's diameters...
    public const float GraceExtra = 0.10f; // ...plus this much (metres)
    public const float EmbedFraction = 0.6f; // a link may sink this much of its thickness into a part
    public const float EmbedSlack = 0.002f; // (float noise on the 1 cm grid)

    /// <summary>How far from its output (or junction) and from its input a link of <paramref name="radius"/> clips nothing.</summary>
    public static float Grace(float radius) => GraceDiameters * 2f * radius + GraceExtra;

    /// <summary>How far a link's centreline may be inside a part's surface: (2 x EmbedFraction - 1) x radius (0.2 x radius at 60%).</summary>
    public static float EmbedDepth(float radius) => (2f * EmbedFraction - 1f) * radius;

    /// <summary>The signed distance from <paramref name="p"/> to the nearest solid box (rest frame; negative inside one), and its part (-1: none).</summary>
    public static float SignedDistance(Construct c, Vector3 p, int skipA, int skipB, out int part, int frame = -1)
    {
        var best = float.MaxValue;
        part = -1;
        for (var i = 0; i < c.PartCount; i++)
        {
            if (i == skipA || i == skipB || frame >= 0 && c.FreeformCount > 0 && c.FrameOf(c.Parts[i].Seg) != frame)
                continue;
            var d = c.DefOf(i);
            for (var b = 0; b < d.SolidBoxes; b++)
            {
                c.BoxOf(i, b, out var centre, out var half);
                var q = Vector3.Abs(p - centre) - half;
                var sd = Vector3.Max(q, Vector3.Zero).Length() + MathF.Min(MathF.Max(q.X, MathF.Max(q.Y, q.Z)), 0f);
                if (sd < best)
                {
                    best = sd;
                    part = i;
                }
            }
        }
        return best;
    }

    /// <summary>The solid part a node of a link of <paramref name="radius"/> at <paramref name="p"/> sinks into past the embedding forgiveness (rest frame), or null.</summary>
    public static int? NodeSinks(Construct c, Vector3 p, float radius, int skipA = -1, int skipB = -1, int frame = -1, bool walls = false)
    {
        var limit = -(EmbedDepth(radius) + EmbedSlack);
        if (!TreeFits(c, frame) && !walls)
        {
            var sd = SignedDistance(c, p, skipA, skipB, out var part, frame);
            return part >= 0 && sd < limit ? part : null;
        }
        var tree = TreeFits(c, frame);
        // (a big body: only a part whose bounds hold the point can hold it deep enough)
        var hits = Construct.PartScratch;
        var n = tree ? c.PartsInBox(p, p, hits) : c.PartCount;
        var best = limit;
        int? found = null;
        for (var h = 0; h < n; h++)
        {
            var i = tree ? hits[h] : h;
            if (i == skipA || i == skipB || frame >= 0 && c.FreeformCount > 0 && c.FrameOf(c.Parts[i].Seg) != frame)
                continue;
            var d = c.DefOf(i);
            for (var b = 0; b < d.SolidBoxes; b++)
            {
                if (walls && WallBox(d, b))
                    continue; // (a cable or pipe may lie in a wall: ConstructRoutesWalls.cs)
                c.BoxOf(i, b, out var centre, out var half);
                var q = Vector3.Abs(p - centre) - half;
                var sd = Vector3.Max(q, Vector3.Zero).Length() + MathF.Min(MathF.Max(q.X, MathF.Max(q.Y, q.Z)), 0f);
                if (sd < best)
                {
                    best = sd;
                    found = i;
                }
            }
        }
        return found;
    }

    /// <summary>
    /// May a check in <paramref name="frame"/> ask the part tree? The tree is in the body's rest frame, so only for frame 0 (or a
    /// body with no freeform welds, where every frame is that one), and only on a body big enough to have one; a small body
    /// walks its list in part order, as it always did.
    /// </summary>
    private static bool TreeFits(Construct c, int frame) => c.PartCount >= Construct.TreeMinParts && (c.FreeformCount == 0 || frame == 0);

    /// <summary>The solid part a segment of a link of <paramref name="radius"/> passes through past the embedding forgiveness (each box shrunk by <see cref="EmbedDepth"/>), or null.</summary>
    public static int? SegmentBlocked(Construct c, Vector3 a, Vector3 b, float radius, int skipA, int skipB, int frame = -1, bool walls = false) =>
        Blocked(c, a, b, -(EmbedDepth(radius) + EmbedSlack), skipA, skipB, frame, walls);

    /// <summary>The solid part segment ab passes through (each box grown by <paramref name="grow"/>, shrunk when negative), or null.</summary>
    public static int? Blocked(Construct c, Vector3 a, Vector3 b, float grow, int skipA, int skipB, int frame = -1, bool walls = false)
    {
        var d = b - a;
        var tree = TreeFits(c, frame);
        var hits = Construct.PartScratch;
        var count = tree ? c.PartsInBox(Vector3.Min(a, b) - new Vector3(MathF.Max(grow, 0f)), Vector3.Max(a, b) + new Vector3(MathF.Max(grow, 0f)), hits) : c.PartCount;
        for (var at = 0; at < count; at++)
        {
            var i = tree ? hits[at] : at;
            if (i == skipA || i == skipB || frame >= 0 && c.FreeformCount > 0 && c.FrameOf(c.Parts[i].Seg) != frame)
                continue;
            var def = c.DefOf(i);
            for (var k = 0; k < def.SolidBoxes; k++)
            {
                if (walls && WallBox(def, k))
                    continue; // (a cable or pipe may pass through and lie in a wall, a floor or a frame: ConstructRoutesWalls.cs)
                c.BoxOf(i, k, out var centre, out var half);
                var h = half + new Vector3(grow);
                if (h.X <= 0 || h.Y <= 0 || h.Z <= 0)
                    continue;
                if (SegmentHitsBox(a - centre, d, h))
                    return i;
            }
        }
        return null;
    }

    /// <summary>
    /// <see cref="ExitAlong"/> for points in the body's rest frame when <paramref name="inRest"/> (the part's boxes are in its own
    /// segment's frame: the points go back into it first; a rigid move keeps the distance).
    /// </summary>
    public static float ExitAlongIn(Construct c, int part, Vector3 a, Vector3 b, bool inRest)
    {
        if (!inRest || part < 0 || part >= c.PartCount || c.Parts[part].Seg == 0)
            return ExitAlong(c, part, a, b);
        c.RestPose(c.Parts[part].Seg, out var q, out var t);
        var inv = Quaternion.Conjugate(q);
        return ExitAlong(c, part, Vector3.Transform(a - t, inv), Vector3.Transform(b - t, inv));
    }

    /// <summary><see cref="PortDir"/> in the body's rest frame when <paramref name="inRest"/>.</summary>
    public static Vector3 PortDirIn(Construct c, int part, byte port, bool inRest)
    {
        var d = PortDir(c, part, port);
        return inRest && part >= 0 && part < c.PartCount ? c.DirToRest(c.Parts[part].Seg, d) : d;
    }

    /// <summary>Point <paramref name="i"/> of link <paramref name="r"/> in the body's rest frame (every moving joint at 0; only freeform welds turn it).</summary>
    public static Vector3 RestPoint(Construct c, int r, int i)
    {
        var p = Point(c, r, i, out var seg);
        return c.ToRest(seg, p);
    }

    /// <summary>How far along segment ab (from a) it runs inside part <paramref name="part"/>'s solid boxes before it leaves them (0: a is outside).</summary>
    public static float ExitAlong(Construct c, int part, Vector3 a, Vector3 b)
    {
        if (part < 0 || part >= c.PartCount)
            return 0f;
        var d = b - a;
        var len = d.Length();
        if (len < 1e-6f)
            return 0f;
        var def = c.DefOf(part);
        var exit = 0f;
        // (boxes that touch: keep extending while one starts where the run so far ends)
        for (var pass = 0; pass < 4; pass++)
        {
            var grew = false;
            for (var k = 0; k < def.SolidBoxes; k++)
            {
                c.BoxOf(part, k, out var centre, out var half);
                if (!SegmentBoxSpan(a - centre, d, half, out var t0, out var t1))
                    continue;
                if (t0 * len <= exit + 1e-3f && t1 * len > exit + 1e-5f)
                {
                    exit = MathF.Min(t1, 1f) * len;
                    grew = true;
                }
            }
            if (!grew)
                break;
        }
        return exit;
    }

    private static bool SegmentBoxSpan(Vector3 o, Vector3 d, Vector3 h, out float t0, out float t1)
    {
        t0 = float.MinValue;
        t1 = float.MaxValue;
        for (var ax = 0; ax < 3; ax++)
        {
            var oa = o[ax];
            var da = d[ax];
            if (MathF.Abs(da) < 1e-9f)
            {
                if (oa < -h[ax] || oa > h[ax])
                    return false;
                continue;
            }
            var ta = (-h[ax] - oa) / da;
            var tb = (h[ax] - oa) / da;
            if (ta > tb)
                (ta, tb) = (tb, ta);
            t0 = MathF.Max(t0, ta);
            t1 = MathF.Min(t1, tb);
            if (t0 > t1)
                return false;
        }
        return t1 >= 0f && t0 <= 1f;
    }

    // ---- Hold to adjust a node (board item lg01: the client's adjust mode; the server re-checks the result) -------

    public const int AdjustMaxCm = 50; // the search and the wheel go at most this far out along the normal
    public const int AdjustStepCm = 1, AdjustBigStepCm = 5; // a wheel notch (Ctrl: the big step)

    /// <summary>How far in (cm, negative) a node may be adjusted from its snapped spot (radius off the surface): down to the embedding limit.</summary>
    public static int AdjustMinCm(RouteType type)
    {
        var r = Radius(type);
        return -(int)MathF.Floor((r + EmbedDepth(r)) * 100f + 1e-3f);
    }

    /// <summary>The node <paramref name="cm"/> centimetres along <paramref name="normal"/> from <paramref name="basePos"/> (rest frame, on the 1 cm grid).</summary>
    public static Vector3 AdjustPos(Vector3 basePos, Vector3 normal, int cm)
    {
        var nrm = normal.LengthSquared() > 1e-8f ? Vector3.Normalize(normal) : Vector3.UnitY;
        return ConstructWorld.Quantise(basePos + nrm * (cm * 0.01f));
    }

    /// <summary>Clamps an adjust offset to its range.</summary>
    public static int AdjustClamp(RouteType type, int cm) => Math.Clamp(cm, AdjustMinCm(type), AdjustMaxCm);

    /// <summary>
    /// The adjust search: from the snapped spot, out along the normal first (1 cm steps up to <see cref="AdjustMaxCm"/>),
    /// then in down to the embedding limit; the first offset whose node <paramref name="rule"/> accepts (null), or null.
    /// </summary>
    public static int? AdjustSearch<T>(RouteType type, Vector3 basePos, Vector3 normal, ref T rule) where T : struct, INodeRule
    {
        if (rule.Why(AdjustPos(basePos, normal, 0)) == null)
            return 0;
        for (var cm = 1; cm <= AdjustMaxCm; cm++)
            if (rule.Why(AdjustPos(basePos, normal, cm)) == null)
                return cm;
        for (var cm = -1; cm >= AdjustMinCm(type); cm--)
            if (rule.Why(AdjustPos(basePos, normal, cm)) == null)
                return cm;
        return null;
    }

    /// <summary>A rule for one node's spot (the adjust search tries spots through it): null when the link is fine with the node there.</summary>
    public interface INodeRule
    {
        string? Why(Vector3 pos);
    }

    /// <summary>
    /// The rule for a link being routed (open) with its next node at a spot: the start (an output's port, or a junction on
    /// <paramref name="Parent"/>), the nodes so far, then the spot. One rule with the server's (<see cref="PathRule"/>).
    /// </summary>
    public struct OpenRule : INodeRule
    {
        public Construct C;
        public RouteType Type;
        public int From; // the output (when Parent is CRoute.NoParent)
        public byte FromPort;
        public int Parent, ParentSeg; // a branch: the link and its segment (CRoute.NoParent: from a part)
        public Vector3 Junction;
        public CRouteNode[] Nodes; // the nodes so far (Count of them)
        public int Count;
        public ushort Host; // the part the next node sits on

        public readonly string? Why(Vector3 pos) => OpenPath(C, Type, From, FromPort, Parent, ParentSeg, Junction, Nodes.AsSpan(0, Count), pos, Host);
    }

    /// <summary>The rule for a link being routed with its next node at <paramref name="next"/> on part <paramref name="host"/> (see <see cref="OpenRule"/>).</summary>
    public static string? OpenPath(Construct c, RouteType type, int from, byte fromPort, int parent, int parentSeg, Vector3 junction, ReadOnlySpan<CRouteNode> nodes, Vector3 next,
        int host)
    {
        if (nodes.Length >= Construct.MaxNodesPerRoute)
            return $"a link has at most {Construct.MaxNodesPerRoute} nodes";
        if (host < 0 || host >= c.PartCount)
            return "a node must sit on this construct";
        var count = nodes.Length + 2;
        Span<Vector3> pts = count <= OnStack ? stackalloc Vector3[OnStack] : new Vector3[count];
        Span<int> hosts = count <= OnStack ? stackalloc int[OnStack] : new int[count];
        var n = 0;
        if (parent != CRoute.NoParent)
        {
            if (parent < 0 || parent >= c.RouteCount)
                return "that link is gone";
            pts[n] = junction;
            hosts[n++] = HostOf(c, parent, parentSeg);
        }
        else
        {
            if (from < 0 || from >= c.PartCount)
                return "no such part";
            pts[n] = PortPoint(c, from, fromPort, type);
            hosts[n++] = from;
        }
        for (var i = 0; i < nodes.Length; i++)
        {
            pts[n] = nodes[i].Pos;
            hosts[n++] = nodes[i].Host;
        }
        pts[n] = next;
        hosts[n++] = host;
        if (Tidies(type) && host != (parent != CRoute.NoParent ? -1 : from) && !IsFixing(c.DefOf(host)))
            return FixingWhy(c, type, host);
        return PathRule(c, type, pts[..n], hosts[..n], parent != CRoute.NoParent, parent != CRoute.NoParent ? (byte)255 : fromPort, false, 255, checkFrom: nodes.Length) // (only the new end: the rest was checked as it was laid)
            ?? (type == RouteType.Conveyor ? ConveyorTurns(c, pts[..n], hosts[..n], nodes.Length) : null);
    }

    /// <summary>The rule for a whole link (the server's <see cref="Check"/>) with node <c>Node</c> of its nodes at a spot: the input end's adjust (its last node).</summary>
    public struct ClosedRule : INodeRule
    {
        public ConstructWorld? World;
        public Construct C;
        public RouteType Type;
        public int From;
        public byte FromPort;
        public int Parent, ParentSeg;
        public Vector3 Junction;
        public CRouteNode[] Nodes;
        public int Count, Node;
        public int To;
        public byte ToPort;

        public readonly string? Why(Vector3 pos)
        {
            var keep = Nodes[Node].Pos;
            Nodes[Node].Pos = pos;
            var why = Check(World, C, Type, From, FromPort, Parent, ParentSeg, Junction, Nodes.AsSpan(0, Count), To, ToPort, checkFrom: Node); // (only the path round the node)
            Nodes[Node].Pos = keep;
            return why;
        }
    }

    /// <summary>The rule for moving node <c>Node</c> of link <c>Route</c> (the edit mode's move node; the server's <see cref="CheckMove"/>).</summary>
    public struct MoveRule : INodeRule
    {
        public Construct C;
        public int Route, Node;
        public ushort Host;

        public readonly string? Why(Vector3 pos) => CheckMove(C, Route, Node, pos, Host);
    }

    private static bool SegmentHitsBox(Vector3 o, Vector3 d, Vector3 h)
    {
        float t0 = 0, t1 = 1;
        for (var ax = 0; ax < 3; ax++)
        {
            var oa = o[ax];
            var da = d[ax];
            if (MathF.Abs(da) < 1e-9f)
            {
                if (oa < -h[ax] || oa > h[ax])
                    return false;
                continue;
            }
            var ta = (-h[ax] - oa) / da;
            var tb = (h[ax] - oa) / da;
            if (ta > tb)
                (ta, tb) = (tb, ta);
            t0 = MathF.Max(t0, ta);
            t1 = MathF.Min(t1, tb);
            if (t0 > t1)
                return false;
        }
        return true;
    }

    // ---- Placing a node (the client's preview; the server re-checks the result) --------------------------------

    /// <summary>
    /// Where the next node goes for the surface point <paramref name="surface"/> with normal <paramref name="normal"/>
    /// (both rest frame): off the surface by the link's radius, on the construct's grid across the surface, onto the
    /// straight line on from the last segment when close to it, lined up with a neighbouring link's node, then turned to
    /// the type's angle rule (a pipe's 15 degree steps, a chute's 45, a shaft's 45 degree limit). Quantised to 1 cm.
    /// </summary>
    public static Vector3 Snap(Construct c, RouteType type, Vector3 prev, Vector3 prevDir, Vector3 surface, Vector3 normal)
    {
        var radius = Radius(type);
        var n = normal.LengthSquared() > 1e-6f ? Vector3.Normalize(normal) : Vector3.UnitY;
        var p = surface + n * radius;
        // The grid, on the two axes along the surface (the normal's axis keeps the offset).
        var axis = MathF.Abs(n.X) > MathF.Abs(n.Y) ? MathF.Abs(n.X) > MathF.Abs(n.Z) ? 0 : 2 : MathF.Abs(n.Y) > MathF.Abs(n.Z) ? 1 : 2;
        for (var a = 0; a < 3; a++)
            if (a != axis)
                p[a] = MathF.Round(p[a] / Grid) * Grid;
        // Line up with a neighbouring link's node (parallel runs), within 4 cm on an axis along the surface.
        for (var k = 0; k < c.RouteNodeCount; k++)
            for (var a = 0; a < 3; a++)
                if (a != axis && MathF.Abs(c.RouteNodes[k].Pos[a] - p[a]) < 0.04f && MathF.Abs(c.RouteNodes[k].Pos[axis] - p[axis]) < 0.3f)
                    p[a] = c.RouteNodes[k].Pos[a];
        return AngleSnap(type, prev, prevDir, p);
    }

    /// <summary>
    /// The angle part of <see cref="Snap"/> (shared with the world links' <see cref="WorldSnap"/>): a point
    /// <paramref name="p"/> on from <paramref name="prev"/> goes onto the straight line on when close to it, else turned to
    /// the type's angle rule (a pipe's 15 degree steps, a chute's 45, a shaft's 45 degree limit). Quantised to 1 cm.
    /// </summary>
    public static Vector3 AngleSnap(RouteType type, Vector3 prev, Vector3 prevDir, Vector3 p)
    {
        var d = p - prev;
        var len = d.Length();
        if (len < 1e-4f)
            return ConstructWorld.Quantise(p);
        var dir = d / len;
        // A straight continuation when nearly on the last segment's line.
        if (prevDir != Vector3.Zero && Vector3.Dot(dir, prevDir) > MathF.Cos(6f * MathF.PI / 180f))
            return ConstructWorld.Quantise(prev + prevDir * Vector3.Dot(d, prevDir));
        if (prevDir == Vector3.Zero || type is RouteType.Data or RouteType.Power)
            return ConstructWorld.Quantise(p);
        var bend = MathF.Acos(Math.Clamp(Vector3.Dot(prevDir, dir), -1f, 1f));
        if (type is RouteType.Chute or RouteType.Conveyor or RouteType.Belt && bend <= MathF.PI * 0.5f && GradeOnly(prevDir, dir) && GradeTurn(prevDir, dir) is { } graded)
        {
            // A change of grade alone (conveyor-inclines.md section 7): onto the grade the tool's mode asks for, in the way's own upright plane.
            var on = MathF.Max(MathF.Max(MinSegment + 0.02f, Vector3.Dot(d, graded)), 0.25f);
            return ConstructWorld.Quantise(prev + graded * on);
        }
        float want;
        if (type == RouteType.Shaft)
            want = MathF.Min(bend, ShaftMaxBendDeg * MathF.PI / 180f);
        else
        {
            var step = (type == RouteType.Pipe ? PipeStepDeg : ChuteStepDeg) * MathF.PI / 180f;
            want = MathF.Round(bend / step) * step;
        }
        if (MathF.Abs(want - bend) < 1e-4f)
            return ConstructWorld.Quantise(p);
        var turnAxis = Vector3.Cross(prevDir, dir);
        if (turnAxis.LengthSquared() < 1e-8f)
            return ConstructWorld.Quantise(p);
        var turned = Vector3.Transform(prevDir, Quaternion.CreateFromAxisAngle(Vector3.Normalize(turnAxis), want));
        // As far along the snapped direction as the surface point is (its projection), at least the shortest segment.
        var along = MathF.Max(MinSegment + 0.02f, Vector3.Dot(d, turned));
        // Long enough that the 1 cm grid keeps the bend within its slack.
        along = MathF.Max(along, 0.25f);
        return ConstructWorld.Quantise(prev + turned * along);
    }

    /// <summary>How the linking tool lays a chute's or conveyor's next segment up or down (conveyor-inclines.md section 7; cycled with Reload while routing).</summary>
    public enum GradeMode : byte
    {
        Free, // the grade aimed at, in 5 degree steps
        Level, // at the last node's height
        Gentle, // 20 degrees up or down, the way aimed
        Steep, // 40 degrees up or down
    }

    /// <summary>The linking tool's grade mode (the client's; a snap the server never makes).</summary>
    public static GradeMode Grade;

    public const float GradeStepDeg = 5f, GentleDeg = 20f, SteepDeg = 40f;

    public static string GradeName(GradeMode m) => m switch
    {
        GradeMode.Level => "level",
        GradeMode.Gentle => $"{GentleDeg:0} deg",
        GradeMode.Steep => $"{SteepDeg:0} deg",
        _ => "free",
    };

    /// <summary>The way on from <paramref name="prevDir"/> towards <paramref name="dir"/> at the grade <see cref="Grade"/> gives, or null when neither has a way in plan.</summary>
    private static Vector3? GradeTurn(Vector3 prevDir, Vector3 dir)
    {
        var h = new Vector3(prevDir.X, 0, prevDir.Z);
        if (h.LengthSquared() < 1e-3f)
            h = new Vector3(dir.X, 0, dir.Z);
        if (h.LengthSquared() < 1e-3f)
            return null; // (straight up into straight up: nothing to grade)
        h = Vector3.Normalize(h);
        var aimed = MathF.Atan2(dir.Y, MathF.Sqrt(dir.X * dir.X + dir.Z * dir.Z)) * 180f / MathF.PI;
        var deg = Grade switch
        {
            GradeMode.Level => 0f,
            GradeMode.Gentle => MathF.Abs(aimed) < GradeStepDeg * 0.5f ? 0f : MathF.CopySign(GentleDeg, aimed),
            GradeMode.Steep => MathF.Abs(aimed) < GradeStepDeg * 0.5f ? 0f : MathF.CopySign(SteepDeg, aimed),
            _ => MathF.Round(aimed / GradeStepDeg) * GradeStepDeg,
        };
        if (MathF.Abs(deg) >= 89.5f)
            return null; // (straight up or down: the plain steps make that corner)
        var r = deg * MathF.PI / 180f;
        return h * MathF.Cos(r) + Vector3.UnitY * MathF.Sin(r);
    }

    // ---- Edits (server) ------------------------------------------------------------------------------------------

    /// <summary>
    /// Adds a checked link (call <see cref="Check"/> first): a branch inserts its junction node into the parent's
    /// segment first. Returns the new link's index, or -1 when full.
    /// </summary>
    public static int Add(ConstructWorld? world, Construct c, RouteType type, int from, byte fromPort, int parent, int parentSeg, Vector3 junction,
        ReadOnlySpan<CRouteNode> nodes, int to, byte toPort)
    {
        if (c.RouteCount >= Construct.MaxRoutes || c.RouteNodeCount + nodes.Length + 1 > Construct.MaxRouteNodes)
            return -1;
        var parentNode = 255;
        if (parent != CRoute.NoParent)
        {
            parentNode = parentSeg;
            InsertNode(c, parent, parentSeg, new CRouteNode { Pos = ConstructWorld.Quantise(junction), Host = (ushort)HostOf(c, parent, parentSeg), Health = SegmentHealth(c, parent, parentSeg) });
        }
        c.ReserveRoutes(c.RouteCount + 1, c.RouteNodeCount + nodes.Length);
        var k = c.RouteCount++;
        c.Routes[k] = new CRoute
        {
            Type = type,
            From = parent != CRoute.NoParent ? (ushort)255 : (ushort)from,
            FromPort = parent != CRoute.NoParent ? (byte)255 : fromPort,
            To = (ushort)to,
            ToPort = toPort,
            Parent = (ushort)parent,
            ParentNode = (ushort)parentNode,
            Start = (ushort)c.RouteNodeCount,
            Count = (ushort)nodes.Length,
            EndHealth = Health(type),
            Source = parent != CRoute.NoParent ? c.Routes[parent].Source : (ushort)from,
            Fed = true,
            FirstCut = (ushort)(nodes.Length + 1),
            Share0 = 1f,
            Share = 1f,
        };
        for (var i = 0; i < nodes.Length; i++)
            c.RouteNodes[c.RouteNodeCount++] = new CRouteNode { Pos = ConstructWorld.Quantise(nodes[i].Pos), Host = nodes[i].Host, Health = Health(type) };
        if (type == RouteType.Belt)
            (c.Routes[k].ConvW, c.Routes[k].ConvH) = (BulkBelts.DefaultWidthCm, 0); // (a bulk belt's width: the wheel sets it, BulkBelts.cs)
        if (type == RouteType.Conveyor)
            ConveyorMax(c, k, out c.Routes[k].ConvW, out c.Routes[k].ConvH); // (it opens to the most both ends take and its turns leave room for: ConstructRoutesEnds.cs)
        Changed(world, c);
        return k;
    }

    private static void Changed(ConstructWorld? world, Construct c)
    {
        c.Dirty = true;
        c.Wake();
        world?.StructureDirty.Add(c.Id);
    }

    /// <summary>Inserts a node into link <paramref name="route"/> before segment <paramref name="seg"/>'s end (a junction, a moved re-route).</summary>
    private static void InsertNode(Construct c, int route, int seg, CRouteNode node)
    {
        c.ReserveRoutes(c.RouteCount, c.RouteNodeCount + 1);
        ref var r = ref c.Routes[route];
        var at = r.Start + seg;
        for (var i = c.RouteNodeCount; i > at; i--)
            c.RouteNodes[i] = c.RouteNodes[i - 1];
        c.RouteNodes[at] = node;
        c.RouteNodeCount++;
        r.Count++;
        for (var k = 0; k < c.RouteCount; k++)
        {
            if (k != route && c.Routes[k].Start >= at && c.Routes[k].Start > r.Start)
                c.Routes[k].Start++;
            if (c.Routes[k].Parent == route && c.Routes[k].ParentNode >= seg)
                c.Routes[k].ParentNode++;
        }
    }

    /// <summary>Removes link <paramref name="route"/> and every branch off it. Returns how many links went.</summary>
    public static int Remove(ConstructWorld? world, Construct c, int route)
    {
        if (route < 0 || route >= c.RouteCount)
            return 0;
        Span<bool> gone = stackalloc bool[Construct.MaxRoutes];
        gone.Clear();
        gone[route] = true;
        for (var k = route + 1; k < c.RouteCount; k++)
            if (c.Routes[k].Parent != CRoute.NoParent && c.Routes[k].Parent < c.RouteCount && gone[c.Routes[k].Parent])
                gone[k] = true;
        var n = Compact(c, gone);
        if (n > 0)
            Changed(world, c);
        return n;
    }

    /// <summary>Removes every link marked in <paramref name="marked"/> (by link index) and the branches off them in one pass (the remover tool). Returns how many links went.</summary>
    public static int RemoveMany(ConstructWorld? world, Construct c, ReadOnlySpan<bool> marked)
    {
        Span<bool> gone = stackalloc bool[Construct.MaxRoutes];
        gone.Clear();
        var any = false;
        for (var k = 0; k < c.RouteCount; k++)
            if (k < marked.Length && marked[k] || c.Routes[k].Parent != CRoute.NoParent && c.Routes[k].Parent < k && gone[c.Routes[k].Parent])
                any = gone[k] = true;
        if (!any)
            return 0;
        var n = Compact(c, gone);
        Changed(world, c);
        return n;
    }

    /// <summary>Removes every link into or out of part <paramref name="part"/> (of a type, or all: <paramref name="type"/> null). Returns how many went.</summary>
    public static int RemoveAt(ConstructWorld? world, Construct c, int part, RouteType? type = null)
    {
        Span<bool> gone = stackalloc bool[Construct.MaxRoutes];
        gone.Clear();
        var any = false;
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref var r = ref c.Routes[k];
            if (type is { } t && r.Type != t)
                continue;
            if (r.From == part || r.To == part || r.Parent != CRoute.NoParent && r.Parent < k && gone[r.Parent])
                any = gone[k] = true;
        }
        if (!any)
            return 0;
        var n = Compact(c, gone);
        Changed(world, c);
        return n;
    }

    /// <summary>Drops the links marked <paramref name="gone"/> (and their nodes), keeping the rest in order with their parents renumbered.</summary>
    private static int Compact(Construct c, Span<bool> gone)
    {
        Span<int> map = stackalloc int[Construct.MaxRoutes];
        var rn = 0;
        var nn = 0;
        var removed = 0;
        for (var k = 0; k < c.RouteCount; k++)
        {
            if (gone[k] || c.Routes[k].Parent != CRoute.NoParent && (c.Routes[k].Parent >= k || map[c.Routes[k].Parent] < 0))
            {
                map[k] = -1;
                removed++;
                if (c.Routes[k].Type == RouteType.Belt && c.Routes[k].RunCount > 0)
                    BulkBelts.LogLost(c, k, "it was taken up"); // (nothing fails silently: its load goes with it)
                continue;
            }
            var r = c.Routes[k];
            for (var i = 0; i < r.Count; i++)
                c.RouteNodes[nn + i] = c.RouteNodes[r.Start + i];
            r.Start = (ushort)nn;
            nn += r.Count;
            if (r.Parent != CRoute.NoParent)
                r.Parent = (ushort)map[r.Parent];
            map[k] = rn;
            c.Routes[rn++] = r;
        }
        if (c.ConveyedCount > 0)
            ConstructConveyor.Remap(c, map, c.RouteCount);
        c.RouteCount = rn;
        c.RouteNodeCount = nn;
        return removed;
    }

    /// <summary>
    /// After parts were renumbered (<paramref name="map"/>: old index to new, -1 gone): links whose ends went are dropped
    /// (with their branches); a node whose part went stays where it was on the link's start part, its segment cut (the
    /// surface under it is gone). <paramref name="src"/> may be <paramref name="dst"/> (a compaction) or not (a piece split off).
    /// </summary>
    public static void Remap(Construct src, ReadOnlySpan<int> map, Construct dst)
    {
        Span<int> routeMap = stackalloc int[Construct.MaxRoutes];
        var same = src == dst;
        var rn = same ? 0 : dst.RouteCount;
        var nn = same ? 0 : dst.RouteNodeCount;
        var first = rn;
        if (!same)
            dst.ReserveRoutes(rn + src.RouteCount, nn + src.RouteNodeCount); // (a piece split off starts with no room)
        for (var k = 0; k < src.RouteCount; k++)
        {
            var r = src.Routes[k];
            routeMap[k] = -1;
            var from = r.Parent != CRoute.NoParent ? 0 : r.From < map.Length ? map[r.From] : -1;
            var to = r.To < map.Length ? map[r.To] : -1;
            var parent = r.Parent == CRoute.NoParent ? -2 : r.Parent < k ? routeMap[r.Parent] : -1;
            if (from < 0 || to < 0 || parent == -1 || rn >= Construct.MaxRoutes || nn + r.Count > Construct.MaxRouteNodes)
                continue;
            if (!same)
                dst.ReserveRoutes(rn + 1, nn + r.Count); // (a piece split off starts with no room for them)
            var start = r.Start;
            r.Start = (ushort)nn;
            var anchor = r.Parent != CRoute.NoParent ? to : from;
            for (var i = 0; i < r.Count; i++)
            {
                var node = src.RouteNodes[start + i];
                var host = node.Host < map.Length ? map[node.Host] : -1;
                if (host < 0)
                {
                    host = anchor;
                    node.Health = 0; // (the part it sat on is gone: that segment is cut)
                }
                node.Host = (ushort)host;
                dst.RouteNodes[nn++] = node;
            }
            if (r.Parent == CRoute.NoParent)
                r.From = (ushort)from;
            else
                r.Parent = (ushort)parent;
            r.To = (ushort)to;
            routeMap[k] = rn;
            dst.Routes[rn++] = r;
        }
        if (src.ConveyedCount > 0)
        {
            if (same)
                ConstructConveyor.Remap(src, routeMap, src.RouteCount);
            else
                ConstructConveyor.MoveTo(src, routeMap[..src.RouteCount], dst); // (src link k is dst link routeMap[k]: its riders go with it)
        }
        dst.RouteCount = rn;
        dst.RouteNodeCount = nn;
        _ = first;
    }

    /// <summary>Copies <paramref name="b"/>'s links into <paramref name="a"/> (a join: b's parts now start at <paramref name="off"/>, its frame moved by <paramref name="offset"/> and turned by <paramref name="turn"/>).</summary>
    public static void Merge(Construct a, Construct b, int off, Vector3 offset, byte turn)
    {
        var baseRoute = a.RouteCount;
        for (var k = 0; k < b.RouteCount && a.RouteCount < Construct.MaxRoutes; k++)
        {
            var r = b.Routes[k];
            if (a.RouteNodeCount + r.Count > Construct.MaxRouteNodes)
                break;
            a.ReserveRoutes(a.RouteCount + 1, a.RouteNodeCount + r.Count);
            var start = r.Start;
            r.Start = (ushort)a.RouteNodeCount;
            for (var i = 0; i < r.Count; i++)
            {
                var node = b.RouteNodes[start + i];
                if (node.Host >= b.PartCount || b.FrameOf(b.Parts[node.Host].Seg) == 0) // (a node on a freeform weld's part stays in that weld's frame)
                    node.Pos = ConstructWorld.Quantise(offset + Rot24.Apply(turn, node.Pos));
                node.Host = (ushort)(node.Host + off);
                a.RouteNodes[a.RouteNodeCount++] = node;
            }
            if (r.Parent != CRoute.NoParent)
                r.Parent = (ushort)(r.Parent + baseRoute);
            else
                r.From = (ushort)(r.From + off);
            r.To = (ushort)(r.To + off);
            a.Routes[a.RouteCount++] = r;
        }
        if (b.ConveyedCount > 0)
            ConstructConveyor.Merge(a, b, baseRoute);
    }

    /// <summary>Moves node <paramref name="node"/> of link <paramref name="route"/> (the edit mode's "move node"): the whole link is re-checked with it moved (<see cref="CheckMove"/>). Null, or why not.</summary>
    public static string? MoveNode(ConstructWorld? world, Construct c, int route, int node, Vector3 pos, ushort host)
    {
        if (CheckMove(c, route, node, pos, host) is { } why)
            return why;
        ref var r = ref c.Routes[route];
        c.RouteNodes[r.Start + node].Pos = ConstructWorld.Quantise(pos);
        c.RouteNodes[r.Start + node].Host = host;
        Changed(world, c);
        return null;
    }

    /// <summary>Can node <paramref name="node"/> of link <paramref name="route"/> move to <paramref name="pos"/> on part <paramref name="host"/>? Null, or why not (the server's rule and the client's preview).</summary>
    public static string? CheckMove(Construct c, int route, int node, Vector3 pos, ushort host)
    {
        if (route < 0 || route >= c.RouteCount || node < 0 || node >= c.Routes[route].Count)
            return "no such node";
        if (host >= c.PartCount)
            return "a node must sit on this construct";
        ref var r = ref c.Routes[route];
        if (Tidies(r.Type) && host != r.To && host != r.Source && !IsFixing(c.DefOf(host)))
            return FixingWhy(c, r.Type, host);
        for (var k = 0; k < c.RouteCount; k++)
            if (c.Routes[k].Parent == route && c.Routes[k].ParentNode == node)
                return "a branch starts at that node: move the branch first";
        Span<CRouteNode> nodes = r.Count <= OnStack ? stackalloc CRouteNode[OnStack] : new CRouteNode[r.Count];
        for (var i = 0; i < r.Count; i++)
            nodes[i] = c.RouteNodes[r.Start + i];
        nodes[node] = new CRouteNode { Pos = ConstructWorld.Quantise(pos), Host = host, Health = nodes[node].Health };
        string? why;
        if (r.Parent != CRoute.NoParent)
            why = CheckBranchMove(c, r, nodes[..r.Count]);
        else
        {
            // Check it as a new link without itself (its own "already linked" and caps).
            var saved = r;
            r.Type = RouteType.COUNT; // (not matched by the duplicate check while checked)
            why = Check(null, c, saved.Type, saved.From, saved.FromPort, CRoute.NoParent, 0, Vector3.Zero, nodes[..saved.Count], saved.To, saved.ToPort);
            // (a pre-built's conduit laid through a wall fails the full rule as it stands, ConstructConduit: a move that doesn't add a new
            // fault, its ends and spans still good, is let through)
            if (why != null && !why.StartsWith("at most", StringComparison.Ordinal)
                && Check(null, c, saved.Type, saved.From, saved.FromPort, CRoute.NoParent, 0, Vector3.Zero, c.RouteNodes.AsSpan(saved.Start, saved.Count), saved.To, saved.ToPort) == why
                && Check(null, c, saved.Type, saved.From, saved.FromPort, CRoute.NoParent, 0, Vector3.Zero, nodes[..saved.Count], saved.To, saved.ToPort, straight: true) == null)
                why = null;
            r = saved;
        }
        return why != null && !why.StartsWith("at most", StringComparison.Ordinal) ? why : null;
    }

    /// <summary>A branch with its nodes moved: the path rule from its junction (the parent's node) to its input.</summary>
    private static string? CheckBranchMove(Construct c, in CRoute r, ReadOnlySpan<CRouteNode> nodes)
    {
        if (r.Parent >= c.RouteCount || r.ParentNode >= c.Routes[r.Parent].Count || r.To >= c.PartCount)
            return "that link is gone";
        var count = nodes.Length + 2;
        Span<Vector3> pts = count <= OnStack ? stackalloc Vector3[OnStack] : new Vector3[count];
        Span<int> hosts = count <= OnStack ? stackalloc int[OnStack] : new int[count];
        var n = 0;
        ref var pn = ref c.Node(r.Parent, r.ParentNode);
        pts[n] = pn.Pos;
        hosts[n++] = pn.Host;
        for (var i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Host >= c.PartCount)
                return "a node must sit on this construct";
            pts[n] = nodes[i].Pos;
            hosts[n++] = nodes[i].Host;
        }
        pts[n] = PortPoint(c, r.To, r.ToPort, r.Type);
        hosts[n++] = r.To;
        return PathRule(c, r.Type, pts[..n], hosts[..n], true, 255, true, r.ToPort);
    }

    // ---- Damage and repair ---------------------------------------------------------------------------------------

    /// <summary>
    /// Damage to segment <paramref name="seg"/> of link <paramref name="route"/>. At zero it is cut: what it carried stops
    /// beyond it (a fuel pipe leaks, a power cable sparks; a blast lights the leak). Returns true if it was cut.
    /// </summary>
    public static bool Damage(ConstructWorld world, Construct c, int route, int seg, float damage, bool blast = false)
    {
        if (route < 0 || route >= c.RouteCount || seg < 0 || seg > c.Routes[route].Count || damage <= 0)
            return false;
        ref var r = ref c.Routes[route];
        ref var hp = ref seg < r.Count ? ref c.RouteNodes[r.Start + seg].Health : ref r.EndHealth;
        if (hp <= 0)
            return false;
        if (c.TrayCount > 0)
            damage *= 1 - ConstructTrays.Shield * ConstructTrays.Cover(c, RestPoint(c, route, seg - 1), RestPoint(c, route, seg));
        hp -= damage;
        c.Wake();
        if (hp > 0)
            return false;
        hp = 0;
        world.Disable(c);
        Changed(world, c);
        world.Events.Add($"construct {c.Id}: a {Name(r.Type)} segment was cut");
        if (r.Type == RouteType.Feed)
            world.StartFeedBurn(c, route, seg); // (a loaded feed: it runs both ways, ConstructAmmo.cs)
        if (blast && r.Type == RouteType.Pipe && r.Source < c.PartCount && c.Parts[r.Source].D.Role == PartRole.FuelTank && c.Fuel > 0)
            world.Ignite(c, r.Source); // (a blast through a fuel line lights what leaks)
        return true;
    }

    /// <summary>Puts every segment of link <paramref name="route"/> back to full health (the wrench or the welder). Returns true if anything was mended.</summary>
    public static bool Repair(ConstructWorld? world, Construct c, int route)
    {
        if (route < 0 || route >= c.RouteCount)
            return false;
        ref var r = ref c.Routes[route];
        var full = Health(r.Type);
        var mended = r.EndHealth < full;
        r.EndHealth = full;
        for (var i = 0; i < r.Count; i++)
        {
            mended |= c.RouteNodes[r.Start + i].Health < full;
            c.RouteNodes[r.Start + i].Health = full;
        }
        if (mended)
        {
            r.Timer = 0;
            Changed(world, c);
        }
        return mended;
    }

    /// <summary>The nearest link segment along a ray (world), within <paramref name="best"/>; true when one is nearer.</summary>
    private const int RayStride = 16;

    public static bool Ray(Construct c, Vector3 origin, Vector3 dir, ref float best, out int route, out int seg, out Vector3 point, bool look = false, float reach = -1f)
    {
        var buriedToo = look && LookBuried; // (the linking tool out: a link in a wall just behind the surface; a bullet, or anyone else's look, passes it)
        if (reach < 0f)
            reach = best; // (the ray's own length: a buried link is looked for behind the wall the ray already met, as far as it reaches)
        route = seg = -1;
        point = default;
        var found = false;
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref var r = ref c.Routes[k];
            var radius = Radius(r.Type) + 0.01f;
            var hidden = DesignParts.HiddenChute(c, r) || DesignParts.HiddenFeed(c, r); // (a design's terminal chutes and socket feeds run in its walls: DesignParts.Storage.cs, Turrets.cs)
            var a = WorldPoint(c, k, -1);
            for (var i = 0; i <= r.Count; i++)
            {
                if (r.RayRun > 0 && i % RayStride == 0 && r.Count - i >= RayStride)
                {
                    // (a long link, on every ray: a run of segments too far from the ray to touch it goes on one test;
                    // a span across a joint may have stretched since the run was measured, by up to a span)
                    Geometry.ClosestSegmentSegment(origin, origin + dir * best, a, a, out var nearRay, out _);
                    var clear = r.RayRun * 1.25f + MaxSegment + radius;
                    if (Vector3.DistanceSquared(nearRay, a) > clear * clear)
                    {
                        i += RayStride - 1;
                        a = WorldPoint(c, k, i);
                        continue;
                    }
                }
                var b = WorldPoint(c, k, i);
                var buried = hidden || SegmentBuried(c, k, i);
                if (buried && !buriedToo)
                {
                    a = b;
                    continue;
                }
                var limit = buried ? MathF.Min(reach, best + BuriedLookDepth) : best;
                var d2 = Geometry.ClosestSegmentSegment(origin, origin + dir * limit, a, b, out var onRay, out var onSeg);
                if (d2 <= radius * radius)
                {
                    var t = Vector3.Dot(onRay - origin, dir);
                    if (t >= 0 && t < limit)
                    {
                        best = t;
                        route = k;
                        seg = i;
                        point = onSeg;
                        found = true;
                    }
                }
                a = b;
            }
        }
        return found;
    }

    /// <summary>A blast's damage to every link segment within <paramref name="radius"/> (falling off with distance).</summary>
    public static void Blast(ConstructWorld world, Construct c, Vector3 centre, float radius, float maxDamage)
    {
        for (var k = 0; k < c.RouteCount; k++)
        {
            var a = WorldPoint(c, k, -1);
            for (var i = 0; i <= c.Routes[k].Count && k < c.RouteCount; i++)
            {
                var b = WorldPoint(c, k, i);
                Geometry.ClosestSegmentSegment(a, b, centre, centre, out var on, out _);
                var dist = Vector3.Distance(on, centre);
                if (dist < radius)
                {
                    var f = 1f - dist / radius;
                    Damage(world, c, k, i, maxDamage * f * f, blast: true);
                }
                a = b;
            }
        }
    }

    // ---- Each tick (server) --------------------------------------------------------------------------------------

    /// <summary>
    /// One tick of what the links do beyond being graph edges: a cut fuel pipe leaks, a cut power cable sparks, and
    /// chutes move items. Nothing allocates; a construct with no links costs nothing.
    /// </summary>
    public static void Step(ConstructWorld world, Construct c, float dt)
    {
        c.Sparking = false;
        if (c.RouteCount == 0)
            return;
        if (c.Dirty)
            c.Rebuild();
        if (c.FlexSectionCount > 0)
            StepFlex(world, c);
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref var r = ref c.Routes[k];
            switch (r.Type)
            {
                case RouteType.Power:
                    if (r.Fed && r.FirstCut <= r.Count && c.Charge > 0)
                        c.Sparking = true;
                    break;
                case RouteType.Pipe:
                    StepPipe(world, c, k, dt);
                    break;
                case RouteType.Chute:
                    if (r.FedEnd)
                        StepChute(world, c, k, dt);
                    break;
            }
        }
    }

    private static void StepPipe(ConstructWorld world, Construct c, int k, float dt)
    {
        if (c.FluidTankCount > 0 && ConstructFluid.StepPipe(c, k, dt))
            return; // (a Fluid Tank at either end)
        ref var r = ref c.Routes[k];
        if (!r.Fed || r.Source >= c.PartCount || c.Parts[r.Source].D.Role != PartRole.FuelTank || !c.Parts[r.Source].Working || c.Fuel <= 0)
            return;
        if (r.FirstCut <= r.Count)
        {
            c.Fuel = MathF.Max(0, c.Fuel - LeakLitres * dt); // (cut: it pours out)
            return;
        }
    }

    private static void StepChute(ConstructWorld world, Construct c, int k, float dt)
    {
        ref var r = ref c.Routes[k];
        r.Timer += dt;
        // A junction shares evenly: each branch waits its share's worth longer (two ways: every other second each).
        var period = ChuteSeconds / MathF.Max(0.05f, r.Share);
        if (r.Timer < period)
            return;
        if (c.FlexSectionCount > 0 && FlexStopped(c, k) >= 0)
        {
            r.Timer = period; // (held at a flexible section's limit: it carries on as soon as it comes back)
            return;
        }
        r.Timer -= period;
        if (ConstructTerminals.ReadOnly(c, r.Source, r.SourcePort))
            return; // (a terminal's Network port reads through a chute: only Chute out carries anything)
        if (r.Source < c.PartCount && c.Parts[r.Source].D.BeltPiece == BeltPiece.Sorter && world.StoreOf(c, r.Source) is { } sorted && BulkBelts.SorterBlocks(c, r.Source, r.SourcePort, sorted.Material))
            return; // (a Belt Sorter's Match out gives only its setting's material, Rest out the rest: BulkBelts.cs)
        ChuteMove(world, c, r.Source, c, r.To);
    }

    /// <summary>
    /// One move of a chute from storage part <paramref name="from"/> of <paramref name="cf"/> into <paramref name="to"/>
    /// of <paramref name="ct"/> (the same construct, or another through a world link): a load of bulk between bins, else
    /// the first stored item that fits a slot. A production machine takes from its output and gives to its input, which
    /// refuses what it can't refine (<see cref="ConstructWorld.Feed"/>: it stays in the source). True when something moved.
    /// </summary>
    public static bool ChuteMove(ConstructWorld world, Construct cf, int from, Construct ct, int to)
    {
        if (from < 0 || from >= cf.PartCount || to < 0 || to >= ct.PartCount || world.StoreOf(cf, from) is not { } src || world.StoreOf(ct, to) is not { } into)
            return false;
        var fd = cf.DefOf(from);
        var td = ct.DefOf(to);
        if (td.IsTerminal || td.IsPanelFormer)
            return false; // (a chute into a terminal is how it reads the network: nothing goes in; a Panel Former's or a Laser Cutter's bin is its offcut, out only)
        if (td.IsCraftTerminal)
            return ConstructCrafting.ChuteInto(world, cf, from, ct, to); // (only what its orders claimed in the source: ConstructCrafting.cs)
        if (td.IsAssembler)
            return IntoAssembler(world, cf, from, src, fd, ct, to);
        if (td.IsPress)
            return ConstructPress.Chute(world, cf, from, src, fd, ct, to, into);
        if ((fd.IsBin || fd.IsTerminal) && td.IsBin && src.Amount > 0)
        {
            var load = Math.Min(Math.Max(ConstructRefining.ChuteLoadOf(world, cf, from), ConstructRefining.ChuteLoadOf(world, ct, to)), src.Amount); // (a squares Core's grows with its rate)
            if (td.IsExtruder)
                load = Math.Min(load, ConstructExtruder.ChuteRoom(world, ct, to, into, src.Material)); // (on orders: only its order's material, a little at a time)
            if (load <= 0)
                return false;
            var put = td.IsRefiner ? world.Feed(ct, to, load, src.Material) : world.Deposit(ct, to, load, src.Material);
            if (put > 0)
                world.Withdraw(cf, from, put);
            return put > 0;
        }
        if (fd.IsBin && td.IsBin && src.KindN == 0)
            return false;
        for (var s = 0; s < src.SlotCount; s++)
        {
            if (src.Def[s] == ConstructParts.None || ConstructParts.Get(src.Def[s]) is not { } item)
                continue;
            if (td.IsVolumeStore)
            {
                if (ConstructStoreVolume.Check(ct, to, into, item) == SlotCheck.Ok && world.TakeOut(cf, from, s) is { } gone)
                    return world.PutPart(ct, to, gone) == null;
                continue;
            }
            for (var t = 0; t < into.SlotCount; t++)
                if (ConstructStorage.Check(td, into, t, item, out _) == SlotCheck.Ok)
                {
                    if (world.TakeOut(cf, from, s) is { } moved)
                    {
                        world.SetIn(ct, to, t, moved);
                        return true;
                    }
                    return false;
                }
        }
        // A Storage Volume's parts, the last kind put in first (the same order F takes them). An Assembler's kinds are its input: only its tray comes out.
        for (var k = fd.IsAssembler ? -1 : src.KindN - 1; k >= 0; k--)
        {
            if (ConstructParts.Get(src.KindDef![k]) is not { } item)
                continue;
            var slot = -1;
            if (td.IsVolumeStore)
            {
                if (ConstructStoreVolume.Check(ct, to, into, item) != SlotCheck.Ok)
                    continue;
            }
            else
            {
                for (var t = 0; t < into.SlotCount && slot < 0; t++)
                    if (ConstructStorage.Check(td, into, t, item, out _) == SlotCheck.Ok)
                        slot = t;
                if (slot < 0)
                    continue;
            }
            if (world.TakePart(cf, from, item.Id) is not { } moved)
                return false;
            return world.SetIn(ct, to, slot, moved) == null;
        }
        return false;
    }

    /// <summary>
    /// A chute into an Assembler: a load of bulk its recipe uses, or one stored part it wants (a shelf's or volume's mixed
    /// stock gives only what is asked for). What it can't use stays in the source, and the look line says so.
    /// </summary>
    private static bool IntoAssembler(ConstructWorld world, Construct cf, int from, CStore src, ConstructPartDef fd, Construct ct, int to)
    {
        if ((fd.IsBin || fd.IsTerminal) && src.Amount > 0)
        {
            var put = world.FeedAssembler(ct, to, Math.Min(Math.Max(ConstructRefining.ChuteLoadOf(world, cf, from), ct.DefOf(to).ChuteLoad), src.Amount), src.Material);
            if (put > 0)
                world.Withdraw(cf, from, put);
            return put > 0;
        }
        var refused = ConstructParts.None;
        for (var s = 0; s < src.SlotCount; s++)
        {
            if (src.Def[s] == ConstructParts.None)
                continue;
            if (!world.WantsPart(ct, to, src.Def[s]))
            {
                refused = src.Def[s];
                continue;
            }
            return world.TakeOut(cf, from, s) is { } moved && world.FeedPart(ct, to, moved);
        }
        if (!fd.IsAssembler)
            for (var k = src.KindN - 1; k >= 0; k--)
            {
                var kind = src.KindDef![k];
                if (!world.WantsPart(ct, to, kind))
                {
                    refused = kind;
                    continue;
                }
                return world.TakePart(cf, from, kind) is { } moved && world.FeedPart(ct, to, moved);
            }
        if (refused != ConstructParts.None && world.StoreOf(ct, to) is { } into)
            world.NoteRefusedPart(into, refused);
        return false;
    }

    // ---- The wire format (protocol 90): compact, nodes on the 1 cm grid --------------------------------------------

    /// <summary>Writes a construct's links: per link 12 bytes plus a health byte per segment, per node 8 bytes.</summary>
    public static void Write(PacketWriter w, Construct c)
    {
        w.U16((ushort)c.RouteCount); // (protocol 487: a u16, as is each link's parent)
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref var r = ref c.Routes[k];
            w.U8((byte)r.Type).U16(r.From).U8(r.FromPort).U16(r.To).U8(r.ToPort).U16(r.Parent).U16(r.ParentNode).U16(r.Count);
            for (var i = 0; i < r.Count; i++)
            {
                ref var n = ref c.RouteNodes[r.Start + i];
                w.U16(n.Host).CmVec(n.Pos).U8(HealthByte(n.Health, r.Type));
            }
            w.U8(HealthByte(r.EndHealth, r.Type));
            if (r.Type == RouteType.Conveyor)
                w.U16(r.ConvW).U16(r.ConvH); // (protocol 244)
            else if (r.Type == RouteType.Belt)
                w.U16(r.ConvW); // (a bulk belt's width, protocol 539)
        }
    }

    private static byte HealthByte(float hp, RouteType t) => hp <= 0 ? (byte)0 : (byte)Math.Clamp((int)MathF.Ceiling(hp / Health(t) * 255), 1, 255);

    /// <summary>Reads <see cref="Write"/>'s bytes (after the parts: every index is checked against them).</summary>
    public static void Read(ref PacketReader r, Construct c, int parts)
    {
        int count = r.U16();
        if (count > Construct.MaxRoutes)
            throw new MalformedPacketException($"a construct of {count} links");
        c.RouteCount = 0;
        c.RouteNodeCount = 0;
        c.ReserveRoutes(count, 0);
        for (var k = 0; k < count; k++)
        {
            var ts = r.U8(); // (protocol 98: the high nibble was a pipe style; old bytes are masked off)
            var rt = new CRoute
            {
                Type = (RouteType)(ts & 15),
                From = r.U16(),
                FromPort = r.U8(),
                To = r.U16(),
                ToPort = r.U8(),
                Parent = r.U16(),
                ParentNode = r.U16(),
                Count = r.U16(),
            };
            if (rt.Type >= RouteType.COUNT)
                throw new MalformedPacketException($"link {k}: type {ts}");
            if (rt.To >= parts || (rt.Parent == CRoute.NoParent ? rt.From >= parts : rt.Parent >= k || rt.ParentNode >= c.Routes[rt.Parent].Count) || rt.Count > Construct.MaxNodesPerRoute
                || c.RouteNodeCount + rt.Count > Construct.MaxRouteNodes)
                throw new MalformedPacketException($"link {k} doesn't fit its construct");
            rt.Start = (ushort)c.RouteNodeCount;
            c.ReserveRoutes(count, c.RouteNodeCount + rt.Count);
            var full = Health(rt.Type);
            for (var i = 0; i < rt.Count; i++)
            {
                var host = r.U16();
                var pos = r.CmVec();
                var hp = r.U8();
                if (host >= parts)
                    throw new MalformedPacketException($"link {k}: a node on a part that isn't there");
                c.RouteNodes[c.RouteNodeCount++] = new CRouteNode { Pos = pos, Host = host, Health = hp / 255f * full };
            }
            rt.EndHealth = r.U8() / 255f * full;
            if (rt.Type == RouteType.Conveyor)
            {
                rt.ConvW = r.U16();
                rt.ConvH = r.U16();
            }
            else if (rt.Type == RouteType.Belt)
                rt.ConvW = (ushort)Math.Clamp((int)r.U16(), BulkBelts.MinWidthCm, BulkBelts.MaxWidthCm);
            c.Routes[c.RouteCount++] = rt;
        }
    }
}
