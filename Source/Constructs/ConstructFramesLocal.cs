using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The local solve (trial 8, Karl 2026-11-29: "small fixes, then local solve"): the loose bodies riding a ship out of the bubble
/// (<see cref="Construct.SpaceShip"/> != 0, posed from its flight after the step) are stepped as an island of their own in that
/// ship's coordinates, not in the world's. The hull stands still at the island's origin, the riders are put at their frame poses
/// (<see cref="Construct.FramePos"/>, <see cref="Construct.FrameRot"/>) with their motion through it, and the pull each one feels is
/// given in the ship's axes: the deck's (or a generator's), the ship's change of motion off its free fall (<see cref="Construct.FrameFree"/>),
/// and its turn (<see cref="Construct.FrameTurnPull"/>: Euler and centrifugal; Coriolis from the body's speed at the step). So the solver,
/// the contacts and sleep see small numbers (a 300 m hull: 0.02 mm grain wherever the ship is), no orbital speed and no ship
/// a tick's travel off its cargo; after the step the world copies are put back by the frame's pose, and the posed pass's carry
/// (<see cref="Carry"/>) places them by the ship's new pose.
/// <para>
/// An island is solved this way only when nothing outside it could touch it this tick: its riders are plain rigid bodies (no wheels,
/// feet, drives, flight parts, moving joints), none is held in a physics gun, by a lifter or nudged, none is tied by a coupling, a rope
/// or a beam, no moving segment of the hull (a door, a lift, a ramp) is by one, and no other body is within the hull's sphere but its
/// riders and what it carries (a docked craft, cargo in a frozen volume). The hull's joints don't feel what rests on them meanwhile. Any other island stays as before (option B: stepped in the world with the frame subtracted). Ships in the bubble are
/// all option B still. Nothing here allocates in a steady tick; the arrays grow once to the largest island list seen.
/// </para>
/// </summary>
public static partial class ConstructFrames
{
    /// <summary>Dev (the ride check's <c>--world-solve</c>): false steps every rider in the world, as before the local solve.</summary>
    public static bool LocalSolve = true;

    /// <summary>The last local step's islands and the riders stepped in them (the ride check, the F9 window).</summary>
    public static int LastLocalIslands, LastLocalRiders;

    /// <summary>Dev counts: riders whose frame truth was taken from the world (moved since the carry; moved between the step and the carry), and whose motion was.</summary>
    public static int RetookPose, RetookVel, RetookCarry;

    /// <summary>Dev: milliseconds the local solve took (its marking, its step), summed since a tool last cleared them.</summary>
    public static double MarkMs, StepMs;

    private static Construct[] _frames = new Construct[16];
    private static bool[] _good = new bool[16], _awake = new bool[16];
    private static int[] _islandAt = new int[17], _islandFill = new int[16];
    private static int _frameCount;

    private static readonly List<Construct> _local = new(64);
    private static int[] _isle0 = new int[64], _isle1 = new int[64], _isleOf = new int[64];
    // Each member's world state before the step (put back after, or the riders' read through it), and per rider what was written after.
    private static Vector3[] _sPos = new Vector3[64], _sRest = new Vector3[64], _sVel = new Vector3[64], _sSpin = new Vector3[64], _sPrev = new Vector3[64];
    private static Vector3[] _sG = new Vector3[64], _sFree = new Vector3[64], _sFv = new Vector3[64], _sFw = new Vector3[64];
    private static Quaternion[] _sRot = new Quaternion[64], _sPrevRot = new Quaternion[64];
    private static Vector3[] _wPos = new Vector3[64], _wVel = new Vector3[64], _wSpin = new Vector3[64];
    private static Quaternion[] _wRot = new Quaternion[64];
    private static Vector3[] _pPos = new Vector3[64]; // (each rider's frame pose before the step: the carry's last pose, for the host's blend)
    private static Quaternion[] _pRot = new Quaternion[64];
    // Each island's frame as it was in the step (world).
    private static Vector3[] _fPos = new Vector3[16];
    private static Quaternion[] _fRot = new Quaternion[16];
    private static readonly List<Construct> _nearIsland = new(32);

