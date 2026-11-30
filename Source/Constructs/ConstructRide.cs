using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Riding constructs in their frame (board items dev-sandbox-ride-frame-rf01 and dev-sandbox-board-assist-ba01;
/// docs/sandbox/CONSTRUCTS.md, "Riding in a vehicle's frame"). A player standing on a construct's part is kept in the
/// frame of that part's segment: <see cref="MoveState.RideLocal"/> holds the feet there, and each tick the frame's new
/// pose puts them back in the world exactly (a rigid transform: no drift on turns, no slide on a pitching deck). Their
/// <see cref="MoveState.Velocity"/> is their own, relative to the surface, so walking towards a truck's front goes
/// towards its front however it turns. A jump stays in the frame while they are within the construct's bounds (or a
/// short coyote time after leaving its surface), so it lands where it took off; leaving (walking off, jumping clear, a
/// crash over <see cref="ThrowAccel"/>, a blast) turns the velocity back into the world's and adds the surface's
/// (linear and turning), so stepping off a moving vehicle keeps its momentum (<see cref="MoveState.RideFree"/>: weak air
/// steering a while, so the momentum carries).
///
/// <para>All of it runs inside <see cref="ConstructWorld.BlockPlayer"/>, the movement step the server, the client's
/// prediction and its replays share, so every machine evolves the frame-local state the same way whatever pose it has
/// for the construct: the server is authoritative in the vehicle's frame, the snapshots carry the frame-local feet,
/// and lag shows as the vehicle drawn a little behind, never as the rider sliding on it.</para>
///
/// <para>Boarding assists (ba01): touching a moving deck from above within <see cref="MatchAbove"/> matches its speed at
/// once; a construct's tops are stepped up onto up to <see cref="DeckStep"/> when walking into them; jumping into a
/// ledge up to <see cref="VaultReach"/> high vaults onto it (a short climb in the frame, <see cref="MoveState.RideClimb"/>);
/// Use near a construct's side or a boarding part grabs on (<see cref="GrabOn"/>). Grip parts (a "grip" setting, the
/// Grip Deck) hold riders on faces up to nearly vertical and through harder accelerations.</para>
/// </summary>
public static partial class ConstructRide
{
    /// <summary>Ticks a rider stays in the frame after leaving its surface, wherever they are (0.3 s).</summary>
    public const int CoyoteTicks = 18;

    /// <summary>
    /// The construct's frame reaches this far round its bounds (m), and this far above its top along the rider's up: off its
    /// surfaces anywhere in that box (a jump in a tall hold, a step off a deck's edge, a fall down a hangar), a rider stays in
    /// its frame however long, and only past it (after <see cref="CoyoteTicks"/>) leaves with its motion (one frame per
    /// construct: docs/sandbox/design/construct-frame-notes.md).
    /// </summary>
    public const float BoundsPad = 2f, BoundsAbove = 3f;

    /// <summary>Is a point of the body's frame (<paramref name="local"/>) inside a construct's frame: its bounds, padded, and further above along <paramref name="up"/> (the body frame's axes)?</summary>
    public static bool InFrame(Construct c, Vector3 local, Vector3 up, float pad = BoundsPad, float top = BoundsAbove)
    {
        for (var a = 0; a < 3; a++)
        {
            var above = MathF.Abs(up[a]) * (top - pad);
            if (local[a] < c.LocalMin[a] - pad - (up[a] < 0 ? above : 0) || local[a] > c.LocalMax[a] + pad + (up[a] > 0 ? above : 0))
                return false;
        }
        return true;
    }

    /// <summary>The segment whose surface carries a rider: in contraption space the moving one under the feet (<see cref="MoveState.RideOn"/>), else the one ridden.</summary>
    public static int Carrier(in MoveState s) => s.RideOn != 0 ? s.RideOn : s.RideSeg;

    /// <summary>A rider's surface velocity at a world point: the body's motion and the carrying segment's (a lift's, a turntable's).</summary>
    public static Vector3 RiderSurfaceVel(Construct c, in MoveState s, Vector3 at) => SurfaceVel(c, Carrier(s) <= c.JointCount ? Carrier(s) : 0, at);

    /// <summary>A deck's acceleration (m/s^2) that throws its riders off: across, or dropping away; on grip parts, more.</summary>
    public const float ThrowAccel = 2.5f * 9.81f, DropAccel = 1.6f * 9.81f, GripThrowAccel = 5f * 9.81f;

    /// <summary>Ticks of weak air steering after leaving a construct moving faster than <see cref="FreeSpeed"/> (m/s).</summary>
    public const int FreeTicks = 45;

    public const float FreeSpeed = 1.5f;

    /// <summary>Leaving a frame moving faster than this (m/s), its momentum carries them until they land (<see cref="NoclipMove.Flung"/>): out of a cargo plane's ramp, off a ship in flight.</summary>
    public const float FlingSpeed = 6f;

    /// <summary>The air steering a body leaving a frame moving at <paramref name="v"/> gets: none to speak of until it lands when fast, weak a while when slower, else its own.</summary>
    public static byte FreeFor(Vector3 v) =>
        v.LengthSquared() > FlingSpeed * FlingSpeed ? NoclipMove.Flung : v.LengthSquared() > FreeSpeed * FreeSpeed ? (byte)FreeTicks : (byte)0;

    /// <summary>Thrown off by a crash: up off the deck at least this fast (m/s), and not taken back into a frame for this many ticks.</summary>
    public const float ThrowPop = 2.5f;

    public const byte RejoinTicks = 30;

    /// <summary>Riders thrown off by a crash (the self-test).</summary>
    public static int Throws;

    /// <summary>Boarding assist 1: feet this far (m) above a moving construct's top, coming down, land on it at its speed.</summary>
    public const float MatchAbove = 0.3f;

    /// <summary>Boarding assist 2: a construct's tops are stepped up onto this high (m) when walking into them.</summary>
    public const float DeckStep = 0.6f;

    /// <summary>Boarding assist 2: jumping into a construct's ledge up to this high (m) above the feet vaults onto it.</summary>
    public const float VaultReach = 1.4f;

    /// <summary>A body coming down lands on a part's top with its centre up to this far (m) past the edge (a capsule stands on an edge like that).</summary>
    public static float EdgeHold => 0.6f * World.BodyRadius; // (a robot shell's frame: its size, World.Body)

    /// <summary>Boarding assist 3: Use within this (m) of a construct's part grabs on, and climbs onto a top this high (m) above the feet at most.</summary>
    public const float GrabReach = 1.5f, GrabRise = 2.6f;

    /// <summary>A grip face holds a rider while its up is at least this much of world up (about 84 degrees from level).</summary>
    public const float GripUp = 0.1f;

    /// <summary>The local view turns with the construct under you (a per-frame camera effect; the server just gets the turned yaw).</summary>
    public static bool TurnView = true;

    // ---- Accelerations (server) -----------------------------------------------------------------------------------

    /// <summary>
    /// The air's braking on <paramref name="c"/> over its last step as an acceleration (m/s2, along its motion), added back to its
    /// acceleration for <see cref="Construct.Jolt"/>, what a crash test reads: its shape's or surfaces' drag (<see cref="Construct.AeroDrag"/>) and the step's air damping
    /// (ConstructPhysics.Integrate). A ship coming in from orbit belly first meets the sky's edge at 500 m/s and slows at up to 30 g, steadily,
    /// and that is no crash (Karl, 2026-11-30: the Gleaner's crew and Karl were thrown out through its hull as it met Caledon's air, and left
    /// 5 km up as it flew on). Allocates nothing.
    /// </summary>
    public static Vector3 AirBraking(Construct c)
    {
        var v2 = c.Vel.LengthSquared();
        if (v2 <= 1 || c.Mass <= 0)
            return Vector3.Zero;
        var damp = c.AeroFlying ? 0f : 0.001f * World.TickRate * MathF.Min(1, GravityFrames.Point != null ? ConstructPhysics.AirAt(c.WorldCom) : 1f); // (per second of speed: Integrate's)
        return c.Vel * (MathF.Max(0, c.AeroDrag) / c.Mass / MathF.Sqrt(v2) + damp);
    }

    /// <summary>
    /// Each body's acceleration: its velocity's change from one step's start to the next (the physics' last step, and
    /// anything else that set it since), smoothed a little (a one-tick contact spike counts half).
    /// </summary>
    public static void BeforePhysics(ConstructWorld w)
    {
        var bodies = w.Bodies;
        for (var i = 0; i < bodies.Count; i++)
        {
            var c = bodies[i];
            if (c.FarRate > 1 && c.Vel == c.VelBefore && !c.Asleep)
                continue; // (a far body between its steps: its last step's acceleration stands: ConstructFar.cs)
            var a = !c.MovesNow || c.CarriedBy != 0 ? Vector3.Zero : (c.Vel - c.VelBefore) / (World.TickDt * (c.FarRate > 1 ? c.FarRate : 1)); // (a carried craft throws no rider as before: its carrier's jolts are the carrier's; a far step is that many ticks' change)
            c.Accel = Vector3.Lerp(c.Accel, a, 0.5f);
            var air = a == Vector3.Zero ? Vector3.Zero : c.Frame != 0 && w.Get(c.Frame) is { } frame ? AirBraking(frame) : AirBraking(c); // (a rover in a ship's hold slows with the ship: its frame's braking)
            c.Jolt = Vector3.Lerp(c.Jolt, a + air, 0.5f); // (smoothed as Accel, so the onset of an entry's braking is no jolt either)
            ShipGravity.Update(c); // (the pull riders aboard feel; with deck gravity, the hull's own acceleration: ShipGravity.cs)
            c.VelThen = c.VelBefore;
            c.VelBefore = c.Vel;
        }
    }


    // ---- The frame ------------------------------------------------------------------------------------------------

    /// <summary>The velocity of the surface of segment <paramref name="seg"/> at a world point (the body's motion, linear and turning, and its joints').</summary>
    public static Vector3 SurfaceVel(Construct c, int seg, Vector3 at) =>
        c.MovePointVel(at) + c.SegPointVel(seg, at);

    /// <summary>Is standing on this segment riding it? (An anchored build's own floor never moves: no frame needed.)</summary>
    public static bool Rideable(Construct c, int seg) => !c.Anchored || seg != 0;

    /// <summary>World feet from a frame-local point.</summary>
    public static Vector3 ToWorld(Construct c, int seg, Vector3 local)
    {
        c.WorldFrame(seg, out var q, out var t);
        return t + Vector3.Transform(local, q);
    }

    /// <summary>A frame-local point from world feet.</summary>
    public static Vector3 ToLocal(Construct c, int seg, Vector3 world)
    {
        c.WorldFrame(seg, out var q, out var t);
        return Vector3.Transform(world - t, Quaternion.Conjugate(q));
    }

    /// <summary>The ride ends: the relative velocity becomes the world's (plus the surface's, when <paramref name="momentum"/>).</summary>
    public static void Leave(ref MoveState s, Construct? c, bool momentum)
    {
        if (s.RideUp != Vector3.Zero && c != null && s.RideSeg <= c.JointCount)
            s.Velocity = Vector3.Transform(s.RideVel, QuatOf(c, s.RideSeg));
        if (momentum && c != null && s.RideSeg <= c.JointCount)
        {
            var v = RiderSurfaceVel(c, s, s.Position); // (the body's motion at the feet, linear and turning, and a lift's under them)
            s.Velocity += v;
            s.RideFree = FreeFor(v); // (its momentum carries them: a fast one until they land)
        }
        Clear(ref s);
    }

    public static void Clear(ref MoveState s)
    {
        s.RideBody = 0;
        s.RideSeg = 0;
        s.RideOn = 0;
        s.RideAir = 0;
        s.RideClimb = 0;
        s.RideLadder = 0;
        s.RideGripUp = Vector3.Zero;
        s.RideUp = Vector3.Zero;
        s.RideVel = Vector3.Zero;
    }

    /// <summary>
    /// The start of a player's construct step (<see cref="ConstructWorld.BlockPlayer"/>): a rider's own move this tick (what
    /// the mover did since the frame last put them down) goes into the frame, and the frame's pose now puts them back in
    /// the world. Returns the construct ridden (null: not riding, or the ride just ended), the surface's velocity at the
    /// feet, and whether a climb is under way (then nothing else moves them this tick).
    /// </summary>
    public static Construct? Begin(ConstructWorld w, ref MoveState s, float height, bool server, out Vector3 surfaceVel, out bool climbing)
    {
        surfaceVel = Vector3.Zero;
        climbing = false;
        if (s.RideBody == 0)
        {
            if (s.RideAir > 0)
                s.RideAir--; // (thrown off: a while before a deck takes them into its frame again)
            return null;
        }
        if (s.RideUp != Vector3.Zero)
            return BeginFrame(w, ref s, height, server, out surfaceVel, out climbing); // contraption space (ConstructRideMove.cs)
        var c = w.Get(s.RideBody);
        if (c == null || s.RideSeg > c.JointCount)
        {
            Clear(ref s); // (the construct went: the velocity is what it was)
            return null;
        }
        if (s.MantleTicks > 0 || s.KnockTicks == Knockback.StaggerTicks - 1)
        {
            Leave(ref s, c, momentum: true); // a mantle onto the map, or a blast's push (an impulse): off, with the deck's speed
            return null;
        }
        c.WorldFrame(s.RideSeg, out var q, out var t);
        if (s.RideClimb > 0)
        {
            // A climb (a vault, a grab-on): glide to its end in the frame; nothing else moves them.
            s.RideLocal += (s.RideClimbTo - s.RideLocal) / s.RideClimb;
            s.RideClimb--;
            NextLeg(ref s);
            s.Position = t + Vector3.Transform(s.RideLocal, q);
            s.Velocity = Vector3.Zero;
            s.Grounded = s.RideClimb == 0;
            s.RideWorld = s.Position;
            s.RideAir = 0;
            surfaceVel = SurfaceVel(c, s.RideSeg, s.Position);
            climbing = s.RideClimb > 0;
            return c;
        }
        var d = s.Position - s.RideWorld; // the mover's own step this tick (walking, falling, a push)
        if (d.LengthSquared() > 9f)
        {
            Clear(ref s); // moved by something else (a teleport): not in the frame any more
            return null;
        }
        var iq = Quaternion.Conjugate(q);
        if (s.RideGripUp != Vector3.Zero)
        {
            // On a grip face: gravity doesn't pull them down it, and the walk goes along it (forward into a steep face is up it).
            var n = Vector3.Normalize(Vector3.Transform(s.RideGripUp, q));
            var flat = new Vector3(d.X, MathF.Max(0, d.Y), d.Z);
            d = Vector3.Transform(flat, TurnBetween(Vector3.UnitY, n));
        }
        s.RideLocal += Vector3.Transform(d, iq);
        var to = t + Vector3.Transform(s.RideLocal, q);
        // The relative velocity turns with the frame.
        var spin = c.MoveSpin + SegSpin(c, s.RideSeg);
        var angle = spin.Length() * World.TickDt;
        if (angle > 1e-6f)
            s.Velocity = Vector3.Transform(s.Velocity, Quaternion.CreateFromAxisAngle(spin / spin.Length(), angle));
        surfaceVel = SurfaceVel(c, s.RideSeg, to);
        // The server: a crash or a sudden drop throws them off at the deck's speed before it (an impulse: the blast above).
        if (server && !c.Anchored && !c.Asleep)
        {
            var a = c.Jolt;
            var limit = s.RideGripUp != Vector3.Zero ? GripThrowAccel : ThrowAccel;
            if (a.X * a.X + a.Z * a.Z > limit * limit || -a.Y > (s.RideGripUp != Vector3.Zero ? GripThrowAccel : DropAccel))
            {
                s.Position = to;
                s.Velocity += surfaceVel - (c.Vel - c.VelThen); // (the deck's speed before the jolt)
                Throws++;
                s.Velocity.Y = MathF.Max(s.Velocity.Y, ThrowPop);
                s.Grounded = false;
                Clear(ref s);
                s.RideFree = Math.Max((byte)FreeTicks, FreeFor(surfaceVel));
                s.RideAir = RejoinTicks; // (not back in its frame at once: thrown)
                w.Events.Add($"a rider was thrown off construct {c.Id} ({a.Length() / 9.81f:0.0} g)");
                return null;
            }
        }
        // Carried into the map's geometry (a low bridge, a wall it scrapes past): off the deck where they stood.
        if (World.BlockedByBoxes(to, height))
        {
            Leave(ref s, c, momentum: true);
            return null;
        }
        s.Position = to;
        s.RideWorld = to;
        return c;
    }

    /// <summary>
    /// The end of a player's construct step: standing on a part, they ride its segment (joining it matches its speed);
    /// off every surface, they stay in the frame mid-jump inside its bounds, or leave it with its momentum.
    /// </summary>
    public static void End(ref MoveState s, Construct? ride, Construct? standing, int standSeg, Vector3 gripUp, Vector3 faceUp = default, bool frame = false)
    {
        var feet = s.Position;
        if (frame && ride == null && standing != null && s.RideAir == 0 && FrameRideable(standing, standSeg, GravityFrames.UpAt(feet)))
        {
            // Into contraption space (ConstructRideMove.cs): boarding a moving construct matches its speed at once.
            var worldUp = GravityFrames.UpAt(feet);
            var v = SurfaceVel(standing, standSeg, feet);
            var rel = s.Velocity - v;
            if (v.LengthSquared() > 1f)
                rel = Vector3.Zero;
            var up = UpFor(standing, worldUp);
            standing.SegPose(standSeg, out var sq, out _); // (a face's up is its segment's: into the body's frame, the one ridden)
            if (gripUp != Vector3.Zero)
                up = Vector3.Normalize(Vector3.Transform(gripUp, sq));
            else if (faceUp != Vector3.Zero && Vector3.Dot(Vector3.Transform(faceUp, sq), up) < World.MinWalkNormalY)
                up = Vector3.Normalize(Vector3.Transform(faceUp, sq)); // (not a face that lies across the construct's up: the surface under the feet decides)
            s.Grounded = true;
            if (standing.Anchored && standing.MoveSeg(standSeg) == 0 && Vector3.Dot(Vector3.Normalize(Vector3.Transform(up, QuatOf(standing, 0))), worldUp) >= AnchoredLevel)
                return; // (the end of a tall frozen thing: its up is its long side, but this floor is level: the world's)
            Join(ref s, standing, standSeg, up, rel);
            return;
        }
        if (standing != null && gripUp == Vector3.Zero)
            standSeg = standing.MoveSeg(standSeg); // (welded pieces are one rigid piece with what they hang from: one frame, not one per piece)
        if (standing != null && Rideable(standing, standSeg) && (ride != null || s.RideAir == 0))
        {
            if (ride != standing || s.RideSeg != standSeg)
            {
                var v = SurfaceVel(standing, standSeg, feet);
                if (ride != null)
                    s.Velocity += SurfaceVel(ride, s.RideSeg, feet) - v; // (from one frame into another)
                else
                {
                    s.Velocity -= v;
                    if (v.X * v.X + v.Z * v.Z > 1f)
                    {
                        // Boarding a moving construct: matched at once, no slide off its back.
                        s.Velocity.X = 0;
                        s.Velocity.Z = 0;
                    }
                }
                s.RideBody = standing.Id;
                s.RideSeg = (byte)standSeg;
                s.RideClimb = 0;
                s.RideLadder = 0;
            }
            s.RideAir = 0;
            s.RideFree = 0;
            s.RideGripUp = gripUp;
            s.RideLocal = ToLocal(standing, standSeg, feet);
            s.RideWorld = feet;
            return;
        }
        if (ride == null)
        {
            if (frame && standing == null && !s.Grounded && s.RideAir == 0 && s.Canopy == 0 && Bodies is { } w)
                CatchInAir(w, ref s); // (back inside a moving construct mid-air: in its frame again)
            return;
        }
        if (standing != null || s.Grounded)
        {
            Leave(ref s, ride, momentum: true); // onto an anchored floor or the map's ground: off the frame, with its speed
            return;
        }
        s.RideGripUp = Vector3.Zero;
        if (s.RideAir < 255)
            s.RideAir++;
        if (InFrame(ride, ride.ToLocal(feet), Vector3.Transform(GravityFrames.UpAt(feet), Quaternion.Conjugate(ride.Rot))) || s.RideAir <= CoyoteTicks)
        {
            s.RideLocal = ToLocal(ride, s.RideSeg, feet);
            s.RideWorld = feet;
            return;
        }
        Leave(ref s, ride, momentum: true);
    }

    /// <summary>
    /// A player in the air, not in any frame, whose feet are inside a moving construct's bounds (a ship that turned back over
    /// someone who fell off it, a hold flown round a jumper): into its frame at once, with their velocity relative to it, so
    /// its hull meets them in its frame and not as a box sweeping through the world (<see cref="FrameAt"/>, its bounds with
    /// nothing round them: someone coming down onto a deck from above lands on it and is matched to it, boarding assist 1).
    /// </summary>
    private static void CatchInAir(ConstructWorld w, ref MoveState s)
    {
        var feet = s.Position;
        if (FrameAt(w, feet, null, 0f, 0f) is not { } f)
            return;
        var v = SurfaceVel(f, 0, feet);
        if (v.LengthSquared() < FreeSpeed * FreeSpeed)
            return;
        Join(ref s, f, 0, UpFor(f, GravityFrames.UpAt(feet)), s.Velocity - v);
        s.Grounded = false;
    }

    /// <summary>A grip face's up (an axis of the segment's frame) in a byte for the wire: 0 none, else 1 + axis * 2 (+1 negative).</summary>
    public static byte GripByte(Vector3 up)
    {
        for (var a = 0; a < 3; a++)
            if (up[a] != 0)
                return (byte)(1 + a * 2 + (up[a] < 0 ? 1 : 0));
        return 0;
    }

    public static Vector3 GripVec(byte b)
    {
        var v = Vector3.Zero;
        if (b is >= 1 and <= 6)
            v[(b - 1) / 2] = (b - 1) % 2 == 0 ? 1 : -1;
        return v;
    }

    /// <summary>The turn rate a joint chain adds to segment <paramref name="seg"/> (its hinges' and turntables', world axes).</summary>
    private static Vector3 SegSpin(Construct c, int seg)
    {
        var w = Vector3.Zero;
        for (var guard = 0; seg > 0 && seg <= c.JointCount && guard <= Construct.MaxJoints; guard++)
        {
            ref var j = ref c.Joints[seg - 1];
            if (j.Vel != 0 && !j.Slides)
            {
                c.WorldFrame(j.ParentSeg, out var q, out _);
                w += Vector3.Transform(j.Axis, q) * j.Vel;
            }
            seg = j.ParentSeg;
        }
        return w;
    }

    /// <summary>The whole turn rate of segment <paramref name="seg"/>'s frame (world axes): the body's and its joints'.</summary>
    public static Vector3 SurfaceSpin(Construct c, int seg) => c.MoveSpin + SegSpin(c, seg);

    /// <summary>The shortest turn taking unit vector <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static Quaternion TurnBetween(Vector3 from, Vector3 to)
    {
        var dot = Vector3.Dot(from, to);
        if (dot > 0.99999f)
            return Quaternion.Identity;
        var axis = Vector3.Cross(from, to);
        if (axis.LengthSquared() < 1e-10f)
            axis = MathF.Abs(from.X) < 0.9f ? Vector3.Cross(from, Vector3.UnitX) : Vector3.Cross(from, Vector3.UnitZ);
        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(Math.Clamp(dot, -1f, 1f)));
    }

    /// <summary>Starts a climb in a construct's frame from where the feet are to a world point on it, over <paramref name="ticks"/>.</summary>
    public static void StartClimb(ref MoveState s, Construct c, int seg, Vector3 to, int ticks, bool frame = false)
    {
        s.RideBody = c.Id;
        s.RideOn = frame ? (byte)c.MoveSeg(seg) : (byte)0; // (contraption space: in the body's frame, carried by what it climbs onto)
        if (frame)
            seg = 0;
        s.RideSeg = (byte)seg;
        s.RideLocal = ToLocal(c, seg, s.Position);
        s.RideClimbTo = ToLocal(c, seg, to);
        s.RideClimb = (byte)Math.Clamp(ticks, 1, 120); // (a vault or a grab-on takes half a second at most)
        s.RideLadder = 0; // (a ladder's climb sets its legs after this: ClimbLadder)
        s.RideAir = 0;
        s.RideFree = 0;
        s.RideGripUp = Vector3.Zero;
        s.RideWorld = s.Position;
        s.Velocity = Vector3.Zero;
        s.MantleTicks = 0;
        s.Stance = Stance.Stand;
        s.RideVel = Vector3.Zero;
        s.RideUp = frame ? UpFor(c, GravityFrames.UpAt(s.Position)) : Vector3.Zero;
        if (frame)
            s.RideUpW = Vector3.Normalize(Vector3.Transform(s.RideUp, QuatOf(c, seg)));
    }

    /// <summary>Ticks a vault or a pull-up of <paramref name="rise"/> metres takes.</summary>
    public static int ClimbTicks(float rise) => Math.Clamp((int)(6 + rise * 9), 6, 30);

    /// <summary>
    /// Boarding assist 3, Use near a construct's side (or a boarding part: a grab handle, a boarding ladder, a step plate):
    /// the nearest standable top of it within <see cref="GrabReach"/> across and <see cref="GrabRise"/> above the feet;
    /// the player is latched on in its frame and pulled up onto it (half a second or so). A boarding part's own top, or
    /// the top nearest it, is taken first. Returns null when it started, else why not.
    /// </summary>
    public static string? GrabOn(ref MoveState s, Construct c, int part, float height, float slack = 0, bool frame = false)
    {
        if (s.RideClimb > 0)
            return "already climbing";
        if (c.Dirty)
            c.Rebuild();
        var feet = s.Position;
        var prefer = part >= 0 && part < c.PartCount && c.DefOf(part).Boarding ? ConstructRender.PartCentre(c, part) : (Vector3?)null;
        var best = float.MaxValue;
        var bestSeg = 0;
        var bestAt = Vector3.Zero;
        var here = c.ToLocal(feet);
        var pad = new Vector3(GrabReach + GrabRise + 4f);
        var hits = Construct.PartScratch;
        var count = c.PartsInBox(here - pad, here + pad, hits);
        for (var ci = 0; ci < count; ci++)
        {
            var i = hits[ci];
            ref var p = ref c.Parts[i];
            if (p.Broken)
                continue;
            c.WorldFrame(p.Seg, out var q, out var t);
            var iq = Quaternion.Conjugate(q);
            var upLocal = Vector3.Transform(Vector3.UnitY, iq);
            for (var b = 0; b < p.D.SolidBoxes; b++)
            {
                c.BoxOf(i, b, out var centre, out var half);
                if (!TopFace(upLocal, out var ax, out var sign))
                    continue;
                var wide = 0;
                for (var a = 0; a < 3; a++)
                    if (a != ax && half[a] >= 0.1f)
                        wide++;
                if (wide < 2)
                    continue; // (a rail, a rung, a standoff: too small to stand on)
                // The point of the top face nearest the feet, a body's radius in from its edges where it is wide enough.
                var lf = Vector3.Transform(feet - t, iq);
                var top = lf;
                for (var a = 0; a < 3; a++)
                {
                    if (a == ax)
                        continue;
                    var inset = MathF.Min(World.BodyRadius + 0.05f, half[a]);
                    // (inset == half leaves lo and hi equal, and rounding can put lo a hair above hi: Math.Clamp throws
                    // on that, which crashed the game on F at a narrow part; such a face is a line, so take its centre.)
                    float lo = centre[a] - half[a] + inset, hi = centre[a] + half[a] - inset;
                    top[a] = lo <= hi ? Math.Clamp(lf[a], lo, hi) : centre[a]; // (SafeMath.Clamp does the same for other run-time bounds)
                }
                top[ax] = centre[ax] + sign * half[ax];
                var at = t + Vector3.Transform(top, q);
                var rise = at.Y - feet.Y;
                var across = new Vector2(at.X - feet.X, at.Z - feet.Z).Length();
                if (rise < -0.3f || rise > GrabRise || across > GrabReach + World.BodyRadius + 0.5f + slack)
                    continue;
                if (BlockedOn(c, i, at, height))
                    continue;
                var score = across + MathF.Max(0, rise) * 0.3f + (prefer is { } pf ? Vector3.Distance(at, pf) * 2f : 0);
                if (score < best)
                {
                    best = score;
                    bestSeg = p.Seg;
                    bestAt = at;
                }
            }
        }
        if (best == float.MaxValue)
            return "nothing to climb onto there";
        StartClimb(ref s, c, bestSeg, bestAt + new Vector3(0, 0.02f, 0), ClimbTicks(MathF.Max(0.5f, bestAt.Y - feet.Y)), frame);
        return null;
    }

    /// <summary>A ladder with an event door hung on it (a boarding ladder's foot, MinerParts) is climbed only with that door open.</summary>
    internal static bool StowedFoot(Construct c, int ladder)
    {
        for (var l = 0; l < c.LinkCount; l++)
        {
            ref var ln = ref c.Links[l];
            var other = ln.A == ladder ? ln.B : ln.B == ladder ? ln.A : -1;
            if (other >= 0 && c.DoorOf(other) is var k and >= 0 && c.Doors[k].Part == other && !ConstructDoors.TargetOpen(c, other))
                return true;
        }
        return false;
    }

    /// <summary>The box face nearest world up (its axis and side), when it is up enough to stand on (the walkable slope).</summary>
    public static bool TopFace(Vector3 upLocal, out int ax, out int sign)
    {
        ax = MathF.Abs(upLocal.X) > MathF.Abs(upLocal.Y) ? (MathF.Abs(upLocal.X) > MathF.Abs(upLocal.Z) ? 0 : 2) : (MathF.Abs(upLocal.Y) > MathF.Abs(upLocal.Z) ? 1 : 2);
        sign = upLocal[ax] > 0 ? 1 : -1;
        return MathF.Abs(upLocal[ax]) >= 0.7f;
    }

    /// <summary>
    /// A grip face under the feet (box frame): the face nearest world up, even nearly vertical (<see cref="GripUp"/>), with
    /// the feet over it and within a step below to <paramref name="above"/> above it along its up. The point on it and its up.
    /// </summary>
    public static bool GripAt(Vector3 lf, Vector3 centre, Vector3 half, Vector3 upLocal, float above, out Vector3 point, out Vector3 normal)
    {
        point = normal = Vector3.Zero;
        var best = float.MaxValue;
        for (var a = 0; a < 3; a++)
            for (var sign = -1; sign <= 1; sign += 2)
            {
                if (upLocal[a] * sign < GripUp)
                    continue; // (a face looking down, or nearly level with the horizon)
                var over = true;
                for (var b = 0; b < 3 && over; b++)
                    over = b == a || MathF.Abs(lf[b] - centre[b]) <= half[b] + 0.05f;
                if (!over)
                    continue;
                var face = centre[a] + sign * half[a];
                var dist = (lf[a] - face) * sign;
                if (dist > above || dist < -World.StepHeight || MathF.Abs(dist) >= best)
                    continue;
                best = MathF.Abs(dist); // (the face the feet are on, of the faces up enough)
                point = lf;
                point[a] = face;
                normal = Vector3.Zero;
                normal[a] = sign;
            }
        return best < float.MaxValue;
    }

    /// <summary>Would a body standing at <paramref name="feet"/> on part <paramref name="onPart"/> be inside another of the construct's solid boxes?</summary>
    public static bool BlockedOn(Construct c, int onPart, Vector3 feet, float height) => BlockedBy(c, onPart, feet, height) >= 0;

    /// <summary>Is a body (its middle <paramref name="mid"/> in the hulls' frame, <paramref name="up"/> its up there) within a body's radius of any of <paramref name="hulls"/> at its knees, middle or chest?</summary>
    private static bool InHulls(ConvexHull[] hulls, Vector3 mid, Vector3 up, float height)
    {
        var r = World.BodyRadius * 0.7f;
        foreach (var h in hulls)
            for (var k = -1; k <= 1; k++)
            {
                var pt = mid + up * (k * (height * 0.5f - 0.35f));
                var far = float.MinValue;
                for (var f = 0; f + 1 < h.FaceStart.Length && far < r; f++)
                    far = MathF.Max(far, Vector3.Dot(h.N[f], pt - h.V[h.FaceIdx[h.FaceStart[f]]]));
                if (far < r)
                    return true;
            }
        return false;
    }

    /// <summary>As <see cref="BlockedOn"/>: the part in the way, or -1.</summary>
    public static int BlockedBy(Construct c, int onPart, Vector3 feet, float height)
    {
        var mid = feet + new Vector3(0, height * 0.5f + 0.05f, 0);
        var here = c.ToLocal(mid);
        var pad = new Vector3(height + 1f);
        var hits = new int[Math.Min(c.PartCount, Construct.MaxParts)]; // (a body's check as a player climbs on: not every tick)
        var count = c.PartsInBox(here - pad, here + pad, hits);
        for (var ci = 0; ci < count; ci++)
        {
            var i = hits[ci];
            ref var p = ref c.Parts[i];
            if (p.Broken || (p.D.SkinOnly && p.D.Hulls is not { Length: > 0 } && c.MergeOf[i] == 0))
                continue; // (a design element a player never meets: its mass box only, as Construct.PlayerSolids)
            c.WorldFrame(p.Seg, out var q, out var t);
            var lp = Vector3.Transform(mid - t, Quaternion.Conjugate(q));
            var hullsTried = false;
            for (var b = 0; b < p.D.SolidBoxes; b++)
            {
                if (p.D.HullCovers is { } covers && b < covers.Length && covers[b] && p.D.Hulls is { Length: > 0 } hulls)
                {
                    // (a box its hulls stand for, a ship design's: the body meets the hulls, never the box round them, which fills the ship;
                    // the test is the part's whole hull set, so it is made once a part, at its first covered box)
                    if (hullsTried)
                        continue;
                    hullsTried = true;
                    if (InHulls(hulls, Vector3.Transform(lp - p.Pos, Quaternion.Conjugate(Rot24.Quat(p.Rot))), Rot24.Apply(Rot24.Inverse(p.Rot), Vector3.UnitY), height))
                        return i;
                    continue;
                }
                c.BoxOf(i, b, out var centre, out var half);
                var rel = Vector3.Abs(lp - centre);
                // (a body: radius across, half its height up and down; the floor it stands on is just below)
                if (rel.X < half.X + World.BodyRadius * 0.7f && rel.Z < half.Z + World.BodyRadius * 0.7f && rel.Y < half.Y + height * 0.45f
                    && !(i == onPart && rel.Y >= half.Y + height * 0.45f - 0.1f))
                    return i;
            }
        }
        return -1;
    }
}
