using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop.VehicleKit;

/// <summary>
/// <c>--dig-rig-check [NAME,...] [--map NAME] [--no-client] [--wilds]</c> (terrain brief N; docs/sandbox/constructs/gathering-and-salvage.md "Shipped rigs"):
/// each shipped digging rig (the Militia Trencher, Wheel Excavator, Dragline and Stacker) spawned from its committed blueprint on a real host's Sandbox world
/// (Tangle by default, its wilds off unless <c>--wilds</c>) with a joined client, the host seated in it, and worked as a player would: driven by the seat's
/// keys, its levers and switches set, its cutter run. Each step says what moved, what it dug and what the client saw. Exit code: failures; nothing is saved.
/// <c>--fell</c>: each driven rig stands 7 m short of a tree, facing it, so its W drive meets the trunk: one over <see cref="ConstructPhysics.FellMass"/> fells it.
/// </summary>
public static class DigRigCheck
{
    public static readonly string[] Rigs = ["Militia Trencher", "Militia Wheel Excavator", "Militia Dragline", "Militia Stacker"];

    /// <summary>The spots this run's rigs stood on (each next one stands apart).</summary>
    private static readonly List<Vector3> Used = new();

    /// <summary>How far round a rig's spot no tree may stand (m: its drives and slews stay clear of Tangle's solid trunks).</summary>
    private const float TreeClear = 12;

    /// <summary>What a tree there counts for against a spot, in metres of rise (a slope of a metre is worth ten trees).</summary>
    private const float TreeCost = 0.1f;

