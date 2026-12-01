using System.Numerics;
using Brutal.GlfwApi;
using Brutal.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Driving a Service Shell through a design's service network on this PC (phase B4 part 3; Game/GameNetworkDrive.cs has the rules). The
/// body stays standing at the Engineer's panel with its inputs off; the view rides the shell along the runs, a little over the duct's floor,
/// with a headlamp. W and S go along the run the shell is on, the way the view faces it; at a node, W takes the run that lies nearest the
/// look. A flap valve's lock holds it <see cref="NetShells.LockSeconds"/>. F splices a cut run it is on (or at the end of). The look line
/// names the nearest cut and which way the next run to it lies (a way-mark), or the way home to the nook. Esc, being hit or the server
/// letting go ends it. The shell walks by the network's own rule here and the server is told where it is a few times a second.
/// </summary>
public static partial class Program
{
    private const float NetDriveEyeUp = 0.15f, NetDriveSendEvery = 0.2f, NetDriveLamp = 3.5f;

    private static bool _nsdWanted, _nsdOn;
    private static double _nsdWantedAt, _nsdSentAt, _nsdWayAt;
    private static ushort _nsdBody;
    private static Game? _nsdGame; // (the game it was linked in: another game's body of the same id is not it)
    private static byte _nsdDot, _nsdNode, _nsdEdge = NetShells.None, _nsdNext = NetShells.None;
    private static float _nsdT, _nsdYaw, _nsdPitch, _nsdLock;
    private static int _nsdHealth;
    private static (byte Node, byte Edge, byte Next, byte T) _nsdSent;
    private static bool _wsNetStood; // (the window tool's "netlink" stood the host at the panel once)
    private static double _nsdAutoUntil; // (the window tool's "netdrive": drive towards the way-mark until then)
    private static string _nsdText = "";
    private static (int Node, int Edge, int Way, int Metres, int Busy, int Lock) _nsdTextKey = (-1, -1, -1, -1, -1, -1);
    private static int _nsdWayNode = -1, _nsdWayEdge = -1;
    private static float _nsdWayMetres;

    /// <summary>Is this PC's player driving a Service Shell now?</summary>
    public static bool NetDriveOn => _nsdOn;

    /// <summary>Ask the server to link to a shell from Engineer's panel <paramref name="part"/> of <paramref name="body"/>.</summary>
    private static void NetDriveAsk(Game g, ushort body, int part)
    {
        if (part < 0)
            return;
        g.NetworkLinkSend(body, (ushort)part, Game.NetLinkAny);
        (_nsdWanted, _nsdWantedAt, _nsdBody, _nsdGame) = (true, Glfw.Time, body, g);
    }

    /// <summary>Ends the drive here (and tells the server, when <paramref name="send"/>).</summary>
    private static void NetDriveLeave(bool send)
    {
        if (send && (_nsdOn || _nsdWanted) && _game is { SandboxOn: true } g)
            g.NetworkLinkSend(_nsdBody, 0, Game.NetUnlink);
        _nsdWanted = _nsdOn = false;
        _nsdAutoUntil = 0;
    }

    /// <summary>The body's buttons while it drives a shell: none.</summary>
    private static Buttons NetDriveButtons(Buttons b) => _nsdOn ? default : b;

    /// <summary>The mouse turns the shell's view (in the ship's frame), not the body.</summary>
    private static bool NetDriveMouse(double2 delta)
    {
        if (!_nsdOn)
            return false;
        _nsdYaw = World.WrapAngle(_nsdYaw + (float)delta.X * 0.0025f * _settings.Sensitivity);
        _nsdPitch = Math.Clamp(_nsdPitch - (float)delta.Y * 0.0025f * _settings.Sensitivity * (_settings.InvertY ? -1 : 1), -1.5f, 1.5f);
        return true;
    }

    /// <summary>Server's dot for this player, or -1.</summary>
    private static int NetDriveDot(ShipNetworkState S, byte me)
    {
        for (var i = 0; i < S.DotCount; i++)
            if (S.Dots[i].Driver == me + 1 && S.Dots[i].Task is NetShellTask.Linked or NetShellTask.Splicing)
                return i;
        return -1;
    }

    private static Vector3 NetNodeAt(ShipNetwork net, int n) => new((float)net.Nodes[n].X, (float)net.Nodes[n].Y, (float)net.Nodes[n].Z);

    /// <summary>Where the shell is, in the ship's frame.</summary>
    private static Vector3 NetDriveLocal(ShipNetwork net) =>
        _nsdEdge == NetShells.None || _nsdNext >= net.Nodes.Count ? NetNodeAt(net, _nsdNode) : Vector3.Lerp(NetNodeAt(net, _nsdNode), NetNodeAt(net, _nsdNext), _nsdT);

