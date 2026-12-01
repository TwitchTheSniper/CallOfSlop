using System.Diagnostics;
using Brutal.RakNetApi;

namespace CallOfSlop;

public static partial class DesignCheck
{
    /// <summary>
    /// <c>--design-check NAME --tubes</c>: ship logistics' tubes (Game/GameShipTubes.cs, Constructs/ShipTubes.cs) on a real host with a
    /// joined client, at 10x pace: the machines that keep spares and the stores on the tubes; then spares put in a store: carriers take them
    /// to the machine's rack, every spare counted before and after (none made or lost), the client seeing a carrier and the rack; a shell's
    /// round fits them (the clogged slots replaced, the rest cleaned); and a riding carrier's save read back, then the tube cut under it: lost.
    /// </summary>
    private static void TubesCheck(Run run)
    {
        const ushort port = 26621;
        var clock = Stopwatch.StartNew();
        var now = 0.0;
        void Pump(Game s, Game cl, double seconds, Func<bool>? until = null)
        {
            var end = clock.Elapsed.TotalSeconds + seconds;
            while (clock.Elapsed.TotalSeconds < end)
            {
                var t = clock.Elapsed.TotalSeconds;
                var dt = Math.Clamp(t - now, 0.001, 0.1);
                now = t;
                s.Update(now, dt);
                cl.Update(now, dt);
                if (until?.Invoke() == true)
                    return;
                Thread.Sleep(2);
            }
        }
        var saves = Path.Combine(Path.GetTempPath(), $"CallOfSlop-tubes-{Environment.ProcessId}");
        SavePaths.UseFolder(saves, "tubes check");
        var yard = Maps.Find("Proving Ground") ?? World.Map;
        using var server = new Game(NetPeer.Host(port, 4), new Audio(), "Host", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id, bots: 0, mapId: (byte)Array.IndexOf(Maps.All, yard)) { MapVoteEnabled = false };
        server.Mode = GameMode.Sandbox;
        using var a = new Game(NetPeer.Join("127.0.0.1", port), new Audio(), "Client", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id);
        Game.ShipTubePace = 10f;
        try
        {
            Pump(server, a, 1.5);
            for (var wait = 0; wait < 40 && server.Phase != MatchPhase.Playing; wait++)
                Pump(server, a, 0.25);
            Pump(server, a, 0.5);
            if (a.LocalId == byte.MaxValue || !server.Players.TryGetValue(a.LocalId, out var sp))
            {
                run.Fail("--tubes: the client didn't join");
                return;
            }
            if (!sp.Alive)
                server.SelfTestRespawn(sp, now);
            var w = server.Constructs;
            var ship = ConstructBuild.BuildOnGround(w, DesignParts.BlueprintOf(run.Hash, "tubes check"), ConstructWorld.Ground(World.Query, sp.Position.X + 40, sp.Position.Z), 0, out var bwhy);
            if (ship == null)
            {
                run.Fail($"--tubes: no ship ({bwhy})");
                return;
            }
            ship.Rebuild();
            Pump(server, a, 2.5);
            if (ship.NetState is not { } S)
            {
                run.Fail("--tubes: the ship has no service network");
                return;
            }
            Console.WriteLine($"[tubes] {S.N.Edges.Count} runs, {S.N.Edges.Count(e => e.HasTube)} with a tube; {S.Spares.Length} machine(s) keeping spares, {S.TubeStores.Length} store(s) on the network");
            foreach (var s in S.Spares)
                Console.WriteLine($"[tubes]   machine {s.Name}: part {s.Part} {ship.DefOf(s.Part).Name.Split('/')[^1]}, node {s.Node} ({S.N.Nodes[s.Node].Kind}{(ShipTubes.Tubed(S.N, s.Node) ? ", tubed" : ", NO TUBE")}), keeps {ConstructParts.Def(s.Item).Name}s");
            foreach (var (part, node) in S.TubeStores)
                Console.WriteLine($"[tubes]   store part {part} {DesignParts.ShownName(ship.DefOf(part)) ?? ship.DefOf(part).Name}: node {node} ({S.N.Nodes[node].Kind})");
            for (var i = 0; i < ship.PartCount; i++)
                if (ship.Parts[i].D.Air == AirPart.Unit)
                    Console.WriteLine($"[tubes]   life support part {i} \"{ship.Parts[i].D.Name}\": serviced {ServiceTable.Serviced(ship.Parts[i].D)}, element {DesignParts.ElementIdOf(ship.Parts[i].D) ?? "none"}, node {(i < S.PartLoad.Length ? S.PartLoad[i] : -2)}");
            var mi = Array.FindIndex(S.Spares, s => ShipTubes.Tubed(S.N, s.Node));
            if (mi < 0)
            {
                run.Fail("--tubes: no machine that keeps spares is on a tube");
                return;
            }
            {
                var dist = new float[CallOfSlop.ShipDesigner.ShipNetwork.MaxNodes];
                ShipTubes.Paths(S, S.Spares[mi].Node, dist);
                var reached = dist.Take(S.N.Nodes.Count).Count(x => x < float.MaxValue);
                Console.WriteLine($"[tubes]   by tube from {S.Spares[mi].Name}: {reached} of {S.N.Nodes.Count} nodes; " + string.Join(", ", S.TubeStores.Select(st => $"store part {st.Part} {(dist[st.Node] < float.MaxValue ? $"{dist[st.Node]:0.0} m" : "unreached")}")));
                if (reached < 30)
                    Console.WriteLine("[tubes]   reached: " + string.Join(" ", Enumerable.Range(0, S.N.Nodes.Count).Where(n => dist[n] < float.MaxValue).Select(n => $"n{n}")));
            }
            var item = ConstructParts.Def(S.Spares[mi].Item);
            var si = Array.FindIndex(S.TubeStores, st => ShipTubes.StoreKind(ship.DefOf(st.Part)) is { } k && k.PutPart(w, ship, st.Part, item, false));
            if (si < 0)
            {
                run.Fail($"--tubes: no store on the network takes a {item.Name}");
                return;
            }
            var store = S.TubeStores[si].Part;
            var kind = ShipTubes.StoreKind(ship.DefOf(store))!;
            for (var n = 1; n < 3; n++)
                kind.PutPart(w, ship, store, item, true);
            int Total() => kind.Holds(w, ship, store, item.Id) + S.Spares[mi].Spares + S.TubeCount;
            S.Spares[mi].Spares = 0;
            var before = Total();
            Console.WriteLine($"[tubes] 3 {item.Name}s put in store part {store}; {S.Spares[mi].Name}'s rack emptied; {before} in all");
            var seenCarrier = false;
            var t0 = clock.Elapsed.TotalSeconds;
            Pump(server, a, 30, () =>
            {
                seenCarrier |= a.Constructs.Get(ship.Id)?.NetState is { TubeCount: > 0 };
                return S.Spares[mi].Spares >= ShipTubes.MaxSpares && S.TubeCount == 0;
            });
            Pump(server, a, 2.5); // (the clients' copy of the rack)
            var after = Total();
            var clientSpares = a.Constructs.Get(ship.Id)?.NetState?.Spares.ElementAtOrDefault(mi).Spares;
            Console.WriteLine($"[tubes] after {clock.Elapsed.TotalSeconds - t0:0.0} s: rack {S.Spares[mi].Spares}/{ShipTubes.MaxSpares}, store {kind.Holds(w, ship, store, item.Id)}, {S.TubeCount} carrier(s); {after} in all; the client saw a carrier: {seenCarrier}, its rack {clientSpares}");
            if (S.Spares[mi].Spares != ShipTubes.MaxSpares)
                run.Fail("--tubes: the tubes didn't fill the machine's rack");
            if (after != before)
                run.Fail($"--tubes: spares made or lost: {before} before, {after} after");
            if (!seenCarrier)
                run.Fail("--tubes: the client never saw a carrier");
            if (clientSpares != S.Spares[mi].Spares)
                run.Fail("--tubes: the client's rack differs from the host's");
            // A shell's round: the two most clogged slots replaced with the rack's spares, the third cleaned.
            var mp = S.Spares[mi].Part;
            if (ServiceTable.Current.MachineOf(ship.DefOf(mp)) is { } m)
            {
                ref var p = ref ship.Parts[mp];
                var slots = m.Level.Slots.Length;
                for (var s = 0; s < slots; s++)
                    ServiceTable.PutTune(ref p, p.D, s, 10 + s * 20);
                var used = Game.ServiceRound(ship, S, mp, m);
                var tunes = string.Join(", ", Enumerable.Range(0, slots).Select(s => ServiceTable.TuneAt(ship.Parts[mp], ship.Parts[mp].D, s)));
                Console.WriteLine($"[tubes] a shell's round on slots at 10, 30, 50: {used} spare(s) fitted, slots now {tunes}; rack {S.Spares[mi].Spares}");
                if (used != Math.Min(slots, ShipTubes.MaxSpares) || ServiceTable.TuneAt(ship.Parts[mp], ship.Parts[mp].D, 0) != m.Replace.To || slots > 2 && ServiceTable.TuneAt(ship.Parts[mp], ship.Parts[mp].D, 2) != Math.Max(50, m.Clean.To))
                    run.Fail("--tubes: the round didn't fit the spares to the most clogged slots and clean the rest");
            }
            // The last spare in the store sets out (slowly: at 10x it lands within its first second); its save read back, then the tube cut under it.
            Game.ShipTubePace = 0.5f;
            Pump(server, a, 15, () => S.TubeCount > 0 && S.Tubes[0].Edge != ShipTubes.None);
            if (S.TubeCount == 0 || S.Tubes[0].Edge == ShipTubes.None)
            {
                Console.WriteLine($"[tubes] no carrier out on a run to cut (feed {S.Spares[mi].Feed}): the cut part skipped");
                return;
            }
            var (wasNode, wasEdge, wasT, wasRack) = (S.Tubes[0].Node, S.Tubes[0].Edge, S.Tubes[0].T, S.Spares[mi].Spares);
            var bytes = ShipTubes.SaveBytes(ship);
            (S.TubeCount, S.Spares[mi].Spares) = (0, 0);
            ShipTubes.LoadLater(ship, bytes ?? []);
            Console.WriteLine($"[tubes] saved and read back: {bytes?.Length ?? 0} bytes, {S.TubeCount} carrier(s) at node {S.Tubes[0].Node} run {S.Tubes[0].Edge} {S.Tubes[0].T:0.00} (was node {wasNode} run {wasEdge} {wasT:0.00}), rack {S.Spares[mi].Spares} (was {wasRack})");
            if (S.TubeCount != 1 || S.Tubes[0].Node != wasNode || S.Tubes[0].Edge != wasEdge || MathF.Abs(S.Tubes[0].T - wasT) > 1e-6f || S.Tubes[0].Stock != mi || S.Spares[mi].Spares != wasRack)
                run.Fail("--tubes: a riding carrier or the rack didn't come back from the save bytes as it was");
            var edge = S.Tubes[0].Edge;
            S.EdgeCut[edge] |= ShipNetworkState.CutTube;
            ShipNetworkState.Recompute(ship);
            S.NetDirty = true;
            Pump(server, a, 3);
            Console.WriteLine($"[tubes] cut the tube of run {edge} under the carrier: {S.TubeCount} carrier(s) left; the machine's feed {S.Spares[mi].Feed}");
            if (S.TubeCount != 0)
                run.Fail("--tubes: the carrier on the cut tube rode on");
        }
        finally
        {
            Game.ShipTubePace = 1f;
            try
            {
                Directory.Delete(saves, true);
            }
            catch (IOException)
            {
            }
        }
    }
}
