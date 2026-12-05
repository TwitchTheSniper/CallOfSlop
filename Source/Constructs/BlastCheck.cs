using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--blast-check [--map NAME] [--no-net]</c> (docs/sandbox/TERRAIN-DIGGING.md "Hard rock", "Blasting"): hard rock and drill and blast on a real
/// host's Sandbox world (the Proving Ground by default; <c>--map Tangle</c> for a round world), headless. Prints how hard the ground is down a
/// line from the surface (each kind, the rock layers), a blast in rock and the rubble it leaves (and how hard that rubble digs), a Blast
/// Charge fired by a wired Switch down a drill hole and one fired in the open, what each cost the tick, and on a flat map whether a client
/// joined over loopback ends with the same ground. Exit code: the failures. Nothing is saved.
/// </summary>
public static class BlastCheck
{
    public static int Cli(string[] args)
    {
        string? Flag(string f) => args.SkipWhile(a => !a.Equals(f, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
        var mapName = Flag("--map") ?? "Proving Ground";
        var fails = 0;
        void Say(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
            fails += ok ? 0 : 1;
        }
        if (Maps.Find(mapName) is not { } map || map.Terrain == null && map.Planetoid == null)
        {
            Console.WriteLine($"blast check: no map \"{mapName}\" with terrain or a planetoid");
            return 1;
        }
        var net = map.Terrain != null && !args.Any(a => a.Equals("--no-net", StringComparison.OrdinalIgnoreCase));
        map.RestoreProps();
        World.SetMap(map);
        const ushort port = 26417; // (outside the self-tests' 26123-26311 and the other checks' 26411-26413)
        using var server = new Game(NetPeer.Host(port, 4), new Audio(), "Host", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id, bots: 0, mapId: map.Id) { MapVoteEnabled = false };
        server.Mode = GameMode.Sandbox;
        Game? client = null;
        TerrainData Copy()
        {
            var src = map.SourceFile!;
            var m = MapFile.Load(File.ReadAllText(Path.IsPathRooted(src) ? src : Path.Combine(AppFolders.Data, "Maps", src)), "blast check copy");
            m.Validate();
            return m.Terrain!;
        }
        var clock = Stopwatch.StartNew();
        var now = 0.0;
        void Pump(double seconds)
        {
            var until = clock.Elapsed.TotalSeconds + seconds;
            do
            {
                var t = clock.Elapsed.TotalSeconds;
                var dt = Math.Clamp(t - now, 0.001, 0.1);
                now = t;
                server.Update(now, dt);
                client?.Update(now, dt);
                Thread.Sleep(1);
            }
            while (clock.Elapsed.TotalSeconds < until);
        }
        try
        {
            if (net)
            {
                client = new Game(NetPeer.Join("127.0.0.1", port), new Audio(), "Joiner", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id);
                client.DigMirror = Copy();
                server.DigMirror = Copy();
            }
            for (var wait = 0; wait < 120 && (server.Phase != MatchPhase.Playing || client != null && (client.Local == null || !server.Players.ContainsKey(client.LocalId))); wait++)
                Pump(0.25);
            Pump(0.5);
            Say(server.TerrainDigLive, $"the host's world digs ({map.Name})");
            var w = server.Constructs;
            var g = Game.DigGround!;
            var t = DiggingTable.Current;
            var pl = map.Planetoid;
            var spawn = map.Spawns.Count > 0 ? map.Spawns[0] : Vector3.Zero;
            Vector3 GroundAt(Vector3 p) => pl != null ? pl.GroundUnder(p) : p with { Y = map.Terrain!.Sample(p.X, p.Z) };
            var site = GroundAt(pl != null ? pl.Center + Vector3.Normalize(spawn - pl.Center) * (float)(pl.Radius + 50) : spawn);
            var up = pl != null ? Vector3.Normalize(site - pl.Center) : Vector3.UnitY;
            var side = Vector3.Normalize(Vector3.Cross(up, MathF.Abs(up.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY));
            Span<float> vol = stackalloc float[(int)GroundKind.COUNT];

            // 1. How hard the ground is down a line from the surface.
            Console.WriteLine($"blast check: {map.Name}, site {site.X:0.0},{site.Y:0.0},{site.Z:0.0}; table: dirt {t.Hardness[0]}, stone {t.Hardness[1]}, sand {t.Hardness[2]}, loose {t.LooseHardness}, layers [{string.Join(", ", t.Layers)}]");
            var layers = new HashSet<float>();
            var line = "  hardness down: ";
            foreach (var d in new[] { 0.5f, 2f, 4f, 6f, 9f, 12f, 16f, 20f })
            {
                var h = server.SculptHardness(site - up * d, t.ScoopRadius);
                line += $"{d:0.#} m {h:0.00}, ";
                if (d > t.StoneDepth + 1)
                    layers.Add(GroundHardness.Layer(site - up * d, t));
            }
            Console.WriteLine(line.TrimEnd(',', ' '));
            Say(server.SculptHardness(site - up * (t.StoneDepth + 2), t.ScoopRadius) >= t.Hardness[(int)GroundKind.Stone] * t.Layers.Min() - 0.01f, "stone under the stone depth is hard");
            var bands = new HashSet<float>();
            for (var d = 4f; d < 120; d += 2)
                bands.Add(GroundHardness.Layer(site - up * d, t));
            Say(bands.Count > 1, $"the rock layers differ with depth ({bands.Count} factors met in 120 m: {string.Join(", ", bands.OrderBy(x => x))})");

            // 2. A blast in rock: its crater, then the rubble.
            var openAt = site + side * 12 - up * 4;
            var ops0 = g.Ops.Count;
            var rubble0 = server.RubbleVolume;
            var crater = new DigOp(DigKind.Crater, openAt, 3).Quantised;
            Array.Clear(g.Loose);
            g.Measure(in crater, t.Ground, t.StoneDepth, vol);
            var stone = vol[(int)GroundKind.Stone];
            var cpu0 = SelfTest.ThreadCpu.NowMs(); // (this thread's CPU, less the JIT's: a round world's ground is made by a worker meanwhile)
            var jit0 = System.Runtime.JitInfo.GetCompilationTime(true).TotalMilliseconds;
            server.BlastCraterSized(openAt, 3);
            server.FinishWaitingCraters(); // (a round world's ground where nothing stood yet: made by a worker first, GameSandboxBlasting.cs)
            var ms = SelfTest.ThreadCpu.NowMs() - cpu0 - (System.Runtime.JitInfo.GetCompilationTime(true).TotalMilliseconds - jit0);
            var laid = server.RubbleVolume - rubble0;
            Console.WriteLine($"  open blast 3 m crater 4 m down: {stone:0.0} m3 of stone broken, {laid:0.0} m3 of rubble laid ({laid / MathF.Max(stone, 0.01f):0%}), {g.Ops.Count - ops0} ops, {ms:0.00} ms of CPU less JIT");
            Say(g.Ops.Count - ops0 == 2, "the crater and its rubble are two ops");
            Say(MathF.Abs(laid - stone * t.RubbleShare) < stone * t.RubbleShare * 0.35f, $"the rubble is about {t.RubbleShare:0%} of the stone");
            var floorHard = server.SculptHardness(openAt - up * (3 * TerrainEdits.CraterDepth) + up * 0.3f, t.ScoopRadius);
            Say(floorHard < 2f, $"the rubble digs as loose ground ({floorHard:0.00})");
            foreach (var r in new[] { 2f, 4f, 6f, 8f })
            {
                server.RubbleWorstMs = 0;
                var v0 = server.RubbleVolume;
                var c0 = SelfTest.ThreadCpu.NowMs();
                var waited0 = server.CratersWaited;
                server.BlastCraterSized(site - side * (10 + r * 4) - up * (r * 0.5f + 3), r);
                server.FinishWaitingCraters();
                if (server.CratersWaited > waited0)
                    Console.WriteLine($"  (the {r:0} m crater waited for its ground to be made by a worker)");
                Console.WriteLine($"  open blast {r:0} m crater {r * 0.5f + 3:0} m down: {SelfTest.ThreadCpu.NowMs() - c0:0.00} ms of CPU in all, its rubble's sizing {server.RubbleWorstMs:0.00} ms, {server.RubbleVolume - v0:0.0} m3 laid");
                Say(server.RubbleWorstMs < 8, $"the {r:0} m crater's rubble sizing is under a tick's 8 ms");
            }

            // 3. A Blast Charge down a drill hole, fired by a wired Switch on its own body.
            var collar = GroundAt(site - side * 12 + up * 5) - up * (t.StoneDepth + 1); // (a hole's collar in a pit's stone floor: the check stands it in the ground)
            w.NoteHole(collar, -up, 5);
            var rig = w.Create(collar + up * 0.02f, Quaternion.Identity)!;
            var charge = w.AddPart(rig, ConstructParts.Need("Blast Charge"), Vector3.Zero, 0);
            var swPart = w.AddPart(rig, ConstructParts.Need("Switch"), new Vector3(0.6f, 0, 0), 0);
            rig.Anchored = rig.Pinned = true;
            rig.Rebuild();
            if (pl != null)
            {
                rig.Rot = Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(Vector3.UnitY, up)), MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.UnitY, up), -1, 1)));
                rig.Wake();
            }
            var wired = ConstructRoutes.Add(w, rig, RouteType.Data, swPart, 255, CRoute.NoParent, 0, Vector3.Zero, [], charge, 255) >= 0;
            Say(wired, "a Switch wired into the charge");
            Pump(0.3);
            var rubble1 = server.RubbleVolume;
            ops0 = g.Ops.Count;
            var id = rig.Id;
            rig.Parts[swPart].State |= 1;
            rig.Wake();
            Pump(0.5);
            var holeLaid = server.RubbleVolume - rubble1;
            var gone = w.Get(id) is not { } r2 || r2.PartCount == 1;
            Say(holeLaid > 1, $"most of the rock it broke lies there as rubble");
            Console.WriteLine($"  charge down a 5 m hole: {g.Ops.Count - ops0} ops, {holeLaid:0.0} m3 of rubble, charge {(gone ? "used up" : "still there")}, holes left {w.HoleCount}");
            Say(g.Ops.Count - ops0 >= 1 && gone, "the switch fired the charge and it was used up");
            Say(holeLaid > 0, "the charge's crater left rubble in the rock");
            Say(w.HoleCount == 0, "the charge took the hole");

