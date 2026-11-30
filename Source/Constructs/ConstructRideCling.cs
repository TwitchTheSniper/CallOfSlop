using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Clinging: a shell frame with <c>"surface": "any"</c> (the Spider; docs/sandbox/design/four-concepts/sections/03-spider-surface-walking.md)
/// walks on any face of a construct, floors, walls and ceilings, held there by its magnet feet against the pull it feels. It is
/// contraption space (ConstructRideMove.cs) with the grip rule on every face, decided by the frame, so no command bit is needed:
/// <list type="bullet">
/// <item>The pull is the rider's felt acceleration (<see cref="MoveState.RideFelt"/>, felt units, the segment's frame), which the server
/// sets every step for a clinging rider as a true vector: the deck's 1 g along the construct's own down (not the rider's), plus a burn
/// or a turn (<see cref="ShipGravity.SetRider"/>). So a ceiling costs grip, and a 5 g burn tears it off a forward wall.</item>
/// <item>Grip by what is under the feet (the part's material): steel 4 g, stone 1.5 g, glass, rubber or wood 0.4 g, less 15 % a lost leg.
/// While the part of the pull away from the face is under it, the feet hold (at least the mover's 1 g into the face); past it for
/// <see cref="TearTicks"/> ticks it is torn off and floats or falls with the pull.</item>
/// <item>Torn off, or jumped off: within <see cref="ShipGravity.BootsReach"/> of a face under its feet (and Jump not held) it is drawn
/// back to it; else it turns its feet to the pull, as a cat does, to land on whatever is below.</item>
/// <item>A face the walk runs into becomes the floor (concave); walking off an edge, it rolls round onto the face below the edge
/// (convex), or stops at the edge if there is none: it never walks off into space by accident.</item>
/// </list>
/// The state that decides a replay is <see cref="MoveState.Cling"/> (in the owner's snapshot) and RideFelt; the up changes are snapped
/// in the simulation and eased on screen (the camera's RideCamUp, SpiderRender's body). Nothing allocates.
/// </summary>
public static partial class ConstructRide
{
    /// <summary>Grip on each surface class (g), and the pace there.</summary>
    public const float GripSteel = 4f, GripStone = 1.5f, GripFriction = 0.4f;

    /// <summary>Ticks the pull must stay past the grip before the feet let go (RideFelt is filtered over 0.12 s already).</summary>
    public const int TearTicks = 3;

    /// <summary>Its pull back to a face within reach while torn off (mover units, m/s2): the magnets' field.</summary>
    public const float ClingPullBack = 9f;

    // MoveState.Cling: bit 0 torn off (floating free of its face), bits 2-3 the ticks the pull has been past the grip, bits 5-7
    // the legs lost (from its leg banks' wear: the server's, GameShellWear.cs).
    public const byte ClingTorn = 1, ClingCountMask = 0x0C, ClingLegsShift = 5;

    /// <summary>A part's surface class for the grip: 0 steel (and a design's skin and decks), 1 stone, 2 glass, rubber or wood.</summary>
    public static int SurfaceClass(ConstructPartDef d) => d.Material switch
    {
        "stone" or "concrete" or "ice" or "dirt" or "sand" or "iron ore" or "copper ore" or "gold ore" or "levite ore" => 1,
        "glass" or "rubber" or "wood" or "planks" or "cloth" or "laminate" => 2,
        _ => d.HasGlass && d.Material != "steel" ? 2 : 0,
    };

    private static float GripOf(int cls) => cls switch { 1 => GripStone, 2 => GripFriction, _ => GripSteel };

    private static float PaceOf(int cls) => cls switch { 1 => 0.7f, 2 => 0.6f, _ => 1f };

    /// <summary>Legs lost (0 to 6) as the state carries them.</summary>
    public static int LegsLost(in MoveState s) => s.Cling >> ClingLegsShift;

    /// <summary>Server: the legs a Spider's banks have lost (their wear at 85, 170 and 255 each: SpiderRender draws the same), into its state.</summary>
    public static void SetLegsLost(ref MoveState s, in ShellCond wear)
    {
        var lost = 0;
        foreach (var w in (ReadOnlySpan<ShellWork>)[ShellWork.LegL, ShellWork.LegR])
            lost += wear[(int)w] >= 255 ? 3 : wear[(int)w] >= 170 ? 2 : wear[(int)w] >= 85 ? 1 : 0;
        s.Cling = (byte)(s.Cling & ((1 << ClingLegsShift) - 1) | Math.Min(6, lost) << ClingLegsShift);
    }

