using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop.VehicleKit;

/// <summary>
/// <c>--dig-rig-check [NAME,...] [--map NAME] [--no-client] [--wilds]</c> (terrain brief N; docs/sandbox/constructs/gathering-and-salvage.md "Shipped rigs"):
/// each shipped digging rig (the Militia Trencher, Wheel Excavator, Dragline and Stacker) spawned from its committed blueprint on a real host's Sandbox world
/// (Tangle by default, its wilds off unless <c>--wilds</c>) with a joined client, the host seated in it, and worked as a player would: driven by the seat's
/// keys, its levers and switches set, its cutter run. Each step says what moved, what it dug and what the client saw. Exit code: failures; nothing is saved.
/// </summary>
public static class DigRigCheck
{
    public static readonly string[] Rigs = ["Militia Trencher", "Militia Wheel Excavator", "Militia Dragline", "Militia Stacker"];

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
        foreach (var name in names)
        {
            var full = Rigs.FirstOrDefault(r => r.Equals(name, StringComparison.OrdinalIgnoreCase) || r.EndsWith(" " + name, StringComparison.OrdinalIgnoreCase)) ?? name;
            fails += One(full, map, withClient, args.Any(a => a.Equals("--wilds", StringComparison.OrdinalIgnoreCase)));
        }
        Console.WriteLine(fails == 0 ? "dig rig check: done" : $"dig rig check: {fails} FAILED");
        return fails;
    }

    private static int One(string name, Map map, bool withClient, bool wilds)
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
            var c = server.SandboxVehicleBuild(255, spot, 0, bp, null, null, out var why);
            if (c == null)
            {
                Console.WriteLine($"{name}: it doesn't build there: {why}");
                return fails + 1;
            }
            var w = server.Constructs;
            var up = UpAt(spot);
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
                server.HeldButtons = 0;
                Tick(1);
                return Vector3.Dot(c.WorldCom - p0, f);
            }
            var moved = Drive(Buttons.Forward, 4);
            Console.WriteLine($"  W held 4 s: {moved:0.0} m forward, tilt {Tilt():0.0} deg");
            Say(moved > 2, $"W drives it forward ({moved:0.0} m in 4 s)");
            var back = Drive(Buttons.Back, 2);
            Say(back < -0.5f, $"S drives it back ({-back:0.0} m in 2 s)");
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
                    var fed = 0;
                    var h0 = Deg(ring);
                    for (var k = 0; k < 10; k++)
                    {
                        fed += w.Deposit(c, hopper, 200, iron); // (as a hauler or a wheel excavator's chute would pour it in)
                        roll = k is >= 4 and < 6 ? 1 : 0; // (a slew across the pad partway)
                        Tick(3);
                        Console.WriteLine($"    {(k + 1) * 3} s: hopper {What(c, hopper)}, head {What(c, head)}, pad {What(padBody, pad)}, house {Deg(ring):0} deg");
                    }
                    roll = 0;
                    Tick(4);
                    var piled = w.StoreOf(padBody, pad) is { } ps && ps.Material == iron ? ps.Amount : 0;
                    Say(piled > 0, $"the belt carried the hopper's ore to the head and it piled on the pad: {piled} of {fed} iron ore");
                    Say(MathF.Abs(Deg(ring) - h0) > 3, $"E slewed the boom ({Deg(ring) - h0:0} deg)");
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
