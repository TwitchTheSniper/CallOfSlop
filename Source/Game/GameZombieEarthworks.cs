using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Earthworks the zombies respect (terrain brief J, docs/sandbox/WILDS.md "Earthworks"). On a round world the zombies'
/// fields (CurvedFlow.cs) read dug ground as they read hills, and are laid again where it is dug or filled
/// (<see cref="DugNotes"/>); the crowd window is patched in place (HordeCrowd.Window.cs). What each type does at a
/// ditch, a bank or a pit goes by how it moves (<see cref="ZMoveOf"/>):
/// <list type="bullet">
/// <item>a walker (every type that neither climbs nor leaps) steps down at most 2 m and up no steeper than it walks a
/// slope: it stands at a deeper drop or a sheer face nearest its prey and waits (<see cref="FlowStep.Hold"/>); one that
/// falls or is pushed into a pit stays there, pressed against the side nearest its prey;</item>
/// <item>a wall climber scales a pit's side or a bank's face up to its type's height;</item>
/// <item>a pouncer leaps a trench up to 4.5 m across to ground about as high on the far side; a deep pit holds it as it
/// holds a walker.</item>
/// </list>
/// A fill that would bury a zombie lifts it onto the new ground if it is buried less than <see cref="BuryLift"/>, and kills
/// it (no kill, no points) if deeper (on a round world; on a flat map deeper is left alone). Server only; nothing new on the wire.
/// </summary>
public sealed partial class Game
{
    /// <summary>Where the ground was dug or filled lately (both sides: the server's ops and the ops a client applies).</summary>
    public readonly DugNotes DugNotes = new();

    /// <summary>A zombie buried deeper than this (m, over its feet) by a fill dies; less, it is lifted onto the fill.</summary>
    public const float BuryLift = 1.2f;

    /// <summary>Counts (log, check): holds at an edge, leaps over a trench, climbs the field asked for, zombies lifted and killed by fills.</summary>
    public int ZEdgeHolds, ZGapLeaps, ZFieldClimbs, ZFillLifted, ZFillKilled;

    /// <summary>Mover steps a zombie standing still at an edge skipped (check).</summary>
    public long ZHoldSkips;

    /// <summary>A zombie standing still at an edge is stepped by the mover one tick in this many.</summary>
    public const int HoldMoveEvery = 8;

    private readonly List<Zombie> _zBuried = new(64);

    /// <summary>How a zombie gets over the ground, by its type.</summary>
    public static ZMove ZMoveOf(Zombie z) => z.Crawler ? ZMove.Walk : z.Kind.ClimbHeight > 0 ? ZMove.Climb : z.Kind.PounceRange > 0 ? ZMove.Leap : ZMove.Walk;

    /// <summary>
    /// Server: a zombie whose field's next step is not a plain walk (<paramref name="to"/>: the cell over the edge). A
    /// barrier: it stands facing it (true). A leap: it leaps if it can (true), else stands. A climb: the climber is told to
    /// look for the wall's top, and walks on to it (false: the caller moves it).
    /// </summary>
    private bool ZEarthworksStep(Zombie z, FlowStep step, Vector3 to, double now)
    {
        switch (step)
        {
            case FlowStep.Climb:
                if (z.FieldClimbUntil < now)
                    ZFieldClimbs++;
                z.FieldClimbUntil = now + 0.6;
                return false;
            case FlowStep.Leap:
                if (TryLeapGap(z, to, now))
                    return true;
                break;
        }
        // At the edge: stand there facing the way it is sent (a dug barrier is no stuck spell: nothing to side-step round).
        HordeFrame.At = z.Position;
        if (now > z.EdgeHoldUntil)
            ZEdgeHolds++; // (a new stand, not each tick of one)
        z.EdgeHoldUntil = now + 0.5;
        var yaw = HordeFrame.Yaw(to - z.Position);
        if (z.Sim.Grounded && z.Sim.Velocity.LengthSquared() < 0.04f && (ServerTick + z.Id) % HoldMoveEvery != 0)
        {
            // Standing still at the edge: no mover step (a body on dug ground costs twice the mover's work, and a horde
            // waits at a ditch in hundreds). It turns to face; every few ticks it is stepped as usual, so ground dug or
            // pushed from under it is felt.
            z.Yaw = World.LerpAngle(z.Yaw, yaw, 0.15f);
            z.Sim.Velocity = Vector3.Zero;
            ZHoldSkips++;
        }
        else
            MoveZombie(z, yaw, false, false);
        z.StuckAt = now;
        z.StuckPos = z.Position;
        return true;
    }