            // 4. One away from any hole blasts where it stands.
            var open2 = GroundAt(site + side * 30 + up * 5);
            var lone = w.Create(open2 + up * 0.02f, Quaternion.Identity)!;
            var c2 = w.AddPart(lone, ConstructParts.Need("Blast Charge"), Vector3.Zero, 0);
            var s2 = w.AddPart(lone, ConstructParts.Need("Switch"), new Vector3(0.6f, 0, 0), 0);
            lone.Anchored = lone.Pinned = true;
            lone.Rebuild();
            ConstructRoutes.Add(w, lone, RouteType.Data, s2, 255, CRoute.NoParent, 0, Vector3.Zero, [], c2, 255);
            Pump(0.3);
            ops0 = g.Ops.Count;
            lone.Parts[s2].State |= 1;
            lone.Wake();
            Pump(0.5);
            Say(g.Ops.Count - ops0 >= 1, $"a charge with no hole blasts in the open ({g.Ops.Count - ops0} ops)");

            // 5. The joined client's ground.
            if (client != null)
            {
                for (var wait = 0; wait < 40 && client.DigOpsRead < server.DigMirror!.Edits.Log.Count; wait++)
                    Pump(0.25);
                var a = server.DigMirror!.Edits.StateDigest();
                var b = client.DigMirror!.Edits.StateDigest();
                Say(a == b, $"the joined client's ground is the host's ({client.DigOpsRead} ops read, digests {a:x} and {b:x})");
            }
        }
        finally
        {
            client?.Dispose();
            map.RestoreProps();
        }
        Console.WriteLine(fails == 0 ? "blast check: passed" : $"blast check: {fails} failed");
        return fails;
    }
}
