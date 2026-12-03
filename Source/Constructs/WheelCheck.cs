using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--wheel-check [--rig wheel|arcs|ladder] [--map NAME] [--size CM] [--bite M] [--speed M/S] [--seconds S]</c>
/// (docs/sandbox/constructs/gathering-and-salvage.md "Bucket wheels and ladders"): a bucket digger on a real host's Sandbox world (the
/// Proving Ground by default), headless, over the ore body nearest the spawn. <c>wheel</c>: a Bucket Wheel (pressed to <c>--size</c> across,
/// 600 cm by default), its Bucket Wheel Hub and a Ring Chute, lowered <c>--bite</c> into the ground (a third of its radius) and slewed
/// along its axle at <c>--speed</c>. <c>arcs</c>: four Rim Arcs (pressed to <c>--size</c> radius, 600 by default) round a hub, slewed the same
/// (they must cut as one wheel). <c>ladder</c>: a Bucket Ladder Chain (<c>--size</c> its buckets' width, 100 cm) on a Ladder Frame between two
/// Tumblers, at 45 degrees, lowered and dragged back along its line. Prints the bench cuts, ground and ore cut, where it went, the hold
/// against the rate, the step's time and allocation while cutting. Exit code: the failures. Nothing is saved.
/// </summary>
public static class WheelCheck
{
    public static int Cli(string[] args)
    {
        string? Flag(string f) => args.SkipWhile(a => !a.Equals(f, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
        float Num(string f, float def) => float.TryParse(Flag(f), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : def;
        var rig = (Flag("--rig") ?? "wheel").ToLowerInvariant();
        var mapName = Flag("--map") ?? "Proving Ground";
        var ladder = rig == "ladder";
        var arcs = rig == "arcs";
        var arcCount = Math.Clamp((int)Num("--arcs", 4), 1, 4); // (arcs: how many of the four go on)
        var size = (int)Num("--size", ladder ? 100 : 600);
        var speed = Num("--speed", ladder ? 0.1f : 0.08f);
        var seconds = Num("--seconds", 30);
        var fails = 0;
        void Say(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
            fails += ok ? 0 : 1;
        }
        if (rig is not ("wheel" or "arcs" or "ladder"))
        {
            Console.WriteLine("wheel check: --rig is wheel, arcs or ladder");
            return 1;
        }
        if (Maps.Find(mapName) is not { } map || map.Terrain == null && map.Planetoid == null)
        {
            Console.WriteLine($"wheel check: no map \"{mapName}\" with terrain or a planetoid");
            return 1;
        }
        var key = ladder ? size == 100 ? "Bucket Ladder Chain" : $"Pressed Part (drive.ladderchain solid {size}x220x740 steel)"
            : arcs ? size == 600 ? "Rim Arc" : $"Pressed Part (beam.rimarc hollow {size}x{size}x{2 * size} steel)"
            : size == 600 ? "Bucket Wheel" : $"Pressed Part (plate.bucketwheel plate {size}x50x{size} steel)";
        if (ConstructParts.Find(key) is not { Cutter: not null } cutDef)
        {
            Console.WriteLine($"wheel check: no cutter \"{key}\" (a wheel is pressed 10 to 2880 cm across on the Plate die, a Rim Arc's radius on the Beam die, a ladder chain 20 to 720 cm wide on the Drive die)");
            return 1;
        }
        map.RestoreProps();
        World.SetMap(map);
        const ushort port = 26415; // (outside the self-tests' 26123-26311, the excavator check's 26411 and the trench check's 26413)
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
        var field = w.Resources;
        var spawn = map.Spawns.Count > 0 ? map.Spawns[0] : Vector3.Zero;
        var di = -1;
        if (field != null)
        {
            var best = float.MaxValue;
            for (var i = 0; i < field.DepositCount; i++)
                if (field.KindOf(i).Body is { DrillOnly: false } && Vector3.DistanceSquared(field.MiddleOf(i), spawn) is var d && d < best)
                    (best, di) = (d, i);
        }
        var pl = map.Planetoid;
        Vector3 ground;
        if (di >= 0)
        {
            ground = field!.PointIn(di, 0, 0, 0);
            Console.WriteLine($"wheel check: over {field.BodyText(di)}");
        }
        else
        {
            ground = pl != null ? pl.GroundUnder(pl.Center + Vector3.UnitY * (float)(pl.Radius + 50)) : spawn with { Y = map.Terrain!.Sample(spawn.X, spawn.Z) };
            Console.WriteLine("wheel check: no ore body to cut (the ground's own only)");
        }
        var up = pl != null ? Vector3.Normalize(ground - pl.Center) : Vector3.UnitY;
        var cd = cutDef.Cutter!;
        var c = w.Create(ground + up * 10, Quaternion.Identity)!;
        int cutter, store;
        float depth;
        Quaternion tilt;
        Vector3 travel;
        if (ladder)
        {
            // The ladder in its body's frame (BucketWheelParts.cs): the top tumbler's middle at the origin, the frame along +z.
            var span = Vector3.Distance(cd.Root, cd.Nose);
            w.AddPart(c, ConstructParts.Need("Tumbler"), Vector3.Zero, 0);
            w.AddPart(c, ConstructParts.Need("Ladder Frame"), new Vector3(0, 0, 0.2f), 0);
            cutter = w.AddPart(c, cutDef, Vector3.Zero, 0);
            w.AddPart(c, ConstructParts.Need("Tumbler"), new Vector3(0, 0, span), 0);
            store = w.AddPart(c, ConstructParts.Need("Ring Chute"), new Vector3(-1.6f, 1.4f, -0.6f), 0); // (by the top tumbler: the buckets upend into it)
            tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 4);
            depth = span * MathF.Sin(MathF.PI / 4);
            travel = -Vector3.UnitZ;
            Console.WriteLine($"  rig: {cutDef.Name}, {cd.Width:0.00} m buckets, loop {span:0.00} m (reaches {depth:0.0} m down at 45 deg), {cutDef.PowerDraw / 1000f:0.#} kW, {cd.Rate:0.###} m3/s in dirt");
        }
        else
        {
            // The wheel in its body's frame: its centre at the origin, its axle along x; the hub on +x, the chute on -x.
            var s = cd.Half / (arcs ? 6f : 3f); // (the pressed piece's scale over its like)
            var hubX = arcs ? 0.9f * s : 0.6f * s;
            w.AddPart(c, ConstructParts.Need("Bucket Wheel Hub"), new Vector3(hubX + 0.5f, 0, 0), 0);
            if (arcs)
            {
                cutter = -1;
                for (var n = 0; n < arcCount; n++)
                {
                    var k = (n + 2) % 4; // (the lower quarters first: a short set still meets the ground)
                    var r = Rot24.Nearest(Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2 * k), out _);
                    var at = w.AddPart(c, cutDef, Vector3.Zero, r);
                    cutter = cutter < 0 ? at : cutter;
                }
            }
            else
                cutter = w.AddPart(c, cutDef, Vector3.Zero, 0);
            store = w.AddPart(c, ConstructParts.Need("Ring Chute"), new Vector3(-hubX - 0.5f, 0.3f * cd.Half, 0), 0);
            tilt = Quaternion.Identity;
            depth = Num("--bite", cd.Half / 3);
            travel = Vector3.UnitX;
            var dia = 2 * cd.Half;
            Console.WriteLine($"  rig: {(arcs ? $"{arcCount} x " : "")}{cutDef.Name}, {dia:0.0} m wheel, {cd.Width:0.00} m wide, {cutDef.PowerDraw / 1000f * (arcs ? arcCount : 1):0.#} kW, {cd.Rate / cd.Share:0.###} m3/s in dirt, {CutterDef.WheelBuckets(dia)} buckets; bite {depth:0.0} m");
        }
        c.Anchored = c.Pinned = true;
        c.Rebuild();
        Say(c.CutterCount == 1, $"the body found one cutter ({c.CutterCount}{(arcs ? ", the four arcs merged" : "")})");
        if (arcs)
            Say(c.CutterCount == 1 && MathF.Abs(c.Cutters![0].Share - arcCount / 4f) < 0.01f, $"the arcs make {arcCount} of 4 of a wheel (share {(c.CutterCount > 0 ? c.Cutters![0].Share : 0):0.##}, rim points {(c.CutterCount > 0 && c.Cutters![0].Arcs != 0 ? System.Numerics.BitOperations.PopCount(c.Cutters![0].Arcs) : 16)} of 16)");
        Say(cutDef.DataIn.Length == 1, "the cutter has a Run input");
        var tbl = RecyclingTable.Current;
        string Held(int part) => w.StoreOf(c, part) is { Amount: > 0 } st ? $"{st.Amount} {tbl.NameOf(st.Material)}" : "empty";
        void Place(Vector3 at)
        {
            c.PrevPos = c.Pos;
            c.Pos = at;
            c.Rot = tilt;
            c.Wake();
        }
        // The rig's body point at the bite: a wheel's centre its radius less the bite over the ground; a ladder's top tumbler a little over it.
        var start = ladder ? ground + up * 0.6f + Vector3.UnitZ * 1.5f : ground + up * (cd.Half - depth);
        var top = start + up * (depth + 1f);
        Place(top);
        var clock = new Stopwatch();
        long idleBytes = 0;
        var idleTicks = World.TickRate * 2;
        for (var k = 0; k < idleTicks; k++)
        {
            var b0 = GC.GetAllocatedBytesForCurrentThread();
            Tick();
            if (k >= World.TickRate)
                idleBytes += GC.GetAllocatedBytesForCurrentThread() - b0;
        }
        var ops0 = server.DigOps;
        var (ore0, ground0) = (ConstructCutters.CutOre, ConstructCutters.CutGround);
        var round0 = ConstructCutters.WheelCuts;
        var plungeTicks = World.TickRate * 8;
        for (var k = 0; k < plungeTicks; k++)
        {
            Place(Vector3.Lerp(top, start, (k + 1f) / plungeTicks));
            Tick();
        }
        var plungeOps = server.DigOps - ops0;
        Console.WriteLine($"  lowered: {plungeOps} bench cuts; cutter {Held(cutter)}, chute {Held(store)}; engaged {c.Cutters![0].Engaged}, hold {c.Cutters[0].Cap / 1000f:0.#} kN");
        Say(plungeOps > 0, "lowering it cut the ground");
        var runTicks = (int)(World.TickRate * seconds);
        long cutBytes = 0;
        double worst = 0;
        int over = 0, overOps = 0, overBodies = 0, lastOps = server.DigOps, lastBodies = w.Bodies.Count;
        float holdSum = 0, backlogMax = 0;
        var engagedTicks = 0;
        var oreLeft0 = di >= 0 ? field!.LeftOf(di) : 0;
        for (var k = 0; k < runTicks; k++)
        {
            Place(start + travel * (speed * (k + 1f) / World.TickRate));
            var b0 = GC.GetAllocatedBytesForCurrentThread();
            var j0 = System.Runtime.JitInfo.GetCompilationTime(true);
            clock.Restart();
            Tick();
            clock.Stop();
            var ms = clock.Elapsed.TotalMilliseconds - (System.Runtime.JitInfo.GetCompilationTime(true) - j0).TotalMilliseconds; // (the JIT left out: a headless check's code is still tier 0, .claude/rules/performance.md)
            cutBytes += GC.GetAllocatedBytesForCurrentThread() - b0;
            worst = Math.Max(worst, ms);
            if (ms > 8)
                (over, overOps, overBodies) = (over + 1, overOps + (server.DigOps != lastOps ? 1 : 0), overBodies + (w.Bodies.Count != lastBodies ? 1 : 0));
            (lastOps, lastBodies) = (server.DigOps, w.Bodies.Count);
            ref var ct = ref c.Cutters![0];
            if (ct.Engaged)
            {
                engagedTicks++;
                holdSum += ct.Cap;
                backlogMax = MathF.Max(backlogMax, ct.Backlog);
            }
            if (k % (World.TickRate * 5) == World.TickRate * 5 - 1)
                Console.WriteLine($"  {(k + 1f) / World.TickRate:0} s, {speed * (k + 1f) / World.TickRate:0.0} m: {server.DigOps - ops0} bench cuts; cutter {Held(cutter)}, chute {Held(store)}; {(ct.Engaged ? $"in the ground, hold {ct.Cap / 1000f:0.#} kN, backlog {ct.Backlog:0.00} m3" : "out of the ground")}; look: {ConstructCutters.Look(c, cutter, c.DefOf(cutter), w.StoreOf(c, cutter)!)}");
        }
        var runOps = server.DigOps - ops0 - plungeOps;
        var advance = speed * seconds;
        Console.WriteLine($"  run: {advance:0.0} m in {seconds:0} s: {runOps} bench cuts; engaged {engagedTicks * 100 / Math.Max(1, runTicks)}% of ticks, hold mean {(engagedTicks > 0 ? holdSum / engagedTicks / 1000f : 0):0.#} kN, backlog peak {backlogMax:0.00} m3");
        Say(runOps >= 1, $"it laid bench cuts as it went ({runOps} for {advance:0.0} m)");
        if (!ladder)
        {
            // A whole wheel slewed along its axle cuts round slices (DigKind.WheelCut): across the slice (in the wheel's plane, level) its
            // floor is the rim's arc, lowest under the centre and r - sqrt(r^2 - x^2) higher x either side. Read near the front of the last
            // slice (its line's far end, at its floor), past the bench boxes the plunge cut.
            var rounds = ConstructCutters.WheelCuts - round0;
            var whole = !arcs || arcCount == 4;
            var fits = cd.Half <= GroundBore.WheelMaxRadius;
            Console.WriteLine($"  slices: {rounds} round (of {runOps} cuts)");
            Say(whole && fits ? rounds > 0 : rounds == 0, whole && fits ? "the slewed wheel cut round slices" : "a wheel short of a whole (or too big) cut bench boxes only");
            if (whole && fits && rounds > 0)
            {
                var r = cd.Half;
                var across = Vector3.Normalize(Vector3.Cross(up, travel));
                ref readonly var last = ref c.Cutters![0];
                var low = last.BenchB - Vector3.Normalize(last.BenchB - last.BenchA) * 0.75f; // (a column a cut takes has its middle inside it: off the flat end by more than a column)
                float FloorAt(float x)
                {
                    var p = low + across * x + up * (r + 1f);
                    return Vector3.Dot(p - low, up) + ConstructCutters.Depth(World.Query, p); // (the ground's height over the rim's lowest)
                }
                var x = 0.6f * MathF.Min(r, MathF.Sqrt(MathF.Max(0, 2 * r * depth - depth * depth))); // (inside the chord the bite leaves)
                var want = r - MathF.Sqrt(r * r - x * x);
                var (f0, fl, fr) = (FloorAt(0), FloorAt(-x), FloorAt(x));
                Console.WriteLine($"  floor across the cut: {fl:0.00} m at -{x:0.0} m, {f0:0.00} m under the centre, {fr:0.00} m at +{x:0.0} m (the rim's arc: {want:0.00} m up at {x:0.0} m)");
                var slice = new DigOp(DigKind.WheelCut, last.BenchA + up * r, r, To: last.BenchB + up * r).Quantised; // (the last slice, as a joiner gets it)
                var pw = new PacketWriter();
                pw.Begin(Msg.TerrainDig);
                Game.WriteDigOp(pw, slice);
                var pr = new PacketReader(pw.Span[1..]);
                Say(Game.ReadDigOp(ref pr, out var back) && back == slice, $"a wheel's slice goes over the wire and back as it went ({back.Kind}, {back.Radius} m)");
                Say(MathF.Abs(f0) < 0.3f && MathF.Abs(fl - want) < 0.3f && MathF.Abs(fr - want) < 0.3f && fl > f0 + 0.1f && fr > f0 + 0.1f, "the floor across the slice is the rim's arc");
            }
        }
        if (di >= 0)
            Console.WriteLine($"  ore: the {field!.KindOf(di).Name} body went from {oreLeft0:N0} to {field.LeftOf(di):N0}");
        var cut = ConstructCutters.CutGround - ground0 + ConstructCutters.CutOre - ore0;
        Console.WriteLine($"  cut: {ConstructCutters.CutOre - ore0:N0} units of ore and {ConstructCutters.CutGround - ground0:N0} of ground in all");
        Say(cut > 0, "the bench cuts paid out what they cut");
        var bundles = w.Bodies.Count(b => b.PartCount == 1 && b.DefOf(0).Name == ConstructStorage.MaterialBundle);
        Console.WriteLine($"  spoil: cutter {Held(cutter)}, chute {Held(store)}; {bundles} material bundles in the world; dig log {server.DigOps} ops");
        Say(w.StoreOf(c, store)!.Amount > 0 || bundles > 0 || server.DigOps > ops0 + plungeOps + runOps, "what it cut went on (the chute, a heap or bundles)");
        Console.WriteLine($"  step: worst world tick {worst:0.00} ms while cutting (JIT left out), {over} ticks over 8 ms ({overOps} of them laid a bench cut, {overBodies} made a bundle); the world step allocated {cutBytes / (double)Math.Max(1, runTicks):0} B a tick while cutting, {idleBytes / (double)Math.Max(1, idleTicks - World.TickRate):0} B a tick standing");
        Console.WriteLine(fails == 0 ? "wheel check: ok" : $"wheel check: {fails} failure(s)");
        return fails;
    }
}
