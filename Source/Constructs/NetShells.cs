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
}

/// <summary>
/// The autonomous Service Shells of a design body (phase B4 part 1; neon/09 sections 9.3 and 9.4): where they are as dots on its service
/// network and how they walk it. The rules of who sends them and what they do are the game's (Game/GameNetworkShells.cs). A ship carries
/// <see cref="NetworkSpec.Shells"/> of them (the designer's count), or one a nook when the design doesn't say, at most <see cref="Max"/>.
/// Nothing here allocates after <see cref="Build"/>; paths are found on the stack.
/// </summary>
public static class NetShells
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

public sealed partial class ShipNetworkState
{
    public readonly NetShellDot[] Dots = new NetShellDot[NetShells.Max];
    public int DotCount;
    public bool AutoRounds = true; // the shells go round the hatches whose machines' Tune is low (on the Engineer's panel: B4 part 2)
    public string? Operator; // server: the crew member running the shells now, or null (none free: they stay docked)
}
