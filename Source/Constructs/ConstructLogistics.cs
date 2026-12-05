using System.Numerics;

namespace CallOfSlop;

/// <summary>What a riding piece is doing on a smart network (<see cref="CRider.Flags"/>; on the wire and in a save: a byte).</summary>
[Flags]
public enum LogiFlags : byte
{
    None = 0,
    Storage = 1, // it rides to a store as overflow or unordered stock (else, with a Dest, to an order)
    Overflow = 2, // it had an order's destination and lost it (it is not offered to an order again: no ping-pong)
    Stuck = 4, // it waits at a Router: no way to its destination and no storage with room
    Fetched = 8, // a terminal fetched it from a store for an order (it counts as that order's Sent, not its Asked)
    ReasonMask = 0xF0, // the last failure's reason (LogiReason), bits 4-7
}

/// <summary>Why a piece lost its destination or waits (bits 4-7 of <see cref="CRider.Flags"/>; each peer makes the text).</summary>
public enum LogiReason : byte { None, NoWay, Narrow, DestFull, Closed, Loop, NoStorage }

/// <summary>A construct's logistics network map (<see cref="ConstructLogistics"/>): built on either peer from its links, kept until they change.</summary>
public sealed class LogiMap
{
    public const int MaxNodes = 512, MaxRouters = 32, MaxDests = 128;
    public const ushort None = ushort.MaxValue; // Hop: no way (a link index, a u16 since the cap rose past 254)

    public int Stamp = int.MinValue, SizeStamp, PartCount, RouteCount; // what it was built from
    public ulong LinkHash; // ...and its links (ConstructLogistics.LinkHash): a rebuild that changed none keeps the map
    public short[] NodeOf = []; // part -> node, -1
    public readonly ushort[] NodePart = new ushort[MaxNodes];
    public readonly short[] NodeNet = new short[MaxNodes]; // its group (the smallest node index joined to it)
    public readonly bool[] Through = new bool[MaxNodes]; // a way may pass it: a Router, or a junction with one way out (a Join)
    public readonly sbyte[] RouterOfNode = new sbyte[MaxNodes];
    public readonly short[] DestOfNode = new short[MaxNodes];
    public int NodeN;
    public readonly float[] EdgeLen = new float[Construct.MaxRoutes]; // each conveyor's length (walked once here, never per step)

    // Lifters (arms and cranes phase 5, ConstructLifterNet.cs): each pick-to-put pair of a lifter's points on this body is an edge.
    public readonly LiftEdge[] Lifts = new LiftEdge[ConstructLifters.MaxEdges];
    public int LiftN;
    public ulong LiftHash; // the edges, folded (a terminal's network follows them: ConstructCrafting.KeyOf)
    public const int MaxLiftParts = 32;
    public readonly ushort[] LiftParts = new ushort[MaxLiftParts]; // the body's lifter parts when the map was made...
    public readonly byte[] LiftModes = new byte[MaxLiftParts]; // ...and their Works settings (a change makes the map again: a setting is no rebuild)
    public int LiftPartN;
    public ulong LiftKey; // what the edges were worked out from (ConstructLifters.EdgeKey)...
    public int LiftKeyN = -1; // ...and how many there were
    public readonly bool[] LiftPick = new bool[MaxNodes]; // a lifter picks at this node (a rack or a pad): a way may go on from it by the lifter
    public readonly bool[] DestPick = new bool[MaxDests]; // a Lay-down Pad: a station's large parts are sent to it (ConstructLifters.PadWant)
    public readonly bool[] ViaLift = new bool[MaxRouters * MaxDests]; // the way crosses a lifter (never for overflow: a lifter carries no storage to storage)

    public readonly ushort[] Routers = new ushort[MaxRouters]; // node of each Router
    public int RouterN;
    public readonly ushort[] Dests = new ushort[MaxDests]; // node of each destination (a Piece Rack's hold or a terminal's tray)
    public readonly bool[] DestStore = new bool[MaxDests]; // a plain Piece Rack: it takes overflow (a tray does not)
    public int DestN;
    public readonly bool[] NetHasRouter = new bool[MaxNodes]; // by group

    // Next hops, a column a destination, made the first time a piece is sent there after a rebuild (server, and a client's terminal list).
    public readonly bool[] Ready = new bool[MaxDests];
    public readonly ushort[] Hop = new ushort[MaxRouters * MaxDests]; // the Router's out conveyor toward the destination (None: no way)
    public readonly float[] Dist = new float[MaxRouters * MaxDests]; // metres, plus 2 m a junction crossed
    public readonly byte[] Narrow = new byte[MaxRouters * MaxDests]; // the narrowest conveyor on that way, in 5 cm steps

    // What each Router shows (either peer: the server as it sends a piece, a client from the riders it hears).
    public readonly byte[] ShowWay = new byte[MaxRouters], ShowFrom = new byte[MaxRouters], ShowState = new byte[MaxRouters];
    public readonly double[] ShowAt = new double[MaxRouters];
    public readonly ushort[] ShowDef = new ushort[MaxRouters], ShowDest = new ushort[MaxRouters], ShowTag = new ushort[MaxRouters];
    public readonly bool[] ShowStuck = new bool[MaxRouters];
    public readonly byte[] ShowReason = new byte[MaxRouters];
    // Server: the pile of pieces no rack takes set off beside each Router (ConstructLogistics.NoPlace): at most PileMax, then the line waits.
    // Its Alarm stays on while any of them still lies where it was set down (ConstructLogistics.Piles, each conveyor step).
    public const int PileMax = 4;
    public readonly ushort[] OffDef = new ushort[MaxRouters]; // the last piece set off, 0 none
    public readonly byte[] OffReason = new byte[MaxRouters];
    public readonly byte[] OffN = new byte[MaxRouters];
    public readonly ushort[] OffBody = new ushort[MaxRouters * PileMax]; // each one's body id
    public readonly Vector3[] OffAt = new Vector3[MaxRouters * PileMax]; // ...and where it was set down
    public int OffAny; // Routers with a pile
    public readonly ushort[] ShowStuckDef = new ushort[MaxRouters];
    public int ShowVersion; // goes up when any Router's show changes (a look line's key)
    public bool AnyOut; // server: a Router's Alarm or Moving output is set

    public readonly bool[] Turn = new bool[MaxRouters]; // the slot is a Turntable Tile's (it follows destinations; no Alarm, no board row)
    public bool IsRouterNode(int node) => RouterOfNode[node] >= 0 && !Turn[RouterOfNode[node]]; // (a real Router, for the board and the plan)

    public int RouterSlot(int part) => (uint)part < (uint)NodeOf.Length && NodeOf[part] >= 0 ? RouterOfNode[NodeOf[part]] : -1;
    public int DestSlot(int part) => (uint)part < (uint)NodeOf.Length && NodeOf[part] >= 0 ? DestOfNode[NodeOf[part]] : -1;
    public int NetOf(int part) => (uint)part < (uint)NodeOf.Length && NodeOf[part] >= 0 ? NodeNet[NodeOf[part]] : -1;
}

public sealed partial class Construct
{
    public LogiMap? Logi; // its logistics map (ConstructLogistics.Map), made the first time a conveyor asks
    public int LogiStamp; // goes up when something the map follows changes without a rebuild (a conveyor's width)
}

/// <summary>
/// The smart logistics network (docs/sandbox/constructs/production.md "Smart logistics", phase 1). A network is one group of parts
/// on one construct joined by intact conveyors and chutes. A <b>Conveyor Router</b> (a junction part with <c>"router": true</c>) sends
/// each piece the way to its destination: a terminal's tray whose order asked a machine for it, else a plain Piece Rack on its network
/// with room (overflow). A piece with neither waits at the Router, stuck (a red lamp, its Alarm output). A line without a Router, a
/// plain Splitter and an unpowered Router behave exactly as before (ConstructConveyor.Pass).
/// <para>
/// The map (<see cref="LogiMap"/>) is built from the links when they change (the body's <see cref="Construct.RebuildStamp"/>, or
/// <see cref="Construct.LogiStamp"/> for a width) and its next-hop columns lazily, one a destination, at most <see cref="ColumnsPerStep"/>
/// a conveyor step. A Router decides once per lead piece (one array read and one <c>Takes</c>); nothing runs for a piece between
/// junctions. Wants are read from the terminals' orders (an order's Asked less what already rides to it): no table is kept.
/// </para>
/// </summary>
public static class ConstructLogistics
{
    public const int ColumnsPerStep = 4; // new next-hop columns a conveyor step (a piece whose column isn't made waits a step)
    public const int MaxHops = 32; // junctions crossed before a piece is called lost in a loop
    public const int FullSteps = 50; // conveyor steps (5 s) a piece waits for its way before it goes to storage instead
    public const int RetrySteps = 20; // a stuck piece looks again every 2 s
    public const float JunctionCost = 2f; // metres a way is charged for each junction it crosses
    public static readonly string[] RouterOut = ["Alarm", "Moving", "Data out"]; // a Router's outputs: its Out and Out1 (Refresh), then the network board
    public const int PortBoard = 2; // Data out's port: a display linked to it is the network board (ConstructLogisticsBoard.cs)

