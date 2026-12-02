using System.Numerics;

namespace CallOfSlop;

/// <summary>Axis-aligned box used for walls, floor, cover and hitboxes.</summary>
public readonly record struct Box(Vector3 Center, Vector3 Half)
{
    /// <summary>This box grown by <paramref name="r"/> on every side (a fat bullet's hit radius); itself for r <= 0.</summary>
    public Box Grown(float r) => r <= 0f ? this : new(Center, Half + new Vector3(r));

    public Vector3 Min => Center - Half;
    public Vector3 Max => Center + Half;

    /// <summary>Slab-method ray test. Returns distance along the (normalised) ray, or null.</summary>
    public float? Raycast(Vector3 origin, Vector3 dir, float maxDist)
    {
        float tMin = 0f, tMax = maxDist;
        for (var axis = 0; axis < 3; axis++)
        {
            float o = origin[axis], d = dir[axis], lo = Min[axis], hi = Max[axis];
            if (MathF.Abs(d) < 1e-6f)
            {
                if (o < lo || o > hi)
                    return null;
                continue;
            }
            var inv = 1f / d;
            var t1 = (lo - o) * inv;
            var t2 = (hi - o) * inv;
            if (t1 > t2)
                (t1, t2) = (t2, t1);
            tMin = MathF.Max(tMin, t1);
            tMax = MathF.Min(tMax, t2);
            if (tMin > tMax)
                return null;
        }
        return tMin;
    }
}

/// <summary>Buttons held during one simulation tick.</summary>
[Flags]
public enum Buttons : byte
{
    None = 0,
    Forward = 1,
    Back = 2,
    Left = 4,
    Right = 8,
    Jump = 16,
    Sprint = 32,
    Crouch = 64,
    Prone = 128,
}

public enum Stance : byte
{
    Stand,
    Crouch,
    Prone,
}

/// <summary>One tick of player input. The client sends these; the server replays them.</summary>
public struct InputCmd
{
    public uint Seq;
    public Buttons Buttons;
    public float Yaw;
    public float Pitch;
    public byte Weapon; // weapon id currently held
    public byte SpeedPct; // movement speed in % (weapon mobility, aiming); the server clamps it
    public uint Tick; // server tick this command is simulated at, for mover poses (0 = MoverPhysics.Clock; see Movers.cs)
    public bool Noclip; // creative Sandbox: the player wants to fly (GameNoclip.cs: a level on every input, filtered where it is simulated)
    public ushort RideBody; // contraption space: the construct this look is measured on (0: Yaw and Pitch are all there is; ConstructRideMove.cs)
    public float RideYaw, RidePitch; // the look in that construct's frame, about the rider's up
    public float Roll; // a worn MMU's roll about the look (PilotGear.MmuAxes), quantised by World.QuantRoll; 0 otherwise
    public bool MagBoots; // Sandbox: magnet boots on (ShipGravity.Rider: held to the deck under felt gravity; protocol 449)
    public bool MmuCoast; // a worn MMU's dampeners off: with no key held it keeps its speed (false, the default: it brakes to the nearest craft's motion; PilotGear.MmuBrake)
    public ushort NoclipBoard; // creative Sandbox's Board inside key: the construct to be set down inside (0: none; ConstructRideInterior.cs), on the input that leaves noclip
    public Vector3 NoclipBoardAt; // where the look met it, in its rest frame
}

/// <summary>Everything movement depends on. Client prediction and the server run the same code on it.</summary>
public struct MoveState
{
    public Vector3 Position; // feet
    public Vector3 Velocity;
    public bool Grounded;
    public Stance Stance;
    public byte MantleTicks; // > 0 while climbing over a ledge or through a window
    public Vector3 MantleTo; // where the climb ends (feet)
    public PerkId MovePerk; // the movement perk being carried (set by the server on spawn)
    public byte BoostTicks; // > 0 while Head Start / Afterburner speed is active
    public byte KnockTicks; // > 0 while staggered by a blast push: weak steering (Knockback.cs; not in snapshots, the client works it out)

    // Sandbox ride frame (ConstructRide.cs; board item rf01): riding a construct, the feet are kept in the frame of the
    // segment under them, and Velocity is the player's own, relative to that surface (world axes). Snapshots carry these.
    public ushort RideBody; // the construct carrying them (0: none)
    public byte RideSeg; // its segment (0: the body; a joint's: a lift deck, a turntable)
    public byte RideAir; // ticks off its surface while still in its frame (a jump in a truck bed)
    public byte RideClimb; // > 0: ticks left of a climb in the frame (a vault onto a deck, a grab-on) towards RideClimbTo
    public byte RideFree; // > 0: ticks of weak air steering after leaving a moving construct (its momentum carries you)
    public Vector3 RideLocal; // feet in the segment's frame
    public Vector3 RideClimbTo; // a climb's end (the segment's frame)
    // A ladder climb (ConstructRide.ClimbLadder): three legs, on (to the rungs), the climb, off (to the floor at the other end),
    // glided one after another; RideClimbTo is the current leg's end, RideClimbNext and RideClimbLast the later ones'.
    public byte RideLadder; // 0: not on a ladder; else LadderOn, LadderDown when going down, and the low 2 bits the legs still to come
    public ushort RideLadderPart; // the ladder climbed (a part of RideBody)
    public Vector3 RideClimbNext, RideClimbLast;
    public Vector3 RideGripUp; // standing on a grip face: its up in the segment's frame (zero: an ordinary surface)
    public Vector3 RideWorld; // where the frame last put the feet (world; not sent: the start of the next tick's own move)
    // Contraption space (ConstructRideMove.cs): a rider with RideUp set lives in the construct: RideLocal and RideVel are their
    // whole movement, gravity is along -RideUp, and Position and Velocity are only copies for everything that reads the world.
    public Vector3 RideUp; // their up in the construct's rest frame (zero: a bot, or the plain ride above)
    public Vector3 RideVel; // their own velocity in the segment's frame
    public Vector3 RideFelt; // ship gravity (ShipGravity.cs): the pull they feel in the segment's frame, the server's (its owner's snapshot carries it)
    public bool RideFeltOn; // ...in force (false: the deck's 1 g along RideUp, as before)
    public byte Cling; // a clinging frame's (the Spider's) grip state: torn off, the ticks the pull has been past its grip, its legs lost (ConstructRideCling.cs; its owner's snapshot carries it)
    public Vector3 RideUpW; // RideUp in the world, as the frame last put them down (not sent)
    public byte RideOn; // contraption space: the moving segment (a lift deck, a ramp, a turntable) under the feet, which carries them in the body's frame (0: the body itself); RideVel is relative to it while they stand on it

    // What they wear (PilotGear.cs): only ever set in Sandbox, so everything else pays one test.
    public byte Gear; // the backpack's parachute, glider and jetpack (bits; the server's)
    public byte Canopy; // open now, or burning
    public byte GearDelay; // ticks until an ejection seat's parachute opens; with a worn MMU (Gear's Mmu bit), the thrusting ticks into its tank's next unit (PilotGear.MmuPush)
    public ushort JetFuel;
    public bool GearJump; // the jump key last tick

    public byte Frame; // a robot shell's frame (Constructs/Shells.json, ShellFrames.cs; 0: a person's size): the server's, from Msg.Shell on a client; never in a snapshot
    public bool Noclip; // flying with no collision (NoclipMove.cs; creative Sandbox)
    public bool NoclipExit; // just left it: the shared step after the move finds room (Game.NoclipLeft; never sent)
    public bool NoclipHold; // left it inside a construct's hull (or with Board inside): held still in its frame, Noclip still on, while the server finds a floor inside (Game.NoclipHoldTick; a snapshot's ride kind 246)
}

/// <summary>Shared rules: tick rate, player physics, movement and ray casts against the current map.</summary>
public static partial class World
{
    // ---- Simulation clock ---------------------------------------------------
    public const int TickRate = 60; // fixed simulation ticks per second (client and server)
    public const float TickDt = 1f / TickRate;
    public const int SnapshotEvery = 2; // server sends a snapshot every 2 ticks (30 Hz)
    public const int MaxRewindTicks = 24; // lag compensation rewinds at most 400 ms

