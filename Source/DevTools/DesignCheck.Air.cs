using System.Numerics;

namespace CallOfSlop;

public static partial class DesignCheck
{
    /// <summary>
    /// <c>--design-check NAME --air</c>: the design's compartments (docs/sandbox/PRESSURE.md) and their ways, with the part each leaf or
    /// glass is; the leak rays' verdict (which can't hold air); then, in space, its air for 20 s (sealed rooms hold, leaky ones vent and
    /// aren't filled), a door out opened against the pressure (it cycles), and a room's shell holed (its bulkheads shut).
    /// </summary>
    private static void Air(Run run)
    {
        var c = run.Body;
        var world = run.World;
        if (c.RoomAir is not { } R)
        {
            run.Fail(c.HasDesign ? "the body has no compartments (no rooms, or no layout made)" : "not a design body");
            return;
        }
        var L = R.L;
        DesignAirLeaks.Wait(L);
        Console.WriteLine($"[air] {L.Rooms.Length} compartments, {L.Ways.Length} ways, {L.ShellOf.Count} shell elements");
        for (var k = 0; k < L.Rooms.Length; k++)
        {
            var cp = L.Rooms[k];
            Console.WriteLine($"[air]   {k}: {cp.Name}, {cp.Volume:0.0} m3{(cp.Airlock ? ", airlock" : "")}{(cp.NoShell ? ", no walls" : "")}, rooms {string.Join(" ", cp.Rooms.Select(i => L.D.Rooms[i].Id))}, floor at {Floor(cp)}, shell part {R.Anchor[k]}, leak {L.Leak[k] * 1e4:0} cm2");
        }
        var missing = 0;
        for (var i = 0; i < L.Ways.Length; i++)
        {
            var w = L.Ways[i];
            var part = R.WayNamed[i] ? R.WayPart[i] >= 0 ? $"part {R.WayPart[i]}" : "NO PART" : "-";
            if (R.WayNamed[i] && R.WayPart[i] < 0 || R.WayNamed2[i] && R.WayPart2[i] < 0)
                missing++;
            var door = R.WayPart[i] >= 0 && c.DoorOf(R.WayPart[i]) is var dk and >= 0 ? $" door {dk}" : "";
            Console.WriteLine($"[air]   way {i}: {w.Name} ({w.Kind}) {L.Rooms[w.A].Name} -> {(w.B < 0 ? "outside" : L.Rooms[w.B].Name)}, {w.Area:0.00} m2, {w.Element ?? "-"} {part}{door}{(w.Element2 != null ? $", then {w.Element2} part {R.WayPart2[i]}" : "")}");
        }
        foreach (var n in L.Notes)
            Console.WriteLine($"[air]   note: {n}");
        if (missing > 0)
            run.Fail($"{missing} ways name a leaf or glass with no part in the body (they count as open)");
        // The rays tried: with every pane of glass taken out, each compartment with a window to outside must leak.
        var glassOut = new HashSet<int>();
        foreach (var w in L.Ways)
            if (w is { Kind: AirWayKind.Glass, B: < 0 })
                glassOut.Add(w.A);
        if (glassOut.Count > 0)
        {
            var trial = new AirLayout { D = L.D, Rooms = L.Rooms, Ways = L.Ways, Leak = new float[L.Rooms.Length] };
            DesignAirLeaks.RunNow(trial, [.. run.Els.Where(e => !e.Glass)], "(its glass taken out)");
            for (var i = 0; i < L.Ways.Length; i++)
                if (L.GlassSeen is { } gs && !gs[i])
                    glassOut.Remove(L.Ways[i].A); // (a pane its room can't see: not a way; said above)
            var found = glassOut.Count(k => trial.Leak[k] > 0);
            Console.WriteLine($"[air] the leak rays with the glass out: {found} of the {glassOut.Count} compartments with windows out leak");
            if (found < glassOut.Count)
                run.Fail("the leak rays missed a window with its glass taken out");
        }
        var air = ShipAir.AirBody(world, c);
        Console.WriteLine($"[air] life support: {(air == null ? "none" : ShipAir.Line(air))}");

        // In space for 20 s, every door shut.
        ShipRooms.TestOutside = 0;
        (world.PlayerSpots[0], world.PlayerSpotCount) = (c.WorldCom, 1); // (someone aboard: stepped as near; --air-far leaves it far, every 5 s)
        if (run.Has("--air-far"))
            world.PlayerSpotCount = 0;
        try
        {
            for (var k = 0; k < c.DoorCount; k++)
                if (ConstructDoors.TargetOpen(c, c.Doors[k].Part))
                    ConstructDoors.Command(world, c, k, false);
            Steps(world, 20);
            Pressures(R, "after 20 s in space, doors shut");
            for (var k = 0; k < L.Rooms.Length; k++)
                if (!L.Rooms[k].NoShell && L.Leak[k] == 0 && R.Hole[k] == 0 && R.Pressure(k) < 0.9f)
                    Console.WriteLine($"[air]   {L.Rooms[k].Name} lost pressure with no leak of its own: an open way ({R.Pressure(k):0.00} atm)");

            // A door out, opened against the pressure: it says why, cycles and opens.
            var outWay = -1;
            for (var pass = 0; pass < 2 && outWay < 0; pass++)
                for (var i = 0; i < L.Ways.Length && outWay < 0; i++)
                    if (L.Ways[i] is { Kind: AirWayKind.Door, B: < 0 } w && R.WayPart[i] >= 0 && c.DoorOf(R.WayPart[i]) >= 0 && R.Pressure(w.A) > 0.5f && (pass == 1 || L.Rooms[w.A].Airlock))
                        outWay = i; // (an airlock's first)
            if (outWay < 0)
                Console.WriteLine("[air] no door out of a pressurised compartment to try");
            else
            {
                var w = L.Ways[outWay];
                var door = c.Doors[c.DoorOf(R.WayPart[outWay])].Part;
                var said = ConstructDoors.Use(world, c, door);
                Console.WriteLine($"[air] F on {w.Name} of {L.Rooms[w.A].Name} ({L.Rooms[w.A].Volume:0} m3, {R.Pressure(w.A):0.00} atm): \"{said}\"");
                if (said == "")
                    run.Fail("a door out opened straight into space");
                else if (said != null && said.Contains("F again", StringComparison.Ordinal) && !said.StartsWith("cycling", StringComparison.Ordinal))
                {
                    var again = ConstructDoors.Use(world, c, door);
                    Console.WriteLine($"[air]   F again: \"{again}\" (forced)");
                    if (again != "")
                        run.Fail("a second F didn't force the door");
                }
                Steps(world, 30);
                Console.WriteLine($"[air]   30 s on: {L.Rooms[w.A].Name} {R.Pressure(w.A):0.00} atm, the door {(ConstructDoors.TargetOpen(c, door) ? "open" : "shut")}; {(air == null ? "" : ShipAir.Line(air))}");
                if (R.Cycle < 0 && !ConstructDoors.TargetOpen(c, door) && said is { Length: > 0 } && said.StartsWith("cycling", StringComparison.Ordinal))
                    run.Fail("the cycle ended with the door still shut");
                ConstructDoors.Command(world, c, c.DoorOf(door), false);
                Steps(world, 5);
            }

            // A room's shell holed: it vents, its doors shut, the rest hold.
            var big = -1;
            for (var k = 0; k < L.Rooms.Length; k++)
                if (R.Anchor[k] >= 0 && R.Pressure(k) > 0.8f && (big < 0 || L.Rooms[k].Volume > L.Rooms[big].Volume))
                    big = k;
            if (big >= 0)
            {
                // Its doors open first, so the bulkheads have something to shut.
                for (var i = 0; i < L.Ways.Length; i++)
                    if (L.Ways[i] is { Kind: AirWayKind.Door } w && w.B >= 0 && (w.A == big || w.B == big) && R.WayPart[i] >= 0 && c.DoorOf(R.WayPart[i]) is var dk and >= 0)
                        ConstructDoors.Command(world, c, dk, true);
                Steps(world, 5);
                world.DamagePart(c, R.Anchor[big], 300, out _, raw: true);
                Console.WriteLine($"[air] {L.Rooms[big].Name}'s shell holed: {R.Hole[big] * 1e4:0} cm2");
                Steps(world, 1);
                Console.WriteLine($"[air]   alarm: {R.Alarm ?? "(none)"}");
                Steps(world, 20);
                Pressures(R, "20 s after the hole");
                CrewSuits(run, world, c, L.Rooms[big], air);
                // Patched (a welder's work), then a door into it from a room still pressurised: the life support fills it to match, then it opens.
                ref var sp = ref c.Parts[R.Anchor[big]];
                sp.Health = MathF.Max(1, sp.D.Health);
                sp.Broken = false;
                if (sp.D.CfgSlot[(int)CfgKey.Hole] is var hs and >= 0)
                    sp.Cfg[hs] = 0;
                ShipRooms.Build(c);
                var into = -1;
                for (var i = 0; i < L.Ways.Length && into < 0; i++)
                    if (L.Ways[i] is { Kind: AirWayKind.Door } w && w.B >= 0 && (w.A == big || w.B == big) && R.WayPart[i] >= 0 && c.DoorOf(R.WayPart[i]) >= 0
                        && R.Pressure(w.A == big ? w.B : w.A) > 0.8f && R.Pressure(big) < 0.75f)
                        into = i;
                if (into >= 0)
                {
                    var w = L.Ways[into];
                    var door = c.Doors[c.DoorOf(R.WayPart[into])].Part;
                    var said = ConstructDoors.Use(world, c, door);
                    Console.WriteLine($"[air] patched; F on the door {L.Rooms[w.A].Name} - {L.Rooms[w.B].Name}: \"{said}\"");
                    Steps(world, 60);
                    Console.WriteLine($"[air]   60 s on: {L.Rooms[big].Name} {R.Pressure(big):0.00} atm, the door {(ConstructDoors.TargetOpen(c, door) ? "open" : "shut")}; {(air == null ? "no life support" : ShipAir.Line(air))}");
                    if (air != null && ShipAir.Pressurised(air) && !ConstructDoors.TargetOpen(c, door))
                        run.Fail("the cycle into a patched room didn't open its door");
                }
            }
            var (stepMs, bytes) = ShipRooms.TimeStep(world, c, 2000);
            Console.WriteLine($"[air] a step of its rooms: {stepMs * 1000:0.0} us, {bytes} bytes allocated over 2000 steps");
            if (bytes > 0)
                run.Fail("the rooms' step allocates");
            // Who breathes where: asked every tick for everyone aboard, so it allocates nothing (rooms out to the hull included).
            var spots = L.Rooms.Select(cp => c.Pos + Vector3.Transform(Floor(cp) + Vector3.UnitY, c.Rot)).ToArray();
            foreach (var s in spots)
                ShipRooms.Breathable(c, s);
            var a0 = GC.GetAllocatedBytesForCurrentThread();
            var inside = 0;
            for (var k = 0; k < 1000; k++)
                foreach (var s in spots)
                    inside += ShipRooms.CompAt(c, s) >= 0 ? 1 : 0;
            var breathBytes = GC.GetAllocatedBytesForCurrentThread() - a0;
            Console.WriteLine($"[air] where people breathe: {inside / 1000} of {spots.Length} rooms' floors are in their compartment, {breathBytes} bytes over {1000 * spots.Length} asks");
            if (breathBytes > 0)
                run.Fail("finding a person's compartment allocates");
            // The wire: what a client reads is what the server has.
            R.NetDirty = true;
            var pw = new PacketWriter(512);
            if (ShipRooms.Write(pw, c))
            {
                var r = new PacketReader(pw.Span[1..]);
                var saved = (float[])R.Gas.Clone();
                Array.Clear(R.Gas);
                ConstructNet.Read(ref r, world, 0);
                var worst = 0f;
                for (var k = 0; k < R.Gas.Length; k++)
                    worst = MathF.Max(worst, MathF.Abs(R.Gas[k] - saved[k]) / L.Rooms[k].Volume / ShipRooms.Rho0);
                Console.WriteLine($"[air] the wire: {pw.Length} bytes, read back within {worst:0.00000} atm");
                if (worst > 0.001f)
                    run.Fail("the wire's pressures don't match");
                Array.Copy(saved, R.Gas, saved.Length);
            }
        }
        finally
        {
            ShipRooms.TestOutside = null;
        }
    }