    private static int _columnsLeft = ColumnsPerStep;

    /// <summary>Server, each conveyor step: the column budget starts again.</summary>
    public static void NewStep() => _columnsLeft = ColumnsPerStep;

    // ---- The map ---------------------------------------------------------------------------------------------------------

    /// <summary>The body's map, built again if its links changed. Either peer; allocates only when the body grows past its arrays.</summary>
    public static LogiMap Map(Construct c)
    {
        var m = c.Logi ??= new LogiMap();
        if (m.Stamp == c.StructStamp && m.SizeStamp == c.LogiStamp && m.PartCount == c.PartCount && m.RouteCount == c.RouteCount && (m.LiftPartN == 0 || !ConstructLifters.ModesChanged(c, m)))
            return m;
        Build(c, m);
        return m;
    }

    /// <summary>Is a conveyor whole and from a part (not a branch)?</summary>
    private static bool Usable(Construct c, in CRoute r) =>
        r.Type == RouteType.Conveyor && r.Parent == CRoute.NoParent && r.From < c.PartCount && r.To < c.PartCount && r.FirstCut > r.Count;

    private static int NodeFor(Construct c, LogiMap m, int part)
    {
        var own = ConstructPads.Owner(c, part);
        if (own != part)
        {
            // (a conveyor into any tile of a pad: the pad is one node, its owner tile's, ConstructPads.cs)
            var on = NodeFor(c, m, own);
            if (on >= 0)
                m.NodeOf[part] = (short)on;
            return on;
        }
        if (m.NodeOf[part] >= 0)
            return m.NodeOf[part];
        if (MachineBlocks.Owner(c, part) is var owner && owner != part)
        {
            // An Out Table is its machine's node: a conveyor off it leaves the machine (MachineBlocks.Owner).
            var on = NodeFor(c, m, owner);
            if (on >= 0)
                m.NodeOf[part] = (short)on;
            return on;
        }
        if (m.NodeN >= LogiMap.MaxNodes)
            return -1;
        var n = m.NodeN++;
        m.NodeOf[part] = (short)n;
        m.NodePart[n] = (ushort)part;
        m.NodeNet[n] = (short)n;
        m.Through[n] = false;
        m.RouterOfNode[n] = -1;
        m.DestOfNode[n] = -1;
        return n;
    }

    private static int Root(LogiMap m, int n)
    {
        while (m.NodeNet[n] != n)
            n = m.NodeNet[n] = m.NodeNet[m.NodeNet[n]];
        return n;
    }

    private static void Union(LogiMap m, int a, int b)
    {
        if (a < 0 || b < 0)
            return;
        a = Root(m, a);
        b = Root(m, b);
        if (a != b)
            m.NodeNet[Math.Max(a, b)] = (short)Math.Min(a, b);
    }

