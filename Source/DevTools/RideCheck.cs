using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--ride-check [BLUEPRINT,...] [--speed V] [--turn DEG/S] [--space]</c>: walks a player round a moving ship headless and
/// reports every tick their frame changed or lapsed (docs/sandbox/design/construct-frame-notes.md). Each blueprint is built on
/// the Construct Yard, lifted clear of the ground and moved as the physics would (its pose, velocity and turn set each tick);
/// a player is set down on standing spots found on its parts, walks four ways and jumps, through the real movement step
/// (<see cref="World.Simulate"/> and <see cref="ConstructWorld.BlockPlayer"/>). A dev tool: it allocates freely.
/// </summary>
public static partial class RideCheck
{
    public static int Cli(string[] args)
    {
        string Arg(string name, string def) => args.SkipWhile(a => !a.Equals(name, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() ?? def;
        var names = Arg("--ride-check", "Zero Day Frigate,Shuttle");
        if (names.StartsWith("--"))
            names = "Zero Day Frigate,Shuttle";
        var speed = float.Parse(Arg("--speed", "10"), System.Globalization.CultureInfo.InvariantCulture);
        var turn = float.Parse(Arg("--turn", "10"), System.Globalization.CultureInfo.InvariantCulture) * MathF.PI / 180f;
        var spots = int.Parse(Arg("--spots", "8"));
        var mapName = Arg("--map", "Proving Ground");
        if (Maps.Find(mapName) is not { } yard)
        {
            Console.WriteLine($"no {mapName} map");
            return 1;
        }
        yard.RestoreProps();
        World.SetMap(yard);
        HeldOnly = args.Any(a => a.Equals("--held", StringComparison.OrdinalIgnoreCase));
        LooseOnly = args.Any(a => a.Equals("--loose", StringComparison.OrdinalIgnoreCase));
        LooseMany = int.Parse(Arg("--loose-many", "0"));
        ConstructFrames.LocalSolve = !args.Any(a => a.Equals("--world-solve", StringComparison.OrdinalIgnoreCase)); // (posed ships' riders stepped in the world, as before the local solve)
        Offset = float.Parse(Arg("--offset", "0"), System.Globalization.CultureInfo.InvariantCulture); // (metres out along x: the floats' grain there, 30000 for Caledon's orbits)
        Trace = args.Any(a => a.Equals("--trace", StringComparison.OrdinalIgnoreCase));
        Feet = args.Any(a => a.Equals("--feet", StringComparison.OrdinalIgnoreCase)); // (--cling: the drawn feet against the faces under them)
        if (args.Any(a => a.Equals("--cling", StringComparison.OrdinalIgnoreCase)) && args.Any(a => a.Equals("--net", StringComparison.OrdinalIgnoreCase)))
            return ClingNet(yard, names.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)[0], float.Parse(Arg("--speed", "4"), System.Globalization.CultureInfo.InvariantCulture), turn, int.Parse(Arg("--lag", "0")));
        if (args.Any(a => a.Equals("--cling-step", StringComparison.OrdinalIgnoreCase)))
            return ClingStep(Arg("--plate", "Ramp Deck Medium 8x5"));
        if (args.Any(a => a.Equals("--cling", StringComparison.OrdinalIgnoreCase)))
        {
            var cbad = 0;
            foreach (var name in names.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                cbad += Cling(name, speed, spots);
            Console.WriteLine($"ride check --cling: {cbad} fault(s)");
            return cbad > 0 ? 1 : 0;
        }
        if (LooseOnly)
        {
            LooseSpeeds = Arg("--speeds", args.Any(a => a.Equals("--speed", StringComparison.OrdinalIgnoreCase)) ? Arg("--speed", "10") : "0,60,120,200")
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            if (names == "Zero Day Frigate,Shuttle")
                names += ",4x4 Truck";
        }
        var bad = HeldOnly || LooseOnly ? 0 : Lift(speed);
        foreach (var name in names.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            bad += One(name, speed, turn, spots);
        Console.WriteLine($"ride check: {bad} lapse(s)");
        return bad > 0 ? 1 : 0;
    }

    private static int One(string name, float speed, float turn, int maxSpots)
    {
        var bp = ConstructBuild.FindBlueprint(name) ?? DesignBlueprint(name);
        var w = new ConstructWorld();
        var c = bp == null ? null : ConstructBuild.BuildOnGround(w, bp, ConstructWorld.Ground(World.Query, 0, 0), 0, out _);
        if (c == null)
        {
            Console.WriteLine($"{name}: doesn't build");
            return 1;
        }
        c.Rebuild();
        var frees = 0;
        for (var j = 0; j < c.JointCount; j++)
            frees += c.Joints[j].Freeform ? 1 : 0;
        Console.WriteLine($"{name}: {c.PartCount} parts, {c.JointCount} joints ({frees} freeform), bounds {c.LocalMin} .. {c.LocalMax}");
        Pose(w, c, c.Pos + new Vector3(Offset, 30f, 0), c.Rot, Vector3.Zero, Vector3.Zero);
        var found = Spots(c, maxSpots);
        found.AddRange(Spots(c, 4, joints: true));
        Console.WriteLine($"  {found.Count} standing spots");
        if (LooseOnly)
        {
            var looseBad = 0;
            if (found.Count < 2)
            {
                Console.WriteLine("  loose: fewer than two standing spots");
                return 0;
            }
            foreach (var v in LooseSpeeds)
            {
                looseBad += Loose(w, c, found[0].Item2, found[found.Count / 2].Item2, v, turn, posed: false);
                looseBad += Loose(w, c, found[0].Item2, found[found.Count / 2].Item2, v, turn, posed: true);
            }
            return looseBad;
        }
        if (HeldOnly)
        {
            var heldBad = 0;
            for (var k = 0; k < Math.Min(found.Count, 3); k++)
            {
                heldBad += Held(w, c, found[k].Item2, speed, turn, posed: false);
                heldBad += Held(w, c, found[k].Item2, speed, turn, posed: true);
            }
            return heldBad;
        }
        var lapses = 0;
        var clock = 0;
        var home = c.Pos;
        foreach (var (part, local) in found)
        {
            c.Pos = c.PrevPos = home; // (back over the yard: the map's edge clamps a player)
            var s = new MoveState { Position = c.ToWorld(local) + new Vector3(0, 0.03f, 0) };
            s.Velocity = c.PointVel(s.Position); // (set down moving with it)
            var vel = Vector3.Zero;
            var ang = Vector3.Zero;
            var log = new List<string>();
            int frameless = 0, segSwaps = 0, bodySwaps = 0, airTicks = 0, maxAir = 0, inFrameLapses = 0, leftAt = -1;
            var leaveRel = 0f;
            var after = float.NaN;
            var lastBody = (ushort)0;
            var lastSeg = (byte)0;
            for (var t = 0; t < 60 * 15; t++)
            {
                // Speed up over two seconds, then on, turning.
                var k = MathF.Min(1f, clock++ / 120f);
                var fwd = Vector3.Transform(-Vector3.UnitZ, c.Rot);
                vel = fwd * speed * k;
                ang = new Vector3(0, turn * k, 0);
                var q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, ang.Y * World.TickDt) * c.Rot;
                Pose(w, c, c.Pos + vel * World.TickDt, q, vel, ang);
                var phase = t / 120; // (2 s each: settle, then four walks, then jumps)
                var b = Buttons.None;
                var yaw = 0f;
                if (phase >= 1 && phase <= 4)
                {
                    b = Buttons.Forward;
                    yaw = (phase - 1) * MathF.PI * 0.5f;
                }
                else if (phase >= 5 && t % 50 == 0)
                    b = Buttons.Jump | Buttons.Forward;
                else if (phase >= 5)
                    b = Buttons.Forward;
                // The look in the ship's frame (as a client sends it).
                var cmd = new InputCmd { Buttons = b, Yaw = yaw, SpeedPct = 100, RideBody = s.RideBody, RideYaw = yaw };
                World.Simulate(ref s, cmd);
                w.BlockPlayer(ref s, World.HeightOf(s.Stance), server: true, who: 1);
                if (t < 30)
                {
                    lastBody = s.RideBody;
                    lastSeg = s.RideSeg;
                    continue;
                }
                if (s.RideBody == 0)
                {
                    var iq = Quaternion.Conjugate(c.Rot);
                    if (ConstructRide.InFrame(c, c.ToLocal(s.Position), Vector3.Transform(Vector3.UnitY, iq), 0f, 0f)) // (left past the padded frame, a player is caught again inside its bounds proper)
                        inFrameLapses++;
                    if (leftAt < 0)
                    {
                        leftAt = t;
                        leaveRel = (s.Velocity - c.PointVel(s.Position)).Length();
                    }
                    if (t == leftAt + 60)
                        after = new Vector2(s.Velocity.X, s.Velocity.Z).Length();
                    frameless++;
                    if (frameless < 6)
                        log.Add($"t{t}: no frame (grounded {s.Grounded}, local {c.ToLocal(s.Position)}, rel speed {(s.Velocity - c.PointVel(s.Position)).Length():0.0})");
                }
                if (s.RideBody != lastBody && s.RideBody != 0 && lastBody != 0)
                    bodySwaps++;
                if (s.RideBody == lastBody && s.RideSeg != lastSeg)
                {
                    segSwaps++;
                    if (segSwaps < 6)
                        log.Add($"t{t}: segment {lastSeg} -> {s.RideSeg}");
                }
                if (s.RideBody != 0 && !s.Grounded)
                {
                    airTicks++;
                    maxAir = Math.Max(maxAir, s.RideAir);
                }
                lastBody = s.RideBody;
                lastSeg = s.RideSeg;
            }
            var lost = inFrameLapses > 0;
            lapses += lost ? 1 : 0;
            Console.WriteLine($"  from {c.DefOf(part).Name}#{part} at {local}: frameless {frameless} ticks ({inFrameLapses} inside its bounds), segment swaps {segSwaps}, body swaps {bodySwaps}, air ticks {airTicks} (longest {maxAir}), ends {(s.RideBody == 0 ? "OFF" : "on")} at {c.ToLocal(s.Position)}"
                + (leftAt >= 0 ? $"; left at t{leftAt} {leaveRel:0.0} m/s off the ship's point speed ({speed:0} m/s), across {after:0.0} m/s a second later" : ""));
            foreach (var l in log)
                Console.WriteLine("     " + l);
        }
        // Spawn into motion: a loose plate made a metre over the first spot, as any path makes a body.
        if (found.Count > 0)
        {
            var at = c.ToWorld(found[0].Item2) + Vector3.Transform(new Vector3(0, 1f, 0), c.Rot);
            if (ConstructBuild.PlaceNew(w, ConstructParts.Need("Deck Plate"), at, 0) is { } loose)
            {
                loose.Vel = Vector3.Zero;
                ConstructRide.SpawnIntoMotion(w);
                loose.Rebuild();
                var want = c.PointVel(loose.WorldCom);
                Console.WriteLine($"  spawned plate: {loose.Vel.Length():0.00} m/s, the ship there {want.Length():0.00} m/s (off by {(loose.Vel - want).Length():0.000}), spin {loose.AngVel.Y:0.000} (ship {c.AngVel.Y:0.000})");
                if ((loose.Vel - want).Length() > 0.05f)
                    lapses++;
                w.Remove(loose);
            }
            // ...and one dropped 1.5 m out past its side, in the air: still in its frame.
            var side = c.ToWorld(new Vector3(c.LocalMax.X + 1.5f, (c.LocalMin.Y + c.LocalMax.Y) * 0.5f, (c.LocalMin.Z + c.LocalMax.Z) * 0.5f));
            if (ConstructBuild.PlaceNew(w, ConstructParts.Need("Deck Plate"), side, 0) is { } beside)
            {
                beside.Vel = Vector3.Zero;
                ConstructRide.SpawnIntoMotion(w);
                beside.Rebuild();
                var want = c.PointVel(beside.WorldCom);
                Console.WriteLine($"  plate beside its hull: {beside.Vel.Length():0.00} m/s, the ship there {want.Length():0.00} m/s");
                if ((beside.Vel - want).Length() > 0.05f)
                    lapses++;
                w.Remove(beside);
            }
            // ...and one cut free there that the physics then steps: it keeps the ship's speed past the physics' limit (a part
            // detached from a fast ship flew off behind it: Construct.SpeedKept). Made well over the ship, so the step meets
            // nothing, and the ship is held where it is for that step.
            if (ConstructBuild.PlaceNew(w, ConstructParts.Need("Deck Plate"), at + GravityFrames.UpAt(at) * (c.Radius * 2 + 20f), 0) is { } cut)
            {
                cut.Rebuild();
                cut.Vel = c.PointVel(cut.WorldCom);
                cut.AngVel = c.AngVel;
                var want = cut.Vel;
                ConstructRide.SpawnIntoMotion(w);
                c.Anchored = true;
                ConstructPhysics.Step(w, World.Query, World.TickDt);
                c.Anchored = false;
                var off = Vector3.Dot(want - cut.Vel, want.LengthSquared() > 1e-4f ? Vector3.Normalize(want) : Vector3.Zero);
                Console.WriteLine($"  plate cut free, a physics step on: {cut.Vel.Length():0.00} m/s, the ship there {want.Length():0.00} m/s (fell behind by {off:0.00} m/s)");
                if (off > 0.5f)
                    lapses++;
                w.Remove(cut);
            }
        }
        c.Pos = c.PrevPos = home - Vector3.Transform(-Vector3.UnitZ, c.Rot) * MathF.Min(speed * 2.5f, 120f); // (back over the yard, and short of it by half the flight: the map's edge clamps a flyer too; past 50 m/s the yard is too small, try it in space)
        lapses += NoclipBoard(w, c, speed);
        lapses += NoclipBoardKey(w, c, speed);
        return lapses;
    }

    /// <summary>
    /// The Board inside key (ConstructRideInterior.cs): a noclip flyer 40 m off the moving ship's side aims at its middle and
    /// presses it; they must be set down inside, under its roof, and stay on that floor while it flies on.
    /// </summary>
    /// <summary>
    /// A flyer held in <paramref name="c"/>'s frame for a set-down inside: the server's search stepped a slice a tick as
    /// Game.NoclipHoldTick steps it, the ship flying on and the flyer held in it meanwhile, then set down.
    /// </summary>
    private static string Settle(ConstructWorld w, Construct c, ref MoveState s, float speed)
    {
        if (!s.NoclipHold)
            return "NOT held";
        var search = new ConstructRide.InteriorSearch();
        search.Begin(w, c, s.Position, World.HeightOf(Stance.Stand));
        var moved = 0f;
        var start = c.ToLocal(s.Position);
        while (!search.Step(ConstructRide.InteriorBudgetMs) && search.Ticks < 600)
        {
            var vel = Vector3.Transform(-Vector3.UnitZ, c.Rot) * speed;
            Pose(w, c, c.Pos + vel * World.TickDt, c.Rot, vel, Vector3.Zero);
            World.Simulate(ref s, new InputCmd { SpeedPct = 100, RideBody = s.RideBody });
            moved = MathF.Max(moved, (c.ToLocal(s.Position) - start).Length());
        }
        if (search.Found)
            ConstructRide.NoclipSetDown(ref s, c, search.Spot);
        else
        {
            s.NoclipHold = s.Noclip = false;
            NoclipMove.Leave(ref s, 0, w);
        }
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"held {search.Ticks} ticks (drifted {moved:0.00} m in the frame), {search.Rays} rays down {search.Columns} columns, {search.WorstMs:0.00} ms at worst a tick, {search.Ms:0.0} ms in all{(search.Found ? "" : ", NO floor inside")}");
    }

    private static int NoclipBoardKey(ConstructWorld w, Construct c, float speed)
    {
        var was = ConstructRide.Bodies;
        ConstructRide.Bodies = w;
        try
        {
            var mid = (c.LocalMin + c.LocalMax) * 0.5f;
            var s = new MoveState { Position = c.ToWorld(mid with { X = c.LocalMax.X + 40f }), Noclip = true };
            World.Simulate(ref s, new InputCmd { SpeedPct = 100, NoclipBoard = c.Id, NoclipBoardAt = mid });
            var held = Settle(w, c, ref s, speed);
            var at = c.ToLocal(s.Position);
            var roofed = s.RideBody == c.Id && w.Raycast(s.Position + s.RideUpW * 0.5f, s.RideUpW, ConstructRide.InteriorRoof, out _, only: c);
            int grounded = 0, off = 0;
            for (var k = 0; k < 60 * 2; k++)
            {
                var vel = Vector3.Transform(-Vector3.UnitZ, c.Rot) * speed;
                Pose(w, c, c.Pos + vel * World.TickDt, c.Rot, vel, Vector3.Zero);
                World.Simulate(ref s, new InputCmd { SpeedPct = 100, RideBody = s.RideBody });
                w.BlockPlayer(ref s, World.HeightOf(s.Stance), server: true, who: 1);
                grounded += s.Grounded && s.RideBody == c.Id ? 1 : 0;
                off += s.RideBody != c.Id ? 1 : 0;
            }
            var drift = (c.ToLocal(s.Position) - at).Length();
            Console.WriteLine($"  board inside key: set down at {at}, {(roofed ? "under its roof" : "NOT under a roof")}, grounded {grounded} of 120 ticks, out of its frame {off}, moved {drift:0.00} m in it; {held}");
            return s.RideBody != c.Id || off > 0 || grounded < 100 ? 1 : 0;
        }
        finally
        {
            ConstructRide.Bodies = was;
        }
    }

    /// <summary>
    /// Creative noclip into the moving ship (NoclipMove.cs, ConstructRide.NoclipFrame): a flyer hovers still in its path, the
    /// ship overtakes them and they are caught into its frame; they hover on while it flies on and turns (they must stay in);
    /// then they leave noclip and must stand in the ship, on a deck.
    /// </summary>
    private static int NoclipBoard(ConstructWorld w, Construct c, float speed)
    {
        var was = ConstructRide.Bodies;
        ConstructRide.Bodies = w;
        try
        {
            var mid = (c.LocalMin + c.LocalMax) * 0.5f;
            var start = c.ToWorld(new Vector3(mid.X, mid.Y, c.LocalMin.Z - 6f)); // (still, in its path ahead of the bow: it overtakes them)
            var s = new MoveState { Position = start };
            var yaw = 0f;
            int caught = -1, lost = 0, t = 0;
            var vel = Vector3.Transform(-Vector3.UnitZ, c.Rot) * speed;
            for (; t < 60 * 2; t++)
            {
                var fwd = Vector3.Transform(-Vector3.UnitZ, c.Rot);
                vel = fwd * speed;
                var q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.05f * World.TickDt) * c.Rot;
                Pose(w, c, c.Pos + vel * World.TickDt, q, vel, new Vector3(0, 0.05f, 0));
                var b = Buttons.None;
                var cmd = new InputCmd { Buttons = b, Yaw = yaw, SpeedPct = 100, Noclip = true, RideBody = s.RideBody, RideYaw = 0 };
                World.Simulate(ref s, cmd);
                if (s.RideBody == c.Id && caught < 0)
                    caught = t;
                else if (caught >= 0 && s.RideBody != c.Id)
                    lost++;
            }
            var inside = c.ToLocal(s.Position);
            Console.WriteLine($"  noclip in: {(caught < 0 ? "NEVER caught" : $"caught at t{caught}")}, out of its frame {lost} ticks after, at {inside} (bounds {c.LocalMin} .. {c.LocalMax})");
            // Leaving noclip there: the game finds room (Game.NoclipLeft), then they ride its frame.
            World.Simulate(ref s, new InputCmd { Yaw = yaw, SpeedPct = 100, RideBody = s.RideBody });
            var held = s.NoclipHold ? Settle(w, c, ref s, speed) : "not held (not inside its hull)";
            if (s.NoclipExit)
                NoclipMove.Leave(ref s, 0, w); // (as Game.NoclipLeft: out of what they are in, onto its deck)
            var roofed = s.RideBody == c.Id && w.Raycast(s.Position + s.RideUpW * 0.5f, s.RideUpW, ConstructRide.InteriorRoof, out _, only: c);
            Console.WriteLine($"  noclip set down at {c.ToLocal(s.Position)}, {(roofed ? "under its roof (inside)" : "with no roof over it")}; {held}");
            var grounded = 0;
            var off = 0;
            for (var k = 0; k < 60 * 3; k++, t++)
            {
                var fwd = Vector3.Transform(-Vector3.UnitZ, c.Rot);
                vel = fwd * speed;
                Pose(w, c, c.Pos + vel * World.TickDt, c.Rot, vel, Vector3.Zero);
                World.Simulate(ref s, new InputCmd { Yaw = yaw, SpeedPct = 100, RideBody = s.RideBody });
                w.BlockPlayer(ref s, World.HeightOf(s.Stance), server: true, who: 1);
                grounded += s.Grounded && s.RideBody == c.Id ? 1 : 0;
                off += s.RideBody != c.Id ? 1 : 0;
            }
            var end = c.ToLocal(s.Position);
            var on = s.RideBody == c.Id && s.Grounded && ConstructRide.InFrame(c, end, Vector3.UnitY, 0f, 0f);
            Console.WriteLine($"  noclip off: {(on ? "on a deck" : "NOT on a deck")} at {end}, grounded in its frame {grounded} of 180 ticks, out of it {off}, speed off the ship's {(s.Velocity).Length():0.00} m/s (relative)");
            return caught < 0 || lost > 0 || !on ? 1 : 0;
        }
        finally
        {
            ConstructRide.Bodies = was;
        }
    }