    /// <summary>Each Sandbox frame with the mouse captured: starting (once the server says so), moving, F, the look line and ending. True: it has the keys.</summary>
    private static bool NetDriveFrame(Game g, Player me, double now)
    {
        if (!_nsdOn && !_nsdWanted)
            return false;
        if (g != _nsdGame)
        {
            NetDriveLeave(send: false);
            return false;
        }
        var c = g.Constructs.Get(_nsdBody);
        if (c?.NetState is not { } S || !me.Alive)
        {
            NetDriveLeave(send: c != null);
            return false;
        }
        var dot = NetDriveDot(S, me.Id);
        if (_nsdWanted && !_nsdOn)
        {
            if (dot < 0)
            {
                if (now - _nsdWantedAt > 3)
                    _nsdWanted = false; // (refused: the server said why)
                return false;
            }
            ref var sd = ref S.Dots[dot];
            (_nsdOn, _nsdDot, _nsdNode, _nsdEdge, _nsdNext, _nsdT, _nsdLock, _nsdHealth) = (true, (byte)dot, sd.Node, sd.Edge, sd.Next, sd.T, 0, me.Health);
            var look = Vector3.Transform(g.LookDir(g.LookYaw, g.LookPitch), Quaternion.Conjugate(c.Rot));
            (_nsdYaw, _nsdPitch) = (MathF.Atan2(look.X, -look.Z), 0);
            _nsdSent = (sd.Node, sd.Edge, sd.Next, (byte)(sd.T * 255));
            _nsdTextKey = (-1, -1, -1, -1, -1, -1);
            _nsdWayAt = 0;
        }
        if (dot != _nsdDot || me.Health < _nsdHealth)
        {
            NetDriveLeave(send: dot == _nsdDot); // (the server let go, or a hit: it lets go too)
            return false;
        }
        if (Pressed(GameAction.Interact))
        {
            g.NetworkDriveSend(_nsdBody, _nsdDot, _nsdNode, _nsdEdge, _nsdNext, _nsdT, 0); // (where it is first, so the splice is the cut here)
            g.NetworkDriveSend(_nsdBody, _nsdDot, _nsdNode, _nsdEdge, _nsdNext, _nsdT, 1);
        }
        var net = S.N;
        var busy = S.Dots[_nsdDot].Task == NetShellTask.Splicing;
        var dt = (float)FrameDt;
        if (now - _nsdWayAt > 0.25)
        {
            _nsdWayAt = now;
            NetDriveWay(S);
            NetDriveResync(S);
        }
        var auto = now < _nsdAutoUntil;
        if (auto && _nsdWayNode >= 0)
        {
            var to = NetNodeAt(net, _nsdWayNode) - NetDriveLocal(net);
            if (to.LengthSquared() > 1e-4f)
            {
                to = Vector3.Normalize(to);
                (_nsdYaw, _nsdPitch) = (MathF.Atan2(to.X, -to.Z), MathF.Asin(Math.Clamp(to.Y, -1, 1)));
            }
        }
        if (_nsdLock > 0)
            _nsdLock = MathF.Max(0, _nsdLock - dt); // (in a flap valve's lock)
        else if (!busy && (Down(GameAction.MoveForward) || Down(GameAction.MoveBack) || auto && _nsdWayNode >= 0))
            NetDriveMove(net, Down(GameAction.MoveBack) && !auto ? -1 : 1, dt);
        var now5 = (_nsdNode, _nsdEdge, _nsdNext, (byte)(_nsdT * 255));
        if (now5 != _nsdSent && now - _nsdSentAt >= NetDriveSendEvery || (_nsdNode, _nsdEdge) != (_nsdSent.Node, _nsdSent.Edge) && now - _nsdSentAt >= 0.05)
        {
            _nsdSent = now5;
            _nsdSentAt = now;
            g.NetworkDriveSend(_nsdBody, _nsdDot, _nsdNode, _nsdEdge, _nsdNext, _nsdT, 0);
        }
        g.SandboxLookText = NetDriveText(S, busy);
        return true;
    }

    private const float NetStub = 0.3f; // m: a run this short is stepped through, not faced

    /// <summary>The run from node <paramref name="at"/> that lies nearest <paramref name="dir"/> (better than <paramref name="best"/>), its far node kept.</summary>
    private static void NetDrivePick(ShipNetwork net, int at, Vector3 dir, ref float best, ref int from)
    {
        var here = NetNodeAt(net, at);
        foreach (var e in net.Edges)
        {
            var other = e.A == at ? e.B : e.B == at ? e.A : -1;
            if (other < 0)
                continue;
            var way = NetNodeAt(net, other) - here;
            if (way.LengthSquared() < NetStub * NetStub)
                continue;
            var dd = Vector3.Dot(Vector3.Normalize(way), dir);
            if (dd > best)
                (best, from, _nsdEdge, _nsdNext, _nsdT) = (dd, at, e.Id, (byte)other, 0);
        }
    }