    /// <summary>
    /// Server: a pouncer leaps over a trench to the ground at <paramref name="land"/> (its field found it: about as high as
    /// where it stands, within <see cref="CurvedFlow.LeapCells"/> cells): the pounce's arc (ZombieTypes.cs), landing there
    /// instead of beside its prey. False when it can't leap yet (in the air, a cooldown): it waits at the edge.
    /// </summary>
    private bool TryLeapGap(Zombie z, Vector3 land, double now)
    {
        var k = z.Kind;
        if (k.PounceRange <= 0 || now < z.PounceReadyAt || !z.Sim.Grounded || z.Crawler || z.Door >= 0)
            return false;
        HordeFrame.At = z.Position;
        var up = HordeFrame.Up;
        var to = land - z.Position;
        var flat = HordeFrame.Flat(to);
        if (flat < 0.5f || flat > CurvedFlow.LeapCells * CurvedFlow.Cell * 1.5f + 1f)
            return false;
        var rise = HordeFrame.Vert(to);
        var dir = HordeFrame.Level(to) / flat;
        var speed = MathF.Max(k.PounceSpeed, 6f);
        var t = flat / speed;
        var g = GravityFrames.Curved ? GravityFrames.GravityAt(z.Position).Length() : World.Gravity;
        var vy = Math.Clamp((rise + 0.6f + 0.5f * g * t * t) / t, 3f, 9f); // (over the lip: a little higher than the far side)
        z.Sim.Velocity = dir * speed + up * vy;
        z.PounceSpeedNow = speed;
        z.Sim.Grounded = false;
        z.Sim.Position += up * 0.05f;
        z.PounceYaw = z.Yaw = HordeFrame.Yaw(dir);
        z.PounceUntil = now + t + 0.6;
        z.PounceReadyAt = now + MathF.Min(k.PounceCooldown, 1.5f); // (a gap, not a lunge: it may leap at its prey soon after)
        z.StuckAt = now + 1;
        ZGapLeaps++;
        return true;
    }

    /// <summary>Server, before a fill (or a grade, a clean) is applied: the live zombies it would put ground on. True if any.</summary>
    private bool ZBuryBefore(IDigGround g, in DigOp op)
    {
        _zBuried.Clear();
        if (Horde.Count == 0)
            return false;
        var reach = op.Radius * 2 + 3f + (GroundShape.HasTo(op.Kind) ? Vector3.Distance(op.At, op.To) : 0);
        var mid = GroundShape.HasTo(op.Kind) ? (op.At + op.To) * 0.5f : op.At;
        foreach (var z in Horde)
        {
            if (z.State == ZState.Dead || Vector3.DistanceSquared(z.Position, mid) > reach * reach)
                continue;
            var up = GravityFrames.UpAt(z.Position);
            var head = z.Position + up * 1.7f;
            var min = Vector3.Min(z.Position, head) - new Vector3(0.35f);
            var max = Vector3.Max(z.Position, head) + new Vector3(0.35f);
            if (g.FillTouches(in op, min, max))
                _zBuried.Add(z);
        }
        return _zBuried.Count > 0;
    }

    /// <summary>Server, after the fill: each zombie it reached stands on the new ground if it is buried less than <see cref="BuryLift"/>, else dies there.</summary>
    private void ZBuryAfter()
    {
        var now = _zNow;
        foreach (var z in _zBuried)
        {
            if (z.State == ZState.Dead)
                continue;
            var feet = z.Position;
            var up = GravityFrames.UpAt(feet);
            Vector3 top;
            var round = World.Map.Planetoid != null;
            if (World.Map.Planetoid is { } pl)
                top = pl.GroundUnder(feet + up * 0.05f); // (inside the fill: its top; GroundBelow answers the span a point is in)
            else if (World.Map.Terrain is { } t)
                top = new Vector3(feet.X, MathF.Max(feet.Y, t.Sample(feet.X, feet.Z)), feet.Z);
            else
                continue;
            var depth = Vector3.Dot(top - feet, up);
            if (!(depth > 0.02f))
                continue;
            if (depth <= BuryLift)
            {
                z.Sim.Position = top + up * 0.03f;
                z.Sim.Velocity = Vector3.Zero;
                z.Sim.Grounded = true;
                z.PrevPos = z.Sim.Position;
                ZFillLifted++;
            }
            else if (round) // (a flat map's Sample answers the top over a tunnel: deep there may be a fill on its roof, so it kills only on a round world)
            {
                if (z.Grabbing)
                    ReleaseGrab(z, now);
                z.Health = 0;
                SetZState(z, ZState.Dead, now); // (buried: no kill, no points)
                ZFillKilled++;
            }
        }
        _zBuried.Clear();
    }
}