    /// <summary>
    /// A lift on a moving deck: a row of deck plates with a piston and a plate on it, the body driven along and the piston up
    /// and down (its pose and speed set each tick); a player standing on the lift's plate rides it in the body's frame.
    /// </summary>
    public static int Lift(float speed)
    {
        var w = new ConstructWorld();
        var plate = ConstructParts.Need("Deck Plate");
        if (ConstructBuild.PlaceNew(w, plate, ConstructWorld.Ground(World.Query, 0, 0), 0) is not { } c)
            return 1;
        var at = 0;
        for (var k = 1; k < 4; k++)
            at = Fit(w, c, at, "+z", plate, "-z");
        var piston = Fit(w, c, 1, "top11", ConstructParts.Need("Piston"), "base");
        var deck = piston < 0 ? -1 : Fit(w, c, piston, "top", plate, "bottom");
        c.Rebuild();
        if (deck < 0 || c.JointCount != 1)
        {
            Console.WriteLine($"lift: doesn't build (piston {piston}, deck {deck}, joints {c.JointCount})");
            return 1;
        }
        ref var j = ref c.Joints[0];
        Pose(w, c, c.Pos + new Vector3(0, 30f, 0), c.Rot, Vector3.Zero, Vector3.Zero);
        c.SolidBox(deck, 0, out var centre, out var half);
        var top = centre + new Vector3(0, half.Y + 0.03f, 0);
        c.SegPose(c.Parts[deck].Seg, out var sq, out var st);
        var s = new MoveState { Position = c.ToWorld(st + Vector3.Transform(top, sq)) };
        float worst = 0, angle = 0;
        int frameless = 0, onLift = 0;
        var fwd = Vector3.Transform(-Vector3.UnitZ, c.Rot);
        for (var t = 0; t < 60 * 8; t++)
        {
            var vel = fwd * speed * MathF.Min(1f, t / 60f);
            var jv = t < 60 ? 0f : (t / 120) % 2 == 0 ? 0.6f : -0.6f;
            angle = Math.Clamp(angle + jv * World.TickDt, j.Min, j.Max);
            j.Angle = angle;
            j.Vel = angle <= j.Min || angle >= j.Max ? 0 : jv;
            Pose(w, c, c.Pos + vel * World.TickDt, c.Rot, vel, Vector3.Zero);
            var walk = t > 60 * 7 ? Buttons.Forward : Buttons.None;
            World.Simulate(ref s, new InputCmd { Buttons = walk, SpeedPct = 100, RideBody = s.RideBody });
            w.BlockPlayer(ref s, World.HeightOf(s.Stance), server: true, who: 1);
            if (s.RideBody == 0 && t < 60 * 7)
                frameless++;
            if (t > 30 && t < 60 * 7 && s.RideBody != 0)
            {
                onLift += s.RideOn == c.Parts[deck].Seg ? 1 : 0;
                c.SegPose(c.Parts[deck].Seg, out sq, out st);
                var deckTop = (st + Vector3.Transform(top, sq)).Y - 0.03f;
                worst = MathF.Max(worst, MathF.Abs(c.ToLocal(s.Position).Y - deckTop));
            }
        }
        Console.WriteLine($"lift at {speed:0} m/s: on the lift {onLift} ticks (of {60 * 7 - 31}), feet off its top by {worst * 100:0.0} cm at worst, frameless {frameless} ticks, ends {(s.RideBody == 0 ? "OFF" : $"on (carried by segment {s.RideOn})")} at {c.ToLocal(s.Position)}");
        return worst > 0.05f || frameless > 0 ? 1 : 0;
    }

