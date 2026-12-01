using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>How a machine's spares stand for the tubes (sent to the clients for the Services map).</summary>
public enum TubeFeed : byte
{
    Full, // its spares are stocked: nothing asked
    Coming, // a tube carrier is on its way to it
    NoTube, // no tube reaches its hatch or its room's port
    NoStock, // no store on the tubes holds its spare
    Cut, // a store holds its spare, but every tube way from it is cut
}

/// <summary>
/// One tube carrier (phase B5 step 2; four-concepts neon/10 section 10.3: up to 3 kg in a 0.15 m canister at 6 m/s): never a body, only
/// where it is on the network's runs with a tube and the one part it carries. It is at node <see cref="Node"/>, or on run
/// <see cref="Edge"/> heading for <see cref="Next"/>, <see cref="T"/> of the way along it, bound for node <see cref="Goal"/>.
/// </summary>
public struct TubeCarrier
{
    public byte Node, Edge, Next, Goal;
    public float T;
    public ushort Item; // the part it carries (a catalogue part's id; saved by its name)
    public sbyte Stock; // the machine it is for (an index in ShipNetworkState.Spares), -1 none (its machine went: it is lost on arrival, logged)
    public bool Held; // waiting at Node: every tube way on to its goal is cut
}

/// <summary>A serviced machine's ready stock of spares (a Life Support Unit's filter cassettes) at its hatch, as the tubes see it.</summary>
public struct SpareStock
{
    public short Part; // the machine's part
    public byte Node; // the network node it is fed through (its hatch, or its room's port)
    public ushort Item; // the spare it keeps (Service.json "replace" "uses")
    public byte Spares; // spares in its rack, 0 to ShipTubes.MaxSpares
    public string Name; // "Life support unit FR 12", for the player's text
    public string El; // its design element's id: its spares and its carriers find it again by it when the list is built again
    public TubeFeed Feed; // server-worked, sent to the clients
    public TubeFeed Told; // server: the last state everyone aboard was told
}

/// <summary>
/// Ship logistics' second step (phase B5; four-concepts neon/10): pneumatic tubes keep a design's serviced machines in spares. A machine
/// whose service "replace" uses a part light enough for a tube (a Life Support Unit's Filter Cassette, 3 kg) keeps a small rack of them at
/// its hatch (<see cref="MaxSpares"/>), and asks when its spares and those on their way come to <see cref="AskAt"/> or fewer. The nearest
/// store on the uncut tubes holding one (a Storage bin, a locker, a shelf: any part store the ship's network fills) gives it up there and
/// then, and a carrier takes it along the tubes to the machine's hatch. A shell on its rounds fits the spares (Game/GameNetworkShells.cs):
/// a slot with a spare to hand is replaced to full, one without is only cleaned. A tube cut under a carrier loses it and its part; one
/// that finds every way on cut waits at its node until a splice. The rules are the game's (Game/GameShipTubes.cs); this holds the data,
/// the tube paths, the wire and the save. Nothing here allocates after <see cref="Build"/>; paths are found on the stack.
/// </summary>
public static class ShipTubes
{
    public const byte None = 0xFF;
    public const int Max = 6; // carriers a ship runs at once (neon/10: 6)
    public const float Speed = 6f; // m/s in a tube
    public const float MaxKg = 3f; // the heaviest part a tube takes
    public const int MaxSpares = 2, AskAt = 1; // a machine's rack of spares, and when it asks (neon/10: max 2, asks at 1)

    /// <summary>The part a serviced machine replaces its slots with, if a tube can carry it (null: none, or too heavy).</summary>
    public static ConstructPartDef? SpareOf(ConstructPartDef d) =>
        ServiceTable.Serviced(d) && ServiceTable.Current.MachineOf(d) is { Replace.Uses: { Length: > 0 } uses } && ConstructParts.Find(uses) is { } item && item.Mass <= MaxKg ? item : null;

    /// <summary>A part that holds parts the network can take from (a Storage bin, a locker, a shelf), or null.</summary>
    public static INetworkStore? StoreKind(ConstructPartDef d)
    {
        foreach (var k in ConstructBeacons.Kinds)
            if (k.Serves(d))
                return k;
        return null;
    }

