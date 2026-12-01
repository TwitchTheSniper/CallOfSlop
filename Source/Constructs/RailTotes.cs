using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>What a rail tote is doing (phase B5, four-concepts neon/10 section 10.3).</summary>
public enum ToteTask : byte
{
    Out, // loaded at its store's landing, riding the rails to a gun's
    Back, // going home to its store's landing (with what the gun had no room for)
}

/// <summary>How a design gun's ammo store stands for the rails (sent to the clients for the Services map).</summary>
public enum GunFeed : byte
{
    Full, // over half full: nothing asked
    Coming, // a tote is on its way to it
    NoRail, // no rail comes within a hoist's reach of it: it is filled by hand or not at all
    NoStock, // no store on the rails holds ammo
    Cut, // a store holds ammo, but every rail way from it is cut
}

/// <summary>
/// One rail tote (neon/10 section 10.3: 20 kg at 3 m/s, hanging from the keel's port-side rail): never a body, only where it is on the
/// network's runs with a rail and what it carries. A tote is at node <see cref="Node"/>, or on run <see cref="Edge"/> heading for
/// <see cref="Next"/>, <see cref="T"/> of the way along it.
/// </summary>
public struct RailTote
{
    public byte Node, Edge, Next; // as a shell's dot (NetShellDot)
    public float T;
    public RailSpot Goal; // where it rides to: a gun's landing (Out), its store's (Back)
    public RailSpot Home; // its store's landing
    public byte Units; // bulk ammo aboard (ConstructAmmo.RoundsPerUnit rounds each)
    public ToteTask Task;
    public bool Held; // waiting at Node: every rail way on to its goal is cut
    public sbyte Gun; // the gun store it serves (an index in ShipNetworkState.Guns), -1 none
    public short From; // server: the store part it was loaded from (it puts back there what the gun didn't take), -1 none
}

/// <summary>A place along a rail: run <see cref="Edge"/>, <see cref="T"/> of the way from its A end to its B (where a hoist or a drop meets it).</summary>
public struct RailSpot
{
    public byte Edge; // RailTotes.None: none
    public float T;

    public readonly bool Some => Edge != RailTotes.None;
    public static readonly RailSpot No = new() { Edge = RailTotes.None };
}

/// <summary>A design gun's hidden ammo store (DesignParts.Systems.cs "ammo", DesignParts.Turrets.cs "sockammo") as the rails see it.</summary>
public struct GunStore
{
    public short Part; // its part
    public RailSpot Landing; // where its hoist meets a rail (none: no rail within reach)
    public string Name; // "PDC socket FR 39", for the player's text
    public string El; // its design element's id: a tote finds its gun again by it when the list is built again
    public GunFeed Feed; // server-worked, sent to the clients
    public GunFeed Told; // server: the last state everyone aboard was told
}

/// <summary>
/// Ship logistics' first step (phase B5; four-concepts neon/10): rail totes keep a design's guns fed. Each gun's hidden ammo store (an Ammo
/// Box welded to the gun, or a module socket's Ammo Container) is a consumer; any bin on the ship that holds bulk ammo (a Storage bin in the
/// hold, a player's Materials Bin) is a store. Both meet the rails at a landing: the place on a rail nearest them within
/// <see cref="HoistReach"/> (a hoist or a drop the last few metres). When a gun's store falls under half, a tote is loaded at the nearest
/// store the rails reach (the ammo leaves the bin then: nothing is made or lost by magic), rides the uncut rails at <see cref="Speed"/>, fills
/// the gun's store and goes home with whatever the gun had no room for. A rail cut under a tote loses it and its load; a tote that finds
/// every way on cut waits at its node until one is spliced. The rules are the game's (Game/GameRailTotes.cs); this holds the data, the
/// rail paths, the wire and the save. Nothing here allocates after <see cref="Build"/>; paths are found on the stack.
/// </summary>
public static partial class RailTotes
{
    public const byte None = 0xFF;
    public const int Max = 3; // totes a ship runs at once (neon/10: 3)
    public const float Speed = 3f; // m/s on a rail
    public const int Units = 20; // a tote's load of bulk ammo: 20 kg, 200 rounds
    public const float HoistReach = 4.5f; // m from a gun's or a store's part to the rail it lands on
    public const float AskBelow = 0.5f; // a gun's store asks for a tote under this share of full