    // ---- Map -----------------------------------------------------------------
    /// <summary>The map being played. Client and server always load the same one (sent in the Welcome).</summary>
    /// (Taken on first use, not in World's static initializer: reading any World static (GravityScale from a shell gun
    /// built while the blueprints load) ran the initializer, which loaded the maps, whose sandbox maps look up blueprints,
    /// re-entering the blueprints' Lazy and failing every World use after it.)
    public static Map Map
    {
        get => _map ??= Maps.All[0];
        private set => _map = value;
    }

    private static Map? _map;

    public static void SetMap(Map map)
    {
        using var perf = Perf.Measure(PerfArea.Loading); // the perf window (Source/Perf)
        map.RestoreProps(); // a map always starts with its breakable props whole
        if (map.Terrain is { } terrain && terrain.EditsIfMade == null && terrain.HasIslands)
            _ = terrain.Edits; // floating islands are dug ground from the start (TerrainIslands.cs)
        map.Destruction?.StartGraph(); // destructible buildings: their support graph, on a worker thread (MapDestruction.cs)
        Map = map;
        ApplyGravitySetting(); // the host's gravity setting, within this map's floor (GameGravity.cs)
        GravityFrames.Use(map.Gravity); // which way is up (Source/Physics/GravityFrames.cs): straight up except on planet and gravity-zone maps
        _physics = null;
        Ragdolls.Clear(); // bodies belong to the old map (Source/Render/Ragdolls.cs)
        Gibs.Clear(); // and so do the gibs (Source/Props/Gibs.cs)
    }

    /// <summary>A breakable prop's collider box changed (it broke): the physics world switches that box off.</summary>
    public static void SolidChanged(Map map, int index)
    {
        if (ReferenceEquals(map, Map) && _physics is { } p && p.IsFor(map))
            p.UpdateBox(index, map.Solid[index]);
        if (WorldContext.Open.Count > 1)
            WorldContext.SolidOnOthers(map, _physics, index); // (other Games in this process on the same map)
        Ragdoll.WorldGeneration++; // ragdolls gather their colliders again
        LegacyCollision.SolidChanged(map, index);
        DecalEvents.SolidChanged(map, index); // impacts on it fade, map decals on it hide (Source/Decals)
    }

    /// <summary>Boxes of the current map grew back (broken props restored): the physics world reads them again.</summary>
    public static void InvalidateGrid(Map map)
    {
        if (ReferenceEquals(map, Map) && _physics is { } p && p.IsFor(map))
            p.RefreshBoxes();
        if (WorldContext.Open.Count > 1)
            WorldContext.SolidOnOthers(map, _physics, -1);
        Ragdoll.WorldGeneration++;
        LegacyCollision.Invalidate(map);
        DecalEvents.BoxesRestored(map); // map decals on restored boxes show again
    }

    private static PhysicsWorld? _physics;

    /// <summary>
    /// The current map's collision world (built on first use): one BVH over every static collider, the terrain and the
    /// movers. Every collision question goes through it (see <see cref="Query"/>).
    /// </summary>
    public static PhysicsWorld Physics => _navBuildPhysics ?? (_physics is { } p && p.IsFor(Map) ? p : _physics = BuildPhysics());

    private static PhysicsWorld BuildPhysics()
    {
        using var perf = Perf.Measure(PerfArea.Loading); // the perf window (Source/Perf)
        return new PhysicsWorld(Map) { WithTrees = Map.Sandbox != null }; // (a Sandbox world's generated trees: ResourceTrunks.cs)
    }

    /// <summary>
    /// While the nav graph builds a slice (this thread only): the map as at the start of a match
    /// (<see cref="PhysicsWorld.AsBuilt"/>), so props broken and doors opened meanwhile never change the graph. Null otherwise.
    /// </summary>
    [ThreadStatic]
    private static PhysicsWorld? _navBuildPhysics;

    /// <summary>Is a nav graph slice running on this thread against the map as built (<see cref="UseNavBuildPhysics"/>)?</summary>
    public static bool NavBuildAsBuilt => _navBuildPhysics != null;

    /// <summary>Points <see cref="Physics"/> at <paramref name="world"/> on this thread (null: back to the live world). Returns the previous one.</summary>
    public static PhysicsWorld? UseNavBuildPhysics(PhysicsWorld? world)
    {
        var previous = _navBuildPhysics;
        _navBuildPhysics = world;
        return previous;
    }

    /// <summary>The current map's world queries: rays, shape casts, overlaps (<see cref="IWorldQuery"/>).</summary>
    public static IWorldQuery Query => Physics;

    /// <summary>The movement code every player runs (classic or swept, from the server's physics setting).</summary>
    public static IMover Mover { get; set; } = ClassicMover.Instance;

    /// <summary>Which movement the server runs (and clients predict with). Set from Settings on the host, from the Welcome on clients.</summary>
    public static PhysicsMode PhysicsMode
    {
        get => Mover.Mode;
        set => Mover = value == PhysicsMode.Swept ? SweptMover.Instance : ClassicMover.Instance;
    }

    public const float StepHeight = 0.55f; // walk up anything this tall (stairs are 0.4 m)

    /// <summary>
    /// Boxes, oriented boxes and meshes steeper than this can't be walked up (the swept mover's slopes). Terrain has its own,
    /// smoother rules: <see cref="SlopeRules"/> (walkable to 45 degrees over the footprint, slower uphill, grip, capped slides).
    /// </summary>
    public const float MaxSlopeDeg = 42f;

    /// <summary>cos(<see cref="MaxSlopeDeg"/>): ground whose normal points up less than this is too steep.</summary>
    public const float MinWalkNormalY = 0.7431448f;

    // ---- Player ------------------------------------------------------------
    public const float PlayerRadius = 0.4f;
    public const float PlayerHeight = 1.8f; // standing
    public const float EyeHeight = 1.6f;
    public const float HeadStart = 1.4f; // standing: hits above this are headshots

    // ---- Stances -------------------------------------------------------------
    public static float HeightOf(Stance s) => HeightOf(s, BodyScale);

    /// <summary>The height of a stance for a body of <paramref name="scale"/> times a person's size (whatever <see cref="BodyScale"/> is now).</summary>
    public static float HeightOf(Stance s, float scale) => scale * (s switch { Stance.Crouch => 1.2f, Stance.Prone => 0.6f, _ => PlayerHeight });
    public static float EyeOf(Stance s) => EyeOf(s, BodyScale);

    /// <summary>The eye height of a stance for a body of <paramref name="scale"/> times a person's size (whatever <see cref="BodyScale"/> is now).</summary>
    public static float EyeOf(Stance s, float scale) => scale * (s switch { Stance.Crouch => 1.05f, Stance.Prone => 0.45f, _ => EyeHeight });

    /// <summary>
    /// The size of the body being moved, hit or blocked now, as a share of a person's (a robot shell's frame: the Mining Shell is
    /// 1.5, docs/sandbox/design/mining-shell.md). 1 except inside <see cref="Simulate"/> for a body with a <see cref="MoveState.Frame"/>
    /// and inside a <see cref="Body"/> scope, so every check that doesn't ask is a person's, as it always was. The step height and
    /// the mantle reach stay a person's. Read by <see cref="HeightOf"/>, <see cref="EyeOf"/>, <see cref="BodyRadius"/>.
    /// </summary>
    public static float BodyScale = 1f;

    /// <summary>The capsule radius of the body being moved now (<see cref="PlayerRadius"/> times <see cref="BodyScale"/>).</summary>
    public static float BodyRadius => PlayerRadius * BodyScale;

    /// <summary>The standing height of the body being moved now (<see cref="PlayerHeight"/> times <see cref="BodyScale"/>).</summary>
    public static float BodyHeight => PlayerHeight * BodyScale;

    /// <summary>A scope with <see cref="BodyScale"/> set to a shell frame's size; disposing puts the old one back. Nothing allocates.</summary>
    public static BodyScope Body(float scale) => new(scale);

