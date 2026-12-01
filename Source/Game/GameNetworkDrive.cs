using System.Numerics;
using Brutal.RakNetApi;

namespace CallOfSlop;

/// <summary>
/// A player drives a Service Shell through a design's service network (phase B4 part 3; four-concepts neon/09 section 9.2). From the
/// Services map at an Engineer's panel, LINK wakes a shell (<see cref="CActKind.NetworkLink"/>); the player's body stays standing at the
/// panel and their view rides the shell along the runs (App/Program.SandboxNetDrive.cs). The shell is still a dot on the network, never a
/// body: the client walks it by the network's own rule and tells the server where it is a few times a second (<see cref="CActKind.NetworkDrive"/>),
/// which takes only a step to the same run or the next one. F at a cut run splices it (<see cref="ShipNetworkState.SpliceSeconds"/>).
/// The link drops when the player leaves the panel (more than <see cref="NetLinkDrift"/> m), is hurt, leaves the ship or the game, or
/// unlinks (Esc, the Services map's link key); the shell then walks home.
/// </summary>
public sealed partial class Game
{
    public const float NetLinkDrift = 2f; // m the body may move from where it linked
    public const float NetDriveSlack = 4f; // m along the runs a driven shell's reported place may be past what its pace allows (and the client's from the server's)
    public const byte NetLinkAny = 254, NetUnlink = 255; // NetworkLink's dot: the server's pick, or let go

    private struct NetLinkRec
    {
        public ushort Body;
        public byte Dot;
        public Vector3 At; // where the body stood, in the ship's frame
        public int Health;
        public long MovedAt; // ms (Environment.TickCount64) of the last place taken
    }

    private readonly NetLinkRec[] _netLink = new NetLinkRec[256];

    // ---- Client (or the host) ---------------------------------------------------------------------------------------------------

