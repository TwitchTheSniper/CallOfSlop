using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// One design body's service cables at run time (phase B2, docs/sandbox/SERVICE-NETWORK.md "Cut and splice"; design: four-concepts/neon/07
/// section 7.4): a byte of cut bits for each edge of its network (<see cref="ShipNetwork"/>, routed the same on every peer), and what an
/// uncut cable still reaches. The server owns the bits (a hit on a run cuts its cables: <see cref="Hit"/>; a splice by hand mends them);
/// a joined client mirrors them (<see cref="CBodyKind.Network"/>) and works the same reach for itself. What a part loses with its feed is
/// <see cref="CPart.NetCut"/>: a room's lamps and switches go dark (DesignLightSwitches), its buttons and machines stop
/// (ConstructPower.On), a drive stops pushing (ConstructThrust), a gun stops firing (ConstructWeapons). Doors hold what they are doing.
/// Worked out only on a change (a cut, a splice, a rebuild): nothing per tick, nothing allocated then.
/// </summary>
public sealed partial class ShipNetworkState
{
    public const byte CutPower = 1, CutData = 2, CutTube = 4, CutRail = 8;
    /// <summary>A hit that cuts: at least this much damage (HP) within <see cref="HitReach"/> metres of a run's line.</summary>
    public const float HitDamage = 25f, HitReach = 0.4f;
    /// <summary>How near a cut a player's eye must be to splice it through the run's service hatch, and how long a splice takes.</summary>
    public const float SpliceReach = 2.5f, SpliceSeconds = 6f;
    /// <summary>The part a splice takes in survival (from the pack, the network or the hands): a cable's worth.</summary>
    public const string SpliceKit = "Wiring Loom";
    public const int RefreshMs = 5000;

    public ShipNetwork N = null!;
    public ShipDesign D = null!;
    public readonly byte[] EdgeCut = new byte[ShipNetwork.MaxEdges];
    public readonly bool[] Powered = new bool[ShipNetwork.MaxNodes], Linked = new bool[ShipNetwork.MaxNodes];
    /// <summary>What every cable reaches with none cut (a load no cable was laid to is never cut off).</summary>
    public readonly bool[] BasePowered = new bool[ShipNetwork.MaxNodes], BaseLinked = new bool[ShipNetwork.MaxNodes];
    /// <summary>Per part: the network node it is fed through (a room's port, a piece's hatch), -1 none; and whether it needs data too.</summary>
    public short[] PartLoad = [];
    public bool[] PartData = [];
    public int Cuts; // edges with any cut bit
    public int LoadsOff; // ports and hatches cut off (power or data)
    public int Stamp; // goes up whenever a part's feed changes (the light bake's key: DesignLightSwitches.Key)
    public bool NetDirty; // server: the bits changed since last sent
    public long SentAt;
    public string? Alarm; // server: a notice for everyone aboard (the game hands it out once a second)

    // ---- Build -----------------------------------------------------------------------------------------------------------------

    /// <summary>With the caches: the body's network from its design (null: not a design, or no network), its cut bits kept across rebuilds.</summary>
    public static void Build(Construct c)
    {
        if (!c.HasDesign || c.RoomAir?.L is not { Network: { Edges.Count: > 0 } net } L)
        {
            c.NetState = null;
            return;
        }
        var S = c.NetState;
        if (S == null || S.N != net)
        {
            S = new ShipNetworkState { N = net, D = L.D };
            Reach(S, true);
            c.NetState = S;
        }
        NetShells.Build(S); // (its autonomous Service Shells, docked: NetShells.cs)
        if (c.NetCutLoad is { } saved)
        {
            Array.Clear(S.EdgeCut);
            saved.AsSpan(0, Math.Min(saved.Length, net.Edges.Count)).CopyTo(S.EdgeCut);
            c.NetCutLoad = null;
            S.NetDirty = true;
        }
        if (S.PartLoad.Length != c.PartCount)
        {
            S.PartLoad = new short[c.PartCount];
            S.PartData = new bool[c.PartCount];
        }
        var d = L.D;
        for (var i = 0; i < c.PartCount; i++)
        {
            S.PartLoad[i] = -1;
            S.PartData[i] = false;
            if (Element(c.Parts[i].D) is not { } el)
                continue;
            if (Index(el, "room") is var ri and >= 0 && ri < d.Rooms.Count)
                S.PartLoad[i] = PortOf(net, d.Rooms[ri].Id);
            else if (Index(el, "p") is var pi and >= 0 && pi < d.Pieces.Count)
            {
                var p = d.Pieces[pi];
                S.PartLoad[i] = HatchOf(net, p.Id);
                if (S.PartLoad[i] < 0 && p.Room != 0)
                    S.PartLoad[i] = PortOf(net, p.Room);
                if (S.PartLoad[i] < 0 && DesignSeats.RoomOf(d, p) is { } pr)
                    S.PartLoad[i] = PortOf(net, pr.Id);
                S.PartData[i] = NeedsData(p.Kind);
            }
            else if (c.Parts[i].D.ServiceAs != null && Index(el, "cab") is var ci and >= 0 && d.Cabinets.Find(k => k.Id == ci) is { } cab)
                S.PartLoad[i] = PortOf(net, cab.Room); // (a hull cabinet's serviced tier, its scrubber, is reached through its room's port; its other fills stay off the network's cables)
        }
        RailTotes.Build(c, S); // (its guns' ammo stores and the bins the rail totes fill them from: RailTotes.cs)
        ShipTubes.Build(c, S); // (its machines' spares and the stores the tubes fill them from: ShipTubes.cs)
        Recompute(c);
    }

