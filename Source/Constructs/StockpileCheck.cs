using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--stockpile-check [--map NAME] [--seconds S]</c> (docs/sandbox/constructs/gathering-and-salvage.md "Stockpiles"): the stockpile and
/// the Planner Console's Extraction role on a real host's Sandbox world (the Proving Ground by default), headless. A Stockpile Pad on the
/// ground with a Stacker Head 4 m over it, fed iron ore: the heap grows, then over a full pad the head waits and spills nothing. A Bucket
/// Wheel (hub and Ring Chute) lowered into the heap and run: it reclaims at its rate. A works body over the ore body nearest the spawn: a
/// Planner Console watching two Line Consoles, one's Run wired to a Bucket Wheel and its hub (an Extraction line), the other's to a
/// Smelter set to iron ore: the Lines tab's rig row and the Gaps tab's ore rows. Prints each and the step's cost. Exit code: the failures. Nothing is saved.
/// </summary>
public static class StockpileCheck
{
    public static int Cli(string[] args)
    {
        string? Flag(string f) => args.SkipWhile(a => !a.Equals(f, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
        var mapName = Flag("--map") ?? "Proving Ground";
        var seconds = float.TryParse(Flag("--seconds"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sv) ? sv : 20f;
        var fails = 0;
        void Say(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
            fails += ok ? 0 : 1;
        }
        if (Maps.Find(mapName) is not { } map || map.Terrain == null && map.Planetoid == null)
        {
            Console.WriteLine($"stockpile check: no map \"{mapName}\" with terrain or a planetoid");
            return 1;
        }
        if (ConstructParts.Find("Stockpile Pad") is not { } padDef || ConstructParts.Find("Stacker Head") is not { } headDef)
        {
            Console.WriteLine("stockpile check: no Stockpile Pad or Stacker Head (see the REFUSED lines in callofslop.log)");
            return 1;
        }
        map.RestoreProps();
        World.SetMap(map);
        const ushort port = 26417; // (past the wheel check's 26415)
        using var server = new Game(NetPeer.Host(port, 4), new Audio(), "Host", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id, bots: 0, mapId: map.Id) { MapVoteEnabled = false };
        server.Mode = GameMode.Sandbox;
        var now = 0.0;
        void Tick()
        {
            now += World.TickDt;
            server.Update(now, World.TickDt);
        }
        for (var wait = 0; wait < 80 * 15 && server.Phase != MatchPhase.Playing; wait++)
            Tick();
        for (var k = 0; k < World.TickRate; k++)
            Tick();
        var w = server.Constructs;
        w.CreativeRecycling = true; // (power as Creative gives it)
        var tbl = RecyclingTable.Current;
        var iron = tbl.IdOf("iron ore");
        var spawn = map.Spawns.Count > 0 ? map.Spawns[0] : Vector3.Zero;
        var pl = map.Planetoid;
        Vector3 GroundAt(Vector3 p) => pl != null ? pl.GroundUnder(pl.Center + Vector3.Normalize(p - pl.Center) * (float)(pl.Radius + 50)) : p with { Y = map.Terrain!.Sample(p.X, p.Z) };
        var site = GroundAt(spawn + new Vector3(30, 0, 30));
        var up = pl != null ? Vector3.Normalize(site - pl.Center) : Vector3.UnitY;
        // The pad, standing on the ground, and the head over its middle.
        var padBody = w.Create(site + up * 0.05f, Quaternion.Identity)!;
        var pad = w.AddPart(padBody, padDef, Vector3.Zero, 0);
        padBody.Anchored = padBody.Pinned = true;
        padBody.Rebuild();
        var headBody = w.Create(site + up * 5f + new Vector3(0, 0, -1.2f), Quaternion.Identity)!;
        var head = w.AddPart(headBody, headDef, Vector3.Zero, 0);
        headBody.Anchored = headBody.Pinned = true;
        headBody.Rebuild();
        var padSt = w.StoreOf(padBody, pad)!;
        var headSt = w.StoreOf(headBody, head)!;
        var full = ConstructStockpiles.CapacityFor(padDef, iron);
        Console.WriteLine($"stockpile check on {map.Name}: {padDef.Name} holds {full:N0} iron ore ({ConstructStockpiles.Volume(padDef):0} m3 of heap); head over it at 5 m");
        var bodies0 = w.Bodies.Count;
        long bytes = 0;
        var ticks = (int)(seconds * World.TickRate);
        double worst = 0;
        var clock = new System.Diagnostics.Stopwatch();
        void Timed()
        {
            var b0 = GC.GetAllocatedBytesForCurrentThread();
            var j0 = System.Runtime.JitInfo.GetCompilationTime(true);
            clock.Restart();
            Tick();
            clock.Stop();
            worst = Math.Max(worst, clock.Elapsed.TotalMilliseconds - (System.Runtime.JitInfo.GetCompilationTime(true) - j0).TotalMilliseconds);
            bytes += GC.GetAllocatedBytesForCurrentThread() - b0;
        }
        for (var k = 0; k < ticks; k++)
        {
            if (headSt.Amount < 200)
                w.Deposit(headBody, head, 400, iron); // (a belt's worth arriving at its Chute in)
            Timed();
        }
        var heap = ConstructStockpiles.Heap(padDef, padSt.Amount, padSt.Material);
        Console.WriteLine($"  stacking: pad {padSt.Amount:N0} {tbl.NameOf(padSt.Material)} (a {heap.Height:0.00} m heap), head {headSt.Amount}; look: {ConstructStockpiles.Look(padBody, pad, padDef, padSt, null)}");
        Say(padSt.Amount > 1000 && padSt.Material == iron, "the Stacker Head dropped its ore onto the pad");
        Say(heap.Height > 0.5f, "the heap has grown");
        // Nearly full: the head fills it to the brim, then waits and spills nothing.
        w.Withdraw(padBody, pad, padSt.Amount);
        w.Deposit(padBody, pad, full - 300, iron);
        for (var k = 0; k < World.TickRate * 3; k++)
        {
            if (headSt.Amount < 200)
                w.Deposit(headBody, head, 400, iron);
            Timed();
        }
        Console.WriteLine($"  full: pad {padSt.Amount:N0}/{full:N0}, head {headSt.Amount}, its look: {ConstructStockpiles.Look(headBody, head, headDef, headSt, null)}; {w.Bodies.Count - bodies0} new bodies");
        Say(padSt.Amount == full && headSt.Amount > 0 && headSt.Blocked == ConstructStockpiles.PileFull, "over a full pad the head waits");
        Say(w.Bodies.Count == bodies0, "nothing spilled past the full pad");
        var top = ConstructStockpiles.Heap(padDef, padSt.Amount, padSt.Material);
        Console.WriteLine($"  a full heap: {top.Height:0.00} m, ridge {top.Ridge:0.0} m");
        // Reclaim: a 6 m wheel turning, its rim's foot a metre into the heap's flank.
        w.Remove(headBody);
        var wheel = ConstructParts.Need("Bucket Wheel");
        var cd = wheel.Cutter!;
        var rig = w.Create(site + up * (padDef.FillMin.Y + 1.2f + cd.Half - 1f) + new Vector3(2.5f, 0, 0), Quaternion.Identity)!;
        w.AddPart(rig, ConstructParts.Need("Bucket Wheel Hub"), new Vector3(1.1f, 0, 0), 0);
        var cutter = w.AddPart(rig, wheel, Vector3.Zero, 0);
        var chute = w.AddPart(rig, ConstructParts.Need("Ring Chute"), new Vector3(-1.1f, 0.3f * cd.Half, 0), 0);
        rig.Anchored = rig.Pinned = true;
        rig.Rebuild();
        var before = padSt.Amount;
        var ore0 = ConstructCutters.CutOre;
        for (var k = 0; k < ticks; k++)
            Timed();
        var took = before - padSt.Amount;
        Console.WriteLine($"  reclaim: the wheel took {took:N0} iron ore in {seconds:0} s ({took / seconds:0.0}/s, nominal {cd.Rate * BulkBelts.UnitsPerM3(iron):0.0}/s); wheel {w.StoreOf(rig, cutter)!.Amount}, chute {w.StoreOf(rig, chute)!.Amount}; reclaiming {rig.CutterCount > 0 && rig.Cutters![0].Reclaiming}; cut counter +{ConstructCutters.CutOre - ore0}");
        Say(took > 0, "a turning bucket wheel in the heap reclaims it");
        Say(rig.CutterCount > 0 && !rig.Cutters![0].Engaged, "reclaiming, the wheel isn't held by the ground");
        // A parked reclaimer goes to sleep (an unanchored rig still for 40 ticks): its turning wheel keeps taking from the heap.
        var asleep0 = ConstructCutters.CutOre;
        for (var k = 0; k < World.TickRate * 2; k++)
        {
            rig.Asleep = true;
            Timed();
        }
        Console.WriteLine($"  asleep: the sleeping rig's wheel took {ConstructCutters.CutOre - asleep0:N0} iron ore in 2 s (its chute pours on as it can)");
        Say(ConstructCutters.CutOre - asleep0 > 0, "a sleeping rig's turning wheel still reclaims");
        // The planner: a works body over the nearest ore body, a Planner Console, an Extraction line (a wheel) and a Smelter line.
        var field = w.Resources;
        var di = -1;
        if (field != null)
        {
            var best = float.MaxValue;
            for (var i = 0; i < field.DepositCount; i++)
                if (field.KindOf(i).Body is { DrillOnly: false } && field.KindOf(i).Material == "iron ore" && Vector3.DistanceSquared(field.MiddleOf(i), spawn) is var d && d < best)
                    (best, di) = (d, i);
        }
        var oreAt = di >= 0 ? field!.PointIn(di, 0, 0, 0) : site;
        Console.WriteLine(di >= 0 ? $"  planner over {field!.BodyText(di)}" : "  planner: no iron ore body on this map");
        var works = w.Create(oreAt + up * (cd.Half - 0.5f), Quaternion.Identity)!;
        w.AddPart(works, ConstructParts.Need("Bucket Wheel Hub"), new Vector3(1.1f, 0, 0), 0);
        var wc = w.AddPart(works, wheel, Vector3.Zero, 0);
        var planner = w.AddPart(works, ConstructParts.Need("Planner Console"), new Vector3(0, cd.Half + 1, 6), 0);
        var lineA = w.AddPart(works, ConstructParts.Need("Line Console"), new Vector3(3, cd.Half + 1, 6), 0);
        var lineB = w.AddPart(works, ConstructParts.Need("Line Console"), new Vector3(6, cd.Half + 1, 6), 0);
        var smelter = w.AddPart(works, ConstructParts.Need("Smelter"), new Vector3(12, cd.Half + 1, 6), 0);
        void Wire(int from, byte fromPort, int to, byte toPort) => Say(ConstructRoutes.Add(w, works, RouteType.Data, from, fromPort, CRoute.NoParent, 0, Vector3.Zero, [], to, toPort) >= 0, $"wired {works.DefOf(from).Name} {from} to {works.DefOf(to).Name} {to}");
        Wire(planner, ConstructRoutes.DataPortByte(1), lineA, ConstructRoutes.WatchPort);
        Wire(planner, ConstructRoutes.DataPortByte(1), lineB, ConstructRoutes.WatchPort);
        Wire(lineA, ConstructRoutes.DataPortByte(0), wc, ConstructRoutes.DataPortByte(0));
        Wire(lineB, ConstructRoutes.DataPortByte(0), smelter, ConstructRoutes.DataPortByte(0));
        var sd = works.DefOf(smelter);
        var ironAt = Array.FindIndex(sd.RefineChoices, r => r.Input == iron);
        if (ironAt >= 0)
            ConstructConfig.Put(ref works.Parts[smelter], sd, CfgKey.Recipe, ironAt + 1); // (set to iron ore: the Gaps tab asks for iron)
        works.Anchored = works.Pinned = true;
        works.Rebuild();
        Tick();
        Span<int> members = stackalloc int[PlannerNet.MaxMembers];
        var mn = PlannerNet.Members(works, planner, members);
        Say(members[..mn].Contains(wc) && members[..mn].Contains(smelter), $"the network holds the wheel and the Smelter ({mn} members)");
        var v = PlannerConsoleRows.Of(w, works, planner, now);
        for (var k = 0; k < v.LineN; k++)
        {
            ref readonly var r = ref v.Lines[k];
            Console.WriteLine($"  Lines: {r.Name,-8} {PlannerConsoleRows.RoleText(r),-20} {PlannerConsoleRows.Word(r.State),-8} {r.Text}");
        }
        for (var k = 0; k < v.GapN; k++)
            Console.WriteLine($"  Gaps: {v.Gaps[k].Reason}: {v.Gaps[k].Choices}");
        var pit = -1;
        for (var k = 0; k < v.LineN; k++)
            if (v.Lines[k].Rigs > 0)
                pit = k;
        Say(pit >= 0 && v.Lines[pit].Suggested == LineRole.Extraction, "the wheel's line is suggested an Extraction line");
        Say(di < 0 || pit >= 0 && v.Lines[pit].Ore > 0, "its row names the ore the wheel digs");
        var ironGap = false;
        for (var k = 0; k < v.GapN; k++)
            ironGap |= v.Gaps[k].Node == "iron ore";
        Say(di < 0 || ironAt < 0 || ironGap, "the Gaps tab names the iron the Smelter is set to and no rig digs");
        Console.WriteLine($"  step: worst world tick {worst:0.00} ms (JIT left out); the world step allocated {bytes / (double)Math.Max(1, ticks * 2 + World.TickRate * 3):0} B a tick");
        Console.WriteLine(fails == 0 ? "stockpile check: ok" : $"stockpile check: {fails} failure(s)");
        return fails;
    }
}
