namespace CallOfSlop;

/// <summary>
/// The autonomous Service Shells at work in a design's service network (phase B4 part 1; four-concepts neon/09 section 9.3; the dots and
/// their walking are Constructs/NetShells.cs). Server only, once a second, for a crewed ship that is awake (a person near it):
/// <list type="bullet">
/// <item><b>The free-crew gate (Karl).</b> Shells work only while a crew member is free to run them: a spare with no station, or the
/// engineer at the Engineer's Panel with nothing in hand. With nobody free no shell sets out; one on its way goes home (one already at a
/// splice or a hatch finishes it). A player's own ship with no crew aboard keeps them docked.</item>
/// <item><b>Faults first.</b> A cut run (power or data, tube or rail) sends the nearest docked shell to it; six seconds at the cut splice it,
/// and everyone aboard is told. Two shells never take the same cut.</item>
/// <item><b>Rounds.</b> With nothing cut, a machine whose Tune is under <see cref="NetShells.RoundsBelow"/>% and that is fed through a
/// hatch (or its room's skirting flap) sends one shell there; in five seconds it fits the spares the tubes brought to the machine
/// (a slot back to full) and cleans the rest (GameShipTubes.cs ServiceRound).</item>
/// <item>Home again to its nook (its Micro pod) after each job.</item>
/// </list>
/// What a shell does is only its dot's state, sent to the clients for the Services map (NetShells.Write; UI/UiServicesMap.cs).
/// </summary>
public sealed partial class Game
{
    /// <summary>Checks only: seconds of shell work a second (<c>--net --shells</c> runs them faster).</summary>
    public static float NetShellPace = 1f;

    /// <summary>Seconds between a docked shell's looks for a machine on the rounds.</summary>
    private const int RoundsEvery = 5;

    /// <summary>Server, once a second (NetCablesTick): every awake crewed design's shells.</summary>
    private void NetShellsTick()
    {
        foreach (var c in Constructs.Bodies)
        {
            if (c.NetState is not { DotCount: > 0 } S || c.Wreck)
                continue;
            var crew = Crew.ShipOf(c.Id);
            if (crew is { Tier: CrewTier.Asleep })
                continue; // (nobody near: the shells keep where they are)
            var op = crew != null ? FreeOperator(c, crew) : null;
            if (op != S.Operator)
                (S.Operator, S.DotsDirty) = (op, true);
            for (var i = 0; i < S.DotCount; i++)
            {
                ref var d = ref S.Dots[i];
                var (task, node, edge) = (d.Task, d.Node, d.Edge);
                NetShellStep(c, S, ref d, i);
                if (d.Task != task || d.Node != node || d.Edge != edge)
                    S.DotsDirty = true; // (sent to the clients: the Services map; NetShells.Write)
            }
        }
    }

    /// <summary>Server, <see cref="CActKind.NetworkRounds"/>: someone aboard sets the shells' rounds on or off (the Services map).</summary>
    private string? NetworkRoundsAct(Player p, ushort body, bool on)
    {
        if (Constructs.Get(body) is not { NetState: { DotCount: > 0 } S })
            return "that ship has no service shells";
        if (ShipAir.Aboard(p, SandboxHands.Hand(p.Id)) != body)
            return "you're not aboard that ship";
        (S.AutoRounds, S.DotsDirty) = (on, true);
        Constructs.Events.Add($"construct {body}: {p.Name} set the service shells' rounds {(on ? "on" : "off")}");
        return null;
    }

    /// <summary>The crew member free to run the shells (a spare with no station, the engineer at their panel with nothing in hand), or null.</summary>
    private string? FreeOperator(Construct c, CrewShip s)
    {
        for (var k = 0; k < s.MemberCount; k++)
            if (s.Members[k] is var m and >= 0 && m < Crew.State.Length && Crew.State[m] == CrewState.Free && Crew.Job[m] == CrewJob.Spare)
                return CrewNames.Of(Crew.Name[m]);
        var eng = CrewAt(s, CrewStationKind.Works);
        return eng >= 0 && s.EngTag == 0 ? CrewNames.Of(Crew.Name[eng]) : null;
    }