    /// <summary>A server's save read: the cut bits, kept until the body's caches are built.</summary>
    public static void Load(Construct c, byte[] bytes)
    {
        c.NetCutLoad = bytes;
        if (c.NetState != null)
            Build(c);
    }

    /// <summary>The bytes a save keeps (a byte an edge), or null when nothing is cut.</summary>
    public static byte[]? SaveBytes(Construct c) =>
        c.NetState is { Cuts: > 0 } S ? S.EdgeCut.AsSpan(0, S.N.Edges.Count).ToArray() : c.NetCutLoad;

    private static bool NeedsData(string kind) => kind is "PDC socket" or "Torpedo sponson" or "Sensor mast" or "Smart terminal" || kind.StartsWith("Turret ring", StringComparison.Ordinal)
        || PieceWeapons.MountOf(kind) != null;

    private static short PortOf(ShipNetwork net, int roomId)
    {
        foreach (var n in net.Nodes)
            if (n.Kind == NetNodeKind.Port && n.RoomId == roomId)
                return n.Id;
        return -1;
    }

    private static short HatchOf(ShipNetwork net, int pieceId)
    {
        foreach (var n in net.Nodes)
            if (n.Kind == NetNodeKind.Hatch && n.PieceId == pieceId)
                return n.Id;
        return -1;
    }

    /// <summary>A design part's element id ("room3.lights", "p12.0"), or null.</summary>
    private static string? Element(ConstructPartDef d) => DesignParts.ElementIdOf(d); // (an element with holes cut in it is still its element: DesignParts.Cuts.cs)

    /// <summary>The number after <paramref name="head"/> at an element id's start ("room12.lights" with "room": 12), or -1.</summary>
    private static int Index(string el, string head)
    {
        if (!el.StartsWith(head, StringComparison.Ordinal) || el.Length <= head.Length || !char.IsAsciiDigit(el[head.Length]))
            return -1;
        var v = 0;
        for (var k = head.Length; k < el.Length && char.IsAsciiDigit(el[k]); k++)
            v = v * 10 + (el[k] - '0');
        return v;
    }

    // ---- Reach -----------------------------------------------------------------------------------------------------------------

    /// <summary>What an uncut cable reaches from the sources, power and data (or with none cut, the base): a breadth-first walk on the stack.</summary>
    private static void Reach(ShipNetworkState S, bool whole)
    {
        var net = S.N;
        for (var pass = 0; pass < 2; pass++)
        {
            var power = pass == 0;
            var reached = whole ? power ? S.BasePowered : S.BaseLinked : power ? S.Powered : S.Linked;
            Array.Clear(reached);
            Span<byte> queue = stackalloc byte[ShipNetwork.MaxNodes];
            int head = 0, tail = 0;
            foreach (var s in power ? net.PowerSources : net.DataSources)
                if (!reached[s])
                    (reached[s], queue[tail++]) = (true, s);
            var bit = power ? CutPower : CutData;
            while (head < tail)
            {
                var u = queue[head++];
                for (var k = 0; k < net.Edges.Count; k++)
                {
                    var e = net.Edges[k];
                    if (!(power ? e.Power : e.Data) || !whole && (S.EdgeCut[k] & bit) != 0)
                        continue;
                    var v = e.A == u ? e.B : e.B == u ? e.A : -1;
                    if (v >= 0 && !reached[v] && tail < queue.Length)
                        (reached[v], queue[tail++]) = (true, (byte)v);
                }
            }
        }
    }

    /// <summary>Is node <paramref name="n"/> fed (power, and data when <paramref name="data"/>), as its cables stand?</summary>
    public bool Fed(int n, bool data) =>
        (uint)n >= (uint)N.Nodes.Count || (Powered[n] || !BasePowered[n]) && (!data || Linked[n] || !BaseLinked[n]);

