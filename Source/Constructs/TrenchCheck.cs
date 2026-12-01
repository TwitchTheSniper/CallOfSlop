using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--trench-check [--map NAME] [--width CM] [--length CM] [--speed M/S] [--seconds S]</c> (docs/sandbox/constructs/gathering-and-salvage.md "Trenchers"): a
/// trencher rig on a real host's Sandbox world (the Proving Ground by default), headless. A Trencher Sprocket, Trencher Boom, Cutter Chain
/// (pressed to <c>--width</c> and <c>--length</c>, 30 by 400 cm by default), Nose Idler and Spoil Auger on one body, the boom down at 60 degrees, set over the ore body
/// nearest the world's spawn and moved by hand: lowered into the ground (the plunge), then dragged back along the trench's line at
/// <c>--speed</c> (0.2 m/s). Prints the bench cuts it laid, what it cut (ground and ore), where the spoil went, the ground's hold on the
/// loop against the chain's power, the step's time and what the world step allocated while it cut against while it stood. Exit code: the
/// failures. Nothing is saved.
/// </summary>
public static class TrenchCheck
{
    public static int Cli(string[] args)
    {
        string? Flag(string f) => args.SkipWhile(a => !a.Equals(f, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
        float Num(string f, float def) => float.TryParse(Flag(f), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : def;
        var mapName = Flag("--map") ?? "Proving Ground";
        var widthCm = (int)Num("--width", 30);
        var lengthCm = (int)Num("--length", 400);
        var speed = Num("--speed", 0.2f);
        var seconds = Num("--seconds", 30);
        var fails = 0;
        void Say(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
            fails += ok ? 0 : 1;
        }
        if (Maps.Find(mapName) is not { } map || map.Terrain == null && map.Planetoid == null)
        {
            Console.WriteLine($"trench check: no map \"{mapName}\" with terrain or a planetoid");
            return 1;
        }
        var chainKey = widthCm == 30 && lengthCm == 400 ? "Cutter Chain" : $"Pressed Part (drive.cutterchain solid {widthCm}x75x{lengthCm} steel)";
        if (ConstructParts.Find(chainKey) is not { Cutter: not null } chainDef)
        {
            Console.WriteLine($"trench check: no cutter chain \"{chainKey}\" (the Drive die presses 20 to 720 cm across in 5 cm steps, at most 16 times as long as across)");
            return 1;
        }
        map.RestoreProps();
        World.SetMap(map);
        const ushort port = 26413; // (outside the self-tests' 26123-26311 and the excavator check's 26411)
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
        w.CreativeRecycling = true; // (power as Creative gives it: the check is of the cutting, not a power plant)
        Say(server.TerrainDigLive, $"the host's world digs ({map.Name}, live {server.TerrainDigLive})");
        // Over the ore body nearest the spawn that a cut can reach (not a drill's gas).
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
        var line = Vector3.UnitZ;
        Vector3 ground;
        if (di >= 0)
        {
            ground = field!.PointIn(di, 0, 0, 0);
            Console.WriteLine($"trench check: over {field.BodyText(di)}");
        }
        else
        {
            ground = pl != null ? pl.GroundUnder(pl.Center + Vector3.UnitY * (float)(pl.Radius + 50)) : spawn with { Y = map.Terrain!.Sample(spawn.X, spawn.Z) };
            Console.WriteLine("trench check: no ore body to cut (the ground's own only)");
        }
        var up = pl != null ? Vector3.Normalize(ground - pl.Center) : Vector3.UnitY;
        // The rig in its body's frame: the sprocket's middle at the origin, the boom along +z, the loop in the y-z plane (TrencherParts.cs).
        var c = w.Create(ground + up * 4, Quaternion.Identity)!;
        var sprocket = w.AddPart(c, ConstructParts.Need("Trencher Sprocket"), Vector3.Zero, 0);
        var span = Vector3.Distance(chainDef.Cutter!.Root, chainDef.Cutter.Nose); // (a pressed chain's frame is its like's, grown: its root stays at the sprocket's middle; the boom here is the stock one, the check moves the body by hand)
        w.AddPart(c, ConstructParts.Need("Trencher Boom"), new Vector3(0, 0, 0.125f), 0);
        var chain = w.AddPart(c, chainDef, Vector3.Zero, 0);
        w.AddPart(c, ConstructParts.Need("Nose Idler"), new Vector3(0, 0, span), 0);
        var auger = w.AddPart(c, ConstructParts.Need("Spoil Auger"), new Vector3(-1.2f, 0.6f, 0.3f), 0); // (beside the root, its spout out to the side: it throws clear of the trench)
        c.Anchored = c.Pinned = true;
        c.Rebuild();
        var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 3); // (the boom 60 degrees down, its nose ahead)
        var reach = span * MathF.Sin(MathF.PI / 3);
        Console.WriteLine($"  rig: {c.PartCount} parts, {chainDef.Name} {chainDef.Cutter.Width:0.00} m wide, {chainDef.PowerDraw / 1000f:0.#} kW, loop {span:0.00} m (reaches {reach:0.0} m down at 60 deg); cutters on the body {c.CutterCount}");
        Say(c.CutterCount == 1, "the body found its cutter chain");
        Say(ConstructParts.Find(chainKey)!.DataIn.Length == 1, "the chain has a Run input");
        var tbl = RecyclingTable.Current;
        string Held(int part) => w.StoreOf(c, part) is { Amount: > 0 } st ? $"{st.Amount} {tbl.NameOf(st.Material)}" : "empty";
        void Place(Vector3 root)
        {
            c.PrevPos = c.Pos;
            c.Pos = root;
            c.Rot = tilt;
            c.Wake();
        }
        // Stand it clear of the ground, then idle a second (the allocation baseline).
        var start = ground + up * 0.6f + line * 1.5f;
        Place(start + up * (reach + 0.6f));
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
        var gathered0 = 0;
        // The plunge: lowered into the ground over 8 s.
        var plungeTicks = World.TickRate * 8;
        var top = start + up * (reach + 0.6f);
        for (var k = 0; k < plungeTicks; k++)
        {
            Place(Vector3.Lerp(top, start, (k + 1f) / plungeTicks));
            Tick();
        }
        var plungeOps = server.DigOps - ops0;
        Console.WriteLine($"  plunge: {plungeOps} bench cuts; chain {Held(chain)}, auger {Held(auger)}; engaged {c.Cutters![0].Engaged}, hold {c.Cutters[0].Cap / 1000f:0.#} kN");
        Say(plungeOps > 0, "the plunge cut the ground");
        // The run: dragged back along the trench's line.
        var runTicks = (int)(World.TickRate * seconds);
        long cutBytes = 0;
        double worst = 0;
        int over = 0, overOps = 0, lastOps = server.DigOps;
        float holdSum = 0, holdMax = 0;
        var engagedTicks = 0;
        var oreLeft0 = di >= 0 ? field!.LeftOf(di) : 0;
        for (var k = 0; k < runTicks; k++)
        {
            Place(start - line * (speed * (k + 1f) / World.TickRate));
            var b0 = GC.GetAllocatedBytesForCurrentThread();
            clock.Restart();
            Tick();
            clock.Stop();
            cutBytes += GC.GetAllocatedBytesForCurrentThread() - b0;
            worst = Math.Max(worst, clock.Elapsed.TotalMilliseconds);
            if (clock.Elapsed.TotalMilliseconds > 8)
                (over, overOps) = (over + 1, overOps + (server.DigOps != lastOps ? 1 : 0));
            lastOps = server.DigOps;
            ref var ct = ref c.Cutters![0];
            if (ct.Engaged)
            {
                engagedTicks++;
                holdSum += ct.Cap;
                holdMax = MathF.Max(holdMax, ct.Cap);
            }
            if (k % (World.TickRate * 5) == World.TickRate * 5 - 1)
                Console.WriteLine($"  {(k + 1f) / World.TickRate:0} s, {speed * (k + 1f) / World.TickRate:0.0} m back: {server.DigOps - ops0} bench cuts; chain {Held(chain)}, auger {Held(auger)}; {(ct.Engaged ? $"in the ground, hold {ct.Cap / 1000f:0.#} kN, backlog {ct.Backlog:0.00} m3" : "out of the ground")}; look: {ConstructCutters.Look(c, chain, c.DefOf(chain), w.StoreOf(c, chain)!)}");
        }
        var runOps = server.DigOps - ops0 - plungeOps;
        var advance = speed * seconds;
        Console.WriteLine($"  run: {advance:0.0} m back in {seconds:0} s: {runOps} bench cuts ({runOps / MathF.Max(advance, 0.01f):0.0} a metre); engaged {engagedTicks * 100 / Math.Max(1, runTicks)}% of ticks, hold mean {(engagedTicks > 0 ? holdSum / engagedTicks / 1000f : 0):0.#} kN, peak {holdMax / 1000f:0.#} kN");
        Say(runOps >= (int)(advance * 0.5f), $"it laid bench cuts as it went ({runOps} for {advance:0.0} m)");
        if (di >= 0)
        {
            var took = oreLeft0 - field!.LeftOf(di);
            Console.WriteLine($"  ore: the {field.KindOf(di).Name} body went from {oreLeft0:N0} to {field.LeftOf(di):N0} ({took:N0} cut out of it)");
        }
        Console.WriteLine($"  cut: {ConstructCutters.CutOre - ore0:N0} units of ore and {ConstructCutters.CutGround - ground0:N0} of ground in all");
        Say(ConstructCutters.CutGround - ground0 + ConstructCutters.CutOre - ore0 > 0, "the bench cuts paid out what they cut");
        // Where the spoil went: what was dropped beside the trench (fill ops, bundles) and what the bins still hold.
        var bundles = w.Bodies.Count(b => b.PartCount == 1 && b.DefOf(0).Name == ConstructStorage.MaterialBundle);
        Console.WriteLine($"  spoil: chain {Held(chain)}, auger {Held(auger)}; {bundles} material bundles in the world; dig log {server.DigOps} ops");
        Say(bundles > 0 || server.DigOps > ops0 + plungeOps + runOps || w.StoreOf(c, auger)!.Amount > 0, "the spoil went somewhere (the auger, a heap or bundles)");
        var perTick = cutBytes / (double)Math.Max(1, runTicks);
        var idlePerTick = idleBytes / (double)Math.Max(1, idleTicks - World.TickRate);
        Console.WriteLine($"  step: worst world tick {worst:0.00} ms while cutting, {over} ticks over 8 ms ({overOps} of them laid a bench cut: the ground's edit, as a scoop's bite); the world step allocated {perTick:0} B a tick while cutting, {idlePerTick:0} B a tick standing");
        Console.WriteLine(fails == 0 ? "trench check: ok" : $"trench check: {fails} failure(s)");
        return fails;
    }
}