    /// <summary>The body's gun stores and the stores that may feed them (on a rebuild: indices are the parts'), its totes kept or loaded from a save.</summary>
    public static void Build(Construct c, ShipNetworkState S)
    {
        var net = S.N;
        var any = net.Edges.Exists(e => e.HasRail);
        var guns = new List<GunStore>();
        var stores = new List<(short, RailSpot)>();
        for (var i = 0; i < c.PartCount && i < short.MaxValue; i++)
        {
            var d = c.Parts[i].D;
            var el = DesignParts.ElementIdOf(d);
            var gun = el != null && el.EndsWith(".ammo", StringComparison.Ordinal) && ConstructAmmo.IsSource(d);
            if (!gun && !d.IsBin)
                continue;
            var land = any ? Landing(net, c.Parts[i].Pos + (d.BoundsMin + d.BoundsMax) * 0.5f) : RailSpot.No;
            if (gun)
                guns.Add(new GunStore { Part = (short)i, Landing = land, Name = GunName(S, el!), El = el! });
            else if (land.Some)
                stores.Add(((short)i, land));
        }
        if (guns.Count > sbyte.MaxValue)
            guns.RemoveRange(sbyte.MaxValue, guns.Count - sbyte.MaxValue);
        for (var k = 0; k < S.ToteCount;)
        {
            ref var t = ref S.Totes[k];
            var (nodes, edges) = (net.Nodes.Count, net.Edges.Count);
            if (t.Node < nodes && t.Goal.Edge < edges && t.Home.Edge < edges && (t.Edge == None || t.Edge < edges && t.Next < nodes))
            {
                k++;
                continue;
            }
            Console.WriteLine($"[totes] construct {c.Id}: a rail tote with {t.Units * ConstructAmmo.RoundsPerUnit} rounds is outside the ship's network as routed again: lost");
            S.Totes[k] = S.Totes[--S.ToteCount];
            S.TotesDirty = true;
        }
        var arr = guns.ToArray();
        var same = S.Guns.Length == arr.Length;
        for (var k = 0; same && k < arr.Length; k++)
            same = S.Guns[k].Part == arr[k].Part;
        if (same)
            for (var k = 0; k < arr.Length; k++)
                (arr[k].Feed, arr[k].Told) = (S.Guns[k].Feed, S.Guns[k].Told);
        else
            for (var k = 0; k < S.ToteCount; k++)
            {
                // A tote follows its gun by its element, not its place in the list; one whose gun went turns for home.
                ref var t = ref S.Totes[k];
                var was = t.Gun >= 0 && t.Gun < S.Guns.Length ? S.Guns[t.Gun].El : null;
                t.Gun = (sbyte)(was == null ? -1 : Array.FindIndex(arr, g => g.El == was));
                if (t.Task == ToteTask.Out && (t.Gun < 0 || !arr[t.Gun].Landing.Some))
                    (t.Gun, t.Task, t.Goal) = (-1, ToteTask.Back, t.Home);
                else if (t.Task == ToteTask.Out)
                    t.Goal = arr[t.Gun].Landing;
                if (t.Edge != None)
                    Orient(S, ref t);
                S.TotesDirty = true;
            }
        S.Guns = arr;
        S.ToteStores = [.. stores];
        if (c.ToteLoad is { } saved)
        {
            c.ToteLoad = null;
            Load(S, saved);
        }
    }

    /// <summary>The place on a rail nearest <paramref name="p"/> (the ship's frame) within <see cref="HoistReach"/>, or none.</summary>
    public static RailSpot Landing(ShipNetwork net, Vector3 p)
    {
        var best = RailSpot.No;
        var bd = HoistReach;
        foreach (var e in net.Edges)
        {
            if (!e.HasRail)
                continue;
            var (a, b) = (P(net, e.A), P(net, e.B));
            var ab = b - a;
            var l2 = ab.LengthSquared();
            var t = l2 < 1e-8f ? 0 : Math.Clamp(Vector3.Dot(p - a, ab) / l2, 0, 1);
            var dd = Vector3.Distance(p, a + ab * t);
            if (dd < bd)
                (bd, best) = (dd, new RailSpot { Edge = e.Id, T = t });
        }
        return best;
    }