    /// <summary>The same for a move state's frame (0: a person), its step height too (the Spider's 0.15 m: <see cref="BodyStep"/>).</summary>
    public static BodyScope Body(in MoveState s) => s.Frame == 0 ? new(1f) : new(ShellFrames.ScaleOf(s.Frame), ShellFrames.StepOf(s.Frame));

    /// <summary>
    /// The step height of the body being moved now: the highest step it walks up and how far it keeps to the ground going down
    /// (<see cref="SweptMover.StepUp"/>, <see cref="SweptMover.SnapDown"/>). A person's <see cref="StepHeight"/> except inside a
    /// <see cref="Body(in MoveState)"/> scope of a frame that says its own (Shells.json "step").
    /// </summary>
    public static float BodyStep = StepHeight;

    public readonly struct BodyScope : IDisposable
    {
        private readonly float _was, _wasStep;

        public BodyScope(float scale) : this(scale, StepHeight)
        {
        }

        public BodyScope(float scale, float step)
        {
            (_was, _wasStep) = (BodyScale, BodyStep);
            (BodyScale, BodyStep) = (scale, step);
        }

        public void Dispose() => (BodyScale, BodyStep) = (_was, _wasStep);
    }
    public static float SpeedOf(Stance s) => s switch { Stance.Crouch => 0.5f, Stance.Prone => 0.22f, _ => 1f };
    public static float SpreadOf(Stance s) => s switch { Stance.Crouch => 0.75f, Stance.Prone => 0.5f, _ => 1f };
    public static float RecoilOf(Stance s) => s switch { Stance.Crouch => 0.85f, Stance.Prone => 0.6f, _ => 1f };
    public const float WalkSpeed = 6f;
    public const float SprintSpeed = 13.5f; // 2.25x walking (was 9 m/s before protocol 10)
    public const float JumpSpeed = 6f;
    public const float Gravity = 18f;

    /// <summary>
    /// The host's gravity setting as a multiplier (<see cref="Game.GravityPercent"/>: 0.25 to 2, default 1): every field of
    /// the map (straight down, a planet, every zone) and everything that falls (players, grenades, launcher rounds, ragdolls,
    /// gibs, debris) is scaled by it. It multiplies the end of every gravity expression, so at 1 every number is exactly what
    /// it was. Bots' nav graphs are built at 1 (NavGraph.MoverWalk), the same for every setting.
    /// </summary>
    public static float GravityScale = 1f;

    /// <summary>The host's gravity setting in percent (<see cref="Game.GravityPercent"/>); <see cref="GravityScale"/> follows it and the map.</summary>
    public static int GravitySetting = 100;

    /// <summary>
    /// Sets <see cref="GravityScale"/> from the host's setting and the current map: never under the map's own floor
    /// (<see cref="Map.MinGravityPercent"/>: on a small planet too little pull would let a sprint jump fly off it). Every PC
    /// works it out the same way from the setting and the map file.
    /// </summary>
    public static void ApplyGravitySetting()
    {
        var percent = Math.Max(GravitySetting, Map.MinGravityPercent);
        GravityScale = percent == 100 ? 1f : percent / 100f;
    }
    /// <summary>
    /// Full health for players and bots (was 100; raised to 120 so fights last a little longer). It rides in the
    /// snapshot as one byte, so keep it at 255 or less. Zombies have their own health (ZombiesRules).
    /// </summary>
    public const int MaxHealth = 120;

    /// <summary>
    /// One-shot blasts tuned against the old 100 health (explosive props and mines, kill-streak strikes, the Hunter
    /// Drone and gunship rounds) do this much more to players, so their kill radius stays the same at
    /// <see cref="MaxHealth"/>. Machines, props, doors and zombies still take the tuned damage. (Frag and Impact grenades
    /// have their own player and object damage in Throwables.)
    /// </summary>
    public const float BlastPlayerScale = MaxHealth / 100f;

    /// <summary>
    /// <paramref name="percent"/>% of <see cref="MaxHealth"/>, rounded. Health thresholds (bots retreating, the HUD's
    /// low-health colour) are written as percentages so they follow <see cref="MaxHealth"/>.
    /// </summary>
    public static int HealthAt(int percent) => (percent * MaxHealth + 50) / 100;

    public const float RespawnDelay = 3f;

    // ---- Shooting (per-weapon stats live in Weapons.cs) -------------------------
    public const float Range = 200f;
    public const float AdsSpeedMult = 0.7f;

    public static Vector3 Forward(float yaw, float pitch) =>
        new(MathF.Cos(pitch) * MathF.Sin(yaw), MathF.Sin(pitch), -MathF.Cos(pitch) * MathF.Cos(yaw));

    public static Vector3 FlatForward(float yaw) => new(MathF.Sin(yaw), 0, -MathF.Cos(yaw));

    public static Vector3 FlatRight(float yaw) => new(MathF.Cos(yaw), 0, MathF.Sin(yaw));

    /// <summary>
    /// Advances one player by exactly one tick of input, with the current <see cref="Mover"/>. This must stay
    /// deterministic: the client predicts with it and replays it during reconciliation, and the server runs it authoritatively.
    /// </summary>
    public static void Simulate(ref MoveState s, in InputCmd cmd)
    {
        using var _ = Body(s); // (a robot shell's frame: its size, for this body's move alone)
        if (s.Noclip || cmd.Noclip || cmd.NoclipBoard != 0)
            NoclipMove.Step(ref s, cmd); // creative Sandbox's flight (NoclipMove.cs)
        else if (PilotGear.MmuFree(s))
            SimulateMmu(ref s, cmd);
        else if (s.RideUp != Vector3.Zero && ConstructRide.Step(ref s, cmd))
            return; // contraption space: this tick happened in the construct's frame (ConstructRideMove.cs)
        else
        {
            if ((s.Gear | s.Canopy | s.GearDelay) != 0)
                PilotGear.Step(ref s, cmd); // a pilot's parachute, glider or jetpack
            (GravityFrames.Curved ? SweptMover.Instance : Mover).Simulate(ref s, cmd); // a planet always uses the capsule mover (any "up")
        }
    }

    /// <summary>
    /// A worn MMU in vacuum is a vehicle (Karl, 2026-11-18; docs/sandbox/EVA.md): the walking movers get none of the move
    /// keys (no walking, crouching or jumping; the feet stay on the pack's pedestals), and the pack's own step reads them.
    /// Inside a ship they float in its frame (no deck gravity, the push turned into it: ConstructRide.MmuFloat), so its speed
    /// never reaches them, and out through a hatch they leave the frame as from any jump; carried the old way, they get off.
    /// In air (a planet) the pack is only a weak thruster on someone who walks: 2.5 m/s2 can't lift anyone off a world.
    /// </summary>
    private static void SimulateMmu(ref MoveState s, in InputCmd cmd)
    {
        var walk = cmd;
        walk.Buttons &= ~PilotGear.MmuHeld;
        if (s.RideBody != 0 && s.RideUp == Vector3.Zero)
            ConstructRide.Leave(ref s, ConstructRide.Bodies?.Get(s.RideBody), momentum: true); // (carried the old way, not in a frame: off it)
        if (s.RideUp != Vector3.Zero && s.RideBody != 0)
        {
            // In a construct's frame (inside a ship): float in it, the pack's push in it (ConstructRide.MmuFloat).
            ConstructRide.MmuPush = PilotGear.MmuPush(ref s, cmd);
            ConstructRide.MmuFloat = true;
            bool framed;
            try
            {
                framed = ConstructRide.Step(ref s, walk);
            }
            finally
            {
                ConstructRide.MmuFloat = false;
                ConstructRide.MmuPush = Vector3.Zero;
            }
            if (framed)
                return;
            s.Grounded = false; // (out of the frame this tick: free, the push spent)
            (GravityFrames.Curved ? SweptMover.Instance : Mover).Simulate(ref s, walk);
            return;
        }
        PilotGear.Step(ref s, cmd);
        s.Grounded = false; // (never footing: a floor's friction would brake them to the world's rest, not the ship's)
        (GravityFrames.Curved ? SweptMover.Instance : Mover).Simulate(ref s, walk);
    }