    /// <summary>The body's machines with spares and the stores that may fill them (on a rebuild: indices are the parts'), its carriers kept or loaded from a save.</summary>
    public static void Build(Construct c, ShipNetworkState S)
    {
        var net = S.N;
        var stocks = new List<SpareStock>();
        var stores = new List<(short, byte)>();
        for (var i = 0; i < c.PartCount && i < short.MaxValue && i < S.PartLoad.Length; i++)
        {
            var node = S.PartLoad[i];
            if (node < 0)
                continue;
            var d = c.Parts[i].D;
            if (SpareOf(d) is { } item && DesignParts.ElementIdOf(d) is { } el)
                stocks.Add(new SpareStock { Part = (short)i, Node = (byte)node, Item = item.Id, Name = MachineName(S, d, node), El = el });
            else if (StoreKind(d) != null)
                stores.Add(((short)i, (byte)node));
        }
        if (stocks.Count > sbyte.MaxValue)
        {
            Console.WriteLine($"[tubes] construct {c.Id}: {stocks.Count} machines keep spares, past {sbyte.MaxValue}: the rest get none by tube");
            stocks.RemoveRange(sbyte.MaxValue, stocks.Count - sbyte.MaxValue);
        }
        var arr = stocks.ToArray();
        for (var k = 0; k < arr.Length; k++)
        {
            // Spares, feed and carriers follow a machine by its element, not its place in the list.
            var was = Array.FindIndex(S.Spares, s => s.El == arr[k].El);
            if (was >= 0)
                (arr[k].Spares, arr[k].Feed, arr[k].Told) = (S.Spares[was].Spares, S.Spares[was].Feed, S.Spares[was].Told);
        }
        foreach (var old in S.Spares)
            if (old.Spares > 0 && Array.FindIndex(arr, s => s.El == old.El) < 0)
                Console.WriteLine($"[tubes] construct {c.Id}: {old.Name} is gone from the ship, and the {old.Spares} spare(s) in its rack with it");
        for (var k = 0; k < S.TubeCount;)
        {
            ref var t = ref S.Tubes[k];
            var (nodes, edges) = (net.Nodes.Count, net.Edges.Count);
            if (t.Node < nodes && t.Goal < nodes && (t.Edge == None || t.Edge < edges && t.Next < nodes))
            {
                var el = t.Stock >= 0 && t.Stock < S.Spares.Length ? S.Spares[t.Stock].El : null;
                t.Stock = (sbyte)(el == null ? -1 : Array.FindIndex(arr, s => s.El == el));
                if (t.Stock >= 0)
                    t.Goal = arr[t.Stock].Node;
                k++;
                continue;
            }
            Console.WriteLine($"[tubes] construct {c.Id}: a tube carrier with a {ConstructParts.Def(t.Item)?.Name ?? "part"} is outside the ship's network as routed again: lost");
            S.Tubes[k] = S.Tubes[--S.TubeCount];
        }
        S.Spares = arr;
        S.TubeStores = [.. stores];
        S.TubesDirty = true;
        if (c.TubeLoad is { } saved)
        {
            c.TubeLoad = null;
            Load(S, saved);
        }
    }

    /// <summary>"Life support unit FR 12": the machine and where it is along the ship.</summary>
    private static string MachineName(ShipNetworkState S, ConstructPartDef d, int node)
    {
        var name = DesignParts.ShownName(d) ?? d.Name;
        var dash = name.LastIndexOf(" - ", StringComparison.Ordinal);
        if (dash >= 0)
            name = name[(dash + 3)..];
        return $"{name} FR {(S.D.Stacked ? S.N.Nodes[node].Y : S.N.Nodes[node].Z):0}";
    }

    // ---- The tubes ---------------------------------------------------------------------------------------------------------------

    /// <summary>Is run <paramref name="e"/> a tube a carrier can pass now (laid, and not cut)?</summary>
    public static bool Passes(ShipNetworkState S, int e) => S.N.Edges[e].HasTube && (S.EdgeCut[e] & ShipNetworkState.CutTube) == 0;

    /// <summary>Has node <paramref name="n"/> a tube laid to it at all (cut or not)?</summary>
    public static bool Tubed(ShipNetwork net, int n)
    {
        foreach (var e in net.Edges)
            if (e.HasTube && (e.A == n || e.B == n))
                return true;
        return false;
    }