    private void NetShellStep(Construct c, ShipNetworkState S, ref NetShellDot d, int index)
    {
        var net = S.N;
        switch (d.Task)
        {
            case NetShellTask.Docked:
                if (S.Operator != null)
                    NetShellJob(c, S, ref d, index);
                return;
            case NetShellTask.ToFault or NetShellTask.ToHatch:
                if (S.Operator == null || !NetShellJobOpen(c, S, d))
                {
                    NetShellHome(ref d); // (nobody free to run it, or the job went: someone else spliced it, the machine is gone)
                    break;
                }
                if (NetShells.Walk(net, ref d, NetShellPace))
                {
                    if (d.Node != d.Goal)
                        NetShellHome(ref d); // (cut off from it)
                    else
                        (d.Task, d.WorkLeft) = d.Task == NetShellTask.ToFault ? (NetShellTask.Splicing, ShipNetworkState.SpliceSeconds) : (NetShellTask.Servicing, NetShells.ServiceSeconds);
                }
                return;
            case NetShellTask.Splicing or NetShellTask.Servicing:
                if (!NetShellJobOpen(c, S, d))
                {
                    NetShellAfterJob(ref d);
                    break;
                }
                d.WorkLeft -= d.Driver != 0 ? 1 : NetShellPace; // (a driven shell's splice is the player's time)
                if (d.WorkLeft > 0)
                    return;
                NetShellDone(c, S, d);
                NetShellAfterJob(ref d);
                break;
            case NetShellTask.Linked:
                NetLinkKeep(c, ref d, index); // (a player drives it: GameNetworkDrive.cs)
                return;
            case NetShellTask.Returning:
                if (NetShells.Walk(net, ref d, NetShellPace))
                    (d.Task, d.Target, d.Node, d.Edge, d.Next, d.T, d.WorkLeft) = (NetShellTask.Docked, -1, d.Nook, NetShells.None, NetShells.None, 0, 0); // (cut off from home: it docks where it can, as if home)
                return;
        }
    }

    private static void NetShellHome(ref NetShellDot d) => (d.Task, d.Goal, d.Target, d.WorkLeft, d.Driver) = (NetShellTask.Returning, d.Nook, -1, 0, 0);

    /// <summary>A job ended (done or gone): a driven shell is the player's again, any other goes home.</summary>
    private static void NetShellAfterJob(ref NetShellDot d)
    {
        if (d.Driver != 0)
            (d.Task, d.Target, d.WorkLeft) = (NetShellTask.Linked, -1, 0);
        else
            NetShellHome(ref d);
    }

    /// <summary>Is a dot's job still there to do: its run still cut, its machine still on the rounds.</summary>
    private static bool NetShellJobOpen(Construct c, ShipNetworkState S, in NetShellDot d) => d.Task switch
    {
        NetShellTask.ToFault or NetShellTask.Splicing => (uint)d.Target < (uint)S.N.Edges.Count && S.EdgeCut[d.Target] != 0,
        NetShellTask.ToHatch or NetShellTask.Servicing => (uint)d.Target < (uint)c.PartCount && (uint)d.Target < (uint)S.PartLoad.Length && S.PartLoad[d.Target] == d.Goal && !c.Parts[d.Target].Broken,
        _ => false,
    };

