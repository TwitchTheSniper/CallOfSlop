using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>What an autonomous Service Shell in a design's service network is doing (phase B4, four-concepts neon/09 section 9.3).</summary>
public enum NetShellTask : byte
{
    Docked, // in its nook's Micro pod (charging)
    ToFault, // walking to a cut run
    Splicing, // at the cut, splicing (ShipNetworkState.SpliceSeconds)
    ToHatch, // walking to a hatch whose machine's Tune is low (rounds)
    Servicing, // at the hatch, servicing (NetShells.ServiceSeconds)
    Returning, // walking home to its nook
    Linked, // a player at the Engineer's panel drives it (B4 part 3: Game/GameNetworkDrive.cs)
}

/// <summary>
/// One autonomous Service Shell as a dot on the network (neon/09 section 9.4): never a body or a mover, only where it is on a run and what it
/// is doing, stepped once a second by the server (Game/GameNetworkShells.cs). A shell is at node <see cref="Node"/>, or on run
/// <see cref="Edge"/> heading for <see cref="Next"/>, <see cref="T"/> of the way along it.
/// </summary>
public struct NetShellDot
{
    public byte Nook; // its home nook's node
    public byte Node; // the node it is at, or last left
    public byte Edge; // the run it is on (NetShells.None: at Node)
    public byte Next; // the node it is walking to along Edge
    public float T; // 0..1 along Edge from Node to Next
    public NetShellTask Task;
    public byte Goal; // the node it is walking to (its job's)
    public short Target; // its job's run (a fault) or part (a hatch's machine); -1 none
    public float WorkLeft; // seconds left at a job, or waiting at a flap valve's lock
    public byte Driver; // the player id + 1 who drives it (linked, or splicing for them), 0 none
}

/// <summary>
/// The autonomous Service Shells of a design body (phase B4 part 1; neon/09 sections 9.3 and 9.4): where they are as dots on its service
/// network and how they walk it. The rules of who sends them and what they do are the game's (Game/GameNetworkShells.cs). A ship carries
/// <see cref="NetworkSpec.Shells"/> of them (the designer's count), or one a nook when the design doesn't say, at most <see cref="Max"/>.
/// Nothing here allocates after <see cref="Build"/>; paths are found on the stack.
/// </summary>
public static partial class NetShells
{
    public const byte None = 0xFF;
    public const int Max = 8;
    public const float WalkSpeed = 2f, RailSpeed = 3f; // m/s in a duct or crawlway, clipped onto a rail tote
    public const float LockSeconds = 3f; // through a flap valve's lock (the shells cross bulkheads only so)
    public const float ServiceSeconds = 5f; // a hatch's round: its machine's Tune back to 100
    public const int RoundsBelow = 70; // a machine whose Tune is under this is on the rounds

    /// <summary>The body's shells, docked at its nooks (a rebuild of the same network keeps them where they are).</summary>
    public static void Build(ShipNetworkState S)
    {
        var net = S.N;
        Span<byte> nooks = stackalloc byte[Max];
        var nookCount = 0;
        foreach (var n in net.Nodes)
            if (n.Kind == NetNodeKind.Nook && nookCount < Max)
                nooks[nookCount++] = n.Id;
        if (nookCount == 0)
        {
            S.DotCount = 0;
            return;
        }
        var want = Math.Min(Max, S.D.Network?.Shells is > 0 and var s ? s : nookCount);
        if (S.DotCount == want)
            return;
        for (var i = S.DotCount; i < want; i++)
        {
            var home = nooks[i % nookCount];
            S.Dots[i] = new NetShellDot { Nook = home, Node = home, Edge = None, Next = None, Goal = home, Target = -1 };
        }
        S.DotCount = want;
    }

    /// <summary>How fast a shell goes along run <paramref name="e"/>.</summary>
    public static float Speed(NetEdge e) => e.HasRail ? RailSpeed : WalkSpeed;

    /// <summary>
    /// Shortest walks from node <paramref name="from"/> over every run (a cut run's cables are cut, not its floor): each node's distance in
    /// metres (float.MaxValue unreached) and the node before it on the way.
    /// </summary>
    public static void Paths(ShipNetwork net, int from, Span<float> dist, Span<byte> prev)
    {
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
            foreach (var e in net.Edges)
            {
                var v = e.A == u ? e.B : e.B == u ? e.A : -1;
                if (v < 0 || done[v])
                    continue;
                var d = best + e.Length + (net.Nodes[v].Kind == NetNodeKind.FlapValve ? LockSeconds * WalkSpeed : 0); // (a lock costs its wait)
                if (d < dist[v])
                    (dist[v], prev[v]) = (d, (byte)u);
            }
        }
    }

    /// <summary>The first node on the way from <paramref name="from"/> to <paramref name="goal"/> (None: no way, or already there).</summary>
    public static byte NextHop(ShipNetwork net, int from, int goal)
    {
        if (from == goal)
            return None;
        Span<float> dist = stackalloc float[ShipNetwork.MaxNodes];
        Span<byte> prev = stackalloc byte[ShipNetwork.MaxNodes];
        Paths(net, goal, dist, prev); // (from the goal: prev of a node is its next step towards the goal)
        return dist[from] == float.MaxValue ? None : prev[from];
    }

    /// <summary>The run joining nodes <paramref name="a"/> and <paramref name="b"/>, or -1.</summary>
    public static int EdgeBetween(ShipNetwork net, int a, int b)
    {
        foreach (var e in net.Edges)
            if (e.A == a && e.B == b || e.A == b && e.B == a)
                return e.Id;
        return -1;
    }

    /// <summary>
    /// Walks dot <paramref name="d"/> towards its <see cref="NetShellDot.Goal"/> for <paramref name="seconds"/>. True when it stands at its goal
    /// (or can get no nearer: its goal is cut off from it).
    /// </summary>
    public static bool Walk(ShipNetwork net, ref NetShellDot d, float seconds)
    {
        var left = seconds;
        for (var guard = 0; guard < ShipNetwork.MaxEdges && left > 1e-4f; guard++)
        {
            if (d.WorkLeft > 0)
            {
                var wait = MathF.Min(d.WorkLeft, left); // (in a flap valve's lock)
                d.WorkLeft -= wait;
                left -= wait;
                continue;
            }
            if (d.Edge == None)
            {
                if (d.Node == d.Goal)
                    return true;
                var hop = NextHop(net, d.Node, d.Goal);
                if (hop == None || EdgeBetween(net, d.Node, hop) is not (var e and >= 0))
                    return true; // (no way there: it stays)
                (d.Edge, d.Next, d.T) = ((byte)e, hop, 0);
            }
            var run = net.Edges[d.Edge];
            var go = Speed(run) * left / MathF.Max(0.05f, run.Length);
            if (d.T + go < 1)
            {
                d.T += go;
                return false;
            }
            left -= (1 - d.T) * MathF.Max(0.05f, run.Length) / Speed(run);
            (d.Node, d.Edge, d.Next, d.T) = (d.Next, None, None, 0);
            if (net.Nodes[d.Node].Kind == NetNodeKind.FlapValve)
                d.WorkLeft = LockSeconds;
        }
        return d.Edge == None && d.Node == d.Goal;
    }
}

