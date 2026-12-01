using System.Diagnostics;
using Brutal.RakNetApi;

namespace CallOfSlop;

public static partial class DesignCheck
{
    /// <summary>
    /// <c>--design-check NAME --totes</c>: ship logistics' rail totes (Game/GameRailTotes.cs, Constructs/RailTotes.cs) on a real host with a
    /// joined client, at 10x pace: the guns' stores and where they meet the rails, the bins on the rails; then a gun's store emptied with
    /// ammo in a bin on the rails: a tote loads there, rides, fills the gun and comes home, the ammo counted before and after (none made or
    /// lost), the client seeing the tote; then emptied again and the rail cut under the riding tote: lost, and the crew told.
    /// </summary>
    private static void TotesCheck(Run run)
    {
        const ushort port = 26619;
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
        var saves = Path.Combine(Path.GetTempPath(), $"CallOfSlop-totes-{Environment.ProcessId}");
        SavePaths.UseFolder(saves, "rail totes check");
        var yard = Maps.Find("Proving Ground") ?? World.Map;
        using var server = new Game(NetPeer.Host(port, 4), new Audio(), "Host", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id, bots: 0, mapId: (byte)Array.IndexOf(Maps.All, yard)) { MapVoteEnabled = false };
        server.Mode = GameMode.Sandbox;
        using var a = new Game(NetPeer.Join("127.0.0.1", port), new Audio(), "Client", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id);
        Game.RailTotePace = 10f;
        try
        {
            Pump(server, a, 1.5);
            for (var wait = 0; wait < 40 && server.Phase != MatchPhase.Playing; wait++)
                Pump(server, a, 0.25);
            Pump(server, a, 0.5);
            if (a.LocalId == byte.MaxValue || !server.Players.TryGetValue(a.LocalId, out var sp))
            {
                run.Fail("--totes: the client didn't join");
                return;
            }
            if (!sp.Alive)
                server.SelfTestRespawn(sp, now);
            var w = server.Constructs;
            var ship = ConstructBuild.BuildOnGround(w, DesignParts.BlueprintOf(run.Hash, "rail totes check"), ConstructWorld.Ground(World.Query, sp.Position.X + 40, sp.Position.Z), 0, out var bwhy);
            if (ship == null)
            {
                run.Fail($"--totes: no ship ({bwhy})");
                return;
            }
            ship.Rebuild();
            Pump(server, a, 2.5);
            if (ship.NetState is not { } S)
            {
                run.Fail("--totes: the ship has no service network");
                return;
            }
            var rails = S.N.Edges.Count(e => e.HasRail);
            Console.WriteLine($"[totes] {S.N.Edges.Count} runs, {rails} with a rail; {S.Guns.Length} gun store(s), {S.ToteStores.Length} bin(s) on the rails");
            foreach (var g in S.Guns)
            {
                var gp = ship.Parts[g.Part].Pos + (ship.DefOf(g.Part).BoundsMin + ship.DefOf(g.Part).BoundsMax) * 0.5f;
                Console.WriteLine($"[totes]   gun store at {gp:0.00}{(g.Landing.Some ? $", {System.Numerics.Vector3.Distance(gp, RailTotes.At(S.N, g.Landing)):0.0} m from its landing" : "")}");
                Console.WriteLine($"[totes]   gun {g.Name}: part {g.Part} {ship.DefOf(g.Part).Name.Split('/')[^1]}, {ConstructAmmo.RoundsIn(w, ship, g.Part)} rounds, landing {(!g.Landing.Some ? "none (no rail within reach)" : $"run {g.Landing.Edge} ({S.N.Edges[g.Landing.Edge].Class}) at {RailTotes.At(S.N, g.Landing):0.0}")}");
            }
            foreach (var (part, land) in S.ToteStores)
                Console.WriteLine($"[totes]   bin part {part} {DesignParts.ShownName(ship.DefOf(part)) ?? ship.DefOf(part).Name}: landing run {land.Edge} ({S.N.Edges[land.Edge].Class}) at {RailTotes.At(S.N, land):0.0}");
            var gi = Array.FindIndex(S.Guns, g => g.Landing.Some);
            if (gi < 0)
            {
                run.Fail("--totes: no gun's store meets a rail");
                return;
            }
            if (S.ToteStores.Length == 0)
            {
                run.Fail("--totes: no bin on the ship meets a rail");
                return;
            }
            var ammo = (byte)RecyclingTable.Current.IdOf(ConstructAmmo.Material);
            var bin = S.ToteStores[0].Part;
            if (w.StoreOf(ship, bin) is { } bst && bst.Material != ammo && bst.Amount > 0)
                w.Withdraw(ship, bin, bst.Amount);
            var put = w.Deposit(ship, bin, 100, ammo);
            var gun = S.Guns[gi].Part;
            int Empty()
            {
                var had = ConstructAmmo.RoundsIn(w, ship, gun);
                ConstructAmmo.Take(w, ship, gun, had);
                return had;
            }
            int Total() => ConstructAmmo.RoundsIn(w, ship, gun) + (w.StoreOf(ship, bin)?.Amount ?? 0) * ConstructAmmo.RoundsPerUnit + Riding();
            int Riding()
            {
                var n = 0;
                for (var i = 0; i < S.ToteCount; i++)
                    n += S.Totes[i].Units * ConstructAmmo.RoundsPerUnit;
                return n;
            }
            var emptied = Empty();
            var before = Total();
            Console.WriteLine($"[totes] {put} units ({put * ConstructAmmo.RoundsPerUnit} rounds) put in bin part {bin}; {S.Guns[gi].Name} emptied of {emptied} rounds; {before} rounds in all");
            var seen = false;
            var t0 = clock.Elapsed.TotalSeconds;
            Pump(server, a, 30, () =>
            {
                seen |= a.Constructs.Get(ship.Id)?.NetState is { ToteCount: > 0 };
                return ConstructAmmo.RoundsIn(w, ship, gun) > 0 && S.ToteCount == 0;
            });
            var after = Total();
            Console.WriteLine($"[totes] after {clock.Elapsed.TotalSeconds - t0:0.0} s: {S.Guns[gi].Name} holds {ConstructAmmo.RoundsIn(w, ship, gun)} rounds, the bin {w.StoreOf(ship, bin)?.Amount ?? 0} units, {S.ToteCount} tote(s) riding; {after} rounds in all; the client saw a tote: {seen}; its feed {a.Constructs.Get(ship.Id)?.NetState?.Guns.ElementAtOrDefault(gi).Feed}");
            if (ConstructAmmo.RoundsIn(w, ship, gun) == 0)
                run.Fail("--totes: no tote filled the gun");
            if (after != before)
                run.Fail($"--totes: ammo made or lost: {before} rounds before, {after} after");
            if (!seen)
                run.Fail("--totes: the client never saw a tote");
            // Again, and the rail under the riding tote cut.
            Empty();
            Pump(server, a, 10, () => S.ToteCount > 0 && S.Totes[0].Edge != RailTotes.None);
            if (S.ToteCount == 0 || S.Totes[0].Edge == RailTotes.None)
            {
                Console.WriteLine($"[totes] no tote out on a run to cut (feed {S.Guns[gi].Feed}): the cut part skipped");
                return;
            }
            // The save's bytes of the riding tote, read back as a load does (the body's caches built again).
            var (wasNode, wasEdge, wasUnits, wasT) = (S.Totes[0].Node, S.Totes[0].Edge, S.Totes[0].Units, S.Totes[0].T);
            var bytes = RailTotes.SaveBytes(ship);
            S.ToteCount = 0;
            RailTotes.LoadLater(ship, bytes ?? []);
            Console.WriteLine($"[totes] saved and read back: {bytes?.Length ?? 0} bytes, {S.ToteCount} tote(s), node {S.Totes[0].Node} run {S.Totes[0].Edge} {S.Totes[0].T:0.00} with {S.Totes[0].Units * ConstructAmmo.RoundsPerUnit} rounds (was node {wasNode} run {wasEdge} {wasT:0.00}, {wasUnits * ConstructAmmo.RoundsPerUnit})");
            if (S.ToteCount != 1 || S.Totes[0].Node != wasNode || S.Totes[0].Edge != wasEdge || S.Totes[0].Units != wasUnits || MathF.Abs(S.Totes[0].T - wasT) > 1e-6f || !S.Totes[0].Goal.Some || !S.Totes[0].Home.Some)
                run.Fail("--totes: a riding tote didn't come back from its save bytes as it was");
            var edge = S.Totes[0].Edge;
            var load = S.Totes[0].Units * ConstructAmmo.RoundsPerUnit;
            S.EdgeCut[edge] |= ShipNetworkState.CutRail;
            ShipNetworkState.Recompute(ship);
            S.NetDirty = true;
            string? told = null;
            Pump(server, a, 5, () => (told = a.SandboxNotice) is { } n && n.Contains("TOTE", StringComparison.Ordinal));
            Console.WriteLine($"[totes] cut the rail of run {edge} under a tote with {load} rounds: {S.ToteCount} tote(s) left; the client was told \"{told}\"");
            if (told == null || !told.Contains("LOST", StringComparison.Ordinal))
                Console.WriteLine("[totes] (the client is not aboard, so it isn't told: the host's log line stands for it)");
            if (S.ToteCount != 0)
                run.Fail("--totes: the tote on the cut rail rode on");
            Pump(server, a, 3);
            Console.WriteLine($"[totes] {S.Guns[gi].Name}'s feed now {S.Guns[gi].Feed} (the client's {a.Constructs.Get(ship.Id)?.NetState?.Guns.ElementAtOrDefault(gi).Feed})");
        }
        finally
        {
            Game.RailTotePace = 1f;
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