    /// <summary>The reach again and each part's <see cref="CPart.NetCut"/> from it (a cut, a splice, a rebuild). True when a load changed.</summary>
    public static bool Recompute(Construct c)
    {
        if (c.NetState is not { } S)
            return false;
        Reach(S, false);
        var cuts = 0;
        for (var k = 0; k < S.N.Edges.Count; k++)
            cuts += S.EdgeCut[k] != 0 ? 1 : 0;
        S.Cuts = cuts;
        var changed = false;
        // (parts went since the last rebuild: their indices moved under PartLoad, so the parts' feeds wait for the rebuild, which calls
        // Build and this again; the reach and the counts, by node, are good now. NetCut moves with its part as they are compacted.)
        var partsKnown = !c.Dirty && S.PartLoad.Length == c.PartCount;
        for (var i = 0; partsKnown && i < c.PartCount; i++)
        {
            var off = S.PartLoad[i] >= 0 && !S.Fed(S.PartLoad[i], S.PartData[i]);
            changed |= c.Parts[i].NetCut != off;
            c.Parts[i].NetCut = off;
        }
        var offs = 0;
        foreach (var n in S.N.Nodes)
            if (n.Kind is NetNodeKind.Port or NetNodeKind.Hatch && !S.Fed(n.Id, true))
                offs++;
        S.LoadsOff = offs;
        if (changed)
            S.Stamp++;
        if (changed)
            c.Wake(); // (a drive or a gun that stopped, a lamp gone dark: ConstructPhysics.EngineLive)
        return changed;
    }

    // ---- Cuts and splices (server) ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Server, from ConstructWorld.DamagePart: a hit of <paramref name="damage"/> at world point <paramref name="at"/> cuts the cables, tube and
    /// rail of every run that passes within <see cref="HitReach"/> of it (<paramref name="only"/>: of those bits). Allocates nothing unless something is cut.
    /// </summary>
    public static void Hit(Construct c, Vector3 at, float damage, byte only = 0xFF)
    {
        if (c.NetState is not { } S || damage < HitDamage)
            return;
        var p = c.ToLocal(at);
        var net = S.N;
        var any = -1;
        var cables = false; // (a power or data cable cut, not only a tube or a rail)
        for (var k = 0; k < net.Edges.Count; k++)
        {
            var e = net.Edges[k];
            var bits = (byte)(((e.Power ? CutPower : 0) | (e.Data ? CutData : 0) | (e.HasTube ? CutTube : 0) | (e.HasRail ? CutRail : 0)) & only); // (only: what this hit can cut; a stinger, the cables alone)
            if (bits == 0 || (S.EdgeCut[k] & bits) == bits)
                continue;
            var (a, b) = (net.Nodes[e.A], net.Nodes[e.B]);
            if (Dist(p, a, b) > HitReach + MathF.Max(e.Width, e.Height) * 0.5f)
                continue;
            cables |= (bits & ~S.EdgeCut[k] & (CutPower | CutData)) != 0;
            S.EdgeCut[k] |= bits;
            any = k;
        }
        if (any < 0)
            return;
        var frame = FrameOf(S, any);
        var lostBefore = S.LoadsOff;
        Recompute(c);
        S.NetDirty = true;
        S.Alarm = S.LoadsOff > lostBefore
            ? $"CABLE CUT: FR {frame:0}: {Lost(S)} without power or data. Splice it at a service hatch (F, {SpliceSeconds:0} s, a {SpliceKit})"
            : cables ? $"TRUNK CUT (BACKUP ACTIVE): FR {frame:0}. Splice it before the second side goes"
            : $"{What(S, any).ToUpperInvariant()} CUT: FR {frame:0}. Splice it at a service hatch";
    }

    /// <summary>Distance from <paramref name="p"/> to the run a..b (the ship's frame).</summary>
    private static float Dist(Vector3 p, NetNode a, NetNode b)
    {
        var pa = new Vector3((float)a.X, (float)a.Y, (float)a.Z);
        var ab = new Vector3((float)b.X, (float)b.Y, (float)b.Z) - pa;
        var l2 = ab.LengthSquared();
        var t = l2 < 1e-8f ? 0 : Math.Clamp(Vector3.Dot(p - pa, ab) / l2, 0, 1);
        return Vector3.Distance(p, pa + ab * t);
    }