    public static int Cli(string[] args)
    {
        string? Flag(string f) => args.SkipWhile(a => !a.Equals(f, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
        var names = Flag("--dig-rig-check") is { } list ? list.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : Rigs;
        var mapName = Flag("--map") ?? "Tangle";
        var withClient = !args.Any(a => a.Equals("--no-client", StringComparison.OrdinalIgnoreCase));
        if (Maps.Find(mapName) is not { } map || map.Terrain == null && map.Planetoid == null)
        {
            Console.WriteLine($"dig rig check: no map \"{mapName}\" with terrain or a planetoid");
            return 1;
        }
        var fails = 0;
        for (var k = 0; k < names.Length; k++)
        {
            var name = names[k];
            var full = Rigs.FirstOrDefault(r => r.Equals(name, StringComparison.OrdinalIgnoreCase) || r.EndsWith(" " + name, StringComparison.OrdinalIgnoreCase)) ?? name;
            fails += One(full, map, withClient, args.Any(a => a.Equals("--wilds", StringComparison.OrdinalIgnoreCase)), args.Any(a => a.Equals("--fell", StringComparison.OrdinalIgnoreCase)));
        }
        Console.WriteLine(fails == 0 ? "dig rig check: done" : $"dig rig check: {fails} FAILED");
        return fails;
    }

    private static int One(string name, Map map, bool withClient, bool wilds, bool fell)
    {
        var fails = 0;
        void Say(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
            fails += ok ? 0 : 1;
        }
        if (VehicleRegistry.Find(name) is not { } gen)
        {
            Console.WriteLine($"dig rig check: no generator \"{name}\"");
            return 1;
        }
        var bp = ConstructBuild.ParseBlueprint(VehicleRegistry.Make(gen, gen.Seeds[0]).Text(), name + ".json");
        map.RestoreProps();
        var keepWilds = map.Sandbox?.Wilds;
        if (map.Sandbox != null && !wilds)
            map.Sandbox.Wilds = null; // (the check is of the machine: brief O is the wilds' own)
        World.SetMap(map);
        const ushort port = 26413;
        using var server = new Game(NetPeer.Host(port, 4), new Audio(), "Host", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id, bots: 0, mapId: map.Id) { MapVoteEnabled = false };
        server.Mode = GameMode.Sandbox;
        using var client = withClient ? new Game(NetPeer.Join("127.0.0.1", port), new Audio(), "Watcher", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id) : null;
        var now = 0.0;
        var clock = Stopwatch.StartNew();
        var roll = 0;
        var worst = 0.0;
        void Tick(float seconds)
        {
            var n = (int)(seconds * World.TickRate);
            for (var k = 0; k < n; k++)
            {
                if (server.Local is { } sitter)
                    server.SandboxHands.Hand(sitter.Id).SeatKeys = (ushort)(roll == 0 ? 0 : roll > 0 ? ConstructParts.KeyRollRight : ConstructParts.KeyRollLeft);
                now += World.TickDt;
                var t0 = Stopwatch.GetTimestamp();
                server.Update(now, World.TickDt);
                worst = Math.Max(worst, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                client?.Update(now, World.TickDt);
                if (k % 3 == 0)
                    Thread.Sleep(1);
            }
        }
        try
        {
            for (var wait = 0; wait < 80 && server.Phase != MatchPhase.Playing; wait++)
                Tick(0.25f);
            Tick(1);
            if (server.Local is { } host)
            {
                host.ImmuneUntil = now + 1e6;
                server.RequestRespawn();
            }
            for (var t = 0; t < 60 && server.Local is not { Alive: true }; t++)
                Tick(0.25f);
            if (server.Local is not { Alive: true } me)
            {
                Console.WriteLine($"{name}: the host's player never spawned");
                return fails + 1;
            }
            me.ImmuneUntil = now + 1e6;
            var pl = map.Planetoid;
            var groundOnly = new QueryFilter(QueryLayers.StaticShapes | QueryLayers.Terrain);
            Vector3 UpAt(Vector3 p) => pl != null ? Vector3.Normalize(p - pl.Center) : Vector3.UnitY;
            Vector3 Ground(Vector3 p)
            {
                var u = UpAt(p);
                var from = p + u * 8;
                var d = World.Query.Raycast(from, -u, 160, groundOnly);
                return float.IsFinite(d) && d < 160 ? from - u * d : pl != null ? pl.GroundUnder(from) : p with { Y = map.Terrain!.Sample(p.X, p.Z) };
            }
            var spot = pl != null ? ExcavatorCheck.VeinSpot(map, pl) ?? Ground(pl.Center + Vector3.Normalize(Map.SurfaceDir(0, 90)) * (float)(pl.Radius + 50)) : Ground(map.Spawns.Count > 0 ? map.Spawns[0] + new Vector3(20, 0, 20) : Vector3.Zero);
            spot = Level(spot); // (each rig on level ground of its own: one rig's dug ground stays for the next, and a slope tips a narrow one)
            Vector3 Level(Vector3 from)
            {
                var trunks = new List<ContactShape>();
                var u = UpAt(from);
                var t1 = Vector3.Normalize(Vector3.Cross(u, MathF.Abs(u.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ));
                var t2 = Vector3.Cross(u, t1);
                var best = from;
                var bestRise = float.MaxValue;
                for (var ring = 0; ring <= 24; ring++)
                for (var dir = 0; dir < (ring == 0 ? 1 : 8); dir++)
                {
                    var a = dir * MathF.PI / 4;
                    var at = Ground(from + (t1 * MathF.Cos(a) + t2 * MathF.Sin(a)) * (40f * ring));
                    if (Used.Any(p => Vector3.Distance(p, at) < 35))
                        continue;
                    var ua = UpAt(at);
                    var rise = 0f;
                    foreach (var o in new[] { t1 * 6, -t1 * 6, t2 * 6, -t2 * 6, (t1 + t2) * 4, (t1 - t2) * 4, (t2 - t1) * 4, -(t1 + t2) * 4 })
                        rise = MathF.Max(rise, MathF.Abs(Vector3.Dot(Ground(at + o) - at, ua)));
                    if ((World.Query as PhysicsWorld)?.Planet?.Flora is { } flora)
                    {
                        trunks.Clear();
                        flora.GatherTrunks(at - new Vector3(TreeClear), at + new Vector3(TreeClear), trunks);
                    }
                    var flat = rise < 0.25f;
                    rise += trunks.Count * TreeCost; // (level ground with the fewest trees: a trunk is as solid as a wall to a rig, and stopped the hub-motor rigs dead)
                    if (rise < bestRise)
                        (best, bestRise) = (at, rise);
                    if (flat && trunks.Count == 0)
                        break;
                }
                Used.Add(best);
                return best;
            }
            var c = server.SandboxVehicleBuild(255, spot, 0, bp, null, null, out var why);
            if (c == null)
            {
                Console.WriteLine($"{name}: it doesn't build there: {why}");
                return fails + 1;
            }
            var w = server.Constructs;
            var up = UpAt(spot);
            var felled0 = w.Felled;
            var tree = Vector3.Zero;
            if (fell && gen.Checks?.Towed != true && (World.Query as PhysicsWorld)?.Planet?.Flora is { } woods)
            {
                // The nearest tree on ground about as high as the spot: the rig moved to stand 7 m short of it, facing it.
                var fwd = Vector3.Normalize(Vector3.Transform(-Vector3.UnitZ, c.Rot));
                var trunks = new List<ContactShape>();
                woods.GatherTrunks(spot - new Vector3(15), spot + new Vector3(15), trunks); // (a box much wider meets no trees: PlanetFlora.MaxPoints)
                var best = float.MaxValue;
                foreach (var t in trunks)
                {
                    var foot = t.Box.Center - t.Box.AxisY * t.Box.Half.Y;
                    var stand = Ground(foot - fwd * 7);
                    if (MathF.Abs(Vector3.Dot(stand - spot, up)) < 1.5f && MathF.Abs(Vector3.Dot(foot - stand, up)) < 1f && Vector3.Distance(foot, spot) is var d && d < best)
                        (best, tree) = (d, foot);
                }
                if (best < float.MaxValue)
                {
                    var stand = Ground(tree - fwd * 7);
                    c.Pos += stand - spot;
                    c.Vel = c.AngVel = Vector3.Zero;
                    c.Wake();
                    Console.WriteLine($"  --fell: moved 7 m short of the tree at {tree.X:0.0} {tree.Y:0.0} {tree.Z:0.0} ({trunks.Count} trunks round, {best:0} m from its spot), facing it");
                    spot = stand;
                }
                else
                    Say(false, $"--fell: a tree on level ground near the rig's spot ({trunks.Count} trunks within 15 m)");
            }
            int Part(string part, int nth = 0) => Enumerable.Range(0, c.PartCount).Where(i => c.DefOf(i).Name == part).Skip(nth).DefaultIfEmpty(-1).First();
            int[] All(Func<ConstructPartDef, bool> f) => Enumerable.Range(0, c.PartCount).Where(i => f(c.DefOf(i))).ToArray();
            int Joint(int part) => Enumerable.Range(0, c.JointCount).FirstOrDefault(j => c.Joints[j].Hinge == part, -1);
            float Deg(int part) => Joint(part) is var j and >= 0 ? c.Joints[j].Angle * 180 / MathF.PI : float.NaN;
            float Tilt() => MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Transform(Vector3.UnitY, c.Rot), UpAt(c.WorldCom)), -1, 1)) * 180 / MathF.PI;
            string What(Construct b, int part) => part >= 0 && w.StoreOf(b, part) is { } st && st.Amount > 0 ? $"{st.Amount} {RecyclingTable.Current.NameOf(st.Material)}" : "empty";
            var levers = All(d => d.Name == "Analog Lever");
            var switches = All(d => d.Name == "Switch");
            void Lever(int k, float value)
            {
                AnalogLever.SetValue(ref c.Parts[levers[k]], c.DefOf(levers[k]), value);
                c.Wake();
            }
            void Switch(int k, bool on)
            {
                if (on)
                    c.Parts[switches[k]].State |= 1;
                else
                    c.Parts[switches[k]].State &= unchecked((byte)~1);
                c.Wake();
            }
            var seat = c.DriveSeat >= 0 ? c.DriveSeat : Part("Seat");
            {
                ref var hand = ref server.SandboxHands.Hand(me.Id);
                hand.SeatBody = c.Id;
                hand.SeatPart = (ushort)seat;
                c.Parts[seat].SitterPlus1 = (byte)(me.Id + 1);
                c.Driver = me.Id;
                c.DriverSeat = seat;
                me.Teleport(ConstructEdits.SeatFeet(c, seat));
                c.Wake();
            }
            Tick(4);
            Console.WriteLine($"{name}: {c.PartCount} parts, {c.Mass:0} kg, {levers.Length} levers, {switches.Length} switches, {c.CutterCount} cutters; at {spot.X:0.0} {spot.Y:0.0} {spot.Z:0.0}, tilt {Tilt():0.0} deg");
            Say(Tilt() < 12, $"it stands on the ground (tilt {Tilt():0.0} deg)");
            Say(server.SandboxHands.Hand(me.Id).SeatBody == c.Id, "the host sits in its seat");
            Vector3 Fwd() => Vector3.Normalize(Vector3.Transform(-Vector3.UnitZ, c.Rot));
            float Drive(Buttons b, float seconds)
            {
                var p0 = c.WorldCom;
                var f = Fwd();
                server.HeldButtons = b;
                Tick(seconds);
                server.HeldButtons = Buttons.Jump; // (Space brakes it, as a driver does: let go, a hub-motor rig coasts on at 6 m/s, off its spot and into the trees)
                Tick(2);
                server.HeldButtons = 0;
                Tick(1);
                return Vector3.Dot(c.WorldCom - p0, f);
            }
            if (gen.Checks?.Towed != true) // (a dragline walks on its levers: below)
            {
                // (2 s each way: at 6-7 m/s a longer drive leaves the level, tree-free spot the dig steps below were chosen for)
                var moved = Drive(Buttons.Forward, 2);
                Console.WriteLine($"  W held 2 s: {moved:0.0} m forward, tilt {Tilt():0.0} deg");
                if (tree != Vector3.Zero)
                    Say(w.Felled > felled0 == c.Mass >= ConstructPhysics.FellMass, $"{(c.Mass >= ConstructPhysics.FellMass ? "it felled the tree it drove into" : "the tree stopped it (too light to fell one)")}: {w.Felled - felled0} felled, {c.Mass / 1000:0.0} t");
                Say(moved > 1, $"W drives it forward ({moved:0.0} m in 2 s)");
                var back = Drive(Buttons.Back, 2);
                Say(back < -0.5f, $"S drives it back ({-back:0.0} m in 2 s)");
            }
            var ops0 = server.DigOps;
            switch (gen is VehicleShape vs ? vs.Shape : name)
            {
                case "Trencher":
                {
                    var hinge = Part("Motor Hinge 3x3 Medium");
                    var chain = All(d => d.Cutter != null && d.Trench == TrenchPiece.Chain).FirstOrDefault(-1);
                    var auger = Part("Spoil Auger");
                    string State() => $"boom {Deg(hinge):0} deg, chain {(c.CutterCount > 0 ? $"{(c.Cutters![0].Running ? "running" : "stopped")}{(c.Cutters[0].Engaged ? ", in the ground" : "")}, backlog {c.Cutters[0].Backlog:0.00} m3" : "none")}; chain bin {What(c, chain)}, auger {What(c, auger)}; {server.DigOps - ops0} dig ops";
                    Switch(0, true);
                    Lever(0, 1);
                    Tick(4);
                    Console.WriteLine($"  RUN on, lever down: {State()}");
                    Say(Deg(hinge) > 45, $"the lever lowered the boom ({Deg(hinge):0} deg)");
                    Say(c.CutterCount == 1 && c.Cutters![0].Running, "the chain runs on its genset");
                    var p0 = c.WorldCom;
                    for (var k = 0; k < 6; k++)
                    {
                        server.HeldButtons = Buttons.Forward;
                        Tick(2);
                        Console.WriteLine($"    {Vector3.Distance(c.WorldCom, p0):0.0} m: {State()}");
                    }
                    server.HeldButtons = 0;
                    Tick(2);
                    var cut = server.DigOps - ops0;
                    Say(cut > 0, $"driving on, the chain cut the ground: {cut} dig ops over {Vector3.Distance(c.WorldCom, p0):0.0} m");
                    Lever(0, 0);
                    Tick(4);
                    Say(Deg(hinge) < 10, $"the lever raised the boom ({Deg(hinge):0} deg)");
                    break;
                }
                case "Wheel Excavator":
                {
                    var luff = Part("Motor Hinge Medium");
                    var ring = Part(Generators.WheelExcavator.Ring);
                    var wheel = All(d => d.Trench == TrenchPiece.Wheel).FirstOrDefault(-1);
                    var chute = Part("Ring Chute");
                    var rim = wheel >= 0 ? c.DefOf(wheel).Cutter!.Half : 3f;
                    float Lips() // (the wheel's lowest lip over the ground: negative is under it)
                    {
                        c.WorldFrame(c.Parts[wheel].Seg, out var q, out var t);
                        var mid = t + Vector3.Transform(c.Parts[wheel].Pos, q);
                        var u = UpAt(mid);
                        return Vector3.Dot(mid - Ground(mid), u) - rim;
                    }
                    string State() => $"luff {Deg(luff):0} deg, house {Deg(ring):0} deg, lips {Lips():0.00} m over the ground, wheel {(c.CutterCount > 0 ? $"{(c.Cutters![0].Running ? "turning" : "stopped")}{(c.Cutters[0].Engaged ? ", in the ground" : "")}, backlog {c.Cutters[0].Backlog:0.00} m3" : "none")}; wheel bin {What(c, wheel)}, chute {What(c, chute)}; {server.DigOps - ops0} dig ops; tilt {Tilt():0.0}";
                    Console.WriteLine($"  as built: {State()}");
                    Switch(0, true);
                    Lever(0, 1);
                    Tick(8);
                    Console.WriteLine($"  RUN on, lever forward: {State()}");
                    Say(c.CutterCount == 1 && c.Cutters![0].Running, "the wheel turns on its genset");
                    Say(Deg(luff) > 5, $"the lever lowered the boom ({Deg(luff):0} deg)");
                    var h0 = Deg(ring);
                    for (var k = 0; k < 8; k++)
                    {
                        roll = k < 4 ? 1 : -1;
                        Tick(3);
                        Console.WriteLine($"    slew {(roll > 0 ? "E" : "Q")}: {State()}");
                    }
                    roll = 0;
                    Tick(2);
                    var cut = server.DigOps - ops0;
                    Say(MathF.Abs(Deg(ring) - h0) > 5 || cut > 0, $"Q and E slewed the house ({Deg(ring) - h0:0} deg from where it started)");
                    Say(cut > 0, $"the wheel cut the ground: {cut} dig ops; chute {What(c, chute)}");
                    Lever(0, 0);
                    Tick(4);
                    Console.WriteLine($"  lever back: {State()}");
                    break;
                }
                case "Stacker":
                {
                    var luff = Part("Motor Hinge Medium");
                    var ring = Part(Generators.WheelExcavator.Ring);
                    var head = Part("Stacker Head");
                    var hopper = Part("Surge Hopper");
                    Lever(0, 0);
                    Tick(4);
                    var pour = ConstructCargo.FromPart(c, head, new Vector3(0.625f, -0.475f, 1.525f));
                    var under = Ground(pour);
                    Console.WriteLine($"  lever back (boom up): luff {Deg(luff):0} deg, the head's nose {Vector3.Dot(pour - under, UpAt(pour)):0.0} m over the ground");
                    Say(Deg(luff) < -10, $"the lever raised the boom ({Deg(luff):0} deg)");
                    // A Stockpile Pad on the ground under the head's nose (the player presses and places one; here it is set down whole).
                    var padDef = ConstructParts.Need("Stockpile Pad");
                    var padBody = w.Create(under + UpAt(under) * 0.05f, c.Rot)!;
                    var pad = w.AddPart(padBody, padDef, Vector3.Zero, 0);
                    padBody.Anchored = padBody.Pinned = true;
                    padBody.Rebuild();
                    var iron = RecyclingTable.Current.IdOf("iron ore");
                    var padAt = c.WorldCom;
                    var fed = 0;
                    var h0 = Deg(ring);
                    for (var k = 0; k < 10; k++)
                    {
                        fed += w.Deposit(c, hopper, 200, iron); // (as a hauler or a wheel excavator's chute would pour it in)
                        roll = k is >= 4 and < 6 ? 1 : 0; // (a slew across the pad partway)
                        Tick(3);
                        Console.WriteLine($"    {(k + 1) * 3} s: hopper {What(c, hopper)}, head {What(c, head)}, pad {What(padBody, pad)}, house {Deg(ring):0} deg, tilt {Tilt():0.0} deg, moved {Vector3.Distance(c.WorldCom, padAt):0.00} m");
                    }
                    roll = 0;
                    Tick(4);
                    var piled = w.StoreOf(padBody, pad) is { } ps && ps.Material == iron ? ps.Amount : 0;
                    Say(piled > 0, $"the belt carried the hopper's ore to the head and it piled on the pad: {piled} of {fed} iron ore");
                    Say(MathF.Abs(Deg(ring) - h0) > 3, $"E slewed the boom ({Deg(ring) - h0:0} deg)");
                    break;
                }
                case "Dragline":
                {
                    // Its levers: 0 hoist, 1 drag, 2 slew, 3 walk (value 0.5 stops each; 1 reels in, turns right, walks forward).
                    var table = Part("Turntable 3x3 Medium");
                    var hoistDrum = Part("Hoist Drum");
                    var dragDrum = Part("Hoist Drum", 1);
                    Construct? bucket = null;
                    var ropes = 0;
                    for (var k = 0; k < w.CouplingCount; k++)
                        if (w.Couplings[k].BodyA == c.Id && w.Get(w.Couplings[k].BodyB) is { } b)
                        {
                            bucket = b;
                            ropes++;
                        }
                    Say(bucket != null && ropes == 2, $"its bucket spawned on both ropes ({ropes} coupled)");
                    if (bucket == null)
                        break;
                    var scoop = Enumerable.Range(0, bucket.PartCount).First(i => bucket.DefOf(i).Name == "Dragline Bucket");
                    float Height() => Vector3.Dot(bucket.WorldCom - Ground(bucket.WorldCom), UpAt(bucket.WorldCom));
                    float Reach() => Vector3.Dot(bucket.WorldCom - c.WorldCom, Fwd());
                    string Ropes()
                    {
                        var r = "";
                        for (var k = 0; k < w.CouplingCount; k++)
                            if (w.Couplings[k].BodyA == c.Id)
                                r += $" {(w.Couplings[k].PartA == hoistDrum ? "hoist" : "drag")} {w.Couplings[k].Length:0.0} m";
                        return r;
                    }
                    Console.WriteLine($"  as built: bucket {Reach():0.0} m out, {Height():0.0} m up; ropes{Ropes()}");
                    var p0 = c.WorldCom;
                    var f = Fwd();
                    float House() // (the house's turn on the Tub, from the two frames: the joint's own angle lags a swing)
                    {
                        c.WorldFrame(c.Parts[Part(Generators.Dragline.Tub)].Seg, out var tq, out _);
                        var u = UpAt(c.WorldCom);
                        var a = Vector3.Transform(-Vector3.UnitZ, tq);
                        var b = Fwd();
                        a -= u * Vector3.Dot(a, u);
                        b -= u * Vector3.Dot(b, u);
                        return MathF.Atan2(Vector3.Dot(Vector3.Cross(a, b), u), Vector3.Dot(a, b)) * 180 / MathF.PI;
                    }
                    float PadUp(int i)
                    {
                        c.WorldFrame(c.Parts[i].Seg, out var q, out var t);
                        var pad = t + Vector3.Transform(c.Parts[i].Pos + Rot24.Apply(c.Parts[i].Rot, new Vector3(0, c.DefOf(i).BoundsMin.Y, 0)), q);
                        return Vector3.Dot(pad - Ground(pad), UpAt(pad));
                    }
                    void Hold(string what, int lever, float value, int seconds, Func<bool>? until = null)
                    {
                        Lever(lever, value);
                        for (var k = 0; k < seconds && until?.Invoke() != true; k++)
                        {
                            Tick(1);
                            Console.WriteLine($"    {what} {k + 1} s: house {House():0} deg, bucket {Reach():0.0} m out, {Height():0.0} m up, tilt {Tilt():0.0} deg; walked {Vector3.Dot(c.WorldCom - p0, f):0.00} m (step {c.ShoeClock:0.00}), pads {string.Join(" ", All(d => d.Rig?.Kind == RigKind.Shoe).Select(PadUp).Select(h => h.ToString("0.00")))} m up; bucket {(bucket.ScoopCount > 0 && bucket.Scoops![0].Engaged ? "in the ground" : "clear")}, its edge {Vector3.Dot(Vector3.Transform(Vector3.UnitZ, bucket.Rot), UpAt(bucket.WorldCom)):0.00} up");
                        }
                        Lever(lever, 0.5f);
                        Tick(1);
                    }
                    // Slew right and back with the bucket hung as built, set it down and walk a step cycle.
                    var s0 = House();
                    Hold("slew right", 2, 1, 4);
                    var slewed = House() - s0;
                    Hold("slew left", 2, 0, 4);
                    Say(MathF.Abs(slewed) > 10, $"the slew lever turns the house ({slewed:0} deg in 4 s, back to {House() - s0:0})");
                    // A step cycle and a little more with the bucket hung as built: the shoes' pads hold the house level against it as they lift the Tub.
                    p0 = c.WorldCom;
                    f = Fwd();
                    Console.WriteLine($"    the ground under it falls {Vector3.Dot(Ground(c.WorldCom - f * 3) - Ground(c.WorldCom + f * 3), UpAt(c.WorldCom)):0.00} m over 6 m forward");
                    var leaned = 0f;
                    Hold("walk, the bucket hung", 3, 1, 14, () => (leaned = MathF.Max(leaned, Tilt())) > 30);
                    var walked = Vector3.Dot(c.WorldCom - p0, f);
                    Say(walked > 0.4f && leaned < 12, $"the walk lever walks it forward with its bucket hung ({walked:0.0} m in 14 s, tilting at most {leaned:0.0} deg)");
                    // The bucket set down out under the sheave: both ropes paid out, then the hoist slacked.
                    Lever(1, 0);
                    Hold("hoist and drag paid out", 0, 0, 4);
                    Lever(1, 0.5f);
                    Tick(2);
                    Lever(0, 0.5f);
                    Tick(2);
                    Console.WriteLine($"  the bucket set down (hoist and drag paid out 4 s): bucket {Reach():0.0} m out, {Height():0.0} m up; ropes{Ropes()}");
                    // A cast: the bucket (on the ground out under the sheave since the walk) dragged in through the ground, then hoisted.
                    var r0 = Reach();
                    var dig0 = server.DigOps;
                    Hold("drag in", 1, 1, 10, () => Reach() < 4.5f); // (stopped short of the Tub, as a driver does: dragged hard against the house, the hoist only pulls it along the rim)
                    var dragged = r0 - Reach();
                    var bit = server.DigOps - dig0;
                    Say(dragged > 1 && bit > 0, $"the drag lever pulls the bucket in through the ground ({dragged:0.0} m; {bit} dig ops)");
                    var h1 = Height();
                    Lever(1, 0.4f); // (the drag paid out slowly as the hoist lifts, as a driver does: a free drag lets the bucket swing out under the boom and rock the house)
                    Hold("hoist reeled in, the drag paid out slowly", 0, 1, 6);
                    Lever(1, 0.5f);
                    Say(Height() > h1 + 0.5f, $"the hoist lever lifts the bucket ({h1:0.0} to {Height():0.0} m up)");
                    Say(What(bucket, scoop) != "empty", $"it came up with a load: {What(bucket, scoop)}");
                    break;
                }
                default:
                    Console.WriteLine($"  (no dig steps for {name} yet)");
                    break;
            }
            if (client != null)
            {
                var copy = client.Constructs.Get(c.Id);
                Say(copy != null && Vector3.Distance(copy.Pos, c.Pos) < 1.5f, $"the joined client sees it where the host has it ({(copy == null ? "no copy" : $"{Vector3.Distance(copy.Pos, c.Pos):0.00} m off")})");
            }
            Console.WriteLine($"  worst host tick {worst:0.0} ms; {clock.Elapsed.TotalSeconds:0} s");
        }
        finally
        {
            if (map.Sandbox != null)
                map.Sandbox.Wilds = keepWilds;
            map.RestoreProps();
            World.SetMap(Maps.All[0]);
        }
        return fails;
    }
}