    /// <summary>A roll as it goes on the wire (an i16 over half a turn), so the client predicts with what the server reads.</summary>
    public static float QuantRoll(float roll) => (short)Math.Clamp(MathF.Round(WrapAngle(roll) / MathF.PI * 32767f), -32767, 32767) * (MathF.PI / 32767f);

    public const float MantleReach = 1.7f; // highest ledge you can climb, above your feet

    public static Box Hitbox(Vector3 feet) => Hitbox(feet, Stance.Stand, 0);

    /// <summary>Damage box for a player. Prone players are a long, low box stretched along their facing.</summary>
    public static Box Hitbox(Vector3 feet, Stance stance, float yaw)
    {
        if (stance != Stance.Prone)
        {
            var h = HeightOf(stance);
            return new(feet + new Vector3(0, h / 2, 0), new Vector3(BodyRadius, h / 2, BodyRadius));
        }
        var f = FlatForward(yaw);
        // Matches the drawn body: from 0.8 m behind the feet to 1.0 m in front (head and gun).
        var half = new Vector3(MathF.Abs(f.X) * 0.9f + MathF.Abs(f.Z) * 0.3f, 0.3f, MathF.Abs(f.Z) * 0.9f + MathF.Abs(f.X) * 0.3f) * BodyScale;
        return new(feet + f * (0.1f * BodyScale) + new Vector3(0, 0.3f * BodyScale, 0), half);
    }

    /// <summary>
    /// The damage box of a body standing along <paramref name="up"/> (contraption space: a rider's world up; zero, the world's): the
    /// world's axis-aligned box round the hit box turned about the feet onto that up. A Spider on a wall or a ceiling (ConstructRideCling.cs)
    /// stands out of the plate this way, not into it. For an exact ray test use <see cref="RayHitsBody"/> with the same up.
    /// </summary>
    public static Box Hitbox(Vector3 feet, Stance stance, float yaw, Vector3 up)
    {
        var hb = Hitbox(feet, stance, yaw);
        if (up == Vector3.Zero || up.Y > 0.9999f * up.Length())
            return hb;
        var turn = ConstructRide.TurnBetween(Vector3.UnitY, Vector3.Normalize(up));
        var c = feet + Vector3.Transform(hb.Center - feet, turn);
        var m = Matrix4x4.CreateFromQuaternion(turn);
        // (a turned box's half extents: the absolute rotation matrix times the half)
        var half = new Vector3(
            MathF.Abs(m.M11) * hb.Half.X + MathF.Abs(m.M21) * hb.Half.Y + MathF.Abs(m.M31) * hb.Half.Z,
            MathF.Abs(m.M12) * hb.Half.X + MathF.Abs(m.M22) * hb.Half.Y + MathF.Abs(m.M32) * hb.Half.Z,
            MathF.Abs(m.M13) * hb.Half.X + MathF.Abs(m.M23) * hb.Half.Y + MathF.Abs(m.M33) * hb.Half.Z);
        return new Box(c, half);
    }

    /// <summary>
    /// Where a ray first hits a player's hit box (<see cref="Hitbox(Vector3, Stance, float)"/>), or null. On a planet the box
    /// stands along the local up, so the ray is turned into the body's frame first; elsewhere this is exactly the box test.
    /// </summary>
    public static float? RayHitsBody(Vector3 feet, Stance stance, float yaw, Vector3 origin, Vector3 dir, float maxDist, Vector3 up = default)
    {
        if (up != Vector3.Zero)
        {
            // Contraption space: the body stands along the construct's up, not the world's.
            var turn = ConstructRide.TurnBetween(up, Vector3.UnitY);
            return Hitbox(feet, stance, yaw).Raycast(feet + Vector3.Transform(origin - feet, turn), Vector3.Transform(dir, turn), maxDist);
        }
        GravityFrames.RayToLocal(feet, ref origin, ref dir);
        return Hitbox(feet, stance, yaw).Raycast(origin, dir, maxDist);
    }

    /// <summary>
    /// A world box round a player's body: their hit box, or on a planet the axis-aligned box round the hit box standing
    /// along the local up (a little bigger; for HUD tags and effects, never for damage).
    /// </summary>
    public static Box BodyBounds(Vector3 feet, Stance stance, float yaw)
    {
        var hb = Hitbox(feet, stance, yaw);
        if (!GravityFrames.Curved)
            return hb;
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        for (var i = 0; i < 8; i++)
        {
            var corner = hb.Center + new Vector3((i & 1) != 0 ? hb.Half.X : -hb.Half.X, (i & 2) != 0 ? hb.Half.Y : -hb.Half.Y, (i & 4) != 0 ? hb.Half.Z : -hb.Half.Z);
            var w = GravityFrames.PointToWorld(feet, corner);
            lo = Vector3.Min(lo, w);
            hi = Vector3.Max(hi, w);
        }
        return new Box((lo + hi) * 0.5f, (hi - lo) * 0.5f);
    }

    /// <summary>Did a hit at <paramref name="point"/> land on the head? <paramref name="scale"/>: the body's size (a robot shell's frame; the heights scale with it).</summary>
    public static bool IsHeadshot(Vector3 feet, Stance stance, float yaw, Vector3 point, Vector3 up = default, float scale = 1f)
    {
        point = up != Vector3.Zero ? feet + Vector3.Transform(point - feet, ConstructRide.TurnBetween(up, Vector3.UnitY)) // (contraption space: along the construct's up)
            : GravityFrames.PointToLocal(feet, point); // (a planet: in the body's upright frame)
        var rel = (point - feet) / scale;
        return stance switch
        {
            Stance.Crouch => rel.Y >= 0.85f,
            Stance.Prone => rel.Y >= 0.2f && Vector3.Dot(new Vector3(rel.X, 0, rel.Z), FlatForward(yaw)) >= 0.55f, // head is out front
            _ => rel.Y >= HeadStart,
        };
    }

    /// <summary>Nearest distance at which a ray hits static geometry, boxes, terrain or a mover at its current pose (or maxDist if nothing). Shorthand for <see cref="Query"/>.</summary>
    public static float RaycastWorld(Vector3 origin, Vector3 dir, float maxDist) => Physics.Raycast(origin, dir, maxDist, QueryFilter.All);

    /// <summary>
    /// Ray cast for bot navigation: static geometry, with each mover's whole sweep as a solid pillar (so nav graphs
    /// never route through moving platforms and don't depend on where they happen to be).
    /// </summary>
    public static float RaycastNav(Vector3 origin, Vector3 dir, float maxDist) => Physics.Raycast(origin, dir, maxDist, QueryFilter.Navigation);

    /// <summary>Nearest distance at which a ray hits a box (terrain ignored), or maxDist.</summary>
    public static float RaycastBoxes(Vector3 origin, Vector3 dir, float maxDist) => Physics.Raycast(origin, dir, maxDist, QueryFilter.BoxesOnly);