    /// <summary>A docked shell's next job, if any: the nearest cut no other shell has, else (rounds on) the machine with the lowest Tune.</summary>
    private void NetShellJob(Construct c, ShipNetworkState S, ref NetShellDot d, int index)
    {
        var rounds = S.AutoRounds && (ServerTick / World.TickRate + (uint)index) % RoundsEvery == 0; // (the rounds' look over every part: every few seconds)
        if (S.Cuts == 0 && !rounds)
            return;
        var net = S.N;
        Span<float> dist = stackalloc float[ShipDesigner.ShipNetwork.MaxNodes];
        Span<byte> prev = stackalloc byte[ShipDesigner.ShipNetwork.MaxNodes];
        NetShells.Paths(net, d.Node, dist, prev);
        int edge = -1, goal = -1;
        var best = float.MaxValue;
        if (S.Cuts > 0)
            for (var k = 0; k < net.Edges.Count; k++)
            {
                if (S.EdgeCut[k] == 0 || NetShellTaken(S, index, NetShellTask.ToFault, k))
                    continue;
                var e = net.Edges[k];
                var end = dist[e.A] <= dist[e.B] ? e.A : e.B;
                if (dist[end] < best)
                    (best, edge, goal) = (dist[end], k, end);
            }
        if (edge >= 0)
        {
            (d.Task, d.Target, d.Goal) = (NetShellTask.ToFault, (short)edge, (byte)goal);
            Constructs.Events.Add($"construct {c.Id}: a service shell sets out from its nook for the cut {ShipNetworkState.What(S, edge)} at FR {ShipNetworkState.FrameOf(S, edge):0} ({S.Operator} runs it)");
            return;
        }
        if (!rounds)
            return;
        var table = ServiceTable.Current;
        var part = -1;
        var low = (float)NetShells.RoundsBelow;
        for (var i = 0; i < c.PartCount && i < S.PartLoad.Length; i++)
        {
            var node = S.PartLoad[i];
            if (node < 0 || net.Nodes[node].Kind is not (ShipDesigner.NetNodeKind.Hatch or ShipDesigner.NetNodeKind.Port) || dist[node] == float.MaxValue || c.Parts[i].Broken)
                continue;
            var def = c.Parts[i].D;
            if (table.MachineOf(def) is not { } m || ServiceTable.Tune(c.Parts[i], def, m) is var tune && tune >= low || NetShellTaken(S, index, NetShellTask.ToHatch, i))
                continue;
            (low, part) = (tune, i);
        }
        if (part < 0)
            return;
        (d.Task, d.Target, d.Goal) = (NetShellTask.ToHatch, (short)part, (byte)S.PartLoad[part]);
        Constructs.Events.Add($"construct {c.Id}: a service shell goes round to the {c.Parts[part].D.Name}'s hatch (Tune {low:0}%)");
    }

    /// <summary>Has another shell than <paramref name="index"/> already got this job?</summary>
    private static bool NetShellTaken(ShipNetworkState S, int index, NetShellTask walk, int target)
    {
        for (var j = 0; j < S.DotCount; j++)
        {
            ref var o = ref S.Dots[j];
            var same = walk == NetShellTask.ToFault ? o.Task is NetShellTask.ToFault or NetShellTask.Splicing : o.Task is NetShellTask.ToHatch or NetShellTask.Servicing;
            if (j != index && same && o.Target == target)
                return true;
        }
        return false;
    }

    /// <summary>A job done: the run spliced (everyone aboard told), or the machine's Tune back to 100.</summary>
    private void NetShellDone(Construct c, ShipNetworkState S, in NetShellDot d)
    {
        if (d.Task == NetShellTask.Splicing)
        {
            var what = ShipNetworkState.What(S, d.Target);
            var frame = ShipNetworkState.FrameOf(S, d.Target);
            var lostBefore = S.LoadsOff;
            if (!ShipNetworkState.Splice(c, d.Target))
                return;
            var said = $"A service shell spliced {what} at FR {frame:0}{(S.LoadsOff < lostBefore ? ": power and data back" : "")}" + (S.Cuts > 0 ? $" ({S.Cuts} cut run{(S.Cuts == 1 ? "" : "s")} left)" : "");
            S.Alarm = S.Alarm == null ? said : S.Alarm + ". " + said; // (a cut's alarm in the same second is kept)
            Constructs.Events.Add($"construct {c.Id}: a service shell spliced {what} at FR {frame:0}");
            return;
        }
        ref var p = ref c.Parts[d.Target];
        var def = p.D;
        if (ServiceTable.Current.MachineOf(def) is not { } m)
            return;
        var used = ServiceRound(c, S, d.Target, m); // (spares the tubes brought fit, the rest cleaned: GameShipTubes.cs)
        Constructs.StructureDirty.Add(c.Id);
        Constructs.Events.Add($"construct {c.Id}: a service shell serviced the {def.Name}: {used} spare(s) fitted, Tune {ServiceTable.Tune(c.Parts[d.Target], def, m):0}%");
    }
}