    /// <summary>
    /// A clinging rider's pull this tick (after Gather): the gravity the frame step takes along its down, and a push for the rest; the
    /// pace and steering it keeps. Holds, tears off, draws back to a face or turns its feet to the pull.
    /// </summary>
    private static float ClingPull(ref MoveState s, Construct c, Vector3 up, ref float speed, ref float control, ref Buttons buttons, out Vector3 push)
    {
        push = Vector3.Zero;
        var m = SweptMover.Instance;
        // The pull felt (felt units, the segment's frame); before the server has said, the deck's 1 g along the rider's down.
        var pull = s.RideFeltOn ? s.RideFelt : -up * ShipGravity.G;
        var legs = LegsLost(s);
        var count = (s.Cling & ClingCountMask) >> 2;
        if (s.Grounded)
        {
            var cls = 0;
            if (m.FrameCast(s.RideLocal, s.Stance, up, -up, 0.1f, out _, out _, out var under) && under < _tags.Length && _tags[under].Body == c.Id && _tags[under].Part < c.PartCount)
                cls = SurfaceClass(c.Parts[_tags[under].Part].D);
            var grip = GripOf(cls) * (1f - 0.15f * legs) * ShipGravity.G;
            var away = Vector3.Dot(pull, up); // (positive: pulling it off the face)
            var into = MathF.Max(0f, -away);
            var along = (pull - up * Vector3.Dot(pull, up)).Length();
            if (away > grip)
            {
                count++;
                if (count >= TearTicks)
                {
                    // Torn off: the feet let go, and it goes with the pull.
                    s.Cling = (byte)(s.Cling & ~ClingCountMask | ClingTorn);
                    s.Grounded = false;
                    s.RideVel += pull / ShipGravity.FeltPerMover * World.TickDt;
                    buttons &= ~Buttons.Jump;
                    return 0f;
                }
            }
            else
                count = 0;
            s.Cling = (byte)(s.Cling & ~(ClingCountMask | ClingTorn) | count << 2);
            // Holding: no slide, at least the mover's 1 g into the face; slower on a wall or a ceiling (by the pull's own down), on a
            // poor surface, with legs lost, and as the pull along the face nears the grip.
            var wall = pull.LengthSquared() > 1f && Vector3.Dot(up, -Vector3.Normalize(pull)) < 0.7f;
            speed *= PaceOf(cls) * (1f - 0.1f * legs) * (wall ? ShellFrames.WallPaceOf(s.Frame) : 1f)
                * (1f - 0.7f * Math.Clamp((along - ShipGravity.G) / MathF.Max(1f, grip - ShipGravity.G), 0f, 1f));
            return MathF.Max(into / ShipGravity.FeltPerMover, World.Gravity * World.GravityScale);
        }
        // In the air (a jump, a fall, torn off): drawn back to a face within reach under the feet unless Jump is held.
        s.Cling = (byte)(s.Cling & ~ClingCountMask);
        control = 3f;
        if ((buttons & Buttons.Jump) == 0 && m.FrameCast(s.RideLocal, s.Stance, up, -up, ShipGravity.BootsReach, out _, out _, out var face) && face < _tags.Length && _tags[face].Body == c.Id)
        {
            var away = Vector3.Dot(pull, up);
            var cls = _tags[face].Part < c.PartCount ? SurfaceClass(c.Parts[_tags[face].Part].D) : 0;
            if (away <= GripOf(cls) * (1f - 0.15f * legs) * ShipGravity.G)
            {
                s.Cling = (byte)(s.Cling & ~ClingTorn);
                push = pull / ShipGravity.FeltPerMover - up * (Vector3.Dot(pull, up) / ShipGravity.FeltPerMover); // (the pull along the face still moves it)
                return MathF.Max(ClingPullBack, -away / ShipGravity.FeltPerMover); // (a hop off a floor comes down as fast as it would anyway)
            }
        }
        // Nothing to cling to: it falls with the pull, and turns its feet to it (a spider dropped lands on its feet).
        var pm = pull / ShipGravity.FeltPerMover;
        push = pm;
        if (pull.LengthSquared() > 0.25f && Vector3.Dot(up, -Vector3.Normalize(pull)) < 0.98f)
        {
            // (snapped here, eased on screen: RideCamUp, SpiderRender), turned about its middle: about its feet, a Spider torn off a
            // ceiling would turn its body up into the ceiling it just left and stick there
            var half = World.HeightOf(s.Stance) * 0.5f;
            var turned = Vector3.Normalize(-pull);
            s.RideLocal += up * half - turned * half;
            s.RideUp = turned;
        }
        return 0f;
    }

    /// <summary>
    /// A look about <paramref name="oldUp"/> carried onto <paramref name="newUp"/> (both in the same frame) as the body turned over an
    /// edge: turned with it, so a Spider walking up a wall onto the ceiling keeps walking away from the wall. Keeping the look's world
    /// direction instead (as a person's ride does) points it into the ceiling, and its yaw back at the wall it came from.
    /// </summary>
    public static Vector3 CarryLook(Vector3 oldUp, Vector3 newUp, Vector3 dir) =>
        oldUp.LengthSquared() < 1e-6f || newUp.LengthSquared() < 1e-6f ? dir : Vector3.Transform(dir, TurnBetween(Vector3.Normalize(oldUp), Vector3.Normalize(newUp)));

