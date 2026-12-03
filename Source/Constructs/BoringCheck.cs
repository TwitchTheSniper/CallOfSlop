using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--boring-check [--map NAME] [--size CM] [--cover M] [--segments N] [--seconds S] [--slow-ticks MS] [--profile]</c> (docs/sandbox/constructs/gathering-and-salvage.md
/// "Boring machines"): a boring machine on a real host's Sandbox world (the Proving Ground by default), headless and free in the physics:
/// a Shield, a Face Wheel (pressed to <c>--size</c> across, 300 cm by default) and a Segment Erector, with <c>--segments</c> Lining Segments
/// (40) brought up behind it a ring's worth at a time, set in a short held chamber bored level under the spawn, its crown <c>--cover</c> metres under
/// the ground (3: in the top 6 m, where only lining holds the roof). Powered, it runs for <c>--seconds</c> (150). Prints the steps it
/// bored, how far it went, the rings it laid, the segments left, the spoil, the step's time and allocation. Exit code: the failures.
/// Nothing is saved.
/// </summary>
public static class BoringCheck
{
    public static int Cli(string[] args)
    {
        string? Flag(string f) => args.SkipWhile(a => !a.Equals(f, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
        float Num(string f, float def) => float.TryParse(Flag(f), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : def;
        var mapName = Flag("--map") ?? "Proving Ground";
        var size = (int)Num("--size", 300);
        var cover = Num("--cover", 3);
        var segments = (int)Num("--segments", 40);
        var seconds = Num("--seconds", 150); // (a step in the Proving Ground's stony ground takes about 30 s: 60 s held barely two)
        var fails = 0;
        void Say(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
            fails += ok ? 0 : 1;
        }
        if (Maps.Find(mapName) is not { } map || map.Terrain == null)
        {
            Console.WriteLine($"boring check: no flat map \"{mapName}\" with terrain");
            return 1;
        }
        var wheelKey = size == 300 ? "Face Wheel" : $"Pressed Part (ring.facewheel round {size}x{size}x{Math.Max(60, size / 5 / 5 * 5)} steel)";
        var shieldKey = size == 300 ? "Shield" : $"Pressed Part (tank.shield hollow {size - 10}x{size - 10}x{Math.Max(400, size + size / 3 / 5 * 5)} steel)";
        var erectorKey = size == 300 ? "Segment Erector" : $"Pressed Part (bracket.erector solid {size * 2 / 3 / 5 * 5}x{size * 2 / 3 / 5 * 5}x{size / 3 / 5 * 5} steel)";
        if (ConstructParts.Find(wheelKey) is not { Cutter.IsFace: true } wheel || ConstructParts.Find(shieldKey) is not { Trench: TrenchPiece.Shield } shield
            || ConstructParts.Find(erectorKey) is not { Trench: TrenchPiece.Erector } erector)
        {
            Console.WriteLine($"boring check: no machine of {size} cm ({wheelKey}; {shieldKey}; {erectorKey})");
            return 1;
        }
        var seg = ConstructParts.Find("Formed Panel (lining 150x240 c40 r0 t20 steel)")!;
        map.RestoreProps();
        World.SetMap(map);
        const ushort port = 26417; // (outside the self-tests' 26123-26311 and the other extraction checks' 26411-26415)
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
        Say(server.TerrainDigLive, $"the host's world digs ({map.Name}, live {server.TerrainDigLive})");
        var cd = wheel.Cutter!;
        var r = cd.Half;
        var spawn = map.Spawns.Count > 0 ? map.Spawns[0] : Vector3.Zero;
        var top = map.Terrain!.Sample(spawn.X, spawn.Z);
        var line = new Vector3(spawn.X, top - cover - r, spawn.Z);
        // Where the pieces sit in the body (its frame: the shield's middle at the origin, +z forward), from their own bounds.
        var shieldFront = shield.BoundsMax.Z;
        var shieldR = shield.BoundsMax.Y;
        var wheelAt = shieldFront - wheel.BoundsMin.Z;
        var erectorAt = shieldFront - (shield.BoundsMax.Z - shield.BoundsMin.Z) * 0.075f - erector.BoundsMax.Z; // (on the bulkhead's back: 0.3 of the like's 4 m)
        var wheelFace = wheelAt + wheel.BoundsMax.Z;
        // The chamber: a held bore from well behind the shield up to its wheel's back.
        var chamber = new DigOp(GroundBore.Kind(false, true), line + Vector3.UnitZ * (shield.BoundsMin.Z - 8), r, To: line + Vector3.UnitZ * wheelAt).Quantised;
        Say(server.Dig(chamber) > 0, $"a held chamber {Vector3.Distance(chamber.At, chamber.To):0.0} m long bored {cover:0.#} m under the ground (crown)");
        var c = w.Create(line - Vector3.UnitY * (r - shieldR - 0.02f), Quaternion.Identity)!;
        var sp = w.AddPart(c, shield, Vector3.Zero, 0);
        var wp = w.AddPart(c, wheel, new Vector3(0, 0, wheelAt), 0);
        w.AddPart(c, erector, new Vector3(0, 0, erectorAt), 0);
        // The trailing belt: from the wheel's Out back through the shield to a Materials Bin behind its tail, emptied by the crew.
        var binDef = ConstructParts.Find("Materials Bin")!;
        var bin = w.AddPart(c, binDef, new Vector3(0, -shieldR, shield.BoundsMin.Z - 1f), 0);
        c.Owner = 0;
        c.Rebuild();
        var outPort = wheel.NamedPorts.First(p => p.Name == "Out");
        var outAt = ConstructRoutes.PortPoint(c, wp, (byte)outPort.Byte, RouteType.Chute);
        var belt = new[] { outAt - Vector3.UnitZ * 0.3f, new Vector3(0, outAt.Y, erectorAt + erector.BoundsMin.Z - 0.1f), new Vector3(0, -shieldR + binDef.BoundsMax.Y + 0.3f, shield.BoundsMin.Z - 0.4f), new Vector3(0, -shieldR + binDef.BoundsMax.Y + 0.3f, shield.BoundsMin.Z - 1f) }
            .Select(p => new CRouteNode { Pos = ConstructWorld.Quantise(p), Host = (ushort)wp, Health = ConstructRoutes.Health(RouteType.Belt) }).ToArray();
        var why = ConstructRoutes.Check(w, c, RouteType.Belt, wp, (byte)outPort.Byte, CRoute.NoParent, 0, default, belt, bin, 255);
        Say(why == null, $"a belt from the wheel's Out to a bin behind the shield ({why ?? "laid"})");
        if (why == null)
        {
            ConstructRoutes.Add(w, c, RouteType.Belt, wp, (byte)outPort.Byte, CRoute.NoParent, 0, default, belt, bin, 255);
            c.Rebuild();
        }
        var cleared = 0;
        // The crew: Lining Segments brought up behind the shield's tail, a ring's worth at a time, while fewer than two rings lie there.
        var given = 0;
        void Bring()
        {
            var per0 = ConstructCutters.SegmentsPerRing(cd, seg);
            var near = 0;
            var tail = c.Pos + Vector3.Transform(new Vector3(0, 0, shield.BoundsMin.Z), c.Rot);
            foreach (var b in w.Bodies)
                if (b.PartCount == 1 && b.Parts[0].Def == seg.Id)
                    near++;
            for (var k = 0; near + k < 2 * per0 && given < segments; k++)
            {
                var at = tail - Vector3.UnitZ * (1.5f + 0.5f * (k % 6)) + new Vector3(0, -shieldR + 0.4f + 0.35f * (k / 6), 0);
                if (ConstructBuild.PlaceNew(w, seg, new FreePlacement { Pos = at, Rot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2) }) is { } made) // (its width along the tunnel: it lies on the floor)
                {
                    made.Owner = 0;
                    given++;
                }
            }
        }
        Bring();
        Say(c.CutterCount == 1, $"the body found its face wheel ({c.CutterCount} cutters)");
        var per = ConstructCutters.SegmentsPerRing(cd, seg);
        Console.WriteLine($"  machine: {wheel.Name} {2 * r:0.0} m bore, {wheel.PowerDraw / 1000f:0} kW; {shield.Name} {2 * shieldR:0.00} m, rams {shield.RamForce / 1000f:0} kN; mass {c.Mass / 1000f:0.0} t; {per} segments a ring");
        var tbl = RecyclingTable.Current;
        string Held(int part) => w.StoreOf(c, part) is { Amount: > 0 } st ? $"{st.Amount} {tbl.NameOf(st.Material)}" : "empty";
        var ops0 = server.DigOps;
        var rings0 = ConstructCutters.RingsLaid;
        var (ore0, ground0) = (ConstructCutters.CutOre, ConstructCutters.CutGround);
        var start = c.Pos;
        long bytes = 0, allocMost = 0;
        var allocTicks = 0;
        double worst = 0;
        var over = 0;
        var ticks = (int)(World.TickRate * seconds);
        var slowMs = Num("--slow-ticks", 0); // (each tick over this many ms named by its slowest sections, at the end)
        var profile = args.Contains("--profile"); // (the costliest sections, ms a tick, over the run after its first 5 s)
        for (var k = 0; k < ticks; k++)
        {
            var b0 = GC.GetAllocatedBytesForCurrentThread();
            var j0 = System.Runtime.JitInfo.GetCompilationTime(true);
            if (slowMs > 0 && k == World.TickRate * 30)
                (AllocProfile.On, AllocProfile.SlowTickMs) = (true, slowMs); // (after the first segments have settled)
            if (profile && k == World.TickRate * 5)
            {
                (AllocProfile.On, AllocProfile.SlowTickMs) = (true, 0);
                AllocProfile.Reset();
            }
            var c0 = SelfTest.ThreadCpu.NowMs(); // (the thread's CPU time, less the JIT: performance.md 2026-11-27)
            Tick();
            var ms = Math.Max(0, SelfTest.ThreadCpu.NowMs() - c0 - (System.Runtime.JitInfo.GetCompilationTime(true) - j0).TotalMilliseconds);
            if (k >= World.TickRate * 5)
            {
                var tb = GC.GetAllocatedBytesForCurrentThread() - b0;
                bytes += tb;
                if (tb > 0)
                    (allocTicks, allocMost) = (allocTicks + 1, Math.Max(allocMost, tb));
                worst = Math.Max(worst, ms);
                over += ms > 8 ? 1 : 0;
            }
            if (k % (World.TickRate * 2) == 0)
            {
                Bring();
                if (w.StoreOf(c, bin) is { Amount: > 0 } held)
                    cleared += w.Withdraw(c, bin, held.Amount); // (the crew's muck cars)
            }
            if (k % (World.TickRate * 10) == World.TickRate * 10 - 1 && c.CutterCount > 0)
            {
                ref var ct = ref c.Cutters![0];
                Console.WriteLine($"  {(k + 1f) / World.TickRate:0} s: went {Vector3.Dot(c.Pos - start, Vector3.UnitZ):0.00} m (off line {new Vector2(c.Pos.X - start.X, c.Pos.Y - start.Y).Length():0.00} m), face at {ct.Front:0.0} m, {ct.Steps} steps, {ConstructCutters.RingsLaid - rings0} rings, chew {ct.Chew:0.00}/{ct.Need:0.00} m; look: {ConstructCutters.Look(c, wp, c.DefOf(wp), w.StoreOf(c, wp)!, w)}");
            }
        }
        if (profile)
        {
            AllocProfile.Stop();
            Console.WriteLine($"  its costliest sections, ms a tick: {AllocProfile.TopTime(12, ticks - World.TickRate * 5)}");
            Console.WriteLine($"  its allocations, bytes a tick: {AllocProfile.Top(8, ticks - World.TickRate * 5)}");
            AllocProfile.On = false;
        }
        if (slowMs > 0)
        {
            AllocProfile.On = false;
            Console.WriteLine($"  ticks over {slowMs:0.#} ms: {AllocProfile.SlowTicks.Count}");
            foreach (var slowLine in AllocProfile.SlowTicks.Take(12))
                Console.WriteLine($"    {slowLine}");
        }
        var went = Vector3.Dot(c.Pos - start, Vector3.UnitZ);
        var steps = c.CutterCount > 0 ? c.Cutters![0].Steps : 0;
        var rings = ConstructCutters.RingsLaid - rings0;
        Console.WriteLine($"  run: {seconds:0} s: {steps} bores ({server.DigOps - ops0} dig ops), went {went:0.0} m, {rings} lining rings, {given} segments brought, {w.Bodies.Count(b => b.PartCount == 1 && b.Parts[0].Def == seg.Id)} left loose");
        Console.WriteLine($"  cut: {ConstructCutters.CutOre - ore0:N0} units of ore and {ConstructCutters.CutGround - ground0:N0} of ground; wheel {Held(wp)}; {w.Bodies.Count(b => b.PartCount == 1 && b.DefOf(0).Name == ConstructStorage.MaterialBundle)} material bundles; {cleared:N0} units carried off the belt's bin");
        var expectRings = segments / per;
        if (segments >= per)
        {
            Say(steps >= 2, $"it bored as it went ({steps} steps)");
            Say(went > 1, $"its rams pushed it on into the cut ({went:0.0} m)");
            Say(rings >= Math.Min(expectRings, (int)(went / 1.5f) - 2), $"it lined what it went ({rings} rings for {went:0.0} m, {expectRings} at most)");
        }
        else if (cover + r < TerrainEdits.MinRoof)
            Say(steps == 0 && w.StoreOf(c, wp)!.Blocked == ConstructCutters.FaceNeedsLining, "with no lining in the top 6 m it waits for segments");
        else
            Say(steps >= 2 && rings == 0, $"with no lining under the top 6 m it bores on unlined ({steps} steps, {rings} rings)");
        Console.WriteLine($"  step: worst world tick {worst:0.00} ms of CPU (JIT left out), {over} ticks over 8 ms; {bytes / (double)Math.Max(1, ticks - World.TickRate * 5):0} B a tick ({allocTicks} ticks allocated, the most {allocMost:N0} B)");
        Say(worst < 8, "no tick over 8 ms");
        Console.WriteLine(fails == 0 ? "boring check: ok" : $"boring check: {fails} failure(s)");
        return fails;
    }
}
