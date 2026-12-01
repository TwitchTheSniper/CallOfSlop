using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

public static partial class DesignCheck
{
    /// <summary>
    /// <c>--design-check NAME --spider-cut --net --shells</c>: the autonomous Service Shells (Game/GameNetworkShells.cs) on a real host, at 10x
    /// pace: a run cut with no crew aboard stays cut; crewed (with a spare free), a shell walks out, splices it and goes home; and a machine
    /// whose Tune is low is serviced on the rounds.
    /// </summary>
    private static void NetShellsNet(Run run, Game server, Game a, Construct ship, Action<Game, Game, double, Func<bool>?> pump)
    {
        if (ship.NetState is not { DotCount: > 0 } S)
        {
            run.Fail($"--shells: the ship has no shells ({(ship.NetState == null ? "no network" : "no nook")})");
            return;
        }
        Game.NetShellPace = 10f;
        try
        {
            string Dots()
            {
                var t = "";
                for (var i = 0; i < S.DotCount; i++)
                    t += $" [{S.Dots[i].Task} node {S.Dots[i].Node}{(S.Dots[i].Edge != NetShells.None ? $" run {S.Dots[i].Edge} {S.Dots[i].T * 100:0}%" : "")}]";
                return t;
            }
            Console.WriteLine($"[shells] {S.DotCount} shell(s) on {ship.Id}'s network ({S.N.Nodes.Count} nodes, {S.N.Edges.Count} runs):{Dots()}");
            // The run farthest from the first nook, cut.
            Span<float> dist = stackalloc float[ShipNetwork.MaxNodes];
            Span<byte> prev = stackalloc byte[ShipNetwork.MaxNodes];
            NetShells.Paths(S.N, S.Dots[0].Nook, dist, prev);
            var edge = -1;
            var far = 0f;
            foreach (var e in S.N.Edges)
                if ((e.Power || e.Data) && MathF.Min(dist[e.A], dist[e.B]) is var d && d < float.MaxValue && d > far)
                    (far, edge) = (d, e.Id);
            if (edge < 0)
            {
                run.Fail("--shells: no cabled run a nook reaches");
                return;
            }
            S.EdgeCut[edge] = ShipNetworkState.CutPower | ShipNetworkState.CutData;
            ShipNetworkState.Recompute(ship);
            Console.WriteLine($"[shells] cut {ShipNetworkState.What(S, edge)} at FR {ShipNetworkState.FrameOf(S, edge):0}, {far:0} m from the nook; no crew aboard");
            pump(server, a, 3, null);
            Console.WriteLine($"[shells] after 3 s (30 at pace), no crew: cut {S.EdgeCut[edge] != 0}, operator {S.Operator ?? "none"};{Dots()}");
            if (S.EdgeCut[edge] == 0 || S.Dots[0].Task != NetShellTask.Docked)
                run.Fail("--shells: a shell went out with no crew free");
            var crew = server.Crew.Crew(ship, ShipAiMode.Off, spares: 1);
            Console.WriteLine($"[shells] crewed: {crew?.MemberCount ?? 0} member(s)");
            var t0 = DateTime.UtcNow;
            pump(server, a, 20, () => S.EdgeCut[edge] == 0);
            Console.WriteLine($"[shells] after {(DateTime.UtcNow - t0).TotalSeconds:0.0} s: cut {S.EdgeCut[edge] != 0}, operator {S.Operator ?? "none"};{Dots()}");
            if (S.EdgeCut[edge] != 0)
                run.Fail("--shells: no shell spliced the cut with a crew member free");
            pump(server, a, 10, () => S.Dots[0].Task == NetShellTask.Docked);
            Console.WriteLine($"[shells] home again:{Dots()}");
            // The rounds: a machine fed through a hatch, its Tune low.
            var part = -1;
            for (var i = 0; i < ship.PartCount && part < 0; i++)
                if (S.PartLoad[i] is var node and >= 0 && S.N.Nodes[node].Kind is NetNodeKind.Hatch or NetNodeKind.Port && ServiceTable.Current.MachineOf(ship.Parts[i].D) is { } m)
                {
                    for (var sl = 0; sl < m.Level.Slots.Length; sl++)
                        ServiceTable.PutTune(ref ship.Parts[i], ship.Parts[i].D, sl, 30);
                    part = i;
                }
            if (part < 0)
                Console.WriteLine("[shells] no serviced machine behind a hatch (the rounds skipped)");
            else
            {
                var m = ServiceTable.Current.MachineOf(ship.Parts[part].D)!;
                // (a round fits the spares the tubes brought and cleans the rest: at least the clean's Tune, GameShipTubes.ServiceRound)
                var want = Math.Min(m.Clean.To, m.Replace.To) - 0.5f;
                pump(server, a, 20, () => ServiceTable.Tune(ship.Parts[part], ship.Parts[part].D, m) >= want);
                var tune = ServiceTable.Tune(ship.Parts[part], ship.Parts[part].D, m);
                Console.WriteLine($"[shells] rounds: the {ship.Parts[part].D.Name} at Tune {tune:0}%;{Dots()}");
                if (tune < want)
                    run.Fail("--shells: no shell serviced the low machine");
            }
        }
        finally
        {
            Game.NetShellPace = 1f;
            try
            {
                Directory.Delete(Path.Combine(Path.GetTempPath(), $"CallOfSlop-spider-cut-{Environment.ProcessId}"), true);
            }
            catch (IOException)
            {
            }
        }
    }
}
