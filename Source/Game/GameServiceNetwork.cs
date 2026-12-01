using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The service network's cables in play, the game's side (phase B2, docs/sandbox/SERVICE-NETWORK.md "Cut and splice"; the rules are
/// Source/Constructs/ShipNetworkState.cs). A hit on a run cuts its cables and everyone aboard is told what went dark; a player splices a
/// cut by hand through the run's service hatch: F within reach of it (on a floor or wall that does nothing else), six seconds standing
/// by, and a Wiring Loom from the pack, the hands or the ship's network (creative: free), used when the splice is done and given back
/// when it isn't (the player moved away, died, or someone else spliced it first). No person enters the network (Karl).
/// </summary>
public sealed partial class Game
{
    private readonly Dictionary<byte, (ushort Body, int Edge, long DoneTick, ConstructPartDef? Kit)> _splices = new(8);
    private readonly List<byte> _spliceDone = new(8);

    /// <summary>
    /// Server, F that found nothing to use on a design: a cut run within <see cref="ShipNetworkState.SpliceReach"/> of the eye starts a
    /// splice (or says how far one has got). Null: no cut in reach, F goes on as before.
    /// </summary>
    private string? NetSpliceUse(Player p, Vector3 eye, ushort body)
    {
        if (Constructs.Get(body) is not { NetState: { Cuts: > 0 } S } c)
            return null;
        var edge = ShipNetworkState.CutNear(c, eye);
        if (edge < 0)
            return null;
        if (_splices.TryGetValue(p.Id, out var job) && job.Body == body && job.Edge == edge)
        {
            SandboxHands.Notices.Add((p.Id, $"Splicing {ShipNetworkState.What(S, edge)}: {Math.Max(1, (job.DoneTick - ServerTick) / World.TickRate)} s to go"));
            return "";
        }
        var kit = ConstructParts.Find(ShipNetworkState.SpliceKit);
        if (kit != null && !SandboxHands.TakeForAid(Constructs, p.Id, kit, eye))
            return $"a splice takes a {kit.Name}: none in your pack, your hands or the ship's stores";
        if (_splices.Remove(p.Id, out var old))
            SpliceRefund(p, old.Kit); // (another cut started: the first one's loom comes back)
        _splices[p.Id] = (body, edge, ServerTick + (long)(ShipNetworkState.SpliceSeconds * World.TickRate), kit);
        SandboxHands.Notices.Add((p.Id, $"Splicing {ShipNetworkState.What(S, edge)} at FR {ShipNetworkState.FrameOf(S, edge):0} through its service hatch: stay by it {ShipNetworkState.SpliceSeconds:0} s"));
        return "";
    }

    /// <summary>A splice not made gives its loom back (the pack, the ship's stores or at the player's feet, as an aid's part comes back).</summary>
    private void SpliceRefund(Player p, ConstructPartDef? kit)
    {
        if (kit != null)
            SandboxHands.ReturnFromAid(Constructs, p.Id, kit, p.Eye, p.Eye);
    }

    /// <summary>Server, once a second: the cables' alarms to everyone aboard, and the splices in hand (done, or left when the player went).</summary>
    private void NetCablesTick()
    {
        NetShellsTick(); // (the autonomous Service Shells: GameNetworkShells.cs; an alarm one raises goes out next second)
        RailTotesTick(); // (ship logistics' rail totes feeding the guns: GameRailTotes.cs; an alarm goes out next second too)
        ShipTubesTick(); // (ship logistics' tubes bringing the machines their spares: GameShipTubes.cs)
        foreach (var c in Constructs.Bodies)
            if (c.NetState is { Alarm: { } alarm } S)
            {
                S.Alarm = null;
                foreach (var p in Players.Values)
                    if (p.Bot == null && ShipAir.Aboard(p, SandboxHands.Hand(p.Id)) == c.Id)
                        SandboxHands.Notices.Add((p.Id, alarm));
            }
        if (_splices.Count == 0)
            return;
        _spliceDone.Clear();
        foreach (var (id, job) in _splices)
        {
            if (!Players.TryGetValue(id, out var p))
            {
                _spliceDone.Add(id); // (they left the game: what they held went with them)
                continue;
            }
            if (!p.Alive || Constructs.Get(job.Body) is not { NetState: { } S } c || job.Edge >= S.N.Edges.Count)
            {
                SpliceRefund(p, job.Kit);
                _spliceDone.Add(id);
                continue;
            }
            if (S.EdgeCut[job.Edge] == 0)
            {
                // (someone else spliced it first: the loom wasn't used)
                SandboxHands.Notices.Add((id, $"The cut at FR {ShipNetworkState.FrameOf(S, job.Edge):0} is already spliced" + (job.Kit != null ? $": your {job.Kit.Name} is back" : "")));
                SpliceRefund(p, job.Kit);
                _spliceDone.Add(id);
                continue;
            }
            if (ShipNetworkState.CutNear(c, p.Eye) != job.Edge)
            {
                SandboxHands.Notices.Add((id, $"The splice at FR {ShipNetworkState.FrameOf(S, job.Edge):0} is left undone: you moved away from the hatch" + (job.Kit != null ? $" (your {job.Kit.Name} is back)" : "")));
                SpliceRefund(p, job.Kit);
                _spliceDone.Add(id);
                continue;
            }
            if (ServerTick < job.DoneTick)
                continue;
            var what = ShipNetworkState.What(S, job.Edge);
            var lostBefore = S.LoadsOff;
            if (ShipNetworkState.Splice(c, job.Edge))
                SandboxHands.Notices.Add((id, $"Spliced {what} at FR {ShipNetworkState.FrameOf(S, job.Edge):0}{(S.LoadsOff < lostBefore ? ": power and data back" : "")}"
                    + (S.Cuts > 0 ? $" ({S.Cuts} cut run{(S.Cuts == 1 ? "" : "s")} left aboard)" : "")));
            _spliceDone.Add(id);
        }
        foreach (var id in _spliceDone)
            _splices.Remove(id);
    }
}