    /// <summary>May <paramref name="c"/> be stepped in its frame's island (a plain rigid body nothing outside holds)?</summary>
    private static bool LocalRider(Construct c) =>
        c.Framed && !c.FramePending && c.PartCount > 0 && c.GrabbedBy == 255 && c.HeldBy == 0 && c.NudgeBy == 255 && c.CarriedBy == 0
        && c.SpaceShip == 0 && !c.Cruise && !c.Anchored && c.MovingJoints == 0 && c.RecoilCount == 0 && !c.HasPowertrain
        && c.WheelCount + c.SpringCount + c.GearFootCount + c.LegCount + c.ThrusterCount + c.CellCount + c.RotorCount + c.SurfaceCount == 0;

    /// <summary>Is <paramref name="f"/> a frame whose riders may be solved in its island this tick (a ship out of the bubble, posed, here)?</summary>
    private static bool LocalFrame(Construct f) =>
        f.SpaceShip != 0 && f.SpaceAway == 0 && f.FrameRiders > 0 && f.PartCount > 0 && f.CarriedBy == 0 && f.Frame == 0 && !f.Anchored
        && f.NudgeBy == 255 && !f.LedgerCoast;

    /// <summary>The island of the frame <paramref name="b"/> belongs to this tick (the frame itself, what it carries, its riders), or -1.</summary>
    private static int IslandOf(ConstructWorld w, Construct b)
    {
        if (b.LocalIsland >= 0)
            return b.LocalIsland;
        if (b.Frame != 0 && b.LocalStep && w.Get(b.Frame) is { LocalIsland: >= 0 } f)
            return f.LocalIsland;
        if (b.CarriedBy != 0 && w.Get(b.CarriedBy) is { LocalIsland: >= 0 } c)
            return c.LocalIsland;
        return -1;
    }

    private static void MarkBad(ConstructWorld w, ushort id)
    {
        if (id == 0 || w.Get(id) is not { } b)
            return;
        if (b.LocalIsland >= 0)
            _good[b.LocalIsland] = false;
        else if (b.Frame != 0 && w.Get(b.Frame) is { LocalIsland: >= 0 } f)
            _good[f.LocalIsland] = false;
        else if (b.CarriedBy != 0 && w.Get(b.CarriedBy) is { LocalIsland: >= 0 } c)
            _good[c.LocalIsland] = false;
    }

