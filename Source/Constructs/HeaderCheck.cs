using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--header-check [--map Tangle] [--size CM] [--width M] [--height M] [--down M] [--drift M] [--no-net] [--no-vehicles]</c>
/// (docs/sandbox/constructs/gathering-and-salvage.md "Road headers"; terrain brief K3): a road header's work on a real host's Sandbox world,
/// headless, with a client joined over loopback (its own copy of the planetoid). First a Cutter Drum (pressed <c>--size</c> across, 300 cm by
/// default), and a Gathering Apron on one posed body, the drum swept over the face a row at a time as an operator sweeps it,
/// held back while its backlog is high (the boom's hold): a <c>--width</c> by <c>--height</c> decline at 1 in 7 down <c>--down</c> metres from
/// a hillside over the ore body nearest the spawn, a turning bay at its foot and a level drift <c>--drift</c> metres on towards the ore. Prints
/// the bore cuts, ground and ore cut, where it went, the floor's flatness and the section's width down the line, the step's time and
/// allocation while cutting, and the drum's own hours against its rate. Then the shipped Militia Road Header is built at the drift's face,
/// its drum switched on and slewed across the face from the seat; and a Militia Ore Hauler is driven down the decline, turned in the bay,
/// backed under the header's tail chute, loaded, and driven back up and out. Last, the client's ground against the host's. Exit code: the
/// failures. Nothing is saved.
/// </summary>
public static class HeaderCheck
{
    public static int Cli(string[] args)
    {
        string? Flag(string f) => args.SkipWhile(a => !a.Equals(f, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
        float Num(string f, float def) => float.TryParse(Flag(f), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : def;
        var mapName = Flag("--map") ?? "Tangle";
        var size = (int)Num("--size", 300);
        var width = Num("--width", 6);
        var height = Num("--height", 4.5f);
        var down = Num("--down", 40);
        var driftLong = Num("--drift", 30);
        var net = !args.Any(a => a.Equals("--no-net", StringComparison.OrdinalIgnoreCase));
        var vehicles = !args.Any(a => a.Equals("--no-vehicles", StringComparison.OrdinalIgnoreCase));
        var fails = 0;
        void Say(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
            fails += ok ? 0 : 1;
        }
        if (Maps.Find(mapName) is not { Planetoid: { } pl } map)
        {
            Console.WriteLine($"header check: no planetoid map \"{mapName}\"");
            return 1;
        }
        var key = size == 100 ? "Cutter Drum" : $"Pressed Part (bit.drum round {size}x{size}x{size * 6 / 5} steel)";
        if (ConstructParts.Find(key) is not { Cutter: { IsDrum: true } } drumDef)
        {
            Console.WriteLine($"header check: no cutter drum \"{key}\" (a drum is pressed on the Bit die, its blank round, 5 cm steps)");
            return 1;
        }
        var cd = drumDef.Cutter!;
        if (2 * cd.Half > width - 0.1f || 2 * cd.Half > height - 0.1f)
        {
            Console.WriteLine($"header check: a {2 * cd.Half:0.0} m drum doesn't fit a {width} x {height} m bore");
            return 1;
        }
        map.RestoreProps();
        if (map.Sandbox != null && !args.Any(a => a.Equals("--wilds", StringComparison.OrdinalIgnoreCase)))
            map.Sandbox.Wilds = null; // (Tangle's wild zombies came down the drift and broke the header's beams: the check is of the machines; --wilds keeps them)
        World.SetMap(map);
        const ushort port = 26419; // (outside the self-tests' 26123-26311 and the other checks' 26411-26417)
        using var server = new Game(NetPeer.Host(port, 4), new Audio(), "Host", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id, bots: 0, mapId: map.Id) { MapVoteEnabled = false };
        server.Mode = GameMode.Sandbox;
        Game? client = null;
        if (net)
        {
            client = new Game(NetPeer.Join("127.0.0.1", port), new Audio(), "Joiner", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id);
            client.PlanetDigMirror = CopyOf(map); // (peers in one process share the map: the client digs a copy of its own)
        }
        var clock = Stopwatch.StartNew();
        var now = 0.0;
        var ticks = 0L;
        Action? before = null;
        double serverMs = 0;
        long serverBytes = 0;
        void Tick()
        {
            before?.Invoke();
            now += World.TickDt;
            var b0 = GC.GetAllocatedBytesForCurrentThread();
            var j0 = System.Runtime.JitInfo.GetCompilationTime(true);
            var c0 = SelfTest.ThreadCpu.NowMs();
            server.Update(now, World.TickDt);
            serverMs = SelfTest.ThreadCpu.NowMs() - c0 - (System.Runtime.JitInfo.GetCompilationTime(true) - j0).TotalMilliseconds; // (the host's step alone on this thread's CPU clock, the JIT left out; the client in this process is the player's machine)
            serverBytes = GC.GetAllocatedBytesForCurrentThread() - b0;
            client?.Update(now, World.TickDt);
            if (++ticks % 30 == 0 && client != null)
                Thread.Sleep(1); // (the loopback's packets)
        }
        void Run(float seconds)
        {
            for (var k = (int)(seconds * World.TickRate); k > 0; k--)
                Tick();
        }
        try
        {
            for (var wait = 0; wait < 400 && (server.Phase != MatchPhase.Playing || client != null && client.LocalId == byte.MaxValue); wait++)
                Run(0.25f);
            Run(1);
            var w = server.Constructs;
            w.CreativeRecycling = true; // (power as Creative gives it)
            Say(server.TerrainDigLive, $"the host's world digs ({map.Name}); client joined: {(client == null ? "not asked" : client.LocalId != byte.MaxValue ? "yes" : "NO")}");
            var field = w.Resources;
            var groundOnly = new QueryFilter(QueryLayers.StaticShapes | QueryLayers.Terrain);
            Vector3 UpAt(Vector3 p) => Vector3.Normalize(p - pl.Center);
            float Floor(Vector3 p, float reach = 12) // (metres from p down to the ground under it, or NaN)
            {
                var u = UpAt(p);
                var d = World.Query.Raycast(p, -u, reach, groundOnly);
                return float.IsFinite(d) && d < reach ? d : float.NaN;
            }
            float Wall(Vector3 p, Vector3 dir, float reach = 20)
            {
                var d = World.Query.Raycast(p, dir, reach, groundOnly);
                return float.IsFinite(d) && d < reach ? d : float.NaN;
            }

            // ---- The site: the ore body nearest the spawn; the portal on the ground behind it, so the drift's line runs into it.
            var spawn = map.Spawns.Count > 0 ? map.Spawns[0] : pl.Center + Vector3.UnitY * (float)pl.Radius;
            var di = -1;
            if (field != null)
            {
                var best = float.MaxValue;
                for (var i = 0; i < field.DepositCount; i++)
                    if (field.KindOf(i).Body is { DrillOnly: false } && Vector3.DistanceSquared(field.MiddleOf(i), spawn) is var d && d < best)
                        (best, di) = (d, i);
            }
            var oreMid = di >= 0 ? field!.MiddleOf(di) : pl.GroundUnder(spawn);
            var oreUp = UpAt(oreMid);
            var north = Vector3.Normalize(Vector3.Cross(MathF.Abs(oreUp.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY, oreUp));
            var run = down * 7; // (a 1 in 7 decline: 7 m along for each metre down)
            var bayLong = 30f;
            // The heading whose whole line, decline, bay and drift, stays under the most ground (the least cover past its first 50 m).
            var (east, portal, cover) = (north, Vector3.Zero, float.NegativeInfinity);
            for (var k = 0; k < 16; k++)
            {
                var dir = Vector3.Transform(north, Quaternion.CreateFromAxisAngle(oreUp, k * MathF.PI / 8));
                var p0 = pl.GroundUnder(oreMid - dir * (run + bayLong + driftLong * 0.5f) + oreUp * 200);
                var u0 = UpAt(p0);
                var f0 = Vector3.Normalize(dir - Vector3.Dot(dir, u0) * u0);
                var sl = Vector3.Normalize(f0 * 7 - u0);
                var least = float.MaxValue;
                for (var t = 50f; t < run + bayLong + driftLong; t += 10)
                {
                    var floorAt = t < run ? p0 + sl * (t / Vector3.Dot(sl, f0)) : p0 + sl * (run / Vector3.Dot(sl, f0)) + f0 * (t - run);
                    least = MathF.Min(least, Vector3.Distance(pl.GroundUnder(floorAt + UpAt(floorAt) * 200), pl.Center) - Vector3.Distance(floorAt, pl.Center));
                }
                if (least > cover)
                    (east, portal, cover) = (dir, p0, least);
            }
            var up = UpAt(portal);
            var fwd = Vector3.Normalize(east - Vector3.Dot(east, up) * up);
            var right = Vector3.Cross(fwd, up);
            var slope = Vector3.Normalize(fwd * 7 - up);
            Console.WriteLine($"header check: {map.Name}, {(di >= 0 ? field!.BodyText(di) : "no ore body (ground only)")}; portal {portal.X:0.0} {portal.Y:0.0} {portal.Z:0.0}; {drumDef.Name}: {2 * cd.Half:0.00} m head, {cd.Rate:0.##} m3/s in dirt, {drumDef.PowerDraw / 1000f:0} kW");
            Console.WriteLine($"  the line keeps {cover:0.0} m of ground over its floor at its least (past its first 50 m)");
            Console.WriteLine($"  bore: {width} x {height} m, 1 in 7 down {down} m ({run:0} m), a {bayLong} m bay {width * 4} m wide, a {driftLong} m drift");

            // ---- The rig: the drum's axis along the body's -z, the apron under and behind it (no chute: a chute pours what it holds onto
            // the floor behind as ground, and the rig's would heap it in the bore; the shipped header's chute is tried below).
            var c = w.Create(portal + up * 30, Quaternion.Identity)!;
            var drumRot = Rot24.Nearest(Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2), out _);
            var drum = w.AddPart(c, drumDef, Vector3.Zero, drumRot);
            var apron = w.AddPart(c, ConstructParts.Need("Gathering Apron"), new Vector3(0, -cd.Half - 0.6f, 3), 0);
            c.Anchored = c.Pinned = true;
            c.Rebuild();
            Say(c.CutterCount == 1 && c.Cutters![0].Part == drum, $"the body found its drum ({c.CutterCount} cutter)");
            var midLocal = Rot24.Apply(drumRot, (cd.Root + cd.Nose) * 0.5f);
            var len = Vector3.Distance(cd.Root, cd.Nose);
            var r = cd.Half;
            var tbl = RecyclingTable.Current;
            string Held(Construct b, int part) => w.StoreOf(b, part) is { Amount: > 0 } st ? $"{st.Amount} {tbl.NameOf(st.Material)}" : "empty";
            Quaternion Facing(Vector3 axis, Vector3 u)
            {
                var z = -Vector3.Normalize(axis);
                var x = Vector3.Normalize(Vector3.Cross(u, z));
                var y = Vector3.Cross(z, x);
                return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));
            }
            void Pose(Vector3 headMid, Vector3 axis)
            {
                var q = Facing(axis, up);
                c.PrevPos = c.Pos;
                c.Rot = q;
                c.Pos = headMid - Vector3.Transform(midLocal, q);
                c.Wake();
            }

            // The way the drum goes: per slice, sump in along the bore's line, then rows across the face, snaking.
            var path = new List<(Vector3 At, Vector3 Axis)>();
            var rowStep = MathF.Max(0.2f, 1.3f * r); // (rows overlapping, as an operator lays them: no ribs left between)
            var adv = MathF.Max(0.2f, 0.7f * len);
            void Section(Vector3 floorMid, Vector3 axis, float wide, ref bool upward)
            {
                var half = MathF.Max(0, wide * 0.5f - 0.8f * r); // (the head a little past the wall line at its middle: the wall stands its width over the floor)
                var lowA = GroundBore.FloorDrop * r;
                var highA = MathF.Max(lowA, height - r);
                var rows = Math.Max(1, (int)MathF.Ceiling((highA - lowA) / rowStep) + 1);
                for (var k = 0; k < rows; k++)
                {
                    var row = upward ? k : rows - 1 - k;
                    var a = rows == 1 ? lowA : lowA + (highA - lowA) * row / (rows - 1);
                    var side = (k % 2 == 0) == upward ? -1 : 1;
                    path.Add((floorMid + up * a + right * (half * side), axis));
                    path.Add((floorMid + up * a + right * (-half * side), axis));
                }
                upward = !upward;
            }
            var goingUp = true;
            // The decline: its floor from the portal down along the slope (the head's middle sits half its length behind the face).
            // Its foot eases into the level over a vertical curve (a parabola tangent to both floors, Curve metres long), as a road is
            // laid: a sharp knee at 1 in 7 grounds a long truck's overhang between its axles.
            const float Curve = 12;
            var declineLen = run / Vector3.Dot(slope, fwd);
            var foot = portal + slope * declineLen;
            for (var s = 0f; s <= declineLen - Curve * 0.5f; s += adv)
                Section(portal + slope * s, slope, width, ref goingUp);
            for (var u = 0f; u < Curve; u += adv) // (from its start: begun a slice on, a slab of the decline's floor was left standing across the bore)
                Section(foot - slope * (Curve * 0.5f) + slope * u + (fwd - slope) * (u * u / (2 * Curve)), Vector3.Normalize(slope + (fwd - slope) * (u / Curve)), width, ref goingUp);
            // The bay: level, four bores wide; then the drift on to the ore, level.
            for (var s = Curve * 0.5f; s <= bayLong; s += adv * 0.5f) // (half slices: the bay's 21 m rows at whole ones left 0.45 m ribs across its floor every other slice, and a hauler's 0.45 m wheels stall at them)
                Section(foot + fwd * s, fwd, width * 4, ref goingUp);
            var driftStart = foot + fwd * bayLong;
            for (var s = adv; s <= driftLong; s += adv)
                Section(driftStart + fwd * s, fwd, width, ref goingUp);
            var face = driftStart + fwd * driftLong;
            // Last, the clean-up pass: the head lifted back to the open cut by the portal (under 6 m of cover the roof falls in and the walls
            // slump onto the floor) and swept up the decline's floor a slice at a time, turned up the slope, as an operator clears it.
            var low = GroundBore.FloorDrop * r;
            var cleanFrom = 0f;
            for (var s = 0f; s <= declineLen; s += 2)
                if (Vector3.Distance(pl.GroundUnder(portal + slope * s + UpAt(portal + slope * s) * 200), pl.Center) - Vector3.Distance(portal + slope * s + up * height, pl.Center) < TerrainEdits.MinRoof)
                    cleanFrom = s + 4;
            cleanFrom = MathF.Min(cleanFrom, declineLen);
            var flip = 1f;
            var jumped = false;
            for (var s = cleanFrom; s >= 0; s -= adv)
            {
                var half = MathF.Max(0, width * 0.5f - 0.8f * r);
                if (!jumped)
                    path.Add((portal + slope * s + up * low + right * (half * flip), Vector3.Zero)); // (a jump: lifted there, not walked)
                jumped = true;
                path.Add((portal + slope * s + up * low + right * (half * flip), -slope));
                path.Add((portal + slope * s + up * low - right * (half * flip), -slope));
                flip = -flip;
            }

            // Walk the path at the drum's rate (across the face its length by its diameter a second; along it its round), held while its backlog is high.
            var depth0 = Vector3.Distance(portal, foot);
            Console.WriteLine($"  the drum's way: {path.Count} points, rows {rowStep:0.00} m apart, slices {adv:0.00} m");
            var ops0 = server.DigOps;
            var cuts0 = ConstructCutters.DrumCuts;
            var (ore0, ground0) = (ConstructCutters.CutOre, ConstructCutters.CutGround);
            var oreLeft0 = di >= 0 ? field!.LeftOf(di) : 0;
            Pose(path[0].At + up * 40, path[0].Axis); // (well over the ground: the step standing, for its allocation)
            long idleBytes = 0;
            for (var k = 0; k < World.TickRate * 3; k++)
            {
                Tick();
                if (k >= World.TickRate)
                    idleBytes += serverBytes;
            }
            Pose(path[0].At, path[0].Axis);
            for (var k = 0; k < World.TickRate; k++)
                Tick();
            double worst = 0;
            long cutTicks = 0, heldTicks = 0, bytes = 0, over = 0;
            var lastOps = server.DigOps;
            var (gcs, slow) = (GC.CollectionCount(0), 0);
            long quietBytes = 0, quietTicks = 0, hauled = 0;
            float backlogMax = 0;
            var at = path[0].At;
            var reportEvery = Math.Max(1, path.Count / 12);
            for (var n = 1; n < path.Count; n++)
            {
                var (to, axis) = path[n];
                if (axis == Vector3.Zero)
                {
                    at = to; // (lifted over to the next pass)
                    continue;
                }
                var fromAxis = path[n - 1].Axis == Vector3.Zero ? axis : path[n - 1].Axis;
                var leg = to - at;
                var along = MathF.Abs(Vector3.Dot(leg, Vector3.Normalize(axis)));
                var across = MathF.Sqrt(MathF.Max(0, leg.LengthSquared() - along * along));
                // Seconds for the leg at the rate in dirt; the backlog's hold slows it where the ground is harder.
                var secs = MathF.Max(across * 2 * r * MathF.Max(len, r), along * MathF.PI * r * r) / cd.Rate;
                var steps = Math.Max(1, (int)MathF.Ceiling(secs * World.TickRate));
                var step = leg / steps;
                for (var k = 0; k < steps;)
                {
                    ref var ct = ref c.Cutters![0];
                    if (ct.Backlog > 2 * r * MathF.Max(len, r) * 0.5f && heldTicks < 60L * 60 * 60 * 24)
                    {
                        heldTicks++; // (the boom held: the operator waits for the picks)
                    }
                    else
                    {
                        at += step;
                        k++;
                    }
                    Pose(at, Vector3.Normalize(Vector3.Lerp(fromAxis, axis, MathF.Min(1, (k + 1f) / steps))));
                    Tick();
                    var ms = serverMs;
                    var made = serverBytes;
                    bytes += made;
                    if (server.DigOps == lastOps)
                        (quietBytes, quietTicks) = (quietBytes + made, quietTicks + 1);
                    cutTicks++;
                    foreach (var store in (ReadOnlySpan<int>)[drum, apron])
                        if (w.StoreOf(c, store) is { Amount: > 0 } st)
                        {
                            hauled += st.Amount; // (the belt's hauler takes it away: no heaps in the bore)
                            st.Amount = 0;
                        }
                    if (ms > 8)
                    {
                        var gc = GC.CollectionCount(0) != gcs;
                        over += gc ? 0 : 1;
                        if (++slow <= 4)
                            Console.WriteLine($"  slow tick {ms:0.00} ms: {server.DigOps - lastOps} ground ops in it, drum {(c.Cutters![0].Engaged ? "in the face" : "in the open")}{(gc ? ", a garbage collection in it" : "")}");
                    }
                    gcs = GC.CollectionCount(0);
                    worst = Math.Max(worst, ms);
                    lastOps = server.DigOps;
                    backlogMax = MathF.Max(backlogMax, c.Cutters![0].Backlog);
                }
                at = to;
                if (n % reportEvery == 0)
                    Console.WriteLine($"  {n * 100 / path.Count}%: {cutTicks / (float)World.TickRate / 3600:0.00} h of cutting, {ConstructCutters.DrumCuts - cuts0} bore cuts, {server.DigOps - ops0} ops; drum {Held(c, drum)}, apron {Held(c, apron)}; {(c.Cutters![0].Engaged ? $"in the face, backlog {c.Cutters[0].Backlog:0.00} m3" : "in the open")}");
            }
            for (var k = 0; k < World.TickRate * 2; k++)
                Tick();
            var cuts = ConstructCutters.DrumCuts - cuts0;
            var hours = cutTicks / (float)World.TickRate / 3600;
            Console.WriteLine($"  cut: {cuts} bore cuts ({server.DigOps - ops0} ground ops) in {hours:0.00} h of the drum's time ({heldTicks * 100 / Math.Max(1, cutTicks)}% of it held by its backlog, peak {backlogMax:0.00} m3); {ConstructCutters.CutOre - ore0:N0} units of ore and {ConstructCutters.CutGround - ground0:N0} of ground");
            Say(cuts > 0, "the drum laid bore cuts as it went");
            if (di >= 0)
                Console.WriteLine($"  ore: the {field!.KindOf(di).Name} body went from {oreLeft0:N0} to {field.LeftOf(di):N0}");
            var bundles = w.Bodies.Count(b => b.PartCount == 1 && b.DefOf(0).Name == ConstructStorage.MaterialBundle);
            Console.WriteLine($"  spoil: drum {Held(c, drum)}, apron {Held(c, apron)}; {hauled:N0} units taken off the apron as a belt to a hauler would; {bundles} material bundles; {ConstructCutters.CutGround - ground0 + ConstructCutters.CutOre - ore0:N0} units paid out");
            Say(ConstructCutters.CutGround - ground0 + ConstructCutters.CutOre - ore0 > 0, "the cuts paid out what they cut (into the drum's bin, on to the apron)");
            Console.WriteLine($"  step: worst host tick {worst:0.00} ms of CPU while cutting (JIT left out), {slow} ticks over 8 ms ({over} without a collection in them); the host step allocated {bytes / (double)Math.Max(1, cutTicks):0.0} B a tick cutting ({quietBytes / (double)Math.Max(1, quietTicks):0.0} in ticks that laid no cut), {idleBytes / (double)(World.TickRate * 2):0.0} B a tick with the drum in the open");
            Say(over == 0, $"no cutting tick past 8 ms (worst {worst:0.00} ms)");

            // ---- The bore as cut: the floor under its line and the walls either side, every 4 m.
            w.Remove(c);
            Run(1);
            var lineLen = Vector3.Distance(portal, foot);
            var (worstFloor, narrow, wide, samples, roofless, thin, narrowAt) = (0f, float.MaxValue, 0f, 0, 0, 0, 0f);
            var floorText = "";
            for (var s = 4f; s < lineLen + bayLong + driftLong - 2; s += 4)
            {
                var floorAt = s < lineLen ? portal + slope * s : s < lineLen + bayLong ? foot + fwd * (s - lineLen) : driftStart + fwd * (s - lineLen - bayLong);
                var mid = floorAt + up * 1.5f;
                var f = Floor(mid);
                var dev = float.IsNaN(f) ? float.NaN : f - 1.5f;
                var roof = Wall(mid, up, 30);
                roofless += float.IsNaN(roof) ? 1 : 0;
                var across = Wall(mid, right) + Wall(mid, -right);
                var coverAt = Vector3.Distance(pl.GroundUnder(mid + UpAt(mid) * 200), pl.Center) - Vector3.Distance(floorAt + UpAt(floorAt) * height, pl.Center);
                if (float.IsNaN(roof) || coverAt < TerrainEdits.MinRoof)
                {
                    if (samples % 6 == 0)
                        floorText += $"{s:0} m: {(float.IsNaN(roof) ? "open cut" : $"{coverAt:0.0} m cover")}, floor {dev:+0.00;-0.00}; ";
                    samples++;
                    thin++;
                    continue; // (under 6 m of cover the roof falls in and the walls slump: no tunnel's shape to judge)
                }
                if (!float.IsNaN(dev) && !float.IsNaN(across))
                    worstFloor = MathF.Max(worstFloor, MathF.Abs(dev));
                if (!float.IsNaN(across) && (s < lineLen || s > lineLen + bayLong))
                {
                    if (across < narrow)
                        narrowAt = s;
                    (narrow, wide) = (MathF.Min(narrow, across), MathF.Max(wide, across));
                }
                samples++;
                if (samples % 6 == 1)
                    floorText += $"{s:0} m: floor {dev:+0.00;-0.00}, across {across:0.0}, roof {(float.IsNaN(roof) ? "open" : $"{roof + 1.5f:0.0}")}; ";
            }
            Console.WriteLine($"  the bore: {floorText.TrimEnd(' ', ';')}");
            // Steps in the floor along the decline: every 0.5 m in three lanes, the rise from the last sample off the line's own (one sample
            // every 4 m read a staircase of level cuts, 0.15-0.27 m a slice, as flat; a loaded hauler stalled climbing it).
            var (worstStep, stepAt, bayLip) = (0f, 0f, 0f);
            for (var lane = -1; lane <= 1; lane++)
            {
                var last = float.NaN;
                for (var s = 0f; s < lineLen + Curve; s += 0.5f)
                {
                    var floorAt = (s < lineLen ? portal + slope * s : foot + fwd * (s - lineLen)) + right * (lane * MathF.Min(1.3f, width * 0.5f - 0.6f));
                    var mid = floorAt + up * 1.5f;
                    var coverAt = Vector3.Distance(pl.GroundUnder(mid + UpAt(mid) * 200), pl.Center) - Vector3.Distance(floorAt + UpAt(floorAt) * height, pl.Center);
                    var f = coverAt < TerrainEdits.MinRoof ? float.NaN : Floor(mid);
                    var rise = float.IsNaN(f) || float.IsNaN(last) ? 0 : MathF.Abs(f - last);
                    if (s > lineLen + Curve * 0.5f - 2)
                        bayLip = MathF.Max(bayLip, rise); // (into the bay: the check's own wide rows sit about 0.2 m under the curve's end)
                    else if (rise > worstStep)
                        (worstStep, stepAt) = (rise, s);
                    last = f;
                }
            }
            Console.WriteLine($"  floor steps down the decline: worst {worstStep:0.00} m between samples 0.5 m apart (at {stepAt:0.0} m); into the bay {bayLip:0.00} m");
            Say(worstStep < 0.1f, $"the decline's floor has no steps (worst {worstStep:0.00} m in 0.5 m)");
            Console.WriteLine($"  floor within {worstFloor:0.00} m of its line under a roof ({samples - thin} of {samples} points, the rest under less than {TerrainEdits.MinRoof} m of cover); across {narrow:0.0} (at {narrowAt:0} m) to {wide:0.0} m (decline and drift); {roofless} open to the sky (a roof under 6 m falls in)");
            Say(worstFloor < 0.35f, $"the floor is flat along its line (worst {worstFloor:0.00} m off)");
            Say(narrow > width - 0.6f && narrow < 999, $"the bore is its width all along ({narrow:0.0} m at its narrowest, {width} asked)");

            var spilt = w.Bodies.Where(b => b.PartCount == 1 && b.DefOf(0).Name == ConstructStorage.MaterialBundle).ToList();
            foreach (var b in spilt)
                w.Remove(b); // (what the rig's full bin threw off: cleared, as a loader would, so the machines meet a clean floor)
            Console.WriteLine($"  {spilt.Count} material bundles cleared off the floor before the machines");
            Run(1);
            if (vehicles)
                fails += Machines(server, w, () => Tick(), Run, f => before = f, map, pl, portal, foot, fwd, up, right, slope, bayLong, driftStart, face, width);
            before = null;

            // ---- The client's ground.
            if (client != null)
            {
                for (var wait = 0; wait < 120 && client.DigOpsRead < pl.Edits.Log.Count; wait++)
                    Run(0.25f);
                var a = pl.Edits.StateDigest();
                var b = client.PlanetDigMirror!.Edits.StateDigest();
                Say(a == b, $"the joined client's ground is the host's ({client.DigOpsRead} of {pl.Edits.Log.Count} ops read, digests {a:x} and {b:x})");
            }
        }
        finally
        {
            client?.Dispose();
            map.RestoreProps();
            World.SetMap(Maps.All[0]);
        }
        Console.WriteLine(fails == 0 ? $"header check: ok ({clock.Elapsed.TotalSeconds:0} s)" : $"header check: {fails} failure(s) ({clock.Elapsed.TotalSeconds:0} s)");
        return fails;
    }

    /// <summary>The shipped Road Header at the drift's face, and an Ore Hauler driven in, turned in the bay, backed under its chute, loaded and driven out.</summary>
    private static int Machines(Game server, ConstructWorld w, Action tick, Action<float> run, Action<Action?> before, Map map, Planetoid pl, Vector3 portal, Vector3 foot, Vector3 fwd, Vector3 up, Vector3 right, Vector3 slope, float bayLong, Vector3 driftStart, Vector3 face, float width)
    {
        var fails = 0;
        void Say(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
            fails += ok ? 0 : 1;
        }
        var tbl = RecyclingTable.Current;
        string Held(Construct b, int part) => w.StoreOf(b, part) is { Amount: > 0 } st ? $"{st.Amount} {tbl.NameOf(st.Material)}" : "empty";
        int Amount(Construct b, int part) => w.StoreOf(b, part)?.Amount ?? 0;
        float Yaw(Vector3 dir) => MathF.Atan2(-Vector3.Dot(dir, right), -Vector3.Dot(dir, fwd)); // (a vehicle's yaw about the site's up, -z forward)
        Vector3 Flat(Vector3 v) => v - Vector3.Dot(v, up) * up;
        float Along(Vector3 p) => Vector3.Dot(p - portal, fwd);
        Construct? Build(string name, Vector3 at, Vector3 facing)
        {
            var gen = VehicleKit.VehicleRegistry.Find(name)!;
            var bp = ConstructBuild.ParseBlueprint(VehicleKit.VehicleRegistry.Make(gen, 1).Text(), name + ".json");
            // The build's yaw is about its own frame at the spot (on a round world not the site's): built once, its seat's heading
            // measured against the way wanted, and built again turned by what it was off (each way, keeping the better).
            float Off(Construct c)
            {
                var f = Flat(Vector3.Transform(c.SeatForward(), c.Rot));
                return MathF.Atan2(Vector3.Dot(Vector3.Cross(f, facing), up), Vector3.Dot(f, facing));
            }
            var yaw = Yaw(facing);
            var b = server.SandboxVehicleBuild(255, at, yaw, bp, null, null, out var why);
            for (var round = 0; round < 2 && b != null && MathF.Abs(Off(b)) > 0.03f; round++)
            {
                var off = Off(b);
                w.Remove(b);
                var b1 = server.SandboxVehicleBuild(255, at, yaw + off, bp, null, null, out why);
                if (b1 != null && MathF.Abs(Off(b1)) < MathF.Abs(off))
                {
                    (b, yaw) = (b1, yaw + off);
                    continue;
                }
                if (b1 != null)
                    w.Remove(b1);
                b = server.SandboxVehicleBuild(255, at, yaw - off, bp, null, null, out why);
                yaw -= off;
            }
            if (b == null)
                Console.WriteLine($"  the {name} doesn't build at {at.X:0.0} {at.Y:0.0} {at.Z:0.0}: {why}");
            return b;
        }
        int Part(Construct b, string name) => Enumerable.Range(0, b.PartCount).FirstOrDefault(i => b.DefOf(i).Name == name, -1);
        float Tilt(Construct b) => MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Transform(Vector3.UnitY, b.Rot), up), -1, 1)) * 180 / MathF.PI;

        // ---- The host: alive, and moved from seat to seat (one driver, as one player would be).
        if (server.Local is { Alive: false } dead)
        {
            dead.ImmuneUntil = 1e9;
            server.RequestRespawn();
            for (var t = 0; t < 40 && server.Local is not { Alive: true }; t++)
                run(0.25f);
        }
        if (server.Local is not { Alive: true } me)
        {
            Say(false, "the host's player never spawned");
            return fails;
        }
        me.ImmuneUntil = 1e9;
        var roll = 0;
        Buttons keys = 0;
        Construct? seatedIn = null;
        var seatedAt = -1;
        before(() =>
        {
            server.SandboxHands.Hand(me.Id).SeatKeys = (ushort)(roll == 0 ? 0 : roll > 0 ? ConstructParts.KeyRollRight : ConstructParts.KeyRollLeft); // (E or Q held in the seat, as the client's SeatKeys message sets it)
            server.HeldButtons = keys; // (the host's own drive keys)
        });
        bool Sit(Construct b, int seat)
        {
            if (w.Get(b.Id) != b || seat < 0 || seat >= b.PartCount)
            {
                Console.WriteLine($"  no seat to take on the {(b.PartCount > 0 ? b.DefOf(0).Name : "body")} ({b.PartCount} parts left, seat {seat})");
                return false;
            }
            if (seatedIn != null && w.Get(seatedIn.Id) == seatedIn && seatedAt >= 0 && seatedAt < seatedIn.PartCount)
            {
                seatedIn.Parts[seatedAt].SitterPlus1 = 0;
                server.SandboxHands.StopDriving(seatedIn);
            }
            (keys, roll) = (0, 0);
            ref var hand = ref server.SandboxHands.Hand(me.Id);
            hand.SeatBody = b.Id;
            hand.SeatPart = (ushort)seat;
            b.Parts[seat].SitterPlus1 = (byte)(me.Id + 1);
            b.Driver = me.Id;
            b.DriverSeat = seat;
            me.Teleport(ConstructEdits.SeatFeet(b, seat));
            b.Wake();
            (seatedIn, seatedAt) = (b, seat);
            return true;
        }

        // ---- The Road Header, built in the drift 9 m short of the face (its drum 3-4 m short of it), driven on until its drum
        // bites. (Tracks stall on a planetoid's dug floor now and then, the shipped Militia Excavator's too, so it is not driven far.)
        var header = Build("Militia Road Header", face - fwd * 9, fwd);
        if (header == null)
            return 1;
        run(3);
        var hd = Part(header, "Cutter Drum");
        var ap = Part(header, "Gathering Apron");
        var ch = Part(header, CallOfSlop.VehicleKit.Generators.RoadHeader.TailChute);
        var sw = Part(header, "Switch");
        var lever = Part(header, "Analog Lever");
        var table = Part(header, "Turntable 3x3 Medium");
        var boomHinge = Part(header, CallOfSlop.VehicleKit.Generators.Excavator.BigHinge);
        var hseat = header.DriveSeat;
        int Joint(int part) => Enumerable.Range(0, header.JointCount).FirstOrDefault(j => header.Joints[j].Hinge == part, -1);
        float Deg(int part) => Joint(part) is var j and >= 0 ? header.Joints[j].Angle * 180 / MathF.PI : float.NaN;
        Console.WriteLine($"  Road Header: {Along(face) - Along(header.WorldCom):0.0} m short of the face, {header.PartCount} parts, {header.Mass:0} kg, tilt {Tilt(header):0.0} deg; belt links {Enumerable.Range(0, header.RouteCount).Count(i => header.Routes[i].Type == RouteType.Belt)}");
        Say(hd >= 0 && ap >= 0 && ch >= 0 && sw >= 0 && lever >= 0 && hseat >= 0 && boomHinge >= 0, "the Road Header has its drum, apron, chute, switch, lever, boom hinge and a driving seat");
        if (hd < 0 || ap < 0 || ch < 0 || sw < 0 || lever < 0 || hseat < 0 || boomHinge < 0)
            return fails;
        Say(Tilt(header) < 8, $"it stands on the drift's floor ({Tilt(header):0.0} deg off level)");
        Sit(header, hseat);
        void Lever(float v)
        {
            AnalogLever.SetValue(ref header.Parts[lever], header.DefOf(lever), v);
            header.Wake();
        }
        header.Parts[sw].State |= 1;
        header.Wake();
        var cuts0 = ConstructCutters.DrumCuts;
        var paid0 = ConstructCutters.CutGround + ConstructCutters.CutOre;
        Lever(0.5f); // (the handle in its middle: the boom level, the drum clear of the floor as it drives in)
        run(3);
        var start = Along(header.WorldCom);
        keys = Buttons.Forward;
        var (topSpeed, topRpm) = (0f, 0f);
        float Heading(Construct b)
        {
            var f = Vector3.Transform(b.SeatForward(), b.Rot);
            return MathF.Atan2(Vector3.Dot(f, right), Vector3.Dot(f, fwd));
        }
        var parts0 = header.PartCount;
        bool AtFace() // (its drum in the ground within its own length of the face: it has driven up and bitten, not scraped the floor on the way)
        {
            var dp = header.Pos + Vector3.Transform(header.Parts[hd].Pos, header.Rot);
            return header.Cutters![0].Engaged && Along(dp) > Along(face) - 2;
        }
        for (var t = 0; t < 90 * 4 && !AtFace() && header.PartCount == parts0; t++)
        {
            // Held on the drift's line as a driver holds a tracked machine: steered at a point 20 m on along it, a tap of the stick at a
            // time (a held pivot stalls the tracks in first gear).
            var err = MathF.Atan2(-Vector3.Dot(header.WorldCom - foot, right), 20) - Heading(header);
            keys = Buttons.Forward | (t % 3 != 0 ? 0 : err > 0.06f ? Buttons.Left : err < -0.06f ? Buttons.Right : 0); // (a skid steer's Left turns its heading as measured here up)
            run(0.25f);
            (topSpeed, topRpm) = (MathF.Max(topSpeed, header.Vel.Length()), MathF.Max(topRpm, header.Rpm));
            if (t % 20 == 19)
                Console.WriteLine($"    {(t + 1) / 4} s: {Along(header.WorldCom) - start:0.0} m in, {Vector3.Dot(header.WorldCom - foot, right):0.0} right, heading {Heading(header) * 180 / MathF.PI:0}, {header.Vel.Length():0.0} m/s, rpm {header.Rpm:0}, gear {header.Gear}, tilt {Tilt(header):0}, wheels {header.WheelCount} keys {keys}, {header.DriveProblem}");
        }
        keys = 0;
        Console.WriteLine($"  driving in: top {topSpeed:0.0} m/s, {topRpm:0} rpm, tilt {Tilt(header):0.0} deg");
        run(1);
        Console.WriteLine($"  drove in {Along(header.WorldCom) - start:0.0} m to the face; boom {Deg(boomHinge):0} deg; {ConstructCutters.DrumCuts - cuts0} bore cuts; seated {header.SeatOf(me.Id) == hseat}, driver {header.Driver}, rpm {header.Rpm:0}{(header.DriveProblem.Length > 0 ? ", " + header.DriveProblem : "")}");
        Say(AtFace() || ConstructCutters.DrumCuts > cuts0 && Along(header.Pos + Vector3.Transform(header.Parts[hd].Pos, header.Rot)) > Along(face) - 2, "it drove up to the face and its drum bit");
        if (header.PartCount != parts0)
        {
            Say(false, $"the Road Header held together driving into the face ({header.PartCount} of {parts0} parts left)");
            return fails;
        }
        // Slew the house across the face and back at three heights, floor first, then sump on a little.
        var house0 = Deg(table);
        var swingMax = 0f;
        void Sweep(float[] levels)
        {
            foreach (var lv in levels)
            {
                Lever(lv);
                run(3);
                foreach (var sense in new[] { 1, -1, -1, 1 })
                {
                    roll = sense;
                    for (var q = 0; q < 10; q++)
                    {
                        run(0.25f);
                        swingMax = MathF.Max(swingMax, MathF.Abs(Deg(table) - house0));
                    }
                }
                roll = 0;
                run(0.5f);
            }
            keys = Buttons.Forward;
            run(1);
            keys = 0;
            run(1);
        }
        Sweep([1f, 0.8f, 0.6f, 0.4f]);
        run(3);
        if (w.Get(header.Id) != header || header.PartCount <= hd || header.DefOf(hd).Name != "Cutter Drum")
        {
            Say(false, $"the Road Header held together ({header.PartCount} parts left)");
            return fails;
        }
        var hcuts = ConstructCutters.DrumCuts - cuts0;
        var bundles = w.Bodies.Count(b => b.PartCount == 1 && b.DefOf(0).Name == ConstructStorage.MaterialBundle);
        Console.WriteLine($"  Road Header at the face: boom {Deg(boomHinge):0} deg, the house slewed up to {swingMax:0} deg either way; {hcuts} bore cuts, {ConstructCutters.CutGround + ConstructCutters.CutOre - paid0:N0} units paid; drum {Held(header, hd)}, apron {Held(header, ap)}, chute {Held(header, ch)}; {bundles} bundles in the world; look: {ConstructCutters.Look(header, hd, header.DefOf(hd), w.StoreOf(header, hd)!)}");
        Say(hcuts > 4, $"the Road Header's drum cut the face as its house slewed and its boom luffed ({hcuts} bore cuts)");
        Say(Amount(header, ap) + Amount(header, ch) > 0 || bundles > 0, "what it cut went to the apron and on along the belt to the chute (or off its lip)");

        // ---- The Ore Hauler: built on the decline 20 m in (past the cut's mouth) facing up it, and backed down it, through the bay and up
        // the drift until its bed is under the header's tail chute, as a truck backs to a loader underground; then loaded and driven out.
        var floorHit = World.Query.Raycast(portal + slope * 20 + up * 2, -up, 6, new QueryFilter(QueryLayers.StaticShapes | QueryLayers.Terrain));
        var hauler = Build("Militia Ore Hauler", portal + slope * 20 + up * (2.3f - (float.IsFinite(floorHit) ? floorHit : 2)), -fwd);
        if (hauler == null)
            return fails + 1;
        var bed = Part(hauler, "Tipper Body");
        run(3);
        if (hauler.DriveSeat < 0 || !hauler.CanDrive)
        {
            Say(false, $"the hauler can't drive: {hauler.DriveProblem}");
            return fails;
        }
        if (!Sit(hauler, hauler.DriveSeat))
            return fails + 1;
        var unsticks = 0;
        Vector3 Ahead() => Vector3.Normalize(Vector3.Transform(hauler.SeatForward(), hauler.Rot));
        Vector3 BedAt() => hauler.Pos + Vector3.Transform(hauler.Parts[bed].Pos, hauler.Rot);
        // Pure pursuit on the floor's plan: steer for the next point of the way; reversing, steer the other way.
        bool Follow(List<Vector3> way, bool back, float seconds, float slowAt, Func<bool> done, float top = 6)
        {
            var i = 0;
            var (still, backing) = (0, 0);
            for (var t = 0; t < seconds * World.TickRate; t++)
            {
                if (done())
                {
                    keys = 0;
                    return true;
                }
                if (backing > 0)
                {
                    backing--; // (stuck: the other way a few seconds, the wheel the other way, as a driver backs and fills)
                    tick();
                    continue;
                }
                if (t % 6 == 0 && keys != 0 && hauler.Vel.Length() < 0.3f && ++still > 60 / 6 * 5)
                {
                    still = 0;
                    backing = World.TickRate * 3;
                    var steer = keys & (Buttons.Left | Buttons.Right);
                    keys = (back ? Buttons.Forward : Buttons.Back) | (steer == Buttons.Left ? Buttons.Right : steer == Buttons.Right ? Buttons.Left : 0);
                    unsticks++;
                    tick();
                    continue;
                }
                if (hauler.Vel.Length() >= 0.3f)
                    still = 0;
                if (t % 6 == 0)
                {
                    var p = hauler.WorldCom;
                    while (i < way.Count - 1 && Vector3.Distance(Flat(p), Flat(way[i])) < 5)
                        i++;
                    var to = Flat(way[i]) - Flat(p);
                    var heading = Flat(Ahead()) * (back ? -1 : 1);
                    var turn = Vector3.Dot(Vector3.Cross(Vector3.Normalize(heading), Vector3.Normalize(to + new Vector3(1e-4f))), up);
                    var steer = turn > 0.06f ? Buttons.Left : turn < -0.06f ? Buttons.Right : 0;
                    if (back && steer != 0)
                        steer = steer == Buttons.Left ? Buttons.Right : Buttons.Left; // (backing: the key that swings the tail towards the point)
                    var speed = hauler.Vel.Length();
                    var limit = i == way.Count - 1 && to.Length() < 12 ? slowAt : top;
                    keys = (speed > limit ? 0 : back ? Buttons.Back : Buttons.Forward) | steer;
                }
                tick();
                if (t % (World.TickRate * 15) == World.TickRate * 15 - 1)
                    Console.WriteLine($"    {t / World.TickRate + 1} s: at {Along(hauler.WorldCom):0.0} m along, {Vector3.Dot(hauler.WorldCom - foot, up):0.0} m over the foot, {Vector3.Dot(hauler.WorldCom - portal, right):0.0} m right, {hauler.Vel.Length():0.0} m/s, rpm {hauler.Rpm:0}, gear {hauler.Gear}, tilt {Tilt(hauler):0}, {hauler.PartCount} parts, aiming at point {i} of {way.Count}, keys {keys}{(hauler.DriveProblem.Length > 0 ? ", " + hauler.DriveProblem : "")}");
            }
            keys = 0;
            return done();
        }
        var y0 = Vector3.Dot(hauler.WorldCom - foot, up);
        var bayMid = foot + fwd * (bayLong * 0.5f);
        var downWay = new List<Vector3> { portal + slope * 40, foot - slope * 6, foot + fwd * 8, bayMid };
        var reached = Follow(downWay, true, 300, 3, () => Along(hauler.WorldCom) > Along(foot) + 8, 4);
        Console.WriteLine($"  hauler backed down the decline: {(reached ? "in the bay" : "short of it")}, {Vector3.Distance(hauler.WorldCom, foot):0.0} m from the foot, {Vector3.Dot(hauler.WorldCom - foot, up):0.0} m over it (started {y0:0.0}), {unsticks} times backed and filled");
        Say(reached, "the Ore Hauler backed down the decline into the bay");
        Vector3 Lip() => ConstructCutters.Spout(header, ch); // (the chute's lip: what it pours drops from there; it moves on as the header sumps in)
        var chuteAt = Lip();
        var chuteFloor = World.Query.Raycast(chuteAt, -up, 8, new QueryFilter(QueryLayers.StaticShapes | QueryLayers.Terrain));
        hauler.PartBounds(bed, out var bedMin, out var bedMax);
        bool Under() // (the chute's lip over the bed's plan, a lump's width inside its rims)
        {
            var l = Vector3.Transform(Lip() - hauler.Pos, Quaternion.Inverse(hauler.Rot));
            return l.X > bedMin.X + 0.3f && l.X < bedMax.X - 0.3f && l.Z > bedMin.Z + 0.4f && l.Z < bedMax.Z - 0.4f;
        }
        var backWay = new List<Vector3> { bayMid, driftStart + fwd * 2, chuteAt };
        var atTail = Follow(backWay, true, 150, 1.2f, Under, 3);
        Console.WriteLine($"  hauler backed up the drift: bed's middle {Vector3.Distance(Flat(BedAt()), Flat(chuteAt)):0.0} m from the chute (the chute {chuteFloor:0.0} m over the floor, the bed {bedMax.Z - bedMin.Z:0.0} m long), {(Under() ? "under it" : "not under it")}");
        Say(atTail, "it backed up the drift to the Road Header's tail");
        var bed0 = Amount(hauler, bed);
        if (Under())
        {
            // Loading: back in the header's seat, it cuts on; what comes down the belt pours off the chute's lip into the bed.
            // The header sumps on a little each pass, so between passes the hauler backs after it, as a driver keeps a truck under a moving chute.
            Sit(header, hseat);
            var rebacked = 0;
            for (var pass = 0; pass < 6 && Amount(hauler, bed) < bed0 + 200; pass++)
            {
                if (pass > 0 && !Under() && Sit(hauler, hauler.DriveSeat))
                {
                    rebacked++;
                    Follow([Lip()], true, 40, 1.2f, Under, 2);
                    Sit(header, hseat);
                }
                Sweep([1f, 0.8f, 0.6f, 0.4f]);
            }
            run(4);
            Console.WriteLine($"  loading: bed {Held(hauler, bed)} (had {bed0}), chute {Held(header, ch)}, apron {Held(header, ap)}; the hauler backed after the header {rebacked} times");
            Say(Amount(hauler, bed) > bed0, "the chute loaded the hauler's bed");
        }
        else
            Console.WriteLine($"  loading not tried: the hauler's bed is not under the tail chute's lip ({chuteFloor:0.0} m over the floor)");
        // And out: forward along the drift, through the bay and up the decline to the portal.
        if (!Sit(hauler, hauler.DriveSeat))
            return fails + 1;
        var outWay = new List<Vector3> { bayMid, foot - slope * 4, portal + slope * 6, portal - slope * 10 };
        var outOk = Follow(outWay, false, 300, 6, () => Along(hauler.WorldCom) < Along(portal) + 4);
        Console.WriteLine($"  hauler out: {Along(hauler.WorldCom):0.0} m along from the portal, {Vector3.Dot(hauler.WorldCom - foot, up):0.0} m over the foot, bed {Held(hauler, bed)}");
        Say(outOk, $"the hauler drove back up the decline and out ({Held(hauler, bed)} in its bed)");
        (keys, roll) = (0, 0);
        return fails;
    }

    private static Planetoid? CopyOf(Map map)
    {
        var rel = map.SourceFile ?? "";
        foreach (var file in new[] { rel, Path.Combine(AppContext.BaseDirectory, "Maps", rel), Path.Combine(AppContext.BaseDirectory, rel) })
            if (rel.Length > 0 && File.Exists(file))
                return MapFile.Load(File.ReadAllText(file), rel).Planetoid;
        return null;
    }
}