    /// <summary>A yaw about <paramref name="oldUp"/> (a rest frame's) as it is about <paramref name="newUp"/> after the turn over an edge.</summary>
    public static float CarryYaw(Vector3 oldUp, Vector3 newUp, float yaw)
    {
        var dir = Vector3.Transform(World.Forward(yaw, 0), TurnBetween(Vector3.UnitY, Vector3.Normalize(oldUp)));
        LookIn(TurnBetween(Vector3.UnitY, Vector3.Normalize(newUp)), CarryLook(oldUp, newUp, dir), out var y, out _);
        return y;
    }

    /// <summary>Is a contact's normal one of its shape's faces: a box's (not an edge's), or a skin triangle's own?</summary>
    private static bool ClingFace(int hit, Vector3 n)
    {
        var shapes = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(SweptMover.Instance.FrameShapes);
        if ((uint)hit >= (uint)shapes.Length)
            return false;
        ref readonly var sh = ref shapes[hit];
        if (sh.Type == ContactShape.TypeTriangle)
        {
            var tn = Vector3.Cross(sh.B - sh.A, sh.C - sh.A);
            return tn.LengthSquared() > 1e-12f && MathF.Abs(Vector3.Dot(n, Vector3.Normalize(tn))) > 0.995f;
        }
        return FaceNormal(hit, n);
    }

    /// <summary>Would a face of up <paramref name="n"/> hold a rider with pull <paramref name="pull"/> (felt, the segment's frame)?</summary>
    private static bool ClingHolds(in MoveState s, Construct c, int hit, Vector3 n)
    {
        var pull = s.RideFeltOn ? s.RideFelt : -s.RideUp * ShipGravity.G;
        var cls = hit < _tags.Length && _tags[hit].Body == c.Id && _tags[hit].Part < c.PartCount ? SurfaceClass(c.Parts[_tags[hit].Part].D) : 0;
        return Vector3.Dot(pull, n) <= GripOf(cls) * (1f - 0.15f * LegsLost(s)) * ShipGravity.G;
    }

    /// <summary>
    /// After a clinging rider's step that lost the footing while walking (not a jump): rolls round the edge onto the face below it, or,
    /// with no face there to hold, stops at the edge (back where it stood). True when it handled the step.
    /// </summary>
    private static bool ClingEdge(ref MoveState s, Construct c, Vector3 up, Vector3 wish, Vector3 before)
    {
        var dir = wish - up * Vector3.Dot(wish, up);
        if (dir.LengthSquared() < 1e-4f)
            return false;
        dir = Vector3.Normalize(dir);
        var m = SweptMover.Instance;
        // From just past the edge and below its face, back towards it: the face the edge drops away to.
        var r = World.BodyRadius;
        if (GroundPastEdge(s, c, up, dir, r))
            return false; // (the ground the world's is under the next step, a landed ship's ramp end: it steps off onto it, as a person does)
        var from = s.RideLocal + dir * (r + 0.06f) - up * MathF.Max(0.08f, World.BodyStep);
        if (m.FrameCast(from, s.Stance, up, -dir, r + 0.35f, out var n, out var point, out var hit) && Vector3.Dot(n, up) < 0.9f && Vector3.Dot(n, dir) > 0.3f
            && ClingFace(hit, n) && ClingHolds(s, c, hit, n))
        {
            s.RideUp = n; // (snapped here, eased on screen)
            s.RideLocal = point + n * 0.02f;
            s.RideVel = Vector3.Zero;
            s.Grounded = true;
            return true;
        }
        // Nothing to hold below the edge (a plate's thin edge, the end of a mast): it stops where it stood.
        s.RideLocal = before;
        s.RideVel = Vector3.Zero;
        s.Grounded = true;
        return true;
    }

    /// <summary>
    /// Is there the world's ground (terrain, a map's static floor) a step below the edge a clinging rider walks off, while it stands the
    /// world's way up? Gather holds the constructs' shapes alone, so without this a Spider walking down a landed ship's ramp rolled onto
    /// the ramp's end face, or stopped at its edge, instead of stepping onto the ground beside it.
    /// </summary>
    private static bool GroundPastEdge(in MoveState s, Construct c, Vector3 up, Vector3 dir, float r)
    {
        c.WorldFrame(s.RideSeg, out var q, out var t);
        var upW = Vector3.Normalize(Vector3.Transform(up, q));
        var at = t + Vector3.Transform(s.RideLocal + dir * (r + 0.06f), q);
        var worldUp = GravityFrames.UpAt(at);
        if (Vector3.Dot(upW, worldUp) < 0.7f)
            return false; // (on a wall or a ceiling: the edge is the construct's business)
        const float Above = 0.3f;
        var reach = Above + World.StepHeight + 0.2f;
        return World.Query.Raycast(at + worldUp * Above, -worldUp, reach, QueryFilter.All) < reach;
    }
}