    /// <summary>
    /// Server, before the world's physics: which riders of ships out of the bubble are stepped in their islands this tick
    /// (<see cref="Construct.LocalStep"/>, left out of the world's passes), and the island list. One pass over the bodies when no
    /// such ship has riders; else a few, and one broadphase query per island.
    /// </summary>
    public static void LocalMark(ConstructWorld w)
    {
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            Mark(w);
        }
        finally
        {
            MarkMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        }
    }

    private static void Mark(ConstructWorld w)
    {
        var bodies = w.Bodies;
        _frameCount = 0;
        _local.Clear();
        LastLocalIslands = LastLocalRiders = 0;
        for (var i = 0; i < bodies.Count; i++)
        {
            var c = bodies[i];
            c.LocalIsland = -1;
            c.LocalStep = false;
            if (!LocalSolve || !LocalFrame(c))
                continue;
            if (_frameCount == _frames.Length)
                Grow(ref _frames, ref _good, ref _awake, ref _islandAt, ref _islandFill, ref _fPos, ref _fRot);
            c.LocalIsland = _frameCount;
            _good[_frameCount] = true;
            _awake[_frameCount] = false;
            _frames[_frameCount++] = c;
        }
        if (_frameCount == 0)
            return;
        // The riders: any that isn't a plain body spoils its island; one awake makes it worth a step.
        for (var i = 0; i < bodies.Count; i++)
        {
            var c = bodies[i];
            if (c.Frame == 0 || w.Get(c.Frame) is not { LocalIsland: >= 0 } f)
                continue;
            var k = f.LocalIsland;
            if (!LocalRider(c) || f.MovingJoints > 0 && ConstructPhysics.JointMovesNear(f, c.WorldCom, c.Radius))
            {
                _good[k] = false; // (or a door, a lift, a ramp moving by it: that pushes it, and the island's hull stands still)
                continue;
            }
            if (!c.Asleep && !c.FrameFarSlept)
                _awake[k] = true;
        }
        // Anything tied across an island's edge: a coupling, a rope or a spring, a physics gun's beam on a mechanism.
        for (var k = 0; k < w.CouplingCount; k++)
        {
            MarkBad(w, w.Couplings[k].BodyA);
            MarkBad(w, w.Couplings[k].BodyB);
        }
        for (var k = 0; k < w.ConnectorCount; k++)
        {
            MarkBad(w, w.Connectors[k].A.Body);
            MarkBad(w, w.Connectors[k].B.Body);
        }
        for (var k = 0; k < w.BeamCount; k++)
            MarkBad(w, w.Beams[k].Body);
        // Anything else in reach of the hull (another ship, a piece not yet in the frame, a body coming aboard): the world's step, as before.
        for (var k = 0; k < _frameCount; k++)
        {
            if (!_good[k] || !_awake[k])
                continue;
            var f = _frames[k];
            var near = w.Near(f.WorldCom, f.Radius + ConstructRide.BoundsAbove + 1f, _nearIsland);
            for (var j = 0; j < near.Count && _good[k]; j++)
            {
                var b = near[j];
                if (b == f || b.PartCount == 0 || b.Frame == f.Id || b.CarriedBy == f.Id)
                    continue;
                var reach = f.Radius + b.Radius + ConstructRide.BoundsAbove + 1f; // (a rider stays in the frame a few metres past the hull's box: ConstructRide.InFrame)
                if (Vector3.DistanceSquared(b.WorldCom, f.WorldCom) <= reach * reach)
                    _good[k] = false;
            }
        }
        var islands = 0;
        for (var k = 0; k < _frameCount; k++)
        {
            if (!_good[k] || !_awake[k])
                _frames[k].LocalIsland = -1; // (stepped as before: option B)
            else
                islands++;
        }
        if (islands == 0)
            return;
        // The riders of the islands kept: out of the world's passes.
        for (var i = 0; i < bodies.Count; i++)
        {
            var c = bodies[i];
            if (c.Frame != 0 && w.Get(c.Frame) is { LocalIsland: >= 0 })
            {
                if (c.Dirty)
                    c.Rebuild(); // (its shape as it is now, while it is still where the world has it)
                c.LocalStep = true;
            }
        }
        // The list: each island's frame first, then what it carries and its riders, in list order (a counting sort).
        for (var k = 0; k < _frameCount; k++)
            _islandFill[k] = 0;
        for (var i = 0; i < bodies.Count; i++)
            if (IslandOf(w, bodies[i]) is var k and >= 0 && bodies[i] != _frames[k])
                _islandFill[k]++;
        var at = 0;
        for (var k = 0; k < _frameCount; k++)
        {
            _islandAt[k] = at;
            if (_frames[k].LocalIsland >= 0)
                at += 1 + _islandFill[k];
        }
        _islandAt[_frameCount] = at;
        while (_isle0.Length < at)
            GrowBodies();
        for (var i = 0; i < at; i++)
            _local.Add(null!);
        for (var k = 0; k < _frameCount; k++)
            _islandFill[k] = _islandAt[k] + 1;
        for (var i = 0; i < bodies.Count; i++)
        {
            var b = bodies[i];
            var k = IslandOf(w, b);
            if (k < 0)
                continue;
            var slot = b == _frames[k] ? _islandAt[k] : _islandFill[k]++;
            _local[slot] = b;
            _isleOf[slot] = k;
            _isle0[slot] = _islandAt[k];
            _isle1[slot] = _islandAt[k] + 1 + IslandSize(k);
        }
        LastLocalIslands = islands;
    }

    private static int IslandSize(int k)
    {
        var next = _islandAt[k];
        for (var j = k + 1; j <= _frameCount; j++)
            if (j == _frameCount || _frames[j].LocalIsland >= 0)
            {
                next = _islandAt[j];
                break;
            }
        return next - _islandAt[k] - 1;
    }

    /// <summary>
    /// Server, after the world's physics: steps the islands <see cref="LocalMark"/> chose, each in its frame's coordinates, and puts
    /// every member's world copies back: the frame and what it carries as they were, the riders by the frame's pose as it was in the
    /// step (the posed pass's carry then places them by its new one).
    /// </summary>
    public static void LocalStep(ConstructWorld w, IWorldQuery query, float dt)
    {
        var n = _local.Count;
        if (n == 0)
            return;
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            Step(w, query, dt, n);
        }
        finally
        {
            StepMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        }
    }

    private static void Step(ConstructWorld w, IWorldQuery query, float dt, int n)
    {
        var turnFelt = SpaceTimeSpeed <= 1; // (at a raised time speed a ship's change of motion isn't felt: FreeFall)
        for (var k = 0; k < _frameCount; k++)
            if (_frames[k].LocalIsland >= 0)
                (_fPos[k], _fRot[k]) = (_frames[k].Pos, _frames[k].Rot);
        // The riders' frame truth, taken from the world where something moved them since the carry (a tool, a blast, a push).
        for (var i = 0; i < n; i++)
        {
            var b = _local[i];
            Save(b, i);
            if (!b.LocalStep)
                continue;
            var f = _frames[_isleOf[i]];
            var expect = f.Pos + Vector3.Transform(b.FramePos, f.Rot);
            var expectRot = Quaternion.Normalize(f.Rot * b.FrameRot);
            var iq = Quaternion.Conjugate(f.Rot);
            if (b.Pos != expect || b.Rot != expectRot)
            {
                RetookPose++;
                b.FramePos = Vector3.Transform(b.Pos - f.Pos, iq);
                b.FrameRot = Quaternion.Normalize(iq * b.Rot);
            }
            var fv = f.PointVel(b.WorldCom);
            if (b.Vel != fv + Vector3.Transform(b.FrameVel, f.Rot) || b.AngVel != f.AngVel + Vector3.Transform(b.FrameSpin, f.Rot))
            {
                RetookVel++;
                b.FrameVel = Vector3.Transform(b.Vel - fv, iq);
                b.FrameSpin = Vector3.Transform(b.AngVel - f.AngVel, iq);
            }
            b.LocalSettles = ShipGravity.Mode != ShipGravityMode.Deck && ShipGravity.Settles(b, f); // (judged where people are: the world's)
        }
        // Into each frame's coordinates: the hull still at the origin, what it carries where it holds it, the riders at their frame poses.
        for (var i = 0; i < n; i++)
        {
            var b = _local[i];
            var k = _isleOf[i];
            var f = _frames[k];
            if (b == f)
            {
                (b.Pos, b.Rot, b.Vel, b.AngVel, b.PrevPos, b.PrevRot, b.PosRest) = (Vector3.Zero, Quaternion.Identity, Vector3.Zero, Vector3.Zero, Vector3.Zero, Quaternion.Identity, Vector3.Zero);
                continue;
            }
            if (!b.LocalStep)
            {
                if (b.CarriedBy == f.Id)
                    ConstructCargo.Follow(f, b); // (as the carry poses it from the carrier: exact, no world floats; its frame is first in the list)
                else
                    (b.Pos, b.Rot) = (Vector3.Transform(b.Pos - _fPos[k], Quaternion.Conjugate(_fRot[k])), Quaternion.Normalize(Quaternion.Conjugate(_fRot[k]) * b.Rot));
                (b.Vel, b.AngVel, b.PrevPos, b.PrevRot, b.PosRest) = (Vector3.Zero, Vector3.Zero, b.Pos, b.Rot, Vector3.Zero);
                continue;
            }
            var iq = Quaternion.Conjugate(_fRot[k]);
            (_pPos[i], _pRot[i]) = (b.FramePos, b.FrameRot);
            b.Pos = b.PrevPos = b.FramePos;
            b.Rot = b.PrevRot = b.FrameRot;
            b.PosRest = Vector3.Zero;
            (b.Vel, b.AngVel) = b.Asleep ? (Vector3.Zero, Vector3.Zero) : (b.FrameVel, b.FrameSpin);
            b.FrameG = Vector3.Transform(b.FrameG, iq);
            var free = Vector3.Transform(b.FrameFree + (turnFelt ? b.FrameTurnPull : Vector3.Zero), iq);
            if (turnFelt && !b.Asleep)
                free -= 2f * Vector3.Cross(Vector3.Transform(_sSpin[_islandAt[k]], iq), b.Vel); // (Coriolis: its speed through a turning frame; the frame's spin as saved, it is set still first)
            b.FrameFree = free;
            b.FrameV = b.FrameW = Vector3.Zero; // (the frame stands still here: what the solve, sleep and wake measure against)
        }
        ConstructPhysics.StepLocal(w, query, dt, _local, _isle0, _isle1);
        // Back to the world: the frames and what they carry as they were; the riders' truth taken, their world copies by the frame's pose.
        for (var i = 0; i < n; i++)
        {
            var b = _local[i];
            if (!b.LocalStep)
                Restore(b, i);
        }
        var riders = 0;
        for (var i = 0; i < n; i++)
        {
            var b = _local[i];
            if (!b.LocalStep)
                continue;
            riders++;
            var f = _frames[_isleOf[i]];
            b.FramePos = b.Pos;
            b.FrameRot = Quaternion.Normalize(b.Rot);
            (b.FrameVel, b.FrameSpin) = b.Asleep ? (Vector3.Zero, Vector3.Zero) : (b.Vel, b.AngVel);
            b.FrameDt = 0;
            b.FrameMove = Vector3.Zero;
            (b.FrameG, b.FrameFree, b.FrameV, b.FrameW) = (_sG[i], _sFree[i], _sFv[i], _sFw[i]);
            b.Rot = Quaternion.Normalize(f.Rot * b.FrameRot);
            b.Pos = f.Pos + Vector3.Transform(b.FramePos, f.Rot);
            b.PosRest = Vector3.Zero;
            b.Vel = f.PointVel(b.WorldCom) + Vector3.Transform(b.FrameVel, f.Rot);
            b.AngVel = f.AngVel + Vector3.Transform(b.FrameSpin, f.Rot);
            (b.PrevPos, b.PrevRot) = (_sPrev[i], _sPrevRot[i]);
            (_wPos[i], _wRot[i], _wVel[i], _wSpin[i]) = (b.Pos, b.Rot, b.Vel, b.AngVel);
            b.LocalSlot = i + 1;
            b.LocalStep = false;
        }
        for (var k = 0; k < _frameCount; k++)
            _frames[k].LocalIsland = -1;
        LastLocalRiders = riders;
    }

    /// <summary>
    /// The carry of a rider the local step stepped: its frame truth is the step's; a change to its world copies since (a tool, a blast,
    /// a push between the step and the carry) is taken into it, against the frame's pose in the step. Then the carry places it as one
    /// that wasn't stepped.
    /// </summary>
    private static void TakeLocal(Construct c, ref Vector3 lastPos, ref Quaternion lastRot)
    {
        var i = c.LocalSlot - 1;
        c.LocalSlot = 0;
        if ((uint)i >= (uint)_local.Count || !ReferenceEquals(_local[i], c))
            return;
        (lastPos, lastRot) = (_pPos[i], _pRot[i]); // (where it was in the frame before the step: the host blends from there)
        var k = _isleOf[i];
        var iq = Quaternion.Conjugate(_fRot[k]);
        if (c.Pos != _wPos[i] || c.Rot != _wRot[i])
        {
            RetookCarry++;
            c.FramePos = Vector3.Transform(c.Pos - _fPos[k], iq);
            c.FrameRot = Quaternion.Normalize(iq * c.Rot);
        }
        if (!c.Asleep && (c.Vel != _wVel[i] || c.AngVel != _wSpin[i]))
        {
            c.FrameVel += Vector3.Transform(c.Vel - _wVel[i], iq);
            c.FrameSpin += Vector3.Transform(c.AngVel - _wSpin[i], iq);
        }
    }

    /// <summary>The turn of a posed frame <paramref name="f"/> felt at <paramref name="at"/> (world axes, m/s2): its spin's change since <paramref name="w0"/> and its spin (the step adds Coriolis).</summary>
    private static Vector3 TurnPull(Construct f, Vector3 at, Vector3 w0)
    {
        var r = at - f.WorldCom;
        var w = f.AngVel;
        var a = -Vector3.Cross((w - w0) * World.TickRate, r) - Vector3.Cross(w, Vector3.Cross(w, r));
        var a2 = a.LengthSquared();
        return a2 > MaxTurnPull * MaxTurnPull ? a * (MaxTurnPull / MathF.Sqrt(a2)) : a; // (a pose set, not flown: not a turn anyone would feel)
    }

    /// <summary>The most a frame's turn is felt (m/s2): past it the pose was set, not flown.</summary>
    private const float MaxTurnPull = 100f;

    private static void Save(Construct b, int i)
    {
        (_sPos[i], _sRot[i], _sVel[i], _sSpin[i], _sPrev[i], _sPrevRot[i], _sRest[i]) = (b.Pos, b.Rot, b.Vel, b.AngVel, b.PrevPos, b.PrevRot, b.PosRest);
        (_sG[i], _sFree[i], _sFv[i], _sFw[i]) = (b.FrameG, b.FrameFree, b.FrameV, b.FrameW);
    }

    private static void Restore(Construct b, int i) =>
        (b.Pos, b.Rot, b.Vel, b.AngVel, b.PrevPos, b.PrevRot, b.PosRest) = (_sPos[i], _sRot[i], _sVel[i], _sSpin[i], _sPrev[i], _sPrevRot[i], _sRest[i]);

    private static void GrowBodies()
    {
        var m = _isle0.Length * 2;
        Array.Resize(ref _isle0, m);
        Array.Resize(ref _isle1, m);
        Array.Resize(ref _isleOf, m);
        Array.Resize(ref _sPos, m);
        Array.Resize(ref _sRest, m);
        Array.Resize(ref _sVel, m);
        Array.Resize(ref _sSpin, m);
        Array.Resize(ref _sPrev, m);
        Array.Resize(ref _sG, m);
        Array.Resize(ref _sFree, m);
        Array.Resize(ref _sFv, m);
        Array.Resize(ref _sFw, m);
        Array.Resize(ref _sRot, m);
        Array.Resize(ref _sPrevRot, m);
        Array.Resize(ref _wPos, m);
        Array.Resize(ref _wVel, m);
        Array.Resize(ref _wSpin, m);
        Array.Resize(ref _wRot, m);
        Array.Resize(ref _pPos, m);
        Array.Resize(ref _pRot, m);
    }

    private static void Grow(ref Construct[] frames, ref bool[] good, ref bool[] awake, ref int[] at, ref int[] fill, ref Vector3[] fPos, ref Quaternion[] fRot)
    {
        var m = frames.Length * 2;
        Array.Resize(ref frames, m);
        Array.Resize(ref good, m);
        Array.Resize(ref awake, m);
        Array.Resize(ref at, m + 1);
        Array.Resize(ref fill, m);
        Array.Resize(ref fPos, m);
        Array.Resize(ref fRot, m);
    }
}