    private static int Fit(ConstructWorld w, Construct c, int on, string socket, ConstructPartDef def, string by)
    {
        if (on < 0)
            return -1;
        var ts = Array.FindIndex(c.DefOf(on).Sockets, x => x.Name == socket);
        var ds = Array.FindIndex(def.Sockets, x => x.Name == by);
        for (var rot = 0; rot < 24; rot++)
            if (ConstructBuild.Place(c, on, ts, def, ds, rot, out var g) is null)
            {
                var i = ConstructBuild.Attach(w, c, def, g);
                c.Rebuild();
                return i;
            }
        return -1;
    }

    private static bool HeldOnly, LooseOnly;
    private static float[] LooseSpeeds = [0, 60, 120, 200];
    private static int LooseMany;
    private static float Offset;
    private static bool Trace, Feet;

    /// <summary>What carries the loose bodies of a posed ship (one out of the bubble) once it is posed: the game's own pass for them (GameSpace.cs).</summary>
    private static void CarryPosed(ConstructWorld w) => ConstructFrames.After(w, posed: true);

    /// <summary>
    /// "--loose" (local-frame-physics.md phase 0): loose bodies aboard a moving ship, as the server steps them. A Frame Block is
    /// set down resting on a deck spot and another is thrown across the ship from a second spot (3 m/s in the ship's frame);
    /// the ship cruises straight (3 s), turns at <paramref name="turn"/> (4 s), brakes at 8 m/s2 (2 s) and runs on (2 s),
    /// stepped (a driven ship in the bubble) or posed (out of the bubble, posed after the step). Printed per phase: the
    /// resting block's drift in the ship's frame, its largest drawn jump in the ship's frame (the host's blend of the two
    /// poses at a quarter, half and three quarters of a tick), its ticks asleep, the thrown block's state, and the step's CPU.
    /// </summary>
    private static int Loose(ConstructWorld w, Construct c, Vector3 spotA, Vector3 spotB, float speed, float turn, bool posed)
    {
        var home = c.Pos;
        var homeRot = c.Rot;
        var block = ConstructParts.Need("Frame Block");
        var fwd0 = Vector3.Transform(-Vector3.UnitZ, c.Rot);
        Pose(w, c, c.Pos, c.Rot, fwd0 * speed, Vector3.Zero);
        if (posed)
            c.SpaceShip = 60000;
        var rest = ConstructBuild.PlaceNew(w, block, c.ToWorld(spotA + new Vector3(0, 0.3f, 0)), 0);
        var thrown = ConstructBuild.PlaceNew(w, block, c.ToWorld(spotB + new Vector3(0, 1.0f, 0)), 0);
        if (rest == null || thrown == null)
        {
            Console.WriteLine("  loose: blocks not placed");
            return 0;
        }
        foreach (var b in new[] { rest, thrown })
        {
            b.Rebuild();
            b.Vel = c.PointVel(b.WorldCom);
            b.AngVel = c.AngVel;
            b.KeepSpeed();
            b.Fresh = false;
            if (ConstructFrames.Find(w, b, posed) is { } f)
                ConstructFrames.Join(b, f); // (as the game joins one made aboard: ConstructRide.IntoMotion, Game.SpaceLaunchAfter)
            else
                Console.WriteLine("  loose: a block found no frame");
        }
        thrown.Vel += Vector3.Transform(new Vector3(2f, 1f, -2f), c.Rot);
        // "--loose-many N": N more blocks set down in a heap round the two spots (the step's cost with many bodies aboard).
        var extra = new List<Construct>();
        for (var k = 0; k < LooseMany; k++)
        {
            var spot = k % 2 == 0 ? spotA : spotB;
            var at = spot + new Vector3((k / 2 % 3 - 1) * 0.6f, 0.5f + k / 6 * 0.45f, (k / 6 % 3 - 1) * 0.6f);
            if (ConstructBuild.PlaceNew(w, block, c.ToWorld(at), 0) is not { } b)
                continue;
            b.Rebuild();
            b.Vel = c.PointVel(b.WorldCom);
            b.AngVel = c.AngVel;
            b.Fresh = false;
            if (ConstructFrames.Find(w, b, posed) is { } f)
                ConstructFrames.Join(b, f);
            extra.Add(b);
        }
        var loose = new[] { rest, thrown };
        var lastL = new Vector3[3];
        Vector3 L(Construct b) => c.ToLocal(b.WorldCom);
        Vector3 Drawn(Construct b, float a)
        {
            var sp = Vector3.Lerp(c.PrevPos, c.Pos, a);
            var sq = Quaternion.Slerp(c.PrevRot, c.Rot, a);
            var bp = Vector3.Lerp(b.PrevPos, b.Pos, a);
            var bq = Quaternion.Slerp(b.PrevRot, b.Rot, a);
            return Vector3.Transform(bp + Vector3.Transform(b.Com, bq) - sp, Quaternion.Conjugate(sq));
        }
        var phases = new (string Name, int From, int To)[] { ("cruise", 0, 180), ("turn", 180, 420), ("brake", 420, 540), ("after", 540, 660) };
        var start = new Vector3[phases.Length];
        var startT = new Vector3[phases.Length];
        var jump = new float[phases.Length];
        var asleep = new int[phases.Length];
        double msSum = 0, msMax = 0;
        var v = speed;
        var prevDrawn = Vector3.Zero;
        var lost = "";
        var localMost = 0;
        var awakeSum = 0L;
        (ConstructFrames.MarkMs, ConstructFrames.StepMs) = (0, 0);
        Array.Clear(ConstructPhysics.PartMs);
        for (var t = 0; t < 660; t++)
        {
            var ph = t < 180 ? 0 : t < 420 ? 1 : t < 540 ? 2 : 3;
            if (t == (ph == 0 ? 60 : phases[ph].From))
            {
                start[ph] = L(rest); // (the cruise from a second in: the block is set down 0.3 m over the deck)
                startT[ph] = L(thrown);
            }
            if (ph == 2)
                v = MathF.Max(0, v - 8f * World.TickDt);
            var ang = ph == 1 ? new Vector3(0, turn, 0) : Vector3.Zero;
            var vel = Vector3.Transform(-Vector3.UnitZ, c.Rot) * v;
            if (!posed)
                Drive(w, c, vel, ang);
            var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            w.Step(World.Query, World.TickDt);
            if (posed)
            {
                c.SpaceAccel = (vel - c.Vel) * World.TickRate; // (as its drive would: Game.SpaceLaunchBefore)
                Pose(w, c, c.Pos + vel * World.TickDt, Quaternion.CreateFromAxisAngle(Vector3.UnitY, ang.Y * World.TickDt) * c.Rot, vel, ang);
                c.SpaceShip = 60000;
                CarryPosed(w);
            }
            var ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (t > 5)
            {
                msSum += ms;
                msMax = Math.Max(msMax, ms);
            }
            asleep[ph] += rest.Asleep ? 1 : 0;
            localMost = Math.Max(localMost, ConstructFrames.LastLocalRiders);
            foreach (var b in extra)
                awakeSum += b.Asleep ? 0 : 1;
            if (Trace && t % 15 == 0 && extra.Count > 0)
            {
                var top = extra.OrderByDescending(b => b.FrameVel.LengthSquared()).First();
                Console.WriteLine(FormattableString.Invariant($"    t{t} extras awake {extra.Count(b => !b.Asleep)}, framed {extra.Count(b => b.Frame == c.Id)}, fastest {top.FrameVel.Length():0.000} m/s spin {top.FrameSpin.Length():0.000} at {L(top).X:0.00},{L(top).Y:0.00},{L(top).Z:0.00} sleepTicks {top.SleepTicks}"));
            }
            if (Trace && t % 15 == 0)
                Console.WriteLine(FormattableString.Invariant($"    t{t} rest asleep {rest.Asleep} sleepTicks {rest.SleepTicks} fv {rest.FrameVel.Length():0.0000} spin {rest.FrameSpin.Length():0.0000} felt {rest.FrameFelt:0.00} free {rest.FrameFree.Length():0.00} turn {rest.FrameTurnPull.Length():0.00} local {ConstructFrames.LastLocalRiders} at {L(rest).X:0.000},{L(rest).Y:0.000},{L(rest).Z:0.000} retook {ConstructFrames.RetookPose}/{ConstructFrames.RetookVel}/{ConstructFrames.RetookCarry}"));
            if (w.Get(rest.Id) != rest || w.Get(thrown.Id) != thrown)
            {
                lost = " (a block went)";
                break;
            }
            // The drawn jumps: three blends a tick, each against the last, for the resting block only, after it settled.
            for (var k = 1; k <= 4; k++)
            {
                var d = Drawn(rest, k / 4f);
                if (t > phases[ph].From + (ph == 2 ? 10 : 60))
                    jump[ph] = MathF.Max(jump[ph], Vector3.Distance(d, prevDrawn));
                prevDrawn = d;
            }
        }
        var iq = Quaternion.Conjugate(c.Rot);
        var upL = Vector3.Transform(GravityFrames.UpAt(rest.WorldCom), iq);
        var inA = ConstructRide.InFrame(c, L(rest), upL);
        var inB = ConstructRide.InFrame(c, L(thrown), upL);
        var line = new System.Text.StringBuilder();
        line.Append(FormattableString.Invariant($"  loose ({(posed ? "posed" : "stepped")}) at {speed:0} m/s:"));
        for (var k = 0; k < phases.Length; k++)
        {
            var end = k + 1 < phases.Length ? start[k + 1] : L(rest);
            line.Append(FormattableString.Invariant($" {phases[k].Name} drift {Vector3.Distance(end, start[k]):0.000} m, jump {jump[k] * 1000:0} mm, asleep {asleep[k]}/{phases[k].To - phases[k].From};"));
        }
        var relT = (thrown.Vel - c.PointVel(thrown.WorldCom)).Length();
        line.Append(FormattableString.Invariant($" thrown: in frame {inB}, {relT:0.00} m/s against the deck at the end, moved {Vector3.Distance(L(thrown), startT[0]):0.0} m from a second in;"));
        if (extra.Count > 0)
            line.Append(FormattableString.Invariant($" {extra.Count} more: {extra.Count(b => b.Asleep)} asleep at the end, {extra.Count(b => b.Frame == c.Id)} in its frame;"));
        foreach (var b in extra)
            w.Remove(b);
        if (posed)
            line.Append(FormattableString.Invariant($" local solve: {localMost} riders most, mark {ConstructFrames.MarkMs / 660:0.000} ms, step {ConstructFrames.StepMs / 660:0.000} ms a tick; {awakeSum / 660.0:0.0} of the more awake a tick; physics parts {string.Join("/", ConstructPhysics.PartMs.Select(x => (x / 660).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)))};"));
        line.Append(FormattableString.Invariant($" rest block in frame {inA} (in the ship's {(rest.Frame == c.Id ? "frame" : "WORLD")}); step {msSum / 654:0.00} ms mean, {msMax:0.00} most{lost}"));
        Console.WriteLine(line.ToString());
        w.Remove(rest);
        w.Remove(thrown);
        c.SpaceShip = 0;
        c.Pos = c.PrevPos = home;
        c.Rot = c.PrevRot = homeRot;
        c.Vel = c.AngVel = Vector3.Zero;
        var cruiseDrift = Vector3.Distance(start[1], start[0]);
        return !inA || cruiseDrift > 0.05f || jump[0] > 0.05f ? 1 : 0;
    }