    /// <summary>
    /// Could a player walk in a straight line from <paramref name="from"/> to <paramref name="to"/> (feet positions)?
    /// No box in the way at knee (0.5 m) or chest (1.3 m) height and, on terrain, no stretch players can't walk by
    /// <see cref="SlopeRules"/> (steeper than its limit up or down, so the answer is the same both ways, apart from a
    /// single lip or narrow steep patch the movers' grip gets over) and no hill in between.
    /// Meant for bot navigation (waypoint picking, nav graphs). Pure geometry: smoke etc. is up to the caller.
    /// </summary>
    public static bool CanWalkStraight(Vector3 from, Vector3 to)
    {
        if (GravityFrames.Curved)
        {
            if (GravityFrames.Point != null)
                return CanWalkCurved(from, to); // a planet: along the surface (NavSphere.cs)
            if (!GravityFrames.PlainUpAt(from) || !GravityFrames.PlainUpAt(to))
                return CanWalkField(from, to); // a gravity zone with its own up: along the ground there (NavSphere.cs)
            if (!GravityFrames.PlainUpAlong(from, to))
                return false; // the line crosses a zone where down is another way: no walking through it
        }
        var knee = new Vector3(0, 0.5f, 0);
        var chest = new Vector3(0, 1.3f, 0);
        var terrain = Map.TerrainCollision?.Layer(from.Y); // in a cave: its floor
        if (Map.Movers.Count > 0 && !ClearOfMovers(from + knee, to + knee))
            return false; // bots keep out of moving platforms' paths
        if (terrain == null)
            return Clear(from + knee, to + knee) && Clear(from + chest, to + chest);
        // Off the ground (on a roof, a bridge): straight lines only, terrain included in the ray casts.
        if (from.Y - terrain.HeightAt(from.X, from.Z) > 0.6f || to.Y - terrain.HeightAt(to.X, to.Z) > 0.6f)
            return ClearAll(from + knee, to + knee) && ClearAll(from + chest, to + chest);

        var flat = new Vector2(to.X - from.X, to.Z - from.Z);
        var len = flat.Length();
        var step = MathF.Min(0.5f, terrain.Data.Cell * 0.5f);
        var n = Math.Max(1, (int)MathF.Ceiling(len / step));
        var run = len / n;
        var maxRise = run * SlopeRules.NavTanLimit;
        var prev = new Vector3(from.X, terrain.HeightAt(from.X, from.Z), from.Z);
        var segStart = prev;
        var steep = 0;
        var gripSamples = Math.Max(1, (int)(0.5f / MathF.Max(run, 1e-3f))); // a steep stretch up to half a metre (the movers' grip)
        for (var k = 1; k <= n; k++)
        {
            var t = k / (float)n;
            var x = from.X + flat.X * t;
            var z = from.Z + flat.Y * t;
            var p = new Vector3(x, terrain.HeightAt(x, z), z);
            var rise = MathF.Abs(p.Y - prev.Y);
            if (rise > maxRise || !SlopeRules.NavWalkable(terrain, x, z))
            {
                if (rise > StepHeight || ++steep > gripSamples)
                    return false; // a cliff, a drop or a slope too steep to walk
            }
            else
                steep = 0;
            // Boxes: check the path in pieces of about 4 m that follow the ground.
            if (k % 8 == 0 || k == n)
            {
                if (!Clear(segStart + knee, p + knee) || !Clear(segStart + chest, p + chest))
                    return false;
                segStart = p;
            }
            prev = p;
        }
        return true;

        static bool Clear(Vector3 a, Vector3 b)
        {
            var d = b - a;
            var dist = d.Length();
            return dist < 0.01f || RaycastBoxes(a, d / dist, dist) >= dist - 0.05f;
        }

        static bool ClearOfMovers(Vector3 a, Vector3 b)
        {
            var d = b - a;
            var dist = d.Length();
            return dist < 0.01f || Physics.Raycast(a, d / dist, dist, new QueryFilter(QueryLayers.MoverSweeps)) >= dist;
        }

        static bool ClearAll(Vector3 a, Vector3 b)
        {
            var d = b - a;
            var dist = d.Length();
            return dist < 0.01f || RaycastWorld(a, d / dist, dist) >= dist - 0.05f;
        }
    }

    /// <summary>Would a player standing at <paramref name="feet"/> overlap any box, or be under the terrain? (The classic body check.)</summary>
    public static bool Blocked(Vector3 feet, float height = PlayerHeight) => Physics.Blocked(feet, height);

    /// <summary>Would a player standing at <paramref name="feet"/> overlap any box (terrain ignored)?</summary>
    public static bool BlockedByBoxes(Vector3 feet, float height = PlayerHeight) => Physics.BlockedByBoxes(feet, height);

    /// <summary>Sandbox: no sky limit 60 m up (a body put back under it lands inside anything built taller, and is pushed out of it). The game sets it each tick.</summary>
    public static bool OpenSky;

    public const float OpenSkyTop = 8000f;

    public static Vector3 ClampToArena(Vector3 feet)
    {
        if (GravityFrames.Point is { } planet)
            return ClampToSky(feet, planet);
        feet.X = Math.Clamp(feet.X, -Map.HalfX + PlayerRadius, Map.HalfX - PlayerRadius);
        feet.Z = Math.Clamp(feet.Z, -Map.HalfZ + PlayerRadius, Map.HalfZ - PlayerRadius);
        if (Map.Boundary is { } boundary)
            feet = boundary.ClampFeet(feet, PlayerRadius); // a shaped map: held inside its outline (MapEdges.cs)
        if (Map.TerrainCollision is { } terrain)
        {
            // Never below the ground: nobody falls out of a terrain map.
            feet.Y = Math.Clamp(feet.Y, terrain.Data.LowestGround - 5, OpenSky ? OpenSkyTop : terrain.Data.HighestGround + 60);
            feet.Y = MathF.Max(feet.Y, terrain.GroundBelow(feet.X, feet.Z, feet.Y)); // (in a cave: its floor)
        }
        else
            feet.Y = Math.Clamp(feet.Y, -5, OpenSky ? OpenSkyTop : 60);
        return feet;
    }

    /// <summary>
    /// Sandbox on a planet: how far from its centre players may go. Past the space bubble's edge (the map's half size,
    /// GameSpaceLaunch.SpaceEdge), where ships go into orbit (a ship start wakes everyone 400 m past it, GameSpaceStart.cs),
    /// so someone who steps off a ship up there floats free instead of being dragged back to an invisible ceiling; held
    /// inside what a snapshot can carry (Snapshot.WorldPosScale: +-65 km on each axis; 30 km before Karl's 4x worlds of
    /// 2026-11-19, whose starts wake 37.8 km out over Glacier).
    /// </summary>
    public const float OpenSkyRadius = 60_000f;

    /// <summary>On a planet: how far from its centre players may go (m): the map's half size, or in Sandbox <see cref="OpenSkyRadius"/>.</summary>
    public static float SkyRadius => OpenSky ? MathF.Max(OpenSkyRadius, MathF.Max(Map.HalfX, Map.HalfZ)) : MathF.Max(Map.HalfX, Map.HalfZ);

    /// <summary>
    /// On a planet: never further from the centre than <see cref="SkyRadius"/> (the sky above the planet ends there). The
    /// ground keeps players up; nothing else to clamp.
    /// </summary>
    public static Vector3 ClampToSky(Vector3 feet, PointGravity planet)
    {
        var d = feet - planet.Center;
        var len = d.Length();
        var max = SkyRadius;
        if (len > max)
            feet = planet.Center + d / len * max;
        if (Map.Planetoid is { } pl && pl.Altitude(feet) < -0.3f)
            feet = pl.Hollow && (feet - pl.Center).Length() - pl.InnerRadius < pl.SurfaceRadius(Vector3.Normalize(feet - pl.Center), out _) - (feet - pl.Center).Length()
                ? pl.Center + Vector3.Normalize(feet - pl.Center) * (float)(pl.InnerRadius - 0.05) // (nearer the cavity: back onto its wall)
                : pl.GroundUnder(feet); // a planetoid: never far under its ground (a safety net: casts keep players on top)
        return feet;
    }

    public static float WrapAngle(float a)
    {
        // Far outside one turn, step down with a remainder first: subtracting 2 pi from 1e34 changes nothing, so the loops
        // below would never end (a client sending such a yaw froze the host). Normal angles take the same path as before.
        if (MathF.Abs(a) > 1000f)
            a = float.IsFinite(a) ? MathF.IEEERemainder(a, MathF.Tau) : 0f;
        while (a > MathF.PI)
            a -= MathF.Tau;
        while (a < -MathF.PI)
            a += MathF.Tau;
        return a;
    }

    public static float LerpAngle(float a, float b, float t) => a + WrapAngle(b - a) * t;
}

/// <summary>Where a player was (and how they stood) at one server tick.</summary>
public struct HistoryEntry
{
    public Vector3 Position;
    public Stance Stance;
    public float Yaw;
    public Vector3 Up; // contraption space: the way their body stood (zero: the world's)
    public ushort RideBody; // ...and where in the construct they were (a shot from the same deck is judged in its frame: the deck's speed plays no part)
    public byte RideSeg;
    public Vector3 RideLocal;