    /// <summary>Shortest ways from node <paramref name="from"/> over uncut tubes: each node's distance in metres (float.MaxValue unreached).</summary>
    public static void Paths(ShipNetworkState S, int from, Span<float> dist)
    {
        var net = S.N;
        var n = net.Nodes.Count;
        dist[..n].Fill(float.MaxValue);
        Span<bool> done = stackalloc bool[ShipNetwork.MaxNodes];
        dist[from] = 0;
        for (var it = 0; it < n; it++)
        {
            var u = -1;
            var best = float.MaxValue;
            for (var k = 0; k < n; k++)
                if (!done[k] && dist[k] < best)
                    (best, u) = (dist[k], k);
            if (u < 0)
                break;
            done[u] = true;
            for (var k = 0; k < net.Edges.Count; k++)
            {
                var e = net.Edges[k];
                var v = e.A == u ? e.B : e.B == u ? e.A : -1;
                if (v < 0 || done[v] || !Passes(S, k))
                    continue;
                var d = best + e.Length;
                if (d < dist[v])
                    dist[v] = d;
            }
        }
    }

    /// <summary>The first run on the uncut tubes from node <paramref name="from"/> towards node <paramref name="goal"/> (-1: no way).</summary>
    private static int NextRun(ShipNetworkState S, int from, int goal)
    {
        Span<float> dist = stackalloc float[ShipNetwork.MaxNodes];
        Paths(S, goal, dist); // (the tubes go both ways: the distance to the goal from every node)
        if (dist[from] == float.MaxValue)
            return -1;
        var net = S.N;
        var (best, bestD) = (-1, float.MaxValue);
        for (var k = 0; k < net.Edges.Count; k++)
        {
            var e = net.Edges[k];
            var v = e.A == from ? e.B : e.B == from ? e.A : -1;
            if (v < 0 || !Passes(S, k) || dist[v] == float.MaxValue)
                continue;
            if (e.Length + dist[v] < bestD)
                (bestD, best) = (e.Length + dist[v], k);
        }
        return best;
    }

    /// <summary>What a carrier's ride came to this step.</summary>
    public enum Ride : byte { Riding, Arrived, Held, Lost }

    /// <summary>
    /// Sends carrier <paramref name="t"/> on towards its goal for <paramref name="seconds"/>: Arrived at it, Held at a node with every way on
    /// cut, Lost when the tube under it is cut.
    /// </summary>
    public static Ride Step(ShipNetworkState S, ref TubeCarrier t, float seconds)
    {
        var net = S.N;
        var left = seconds;
        for (var guard = 0; guard < ShipNetwork.MaxEdges * 2; guard++)
        {
            if (t.Edge == None)
            {
                if (t.Node == t.Goal)
                    return Ride.Arrived;
                if (left <= 1e-4f)
                    return Ride.Riding;
                var run = NextRun(S, t.Node, t.Goal);
                if (run < 0)
                {
                    t.Held = true;
                    return Ride.Held;
                }
                var e = net.Edges[run];
                (t.Edge, t.Next, t.T, t.Held) = ((byte)run, e.A == t.Node ? e.B : e.A, 0, false);
            }
            if (!Passes(S, t.Edge))
                return Ride.Lost;
            var len = MathF.Max(0.05f, net.Edges[t.Edge].Length);
            var go = Speed * left / len;
            if (t.T + go < 1)
            {
                t.T += go;
                return Ride.Riding;
            }
            left -= (1 - t.T) * len / Speed;
            (t.Node, t.Edge, t.Next, t.T) = (t.Next, None, None, 0);
        }
        return Ride.Riding;
    }

    /// <summary>Where carrier <paramref name="t"/> is in the ship's frame (a client's ahead by <paramref name="ahead"/> seconds on its run, capped at the run's end).</summary>
    public static System.Numerics.Vector3 Where(ShipNetworkState S, in TubeCarrier t, float ahead = 0)
    {
        var a = S.N.Nodes[t.Node];
        var pa = new System.Numerics.Vector3((float)a.X, (float)a.Y, (float)a.Z);
        if (t.Edge == None || t.Next >= S.N.Nodes.Count || t.Edge >= S.N.Edges.Count)
            return pa;
        var b = S.N.Nodes[t.Next];
        var tt = MathF.Min(1, t.T + (t.Held ? 0 : Speed * ahead / MathF.Max(0.05f, S.N.Edges[t.Edge].Length)));
        return System.Numerics.Vector3.Lerp(pa, new System.Numerics.Vector3((float)b.X, (float)b.Y, (float)b.Z), tt);
    }