    /// <summary>
    /// "--held": a player standing at <paramref name="local"/> (the ship's frame) holds a Frame Block in the physics gun 2 m
    /// out along a look fixed in the ship's frame while the ship moves and turns, as the server runs it (the beam's aim and
    /// the frame's motion, then the physics step; posed: a ship out of the bubble, not stepped, posed after the step). The
    /// held point should stay on the beam's point in the ship's frame, and its turn on the ship's: printed are how far it
    /// sits off, how far it jumps tick to tick in the ship's frame, and how far it turns against the ship.
    /// </summary>
    private static int Held(ConstructWorld w, Construct c, Vector3 local, float speed, float turn, bool posed)
    {
        var home = c.Pos;
        var homeRot = c.Rot;
        var eyeL = local + new Vector3(0, 1.6f, 0);
        var lookL = Vector3.Normalize(new Vector3(0, -0.25f, -1f));
        const float dist = 2f;
        var block = ConstructParts.Need("Frame Block");
        if (ConstructBuild.PlaceNew(w, block, c.ToWorld(eyeL + lookL * dist) - new Vector3(0, 0.25f, 0), 0) is not { } held)
            return 0;
        held.Rebuild();
        held.Vel = c.PointVel(held.WorldCom);
        held.AngVel = c.AngVel;
        var hands = new ConstructEdits();
        ref var h = ref hands.Hand(0);
        h.Tool = ConstructTool.PhysicsGun;
        h.RideBody = c.Id;
        h.RideSeg = 0;
        h.RideTurn = c.Rot;
        var grab = hands.Grab(w, 0, c.ToWorld(eyeL), 0, held.Id, held.Com);
        if (grab != null)
        {
            Console.WriteLine($"  held ({(posed ? "posed" : "stepped")}): not grabbed: {grab}");
            w.Remove(held);
            return 0;
        }
        hands.Hand(0).GrabDist = dist;
        if (posed)
            c.SpaceShip = 60000; // (as a ship out of the bubble: not stepped, its velocity given to the solver)
        float offMax = 0, offSum = 0, jumpMax = 0, turnMax = 0;
        var n = 0;
        var lastRel = Vector3.Zero;
        var rot0 = Quaternion.Identity;
        for (var t = 0; t < 60 * 8; t++)
        {
            var k = MathF.Min(1f, t / 120f);
            var vel = Vector3.Transform(-Vector3.UnitZ, c.Rot) * speed * k;
            var ang = new Vector3(0, turn * k, 0);
            if (!posed)
                Drive(w, c, vel, ang); // (its speed and turn set; the step moves it, as a driven ship)
            ref var hh = ref hands.Hand(0);
            hh.RideTurn = c.Rot;
            var eye = c.ToWorld(eyeL);
            var look = Vector3.Transform(lookL, c.Rot);
            hands.GrabTick(w, 0, eye, look, 0, ConstructRide.SurfaceVel(c, 0, eye + look * dist), ConstructRide.SurfaceSpin(c, 0));
            w.Step(World.Query, World.TickDt);
            if (posed)
            {
                c.SpaceAccel = (vel - c.Vel) * World.TickRate; // (as its drive would: Game.SpaceLaunchBefore)
                Pose(w, c, c.Pos + vel * World.TickDt, Quaternion.CreateFromAxisAngle(Vector3.UnitY, ang.Y * World.TickDt) * c.Rot, vel, ang);
                c.Anchored = false;
                CarryPosed(w);
            }
            if (held.GrabbedBy != 0)
            {
                Console.WriteLine($"  held ({(posed ? "posed" : "stepped")}): let go at t{t}");
                break;
            }
            var rel = c.ToLocal(held.ToWorld(held.GrabLocal)); // (where the held point is in the ship's frame now; the eye is posed with the ship next tick)
            var relRot = Quaternion.Normalize(Quaternion.Conjugate(c.Rot) * held.Rot);
            if (t == 150)
                rot0 = relRot;
            if (t > 150)
            {
                var off = Vector3.Distance(rel, eyeL + lookL * dist);
                offMax = MathF.Max(offMax, off);
                offSum += off;
                n++;
                jumpMax = MathF.Max(jumpMax, Vector3.Distance(rel, lastRel));
                turnMax = MathF.Max(turnMax, 2f * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(relRot, rot0)), 0f, 1f)) * 180f / MathF.PI);
            }
            lastRel = rel;
            if (t == 60 * 8 - 1)
                Console.WriteLine(FormattableString.Invariant($"    last: off {rel - (eyeL + lookL * dist):0.000} in the ship's frame, held speed {held.Vel.Length():0.00} m/s against the ship's there {c.PointVel(held.WorldCom).Length():0.00}"));
        }
        Console.WriteLine(FormattableString.Invariant($"  held ({(posed ? "posed" : "stepped")}) from {local:0.0} at {speed:0} m/s, turning {turn * 180f / MathF.PI:0} deg/s: off the beam's point {(n > 0 ? offSum / n : 0):0.000} m mean, {offMax:0.000} m most; jumps {jumpMax * 1000:0.0} mm a tick most in the ship's frame; turned {turnMax:0.00} deg against the ship"));
        hands.Release(w, 0);
        w.Remove(held);
        c.SpaceShip = 0;
        c.Pos = c.PrevPos = home;
        c.Rot = c.PrevRot = homeRot;
        return offMax > 0.25f || jumpMax > 0.02f ? 1 : 0;
    }

    /// <summary>
    /// A stepped ship driven as its engines would: its velocity and turn set before the step so that after it (the pull, the air's
    /// damping) they are <paramref name="vel"/> and <paramref name="ang"/>, and its speed past the free body's limit, as a flying
    /// ship's is. (Set flat, the step's damping and limit made the ship itself lurch every tick and stop at 60 m/s.)
    /// </summary>
    private static void Drive(ConstructWorld w, Construct c, Vector3 vel, Vector3 ang)
    {
        Pose(w, c, c.Pos, c.Rot, vel / 0.999f - ConstructGravity.GravityFor(c, c.WorldCom) * World.TickDt, ang / 0.985f);
        c.SpeedKept = c.Vel.Length() + 1f;
    }

    /// <summary>
    /// <c>--cling</c>: a Spider (the frame with <c>"surface": "any"</c>; ConstructRideCling.cs) set down on standing spots of a ship flying
    /// at <paramref name="speed"/>, walking four ways for 3 s each through the real movement step, then the ship burns 2 g (it should
    /// hold) and 5 g (it should tear off a face the burn pulls it from). Each spot reports the faces it walked on (floor, wall, ceiling
    /// by the ship's own up), how often its up changed, its tear-offs and any tick it lost the frame inside the ship's bounds.
    /// </summary>
    private static int Cling(string name, float speed, int maxSpots)
    {
        var frame = (byte)Array.FindIndex(ShellFrames.All, f => f.Clings);
        if (frame == 255 || frame == 0)
        {
            Console.WriteLine("--cling: no frame with \"surface\": \"any\" in Shells.json");
            return 1;
        }
        var bp = ConstructBuild.FindBlueprint(name) ?? DesignBlueprint(name);
        var w = new ConstructWorld();
        var c = bp == null ? null : ConstructBuild.BuildOnGround(w, bp, ConstructWorld.Ground(World.Query, 0, 0), 0, out _);
        if (c == null)
        {
            Console.WriteLine($"{name}: doesn't build");
            return 1;
        }
        c.Rebuild();
        Pose(w, c, c.Pos + new Vector3(Offset, 30f, 0), c.Rot, Vector3.Zero, Vector3.Zero);
        var found = Spots(c, maxSpots);
        Console.WriteLine($"{name} --cling ({ShellFrames.Of(frame).Name}, {speed:0} m/s): {found.Count} spots");
        var faults = 0;
        var home = c.Pos;
        foreach (var (part, local) in found)
        {
            c.Pos = c.PrevPos = home;
            var vel = Vector3.Transform(-Vector3.UnitZ, c.Rot) * speed;
            var cruise = vel;
            Pose(w, c, c.Pos, c.Rot, vel, Vector3.Zero);
            Pose(w, c, c.Pos, c.Rot, vel, Vector3.Zero);
            var s = new MoveState { Frame = frame, Position = c.ToWorld(local) + Vector3.Transform(new Vector3(0, 0.03f, 0), c.Rot) };
            s.Velocity = c.PointVel(s.Position);
            int ups = 0, walls = 0, ceilings = 0, torn = 0, lapses = 0, frameless = 0;
            bool tornAt2 = false, tornAt5 = false;
            var lastUp = Vector3.Zero;
            var stepUp = Vector3.Zero;
            var carry = 0f;
            var homeUp = ConstructRide.UpFor(c, Vector3.UnitY);
            var faces = new HashSet<string>();
            var burn = Vector3.Zero;
            var traced = 0;
            var feet = new FeetTally();
            for (var t = 0; t < 60 * 17; t++)
            {
                if (t is 780 or 900)
                    burn = s.RideUpW != Vector3.Zero ? -Vector3.Normalize(s.RideUpW) : -Vector3.UnitY; // (the burn pulls it straight off the face it is on)
                var phase = t / 180; // (four walks of 3 s, then the burns)
                var b = phase < 4 ? Buttons.Forward : Buttons.None;
                if (stepUp != Vector3.Zero && s.RideUp != Vector3.Zero && s.RideUp != stepUp)
                    carry = World.WrapAngle(ConstructRide.CarryYaw(stepUp, s.RideUp, phase * MathF.PI * 0.5f + carry) - phase * MathF.PI * 0.5f); // (the look turns with it over an edge, as the client's does: GameSandboxRide)
                if (t % 180 == 0)
                    carry = 0f; // (a new walk starts from the face it is on)
                stepUp = s.RideUp;
                var yaw = World.WrapAngle(phase * MathF.PI * 0.5f + carry);
                var g = t < 720 ? 0f : t < 780 ? 0f : t < 840 ? 2f : t < 900 ? 0f : t < 960 ? 5f : 0f; // (g felt: settle, 2 g for 1 s, rest, 5 g for 1 s)
                vel += burn * (g * ShipGravity.G / ShipGravity.FeltPerMover * World.TickDt);
                Pose(w, c, c.Pos + cruise * World.TickDt, c.Rot, vel, Vector3.Zero); // (the burn is felt through the velocity's change; the ship's path stays its cruise, or the yard's ground would stop it)
                var cmd = new InputCmd { Buttons = b, Yaw = yaw, SpeedPct = 100, RideBody = s.RideBody, RideYaw = yaw };
                World.Simulate(ref s, cmd);
                using (World.Body(s))
                    w.BlockPlayer(ref s, World.HeightOf(s.Stance), server: true, who: 1);
                if (Trace && (t < 62 && t % 4 == 0 || s.RideBody == 0 && frameless < 3))
                    Console.WriteLine($"     t{t}: pos {s.Position} body {s.RideBody} local {s.RideLocal} up {s.RideUp} vel {s.Velocity} ship {c.Pos} felt {s.RideFelt} on {s.RideFeltOn} yaw carry {carry}");
                if (t < 60)
                    continue; // (set down and joined)
                if (Feet && t < 720)
                    FeetTick(w, c, s, yaw, t, ref feet);
                if (s.RideBody == 0)
                {
                    frameless++;
                    if (ConstructRide.InFrame(c, c.ToLocal(s.Position), Vector3.Transform(Vector3.UnitY, Quaternion.Conjugate(c.Rot)), 0f, 0f))
                        lapses++;
                    continue;
                }
                if ((s.Cling & ConstructRide.ClingTorn) != 0)
                {
                    torn++;
                    if (t >= 780 && t < 900)
                        tornAt2 = true;
                    if (t >= 900)
                        tornAt5 = true;
                }
                var up = Vector3.Normalize(s.RideUp);
                if (Vector3.Dot(up, lastUp) < 0.999f)
                {
                    if (Trace && traced++ < 40)
                        Console.WriteLine($"     t{t}: up {up.X:0.00},{up.Y:0.00},{up.Z:0.00} grounded {s.Grounded} local {s.RideLocal.X:0.00},{s.RideLocal.Y:0.00},{s.RideLocal.Z:0.00} cling {s.Cling}");
                    ups++;
                    lastUp = up;
                    var d = Vector3.Dot(up, homeUp);
                    var kind = d > 0.7f ? "floor" : d < -0.7f ? "ceiling" : "wall";
                    faces.Add(kind);
                    if (kind == "wall")
                        walls++;
                    else if (kind == "ceiling")
                        ceilings++;
                }
            }
            var pull = s.RideFeltOn ? s.RideFelt.Length() / ShipGravity.G : 0f;
            Console.WriteLine($"  from {c.DefOf(part).Name}#{part}: faces {string.Join("/", faces)}, up changes {ups} (walls {walls}, ceilings {ceilings}), torn {torn} ticks (2 g {(tornAt2 ? "TORN" : "held")}, 5 g {(tornAt5 ? "torn" : "held")}), frameless {frameless} ({lapses} inside its bounds), ends {(s.RideBody == 0 ? "OFF" : "on")}, felt {pull:0.0} g");
            if (Feet)
                Console.WriteLine($"     feet: {feet.Samples} foot-ticks, {100f * feet.Held / Math.Max(1, feet.Samples):0}% planted, {100f * (feet.Samples - feet.Held - feet.Hung) / Math.Max(1, feet.Samples):0}% stepping, {100f * feet.Hung / Math.Max(1, feet.Samples):0}% hanging; planted feet off their face: mean {1000f * feet.Gap / Math.Max(1, feet.Held):0.0} mm, worst {1000f * feet.Worst:0.0} mm, {feet.Floating} over 15 mm; pads off their face's up: worst {feet.Tilt:0} deg");
            if (lapses > 0 || tornAt2)
                faults++;
        }
        return faults;
    }

    /// <summary>A Ship Designer design by name (a saved one, or a designer template such as "New Horizon") as a blueprint, or null.</summary>
    private static ConstructBuild.Blueprint? DesignBlueprint(string name)
    {
        var json = ShipDesignStore.List().FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Json;
        if (json == null && ShipDesigner.DesignTemplates.Starts.FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } start)
            json = ShipDesigner.DesignTemplates.Start(start).ToJson();
        return json != null && DesignParts.Canon(json) is { } text && DesignParts.Register(text) is { } hash ? DesignParts.BlueprintOf(hash, name) : null;
    }

    /// <summary>The <c>--feet</c> tally of a walk: how its drawn feet stood on the faces under them.</summary>
    private struct FeetTally
    {
        public int Samples, Held, Hung, Floating;
        public float Gap, Worst, Tilt;
    }

    /// <summary>
    /// <c>--cling --feet</c>, each tick: the Spider's drawn gait (SpiderRender.FeetNow) stepped from its state as the frame render would
    /// set it, and each planted foot measured against the face under it (a ray back along its pad's up from 5 cm out).
    /// </summary>
    private static void FeetTick(ConstructWorld w, Construct c, in MoveState s, float yaw, int t, ref FeetTally tally)
    {
        _feetWho ??= new Player { Id = 250 };
        var p = _feetWho;
        SpiderRender.Bodies = w;
        p.RenderRide = s.RideBody != 0 && s.RideUp != Vector3.Zero;
        p.RenderGrounded = s.Grounded;
        p.RenderVelocity = s.Velocity;
        p.RenderPosition = s.Position;
        if (p.RenderRide)
        {
            c.WorldFrame(s.RideSeg, out var q, out var at);
            p.RenderRideId = s.RideBody;
            p.RenderRideSegment = s.RideSeg;
            p.RenderRideSegRot = q;
            p.RenderRideLocal = s.RideLocal;
            p.RenderRideRot = ConstructRide.RiderRot(q, Vector3.Normalize(s.RideUp));
            p.RenderRideYaw = yaw;
            p.RenderPosition = at + Vector3.Transform(s.RideLocal, q);
        }
        Span<Vector3> feet = stackalloc Vector3[6], ups = stackalloc Vector3[6];
        Span<byte> state = stackalloc byte[6];
        SpiderRender.FeetNow(p, t * World.TickDt, ShellFrames.Of(s.Frame).Scale / SpiderLook.Scale, feet, ups, state);
        if (Trace && t % 20 == 0)
            Console.WriteLine($"     feet t{t}: states {state[0]}{state[1]}{state[2]}{state[3]}{state[4]}{state[5]} up {s.RideUp.X:0.00},{s.RideUp.Y:0.00},{s.RideUp.Z:0.00} local {s.RideLocal.X:0.00},{s.RideLocal.Y:0.00},{s.RideLocal.Z:0.00} grounded {s.Grounded}");
        for (var leg = 0; leg < 6; leg++)
        {
            tally.Samples++;
            if (state[leg] != 0)
            {
                if (state[leg] == 2)
                    tally.Hung++;
                continue;
            }
            tally.Held++;
            var gap = 0.05f;
            if (w.Raycast(feet[leg] + ups[leg] * 0.05f, -ups[leg], 0.1f, out var hit, only: c))
            {
                gap = MathF.Abs(hit.Distance - 0.05f);
                tally.Tilt = MathF.Max(tally.Tilt, MathF.Acos(Math.Clamp(Vector3.Dot(hit.Normal, ups[leg]), -1f, 1f)) * 180f / MathF.PI);
            }
            tally.Gap += gap;
            tally.Worst = MathF.Max(tally.Worst, gap);
            if (gap > 0.015f)
                tally.Floating++;
        }
    }

    private static Player? _feetWho;

    /// <summary>
    /// <c>--cling-step [--plate PART]</c>: a Spider walks off each end of a loose plate lying on the ground (a landed ship's ramp end, not
    /// anchored) onto the terrain. It should step off and walk on the ground, not roll onto the plate's end face or stop at its edge.
    /// </summary>
    private static int ClingStep(string plate)
    {
        var frame = (byte)Array.FindIndex(ShellFrames.All, f => f.Clings);
        var bp = ConstructBuild.ParseBlueprint($"{{\"format\": \"call-of-slop-construct-blueprint/1\", \"name\": \"Cling step\", \"steps\": [{{\"part\": \"{plate}\"}}]}}", "cling-step");
        var faults = 0;
        for (var dir = 0; dir < 4; dir++)
        {
            var w = new ConstructWorld();
            var c = ConstructBuild.BuildOnGround(w, bp, ConstructWorld.Ground(World.Query, 0, 0), 0, out var why);
            if (c == null)
            {
                Console.WriteLine($"{plate}: doesn't build ({why})");
                return 1;
            }
            c.Anchored = false;
            c.Rebuild();
            Pose(w, c, c.Pos, c.Rot, Vector3.Zero, Vector3.Zero);
            var mid = (c.LocalMin + c.LocalMax) * 0.5f; // (the top of the plate's middle)
            var s = new MoveState { Frame = frame, Position = c.ToWorld(new Vector3(mid.X, c.LocalMax.Y, mid.Z)) + new Vector3(0, 0.03f, 0) };
            if (dir == 0)
                Console.WriteLine($"{plate}: {c.LocalMax - c.LocalMin} m, top {s.Position.Y - ConstructWorld.Ground(World.Query, s.Position.X, s.Position.Z).Y:0.00} m over the terrain");
            var yaw = dir * MathF.PI * 0.5f;
            int onTicks = 0, offTicks = 0, rolls = 0;
            var lastUp = Vector3.Zero;
            for (var t = 0; t < 60 * 8; t++)
            {
                Pose(w, c, c.Pos, c.Rot, Vector3.Zero, Vector3.Zero);
                var b = t < 60 ? Buttons.None : Buttons.Forward;
                var ryaw = s.RideBody != 0 ? yaw : 0f;
                var cmd = new InputCmd { Buttons = b, Yaw = yaw, SpeedPct = 100, RideBody = s.RideBody, RideYaw = ryaw };
                World.Simulate(ref s, cmd);
                using (World.Body(s))
                    w.BlockPlayer(ref s, World.HeightOf(s.Stance), server: true, who: 1);
                if (s.RideBody != 0)
                {
                    onTicks++;
                    if (lastUp != Vector3.Zero && Vector3.Dot(Vector3.Normalize(s.RideUp), lastUp) < 0.9f)
                        rolls++;
                    lastUp = Vector3.Normalize(s.RideUp);
                }
                else
                    offTicks++;
                if (Trace && t % 20 == 0)
                    Console.WriteLine($"     t{t}: pos {s.Position} body {s.RideBody} up {s.RideUp} grounded {s.Grounded}");
            }
            var ground = World.Query.Raycast(s.Position + new Vector3(0, 1f, 0), -Vector3.UnitY, 5f, QueryFilter.All) - 1f;
            var ok = s.RideBody == 0 && s.Grounded && MathF.Abs(ground) < 0.15f && rolls == 0;
            Console.WriteLine($"  walk {dir * 90} deg: ends {(s.RideBody == 0 ? "on the ground" : "on the plate")} at {s.Position.X:0.0},{s.Position.Y:0.00},{s.Position.Z:0.0} (feet {ground:0.00} m over the terrain, grounded {s.Grounded}), up rolls {rolls}, ticks on {onTicks} off {offTicks}: {(ok ? "ok" : "FAULT")}");
            if (!ok)
                faults++;
        }
        Console.WriteLine($"ride check --cling-step: {faults} fault(s)");
        return faults > 0 ? 1 : 0;
    }

    /// <summary>A construct moved as the physics would: its pose, velocity and turn, its acceleration noted.</summary>
    private static void Pose(ConstructWorld w, Construct c, Vector3 pos, Quaternion rot, Vector3 vel, Vector3 ang)
    {
        c.PrevPos = c.Pos;
        c.PrevRot = c.Rot;
        c.Pos = pos;
        c.Rot = Quaternion.Normalize(rot);
        c.Vel = vel;
        c.AngVel = ang;
        c.Asleep = false;
        c.Anchored = false;
        ConstructRide.BeforePhysics(w);
    }

    /// <summary>Tops of the body's own wide parts with room above them for a standing player, spread over the ship.</summary>
    private static List<(int, Vector3)> Spots(Construct c, int max, bool joints = false)
    {
        var all = new List<(int, Vector3)>();
        for (var i = 0; i < c.PartCount; i++)
        {
            ref var p = ref c.Parts[i];
            if (p.Broken || joints != (c.MoveSeg(p.Seg) != 0))
                continue;
            for (var b = 0; b < c.SolidCount(i); b++)
            {
                c.SolidBox(i, b, out var centre, out var half);
                c.SegPose(p.Seg, out var q, out var tr);
                var upL = Vector3.Transform(Vector3.UnitY, Quaternion.Conjugate(q));
                if (upL.Y < 0.99f || half.X < 0.35f || half.Z < 0.35f)
                    continue;
                var top = tr + Vector3.Transform(centre + new Vector3(0, half.Y + 0.02f, 0), q);
                var world = c.ToWorld(top);
                if (ConstructRide.BlockedOn(c, i, world, World.PlayerHeight))
                    continue;
                // (under a roof: somewhere inside the ship)
                if (top.Y > c.LocalMax.Y - 2.2f)
                    continue;
                all.Add((i, top));
            }
        }
        var picked = new List<(int, Vector3)>();
        for (var k = 0; k < max && all.Count > 0; k++)
            picked.Add(all[(int)((long)k * all.Count / max)]);
        return picked;
    }
}