    /// <summary>
    /// A hand of a crew record standing in the holed room (docs/sandbox/crew.md "Suits"), a second at a time for a minute, with the ship's suit
    /// lockers: they go for a suit, hold their breath on the way, and are in one before it runs out when a locker is near; with none aboard,
    /// they choke. The game's side (a body's suit, its cost) is GameShipAir.cs; this is CrewWorld.SuitLook against the real rooms.
    /// </summary>
    private static void CrewSuits(Run run, ConstructWorld world, Construct c, AirRoomDef room, Construct? air)
    {
        var crew = new CrewWorld();
        if (crew.Crew(c, ShipAiMode.Everyone) is not { MemberCount: > 0 } cs)
        {
            Console.WriteLine("[air] crew in the holed room: no crew stations aboard, not tried");
            return;
        }
        var m = cs.Members[0];
        var spot = c.Pos + Vector3.Transform(Floor(room) + Vector3.UnitY * 1.5f, c.Rot);
        int lockers = 0;
        var near = float.MaxValue;
        for (var i = 0; i < c.PartCount; i++)
            if (c.DefOf(i).Eva == EvaPart.Locker && !c.Parts[i].Broken)
            {
                lockers++;
                near = MathF.Min(near, Vector3.Distance(spot, ConstructRender.PartCentre(c, i))); // (both world points, as the game's CrewLockerWalk)
            }
        int held = 0, worst = 0, on = -1;
        for (var sec = 1; sec <= 60; sec++)
        {
            Steps(world, 1); // (the room goes on venting)
            crew.Tick += World.TickRate;
            var breathable = ShipRooms.Breathable(c, spot); // (the check's ship is in space: the room's own pressure, its unit or none)
            var ch = crew.SuitLook(cs, m, breathable, false, lockers > 0, lockers > 0 ? near : 10);
            if (ch == SuitChange.Going)
                Console.WriteLine($"[air]   {sec} s: the hand goes for a suit ({near:0.0} m to the nearest of {lockers} lockers, {(crew.SuitAt[m] - crew.Tick) / (float)World.TickRate:0} s)");
            else if (ch == SuitChange.On)
                (on, _) = (sec, 0);
            held = crew.SuitedUp(m) || breathable ? 0 : held + 1;
            worst = Math.Max(worst, held);
        }
        var choked = worst > Eva.BreathSeconds;
        Console.WriteLine($"[air] crew in the holed room: {(lockers == 0 ? "no suit lockers aboard" : on > 0 ? $"in a suit {on} s after" : "never got a suit")}, breath held {worst} s at most{(choked ? $": CHOKED (past {Eva.BreathSeconds:0} s)" : "")}");
        if (lockers > 0 && on < 0)
            run.Fail("a hand in a vented room with suit lockers aboard never got into a suit");
    }

    private static Vector3 Floor(AirRoomDef cp)
    {
        var m = (cp.Boxes[0].Min + cp.Boxes[0].Max) * 0.5f;
        m.Y = cp.Boxes[0].Min.Y + 0.1f;
        return m;
    }

    private static void Steps(ConstructWorld world, float seconds)
    {
        for (var k = 0; k < (int)(seconds * World.TickRate); k++)
            world.Step(World.Query, World.TickDt);
    }

    private static void Pressures(RoomAir R, string when)
    {
        var line = string.Join(", ", Enumerable.Range(0, R.Gas.Length).Select(k => $"{R.L.Rooms[k].Name} {R.Pressure(k):0.00}"));
        Console.WriteLine($"[air] {when}: {line} atm (filling {R.Filling:0.00} kg/s)");
    }
}