    // ---- The wire ----------------------------------------------------------------------------------------------------------------

    public const int RefreshMs = 2000; // a body's carriers are sent again this often while any rides
    public const int IdleRefreshMs = 15000; // and this often while none does (joiners: the machines' spares)

    /// <summary>
    /// Server: a body's tube carriers and its machines' spares when they changed, or every few seconds (CBodyKind.Tubes: u16 body, u8
    /// carriers, each u8 node, run, next, goal, how far along (0..255), u8 bit 7 held | stock (127 none); then u8 machines, each u8 spares,
    /// u8 feed; protocol 544). False: nothing to send.
    /// </summary>
    public static bool Write(PacketWriter w, Construct c)
    {
        if (c.NetState is not { } S || S.Spares.Length == 0 && S.TubeCount == 0 && !S.TubesDirty)
            return false;
        var ms = Environment.TickCount64;
        if (!S.TubesDirty && ms - S.TubesSentAt < (S.TubeCount > 0 ? RefreshMs : IdleRefreshMs))
            return false;
        (S.TubesDirty, S.TubesSentAt) = (false, ms);
        w.Begin(Msg.CBody).U8((byte)CBodyKind.Tubes).U16(c.Id).U8((byte)S.TubeCount);
        for (var i = 0; i < S.TubeCount; i++)
        {
            ref var t = ref S.Tubes[i];
            w.U8(t.Node).U8(t.Edge).U8(t.Next).U8(t.Goal).U8((byte)Math.Clamp((int)(t.T * 255), 0, 255)).U8((byte)((t.Held ? 0x80 : 0) | (t.Stock < 0 ? 0x7F : t.Stock)));
        }
        var n = Math.Min(S.Spares.Length, 127);
        w.U8((byte)n);
        for (var k = 0; k < n; k++)
            w.U8(S.Spares[k].Spares).U8((byte)S.Spares[k].Feed);
        return true;
    }

    /// <summary>Client: a body's tube carriers and its machines' spares as the server has them (one outside this peer's network is left out, logged).</summary>
    public static void Read(ref PacketReader r, ConstructWorld world)
    {
        var id = r.U16();
        int n = r.U8();
        var S = world.Get(id)?.NetState;
        var nodes = S?.N.Nodes.Count ?? 0;
        var edges = S?.N.Edges.Count ?? 0;
        var bad = 0;
        var kept = 0;
        for (var i = 0; i < n; i++)
        {
            byte node = r.U8(), edge = r.U8(), next = r.U8(), goal = r.U8(), t = r.U8(), flags = r.U8();
            if (S == null || kept >= Max)
                continue;
            if (node >= nodes || goal >= nodes || (edge == None ? next != None : edge >= edges || next >= nodes))
            {
                bad++;
                continue;
            }
            var st = flags & 0x7F;
            S.Tubes[kept++] = new TubeCarrier { Node = node, Edge = edge, Next = next, Goal = goal, T = t / 255f, Held = (flags & 0x80) != 0, Stock = st >= S.Spares.Length ? (sbyte)-1 : (sbyte)st };
        }
        int g = r.U8();
        for (var k = 0; k < g; k++)
        {
            byte spares = r.U8(), feed = r.U8();
            if (S != null && k < S.Spares.Length && feed <= (byte)TubeFeed.Cut)
                (S.Spares[k].Spares, S.Spares[k].Feed) = (Math.Min(spares, (byte)MaxSpares), (TubeFeed)feed);
        }
        if (S != null)
            (S.TubeCount, S.TubesReadAt) = (kept, Environment.TickCount64);
        if (S == null)
            Console.WriteLine($"[net] dropped body {id}'s tube carriers: no such body or no network here");
        else if (bad > 0 || g != S.Spares.Length)
            Console.WriteLine($"[net] body {id}: {bad} tube carrier(s) outside this peer's network ({nodes} nodes, {edges} runs) left out; {g} machines' spares sent, {S.Spares.Length} here");
    }