    /// <summary>One frame's walk: along the run the view faces (<paramref name="sign"/> -1: away from it), or onto the run at a node that lies nearest the look.</summary>
    private static void NetDriveMove(ShipNetwork net, int sign, float dt)
    {
        var dir = World.Forward(_nsdYaw, _nsdPitch) * sign; // (the ship's frame)
        if (_nsdEdge == NetShells.None)
        {
            // (from this node, or one a short stub away: a nook's pod sits on its junction)
            var best = 0.35f;
            var from = (int)_nsdNode;
            foreach (var stub in net.Edges)
            {
                var s = stub.A == _nsdNode ? stub.B : stub.B == _nsdNode ? stub.A : -1;
                if (s >= 0 && Vector3.DistanceSquared(NetNodeAt(net, s), NetNodeAt(net, _nsdNode)) < NetStub * NetStub)
                    NetDrivePick(net, s, dir, ref best, ref from);
            }
            NetDrivePick(net, _nsdNode, dir, ref best, ref from);
            _nsdNode = (byte)from;
            if (_nsdEdge == NetShells.None)
                return; // (no run that way: the look line says to face one)
        }
        var run = net.Edges[_nsdEdge];
        var a = NetNodeAt(net, _nsdNode);
        var along = NetNodeAt(net, _nsdNext) - a;
        var len = MathF.Max(0.05f, run.Length);
        var fwd = Vector3.Dot(along, dir) >= 0 ? 1 : -1;
        _nsdT += fwd * NetShells.Speed(run) * dt / len;
        if (_nsdT >= 1)
        {
            (_nsdNode, _nsdEdge, _nsdNext, _nsdT) = (_nsdNext, NetShells.None, NetShells.None, 0);
            if (net.Nodes[_nsdNode].Kind == NetNodeKind.FlapValve)
                _nsdLock = NetShells.LockSeconds;
        }
        else if (_nsdT <= 0)
            (_nsdEdge, _nsdNext, _nsdT) = (NetShells.None, NetShells.None, 0);
    }

    /// <summary>
    /// The server refused a step (a hitch crossed too much at once): when its dot is more than a few metres along the runs from this one, this one
    /// goes back to it, so the two never drift apart for good.
    /// </summary>
    private static void NetDriveResync(ShipNetworkState S)
    {
        ref var sd = ref S.Dots[_nsdDot];
        if (sd.Task != NetShellTask.Linked || sd.Node >= S.N.Nodes.Count)
            return;
        Span<float> dist = stackalloc float[ShipNetwork.MaxNodes];
        Span<byte> prev = stackalloc byte[ShipNetwork.MaxNodes];
        NetShells.Paths(S.N, sd.Node, dist, prev);
        var room = Game.NetDriveSlack + NetShells.LockSeconds * NetShells.WalkSpeed + (sd.Edge < S.N.Edges.Count ? S.N.Edges[sd.Edge].Length : 0) + (_nsdEdge < S.N.Edges.Count ? S.N.Edges[_nsdEdge].Length : 0);
        if (MathF.Min(dist[_nsdNode], _nsdEdge != NetShells.None ? dist[_nsdNext] : float.MaxValue) <= room)
            return;
        (_nsdNode, _nsdEdge, _nsdNext, _nsdT) = (sd.Node, sd.Edge, sd.Next, sd.T);
        _nsdSent = (sd.Node, sd.Edge, sd.Next, (byte)(sd.T * 255));
    }

    /// <summary>The way-mark: the nearest cut run (else the shell's nook), how far, and the next node on the way there.</summary>
    private static void NetDriveWay(ShipNetworkState S)
    {
        var net = S.N;
        Span<float> dist = stackalloc float[ShipNetwork.MaxNodes];
        Span<byte> prev = stackalloc byte[ShipNetwork.MaxNodes];
        int from = _nsdEdge != NetShells.None && _nsdT > 0.5f ? _nsdNext : _nsdNode;
        NetShells.Paths(net, from, dist, prev);
        (_nsdWayEdge, _nsdWayNode, _nsdWayMetres) = (-1, -1, 0);
        var goal = -1;
        var best = float.MaxValue;
        for (var k = 0; k < net.Edges.Count; k++)
        {
            if (S.EdgeCut[k] == 0)
                continue;
            var e = net.Edges[k];
            var end = dist[e.A] <= dist[e.B] ? e.A : e.B;
            if (dist[end] < best)
                (best, goal, _nsdWayEdge) = (dist[end], end, k);
        }
        if (goal < 0)
            (goal, best) = (S.Dots[_nsdDot].Nook, dist[S.Dots[_nsdDot].Nook]);
        if (best == float.MaxValue)
            return;
        _nsdWayMetres = best;
        var step = goal;
        while (prev[step] != NetShells.None && prev[step] != from)
            step = prev[step];
        for (var hop = 0; hop < 3 && step != goal && step != from && Vector3.DistanceSquared(NetNodeAt(net, step), NetNodeAt(net, from)) < NetStub * NetStub; hop++)
        {
            from = step; // (a stub: the way-mark is the run past it)
            NetShells.Paths(net, from, dist, prev);
            step = goal;
            while (prev[step] != NetShells.None && prev[step] != from)
                step = prev[step];
        }
        _nsdWayNode = step == from && _nsdWayEdge >= 0 ? (net.Edges[_nsdWayEdge].A == from ? net.Edges[_nsdWayEdge].B : net.Edges[_nsdWayEdge].A) : step;
        if (step == from && _nsdWayEdge < 0)
            _nsdWayNode = -1; // (home)
    }