public static partial class NetShells
{
    public const int RefreshMs = 5000; // a body's shells are sent again this often while any is out (lost packets)
    public const int IdleRefreshMs = 15000; // and this often while all are docked (joiners: the rounds and the operator)

    /// <summary>
    /// Server: a body's shells when they changed, or every few seconds while one is out (CBodyKind.NetShells: u16 body, u8 n, u8 flags (1: rounds
    /// on, 2: an operator), the operator's name when there is one, then each shell: u8 nook, node, run, next, how far along (0..255), task, driver (player id + 1, 0 none); protocol 530).
    /// False: nothing to send.
    /// </summary>
    public static bool Write(PacketWriter w, Construct c)
    {
        if (c.NetState is not { DotCount: > 0 } S)
            return false;
        var ms = Environment.TickCount64;
        if (!S.DotsDirty && ms - S.DotsSentAt < (Out(S) ? RefreshMs : IdleRefreshMs))
            return false;
        (S.DotsDirty, S.DotsSentAt) = (false, ms);
        w.Begin(Msg.CBody).U8((byte)CBodyKind.NetShells).U16(c.Id).U8((byte)S.DotCount).U8((byte)((S.AutoRounds ? 1 : 0) | (S.Operator != null ? 2 : 0)));
        if (S.Operator != null)
            w.Str(S.Operator);
        for (var i = 0; i < S.DotCount; i++)
        {
            ref var d = ref S.Dots[i];
            w.U8(d.Nook).U8(d.Node).U8(d.Edge).U8(d.Next).U8((byte)Math.Clamp((int)(d.T * 255), 0, 255)).U8((byte)d.Task).U8(d.Driver);
        }
        return true;
    }

    private static bool Out(ShipNetworkState S)
    {
        for (var i = 0; i < S.DotCount; i++)
            if (S.Dots[i].Task != NetShellTask.Docked)
                return true;
        return false;
    }

    /// <summary>Client: a body's shells as the server has them (a body whose network doesn't match keeps its own).</summary>
    public static void Read(ref PacketReader r, ConstructWorld world)
    {
        var id = r.U16();
        int n = r.U8();
        var flags = r.U8();
        var op = (flags & 2) != 0 ? r.Text(64) : null;
        var S = world.Get(id)?.NetState;
        var fits = S != null && n <= Max;
        if (fits)
            (S!.AutoRounds, S.Operator, S.DotCount) = ((flags & 1) != 0, op, n);
        if (!fits)
            Console.WriteLine($"[net] dropped body {id}'s service shells: {(S == null ? "no such body or no network here" : $"{n} shells, over {Max}")}");
        var nodes = S?.N.Nodes.Count ?? 0;
        var bad = 0;
        var edges = S?.N.Edges.Count ?? 0;
        for (var i = 0; i < n; i++)
        {
            byte nook = r.U8(), node = r.U8(), edge = r.U8(), next = r.U8(), t = r.U8(), task = r.U8(), driver = r.U8();
            if (!fits || i >= Max)
                continue;
            var ok = nook < nodes && node < nodes && (edge == None ? next == None : edge < edges && next < nodes) && task <= (byte)NetShellTask.Linked;
            if (!ok)
                bad++;
            S!.Dots[i] = ok ? new NetShellDot { Nook = nook, Node = node, Edge = edge, Next = next, T = t / 255f, Task = (NetShellTask)task, Goal = node, Target = -1, Driver = driver }
                : new NetShellDot { Nook = 0, Node = 0, Edge = None, Next = None, Goal = 0, Target = -1 };
        }
        if (bad > 0)
            Console.WriteLine($"[net] body {id}: {bad} service shell(s) outside this peer's network ({nodes} nodes, {edges} runs), put at node 0");
    }
}

public sealed partial class ShipNetworkState
{
    public bool DotsDirty; // server: a shell's task, node or run changed since last sent
    public long DotsSentAt;
    public readonly NetShellDot[] Dots = new NetShellDot[NetShells.Max];
    public int DotCount;
    public bool AutoRounds = true; // the shells go round the hatches whose machines' Tune is low (on the Engineer's panel: B4 part 2)
    public string? Operator; // server: the crew member running the shells now, or null (none free: they stay docked)
}