    /// <summary>What is cut off, for the alarm: up to three rooms and pieces by name.</summary>
    private static string Lost(ShipNetworkState S)
    {
        var names = new List<string>();
        var more = 0;
        foreach (var n in S.N.Nodes)
        {
            if (n.Kind is not (NetNodeKind.Port or NetNodeKind.Hatch) || S.Fed(n.Id, true))
                continue;
            var name = n.Label;
            if (names.Count < 3 && !names.Contains(name))
                names.Add(name);
            else if (!names.Contains(name))
                more++;
        }
        return names.Count == 0 ? "nothing" : string.Join(", ", names) + (more > 0 ? $" and {more} more" : "");
    }

    /// <summary>The cut run nearest the eye within <see cref="SpliceReach"/> (ship frame), or -1.</summary>
    public static int CutNear(Construct c, Vector3 eye)
    {
        if (c.NetState is not { Cuts: > 0 } S)
            return -1;
        var p = c.ToLocal(eye);
        var best = -1;
        var bd = SpliceReach;
        for (var k = 0; k < S.N.Edges.Count; k++)
        {
            if (S.EdgeCut[k] == 0)
                continue;
            var e = S.N.Edges[k];
            var dd = Dist(p, S.N.Nodes[e.A], S.N.Nodes[e.B]);
            if (dd < bd)
                (bd, best) = (dd, k);
        }
        return best;
    }

    /// <summary>Server: run <paramref name="edge"/> spliced whole again (its cables, tube and rail). True when it was cut.</summary>
    public static bool Splice(Construct c, int edge)
    {
        if (c.NetState is not { } S || (uint)edge >= (uint)S.N.Edges.Count || S.EdgeCut[edge] == 0)
            return false;
        S.EdgeCut[edge] = 0;
        Recompute(c);
        S.NetDirty = true;
        return true;
    }

    /// <summary>The frame (along the ship) a run is at, for the player's text.</summary>
    public static float FrameOf(ShipNetworkState S, int edge)
    {
        var e = S.N.Edges[edge];
        var (a, b) = (S.N.Nodes[e.A], S.N.Nodes[e.B]);
        return (float)(S.D.Stacked ? (a.Y + b.Y) * 0.5 : (a.Z + b.Z) * 0.5);
    }

    /// <summary>What run <paramref name="edge"/> is and what it carries, for the player's text ("the port gallery's power and data cables").</summary>
    public static string What(ShipNetworkState S, int edge)
    {
        var e = S.N.Edges[edge];
        var cut = S.EdgeCut[edge];
        var parts = (cut & (CutPower | CutData)) switch
        {
            CutPower | CutData => "power and data cables",
            CutPower => "power cable",
            CutData => "data cable",
            _ => (cut & CutTube) != 0 ? "tube" : "rail",
        };
        return $"the {DesignNetwork.Name(e.Class)}'s {parts}";
    }

    // ---- The wire ----------------------------------------------------------------------------------------------------------------

    /// <summary>Server: a body's cut bits when they changed, or every few seconds while any is cut, so a joiner hears them (CBodyKind.Network:
    /// u16 body, u8 n, a byte each). False: nothing to send.</summary>
    public static bool Write(PacketWriter w, Construct c)
    {
        if (c.NetState is not { } S)
            return false;
        var ms = Environment.TickCount64;
        if (!S.NetDirty && (S.Cuts == 0 || ms - S.SentAt < RefreshMs))
            return false;
        (S.NetDirty, S.SentAt) = (false, ms);
        var n = S.N.Edges.Count;
        w.Begin(Msg.CBody).U8((byte)CBodyKind.Network).U16(c.Id).U8((byte)n);
        for (var k = 0; k < n; k++)
            w.U8(S.EdgeCut[k]);
        return true;
    }

    /// <summary>Client: a body's cut bits, and its reach again when they changed. A body whose network doesn't match is read past.</summary>
    public static void Read(ref PacketReader r, ConstructWorld world)
    {
        var id = r.U16();
        int n = r.U8();
        var c = world.Get(id);
        var S = c?.NetState;
        var changed = false;
        for (var k = 0; k < n; k++)
        {
            var b = r.U8();
            if (S != null && S.N.Edges.Count == n && S.EdgeCut[k] != b)
                (S.EdgeCut[k], changed) = (b, true);
        }
        if (S != null && S.N.Edges.Count != n)
            Console.WriteLine($"[net] dropped a bad service network for body {id}: {n} runs, this peer routed {S.N.Edges.Count}");
        if (changed)
            Recompute(c!);
    }
}

public sealed partial class Construct
{
    public ShipNetworkState? NetState; // a design's service cables and their cuts (ShipNetworkState.cs; with the caches)
    public byte[]? NetCutLoad; // server: its cut bits from a save, until its caches are built
}