    /// <summary>A hash of what the map follows from: each conveyor's and chute's ends (their parts' kinds and stores), width and cut.</summary>
    private static ulong LinkHash(Construct c)
    {
        var h = 14695981039346656037UL ^ (ulong)c.RouteCount;
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref readonly var r = ref c.Routes[k];
            if (r.Type is not (RouteType.Conveyor or RouteType.Chute))
                continue;
            int a = r.Type == RouteType.Chute ? r.Source : r.From, b = r.To;
            h = (h ^ (ulong)k ^ (ulong)r.Type << 8 ^ (ulong)a << 16 ^ (ulong)b << 32) * 1099511628211UL;
            h = (h ^ r.ConvW ^ (r.FirstCut > r.Count ? 1UL << 20 : 0) ^ (r.FedEnd ? 1UL << 21 : 0) ^ (ulong)r.Parent << 24) * 1099511628211UL;
            if (a < c.PartCount && b < c.PartCount)
                h = (h ^ c.Parts[a].Def ^ (ulong)c.Parts[b].Def << 16 ^ (ulong)c.Parts[a].Store << 32 ^ (ulong)c.Parts[b].Store << 48) * 1099511628211UL;
        }
        return h;
    }

    private static void Build(Construct c, LogiMap m)
    {
        m.Stamp = c.StructStamp;
        m.SizeStamp = c.LogiStamp;
        m.PartCount = c.PartCount;
        m.RouteCount = c.RouteCount;
        // A rebuild that changed no link (a machine's finished piece left the body, a part elsewhere was placed): the map, its columns
        // and what the Routers show stay as they are. A lifter's edges count as links (worked out here, from the parts: either peer).
        var hash = LinkHash(c);
        Span<LiftEdge> lifts = stackalloc LiftEdge[ConstructLifters.MaxEdges];
        var hasLift = ConstructLifters.HasLifter(c);
        if (hasLift)
            ConstructLifters.NoteModes(c, m);
        else
            m.LiftPartN = 0;
        var liftN = 0;
        var key = hasLift ? ConstructLifters.EdgeKey(c) : 0UL;
        if (hasLift && key == m.LiftKey && m.LiftKeyN == m.LiftN)
        {
            liftN = m.LiftN; // (nothing the edges follow changed: kept, as worked out last time)
            m.Lifts.AsSpan(0, liftN).CopyTo(lifts);
        }
        else if (hasLift)
        {
            liftN = ConstructLifters.MapEdges(c, lifts);
            (m.LiftKey, m.LiftKeyN) = (key, liftN);
        }
        var liftHash = 0UL;
        for (var e = 0; e < liftN; e++)
            liftHash = (liftHash ^ lifts[e].Lifter ^ (ulong)lifts[e].From << 16 ^ (ulong)lifts[e].To << 32 ^ (ulong)lifts[e].Narrow << 48 ^ 0xA5UL << 56) * 1099511628211UL;
        hash ^= liftHash;
        m.LiftHash = liftHash;
        if (hash == m.LinkHash && m.NodeOf.Length >= c.PartCount)
        {
            for (var n = 0; n < m.NodeN; n++)
                if (m.NodePart[n] >= c.PartCount)
                    goto full;
            return;
        }
        full:
        m.LinkHash = hash;
        // What each Router showed, by its part, carried over to the new slots (a Router whose index moved starts dark).
        Span<ushort> wasPart = stackalloc ushort[LogiMap.MaxRouters];
        var was = m.RouterN;
        for (var s = 0; s < was; s++)
            wasPart[s] = m.NodePart[m.Routers[s]];
        Span<byte> wasWay = stackalloc byte[LogiMap.MaxRouters], wasState = stackalloc byte[LogiMap.MaxRouters];
        Span<ushort> wasDef = stackalloc ushort[LogiMap.MaxRouters], wasDest = stackalloc ushort[LogiMap.MaxRouters], wasTag = stackalloc ushort[LogiMap.MaxRouters];
        m.ShowWay.AsSpan(0, was).CopyTo(wasWay);
        m.ShowState.AsSpan(0, was).CopyTo(wasState);
        m.ShowDef.AsSpan(0, was).CopyTo(wasDef);
        m.ShowDest.AsSpan(0, was).CopyTo(wasDest);
        m.ShowTag.AsSpan(0, was).CopyTo(wasTag);
        Span<ushort> wasOffDef = stackalloc ushort[LogiMap.MaxRouters], wasOffBody = stackalloc ushort[LogiMap.MaxRouters * LogiMap.PileMax];
        Span<byte> wasOffN = stackalloc byte[LogiMap.MaxRouters], wasOffWhy = stackalloc byte[LogiMap.MaxRouters];
        Span<Vector3> wasOffAt = stackalloc Vector3[LogiMap.MaxRouters * LogiMap.PileMax];
        m.OffDef.AsSpan(0, was).CopyTo(wasOffDef);
        m.OffReason.AsSpan(0, was).CopyTo(wasOffWhy);
        m.OffN.AsSpan(0, was).CopyTo(wasOffN);
        m.OffBody.AsSpan(0, was * LogiMap.PileMax).CopyTo(wasOffBody);
        m.OffAt.AsSpan(0, was * LogiMap.PileMax).CopyTo(wasOffAt);
        if (m.NodeOf.Length < c.PartCount)
            m.NodeOf = new short[Math.Max(c.PartCount, m.NodeOf.Length * 2)];
        m.NodeOf.AsSpan(0, c.PartCount).Fill(-1);
        m.NodeN = m.RouterN = m.DestN = 0;
        Span<byte> outs = stackalloc byte[LogiMap.MaxNodes];
        outs.Clear();
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref readonly var r = ref c.Routes[k];
            m.EdgeLen[k] = 0;
            if (r.Type == RouteType.Conveyor && r.Parent == CRoute.NoParent && r.From < c.PartCount && r.To < c.PartCount)
            {
                var a = NodeFor(c, m, r.From);
                var b = NodeFor(c, m, r.To);
                m.EdgeLen[k] = MathF.Max(1e-3f, ConstructConveyor.Length(c, k));
                if (a >= 0 && outs[a] < 255)
                    outs[a]++;
                if (r.FirstCut > r.Count)
                    Union(m, a, b);
            }
            else if (r.Type == RouteType.Chute && r.FedEnd && r.Source < c.PartCount && r.To < c.PartCount)
                Union(m, NodeFor(c, m, r.Source), NodeFor(c, m, r.To));
        }
        // A lifter joins what it carries between (phase 5): its pick and put points are nodes of one network, each pair an edge.
        m.LiftN = 0;
        for (var e = 0; e < liftN; e++)
        {
            var a = NodeFor(c, m, lifts[e].From);
            var b = NodeFor(c, m, lifts[e].To);
            if (a < 0 || b < 0)
                continue;
            Union(m, a, b);
            m.Lifts[m.LiftN++] = lifts[e];
        }
        m.LiftPick.AsSpan(0, m.NodeN).Clear();
        for (var e = 0; e < m.LiftN; e++)
            if (c.DefOf(m.Lifts[e].From).IsPieceRack)
                m.LiftPick[m.NodeOf[m.Lifts[e].From]] = true; // (a machine's out is no node a piece rides into)
        m.NetHasRouter.AsSpan(0, m.NodeN).Clear();
        for (var n = 0; n < m.NodeN; n++)
        {
            m.NodeNet[n] = (short)Root(m, n);
            var d = c.DefOf(m.NodePart[n]);
            if (d.IsRouter && d.IsConveyorJunction && m.RouterN < LogiMap.MaxRouters)
            {
                m.Turn[m.RouterN] = false;
                m.RouterOfNode[n] = (sbyte)m.RouterN;
                m.Routers[m.RouterN++] = (ushort)n;
                m.Through[n] = true;
            }
            else if (d.IsConveyorJunction)
                m.Through[n] = outs[n] == 1; // (a Join; a Splitter deals in turn, so a way through it is no way)
            else if ((d.IsPieceRack && !d.IsRackLevel || d.IsAssembler || d.IsPanelFormer || d.IsPress && !d.IsLathe) && m.DestN < LogiMap.MaxDests && c.Parts[m.NodePart[n]].Store != 0)
            {
                // A rack or a tray; an Assembler's Piece in (a chained order's inputs); a Panel Former's (a chained panel order's sheet); a press's bays.
                m.DestOfNode[n] = (short)m.DestN;
                m.DestStore[m.DestN] = d.IsPieceRack && !d.IsCraftTerminal;
                m.DestPick[m.DestN] = d.IsLayDownPad;
                m.Dests[m.DestN++] = (ushort)n;
            }
        }
        // Pallet rack levels take the destination slots left after every other store (storage brief B: an Aisle Stacker's aisle has 200
        // of them, and the pad at its end, a station's pick pad, came after them all and got none).
        var levelsLost = 0;
        for (var n = 0; n < m.NodeN; n++)
        {
            var np = m.NodePart[n];
            if (!c.DefOf(np).IsRackLevel || c.Parts[np].Store == 0)
                continue;
            if (m.DestN >= LogiMap.MaxDests)
            {
                levelsLost++;
                continue;
            }
            m.DestOfNode[n] = (short)m.DestN;
            m.DestStore[m.DestN] = true;
            m.DestPick[m.DestN] = c.DefOf(np).IsLayDownPad;
            m.Dests[m.DestN++] = (ushort)n;
        }
        if (levelsLost > 0)
            Console.WriteLine($"[logi] {c.Id}: {levelsLost} pallet rack level(s) past the {LogiMap.MaxDests} destination slots: Routers send nothing there (lifters still store into them)");
        // Turntable Tiles take the slots after every Router (Routers keep their numbers on the board): a way may pass one, and it sends a
        // piece with a destination its way (TurntableWay). They are no Router for the board, the plan or a machine's source.
        var turnsLost = 0;
        for (var n = 0; n < m.NodeN; n++)
        {
            if (!c.DefOf(m.NodePart[n]).IsTurntable)
                continue;
            if (m.RouterN >= LogiMap.MaxRouters)
            {
                turnsLost++;
                continue;
            }
            m.Turn[m.RouterN] = true;
            m.RouterOfNode[n] = (sbyte)m.RouterN;
            m.Routers[m.RouterN++] = (ushort)n;
            m.Through[n] = true;
        }
        if (turnsLost > 0)
            Console.WriteLine($"[logi] {c.Id}: {turnsLost} Turntable Tile(s) past the {LogiMap.MaxRouters} Router slots deal pieces in turn, not by destination");
        for (var s = 0; s < m.RouterN; s++)
            if (!m.Turn[s])
                m.NetHasRouter[m.NodeNet[m.Routers[s]]] = true;
        m.Ready.AsSpan().Clear();
        m.ShowWay.AsSpan().Clear();
        m.ShowState.AsSpan().Clear();
        m.ShowStuck.AsSpan().Clear();
        m.OffN.AsSpan().Clear();
        m.OffDef.AsSpan().Clear();
        m.OffAny = 0;
        for (var s = 0; s < m.RouterN; s++)
            for (var o = 0; o < was; o++)
                if (wasPart[o] == m.NodePart[m.Routers[s]])
                {
                    (m.ShowWay[s], m.ShowState[s], m.ShowDef[s], m.ShowDest[s], m.ShowTag[s]) = (wasWay[o], wasState[o], wasDef[o], wasDest[o], wasTag[o]);
                    (m.OffDef[s], m.OffReason[s], m.OffN[s]) = (wasOffDef[o], wasOffWhy[o], wasOffN[o]); // (its pile and Alarm go with the Router: a rebuild changes neither)
                    wasOffBody.Slice(o * LogiMap.PileMax, LogiMap.PileMax).CopyTo(m.OffBody.AsSpan(s * LogiMap.PileMax));
                    wasOffAt.Slice(o * LogiMap.PileMax, LogiMap.PileMax).CopyTo(m.OffAt.AsSpan(s * LogiMap.PileMax));
                    if (m.OffN[s] > 0)
                        m.OffAny++;
                }
        m.ShowVersion++;
    }

    /// <summary>
    /// The next-hop column of destination slot <paramref name="ds"/>: one shortest-way pass back from it over the intact conveyors,
    /// through Routers and Joins only. False when this step's budget is spent (unless <paramref name="force"/>). Allocates nothing.
    /// </summary>
    public static bool Column(Construct c, LogiMap m, int ds, bool force = false)
    {
        if (m.Ready[ds])
            return true;
        if (!force)
        {
            if (_columnsLeft <= 0)
                return false;
            _columnsLeft--;
        }
        var dn = m.Dests[ds];
        Span<float> dist = stackalloc float[m.NodeN];
        Span<byte> narrow = stackalloc byte[m.NodeN];
        // A way on from a lifter's pick point is by the lifter only (a rack forwards nothing by conveyor): its own distances. A plain
        // store's column has none (overflow is never carried store to store); a machine's, a tray's or a pick pad's has.
        var lifts = m.LiftN > 0 && (!m.DestStore[ds] || m.DestPick[ds]);
        Span<float> liftDist = stackalloc float[lifts ? m.NodeN : 0];
        Span<byte> liftNarrow = stackalloc byte[lifts ? m.NodeN : 0];
        Span<bool> via = stackalloc bool[m.NodeN]; // (the way on from a node crosses a lifter)
        dist.Fill(float.MaxValue);
        narrow.Fill(255);
        liftDist.Fill(float.MaxValue);
        liftNarrow.Fill(255);
        via.Clear();
        dist[dn] = 0;
        // Relax every conveyor (and lifter) until nothing improves (a few passes on a real factory; at most one per node).
        for (var pass = 0; pass < m.NodeN; pass++)
        {
            var changed = false;
            for (var k = 0; k < c.RouteCount; k++)
            {
                ref readonly var r = ref c.Routes[k];
                if (!Usable(c, r))
                    continue;
                int u = m.NodeOf[r.From], v = m.NodeOf[r.To];
                if (u < 0 || v < 0 || !Onward(m, dn, v, dist, narrow, liftDist, liftNarrow, via, out var dv, out var nv, out var vl))
                    continue;
                var cost = dv + m.EdgeLen[k] + (v == dn ? 0 : JunctionCost);
                if (cost < dist[u])
                {
                    dist[u] = cost;
                    narrow[u] = (byte)Math.Min(nv, r.ConvW / ConstructConveyor.StepCm);
                    via[u] = vl;
                    changed = true;
                }
            }
            for (var e = 0; lifts && e < m.LiftN; e++)
            {
                ref readonly var le = ref m.Lifts[e];
                int u = m.NodeOf[le.From], v = m.NodeOf[le.To];
                if (u < 0 || v < 0 || !m.LiftPick[u] || u == dn || !Onward(m, dn, v, dist, narrow, liftDist, liftNarrow, via, out var dv, out var nv, out _))
                    continue;
                var cost = dv + le.Len + JunctionCost; // (its metres there and back, and a handling)
                if (cost < liftDist[u])
                {
                    liftDist[u] = cost;
                    liftNarrow[u] = Math.Min(nv, le.Narrow);
                    changed = true;
                }
            }
            if (!changed)
                break;
        }
        for (var s = 0; s < m.RouterN; s++)
        {
            var at = s * LogiMap.MaxDests + ds;
            m.Hop[at] = LogiMap.None;
            m.Dist[at] = float.MaxValue;
            m.Narrow[at] = 0;
            m.ViaLift[at] = false;
            int rn = m.Routers[s];
            for (var k = 0; k < c.RouteCount; k++)
            {
                ref readonly var r = ref c.Routes[k];
                if (!Usable(c, r) || m.NodeOf[r.From] != rn)
                    continue;
                int v = m.NodeOf[r.To];
                if (v < 0 || v == rn || !Onward(m, dn, v, dist, narrow, liftDist, liftNarrow, via, out var dv, out var nv, out var vl))
                    continue;
                var cost = dv + m.EdgeLen[k] + (v == dn ? 0 : JunctionCost);
                if (cost < m.Dist[at])
                {
                    m.Dist[at] = cost;
                    m.Hop[at] = (ushort)k;
                    m.Narrow[at] = (byte)Math.Min(nv, r.ConvW / ConstructConveyor.StepCm);
                    m.ViaLift[at] = vl;
                }
            }
        }
        m.Ready[ds] = true;
        return true;
    }

    /// <summary>
    /// The way on from node <paramref name="v"/> toward destination node <paramref name="dn"/> as worked out so far: none there; through a
    /// Router or a Join by conveyor; or from a lifter's pick point by the lifter (<paramref name="viaLift"/> then, or when the way on crosses one).
    /// </summary>
    private static bool Onward(LogiMap m, int dn, int v, Span<float> dist, Span<byte> narrow, Span<float> liftDist, Span<byte> liftNarrow, Span<bool> via,
        out float dv, out byte nv, out bool viaLift)
    {
        (dv, nv, viaLift) = (0, 255, false);
        if (v == dn)
            return true;
        if (m.Through[v] && dist[v] != float.MaxValue)
        {
            (dv, nv, viaLift) = (dist[v], narrow[v], via[v]);
            return true;
        }
        if (liftDist.Length > 0 && m.LiftPick[v] && liftDist[v] != float.MaxValue)
        {
            (dv, nv, viaLift) = (liftDist[v], liftNarrow[v], true);
            return true;
        }
        return false;
    }

    /// <summary>Does Router <paramref name="router"/> have a way to part <paramref name="dest"/> (a terminal's fetch through it)? Either peer.</summary>
    public static bool Reaches(Construct c, int router, int dest)
    {
        var m = Map(c);
        var s = m.RouterSlot(router);
        var ds = m.DestSlot(dest);
        if (s < 0 || ds < 0)
            return false;
        Column(c, m, ds, force: true);
        return m.Hop[s * LogiMap.MaxDests + ds] != LogiMap.None;
    }

    // ---- Wants (from the terminals' orders) ------------------------------------------------------------------------------

    /// <summary>Riders bound for store <paramref name="handle"/> (for order <paramref name="tag"/>, or any when 0) that have <paramref name="all"/> of these flags and none of <paramref name="none"/>.</summary>
    private static int Riding(Construct c, ushort handle, ushort tag, LogiFlags all, LogiFlags none)
    {
        var n = 0;
        for (var i = 0; i < c.ConveyedCount; i++)
        {
            ref readonly var r = ref c.Conveyed[i];
            var f = (LogiFlags)r.Flags;
            if (r.Dest == handle && (tag == 0 || r.Tag == tag) && (f & all) == all && (f & none) == 0)
                n++;
        }
        return n;
    }

    /// <summary>Pieces riding to store <paramref name="handle"/> for order <paramref name="tag"/> (a terminal's or a station's): either peer; allocates nothing.</summary>
    public static int RidingFor(Construct c, ushort handle, ushort tag) => tag == 0 ? 0 : Riding(c, handle, tag, LogiFlags.None, LogiFlags.Storage);

    /// <summary>The order a piece of kind <paramref name="d"/> could serve at terminal destination <paramref name="ds"/>: its id, or 0. Prefers one asked of <paramref name="maker"/>.</summary>
    private static ushort WantAt(ConstructWorld world, Construct c, LogiMap m, int ds, ConstructPartDef d, int maker)
    {
        int t = m.NodePart[m.Dests[ds]];
        if (m.DestPick[ds])
            return ConstructLifters.PadWant(world, c, t, d); // (a station's large part to a pick pad its arms fit from: lifters phase 5)
        if (c.DefOf(t).IsLaserCutter)
            return ConstructLogisticsPlan.WantAt(world, c, t, d, maker) is var link and > 0 ? link // (its chained order's blank)
                : maker >= 0 && OlderAsked(c, maker, d, uint.MaxValue) ? (ushort)0 // (a terminal ordered this panel from that machine: never the cutter's)
                : ConstructLaserCutter.Wants(world, c, t, d) && world.StoreOf(c, t) is { } bed && Riding(c, bed.Handle, 0, LogiFlags.None, LogiFlags.None) == 0 ? ConstructLaserCutter.BedTag : (ushort)0; // (its head order's blank, one riding at a time)
        if (c.DefOf(t).IsPanelFormer)
            return ConstructLogisticsPlan.WantAt(world, c, t, d, maker) is var flink and > 0 ? flink // (its chained order's blank)
                : ConstructPanelFormer.Wants(world, c, t, d) && world.StoreOf(c, t) is { } fbed && Riding(c, fbed.Handle, 0, LogiFlags.None, LogiFlags.None) == 0 ? ConstructLaserCutter.BedTag : (ushort)0; // (a blank for an order queued at it, one riding at a time)
        if (c.DefOf(t) is { IsAssembler: true } or { IsPress: true, IsLathe: false })
            return ConstructLogisticsPlan.WantAt(world, c, t, d, maker); // (a chained order's input)
        if (c.Parts[t].Craft is not { Count: > 0 } q || world.StoreOf(c, t) is not { } tray)
            return 0;
        if (c.DefOf(t).IsBuildStation && ConstructLifters.TooBigForHold(c, t, tray, d))
            return 0; // (it goes to a pick pad: PadWant)
        ushort any = 0;
        for (var k = 0; k < q.Count; k++)
        {
            ref var o = ref q.Items[k];
            if (o.Done || o.Cancelled || o.Asked == 0 || ConstructCrafting.KindOf(ref o) != d.Id)
                continue;
            if (o.Asked - Riding(c, tray.Handle, o.Id, LogiFlags.None, LogiFlags.Storage | LogiFlags.Fetched) <= 0)
                continue;
            if (maker < 0 || ConstructCrafting.AskedAt(c, o, maker))
                return o.Id;
            if (any == 0)
                any = o.Id;
        }
        return any;
    }

    /// <summary>
    /// Server: a machine's piece onto its conveyor (before it rides): when its network has a Router, the oldest order that asked this
    /// machine (else any order) for its kind becomes its destination. Else it gets one at its first Router (storage, as overflow).
    /// </summary>
    public static void AtSource(ConstructWorld world, Construct c, int machine, ref CRider r, ConstructPartDef d)
    {
        int into = -1;
        uint stamp = 0;
        var link = world.ChainCount > 0 ? ConstructLogisticsPlan.FromMaker(world, c, machine, d, out into, out stamp) : (ushort)0;
        if (link > 0 && !OlderAsked(c, machine, d, stamp))
        {
            (r.Dest, r.Tag, r.Flags) = (c.Parts[into].Store, link, 0); // (made for a chained order: to the machine that needs it, Router or not)
            return;
        }
        var m = world.CraftOpen.Contains(c.Id) ? Map(c) : null;
        var net = m?.NetOf(machine) ?? -1;
        for (var ds = 0; m != null && net >= 0 && m.NetHasRouter[net] && ds < m.DestN; ds++)
        {
            if (m.DestStore[ds] && !m.DestPick[ds] || m.NodeNet[m.Dests[ds]] != net || WantAt(world, c, m, ds, d, machine) is not (var id and > 0))
                continue;
            r.Dest = c.Parts[m.NodePart[m.Dests[ds]]].Store;
            r.Tag = id;
            r.Flags = 0;
            return;
        }
        if (link > 0)
            (r.Dest, r.Tag, r.Flags) = (c.Parts[into].Store, link, 0); // (the older terminal order had no way to be served here: the chain takes it)
    }

    /// <summary>Did a terminal order older than <paramref name="stamp"/> ask machine <paramref name="machine"/> for this kind (it goes first: class, then age)?</summary>
    private static bool OlderAsked(Construct c, int machine, ConstructPartDef d, uint stamp)
    {
        for (var t = 0; t < c.PartCount; t++)
        {
            if (c.Parts[t].Craft is not { Count: > 0 } q)
                continue;
            for (var k = 0; k < q.Count; k++)
            {
                ref var o = ref q.Items[k];
                if (o.Asked > 0 && ConstructCrafting.AskedAt(c, o, machine) && o.Stamp < stamp && !o.Done && !o.Cancelled && ConstructCrafting.KindOf(ref o) == d.Id)
                    return true;
            }
        }
        return false;
    }

    /// <summary>Does the way from Router slot <paramref name="s"/> to destination <paramref name="ds"/> exist and take a piece this wide?</summary>
    private static LogiReason WayFrom(Construct c, LogiMap m, int s, int ds, ConstructPartDef d)
    {
        Column(c, m, ds, force: true);
        var at = s * LogiMap.MaxDests + ds;
        if (m.Hop[at] == LogiMap.None)
            return LogiReason.NoWay;
        ConstructConveyor.Size(d, out var across, out var up, out _);
        return ConstructConveyor.Needs(across, up) > m.Narrow[at] * ConstructConveyor.StepCm / 100f + 0.005f ? LogiReason.Narrow : LogiReason.None;
    }

    /// <summary>
    /// Server: a new destination for the lead piece at Router slot <paramref name="s"/>: an order that wants it (unless it lost one
    /// already), else the nearest plain Piece Rack on its network with room for it (less what already rides there). False: none.
    /// </summary>
    private static bool Assign(ConstructWorld world, Construct c, LogiMap m, int s, ref CRider r, ConstructPartDef d, int skip)
    {
        var net = m.NodeNet[m.Routers[s]];
        if (((LogiFlags)r.Flags & LogiFlags.Overflow) == 0)
            for (var ds = 0; ds < m.DestN; ds++)
            {
                if (m.DestStore[ds] && !m.DestPick[ds] || ds == skip || m.NodeNet[m.Dests[ds]] != net || WantAt(world, c, m, ds, d, -1) is not (var id and > 0))
                    continue;
                if (WayFrom(c, m, s, ds, d) != LogiReason.None)
                    continue;
                r.Dest = c.Parts[m.NodePart[m.Dests[ds]]].Store;
                r.Tag = id;
                r.Flags = (byte)((LogiFlags)r.Flags & LogiFlags.ReasonMask);
                return true;
            }
        var best = -1;
        var bestDist = float.MaxValue;
        for (var ds = 0; ds < m.DestN; ds++)
        {
            if (!m.DestStore[ds] || ds == skip || m.NodeNet[m.Dests[ds]] != net)
                continue;
            int rack = m.NodePart[m.Dests[ds]];
            if (world.StoreOf(c, rack) is not { } st || ConstructConveyor.RackCheck(c, rack, st, d) != 0 || !StockTargets.Accepts(world, c, rack, st, d))
                continue; // (its Takes filter holds for overflow too; a store always takes what it keeps)
            if (st.ItemCount + Riding(c, st.Handle, 0, LogiFlags.Storage, LogiFlags.None) >= ConstructPads.RackDef(c, rack).RackCount)
                continue;
            if (WayFrom(c, m, s, ds, d) != LogiReason.None || m.ViaLift[s * LogiMap.MaxDests + ds])
                continue; // (no way, or only by a lifter, which carries no overflow store to store)
            var dist = m.Dist[s * LogiMap.MaxDests + ds] - StockTargets.Priority(c, rack) * 1e4f; // (its store priority first, then the shorter way)
            if (world.StockTargetN > 0 && StockTargets.Keeps(world, c, st.Handle, (ushort)d.Id))
                dist -= 1e5f; // (a store that keeps this kind before any other)
            if (dist < bestDist)
            {
                bestDist = dist;
                best = ds;
            }
        }
        if (best < 0)
            return false;
        r.Dest = c.Parts[m.NodePart[m.Dests[best]]].Store;
        r.Tag = 0;
        r.Flags = (byte)(((LogiFlags)r.Flags & (LogiFlags.Overflow | LogiFlags.ReasonMask)) | LogiFlags.Storage);
        return true;
    }

    private static void SetReason(ref CRider r, LogiReason why) => r.Flags = (byte)(((LogiFlags)r.Flags & ~LogiFlags.ReasonMask) | (LogiFlags)((int)why << 4));

    public static LogiReason ReasonOf(in CRider r) => (LogiReason)((r.Flags >> 4) & 15);

    /// <summary>Is the piece's destination still open: an order that still lists it (and a tray with room), or a rack with room?</summary>
    private static LogiReason Open(ConstructWorld world, Construct c, LogiMap m, int ds, in CRider r, ConstructPartDef d)
    {
        int part = m.NodePart[m.Dests[ds]];
        if (world.StoreOf(c, part) is not { } st)
            return LogiReason.Closed;
        if (c.DefOf(part) is { IsPieceRack: false } md)
            return md.IsLaserCutter ? (ConstructLaserCutter.Wants(world, c, part, d) ? LogiReason.None : LogiReason.Closed) // (a cutter: while it still wants this blank)
                : (md.IsAssembler || md.IsPanelFormer || md.IsPress) && ConstructLogisticsPlan.Open(world, c, part, r.Tag) ? LogiReason.None
                : md.IsPanelFormer && r.Tag == ConstructLaserCutter.BedTag && ConstructPanelFormer.Wants(world, c, part, d) ? LogiReason.None // (a former: while it still wants this blank)
                : md.IsAssembler && world.UsedByQueue(c, part, d.Id) ? LogiReason.None // (its order closed but another queued there uses it: delivered, never set down loose)
                : LogiReason.Closed; // (a machine's input waits at its door)
        if (((LogiFlags)r.Flags & LogiFlags.Storage) == 0 && r.Tag != 0 && m.DestPick[ds] && ConstructLifters.PadOrderOpen(world, c, part, r.Tag, d))
            return ConstructConveyor.RackCheck(c, part, st, d) != 0 ? LogiReason.DestFull : LogiReason.None; // (a station's large part to its pick pad: lifters phase 5)
        if (((LogiFlags)r.Flags & LogiFlags.Storage) == 0 && (r.Tag == 0 || c.Parts[part].Craft is not { } q || q.Find(r.Tag) < 0) && !(c.Parts[part].Craft == null && ConstructLogisticsPlan.Open(world, c, part, r.Tag)))
            return LogiReason.Closed; // (a plain rack: its stock target's refill, phase 3)
        return ConstructConveyor.RackCheck(c, part, st, d, ordered: r.Tag != 0 && ((LogiFlags)r.Flags & LogiFlags.Storage) == 0) != 0 ? LogiReason.DestFull : LogiReason.None;
    }

    /// <summary>
    /// Server: the lead piece <paramref name="lead"/> of conveyor <paramref name="k"/> at a powered Router (slot <paramref name="s"/>):
    /// onto the way to its destination, given one first if it has none or its destination closed; to storage when its way is cut, too
    /// narrow or full for 5 s; held, stuck, when there is nowhere. True when it crossed; <paramref name="changed"/>: its flags changed.
    /// </summary>
    public static bool Pass(ConstructWorld world, Construct c, LogiMap m, int s, int k, int lead, ref bool changed)
    {
        ref var r = ref c.Conveyed[lead];
        var d = ConstructParts.Def(r.Def);
        var flags0 = r.Flags;
        if (((LogiFlags)r.Flags & LogiFlags.Stuck) != 0)
        {
            r.Wait = (byte)(r.Wait % (RetrySteps * 12) + 1); // (it wraps: held at 255 it never looked again after 25 s, fix-ups 2)
            if (r.Wait % RetrySteps != 0)
                return false;
        }
        var ds = -1;
        if (r.Dest != 0)
            for (var i = 0; i < m.DestN; i++)
                if (c.Parts[m.NodePart[m.Dests[i]]].Store == r.Dest)
                    ds = i;
        var why = ds < 0 ? (r.Dest != 0 ? LogiReason.Closed : LogiReason.None) : m.NodeNet[m.Dests[ds]] != m.NodeNet[m.Routers[s]] ? LogiReason.NoWay : Open(world, c, m, ds, r, d);
        if (r.Hops >= MaxHops)
        {
            why = LogiReason.Loop;
            r.Hops = 0;
        }
        int router = m.NodePart[m.Routers[s]];
        var spill = StockTargets.Spill(c, router); // (phase 3: routerSpill pins where unordered pieces go)
        var ordered = r.Dest != 0 && ((LogiFlags)r.Flags & LogiFlags.Storage) == 0;
        if (ordered && why == LogiReason.NoWay && StockTargets.Hold(c, router))
            return Held(c, ref r, why, flags0, ref changed); // (routerHold: an order's piece with no way waits here)
        if (ds < 0 || why != LogiReason.None)
        {
            if (!Reassign(world, c, m, s, ref r, d, ds, why))
                return spill != StockTargets.SpillAuto ? Spill(c, m, s, k, lead, spill, flags0, ref changed) : NoPlace(world, c, m, s, lead, d, flags0, ref changed);
            ds = -1;
            for (var i = 0; i < m.DestN; i++)
                if (c.Parts[m.NodePart[m.Dests[i]]].Store == r.Dest)
                    ds = i;
            if (ds < 0)
                return Stuck(c, m, s, ref r, flags0, ref changed);
        }
        if (spill != StockTargets.SpillAuto && ((LogiFlags)r.Flags & LogiFlags.Storage) != 0)
            return Spill(c, m, s, k, lead, spill, flags0, ref changed); // (the pin wins for pieces going to storage; ordered pieces follow their order)
        if (!Column(c, m, ds))
        {
            changed |= r.Flags != flags0;
            return false; // (its column is made next step)
        }
        var way = WayFrom(c, m, s, ds, d);
        if (way != LogiReason.None)
        {
            if (((LogiFlags)r.Flags & LogiFlags.Storage) == 0 && StockTargets.Hold(c, router))
                return Held(c, ref r, way, flags0, ref changed);
            if (!Reassign(world, c, m, s, ref r, d, ds, way))
                return NoPlace(world, c, m, s, lead, d, flags0, ref changed);
            changed |= r.Flags != flags0;
            return false; // (the new way next step)
        }
        int o = m.Hop[s * LogiMap.MaxDests + ds];
        var wasHeld = ((LogiFlags)r.Flags & LogiFlags.Stuck) != 0;
        r.Flags &= unchecked((byte)~LogiFlags.Stuck);
        if (!ConstructConveyor.PassTo(c, k, lead, o))
        {
            if (wasHeld)
                r.Flags |= (byte)LogiFlags.Stuck;
            if (r.Wait < 255)
                r.Wait++;
            if (r.Wait >= FullSteps && ((LogiFlags)r.Flags & LogiFlags.Storage) == 0)
            {
                r.Wait = 0;
                if (StockTargets.Hold(c, router))
                    return Held(c, ref r, LogiReason.DestFull, flags0, ref changed);
                if (!Reassign(world, c, m, s, ref r, d, ds, LogiReason.DestFull))
                    return NoPlace(world, c, m, s, lead, d, flags0, ref changed);
            }
            changed |= r.Flags != flags0;
            return false;
        }
        Shown(c, m, s, o, in c.Conveyed[LastOn(c, o)]);
        return true;
    }

    /// <summary>
    /// Server: the way a Turntable Tile (Router slot <paramref name="s"/>) sends the lead piece of conveyor <paramref name="from"/>: its
    /// out conveyor toward the piece's destination, never back out the side it came in. -1: no destination or no way (it deals in turn,
    /// as before); -2: its way is worked out next step (it waits). A turntable only follows a destination; it never gives one.
    /// </summary>
    public static int TurntableWay(Construct c, LogiMap m, int s, int from, in CRider r)
    {
        if (r.Dest == 0)
            return -1;
        var ds = -1;
        for (var i = 0; i < m.DestN && ds < 0; i++)
            if (c.Parts[m.NodePart[m.Dests[i]]].Store == r.Dest)
                ds = i;
        if (ds < 0 || m.NodeNet[m.Dests[ds]] != m.NodeNet[m.Routers[s]])
            return -1;
        if (!Column(c, m, ds))
            return -2;
        int o = m.Hop[s * LogiMap.MaxDests + ds];
        return o == LogiMap.None || !RollerRuns.Passes(c, m.NodePart[m.Routers[s]], from, o) ? -1 : o;
    }

    /// <summary>routerHold: an order's piece that can't get on waits at the Router with its order kept, marked stuck (tried again every 2 s).</summary>
    private static bool Held(Construct c, ref CRider r, LogiReason why, byte flags0, ref bool changed)
    {
        if (((LogiFlags)r.Flags & LogiFlags.Stuck) == 0)
            r.Wait = 0;
        SetReason(ref r, why);
        r.Flags |= (byte)LogiFlags.Stuck;
        changed |= r.Flags != flags0;
        return false;
    }

    /// <summary>routerSpill pinned: a piece for storage (or with nowhere to go) leaves by way <paramref name="spill"/> (1 ahead, 2 and 3 the sides); else waits.</summary>
    private static bool Spill(Construct c, LogiMap m, int s, int k, int lead, int spill, byte flags0, ref bool changed)
    {
        int router = m.NodePart[m.Routers[s]];
        ref var r = ref c.Conveyed[lead];
        r.Flags = (byte)(((LogiFlags)r.Flags & (LogiFlags.Overflow | LogiFlags.ReasonMask | LogiFlags.Storage)) | LogiFlags.Storage);
        if (r.Dest != 0 && PartOfStore(c, r.Dest) is var dp and >= 0 && m.DestSlot(dp) is var dsl and >= 0 && !m.DestStore[dsl])
            r.Dest = 0; // (a store keeps its destination: the next Router sends it on; anything else is dropped here)
        for (var o = 0; o < c.RouteCount; o++)
        {
            if (c.Routes[o].Type != RouteType.Conveyor || c.Routes[o].From != router || WayOf(c, o) != spill)
                continue;
            if (!ConstructConveyor.PassTo(c, k, lead, o))
            {
                if (r.Wait < 255)
                    r.Wait++;
                changed |= r.Flags != flags0;
                return false;
            }
            Shown(c, m, s, o, in c.Conveyed[LastOn(c, o)]);
            return true;
        }
        changed |= r.Flags != flags0;
        return false; // (no conveyor on that way: it waits, as a piece with nowhere to go)
    }

    /// <summary>A new destination after <paramref name="why"/>: an order's piece goes to storage as overflow; a stored one to another store.</summary>
    private static bool Reassign(ConstructWorld world, Construct c, LogiMap m, int s, ref CRider r, ConstructPartDef d, int lost, LogiReason why)
    {
        var hadOrder = r.Dest != 0 && ((LogiFlags)r.Flags & LogiFlags.Storage) == 0;
        if (hadOrder && why is not (LogiReason.None or LogiReason.Closed) && lost >= 0 && c.Parts[m.NodePart[m.Dests[lost]]].Craft is { } q && q.Find(r.Tag) is var k and >= 0)
            q.Items[k].Lost = (byte)why; // (its order's row says why a part went to storage)
        SetReason(ref r, why);
        if (hadOrder && why != LogiReason.None)
            r.Flags |= (byte)LogiFlags.Overflow;
        r.Dest = 0;
        r.Tag = 0;
        r.Flags &= unchecked((byte)~(LogiFlags.Storage | LogiFlags.Fetched));
        return Assign(world, c, m, s, ref r, d, why == LogiReason.None ? -1 : lost);
    }

    /// <summary>
    /// The lead piece has no destination. It waits at the Router (stuck, tried again every 2 s) only while a plain Piece Rack on its
    /// network could take it once it has room; a piece none ever will (a store part, a piece too big or filtered out everywhere, no
    /// rack reachable) is set off the line beside the Router as a loose body at a clear spot, up to <see cref="LogiMap.PileMax"/> of
    /// them; then it waits, stuck, and its machine stalls as before. The Router's Alarm stays on, with the reason in its look line and
    /// screen, while any of the pile still lies where it was set down (verification 2026-11-13c, fault 2; the merge review). True: it went.
    /// </summary>
    private static bool NoPlace(ConstructWorld world, Construct c, LogiMap m, int s, int lead, ConstructPartDef d, byte flags0, ref bool changed)
    {
        ref var r = ref c.Conveyed[lead];
        if (CouldWait(world, c, m, s, d))
            return Stuck(c, m, s, ref r, flags0, ref changed);
        PileLeft(world, m, s);
        if (m.OffN[s] >= LogiMap.PileMax || ConstructConveyor.SetOff(world, c, lead, d, out var spot) is not (var id and > 0))
            return Stuck(c, m, s, ref r, flags0, ref changed); // (the pile is full, or no clear spot: the line waits until it is taken)
        if (m.OffN[s] == 0)
            m.OffAny++;
        (m.OffBody[s * LogiMap.PileMax + m.OffN[s]], m.OffAt[s * LogiMap.PileMax + m.OffN[s]]) = (id, spot);
        m.OffN[s]++;
        m.OffDef[s] = (ushort)d.Id;
        m.OffReason[s] = d.Role == PartRole.Storage ? OffStore : OffNone;
        world.Events.Add($"{d.Name} set off the line beside {ConstructLogisticsBoard.RouterLabel(c, m.NodePart[m.Routers[s]])}: {OffText(m.OffReason[s])}");
        changed = true;
        return true;
    }

    private const byte OffNone = 0, OffStore = 1;

    /// <summary>Router slot <paramref name="s"/>'s pile less the pieces taken away (gone, or moved more than 1.5 m from where they were set down).</summary>
    private static bool PileLeft(ConstructWorld world, LogiMap m, int s)
    {
        var n = 0;
        var at = s * LogiMap.PileMax;
        for (var k = 0; k < m.OffN[s]; k++)
            if (world.Get(m.OffBody[at + k]) is { PartCount: 1 } b && Vector3.DistanceSquared(b.WorldCom, m.OffAt[at + k]) < 1.5f * 1.5f)
                (m.OffBody[at + n], m.OffAt[at + n++]) = (m.OffBody[at + k], m.OffAt[at + k]);
        if (n == m.OffN[s])
            return false;
        m.OffN[s] = (byte)n;
        if (n == 0)
        {
            m.OffDef[s] = 0;
            m.OffAny--;
        }
        return true;
    }

    /// <summary>Server, each conveyor step for a body with a pile beside a Router: the pieces taken away leave it; the last one taken ends its Alarm.</summary>
    public static void Piles(ConstructWorld world, Construct c)
    {
        if (c.Logi is not { OffAny: > 0 } m || m.Stamp != c.StructStamp)
            return;
        var changed = false;
        for (var s = 0; s < m.RouterN; s++)
            if (m.OffN[s] > 0)
                changed |= PileLeft(world, m, s);
        if (changed)
            Refresh(c, server: true);
    }

    private static string OffText(byte why) => why == OffStore ? "no Piece Rack takes a store part (a rack holds pieces)" : "no Piece Rack on its network can take it";

    /// <summary>Could a plain rack on Router slot <paramref name="s"/>'s network, by a way that takes the piece, hold it once it has room?</summary>
    private static bool CouldWait(ConstructWorld world, Construct c, LogiMap m, int s, ConstructPartDef d)
    {
        var net = m.NodeNet[m.Routers[s]];
        for (var ds = 0; ds < m.DestN; ds++)
        {
            if (!m.DestStore[ds] || m.NodeNet[m.Dests[ds]] != net)
                continue;
            int rack = m.NodePart[m.Dests[ds]];
            if (world.StoreOf(c, rack) is not { } st || ConstructConveyor.RackCheck(c, rack, st, d) is not (0 or 4) || !StockTargets.Accepts(world, c, rack, st, d))
                continue;
            if (WayFrom(c, m, s, ds, d) == LogiReason.None && !m.ViaLift[s * LogiMap.MaxDests + ds]) // (a store only a lifter reaches is no place: overflow is never carried store to store, lifters phase 5)
                return true;
        }
        return false;
    }

    private static bool Stuck(Construct c, LogiMap m, int s, ref CRider r, byte flags0, ref bool changed)
    {
        if (((LogiFlags)r.Flags & LogiFlags.Stuck) == 0)
            r.Wait = 0;
        if (ReasonOf(r) is LogiReason.None or LogiReason.Closed)
            SetReason(ref r, LogiReason.NoStorage);
        r.Flags |= (byte)LogiFlags.Stuck;
        r.Dest = 0;
        r.Tag = 0;
        changed |= r.Flags != flags0;
        return false;
    }

    private static int LastOn(Construct c, int route)
    {
        for (var i = c.ConveyedCount - 1; i >= 0; i--)
            if (c.Conveyed[i].Route == route)
                return i;
        return 0;
    }

    // ---- What a Router shows ---------------------------------------------------------------------------------------------

    /// <summary>Which of a Router's ways (1 ahead, 2 and 3 the sides, in its port order) conveyor <paramref name="route"/> leaves by; 0 none.</summary>
    public static byte WayOf(Construct c, int route)
    {
        ref readonly var r = ref c.Routes[route];
        if (r.From >= c.PartCount)
            return 0;
        var n = 0;
        foreach (var np in c.DefOf(r.From).NamedPorts)
            if (np.Type == RouteType.Conveyor && np.Out)
            {
                n++;
                if (np.Byte == r.FromPort)
                    return (byte)Math.Min(n, 3);
            }
        return 0;
    }

    /// <summary>A piece crossed Router slot <paramref name="s"/> onto conveyor <paramref name="o"/>: its lamps and fence follow.</summary>
    private static void Shown(Construct c, LogiMap m, int s, int o, in CRider r)
    {
        var way = WayOf(c, o);
        var state = (byte)(((LogiFlags)r.Flags & LogiFlags.Storage) != 0 || r.Dest == 0 ? 2 : 1);
        if (m.ShowWay[s] != way)
        {
            m.ShowFrom[s] = m.ShowWay[s];
            m.ShowAt[s] = ConstructConveyor.Clock;
        }
        m.ShowWay[s] = way;
        m.ShowState[s] = state;
        m.ShowDef[s] = r.Def;
        m.ShowDest[s] = r.Dest;
        m.ShowTag[s] = r.Tag;
        m.ShowVersion++;
    }

    /// <summary>
    /// Either peer, after the riders changed: each Router's last choice from the riders still in it (a client hears no choice), and
    /// whether the lead piece at its input is stuck. The server also sets its Alarm (out 0) and Moving (out 1) outputs.
    /// </summary>
    public static void Refresh(Construct c, bool server)
    {
        var m = Map(c);
        if (m.RouterN == 0)
            return;
        Span<bool> stuck = stackalloc bool[LogiMap.MaxRouters];
        Span<ushort> stuckDef = stackalloc ushort[LogiMap.MaxRouters];
        Span<byte> reason = stackalloc byte[LogiMap.MaxRouters];
        Span<int> moving = stackalloc int[LogiMap.MaxNodes];
        stuck.Clear();
        moving[..m.NodeN].Clear();
        var prev = -1;
        for (var i = 0; i < c.ConveyedCount; i++)
        {
            ref readonly var r = ref c.Conveyed[i];
            if (r.Route >= c.RouteCount)
                continue;
            ref readonly var rt = ref c.Routes[r.Route];
            if (rt.To >= c.PartCount || rt.From >= c.PartCount)
                continue;
            var from = m.NodeOf[rt.From];
            if (from >= 0)
                moving[m.NodeNet[from]]++;
            var lead = r.Route != prev;
            prev = r.Route;
            var s = m.RouterSlot(rt.To);
            if (lead && s >= 0 && ((LogiFlags)r.Flags & LogiFlags.Stuck) != 0)
            {
                stuck[s] = true;
                stuckDef[s] = r.Def;
                reason[s] = (byte)ReasonOf(r);
            }
            // A piece still in a Router (its back on the input): the way it took is the Router's choice (what a client draws).
            if (!server && r.ViaPlus1 != 0 && m.RouterSlot(rt.From) is var via and >= 0)
            {
                var way = WayOf(c, r.Route);
                var state = (byte)(((LogiFlags)r.Flags & LogiFlags.Storage) != 0 || r.Dest == 0 ? 2 : 1);
                if (m.ShowWay[via] != way || m.ShowState[via] != state || m.ShowDef[via] != r.Def || m.ShowDest[via] != r.Dest)
                {
                    if (m.ShowWay[via] != way)
                    {
                        m.ShowFrom[via] = m.ShowWay[via];
                        m.ShowAt[via] = ConstructConveyor.Clock;
                    }
                    (m.ShowWay[via], m.ShowState[via], m.ShowDef[via], m.ShowDest[via], m.ShowTag[via]) = (way, state, r.Def, r.Dest, r.Tag);
                    m.ShowVersion++;
                }
            }
        }
        var any = false;
        for (var s = 0; s < m.RouterN; s++)
        {
            if (m.ShowStuck[s] != stuck[s] || stuck[s] && (m.ShowStuckDef[s] != stuckDef[s] || m.ShowReason[s] != reason[s]))
            {
                (m.ShowStuck[s], m.ShowStuckDef[s], m.ShowReason[s]) = (stuck[s], stuckDef[s], reason[s]);
                m.ShowVersion++;
            }
            if (!server || m.Turn[s])
                continue; // (a Turntable Tile has no Alarm or Moving)
            ref var p = ref c.Parts[m.NodePart[m.Routers[s]]];
            var alarm = stuck[s] || m.OffN[s] > 0 ? 1f : 0f;
            float move = moving[m.NodeNet[m.Routers[s]]];
            if (p.Out != alarm || p.Out1 != move)
            {
                p.Out = p.OutNext = alarm;
                p.Out1 = move;
                c.Wake();
            }
            any |= alarm != 0 || move != 0;
        }
        if (server)
            m.AnyOut = any;
    }

    /// <summary>Draw: a Router's shown way (0 none), its state (1 order, 2 storage), whether its input is stuck, and its fence's turn now (radians about its up).</summary>
    public static bool ShowOf(Construct c, int part, out byte way, out byte state, out bool stuck, out float fence)
    {
        way = state = 0;
        stuck = false;
        fence = 0;
        if (c.Logi is not { } m || m.Stamp != c.StructStamp)
            return false;
        var s = m.RouterSlot(part);
        if (s < 0)
            return false;
        (way, state, stuck) = (m.ShowWay[s], m.ShowState[s], m.ShowStuck[s] || c.Parts[part].Out > 0.5f); // (its Alarm: a client hears it as a signal, a set-off piece's too)
        var to = Angle(way);
        var t = (float)Math.Clamp((ConstructConveyor.Clock - m.ShowAt[s]) / 0.3, 0, 1);
        fence = Angle(m.ShowFrom[s]) + (to - Angle(m.ShowFrom[s])) * (t * t * (3 - 2 * t));
        return true;
    }

    private static float Angle(byte way) => way switch { 2 => MathF.PI / 4, 3 => -MathF.PI / 4, _ => 0 };

    // ---- Text (either peer, from what it heard) --------------------------------------------------------------------------

    /// <summary>The part a store handle belongs to on this body, or -1 (a look line: rare).</summary>
    public static int PartOfStore(Construct c, ushort handle)
    {
        if (handle == 0)
            return -1;
        for (var i = 0; i < c.PartCount; i++)
            if (c.Parts[i].Store == handle)
                return i;
        return -1;
    }

    public static string ReasonText(LogiReason why) => why switch
    {
        LogiReason.NoWay => "no way to it: a conveyor on the way is cut or missing",
        LogiReason.Narrow => "the way to it is too narrow for the piece",
        LogiReason.DestFull => "its destination is full",
        LogiReason.Closed => "its order closed",
        LogiReason.Loop => "going round: a Splitter keeps sending it back",
        LogiReason.NoStorage => "no Piece Rack on the network has room for it",
        _ => "",
    };

    /// <summary>"-> Crafting Terminal (order 3)", "-> storage: Piece Rack (overflow: its order closed)", "stuck: ..." for a rider; null when it has nothing.</summary>
    public static string? RiderNote(Construct c, in CRider r)
    {
        var f = (LogiFlags)r.Flags;
        if ((f & LogiFlags.Stuck) != 0)
            return "stuck: " + ReasonText(ReasonOf(r));
        if (r.Dest == 0)
            return null;
        var part = PartOfStore(c, r.Dest);
        var name = part >= 0 ? c.DefOf(part).Name : "a store";
        if ((f & LogiFlags.Storage) != 0)
            return $"-> storage: {name}" + ((f & LogiFlags.Overflow) != 0 && ReasonOf(r) != LogiReason.None ? $" ({ReasonText(ReasonOf(r))})" : "");
        return $"-> {name} (order {r.Tag})";
    }

    /// <summary>
    /// "held at North Gate: no way to it ..." when a piece of terminal <paramref name="t"/>'s order <paramref name="order"/> waits stuck at
    /// a Router (by its name, else its number: phase 4c); null when none does. Allocates only when one is held.
    /// </summary>
    public static string? HeldNote(Construct c, int t, ushort order)
    {
        for (var i = 0; i < c.ConveyedCount; i++)
        {
            ref readonly var r = ref c.Conveyed[i];
            if (((LogiFlags)r.Flags & LogiFlags.Stuck) == 0 || r.Tag != order || r.Route >= c.RouteCount || PartOfStore(c, r.Dest) != t)
                continue;
            return "held at " + ConstructLogisticsBoard.RouterLabel(c, c.Routes[r.Route].To) + ": " + ReasonText(ReasonOf(r));
        }
        return null;
    }

    /// <summary>A Router's look line: its last piece and where it went, the piece it holds and why, or its ways and destinations.</summary>
    public static string Look(ConstructWorld world, Construct c, int part)
    {
        var d = c.DefOf(part);
        var m = Map(c);
        var s = m.RouterSlot(part);
        if (!ConstructRecycler.Powered(world, c, part))
            return $"{d.Name}: no power - deals in turn like a Splitter";
        if (s < 0)
            return $"{d.Name}: not on a conveyor";
        if (m.ShowStuck[s])
            return $"{d.Name}: holding {PieceName(m.ShowStuckDef[s])} - stuck: {(m.OffN[s] >= LogiMap.PileMax ? $"{OffText(m.OffReason[s])}, and {m.OffN[s]} set off beside it already: take them away" : ReasonText((LogiReason)m.ShowReason[s]))}";
        if (m.OffN[s] > 0)
            return $"{d.Name}: ALARM - set {m.OffN[s]} off the line beside it, the last {PieceName(m.OffDef[s])}: {OffText(m.OffReason[s])} (take them away)";
        if (c.Parts[part].Out > 0.5f)
            return $"{d.Name}: ALARM - a piece waits here or was set off the line beside it"; // (a client hears only the Alarm: which, and why, is the server's)
        var net = m.NodeNet[m.Routers[s]];
        int ways = 0, dests = 0, stores = 0;
        for (var k = 0; k < c.RouteCount; k++)
            if (Usable(c, c.Routes[k]) && c.Routes[k].From == part)
                ways++;
        for (var ds = 0; ds < m.DestN; ds++)
            if (m.NodeNet[m.Dests[ds]] == net)
            {
                dests++;
                if (m.DestStore[ds])
                    stores++;
            }
        var idle = $"{ways} way{(ways == 1 ? "" : "s")} out, {dests} destination{(dests == 1 ? "" : "s")} ({stores} for storage)";
        if (m.ShowWay[s] == 0)
            return $"{d.Name}: {idle}";
        var to = PartOfStore(c, m.ShowDest[s]);
        var where = to < 0 ? "storage" : m.ShowState[s] == 2 ? $"storage: {c.DefOf(to).Name}" : $"{c.DefOf(to).Name} (order {m.ShowTag[s]})";
        return $"{d.Name}: last piece {PieceName(m.ShowDef[s])} -> {where} - {idle}";
    }

    private static string PieceName(ushort def) => ConstructParts.Get(def) is { } pd ? pd.IsExtrusion ? Extrusion.Label(pd.ExKey) : pd.Name : "a piece";
}