    private static Vector3 P(ShipNetwork net, int n) => new((float)net.Nodes[n].X, (float)net.Nodes[n].Y, (float)net.Nodes[n].Z);

    /// <summary>A spot's place in the ship's frame.</summary>
    public static Vector3 At(ShipNetwork net, RailSpot s) => Vector3.Lerp(P(net, net.Edges[s.Edge].A), P(net, net.Edges[s.Edge].B), s.T);

    /// <summary>"PDC socket FR 39": the gun's piece and where it is along the ship.</summary>
    private static string GunName(ShipNetworkState S, string el)
    {
        var v = 0;
        var k = 1;
        for (; k < el.Length && char.IsAsciiDigit(el[k]); k++)
            v = v * 10 + (el[k] - '0');
        if (el.Length < 2 || el[0] != 'p' || k == 1 || v >= S.D.Pieces.Count)
            return "a gun";
        var p = S.D.Pieces[v];
        var fit = p.Fit.Length > 0 ? p.Fit : p.Module.Length > 0 ? p.Module : p.Kind;
        foreach (var (at, _) in DesignScene.Spots(S.D, p))
            return $"{fit} FR {(S.D.Stacked ? at[1] : at[2]):0}";
        return fit;
    }

    // ---- The rails ---------------------------------------------------------------------------------------------------------------

    /// <summary>Is run <paramref name="e"/> a rail a tote can ride now (laid, and not cut)?</summary>
    public static bool Rides(ShipNetworkState S, int e) => S.N.Edges[e].HasRail && (S.EdgeCut[e] & ShipNetworkState.CutRail) == 0;