    /// <summary>
    /// The server tick this entry was recorded at (0: not a recorded tick, e.g. a spawn or teleport fill). The ring is
    /// reused every <see cref="Player.HistorySize"/> ticks, so a slot whose tick doesn't match the one asked for is stale.
    /// </summary>
    public uint Tick;
}

/// <summary>A remote player's state at one server tick, buffered on clients for interpolation.</summary>
public struct Snap
{
    public Stance Stance;
    public uint Tick;
    public Vector3 Position;
    public Vector3 Velocity;
    public float Yaw;
    public float Pitch;
    public bool Grounded, Mantling; // for the leg animation (Source/Render/LegAnimator.cs)
    public ushort SeatBody; // Sandbox: in this construct's seat (0: not seated); Yaw is then relative to the seat's facing
    public ushort SeatPart;
    public ushort RideBody; // Sandbox: riding this construct, feet at RideLocal in segment RideSeg's frame (0: not; ConstructRide.cs)
    public byte RideSeg;
    public Vector3 RideLocal;
    public Vector3 RideUp; // contraption space: their up in its rest frame (ConstructRideMove.cs)
    public ushort RideLadder; // on this ladder of RideBody + 1 (0: not on one; ConstructRideLadder.cs)
    public bool Noclip; // Sandbox: flying (NoclipMove.cs): no ground under them, no arena to hold them to
}

/// <summary>
/// Marks a <see cref="Player"/> field that belongs to one match and one mode (a tool's worth of Sandbox, a Zombies build,
/// a streak): <see cref="Player.ResetForMatch"/> puts every marked field back to its starting value at every
/// match start and mode switch. The "Mode switch reset" self-test checks by reflection that every marked field is reset
/// and that no field is left unclassified (see <c>SelfTest.MsrPersistent</c>): a new mutable Player field is either marked
/// here or listed there with a reason.
/// </summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class MatchStateAttribute : Attribute
{
}

/// <summary>State for one player.</summary>
public sealed class Player
{
    public byte Id;
    public Vector3 FeltPull; // Sandbox: the pull this person feels, world axes (server's; a client's own from its snapshot: UiVitalsPanel.cs)
    public string Name = "";

    /// <summary>This PC's own player: the noclip key's wish (GameNoclip.cs), sent on every input. Dying, a seat or a new match turns it off.</summary>
    [MatchState]
    public bool NoclipWanted;
    public BotBrain? Bot; // server-side AI, null for people

    // The Sandbox's spawned bots (GameSandboxSpawns.cs; server): spawned (never respawns), who spawned it directly (255: a
    // spawner part or nobody), the spawner part it came from (its construct and stable tag; 0: none), its spot, when it
    // died, and since when a construct has held it up.
    [MatchState]
    public bool SbSpawned;
    /// <summary>Rides a construct's own frame (contraption space) as a person does: people and crew bodies (CrewNav walks them inside); spawned bots ride the plain way.</summary>
    public bool FramedRider => Bot == null || CrewSlot >= 0;
    public int CrewSlot = -1; // server: a crew member's body (its record in Game.Crew: Source/Crew/CrewWorld.cs), -1: not crew. A crew body has no bot brain at work and never respawns
    [MatchState]
    public byte SbOwner = 255;
    [MatchState]
    public ushort SbBody, SbTag;
    [MatchState]
    public ushort SbBoarding; // a friendly bot: the construct it is boarding after its leader (not an obstacle to it; ba01)
    [MatchState]
    public ushort SbPart;
    [MatchState]
    public System.Numerics.Vector3 SbHome;
    [MatchState]
    public double SbDeadAt = -1, SbBlockedSince = -1;
    public MoveState Sim; // authoritative on the server, predicted for the local player on a client
    public float Yaw;
    public float Pitch;
    public int Health = World.MaxHealth;
    public bool Flashlight; // Sandbox: the flashlight is on (server-owned, replicated: GameSandboxFlashlight.cs)
    public uint Blood; // blood marks: hit parts, generation, last hit direction (BloodMarks, BodyBlood.cs); server-owned, replicated
    public bool Alive = true;
    [MatchState]
    public bool InShell; // wearing a robot shell: drawn as a robot (GameRobotShell.cs; every peer hears it)
    [MatchState]
    public ushort ShellChair, ShellSeat; // in a shell: the chair's construct and seat part, where their own body is drawn sitting (0: none)
    [MatchState]
    public ShellCond ShellWear; // in a shell: its works' wear (ShellWear.cs; the server's, every peer hears it with Msg.Shell)
    [MatchState]
    public byte ShellFrame; // in a shell: its frame (Constructs/Shells.json, ShellFrames.cs; 0 the Robot Shell); every peer hears it with Msg.Shell
    [MatchState]
    public byte[] ShellMods = new byte[ShellFrames.SlotCount]; // in a shell: its kit, a byte a slot (0: the frame's module; else 1 + a module's index: the Shell Gantry); every peer hears it with Msg.Shell
    public readonly ShellFrame ShellKit = new(); // the shell as fitted (ShellFrames.Worn): ShellFrames.Refit after ShellFrame or ShellMods change
    [MatchState]
    public byte HopperMaterial; // in a shell with an ore hopper: what it holds (a material id, 0 empty), as every peer last heard it
    [MatchState]
    public ushort HopperAmount; // ...and how much (units)
    public ushort Kills;
    public ushort Deaths;
    public byte Team = Game.NoTeam; // team modes: 0 (Blue) or 1 (Red); replicated in the mode state
    public byte TeamChoice = Game.NoTeam; // team modes: the team this player picked (NoTeam: Auto, autobalance may move them); replicated (TeamPick.cs)
    public double TeamSwitchAt = -100; // when this player last changed team by choice (the switch cooldown, TeamPick.cs)
    [MatchState]
    public byte GunLevel; // Gun Game: step on the weapon ladder (replicated)
    public bool Ready; // warmup: ready for the match (replicated; bots count as ready)
    public byte ShieldCharges; // Last Stand: bullet hits the shield still blocks (server-owned, replicated in the snapshot)
    public bool Regenerating; // health is coming back right now (server-owned, replicated in the snapshot)
    public double ShieldFlashTime = -100; // client: when the shield last blocked a hit (the shimmer)

    // Loadout and the weapon in hand (replicated so others see and hear the right gun)
    public byte Primary = Weapons.DefaultPrimary.Id;
    public byte Secondary = Weapons.DefaultSecondary.Id;
    public byte Weapon = Weapons.DefaultPrimary.Id;
    public uint PrimaryKit, SecondaryKit; // attachments on each gun (replicated)
    public PerkSet Perks = PerkSet.Empty; // replicated

    // Cosmetics: never used for gameplay. (Prestige, the account level and the prestige hats went with levelling, 2026-11-17.)
    public PlayerLook Look; // the look picked on the APPEARANCE screen (Source/Cosmetics/Appearance.cs; bots: Auto); in the roster
    [MatchState]
    public byte Eva; // spacewalk gear (Eva's bits: a space suit, an MMU on it; GameSandboxEva.cs); the server's, in the roster
    [MatchState]
    public ushort MmuFuel; // the worn MMU's tank as the server last stepped it: put back when a teleport wipes MoveState (GameSandboxEva.cs)
    [MatchState]
    public float Breath = CallOfSlop.Eva.BreathSeconds, SuitAir = CallOfSlop.Eva.SuitSeconds; // seconds of breath held and of the suit's air (Eva.Step: the server's; a client works out its own for the HUD)
    /// <summary>The uniform drawn: a space suit while one is worn (Uniforms.SpaceSuit), else <see cref="Uniform"/>.</summary>
    public byte DrawnUniform => (Eva & CallOfSlop.Eva.Suit) != 0 && Uniforms.SpaceSuit is { } s ? s.Index : Uniform;
    public byte Uniform; // the uniform the server dresses them in (Source/Cosmetics/Uniforms.cs; 0 none, bots too: staff by name); in the roster
    public ulong SteamId; // the Steam ID they reported (0: not on Steam); cosmetic (Steam name and avatar in the menus), never trusted (GameSteam.cs)
    public bool SteamVerified; // host: SteamId came from the Steam connection itself or passed Steam's ticket check (Game.TrustedSteamId); only then does it find a saved world's record

