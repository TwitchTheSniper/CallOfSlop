using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--header-check [--map Tangle] [--size CM] [--width M] [--height M] [--down M] [--drift M] [--no-net] [--no-vehicles]</c>
/// (docs/sandbox/constructs/gathering-and-salvage.md "Road headers"; terrain brief K3): a road header's work on a real host's Sandbox world,
/// headless, with a client joined over loopback (its own copy of the planetoid). First a Cutter Drum (pressed <c>--size</c> across, 300 cm by
/// default), a Gathering Apron and a Ring Chute on one posed body, the drum swept over the face a row at a time as an operator sweeps it,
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
        void Tick()
        {
            before?.Invoke();
            now += World.TickDt;
            server.Update(now, World.TickDt);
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
            var bayLong = 18f;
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
            Console.WriteLine($"  bore: {width} x {height} m, 1 in 7 down {down} m ({run:0} m), a {bayLong} m bay {width * 3} m wide, a {driftLong} m drift");

            // ---- The rig: the drum's axis along the body's -z, the apron under and behind it, the chute behind that.
            var c = w.Create(portal + up * 30, Quaternion.Identity)!;
            var drumRot = Rot24.Nearest(Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2), out _);
            var drum = w.AddPart(c, drumDef, Vector3.Zero, drumRot);
            var apron = w.AddPart(c, ConstructParts.Need("Gathering Apron"), new Vector3(0, -cd.Half - 0.6f, 3), 0);
            var chute = w.AddPart(c, ConstructParts.Need("Ring Chute"), new Vector3(0, -cd.Half - 0.4f, 7), 0);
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
            for (var s = 0f; s <= run * slope.Length() / Vector3.Dot(slope, fwd) + 0.01f; s += adv)
                Section(portal + slope * s, slope, width, ref goingUp);
            var foot = portal + slope * (run / Vector3.Dot(slope, fwd));
            // The bay: level, three bores wide; then the drift on to the ore, level.
            for (var s = adv; s <= bayLong; s += adv)
                Section(foot + fwd * s, fwd, width * 3, ref goingUp);
            var driftStart = foot + fwd * bayLong;
            for (var s = adv; s <= driftLong; s += adv)
                Section(driftStart + fwd * s, fwd, width, ref goingUp);
            var face = driftStart + fwd * driftLong;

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
                var b0 = GC.GetAllocatedBytesForCurrentThread();
                Tick();
                if (k >= World.TickRate)
                    idleBytes += GC.GetAllocatedBytesForCurrentThread() - b0;
            }
            Pose(path[0].At, path[0].Axis);
            for (var k = 0; k < World.TickRate; k++)
                Tick();
            var tickClock = new Stopwatch();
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
                var fromAxis = path[n - 1].Axis;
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
                    var b0 = GC.GetAllocatedBytesForCurrentThread();
                    var j0 = System.Runtime.JitInfo.GetCompilationTime(true);
                    tickClock.Restart();
                    Tick();
                    tickClock.Stop();
                    var ms = tickClock.Elapsed.TotalMilliseconds - (System.Runtime.JitInfo.GetCompilationTime(true) - j0).TotalMilliseconds;
                    var made = GC.GetAllocatedBytesForCurrentThread() - b0;
                    bytes += made;
                    if (server.DigOps == lastOps)
                        (quietBytes, quietTicks) = (quietBytes + made, quietTicks + 1);
                    cutTicks++;
                    foreach (var store in (ReadOnlySpan<int>)[apron, chute])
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
                    Console.WriteLine($"  {n * 100 / path.Count}%: {cutTicks / (float)World.TickRate / 3600:0.00} h of cutting, {ConstructCutters.DrumCuts - cuts0} bore cuts, {server.DigOps - ops0} ops; drum {Held(c, drum)}, apron {Held(c, apron)}, chute {Held(c, chute)}; {(c.Cutters![0].Engaged ? $"in the face, backlog {c.Cutters[0].Backlog:0.00} m3" : "in the open")}");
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
            Console.WriteLine($"  spoil: drum {Held(c, drum)}, apron {Held(c, apron)}, chute {Held(c, chute)}; {hauled:N0} units taken off the apron and chute as a belt to a hauler would; {bundles} material bundles; {ConstructCutters.CutGround - ground0 + ConstructCutters.CutOre - ore0:N0} units paid out");
            Say(ConstructCutters.CutGround - ground0 + ConstructCutters.CutOre - ore0 > 0, "the cuts paid out what they cut (into the drum's bin, on to the apron)");
            Console.WriteLine($"  step: worst world tick {worst:0.00} ms while cutting (JIT left out), {slow} ticks over 8 ms ({over} without a collection in them); the step allocated {bytes / (double)Math.Max(1, cutTicks):0.0} B a tick cutting ({quietBytes / (double)Math.Max(1, quietTicks):0.0} in ticks that laid no cut), {idleBytes / (double)(World.TickRate * 2):0.0} B a tick with the drum in the open");
            Say(over == 0, $"no cutting tick past 8 ms (worst {worst:0.00} ms)");

            // ---- The bore as cut: the floor under its line and the walls either side, every 4 m.
            w.Remove(c);
            Run(1);
            var lineLen = Vector3.Distance(portal, foot);
            var (worstFloor, narrow, wide, samples, roofless) = (0f, float.MaxValue, 0f, 0, 0);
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
                if (float.IsNaN(roof))
                {
                    if (samples % 6 == 0)
                        floorText += $"{s:0} m: open cut, floor {dev:+0.00;-0.00}; ";
                    samples++;
                    continue; // (under 6 m of cover the roof fell in and the walls slumped: the bore's shape is the tunnel's)
                }
                if (!float.IsNaN(dev) && !float.IsNaN(across))
                    worstFloor = MathF.Max(worstFloor, MathF.Abs(dev));
                if (!float.IsNaN(across) && (s < lineLen || s > lineLen + bayLong))
                    (narrow, wide) = (MathF.Min(narrow, across), MathF.Max(wide, across));
                samples++;
                if (samples % 6 == 1)
                    floorText += $"{s:0} m: floor {dev:+0.00;-0.00}, across {across:0.0}, roof {(float.IsNaN(roof) ? "open" : $"{roof + 1.5f:0.0}")}; ";
            }
            Console.WriteLine($"  the bore: {floorText.TrimEnd(' ', ';')}");
            Console.WriteLine($"  floor within {worstFloor:0.00} m of its line under a roof ({samples - roofless} of {samples} points); across {narrow:0.0} to {wide:0.0} m (decline and drift); {roofless} open to the sky (a roof under 6 m falls in)");
            Say(worstFloor < 0.35f, $"the floor is flat along its line (worst {worstFloor:0.00} m off)");
            Say(narrow > width - 0.6f && narrow < 999, $"the bore is its width all along ({narrow:0.0} m at its narrowest, {width} asked)");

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
            var b = server.SandboxVehicleBuild(255, at, Yaw(facing), bp, null, null, out var why);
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
        void Sit(Construct b, int seat)
        {
            if (seatedIn != null && seatedAt >= 0 && seatedAt < seatedIn.PartCount)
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
        }

        // ---- The Road Header, built in the drift 12 m short of its face, facing it, driven on until its drum meets the face.
        var header = Build("Militia Road Header", driftStart + fwd * MathF.Max(4, Vector3.Distance(driftStart, face) - 12), fwd);
        if (header == null)
            return 1;
        run(3);
        var hd = Part(header, "Cutter Drum");
        var ap = Part(header, "Gathering Apron");
        var ch = Part(header, "Ring Chute");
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
        Lever(0.3f); // (the drum a little under level: the face's lower middle)
        run(3);
        var start = Along(header.WorldCom);
        keys = Buttons.Forward;
        for (var t = 0; t < 20 * 4 && ConstructCutters.DrumCuts == cuts0; t++)
            run(0.25f);
        keys = 0;
        run(1);
        Console.WriteLine($"  drove in {Along(header.WorldCom) - start:0.0} m to the face; boom {Deg(boomHinge):0} deg; {ConstructCutters.DrumCuts - cuts0} bore cuts");
        Say(ConstructCutters.DrumCuts > cuts0, "it drove up to the face and its drum bit");
        // Slew the house across the face and back at three heights, floor first, then sump on a little.
        void Sweep(float[] levels)
        {
            foreach (var lv in levels)
            {
                Lever(lv);
                run(3);
                foreach (var sense in new[] { 1, -1, -1, 1 })
                {
                    roll = sense;
                    run(2.5f);
                }
                roll = 0;
                run(0.5f);
            }
            keys = Buttons.Forward;
            run(1);
            keys = 0;
            run(1);
        }
        var house0 = Deg(table);
        var swingMax = 0f;
        Sweep([0.9f, 0.5f, 0.1f, -0.3f]);
        swingMax = MathF.Abs(Deg(table) - house0);
        run(3);
        var hcuts = ConstructCutters.DrumCuts - cuts0;
        var bundles = w.Bodies.Count(b => b.PartCount == 1 && b.DefOf(0).Name == ConstructStorage.MaterialBundle);
        Console.WriteLine($"  Road Header at the face: boom {Deg(boomHinge):0} deg, house {Deg(table):0} deg; {hcuts} bore cuts, {ConstructCutters.CutGround + ConstructCutters.CutOre - paid0:N0} units paid; drum {Held(header, hd)}, apron {Held(header, ap)}, chute {Held(header, ch)}; {bundles} bundles in the world; look: {ConstructCutters.Look(header, hd, header.DefOf(hd), w.StoreOf(header, hd)!)}");
        Say(hcuts > 4, $"the Road Header's drum cut the face as its house slewed and its boom luffed ({hcuts} bore cuts)");
        Say(Amount(header, ap) + Amount(header, ch) > 0 || bundles > 0, "what it cut went to the apron and on along the belt to the chute (or off its lip)");

        // ---- The Ore Hauler: in at the portal, down the decline, round the bay, backed under the header's chute.
        var hauler = Build("Militia Ore Hauler", pl.GroundUnder(portal - slope * 8 + up * 30) + up * 0.3f, fwd);
        if (hauler == null)
            return fails + 1;
        var bed = Part(hauler, "Tipper Body");
        run(3);
        if (hauler.DriveSeat < 0 || !hauler.CanDrive)
        {
            Say(false, $"the hauler can't drive: {hauler.DriveProblem}");
            return fails;
        }
        Sit(hauler, hauler.DriveSeat);
        Vector3 Ahead() => Vector3.Normalize(Vector3.Transform(hauler.SeatForward(), hauler.Rot));
        Vector3 BedAt() => hauler.Pos + Vector3.Transform(hauler.Parts[bed].Pos, hauler.Rot);
        // Pure pursuit on the floor's plan: steer for the next point of the way; reversing, steer the other way.
        bool Follow(List<Vector3> way, bool back, float seconds, float slowAt, Func<bool> done)
        {
            var i = 0;
            for (var t = 0; t < seconds * World.TickRate; t++)
            {
                if (done())
                {
                    keys = 0;
                    return true;
                }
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
                        steer = steer == Buttons.Left ? Buttons.Right : Buttons.Left;
                    var speed = hauler.Vel.Length();
                    var limit = i == way.Count - 1 && to.Length() < 12 ? slowAt : 6;
                    keys = (speed > limit ? 0 : back ? Buttons.Back : Buttons.Forward) | steer;
                }
                tick();
                if (t % (World.TickRate * 15) == World.TickRate * 15 - 1)
                    Console.WriteLine($"    {t / World.TickRate + 1} s: at {Along(hauler.WorldCom):0.0} m along, {Vector3.Dot(hauler.WorldCom - foot, up):0.0} m over the foot, {Vector3.Dot(hauler.WorldCom - portal, right):0.0} m right, {hauler.Vel.Length():0.0} m/s, aiming at point {i} of {way.Count}, keys {keys}");
            }
            keys = 0;
            return done();
        }
        var y0 = Vector3.Dot(hauler.WorldCom - foot, up);
        var bayMid = foot + fwd * (bayLong * 0.5f);
        var inWay = new List<Vector3> { portal + slope * 10, foot - slope * 6, foot + fwd * 4 };
        var reached = Follow(inWay, false, 240, 4, () => Along(hauler.WorldCom) > Along(foot) + 2);
        Console.WriteLine($"  hauler down the decline: {(reached ? "at the bay" : "short of it")}, {Vector3.Distance(hauler.WorldCom, foot):0.0} m from the foot, {Vector3.Dot(hauler.WorldCom - foot, up):0.0} m over it (started {y0:0.0})");
        Say(reached, "the Ore Hauler drove down the decline into the bay");
        // Round the bay: out to its right, across its far end, back up its left, facing the way out.
        var bw = width * 1.5f - 2.5f;
        var loop = new List<Vector3> { bayMid + right * bw + fwd * 2, bayMid + right * bw * 0.6f + fwd * (bayLong * 0.4f), bayMid - right * bw * 0.6f + fwd * (bayLong * 0.4f), bayMid - right * bw - fwd * 1, bayMid - fwd * (bayLong * 0.5f - 1) };
        var turned = Follow(loop, false, 120, 3, () => Vector3.Dot(Vector3.Normalize(Flat(Ahead())), fwd) < -0.85f && Along(hauler.WorldCom) < Along(bayMid));
        Console.WriteLine($"  hauler round the bay: heading {MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(Flat(Ahead())), -fwd), -1, 1)) * 180 / MathF.PI:0} deg off the way out, at {Along(hauler.WorldCom) - Along(foot):0.0} m into the bay");
        Say(turned, "it turned round in the bay");
        // Backed along the drift until its bed is under the header's chute.
        var chuteAt = header.Pos + Vector3.Transform(header.Parts[ch].Pos, header.Rot);
        var backWay = new List<Vector3> { driftStart + fwd * 2, chuteAt };
        var under = Follow(backWay, true, 150, 1.5f, () => Vector3.Distance(Flat(BedAt()), Flat(chuteAt)) < 1.2f);
        Console.WriteLine($"  hauler backed up the drift: bed {Vector3.Distance(Flat(BedAt()), Flat(chuteAt)):0.0} m from under the chute");
        Say(under, "it backed its bed under the Road Header's tail chute");
        // Loading: back in the header's seat, it cuts on; what comes down the belt pours off the chute's lip into the bed.
        var bed0 = Amount(hauler, bed);
        Sit(header, hseat);
        for (var pass = 0; pass < 3 && Amount(hauler, bed) < bed0 + 200; pass++)
            Sweep([0.9f, 0.5f, 0.1f, -0.3f]);
        run(4);
        Console.WriteLine($"  loading: bed {Held(hauler, bed)} (had {bed0}), chute {Held(header, ch)}, apron {Held(header, ap)}");
        Say(Amount(hauler, bed) > bed0, "the chute loaded the hauler's bed");
        // And out: forward along the drift, through the bay and up the decline to the portal.
        Sit(hauler, hauler.DriveSeat);
        var outWay = new List<Vector3> { bayMid, foot - slope * 4, portal + slope * 6, portal - slope * 10 };
        var outOk = Follow(outWay, false, 300, 6, () => Along(hauler.WorldCom) < Along(portal) + 4);
        Console.WriteLine($"  hauler out: {Along(hauler.WorldCom):0.0} m along from the portal, {Vector3.Dot(hauler.WorldCom - foot, up):0.0} m over the foot, bed {Held(hauler, bed)}");
        Say(outOk && Amount(hauler, bed) > bed0, "the loaded hauler drove back up the decline and out");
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