    /// <summary>Ask to link to a shell of <paramref name="body"/> from its Engineer's panel <paramref name="part"/> (<see cref="NetLinkAny"/>, or <see cref="NetUnlink"/> to let go).</summary>
    public void NetworkLinkSend(ushort body, ushort part, byte dot)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.NetworkLink).U16(body).U16(part).U8(dot);
        SpawnActSend(w);
    }

    /// <summary>Where the driven shell is now (op 1: splice the cut run here).</summary>
    public void NetworkDriveSend(ushort body, byte dot, byte node, byte edge, byte next, float t, byte op)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.NetworkDrive).U16(body).U8(dot).U8(node).U8(edge).U8(next).U8((byte)Math.Clamp((int)(t * 255), 0, 255)).U8(op);
        SpawnActSend(w);
    }

    // ---- Server -----------------------------------------------------------------------------------------------------------------

    /// <summary>Server, <see cref="CActKind.NetworkLink"/>.</summary>
    private string? NetworkLinkAct(Player p, ushort body, ushort part, byte want)
    {
        NetUnlinkAll(p, want == NetUnlink ? "You let go of the service shell. It walks home." : null);
        if (want == NetUnlink)
            return null;
        if (Constructs.Get(body) is not { NetState: { DotCount: > 0 } S } c)
            return "that ship has no service shells";
        if (!p.Alive || p.InShell)
            return "you can't link from here";
        if (ShipAir.Aboard(p, SandboxHands.Hand(p.Id)) != body)
            return "you're not aboard that ship";
        if (part >= c.PartCount || !DesignParts.IsEngineersPanel(c.DefOf(part)))
            return "link from the Engineer's panel";
        if (Vector3.Distance(ConstructRender.PartCentre(c, part), p.Position + new Vector3(0, 1, 0)) > ConstructBuild.UseReach + 3)
            return "too far from the Engineer's panel";
        var pick = -1;
        if (want < S.DotCount && S.Dots[want].Driver == 0)
            pick = want;
        for (var i = 0; i < S.DotCount && pick < 0; i++)
            if (S.Dots[i] is { Driver: 0, Task: NetShellTask.Docked })
                pick = i;
        for (var i = 0; i < S.DotCount && pick < 0; i++)
            if (S.Dots[i] is { Driver: 0, Task: not (NetShellTask.Splicing or NetShellTask.Servicing) })
                pick = i;
        if (pick < 0)
            return "every service shell is busy";
        ref var d = ref S.Dots[pick];
        (d.Task, d.Driver, d.Target, d.WorkLeft, d.Goal) = (NetShellTask.Linked, (byte)(p.Id + 1), -1, 0, d.Node);
        S.DotsDirty = true;
        _netLink[p.Id] = new NetLinkRec { Body = body, Dot = (byte)pick, At = c.ToLocal(p.Position), Health = p.Health, MovedAt = Environment.TickCount64 };
        SandboxHands.Notices.Add((p.Id, $"Linked to service shell {pick + 1}. W/S: along the run (look the way you want at a junction). F: splice a cut. Esc: let go."));
        Constructs.Events.Add($"construct {body}: {p.Name} links to service shell {pick + 1}");
        return null;
    }

    /// <summary>Server, <see cref="CActKind.NetworkDrive"/>: the driven shell's new place, or a splice.</summary>
    private string? NetworkDriveAct(Player p, ushort body, byte dot, byte node, byte edge, byte next, byte t, byte op)
    {
        if (Constructs.Get(body) is not { NetState: { } S } c || dot >= S.DotCount || S.Dots[dot].Driver != p.Id + 1)
            return null; // (a late message after the link dropped: nothing to say)
        ref var d = ref S.Dots[dot];
        var net = S.N;
        if (op == 1)
            return NetDriveSplice(c, S, ref d, p);
        if (d.Task != NetShellTask.Linked)
            return null; // (splicing: it stays)
        var nodes = net.Nodes.Count;
        if (node >= nodes || (edge == NetShells.None ? next != NetShells.None : edge >= net.Edges.Count || next >= nodes || NetShells.EdgeBetween(net, node, next) != edge))
            return "the service shell lost its way";
        // (no further along the runs than its pace allows since the last place, a flap valve's lock counted as the walk it costs: NetShells.Paths)
        var ms = Environment.TickCount64;
        ref var rec = ref _netLink[p.Id];
        var room = NetDriveSlack + NetShells.RailSpeed * Math.Min(1f, (ms - rec.MovedAt) / 1000f) + (d.Edge < net.Edges.Count ? net.Edges[d.Edge].Length : 0) + (edge < net.Edges.Count ? net.Edges[edge].Length : 0)
            + (net.Nodes[node].Kind == ShipDesigner.NetNodeKind.FlapValve || next < net.Nodes.Count && net.Nodes[next].Kind == ShipDesigner.NetNodeKind.FlapValve ? NetShells.LockSeconds * NetShells.WalkSpeed : 0); // (Paths counts a lock it walks into; the wait is after)
        Span<float> dist = stackalloc float[ShipDesigner.ShipNetwork.MaxNodes];
        Span<byte> prev = stackalloc byte[ShipDesigner.ShipNetwork.MaxNodes];
        NetShells.Paths(net, d.Node, dist, prev);
        if (MathF.Min(dist[node], edge != NetShells.None ? dist[next] : float.MaxValue) > room)
            return null; // (too far at once: kept where it was, and the client goes back to it: Program.NetDriveResync)
        rec.MovedAt = ms;
        if (node != d.Node || edge != d.Edge)
            S.DotsDirty = true;
        (d.Node, d.Edge, d.Next, d.T, d.Goal) = (node, edge, next, t / 255f, node);
        return null;
    }

    /// <summary>F in the ducts: the cut run the shell is on or stands at the end of is spliced.</summary>
    private string? NetDriveSplice(Construct c, ShipNetworkState S, ref NetShellDot d, Player p)
    {
        if (d.Task != NetShellTask.Linked)
            return "the shell is busy";
        var cut = d.Edge != NetShells.None && S.EdgeCut[d.Edge] != 0 ? d.Edge : -1;
        for (var k = 0; k < S.N.Edges.Count && cut < 0; k++)
            if (S.EdgeCut[k] != 0 && (S.N.Edges[k].A == d.Node || S.N.Edges[k].B == d.Node) && (d.Edge == NetShells.None || d.T < 0.15f))
                cut = k;
        if (cut < 0)
            return "nothing cut here: the cut runs are red on the Services map";
        (d.Task, d.Target, d.WorkLeft) = (NetShellTask.Splicing, (short)cut, ShipNetworkState.SpliceSeconds);
        S.DotsDirty = true;
        SandboxHands.Notices.Add((p.Id, $"Splicing {ShipNetworkState.What(S, cut)} ({ShipNetworkState.SpliceSeconds:0} s)..."));
        return null;
    }

    /// <summary>Server, once a second (<see cref="NetShellStep"/>): a driven shell keeps its link while its player stays at the panel, unhurt.</summary>
    private void NetLinkKeep(Construct c, ref NetShellDot d, int index)
    {
        var id = d.Driver - 1;
        string? why = null;
        if (!Players.TryGetValue((byte)id, out var p) || _netLink[id].Body != c.Id || _netLink[id].Dot != index)
            why = "";
        else if (!p.Alive || p.Health < _netLink[id].Health)
            why = "The link dropped: you were hurt. The shell walks home.";
        else if (ShipAir.Aboard(p, SandboxHands.Hand(p.Id)) != c.Id || Vector3.Distance(c.ToLocal(p.Position), _netLink[id].At) > NetLinkDrift)
            why = "The link dropped: you left the Engineer's panel. The shell walks home.";
        if (why == null)
            return;
        NetShellHome(ref d);
        if (c.NetState is { } S)
            S.DotsDirty = true;
        if (p != null)
        {
            _netLink[id] = default;
            if (why.Length > 0)
                SandboxHands.Notices.Add((p.Id, why));
        }
    }

    /// <summary>Server: every shell this player drives lets go (<paramref name="why"/> said to them when one did).</summary>
    private void NetUnlinkAll(Player p, string? why)
    {
        ref var rec = ref _netLink[p.Id];
        if (rec.Body != 0 && Constructs.Get(rec.Body) is { NetState: { } S } && rec.Dot < S.DotCount && S.Dots[rec.Dot].Driver == p.Id + 1)
        {
            NetShellHome(ref S.Dots[rec.Dot]);
            S.DotsDirty = true;
            if (why != null)
                SandboxHands.Notices.Add((p.Id, why));
        }
        rec = default;
    }
}