    // Throwables (server-authoritative counts, refilled on spawn)
    public ThrowableKind Grenade, Equipment, WantGrenade, WantEquipment;
    public int GrenadesLeft, EquipmentLeft;
    public double NextThrow;
    public WeaponDef WeaponDef => DefFor(Weapon);

    /// <summary>A weapon's stats with this player's attachments on it.</summary>
    public WeaponDef DefFor(byte weaponId) =>
        weaponId == Primary && BuiltPrimary != null ? BuiltPrimary
        : weaponId == Secondary && BuiltSecondary != null ? BuiltSecondary
        : ExtraDef(weaponId) is { } extra ? extra
        : Attachments.Apply(Weapons.Get(weaponId), weaponId == Primary ? PrimaryKit : weaponId == Secondary ? SecondaryKit : 0);

    /// <summary>Workbench Range (Zombies preview): built weapons used in place of the loadout's guns. Host-local, never replicated.</summary>
    [MatchState]
    public WeaponDef? BuiltPrimary, BuiltSecondary;

    /// <summary>Workbench Range / Zombies: built weapons for slots 3 and 4 (used once <see cref="ExtraSlots"/> is unlocked). Host-local.</summary>
    [MatchState]
    public readonly WeaponDef?[] BuiltExtra = new WeaponDef?[2];

    /// <summary>Zombies weapon-slot upgrade (2 -> 4 slots), bought on the map once per run (server-owned, sent in <see cref="Msg.RunState"/>).</summary>
    [MatchState]
    public bool ExtraSlots;

    /// <summary>Workbench Range / Zombies: the built melee weapon used on the melee key (null = the standard knife/butt strike). Host-local.</summary>
    [MatchState]
    public MeleeDef? MeleeBuild;

    /// <summary>Zombies: the grenade built in the grenade slot (null = the rules' stock grenade). Every client knows everyone's (Msg.ZBuild slot 5), so built grenades fly the same everywhere.</summary>
    [MatchState]
    public GrenadeDef? GrenadeBuild;

    /// <summary>Stunned by a melee build until then (bots stand still; zombies later).</summary>
    [MatchState]
    public double StunnedUntil;

    /// <summary>Server: a burn or bleed from special ammo (AmmoEffectsPlayers.cs): until when, the next tick, damage a tick, who lit it and with what.</summary>
    [MatchState]
    public double BurnUntil, BurnNext;

    [MatchState]
    public float BurnPerTick;
    [MatchState]
    public byte BurnBy = byte.MaxValue, BurnKillId;

    /// <summary>Sprinting right now, and ticks left of the after-sprint spread recovery (Source/Game/SprintSpread.cs). Server and local prediction.</summary>
    public bool Sprinting;
    public int SprintRecoverTicks;

    /// <summary>The built weapon in slot 3 or 4 with this id, if the slots are unlocked.</summary>
    public WeaponDef? ExtraDef(byte weaponId) =>
        !ExtraSlots ? null : BuiltExtra[0]?.Id == weaponId ? BuiltExtra[0] : BuiltExtra[1]?.Id == weaponId ? BuiltExtra[1] : null;

    public bool Owns(byte weaponId) => weaponId == Primary || weaponId == Secondary || ExtraDef(weaponId) != null;

    /// <summary>
    /// Every match start and mode switch, on the server and on each client (Game.ResetPlayersForMatch): the per-match
    /// fields (the ones marked <see cref="MatchStateAttribute"/>) back to their starting values. What the person keeps
    /// (name, look, loadout choices, progression) is not touched. <paramref name="restoreLoadout"/> (server, people):
    /// the multiplayer guns replace a mode's gear (Zombies' built guns), as the mode gives its own again on spawn.
    /// </summary>
    public void ResetForMatch(bool restoreLoadout)
    {
        NoclipWanted = false;
        Sim.Noclip = Sim.NoclipExit = Sim.NoclipHold = false;
        Sim.Gear = Sim.Canopy = Sim.GearDelay = Sim.Frame = 0;
        SbSpawned = false;
        InShell = false; // (the server ends any shell run at a new match: ShellResetAll)
        Eva = 0;
        MmuFuel = 0;
        Breath = CallOfSlop.Eva.BreathSeconds;
        SuitAir = CallOfSlop.Eva.SuitSeconds;
        ShellChair = ShellSeat = 0;
        ShellWear = default;
        ShellFrame = HopperMaterial = 0;
        Array.Clear(ShellMods);
        HopperAmount = 0;
        SbOwner = 255;
        SbBody = SbTag = SbBoarding = 0;
        SbPart = 0;
        SbHome = default;
        SbDeadAt = SbBlockedSince = -1;
        GunLevel = 0;
        BuiltPrimary = BuiltSecondary = null;
        BuiltExtra[0] = BuiltExtra[1] = null;
        ExtraSlots = false;
        MeleeBuild = null;
        GrenadeBuild = null;
        StunnedUntil = 0;
        BurnUntil = BurnNext = 0;
        BurnPerTick = 0;
        BurnBy = byte.MaxValue;
        BurnKillId = 0;
        Streak.Reset();
        if (restoreLoadout && Bot == null)
        {
            (WantPrimary, WantSecondary, WantPrimaryKit, WantSecondaryKit) = (MpPrimary, MpSecondary, MpPrimaryKit, MpSecondaryKit);
            (Primary, Secondary, PrimaryKit, SecondaryKit, Weapon) = (MpPrimary, MpSecondary, MpPrimaryKit, MpSecondaryKit, MpPrimary);
        }
    }

    public Vector3 Position
    {
        get => Sim.Position;
        set => Sim.Position = value;
    }

    /// <summary>Sim position one tick ago, so rendering can blend between ticks at any frame rate.</summary>
    public Vector3 PrevPosition;

    // What actually gets drawn this frame (tick-blended, interpolated or error-smoothed).
    public Vector3 RenderPosition;
    public float RenderYaw;
    public float RenderPitch;

    /// <summary>Velocity being drawn (interpolated for remote players), plus on-ground / mantling: drives the legs (LegAnimator).</summary>
    public Vector3 RenderVelocity;
    public bool RenderGrounded = true, RenderMantling;

    // Sandbox: sitting in a construct's seat (GameSandbox.cs, every frame on every machine). The body is drawn in the
    // seat's frame (RenderSeatRot at RenderPosition, the seat's "at" point) in the seated pose for the seat type; the
    // upper body and head turn by RenderLookYaw (the look relative to the seat's facing); RenderYaw is the look in the world.
    public SeatKind RenderSeat;
    public SeatKind RenderSeatWas; // the seat type while last alive (dying seated: the ragdoll starts seated, limp; Ragdolls.cs)
    public Quaternion RenderSeatRot = Quaternion.Identity;
    public float RenderLookYaw;

    // Contraption space (ConstructRideMove.cs): a rider is drawn standing in the construct: RenderRideRot takes a body built
    // upright (no yaw) to the world as the construct is drawn, RenderRideYaw is their look about that up.
    public bool RenderRide;
    public Quaternion RenderRideRot = Quaternion.Identity;
    public float RenderRideYaw;
    public Vector3 RenderRideBody; // the construct's drawn position (its body frame's origin) this frame: with RenderRideRel, the render origin for a rider's camera (Program.RenderOrigin)
    public Vector3 RenderRideRel; // the feet from RenderRideBody, worked out in small numbers (never as a difference of two world points, which jitters by float rounding)
    public Vector3 RenderRideFeet; // the feet in the rider's own axes, from the frame's origin: the legs' gait works here, still however fast the construct goes (a ship in orbit: 300 m/s)
    public ushort RenderRideId; // the construct ridden as drawn this frame (with RenderRide), its segment, that segment's drawn turn, and the feet in its frame
    public byte RenderRideSegment; // (small numbers): a Spider's feet plant on its real faces in that frame (SpiderRender), so they stay put on a ship however fast it goes
    public Quaternion RenderRideSegRot = Quaternion.Identity;
    public Vector3 RenderRideLocal;
    // On a ladder (ConstructRideLadder.cs; set each frame by GameSandbox, drawn by LadderAnim.cs): the ladder's frame as it is
    // drawn (its own frame to the world), its feet line (LadderGeom), and the feet in its frame. The body faces the ladder.
    public bool RenderLadder;
    public bool RenderHandsUp; // a surrendered crew body (set each frame by GameSandbox from Game.HandsUp, drawn by PlayerRender): hands up, shaking
    public Matrix4x4 RenderLadderFrame = Matrix4x4.Identity;
    public Vector3 RenderLadderFeet;
    public LadderGeom RenderLadderGeom;
    public Vector3 RenderWheelR, RenderWheelL; // a driver's hands on the steering wheel (world), and the rim's turn
    public Quaternion RenderWheelRot = Quaternion.Identity;