    /// <summary>The look line (made again only when what it says changes).</summary>
    private static string NetDriveText(ShipNetworkState S, bool busy)
    {
        var net = S.N;
        var way = 0; // 1 ahead, 2 left, 3 right, 4 behind, 5 up, 6 down
        if (_nsdWayNode >= 0)
        {
            var to = NetNodeAt(net, _nsdWayNode) - NetDriveLocal(net);
            if (to.LengthSquared() > 1e-4f)
            {
                to = Vector3.Normalize(to);
                var f = World.Forward(_nsdYaw, 0);
                var r = World.Forward(_nsdYaw + MathF.PI / 2, 0);
                way = to.Y > 0.7f ? 5 : to.Y < -0.7f ? 6 : Vector3.Dot(to, f) > 0.7f ? 1 : Vector3.Dot(to, f) < -0.7f ? 4 : Vector3.Dot(to, r) > 0 ? 3 : 2;
            }
        }
        var key = (_nsdNode, _nsdEdge, way, (int)_nsdWayMetres, busy ? 1 : 0, _nsdLock > 0 ? 1 : 0);
        if (key == _nsdTextKey)
            return _nsdText;
        _nsdTextKey = key;
        var where = _nsdEdge != NetShells.None ? $"FR {ShipNetworkState.FrameOf(S, _nsdEdge):0}, {DesignNetwork.Name(net.Edges[_nsdEdge].Class)}" : $"{(net.Nodes[_nsdNode].Label.Length > 0 ? net.Nodes[_nsdNode].Label : net.Nodes[_nsdNode].Kind.ToString())}";
        var arrow = way switch { 1 => "ahead", 2 => "left", 3 => "right", 4 => "behind", 5 => "up", 6 => "down", _ => "here" };
        var goal = _nsdWayEdge >= 0 ? $"CUT FR {ShipNetworkState.FrameOf(S, _nsdWayEdge):0}: {_nsdWayMetres:0} m, {arrow}" : _nsdWayNode >= 0 ? $"NOOK {_nsdWayMetres:0} m, {arrow}" : "at the nook";
        var state = busy ? "SPLICING..." : _nsdLock > 0 ? "FLAP LOCK CYCLING" : _nsdEdge == NetShells.None ? "W: take the run you face" : "W/S: along the run";
        _nsdText = $"SERVICE SHELL {_nsdDot + 1} | {where} | {goal} | {state} | F: splice | Esc: let go";
        return _nsdText;
    }

    /// <summary>In the frame: puts the camera on the driven shell. True when it did.</summary>
    private static bool NetDriveCamera(ref Vector3 eye, ref Vector3 fwd, ref Vector3 up)
    {
        if (!_nsdOn || _game != _nsdGame || _game?.Local is not { Alive: true } || _game.Constructs.Get(_nsdBody) is not { NetState: { } S } c)
            return false;
        var blend = _game.IsServer;
        var pos = blend ? Vector3.Lerp(c.PrevPos, c.Pos, _game.TickAlpha) : c.Pos;
        var rot = blend ? Quaternion.Slerp(c.PrevRot, c.Rot, _game.TickAlpha) : c.Rot;
        up = Vector3.Transform(Vector3.UnitY, rot);
        eye = pos + Vector3.Transform(NetDriveLocal(S.N), rot) + up * NetDriveEyeUp;
        fwd = Vector3.Transform(World.Forward(_nsdYaw, _nsdPitch), rot);
        return true;
    }

    /// <summary>The shell's headlamp (a lit map's dynamic light).</summary>
    private static void NetDriveLights(Vector3 eye, Vector3 fwd)
    {
        if (_nsdOn)
            LightGrid.AddDynamic(eye + fwd * 0.8f, new Vector3(1.3f, 1.2f, 1.05f), NetDriveLamp);
    }
}