    /// <summary>Shortest rides from node <paramref name="from"/> over uncut rails: each node's distance in metres (float.MaxValue unreached) and the node before it.</summary>
    public static void Paths(ShipNetworkState S, int from, Span<float> dist, Span<byte> prev)
    {
        var net = S.N;
        var n = net.Nodes.Count;
        dist[..n].Fill(float.MaxValue);
        prev[..n].Fill(None);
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
                if (v < 0 || done[v] || !Rides(S, k))
                    continue;
                var d = best + e.Length;
                if (d < dist[v])
                    (dist[v], prev[v]) = (d, (byte)u);
            }
        }
    }

    /// <summary>
    /// The ride from the ends of spot <paramref name="from"/>'s run (its A's paths in <paramref name="distA"/>, its B's in
    /// <paramref name="distB"/>) to spot <paramref name="to"/>, in metres over uncut rails (float.MaxValue: none).
    /// </summary>
    public static float SpotDist(ShipNetworkState S, RailSpot from, ReadOnlySpan<float> distA, ReadOnlySpan<float> distB, RailSpot to)
    {
        if (!Rides(S, from.Edge) || !Rides(S, to.Edge))
            return float.MaxValue;
        var (ef, et) = (S.N.Edges[from.Edge], S.N.Edges[to.Edge]);
        if (from.Edge == to.Edge)
            return MathF.Abs(from.T - to.T) * ef.Length;
        var best = float.MaxValue;
        for (var side = 0; side < 2; side++)
        {
            var dist = side == 0 ? distA : distB;
            var off = (side == 0 ? from.T : 1 - from.T) * ef.Length;
            if (dist[et.A] < float.MaxValue)
                best = MathF.Min(best, off + dist[et.A] + to.T * et.Length);
            if (dist[et.B] < float.MaxValue)
                best = MathF.Min(best, off + dist[et.B] + (1 - to.T) * et.Length);
        }
        return best;
    }

    /// <summary>
    /// A tote on a run turned to whichever way along it is the shorter ride to its goal (a tote just loaded at its store's landing, or just
    /// unloaded at a gun's, stands part way along a run).
    /// </summary>
    public static void Orient(ShipNetworkState S, ref RailTote t)
    {
        if (t.Edge == None || t.Edge == t.Goal.Edge || !Rides(S, t.Edge) || !t.Goal.Some)
            return;
        Span<float> dist = stackalloc float[ShipNetwork.MaxNodes];
        Span<byte> prev = stackalloc byte[ShipNetwork.MaxNodes];
        var e = S.N.Edges[t.Edge];
        var g = S.N.Edges[t.Goal.Edge];
        var gt = t.Goal.T;
        Paths(S, t.Next, dist, prev);
        var on = Via(dist, g, gt) + (1 - t.T) * e.Length;
        Paths(S, t.Node, dist, prev);
        var back = Via(dist, g, gt) + t.T * e.Length;
        if (back < on)
            (t.Node, t.Next, t.T) = (t.Next, t.Node, 1 - t.T);
    }

    /// <summary>The ride from the nodes measured in <paramref name="d"/> onto run <paramref name="g"/> at <paramref name="gt"/> (float.MaxValue: none).</summary>
    private static float Via(ReadOnlySpan<float> d, NetEdge g, float gt) =>
        MathF.Min(d[g.A] == float.MaxValue ? float.MaxValue : d[g.A] + gt * g.Length, d[g.B] == float.MaxValue ? float.MaxValue : d[g.B] + (1 - gt) * g.Length);

    /// <summary>The first node on the uncut rails from node <paramref name="from"/> to spot <paramref name="goal"/>'s run (None: no way).</summary>
    private static byte NextHop(ShipNetworkState S, int from, RailSpot goal)
    {
        if (!Rides(S, goal.Edge))
            return None;
        Span<float> dist = stackalloc float[ShipNetwork.MaxNodes];
        Span<byte> prev = stackalloc byte[ShipNetwork.MaxNodes];
        Paths(S, from, dist, prev);
        var g = S.N.Edges[goal.Edge];
        float viaA = dist[g.A] == float.MaxValue ? float.MaxValue : dist[g.A] + goal.T * g.Length, viaB = dist[g.B] == float.MaxValue ? float.MaxValue : dist[g.B] + (1 - goal.T) * g.Length;
        if (viaA == float.MaxValue && viaB == float.MaxValue)
            return None;
        int end = viaA <= viaB ? g.A : g.B;
        for (var guard = 0; guard < ShipNetwork.MaxNodes && prev[end] != None && prev[end] != from; guard++)
            end = prev[end];
        return (byte)end;
    }

    /// <summary>What a tote's ride came to this step.</summary>
    public enum Ride : byte { Riding, Arrived, Held, Lost }

    /// <summary>
    /// Rides tote <paramref name="t"/> towards its goal for <paramref name="seconds"/>: Arrived at it, Held at a node with every way on cut,
    /// Lost when the rail under it is cut.
    /// </summary>
    public static Ride Step(ShipNetworkState S, ref RailTote t, float seconds)
    {
        var net = S.N;
        var left = seconds;
        if (!t.Goal.Some)
            return Ride.Held;
        for (var guard = 0; guard < ShipNetwork.MaxEdges * 2 && left > 1e-4f; guard++)
        {
            if (t.Edge == None)
            {
                var g = net.Edges[t.Goal.Edge];
                if ((g.A == t.Node || g.B == t.Node) && Rides(S, t.Goal.Edge))
                    (t.Edge, t.Next, t.T, t.Held) = (t.Goal.Edge, g.A == t.Node ? g.B : g.A, 0, false); // (onto the goal's own run)
                else
                {
                    var hop = NextHop(S, t.Node, t.Goal);
                    if (hop == None || NetShells.EdgeBetween(net, t.Node, hop) is not (var e and >= 0))
                    {
                        t.Held = true;
                        return Ride.Held;
                    }
                    (t.Edge, t.Next, t.T, t.Held) = ((byte)e, hop, 0, false);
                }
            }
            if (!Rides(S, t.Edge))
                return Ride.Lost;
            var run = net.Edges[t.Edge];
            var len = MathF.Max(0.05f, run.Length);
            var stop = 1f;
            if (t.Edge == t.Goal.Edge)
            {
                stop = run.A == t.Node ? t.Goal.T : 1 - t.Goal.T; // (how far along the way it rides the goal is)
                if (t.T > stop + 1e-4f)
                    (t.Node, t.Next, t.T, stop) = (t.Next, t.Node, 1 - t.T, 1 - stop); // (past it: back the other way)
            }
            var go = Speed * left / len;
            if (t.T + go < stop)
            {
                t.T += go;
                return Ride.Riding;
            }
            left -= (stop - t.T) * len / Speed;
            t.T = stop;
            if (t.Edge == t.Goal.Edge)
                return Ride.Arrived;
            (t.Node, t.Edge, t.Next, t.T) = (t.Next, None, None, 0);
        }
        return Ride.Riding;
    }

    /// <summary>Where tote <paramref name="t"/> is in the ship's frame (a client's ahead by <paramref name="ahead"/> seconds on its run, capped at the run's end).</summary>
    public static Vector3 Where(ShipNetworkState S, in RailTote t, float ahead = 0)
    {
        var a = S.N.Nodes[t.Node];
        var pa = new Vector3((float)a.X, (float)a.Y, (float)a.Z);
        if (t.Edge == None || t.Next >= S.N.Nodes.Count || t.Edge >= S.N.Edges.Count)
            return pa;
        var b = S.N.Nodes[t.Next];
        var tt = MathF.Min(1, t.T + (t.Held ? 0 : Speed * ahead / MathF.Max(0.05f, S.N.Edges[t.Edge].Length)));
        return Vector3.Lerp(pa, new Vector3((float)b.X, (float)b.Y, (float)b.Z), tt);
    }

    // ---- The wire ----------------------------------------------------------------------------------------------------------------

    public const int RefreshMs = 2000; // a body's totes are sent again this often while any rides (lost packets, the clients' guesses)
    public const int IdleRefreshMs = 15000; // and this often while none does (joiners: the guns' feed)

    /// <summary>
    /// Server: a body's totes and its guns' feed when they changed, or every few seconds (CBodyKind.Totes: u16 body, u8 totes, each u8 node,
    /// run, next, how far along (0..255), units, task (bit 7: held), gun (255 none); then u8 guns, a feed byte each; protocol 533). False: nothing to send.
    /// </summary>
    public static bool Write(PacketWriter w, Construct c)
    {
        if (c.NetState is not { } S || S.Guns.Length == 0 && S.ToteCount == 0 && !S.TotesDirty)
            return false;
        var ms = Environment.TickCount64;
        if (!S.TotesDirty && ms - S.TotesSentAt < (S.ToteCount > 0 ? RefreshMs : IdleRefreshMs))
            return false;
        (S.TotesDirty, S.TotesSentAt) = (false, ms);
        w.Begin(Msg.CBody).U8((byte)CBodyKind.Totes).U16(c.Id).U8((byte)S.ToteCount);
        for (var i = 0; i < S.ToteCount; i++)
        {
            ref var t = ref S.Totes[i];
            w.U8(t.Node).U8(t.Edge).U8(t.Next).U8((byte)Math.Clamp((int)(t.T * 255), 0, 255)).U8(t.Units).U8((byte)((byte)t.Task | (t.Held ? 0x80 : 0))).U8(t.Gun < 0 ? None : (byte)t.Gun);
        }
        var n = Math.Min(S.Guns.Length, 255);
        w.U8((byte)n);
        for (var k = 0; k < n; k++)
            w.U8((byte)S.Guns[k].Feed);
        return true;
    }

    /// <summary>Client: a body's totes and its guns' feed as the server has them (one outside this peer's network is put at its home, logged).</summary>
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
            byte node = r.U8(), edge = r.U8(), next = r.U8(), t = r.U8(), units = r.U8(), task = r.U8(), gun = r.U8();
            if (S == null || kept >= Max)
                continue;
            var ok = node < nodes && (edge == None ? next == None : edge < edges && next < nodes) && (task & 0x7F) <= (byte)ToteTask.Back;
            if (!ok)
            {
                bad++;
                continue;
            }
            S.Totes[kept++] = new RailTote
            {
                Node = node, Edge = edge, Next = next, T = t / 255f, Units = units, Task = (ToteTask)(task & 0x7F), Held = (task & 0x80) != 0,
                Gun = gun == None || gun >= S.Guns.Length ? (sbyte)-1 : (sbyte)gun, Goal = RailSpot.No, Home = RailSpot.No, From = -1,
            };
        }
        int g = r.U8();
        for (var k = 0; k < g; k++)
        {
            var f = r.U8();
            if (S != null && k < S.Guns.Length && f <= (byte)GunFeed.Cut)
                S.Guns[k].Feed = (GunFeed)f;
        }
        if (S != null)
            (S.ToteCount, S.TotesReadAt) = (kept, Environment.TickCount64);
        if (S == null)
            Console.WriteLine($"[net] dropped body {id}'s rail totes: no such body or no network here");
        else if (bad > 0 || g != S.Guns.Length)
            Console.WriteLine($"[net] body {id}: {bad} rail tote(s) outside this peer's network ({nodes} nodes, {edges} runs) left out; {g} gun stores sent, {S.Guns.Length} here");
    }

    // ---- The save ----------------------------------------------------------------------------------------------------------------

    private const int ToteBytes = 22; // a saved tote: node, run, next, T, goal (run, T), home (run, T), units, task, gun, from

    /// <summary>The bytes a save keeps (the totes riding, with their loads, so a save never makes or loses ammo), or null when none rides.</summary>
    public static byte[]? SaveBytes(Construct c)
    {
        if (c.NetState is not { ToteCount: > 0 } S)
            return c.ToteLoad;
        var w = new PacketWriter(2 + S.ToteCount * ToteBytes);
        w.U8(1).U8((byte)S.ToteCount);
        for (var i = 0; i < S.ToteCount; i++)
        {
            ref var t = ref S.Totes[i];
            w.U8(t.Node).U8(t.Edge).U8(t.Next).F32(t.T).U8(t.Goal.Edge).F32(t.Goal.T).U8(t.Home.Edge).F32(t.Home.T).U8(t.Units).U8((byte)t.Task).U8(t.Gun < 0 ? None : (byte)t.Gun).U16((ushort)t.From);
        }
        return w.Span.ToArray();
    }

    /// <summary>A server's save read: the totes, kept until the body's caches are built.</summary>
    public static void LoadLater(Construct c, byte[] bytes)
    {
        c.ToteLoad = bytes;
        if (c.NetState != null)
            ShipNetworkState.Build(c);
    }

    private static void Load(ShipNetworkState S, byte[] bytes)
    {
        var r = new PacketReader(bytes);
        if (bytes.Length < 2 || r.U8() != 1)
        {
            Console.WriteLine($"[totes] a saved ship's rail totes don't read ({bytes.Length} bytes): left out");
            return;
        }
        int n = r.U8();
        var (nodes, edges) = (S.N.Nodes.Count, S.N.Edges.Count);
        var kept = 0;
        for (var i = 0; i < n && bytes.Length - 2 >= (i + 1) * ToteBytes; i++)
        {
            var t = new RailTote { Node = r.U8(), Edge = r.U8(), Next = r.U8(), T = r.F32(), Goal = new RailSpot { Edge = r.U8(), T = r.F32() }, Home = new RailSpot { Edge = r.U8(), T = r.F32() }, Units = r.U8(), Task = (ToteTask)r.U8() };
            var gun = r.U8();
            t.From = (short)r.U16();
            t.Gun = gun == None || gun >= S.Guns.Length ? (sbyte)-1 : (sbyte)gun;
            if (kept >= Max || t.Node >= nodes || t.Goal.Edge >= edges || t.Home.Edge >= edges || (t.Edge == None ? t.Next != None : t.Edge >= edges || t.Next >= nodes) || t.Task > ToteTask.Back)
            {
                Console.WriteLine($"[totes] a saved rail tote with {t.Units * ConstructAmmo.RoundsPerUnit} rounds is outside this ship's network: lost");
                continue;
            }
            S.Totes[kept++] = t;
        }
        S.ToteCount = kept;
        S.TotesDirty = true;
    }
}

public sealed partial class ShipNetworkState
{
    public GunStore[] Guns = []; // the design's guns' hidden ammo stores (RailTotes.Build)
    public (short Part, RailSpot Landing)[] ToteStores = []; // the bins on the ship that meet the rails (a store when it holds ammo)
    public readonly RailTote[] Totes = new RailTote[RailTotes.Max];
    public int ToteCount;
    public bool TotesDirty; // server: a tote's run, node or task, or a gun's feed, changed since last sent
    public long TotesSentAt, TotesReadAt; // server: last sent; client: last heard
}

public sealed partial class Construct
{
    public byte[]? ToteLoad; // server: its rail totes from a save, until its caches are built (RailTotes.cs)
}