    /// <summary>Client, a remote player: the seat the interpolated snapshots put them in (0: none), whose yaw is then relative to it.</summary>
    public ushort SnapSeatBody;

    public ushort SnapSeatPart;

    /// <summary>Client, a remote player: the construct the interpolated snapshots have them riding (0: none), and their feet in its frame (ConstructRide.cs).</summary>
    public ushort SnapRideBody;
    public Vector3 SnapRideUp;
    public ushort SnapRideLadder; // on this ladder + 1 (0: not on one)

    public byte SnapRideSeg;
    public Vector3 SnapRideLocal;

    /// <summary>The local player: the ride state at the start of the last tick (drawn between it and the tick's own in the construct as drawn now).</summary>
    public ushort PrevRideBody;

    public byte PrevRideSeg;
    public Vector3 PrevRideLocal;

    // ---- Server only --------------------------------------------------------
    /// <summary>Most commands <see cref="InputQueue"/> holds (Game.cs drops the oldest past it).</summary>
    public const int MaxQueuedInputs = 60;

    // At its full size from the start: growing it inside a match (a backlog after a hitch) allocated in Net receive
    // (the "Frame allocations" failures on Windows CI, 2026-10-30).
    public readonly List<InputCmd> InputQueue = new(MaxQueuedInputs + 1);
    public uint LastProcessedSeq;
    public uint HighestQueuedSeq;
    public InputCmd LastInput;
    public int StarvedTicks;
    public bool Buffering = true;
    public double RespawnAt;
    public double LastShotTime = -10;
    public double ShotClock; // fire-rate budget (see Game.ServerResolveShot)
    public readonly double[] GroupShotClock = new double[ReceiverFire.Max]; // per receiver, for builds that fire them at their own rates (GameFireGroups.cs)
    public double LastCombatTime = -100; // last time they shot or were shot (for instant loadout swaps)
    public byte WantPrimary = Weapons.DefaultPrimary.Id; // requested loadout, applied on (re)spawn
    public byte WantSecondary = Weapons.DefaultSecondary.Id;
    public uint WantPrimaryKit, WantSecondaryKit;
    // The guns this person picked for the multiplayer modes (server). Zombies replaces the Want* guns with its built
    // ones; a match in another mode after a Zombies run (BACK TO LOBBY, a mode change) puts these back (ZombiesMode.cs).
    public byte MpPrimary = Weapons.DefaultPrimary.Id, MpSecondary = Weapons.DefaultSecondary.Id;
    public uint MpPrimaryKit, MpSecondaryKit;
    public PerkSet WantPerks = PerkSet.Empty;
    public bool LastStandUsed; // Last Stand saves you once per life
    public uint AfterburnerReadyTick; // server tick from which a kill can fire Afterburner again (Perks.AfterburnerCooldownTicks)
    public double ShieldUntil; // Last Stand: when the shield runs out even if it still has charges
    public double LastHurtTime = -100; // last time they took or dealt damage (health regen waits for this)
    public float RegenCarry; // health regen: fraction of a point owed
    public double ImmuneUntil; // can't be hurt at all until then (smoke test only)
    public double NextMelee;
    public bool WantsRespawn; // people respawn when they click Respawn; bots respawn on their own
    public string? AwayOn; // host: on another planetoid, kept on their own game (free travel: GameTravel.cs); no respawn here until they come back
    public uint SpawnTick;
    [MatchState]
    public StreakState Streak = new(); // kill streaks (server-owned; a client gets its own copy)
    public const int HistorySize = 128;
    public readonly HistoryEntry[] History = new HistoryEntry[HistorySize]; // per tick, for lag compensation

    // ---- Client only (remote players) ---------------------------------------
    /// <summary>Most snapshots <see cref="Snaps"/> holds (GameSnapshots.cs drops the oldest past it).</summary>
    public const int MaxSnaps = 64;

    // At its full size from the start, like InputQueue: a burst of snapshots after a stall mustn't grow it in Net receive.
    public readonly List<Snap> Snaps = new(MaxSnaps + 1);

    public Stance RenderStance; // stance being drawn (interpolated for remote players)
    public float RenderEyeHeight = World.EyeHeight; // smoothed so crouching doesn't snap the camera

    /// <summary>The way the body stands for its hit box (World.Hitbox's up): contraption space, its world up (the server's; a Spider on a wall or a ceiling); zero, the world's.</summary>
    public Vector3 HitUp => Sim.RideUp != Vector3.Zero ? Sim.RideUpW : Vector3.Zero;

    /// <summary>As <see cref="HitUp"/>, as it is drawn (a client's remote players, whose RideUpW is not a world up: SandboxFrameRender).</summary>
    public Vector3 RenderHitUp => RenderRide ? Vector3.Transform(Vector3.UnitY, RenderRideRot) : Vector3.Zero;

    public Vector3 Eye => Sim.RideUp != Vector3.Zero ? Position + Sim.RideUpW * ShellFrames.EyeOf(this, Sim.Stance) : GravityFrames.Above(Position, ShellFrames.EyeOf(this, Sim.Stance)); // (along "up": straight up except on a planet; a robot shell's frame: its size, and its own eye: the Spider's low head)
    public Vector3 RenderEye => RenderSeat != SeatKind.None ? RenderPosition + Vector3.Transform(new Vector3(0, RenderEyeHeight, 0), RenderSeatRot)
        : RenderRide ? RenderPosition + Vector3.Transform(new Vector3(0, RenderEyeHeight, 0), RenderRideRot) : GravityFrames.Above(RenderPosition, RenderEyeHeight);
    public Vector3 Chest => Sim.RideUp != Vector3.Zero ? Position + Sim.RideUpW * (World.HeightOf(Sim.Stance) * 0.65f) : GravityFrames.Above(Position, World.HeightOf(Sim.Stance) * 0.65f);

    public void Teleport(Vector3 feet)
    {
        Sim = new MoveState { Position = feet, Grounded = true };
        PrevPosition = feet;
        RenderPosition = feet;
        RenderStance = Stance.Stand;
        RenderEyeHeight = World.EyeHeight;
    }

    public static readonly Vector3[] Palette =
    [
        new(0.20f, 0.55f, 1.00f), // blue
        new(1.00f, 0.25f, 0.25f), // red
        new(0.25f, 0.90f, 0.35f), // green
        new(1.00f, 0.85f, 0.15f), // yellow
        new(0.75f, 0.35f, 1.00f), // purple
        new(0.10f, 0.90f, 0.90f), // cyan
        new(1.00f, 0.55f, 0.10f), // orange
        new(1.00f, 1.00f, 1.00f), // white
    ];

    /// <summary>
    /// The outfit colour: the team colour in team modes (team readability always wins over the chosen look), otherwise (no
    /// teams: free-for-all, co-op, Zombies) the outfit colour picked on the APPEARANCE screen, or the player slot's palette
    /// colour on Auto (and for bots).
    /// </summary>
    public Vector3 Color => Team < 2 ? GameModes.TeamColors[Team] : Look.OutfitColor(Palette[Id % Palette.Length]);
}