    // ---- The save ----------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The bytes a save keeps: each machine's spares (by its element) and the carriers riding with their parts (by name), so a save neither
    /// makes nor loses a spare. Null when there is nothing to keep.
    /// </summary>
    public static byte[]? SaveBytes(Construct c)
    {
        if (c.NetState is not { } S)
            return c.TubeLoad;
        var any = S.TubeCount > 0;
        foreach (var s in S.Spares)
            any |= s.Spares > 0;
        if (!any)
            return null;
        var n = Math.Min(S.Spares.Length, 255);
        var w = new PacketWriter(3 + n * 257 + S.TubeCount * (8 + 2 * 256)); // (U8 never grows the buffer: room for the longest names)
        w.U8(1).U8((byte)n);
        for (var k = 0; k < n; k++)
            w.Str(S.Spares[k].El).U8(S.Spares[k].Spares);
        w.U8((byte)S.TubeCount);
        for (var i = 0; i < S.TubeCount; i++)
        {
            ref var t = ref S.Tubes[i];
            w.U8(t.Node).U8(t.Edge).U8(t.Next).U8(t.Goal).F32(t.T).Str(ConstructParts.Def(t.Item)?.Name ?? "").Str(t.Stock >= 0 && t.Stock < S.Spares.Length ? S.Spares[t.Stock].El : "");
        }
        return w.Span.ToArray();
    }

    /// <summary>A server's save read: the spares and the carriers, kept until the body's caches are built.</summary>
    public static void LoadLater(Construct c, byte[] bytes)
    {
        c.TubeLoad = bytes;
        if (c.NetState != null)
            ShipNetworkState.Build(c);
    }

    private static void Load(ShipNetworkState S, byte[] bytes)
    {
        try
        {
            var r = new PacketReader(bytes);
            if (bytes.Length < 3 || r.U8() != 1)
            {
                Console.WriteLine($"[tubes] a saved ship's spares and tube carriers don't read ({bytes.Length} bytes): left out");
                return;
            }
            int n = r.U8();
            for (var k = 0; k < n; k++)
            {
                var el = r.Str();
                var spares = r.U8();
                var at = Array.FindIndex(S.Spares, s => s.El == el);
                if (at >= 0)
                    S.Spares[at].Spares = Math.Min(spares, (byte)MaxSpares);
                else if (spares > 0)
                    Console.WriteLine($"[tubes] {spares} saved spare(s) for a machine ({el}) this ship no longer has: lost");
            }
            int m = r.U8();
            var (nodes, edges) = (S.N.Nodes.Count, S.N.Edges.Count);
            var kept = 0;
            for (var i = 0; i < m; i++)
            {
                var t = new TubeCarrier { Node = r.U8(), Edge = r.U8(), Next = r.U8(), Goal = r.U8(), T = r.F32() };
                var item = ConstructParts.Find(r.Str());
                var el = r.Str();
                t.Stock = (sbyte)Array.FindIndex(S.Spares, s => s.El == el);
                if (item == null || kept >= Max || t.Node >= nodes || t.Goal >= nodes || (t.Edge == None ? t.Next != None : t.Edge >= edges || t.Next >= nodes))
                {
                    Console.WriteLine($"[tubes] a saved tube carrier ({item?.Name ?? "an unknown part"}) is outside this ship's network: lost");
                    continue;
                }
                t.Item = item.Id;
                if (t.Stock >= 0)
                    t.Goal = S.Spares[t.Stock].Node;
                S.Tubes[kept++] = t;
            }
            S.TubeCount = kept;
            S.TubesDirty = true;
        }
        catch (MalformedPacketException e)
        {
            Console.WriteLine($"[tubes] a saved ship's spares and tube carriers are cut short ({bytes.Length} bytes): {e.Message}");
        }
    }
}

public sealed partial class ShipNetworkState
{
    public SpareStock[] Spares = []; // the design's machines that keep spares the tubes bring (ShipTubes.Build)
    public (short Part, byte Node)[] TubeStores = []; // the part stores on the ship fed through the network (a store when it holds a spare)
    public readonly TubeCarrier[] Tubes = new TubeCarrier[ShipTubes.Max];
    public int TubeCount;
    public bool TubesDirty; // server: a carrier's run, node or hold, or a machine's spares or feed, changed since last sent
    public long TubesSentAt, TubesReadAt; // server: last sent; client: last heard
}

public sealed partial class Construct
{
    public byte[]? TubeLoad; // server: its spares and tube carriers from a save, until its caches are built (ShipTubes.cs)
}
