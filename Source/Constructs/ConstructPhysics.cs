using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The construct physics step (server; the client only draws what it hears). Cheap and stable on purpose:
/// <list type="bullet">
/// <item>each construct is one rigid body (box inertia from its parts) integrated at the fixed 60 Hz tick;</item>
/// <item>against the world and each other: every solid piece of every part (ConstructCollider.cs: a tree per rigid group;
/// ConstructNarrow.cs: boxes and hulls with contact manifolds; ConstructPhysicsContacts.cs: the pairs), giving speculative
/// contacts solved with warm-started sequential impulses (friction included);</item>
/// <item>wheels are raycast wheels: a spring-damper along the suspension, side grip, drive and brakes, clamped to a
/// friction circle;</item>
/// <item>joints are angles (reduced coordinates), and the parts beyond them collide too, each joint's parts a rigid group
/// of their own, and every contact's impulse acts on the body and on each joint up its segment's chain at once
/// (generalised velocities: the body's six and one per joint). The motors and the joint limits are solved in the same
/// loop, so a blocked piece stops its joint: a passive hinge rests on the ground, a motor stalls at its strength or, if
/// it is strong enough, lifts or pushes its construct;</item>
/// <item>a body that stays still sleeps and costs nothing until something wakes it (an anchored one with joints too).</item>
/// </list>
/// Everything uses fixed arrays: no allocation per tick.
/// </summary>
/// <summary>A segment's recoil this tick (board item gr01): the shots' impulse added up, at the first shot's point, and the rest's moment about it.</summary>
public struct CRecoil
{
    public byte Seg;
    public Vector3 J, At, M; // N s (world), the point, N m s about At
}

public static partial class ConstructPhysics
{
    public const int Iterations = 6;
    public const int PushIterations = 3; // passes of the split impulse
    public const int JointIterations = 6; // more passes over the joints and the contacts on jointed constructs (the strength model: chains of actuators stay rigid)
    public const int MaxContacts = 16384; // (a few hundred awake bodies at once: board item cl01)
    public const float Slop = 0.002f; // (the overlap left alone: its depth across a block is how far each block of a stack may lean)
    public const float Beta = 0.25f;
    public const float MaxSpeed = 60f;
    public const float MaxFlightSpeed = 2000f; // high on a planetoid, where the air is thin: the limit there is MaxSpeed over the air's thickness, up to this
    public const float MaxSpin = 18f;
    public const float MaxJointSpin = 25f; // radians (or metres) a second: anything faster is clamped
    public const int SleepAfterTicks = 40;
    public const float StillSpeed2 = 0.02f; // (m/s or rad/s, squared) slower than this counts as still, for sleep
    public const float DirtGrip = 0.85f; // terrain (dirt) grips this much of hard ground, times a tyre's off-road grip
    public const float AirDrag = 0.006f; // a wheeled construct on the ground slows by this times its speed squared (m/s2): arcade air drag
    public const float SkidSlack = 0.004f; // how much of its sideways grip a track keeps while it skid steers on hub motors
    public const float AntiRoll = 0.7f; // 0: tyres push at the ground; 1: at the centre of mass's height (no roll at all)
    public const int MaxChain = 32768; // the joint chain entries of every contact on a segment, in all
    public const float PivotBeta = 0.3f; // a coupling's free pivot: the share of its error put right each tick
    public const float PivotMaxFix = 4f; // m/s at most to put it right (a coupling made apart pulls together, not snaps)
    public const float HitchClear = 0.7f;
    // The strength model (board item dev-sandbox-actuator-sizes-as01; MotorPrep): a motor holds rigidly up to its rating, then gives.
    public const float OverCap = 4f; // the most an overloaded motor pushes, times its rating (then it slips)
    public const float RefGain = 10f; // a second: how hard a motor pulls its joint back onto its reference (the speed it asks per unit behind)
    public const float YieldDamp = 20f; // a second: how fast an overloaded joint's speed away from its reference dies (damping the give)
    public const float ForceSmooth = 0.25f; // the share of this tick's load the shown load takes // coupled constructs' parts this near a hitch point don't collide with each other

    /// <summary>A motor's push and a joint's stops push the body back (milestone 3: a turret swung hard rocks a light buggy). The self-test turns it off to compare.</summary>
    public static bool JointReactions = true;

    public struct Contact
    {
        public short A, B; // body indices in the world's list (B -1: the static world)
        public Vector3 Point, Normal; // normal points from B into A
        public float Gap; // > 0: still apart by this much; < 0: overlapping
        public float Friction;
        public float Jn, Jt1, Jt2; // accumulated impulses
        public Vector3 T1, T2;
        public float MassN, MassT1, MassT2, Bias;
        public Vector3 RA, RB; // from each body's centre of mass
        public int UA, UB; // each side's joint chain in the chain arrays (start; the count is NA, NB)
        public byte NA, NB;
        public bool Bilateral; // a coupling's free pivot (milestone 3): pushes either way, no friction; Gap is the error along the normal
        public bool TwoPoints; // a coupling: B's point is PointB (each body's own hitch point)
        public bool Soft; // a spring (ConstructConnectors.cs): Bilateral, an implicit row: SoftK (N/m), SoftD (N s/m); Gamma is worked out in the Prepare
        public float SoftK, SoftD, Gamma;
        public float MaxJ; // a cylinder's row: Bilateral, its impulse held within this (0: no limit)
        public Vector3 PointB;
        public float Beam, Drive; // a physics gun's beam (ConstructFreeChain.cs): the most it pushes (impulse), and its speed as a bias
        public bool KinA, KinB; // pr02: a coupling's side held by a physics gun: it leads and the other side follows (its body takes none of the row's push)
        public Vector3 Surf; // cs03: B's surface velocity at the point beyond its body's motion (a driven wheel's tread), for the friction
        public bool Hit; // closing fast at the tick's start (WarmStart): a blow, not a load
        public float Bounce; // a wheel's bounciness: what it gives back of the speed it closes at
        public float Push, Jp; // split impulse: how fast this overlap is pushed out (below 0), and what has been spent on it. Moves the body, adds no speed
        public float Cap, Drag; // Cap above 0: the most this row may push (an impulse), Drag the most its friction may: the ground on a scoop (ConstructPhysicsContacts.cs, ScoopRows)
        public ulong Key; // identifies the contact from tick to tick (warm starting: ConstructPhysicsContacts.cs); 0: none
    }

    private static readonly Contact[] _contacts = new Contact[MaxContacts];
    private static bool _anyHeld; // this step: a body is held in a physics gun (HeldBoost runs)
    private static int _contactCount;
    // Per body this tick, by its index in the physics' list (the awake bodies and what they touch: board item cl01). The
    // arrays grow with the most bodies ever simulated at once (an allocation only when that grows), never per tick.
    private static Matrix4x4[] _invI = new Matrix4x4[64];
    private static bool[] _dyn = new bool[64]; // the body itself moves (free and awake)
    private static bool[] _jact = new bool[64]; // its joints move (awake, with joints)
    private static bool[] _jrows = new bool[64]; // its contacts take the joints' passes too (_jact, or a local island's frame whose joints would: ConstructFramesLocal.cs)
    private static Vector3[] _pushV = new Vector3[64], _pushW = new Vector3[64]; // the split impulse's motion this tick: moves the body out of an overlap, and leaves no speed behind
    private static float[] _struck = new float[64]; // this tick: the speed of the fastest body a contact pushed this one with (StruckKeep), 0: none past the limit

    // Joints this tick, by slot (_jBase[body index] + joint, the bodies' joints laid end to end: a capital body has up to 255 and most have none):
    // their world axis and pivot, inverse inertia, motor and limits.
    private const int FirstSlots = 1024;
    private static int[] _jBase = new int[65], _slotBody = new int[FirstSlots];
    private static Vector3[] _jAxis = new Vector3[FirstSlots], _jPivot = new Vector3[FirstSlots];
    private static Vector3[] _jCom = new Vector3[FirstSlots]; // what each joint carries: its centre, and how much (CoupleJoints)
    private static float[] _jMass = new float[FirstSlots];
    private static float[] _jVel0 = new float[FirstSlots], _jReacted = new float[FirstSlots]; // a joint's speed before this tick, and what its body has taken back of the change
    private static float[] _jInvI = new float[FirstSlots], _jWant = new float[FirstSlots], _jMotorMax = new float[FirstSlots];
    private static float[] _jLoB = new float[FirstSlots], _jHiB = new float[FirstSlots], _jP = new float[FirstSlots], _jLo = new float[FirstSlots], _jHi = new float[FirstSlots];
    private static float[] _jRating = new float[FirstSlots], _jSide = new float[FirstSlots]; // the strength model: this tick's rating (side load taken off), side load against what it takes
    private static float[] _jGamma = new float[FirstSlots], _jBias = new float[FirstSlots]; // a flexible joint's spring as a soft row (ConstructFlex.cs); 0: none
    private static int[] _active = new int[FirstSlots];
    private static int _activeCount;
    // A contact's joint chain: for each joint up its segment's chain, the velocity a unit of joint speed gives the point.
    private static readonly Vector3[] _chainU = new Vector3[MaxChain];
    private static readonly int[] _chainSlot = new int[MaxChain];
    private static int _chainCount;
    private static IList<Construct> _bodies = Array.Empty<Construct>();
    private static readonly List<Construct> _sim = new(256), _simNear = new(256);
    private static int _simStamp;
    /// <summary>Bodies the last step simulated (awake, and what they touch), and bodies in the world then (the self-test, the F9 window).</summary>
    public static int LastSimulated { get; private set; }
    public static int LastWorldBodies { get; private set; }
    private static ConstructWorld? _world;

    /// <summary>The bodies the last step ran on (kept per world while another is entered: WorldContext.cs).</summary>
    internal static ConstructWorld? LastWorld { get => _world; set => _world = value; }
    // Coupled pairs this tick (milestone 3): their parts near the hitch points don't collide with each other.
    private static readonly short[] _exA = new short[ConstructWorld.MaxCouplings], _exB = new short[ConstructWorld.MaxCouplings];
    private static readonly Vector3[] _exPa = new Vector3[ConstructWorld.MaxCouplings], _exPb = new Vector3[ConstructWorld.MaxCouplings];
    private static int _exCount;
    private static bool _exOn; // the pair being tested is coupled: skip points near
    private static Vector3 _exP0, _exP1;
    private static readonly ushort[] _exPartA = new ushort[ConstructWorld.MaxCouplings], _exPartB = new ushort[ConstructWorld.MaxCouplings];
    private static int _exPartI, _exPartJ; // (the hitch parts of the pair being tested: on its first body, on its second)

    public static int LastContacts => _contactCount;
    public static int LastRays { get; private set; }
    /// <summary>Of <see cref="LastContacts"/>, how many were on parts beyond joints.</summary>
    public static int LastJointContacts { get; private set; }

    public static float GravityAccel => World.Gravity * World.GravityScale;

    /// <summary>The far bodies' LOD (ConstructFar.cs): 0 every body (as always); 1 the near pass (every body but the far ones); 2 the far pass (the far
    /// bodies whose turn it is this tick, stepped by their rate's time, and what sleeps against them); 3 the local islands (the riders of ships out
    /// of the bubble, each island in its ship's coordinates: ConstructFramesLocal.cs). A rider of a local island (<see cref="Construct.LocalStep"/>)
    /// is in no other pass: a fixed obstacle there.</summary>
    public static int Pass;
    public static uint PassTick;

    private static bool InPass(Construct c) => c.LocalStep ? Pass == 3 : Pass switch
    {
        3 => false, // (the frame and what it carries: fixed obstacles in its island)
        1 => c.FarRate <= 1,
        2 => c.FarRate > 1 && PassTick % c.FarRate == 0, // (one phase for every far body: they meet each other, ropes and all, in the same step)
        _ => true,
    };

    /// <summary>One tick for every awake free body of <paramref name="world"/>, and the joints of every awake body.</summary>
    public static void Step(ConstructWorld world, IWorldQuery query, float dt)
    {
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var perf = Perf.Measure(PerfArea.CPhysList); // (the F9 window's rows under "Construct physics"; off, a bool test)
        var bodies = Pass == 3 ? _localList : SimList(world);
        if (Pass == 3)
            LastSimulated = bodies.Count;
        _bodies = bodies;
        if (Pass != 3 && query is PhysicsWorld { Planet: { Flora: not null } floraPlanet })
        {
            world.FloraClear.Update(world, floraPlanet); // (no trunks inside an anchored base: PlanetClearings.cs)
            floraPlanet.Flora!.Clear = world.FloraClear; // (and none for people, shots and zombies either)
        }
        FloraClear = world.FloraClear;
        _fellWorld = Pass != 3 && world.FellsLive ? world : null; // (trees a heavy body drives into fall: ConstructFelling.cs)
        Lap(0, ref t0);
        var n = bodies.Count;
        for (var i = 0; i < n; i++)
            if (bodies[i].Dirty)
            {
                var r0 = System.Diagnostics.Stopwatch.GetTimestamp();
                bodies[i].Rebuild(); // (before the joints are laid out: a rebuild can change them)
                ConstructSlowTick.Rebuilt(bodies[i], r0);
                if (Perf.On)
                    PerfBodies.Phys(bodies[i], r0);
            }
        if (Pass != 3)
            WakeAhead(world, n, dt);
        LayOutJoints(bodies, n);
        _contactCount = 0;
        _anyHeld = false;
        _chainCount = 0;
        _activeCount = 0;
        LastRays = 0;
        LastJointContacts = 0;
        _deckPushes = 0;
        var g = new Vector3(0, -GravityAccel, 0);
        _world = world; // (the held body's sweep skips what it is coupled to)
        _warm = WarmOf(world);
        _warmTick = Pass >= 2 ? world.WarmTick : ++world.WarmTick; // (one advance a real tick: the far pass steps in the near pass's tick, ConstructFar.cs)
        perf.Dispose();
        perf = Perf.Measure(PerfArea.CPhysBodies);
        for (var i = 0; i < n; i++)
        {
            var c = bodies[i];
            var bt = Perf.On ? System.Diagnostics.Stopwatch.GetTimestamp() : 0; // (the body's own share, for the F9 window's costliest bodies)
            if (c.Dirty)
                c.Rebuild();
            _ = c.Collider; // (made here, not when something first touches it mid-step)
            c.SimIndex = i;
            if (c.Cruise || (Pass != 0 || c.LocalStep) && !InPass(c))
            {
                // (a cruising ship, moved by its rail after the step (ConstructCruise.cs), or another pass's body that one of this pass's touches: met as a fixed obstacle where it is, never moved, timed or posed here: ConstructFar.cs)
                (_dyn[i], _jact[i], _invI[i]) = (false, false, default);
                _jrows[i] = Pass == 3 && !c.Asleep && c.MovingJoints > 0 && c.CarriedBy == 0; // (an island's frame: its cargo's contacts with it are solved as the world's step would, with its joints' passes)
                continue;
            }
            if (c.NudgeBy == 255) // (a nudged body's are set with its pose: ConstructNudge.cs)
            {
                c.PrevPos = c.Pos;
                c.PrevRot = c.Rot;
            }
            for (var j = 0; j < c.JointCount; j++)
                c.Joints[j].PrevAngle = c.Joints[j].Angle;
            if (c.GrabbedBy != 255)
                c.Wake(); // (held by a physics gun: never asleep, ConstructGrab.cs)
            if (c.Asleep && c.MovingJoints > 0)
                WakeCheck(c);
            _dyn[i] = !c.Anchored && !c.Asleep && c.CarriedBy == 0 && c.SpaceShip == 0 && c.NudgeBy == 255 && !c.FramePending; // (out of the bubble: posed by its space ship, GameSpaceLaunch.cs; cargo in a frozen volume rides kinematically: ConstructCargo.cs)
            _jact[i] = !c.Asleep && c.MovingJoints > 0 && c.CarriedBy == 0; // (freeform welds are rigid: their parts are hull points)
            if (_jact[i] && c.SpaceShip != 0 && JointsStill(c))
                _jact[i] = false; // (a ship out of the bubble is posed awake every tick (SpacePose): its doors and hinges are stepped only while one moves or is driven; F9 2026-11-29: ten moored Zero Day haulers at 0.05 ms a tick each)
            _jrows[i] = _jact[i];
            _invI[i] = _dyn[i] ? c.InvInertiaWorld() : default;
            var weight = g;
            if (_dyn[i])
            {
                if (c.Framed)
                {
                    // In a moving construct's frame (ConstructFrames.cs): the pull a player standing there feels (the deck's,
                    // a generator's), and in space the ship's own free fall, which its flight gives the ship too.
                    weight = c.FrameG;
                    c.Vel += weight * ((1 - c.AntiShare) * dt) + c.FrameFree * dt;
                }
                else
                {
                    weight = GravityFrames.Curved || GravityFrames.HookCount > 0 ? ConstructGravity.GravityFor(c, c.WorldCom) : g;
                    c.Vel += weight * ((1 - c.AntiShare) * dt); // (a planet: towards its centre, from where the body is; Anti-Grav takes its share off)
                }
                if (c.GrabbedBy != 255)
                {
                    _anyHeld = true;
                    if (c.Driven)
                    {
                        // (the gun wins: a driver's keys do nothing while it is held, so the wheels and thrusters don't fight the beam)
                        c.Throttle = c.SteerInput = c.Steer = c.LiftInput = c.RollInput = 0;
                        c.Brake = false;
                    }
                    var near = HeldNearOther(c, i, n);
                    ConstructGrab.Drive(c, dt, near); // (the physics gun's follow, after gravity: the contacts below still stop it)
                    if (near)
                        HeldSweep(c, i, n, dt);
                }
                if (c.HasPowertrain)
                    Powertrain(c, true, dt); // (the engine: gear, rpm, torque, each wheel's share; before the wheels use them)
                if (c.WheelCount > 0)
                    using (Perf.Measure(PerfArea.CPhysWheels))
                        Wheels(c, query, _invI[i], weight.Length(), weight.Length() * (1 - c.AntiShare), dt); // (the world's pull, and what is left of it after Anti-Grav)
                if (c.CellCount > 0)
                    using (Perf.Measure(PerfArea.CPhysFlight))
                        Lift(c, _invI[i], weight, dt); // (before the thrusters: the hover hold carries what the cells don't)
                if (c.SurfaceCount > 0 || c.RotorCount > 0)
                {
                    using var flightPerf = Perf.Measure(PerfArea.CPhysFlight);
                    if (c.CellCount == 0)
                        c.LiftNow = 0;
                    ConstructAero.Step(c, _invI[i], weight, dt); // (the wings: ConstructAero.cs)
                    c.LiftNow += MathF.Max(0, c.AeroLift);
                    ConstructRotor.Step(c, _invI[i], true, dt); // (after Powertrain: it takes this tick's rpm)
                }
                if (c.DragFaces != null)
                    ConstructAero.ShapeStep(c, dt); // (a design's drag by its shape, wings or none)
                if (c.ThrusterCount > 0)
                    using (Perf.Measure(PerfArea.CPhysFlight))
                        Thrusters(c, query, _invI[i], dt);
                if (c.GyroNow != Vector3.Zero)
                {
                    c.AngVel += Construct.Mul(_invI[i], c.GyroNow * dt); // (a Flight Stabilizer's gyro)
                    c.GyroNow = Vector3.Zero;
                }
                if (c.SpringCount > 0 || c.SpringRiders > 0 || c.SpringLanding != 0)
                    using (Perf.Measure(PerfArea.CPhysWheels))
                        SpringFeet(c, query, _invI[i], dt);
                if (c.GearFootCount > 0)
                    using (Perf.Measure(PerfArea.CPhysWheels))
                        GearFeet(c, query, _invI[i], dt); // (landing legs' springs: ConstructPhysicsGear.cs)
                if (c.ShoeCount > 0 && c.GrabbedBy == 255)
                    ConstructRigs.Step(c, query, _invI[i], weight, dt); // (a dragline's walking shoes: ConstructRigs.cs)
                if (c.ShaftRider && c.GrabbedBy == 255)
                    ConstructShaft.Step(world, c); // (a Skip or a Cage rides a shaft's guides: ConstructShaft.cs)
                if (c.LegCount > 0 && c.GrabbedBy == 255)
                {
                    using var legsPerf = Perf.Measure(PerfArea.CPhysWheels);
                    Walk(world, c, query, dt); // (the gait brain: ConstructWalk.cs)
                    ConstructNet.NoteFeet(c); // (which feet moved, for the poses: protocol 229)
                }
            }
            else if (EngineLive(c))
                Powertrain(c, false, dt); // (board item cs03: an anchored base's engine runs its wheels and its power take-off too)
            else
                c.ThrustShow = 0; // (asleep or anchored: nothing it pushes on)
            if (!_dyn[i] && c.RotorCount > 0 && !c.Asleep)
                ConstructRotor.Step(c, _invI[i], false, dt); // (anchored: it turns, and pushes nothing)
            if (_jact[i])
                JointPrep(c, i, dt);
            if (_dyn[i] && _jact[i] && c.GrabbedBy == 255) // (a held body is the beam's: it carries the arm's weight)
                ArmWeight(c, i, weight, dt); // (ConstructFreeChain.cs)
            if ((_dyn[i] || _jact[i]) && Pass != 3) // (an island meets nothing of the world's: ConstructFramesLocal.cs)
            {
                using var worldPerf = Perf.Measure(PerfArea.CPhysWorld);
                WorldCompound(c, (short)i, query, dt);
                if (world.Resources is { } forest)
                    TrunkContacts(c, (short)i, forest, dt); // (after JointPrep: the chains of the parts beyond a joint)
            }
            if (c.RecoilCount > 0)
                ApplyRecoils(c, i);
            if (bt != 0)
                PerfBodies.Phys(c, bt);
        }
        Lap(1, ref t0);
        perf.Dispose();
        perf = Perf.Measure(PerfArea.CPhysContacts);
        _world = world;
        FrameLead(n);
        ApplyDeckPushes(n, dt);
        if (Pass != 3)
            CouplingExclusions(world, n);
        else
            (_exCount, _exOn) = (0, false); // (nothing in an island is tied to anything: ConstructFramesLocal.LocalRider)
        AllocProfile.Mark("p: body contacts");
        BodyContacts(world, n, dt);
        AllocProfile.Mark("p: rows");
        if (Pass != 3)
        {
            CouplingRows(world, n, dt);
            ConnectorRows(world, n); // (ropes and springs: ConstructConnectors.cs)
            if (world.BeamCount > 0)
                BeamRows(world, n, dt); // (a physics gun on a piece of a mechanism: ConstructFreeChain.cs)
            PinRows(n);
        }
        Lap(2, ref t0);
        perf.Dispose();
        perf = Perf.Measure(PerfArea.CPhysSolve);
        AllocProfile.Mark("p: solve");
        Solve(dt);
        StruckKeep(n);
        Lap(3, ref t0);
        perf.Dispose();
        perf = Perf.Measure(PerfArea.CPhysIntegrate);
        AllocProfile.Mark("p: integrate");
        if (_anyHeld)
            HeldBoost(bodies, n, dt); // (the physics gun's speed build-up in flight: ConstructGrab.FlightBoost)
        if (Pass != 3)
            ConnectorLoads(world, dt);
        WarmStore();
        SleepTogether();
        FrameGround();
        var framed = 0;
        for (var i = 0; i < n; i++)
        {
            var c = bodies[i];
            if (_dyn[i] && c.Framed && _world?.Get(c.Frame) is { } f)
            {
                // (in a moving frame: integrated after every frame is, against the frame's motion as the solve met it and as it is
                // after its own step: ConstructFrames.cs)
                c.FrameV = f.PointVel(c.WorldCom);
                c.FrameW = f.AngVel;
                framed++;
            }
        }
        for (var i = 0; i < n; i++)
        {
            var c = bodies[i];
            if (framed > 0 && _dyn[i] && c.Framed && _world?.Get(c.Frame) != null)
                continue;
            if (_dyn[i])
                Integrate(c, i, dt);
            if (_jact[i])
                IntegrateJoints(c, i, dt);
            if (_dyn[i] || _jact[i])
                Sleep(c);
        }
        for (var i = 0; i < n && framed > 0; i++)
        {
            var c = bodies[i];
            if (!_dyn[i] || !c.Framed || _world?.Get(c.Frame) is not { } f)
                continue;
            framed--;
            IntegrateFramed(c, f, i, dt);
            if (_jact[i])
                IntegrateJoints(c, i, dt);
            Sleep(c);
        }
        Lap(4, ref t0);
        perf.Dispose();
    }

    private static List<Construct> _localList = new();
    private static int[] _localIsle0 = [], _localIsle1 = [];

    /// <summary>
    /// The local islands' step (ConstructFramesLocal.cs): <paramref name="list"/> holds each island's frame, what it carries and its riders,
    /// already in the frame's coordinates; each member meets only its island's (<paramref name="isle0"/> to <paramref name="isle1"/> in the list),
    /// nothing of the world's, and only the riders move.
    /// </summary>
    internal static void StepLocal(ConstructWorld world, IWorldQuery query, float dt, List<Construct> list, int[] isle0, int[] isle1)
    {
        var was = Pass;
        var simulated = LastSimulated;
        (_localList, _localIsle0, _localIsle1) = (list, isle0, isle1);
        try
        {
            Pass = 3;
            Step(world, query, dt);
        }
        finally
        {
            Pass = was;
            LastSimulated = simulated; // (the world's count stays what the slow-tick log and F9 read; the islands' riders: ConstructFrames.LastLocalRiders)
        }
    }

    /// <summary>Dev (BattleCheck --nuke): this tick's body-to-body contacts, overlap at least <paramref name="deep"/> m, by pair names.</summary>
    public static void DevContacts(Dictionary<string, (int n, float worst, float jn)> into, float deep)
    {
        for (var k = 0; k < _contactCount; k++)
        {
            ref var ct = ref _contacts[k];
            if (ct.Bilateral || ct.Soft || ct.Beam > 0 || ct.A < 0)
                continue;
            var a = _bodies[ct.A].DefOf(0).Name;
            var b = ct.B < 0 ? "ground" : _bodies[ct.B].DefOf(0).Name;
            var key = string.CompareOrdinal(a, b) < 0 ? a + " / " + b : b + " / " + a;
            var deepNow = -ct.Gap >= deep;
            var e = into.GetValueOrDefault(key);
            into[key] = (e.n + (deepNow ? 1 : 0), MathF.Max(e.worst, -ct.Gap), e.jn + ct.Jn);
        }
    }

    /// <summary>Dev (DesignCheck --lift-ride --lift-trace): this tick's contacts that push on <paramref name="c"/>: the other body (null: the map), the point, the normal into <paramref name="c"/>, the gap and the impulse.</summary>
    public static void DevContactsOf(Construct c, List<(Construct? Other, Vector3 At, Vector3 N, float Gap, float Jn)> into)
    {
        for (var k = 0; k < _contactCount; k++)
        {
            ref var ct = ref _contacts[k];
            if (ct.Bilateral || ct.Soft || ct.Beam > 0 || ct.A < 0)
                continue;
            if (ReferenceEquals(_bodies[ct.A], c))
                into.Add((ct.B < 0 ? null : _bodies[ct.B], ct.Point, ct.Normal, ct.Gap, ct.Jn));
            else if (ct.B >= 0 && ReferenceEquals(_bodies[ct.B], c))
                into.Add((_bodies[ct.A], ct.Point, -ct.Normal, ct.Gap, ct.Jn));
        }
    }

    /// <summary>Where the physics' time goes (ms in all; a tool reads and clears it): the list, each body's forces and ground, the contacts between bodies, the solver, the rest.</summary>
    public static readonly double[] PartMs = new double[5];

    private static void Lap(int k, ref long t0)
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        PartMs[k] += (now - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        t0 = now;
    }

    /// <summary>
    /// The bodies this tick simulates, in world list order. A small world: every body (as always). A big one (board item
    /// cl01): the awake ones (free and moving, or with moving joints), the sleeping ones a joint motor may wake, the held
    /// and the changed ones, and everything those touch (the broadphase) or are coupled to, so a sleeping body costs nothing.
    /// </summary>
    /// <summary>
    /// After the solve, when a body is held: a contact that pushed on a held body (or nearly touches it) marks it touched,
    /// then each held body's flight boost steps (<see cref="ConstructGrab.FlightBoost"/>). No allocation; one pass over this
    /// tick's contacts.
    /// </summary>
    private static void HeldBoost(List<Construct> bodies, int n, float dt)
    {
        for (var k = 0; k < _contactCount; k++)
        {
            ref var ct = ref _contacts[k];
            if (ct.Bilateral || ct.Soft || ct.Beam > 0 || ct.Jn <= 0 && ct.Gap > ConstructGrab.FlightTouchGap)
                continue; // (a coupling, a spring or the beam's own row isn't the piece meeting something)
            if (ct.A >= 0 && ct.A < n && bodies[ct.A].GrabbedBy != 255)
                bodies[ct.A].GrabTouch = true;
            if (ct.B >= 0 && ct.B < n && bodies[ct.B].GrabbedBy != 255)
                bodies[ct.B].GrabTouch = true;
        }
        for (var i = 0; i < n; i++)
        {
            var c = bodies[i];
            if (c.GrabbedBy == 255)
                continue;
            ConstructGrab.FlightBoost(c, dt);
            c.GrabTouch = false;
        }
    }

    private static List<Construct> SimList(ConstructWorld world)
    {
        var bodies = world.Bodies;
        _sim.Clear();
        LastWorldBodies = bodies.Count;
        if (!world.UseGrid)
        {
            _sim.AddRange(bodies); // (a far pass too: the other pass's bodies are fixed obstacles in it; so are a local island's riders)
            LastSimulated = _sim.Count;
            return _sim;
        }
        var stamp = ++_simStamp;
        // The active ones first (into _sim for now), then what they touch and are coupled to.
        for (var i = 0; i < bodies.Count; i++)
        {
            var c = bodies[i];
            if ((Pass != 0 || c.LocalStep) && !InPass(c))
                continue; // (the far bodies' LOD: ConstructFar.cs; a local island's riders: ConstructFramesLocal.cs)
            if (c.Asleep && c.MovingJoints > 0)
                WakeCheck(c); // (asks a motor to move? then it wakes and steps; else it costs this test alone)
            var moving = !c.Cruise && (!c.Asleep && !c.OnRail && c.CarriedBy == 0 && (!c.Anchored || c.MovingJoints > 0 || c.RotorLive) || EngineLive(c) || BeltMoving(c)); // (a cruising ship is moved by its rail: ConstructCruise.cs; cs03: an anchored base with its engine running stays in the list, and so does what sits on its wheels)
            if (moving || c.GrabbedBy != 255 || c.NudgeBy != 255 || c.Dirty)
            {
                c.SimMark = stamp;
                c.OnRail = false; // (stepped here: the physics' again, ConstructRails.cs)
                ConstructCruise.End(c); // (a cruising ship changed or taken in hand: the same, ConstructCruise.cs)
                _sim.Add(c);
            }
        }
        var active = _sim.Count;
        for (var k = 0; k < active; k++)
        {
            var a = _sim[k];
            if (a.Dirty)
                a.Rebuild(); // (its sphere as it is now)
            var travel = ConstructWorld.StepTravel(a); // (a fast body reaches what it will meet this step: GridMargin alone held to 72 m/s)
            var near = world.Near(a.WorldCom, a.Radius + travel, _simNear);
            for (var j = 0; j < near.Count; j++)
            {
                var b = near[j];
                if (b.SimMark == stamp)
                    continue; // (another pass's body joins as a fixed obstacle: a far ship still lands on an anchored pad and meets a near one)
                var reach = a.Radius + b.Radius + ConstructWorld.GridMargin + travel + ConstructWorld.StepTravel(b);
                if (Vector3.DistanceSquared(a.WorldCom, b.WorldCom) > reach * reach)
                    continue;
                b.SimMark = stamp;
                if (Pass == 0 || InPass(b))
                {
                    ConstructCruise.End(b);
                    b.OnRail = false; // (something it may meet: the physics' again, from its true pose and speed, ConstructRails.cs; another pass's body is a fixed obstacle here, not stepped, so it stays on its rail)
                }
            }
        }
        for (var k = 0; k < world.CouplingCount; k++)
        {
            ref var cp = ref world.Couplings[k];
            if (world.Get(cp.BodyA) is { } a && world.Get(cp.BodyB) is { } b && (a.SimMark == stamp) != (b.SimMark == stamp) && (Pass == 0 || InPass(a) && InPass(b)))
            {
                a.SimMark = b.SimMark = stamp;
                a.OnRail = b.OnRail = false; // (both in this pass: stepped here)
                ConstructCruise.End(a);
                ConstructCruise.End(b);
            }
        }
        MarkConnectors(world, stamp);
        // In list order, so every run steps the same bodies the same way.
        _sim.Clear();
        for (var i = 0; i < bodies.Count && _sim.Count < short.MaxValue - 1; i++)
            if (bodies[i].SimMark == stamp)
                _sim.Add(bodies[i]);
        LastSimulated = _sim.Count;
        return _sim;
    }

    /// <summary>
    /// After the solve: each body a contact pushed against a body moving past <see cref="MaxSpeed"/> may keep, this tick, up to that body's
    /// speed (<see cref="Integrate"/>, by <see cref="Construct.SpeedKept"/>, so it slows from there as a piece off a fast ship does). The air's
    /// limit had cut a box the New Horizon struck at 600 m/s to 60 m/s in the same tick, and the ship ran on through it (2026-11-29,
    /// --tunnel-check). One pass over this tick's contacts.
    /// </summary>
    private static void StruckKeep(int n)
    {
        Array.Clear(_struck, 0, n);
        for (var k = 0; k < _contactCount; k++)
        {
            ref var ct = ref _contacts[k];
            if (ct.B < 0 || ct.Jn <= 0 || ct.Bilateral || ct.Soft || ct.Beam > 0 || ct.A >= n || ct.B >= n)
                continue; // (the world, a row that didn't push, or a coupling, a spring or a beam: not a blow)
            var va = _bodies[ct.A].Vel.LengthSquared();
            var vb = _bodies[ct.B].Vel.LengthSquared();
            if (va <= MaxSpeed * MaxSpeed && vb <= MaxSpeed * MaxSpeed)
                continue;
            var fast = MathF.Sqrt(MathF.Max(va, vb));
            _struck[ct.A] = MathF.Max(_struck[ct.A], fast);
            _struck[ct.B] = MathF.Max(_struck[ct.B], fast);
        }
    }

    /// <summary>Metres a second a body must close on a sleeping one for <see cref="WakeAhead"/> to wake it before the step.</summary>
    private const float WakeAheadSpeed = 8f;

    /// <summary>
    /// Before the step: a free sleeping body that a body closing on it fast may meet this step is woken now, so the solve moves it.
    /// Asleep it is a fixed thing in this step's solve and wakes only after the first touch, which did little at walking pace, but
    /// the New Horizon at 300 m/s stopped dead (300 to 7 m/s) on a 1 m box asleep on the ground, as on a wall (2026-11-29,
    /// --tunnel-check). Only bodies at <see cref="WakeAheadSpeed"/> or more look, one broadphase query each.
    /// </summary>
    private static void WakeAhead(ConstructWorld world, int n, float dt)
    {
        var bodies = _bodies;
        var grid = world.UseGrid;
        for (var i = 0; i < n; i++)
            bodies[i].SimIndex = i; // (as the step sets them next: the grid's answers are matched to this tick's list by it)
        for (var i = 0; i < n; i++)
        {
            var a = bodies[i];
            if (a.Asleep || a.Vel.LengthSquared() < WakeAheadSpeed * WakeAheadSpeed || a.FramePending || (Pass != 0 || a.LocalStep) && !InPass(a))
                continue;
            var others = grid ? world.Near(a.WorldCom, a.Radius + ConstructWorld.StepTravel(a), _simNear) : null; // (in any order: it only wakes)
            var m = others?.Count ?? n;
            for (var oj = 0; oj < m; oj++)
            {
                var b = others != null ? others[oj] : bodies[oj];
                if (others != null && !((uint)b.SimIndex < (uint)n && ReferenceEquals(bodies[b.SimIndex], b)))
                    continue; // (not in this tick's list: another pass's, or out of reach of everything moving)
                if (!b.Asleep || b.Anchored || ReferenceEquals(a, b) || b.CarriedBy != 0 || b.LocalStep || b.FramePending || a.CarriedBy == b.Id
                    || a.HeldBy == b.Id || b.HeldBy == a.Id || a.HeldNear == b.Id || b.HeldNear == a.Id || a.Frame == b.Id || b.Frame == a.Id)
                    continue; // (what it carries or holds, what carries it, and what rides it in its frame (moved with it: ConstructFrames.Carry) are never met so)
                var close = (a.Vel - b.Vel).Length();
                if (close < WakeAheadSpeed)
                    continue; // (sleeping in the same moving frame, at its speed: nothing closes)
                var reach = a.Radius + b.Radius + close * dt;
                if (Vector3.DistanceSquared(a.WorldCom, b.WorldCom) <= reach * reach && BoxesMeet(a, b, close * dt + Skin) && !BoxesMeet(a, b, Skin))
                    b.Wake(); // (only coming at it: boxes that meet already (a buggy driven over a parked ship's deck) are left to the contacts, or the ship never sleeps)
            }
        }
    }

    /// <summary>The bodies of this tick's list that may touch <paramref name="a"/> (the broadphase), in list order.</summary>
    private static List<Construct> NearInSim(ConstructWorld world, Construct a, int n)
    {
        var near = world.Near(a.WorldCom, a.Radius + ConstructWorld.StepTravel(a), _simNear); // (its own travel this step, and the grid has each other's: met at any closing speed)
        var m = 0;
        for (var k = 0; k < near.Count; k++)
        {
            var b = near[k];
            if ((uint)b.SimIndex < (uint)n && ReferenceEquals(_bodies[b.SimIndex], b))
                near[m++] = b;
        }
        near.RemoveRange(m, near.Count - m);
        for (var k = 1; k < near.Count; k++)
        {
            // (insertion sort by list index: a handful of neighbours)
            var b = near[k];
            var j = k - 1;
            while (j >= 0 && near[j].SimIndex > b.SimIndex)
            {
                near[j + 1] = near[j];
                j--;
            }
            near[j + 1] = b;
        }
        return near;
    }

    /// <summary>The per-body arrays hold <paramref name="n"/> bodies (they grow only when more bodies than ever are simulated at once).</summary>
    private static void Grow(int n)
    {
        if (n <= _dyn.Length)
            return;
        var size = Math.Max(n, _dyn.Length * 2);
        Array.Resize(ref _invI, size);
        Array.Resize(ref _dyn, size);
        Array.Resize(ref _jact, size);
        Array.Resize(ref _jrows, size);
        Array.Resize(ref _pushV, size);
        Array.Resize(ref _pushW, size);
        Array.Resize(ref _struck, size);
        Array.Resize(ref _jBase, size + 1);
    }

    /// <summary>Lays out the bodies' joints and segments for this tick (the arrays grow only when more joints than ever are simulated at once).</summary>
    private static void LayOutJoints(List<Construct> bodies, int n)
    {
        Grow(n);
        var j = 0;
        for (var i = 0; i < n; i++)
        {
            _jBase[i] = j;
            j += bodies[i].JointCount;
        }
        _jBase[n] = j;
        if (j > _jAxis.Length)
            GrowSlots(j);
        for (var i = 0; i < n; i++)
            for (var k = _jBase[i]; k < _jBase[i + 1]; k++)
                _slotBody[k] = i;
    }

    private static void GrowSlots(int need)
    {
        var slots = Math.Max(need, _jAxis.Length * 2);
        Array.Resize(ref _slotBody, slots);
        Array.Resize(ref _jAxis, slots);
        Array.Resize(ref _jPivot, slots);
        Array.Resize(ref _jCom, slots);
        Array.Resize(ref _jMass, slots);
        Array.Resize(ref _jVel0, slots);
        Array.Resize(ref _jReacted, slots);
        Array.Resize(ref _jInvI, slots);
        Array.Resize(ref _jWant, slots);
        Array.Resize(ref _jMotorMax, slots);
        Array.Resize(ref _jGamma, slots);
        Array.Resize(ref _jBias, slots);
        Array.Resize(ref _jLoB, slots);
        Array.Resize(ref _jHiB, slots);
        Array.Resize(ref _jP, slots);
        Array.Resize(ref _jLo, slots);
        Array.Resize(ref _jHi, slots);
        Array.Resize(ref _jRating, slots);
        Array.Resize(ref _jSide, slots);
        Array.Resize(ref _active, slots);
    }

    /// <summary>Is another body close enough that the held body's next step could carry it into (or through) it? (Body contacts find overlap, not a sweep: ConstructGrab.NearStep.)</summary>
    internal static bool HeldNearOther(Construct c, int self, int n)
    {
        for (var j = 0; j < n; j++)
        {
            if (j == self)
                continue;
            var b = _bodies[j];
            var reach = c.Radius + b.Radius + 1f;
            if (Vector3.DistanceSquared(c.WorldCom, b.WorldCom) <= reach * reach && !HeldIgnores(c, b))
                return true;
        }
        return false;
    }

    /// <summary>
    /// The held body's step against other constructs: the step is tried first, each axis of it kept only if no piece of the
    /// body ends up newly inside a piece of another construct (<see cref="NewOverlap"/>), which stops it at a wall, lets it
    /// slide along one and lets a piece go into a slot it fits.
    /// </summary>
    private static void HeldSweep(Construct c, int self, int n, float dt)
    {
        var move = (c.Vel - c.GrabFrameVel) * dt; // (in a rider's hands: its move in their deck's frame, which everything near it shares)
        if (!HeldOverlaps(c, self, n, move))
            return;
        c.GrabTouch = true; // (the sweep stopped it short of another construct: a touch for the flight boost, which a contact a step later might never make)
        var kept = Vector3.Zero;
        var x = new Vector3(move.X, 0, 0);
        if (!HeldOverlaps(c, self, n, kept + x))
            kept += x;
        var y = new Vector3(0, move.Y, 0);
        if (!HeldOverlaps(c, self, n, kept + y))
            kept += y;
        var z = new Vector3(0, 0, move.Z);
        if (!HeldOverlaps(c, self, n, kept + z))
            kept += z;
        c.Vel = c.GrabFrameVel + kept / dt;
    }

    /// <summary>
    /// Would the held body, moved by <paramref name="move"/>, come into a piece of another construct it is not in already?
    /// pr02: pieces that overlap already (resting against it, a hitch) are left to the contacts; refusing them blocked every
    /// axis of every step, so the held thing could only turn (with the look's yaw) and never moved. Loose pieces the beam can
    /// shove are left to the contacts too (<see cref="ConstructGrab.Pushes"/>; Sean, 2026-12-02: a panel with another resting
    /// on it barely moved, since lifting it or sliding it out made a new overlap with the one on top).
    /// </summary>
    internal static bool HeldOverlaps(Construct c, int self, int n, Vector3 move)
    {
        for (var j = 0; j < n; j++)
        {
            if (j == self)
                continue;
            var b = _bodies[j];
            if (HeldIgnores(c, b) || ConstructGrab.Pushes(c, b))
                continue; // (a loose piece the beam can shove: the contacts push it, so the held piece shoves and lifts it rather than stopping at it)
            var reach = c.Radius + b.Radius + 1f;
            if (Vector3.DistanceSquared(c.WorldCom, b.WorldCom) > reach * reach)
                continue;
            if (NewOverlap(c, b, move))
                return true;
        }
        return false;
    }

    /// <summary>What the held body's step never tests against: its cargo or carrier, and what it is coupled to (they move together).</summary>
    private static bool HeldIgnores(Construct c, Construct b) =>
        b.CarriedBy == c.Id || c.CarriedBy == b.Id || c.HeldNear == b.Id || b.HeldNear == c.Id || _world != null && _world.CouplingCount > 0 && _world.Coupled(c.Id, b.Id);

    // ---- Wheels -------------------------------------------------------------------------------------------------

    /// <summary>Drive grip from 1 g (<see cref="Wheels"/>): from this share of 1 g up, a world counts as 1 g (no top-up, the friction circle).</summary>
    public const float GripFullFrom = 0.99f;
    /// <summary>Drive grip from 1 g: under this share of 1 g the top-up fades out, to none with no world gravity.</summary>
    public const float GripNoneUnder = 0.02f;

    /// <summary>The pull (m/s^2) a tyre's drive grip makes up on a world pulling <paramref name="gWorld"/>: 0 from <see cref="GripFullFrom"/> g up,
    /// growing to 1 g as the world's pull falls, faded out under <see cref="GripNoneUnder"/> g. Continuous throughout.</summary>
    public static float MissingGravity(float gWorld)
    {
        var full = World.Gravity * GripFullFrom;
        if (gWorld >= full)
            return 0;
        return (full - gWorld) / GripFullFrom * Math.Clamp(gWorld / (World.Gravity * GripNoneUnder), 0, 1);
    }

    /// <summary>
    /// Each tyre's resting share of the body's mass (<see cref="CWheel.RestShare"/>, kg): standing still on level ground, on
    /// springs alike (they are: each is sized to the body's mass per wheel), the body settles in a plane, so each contact's
    /// load is <c>W (1/n + (p - mean) . S^-1 (com - mean))</c> across the body's level plane, S the contacts' spread (a pseudo
    /// inverse for a row of wheels). Spring feet take their share; a track's raised stretch none. Worked out again only when
    /// the mass, the centre of mass or the wheel count changes: no allocation.
    /// </summary>
    internal static void RestShares(Construct c)
    {
        if (c.RestShareMass == c.Mass && c.RestShareCom == c.Com && c.RestShareWheels == c.WheelCount)
            return;
        c.RestShareMass = c.Mass;
        c.RestShareCom = c.Com;
        c.RestShareWheels = c.WheelCount;
        var n = 0;
        float mx = 0, mz = 0;
        for (var k = 0; k < c.WheelCount; k++)
        {
            if (c.Wheels[k].Lead)
                continue;
            c.WheelFrame(k, out var p, out _);
            mx += p.X;
            mz += p.Z;
            n++;
        }
        for (var k = 0; k < c.SpringCount; k++)
        {
            mx += c.Springs[k].Origin.X;
            mz += c.Springs[k].Origin.Z;
            n++;
        }
        if (n == 0)
            return;
        mx /= n;
        mz /= n;
        float sxx = 0, sxz = 0, szz = 0;
        for (var k = 0; k < c.WheelCount + c.SpringCount; k++)
        {
            Vector3 p;
            if (k < c.WheelCount)
            {
                if (c.Wheels[k].Lead)
                    continue;
                c.WheelFrame(k, out p, out _);
            }
            else
                p = c.Springs[k - c.WheelCount].Origin;
            var dx = p.X - mx;
            var dz = p.Z - mz;
            sxx += dx * dx;
            sxz += dx * dz;
            szz += dz * dz;
        }
        var cx = c.Com.X - mx;
        var cz = c.Com.Z - mz;
        var tr = sxx + szz;
        var det = sxx * szz - sxz * sxz;
        float ax = 0, az = 0;
        if (det > 1e-4f * tr * tr && det > 0)
        {
            ax = (szz * cx - sxz * cz) / det;
            az = (sxx * cz - sxz * cx) / det;
        }
        else if (tr > 1e-6f)
        {
            ax = (sxx * cx + sxz * cz) / (tr * tr); // (a row: the spread's pseudo inverse, S / trace^2)
            az = (sxz * cx + szz * cz) / (tr * tr);
        }
        float sum = 0;
        for (var pass = 0; pass < 2; pass++)
        {
            var scale = pass == 0 ? 0f : sum > 1e-6f ? c.Mass / sum : 0f;
            for (var k = 0; k < c.WheelCount + c.SpringCount; k++)
            {
                Vector3 p;
                if (k < c.WheelCount)
                {
                    if (c.Wheels[k].Lead)
                    {
                        c.Wheels[k].RestShare = 0;
                        continue;
                    }
                    c.WheelFrame(k, out p, out _);
                }
                else
                    p = c.Springs[k - c.WheelCount].Origin;
                var wgt = MathF.Max(0, 1f / n + ax * (p.X - mx) + az * (p.Z - mz)); // (a contact the centre of mass lies far beyond carries nothing: lifted)
                if (pass == 0)
                    sum += wgt;
                else if (k < c.WheelCount)
                    c.Wheels[k].RestShare = wgt * scale;
            }
        }
    }

    /// <summary>
    /// Drive grip from 1 g (user, 2026-11-16): what a grounded tyre can push and brake with along the ground, and its rolling
    /// resistance, take its load as if the world pulled at <see cref="World.Gravity"/> (the game's 1 g) when it pulls less: the
    /// real load N plus the weight the world doesn't give, <c>rest * missing</c> (<see cref="MissingGravity"/>), in the share of
    /// its resting load the tyre carries now (<c>min(1, N / (rest * g real))</c>). <c>rest</c> is the tyre's own resting share of
    /// the body's mass (<see cref="CWheel.RestShare"/>), so each tyre gets what it would carry standing at 1 g, and weight thrown
    /// onto it (pulling away, braking, a bump) adds what it is, as it would at 1 g. One only grazing the ground pushes little,
    /// one in the air not at all. Only the WORLD's missing pull is made up: Anti-Grav lightens the real load as it always did,
    /// and with no world gravity (space, a deck that pulls nothing) the top-up fades out under <see cref="GripNoneUnder"/> g,
    /// so a tyre there has its real load alone. A world from <see cref="GripFullFrom"/> g up (a planetoid's pull falls a little
    /// with height) is 1 g, and a heavy one keeps its real, larger load: at 1 g and above every number is what it was. Side grip
    /// (cornering, sliding) keeps the real load, so low gravity still feels floaty in turns. <see cref="CWheel.LastGrip"/> is
    /// the drive budget (differentials, tracks).
    /// </summary>
    private static void Wheels(Construct c, IWorldQuery query, in Matrix4x4 invI, float gWorld, float gReal, float dt)
    {
        var missing = MissingGravity(gWorld); // (drive grip from 1 g: the summary)
        var gRest = MathF.Max(gReal, World.Gravity * 0.01f);
        if (missing > 0)
            RestShares(c);
        var up = Vector3.Transform(Vector3.UnitY, c.Rot);
        var fwdBody = Vector3.Transform(c.DriveFwd, c.Rot);
        var com = c.WorldCom;
        var share = c.Mass / MathF.Max(1, c.WheelCount - c.LeadCount + c.SpringCount); // (a track's raised stretches carry nothing at rest)
        var driving = c.CanDrive && DriveAsked(c); // (a generator set's run drives no wheels; the power step starts and stops the engine: ConstructPower.cs)
        var throttle = DriveThrottle(c); // a wired engine runs on its signal
        var steer = ConstructDrive.SteerNow(c);
        var brake = c.Brake || c.BrakeSignal >= 0.999f;
        var partBrake = brake ? 0f : c.BrakeSignal; // (a wired brake set below full strength drags rather than locks)
        var touching = 0;
        for (var k = 0; k < c.WheelCount; k++)
            if (c.Wheels[k].Touching && !c.Wheels[k].Fed)
                touching++;
        var forwardSpeed = Vector3.Dot(c.Vel, fwdBody);
        if (!c.HasPowertrain)
            ConstructDrive.Tick(c, driving, throttle, steer, forwardSpeed, dt); // (no engine and gearbox: it clears the drive; with them Powertrain ran it)
        var want = MathF.Max(MathF.Abs(throttle), c.SteerTorque ? MathF.Abs(steer) : 0);
        // A steering differential with pivots too: the sides do the pivoting, and hand over to the pivots as it gets moving.
        var withPivots = c.SteerDiff && !c.SkidSteer;
        var sideFade = withPivots ? Math.Clamp(1 - MathF.Abs(forwardSpeed) / ConstructTracks.PivotFade, 0.15f, 1f) : 1f;
        var g = GravityAccel;
        var rot = Matrix4x4.CreateFromQuaternion(c.Rot);
        var lockedTouch = 0;
        var rimTurn = c.WheelCount <= RimEvery ? 1 : (c.WheelCount + RimEvery - 1) / RimEvery;
        var rimAt = (int)((Pass == 2 && c.FarRate > 1 ? PassTick / c.FarRate + c.Id : _warmTick) % (uint)rimTurn); // (a far body: its own steps count, so every rim takes its turn)
        // The body as this tick began: every tyre answers the same motion, so the order the wheels come in steers nothing.
        var vel0 = c.Vel;
        var spin0 = c.AngVel;
        // What the wheels held still leave for the hold below: their grip not yet used, and which way the ground lies.
        var parked = 0;
        var rolling = false;
        var onDeck = false;
        // What the held wheels stand on moves as one (the map, or one deck's segment moving straight: a lift platform's car), at this:
        // the hold below holds the body still against it, not the world (2026-11-29: a buggy on a rising lift crept 13 cm sideways a ride).
        var standVel = Vector3.Zero;
        Construct? standOn = null;
        var standSeg = 0;
        var standKnown = false;
        var standMixed = false;
        var spare = 0f;
        var ground = Vector3.Zero;
        // A track on a grade: its pads bite and it pulls low (ConstructTracks.ClimbBoost). Nothing physical: the band has no collider.
        var climbDrive = 1f;
        if (c.TrackCount > 0 || c.TrackUnits)
            climbDrive = ConstructTracks.ClimbBoost(Vector3.Dot(fwdBody, Vector3.UnitY) * MathF.Sign(throttle), MathF.Abs(forwardSpeed));
        if (c.TrackCount > 0)
            TracksDrive(c, driving, throttle, steer, sideFade, want, climbDrive, dt); // (a track's wheels drive it as one: ConstructTracks.cs)
        for (var k = 0; k < c.WheelCount; k++)
        {
            ref var w = ref c.Wheels[k];
            w.Fed = false;
            c.WheelFrame(k, out var centreBody, out var axleBody);
            var origin = c.ToWorld(centreBody);
            var len = w.Travel + w.Radius + w.Band;
            LastRays++;
            w.PrevCompression = w.Compression;
            _rayFrom = w.Part;
            var found = GroundRay(c, query, origin, -up, len, out var hit, out var deck, out var deckSeg);
            var axleNow = Vector3.TransformNormal(axleBody, rot);
            // (the rim: where the circle meets what the axle's ray doesn't. Looked for at the wheel's place next tick, so it lifts in time)
            var rimUp = false;
            var axleRay = found ? hit.Distance : len;
            if (!w.Track)
            {
                if (!RimWanted(query, w, found, hit, len, w.Compression))
                    w.RimHold = 0;
                else if (rimTurn == 1 || k % rimTurn == rimAt)
                {
                    rimUp = RimGround(c, query, ref w, origin, up, axleNow, Vector3.Dot(c.PointVel(origin), Vector3.Normalize(Vector3.Cross(axleNow, up))) * dt, len, w.Compression, found, ref hit, ref deck, ref deckSeg, true);
                    w.RimHold = rimUp && found ? MathF.Max(0, _rimAxle - hit.Distance) : 0;
                }
                else if (found && w.RimHold > 0)
                {
                    hit.Distance = MathF.Max(hit.Distance - w.RimHold, len - w.Travel); // (its turn is to come: what the rim last asked over the axle's ray)
                    rimUp = true;
                }
                w.RimNear = false;
                if (w.RimAsk > 0)
                {
                    // (what the cylinder met between the rays)
                    var asked = len - MathF.Min(w.RimAsk, w.Travel);
                    if (!found && !rimUp)
                    {
                        hit = default;
                        hit.Normal = up;
                        hit.Distance = asked;
                        rimUp = true;
                    }
                    else if (!rimUp && asked < hit.Distance)
                    {
                        hit.Distance = asked;
                        rimUp = true;
                    }
                    w.RimAsk = 0;
                }
            }
            ref var tyre = ref c.Parts[w.Part];
            var tyreDef = tyre.D;
            if (!found && !rimUp)
            {
                w.Touching = false;
                w.Compression = 0;
                w.Omega = ConstructDrive.AirOmega(c, k, driving, throttle, w.Omega, dt); // (in the air: the engine turns a driven wheel; the rest run down)
                if (w.Loop == 0)
                    w.Spin += w.Omega * dt;
                continue;
            }
            var wasTouching = w.Touching;
            w.Touching = true;
            var x = MathF.Min(len - hit.Distance, w.Travel);
            if (w.Slew > 0 && wasTouching)
            {
                // A big track rides up over a kerb: the ground's step isn't one tick's blow. What the body does itself isn't held back (a lag there would feed a bounce).
                var own = w.PrevCompression - Vector3.Dot(c.PointVel(origin), up) * dt;
                x = Math.Clamp(x, own - w.Slew * dt, own + w.Slew * dt);
                x = Math.Clamp(x, 0, w.Travel);
            }
            w.Compression = x;
            if (!wasTouching)
                w.PrevCompression = x; // first touch: no damping kick
            // The spring: an adjustable one's preset, an active one's height; a load past what it is built for sags it.
            ref var sp = ref c.Parts[w.Suspension];
            var sd = sp.D;
            var freq = ConstructConfig.Get(sp, sd, CfgKey.Stiffness, w.Frequency); // (the configure tool's spring settings)
            var damp = ConstructConfig.Get(sp, sd, CfgKey.Damping, w.Damping);
            var hold = -1f;
            if (sd.SuspFrequency.Length > 0)
            {
                var si = Math.Min((int)sp.Setting, sd.SuspFrequency.Length - 1);
                freq = sd.SuspFrequency[si];
                damp = sd.SuspDamping[si];
                hold = sd.SuspHold[si];
            }
            else if (sd.ActiveSuspension)
                hold = !ConstructPower.On(c, w.Suspension) ? 0f : sp.InCount > 0 ? Math.Clamp(sp.In, 0, 1) : 0.5f; // (unwired: half way; no power: it sinks)
            if (sd.SuspRide >= 0 && hold < 0)
                hold = sd.SuspRide; // (a gas strut)
            if (w.Lead)
                hold = -1; // (a raised stretch meets the ground from nothing: it holds up no ride height)
            var load = MathF.Min(share, w.MaxLoad);
            var omega = MathF.Tau * freq;
            var k_s = load * omega * omega;
            var c_d = 2 * damp * MathF.Sqrt(k_s * load);
            var rate = (w.Compression - w.PrevCompression) / dt;
            if (rimUp && axleRay - hit.Distance > 0.01f)
                rate = MathF.Min(rate, RimRate); // (a kerb's edge passing under the rim isn't a blow to the damper: the tyre gives)
            // Bounciness (the configure tool): less of the landing's energy goes into the damper, most of all on the way back up.
            var bouncy = ConstructConfig.Get(tyre, tyreDef, CfgKey.Bounciness, 0) * 0.01f;
            if (bouncy > 0)
                c_d *= rate < 0 ? 1 - 0.9f * bouncy : 1 - 0.6f * bouncy;
            var force = hold >= 0
                ? MathF.Max(0, k_s * (x - w.Travel * (0.7f - 0.6f * hold)) + load * g + c_d * rate) // held at a ride height (it carries the weight it is built for)
                : MathF.Max(0, k_s * x + c_d * rate);
            var at = origin - up * hit.Distance; // (the contact under the wheel)
            var r = at - com;
            // Bottomed out: a hard stop on top of the spring (whatever is left of the step, at once).
            var normalImpulse = force * dt;
            var deckVel = deck != null ? DeckVel(deck, deckSeg, at) : Vector3.Zero; // (a deck's own motion: the tyre works against it, so what stands on a mothership rides it)
            if (w.Slew > 0 ? x >= w.Travel : len - hit.Distance > w.Travel)
            {
                var vn = Vector3.Dot(c.PointVel(at) - deckVel, up);
                // (a track's band doesn't pass through what it meets: past its travel the contact lifts the body, at a walking pace, so the nose rides up a step)
                var climb = w.Track ? Math.Clamp((len - hit.Distance - w.Travel) * ConstructTracks.ClimbRate, 0, w.Slew * 0.5f) : 0f;
                if (vn < climb)
                    normalImpulse += (climb - vn * (vn < 0 ? 1 + bouncy * BounceBack : 1)) / InvMassAt(c, invI, r, up);
            }
            ApplyImpulse(c, invI, r, up * normalImpulse);
            // Tyre: forward along the ground across the axle, side along the axle.
            var n = hit.Normal;
            var axle = axleNow; // (a wheel on a steering pivot: its axle turns with the pivot)
            var fwd = Vector3.Cross(axle, n) * w.RollSign; // (forward for every mount: BuildRollSense)
            if (fwd.LengthSquared() < 1e-6f)
            {
                if (deck != null)
                    DeckPush(deck, deckSeg, at, up * normalImpulse);
                continue;
            }
            fwd = Vector3.Normalize(fwd);
            var side = Vector3.Normalize(Vector3.Cross(n, fwd));
            var vp = vel0 + Vector3.Cross(spin0, at - com) - deckVel;
            // (the tyre's settings, as shares of its part's own: all 1 until the configure tool changes them)
            var grip = w.Grip * ConstructConfig.Ratio(tyre, tyreDef, CfgKey.Friction);
            var surface = grip * (hit.Kind == ShapeKind.Terrain ? DirtGrip * w.Offroad * ConstructConfig.Ratio(tyre, tyreDef, CfgKey.DirtGrip) : 1f); // (terrain is dirt: looser than hard ground; off-road tyres grip it, slicks don't)
            if (w.Track)
                surface *= ConstructTracks.GradeGrip(n.Y);
            var maxFriction = normalImpulse * surface; // (side grip: the real load)
            // (drive grip: the load as at 1 g, never under the real one; a light touch stays light)
            var driveLoad = missing > 0 ? normalImpulse + MathF.Min(1, normalImpulse / MathF.Max(1e-6f, w.RestShare * gRest * dt)) * w.RestShare * missing * dt : normalImpulse;
            var maxDrive = driveLoad * surface;
            w.LastGrip = maxDrive;
            var vSide = Vector3.Dot(vp, side);
            var shareOf = 1f / MathF.Max(1, touching); // each wheel takes its share of stopping the body (not all of it)
            var jSide = -vSide / InvMassAt(c, invI, r, side) * 0.9f * shareOf * w.Side * ConstructConfig.Ratio(tyre, tyreDef, CfgKey.SideGrip);
            if (c.HubSkid && c.SteerInput != 0)
                jSide *= SkidSlack; // (a track slews on the ground: a hub motor is no match for the whole weight's sideways grip)
            var vFwd = Vector3.Dot(vp, fwd);
            var jFwd = 0f;
            if (driving && w.Share > 0 && w.Loop == 0)
            {
                // Skid steering (no steered wheels): each side's throttle is the throttle plus or minus the steering.
                var dir = w.SideDrive ? ConstructDrive.SideDir(c, in w, throttle, ConstructDrive.WheelSteer(c, in w, steer) * sideFade) : MathF.Sign(throttle);
                var amount = !w.SideDrive ? 1f : want > 0 ? MathF.Abs(dir) / want : 0f; // (the engine's torque already follows the throttle)
                var jDrive = amount * ConstructDrive.WheelTorque(c, k) / w.Radius * dt * (w.Track ? w.UnitScale * climbDrive : 1f);
                // An open differential drives each wheel no harder than the one that grips least (a limited-slip one half as much again).
                var kind = w.Group < c.GroupCount ? ConstructDrive.GroupKind(c, w.Group) : DiffKind.Locked;
                if (kind is not (DiffKind.Locked or DiffKind.Steering) && float.IsFinite(c.GroupGrip[w.Group]))
                    jDrive = MathF.Min(jDrive, c.GroupGrip[w.Group] * (kind == DiffKind.Limited ? 1.5f : 1f));
                jFwd += MathF.Sign(dir) * jDrive;
            }
            var hub = w.Loop != 0 ? TrackPush(c, in w, maxDrive) : w.MotorTorque > 0 ? HubDrive(c, ref w, vFwd, dt) * (w.Track ? w.UnitScale * climbDrive : 1f) : 0f;
            jFwd += hub;
            var stop = -vFwd / InvMassAt(c, invI, r, fwd) * shareOf;
            var held = brake || ((!driving || want == 0) && hub == 0 && MathF.Abs(vFwd) < 1.5f && !c.Towed && c.RotorThrust < 1); // (a propeller pulling is a tow)
            rolling |= !held;
            onDeck |= deck != null;
            if (!standKnown)
                (standKnown, standVel, standOn, standSeg) = (true, deckVel, deck, deckSeg);
            else if (deck != standOn || (deck != null && deckSeg != standSeg) || Vector3.DistanceSquared(deckVel, standVel) > StandSame * StandSame)
                standMixed = true;
            if (held)
                jFwd = brake || !w.Track ? stop : stop * ConstructTracks.Settle(vFwd, Vector3.Dot(fwd, Vector3.UnitY) * g, dt); // brakes (and a car left in neutral stays put, unless something drives it on a tow; a track runs down to it)
            else
            {
                jFwd += MathF.Sign(stop) * MathF.Min(MathF.Abs(stop), MathF.Max(0, w.Roll + ConstructConfig.Delta(tyre, tyreDef, CfgKey.Rolling) * 0.01f) * driveLoad); // rolling resistance (a share of the load: a knobbly or flat tyre drags more)
                if (partBrake > 0)
                    jFwd = float.Lerp(jFwd, stop, partBrake);
                if (c.SteerDiff && (w.SideDrive || w.Loop != 0))
                    jFwd = float.Lerp(jFwd, stop, ConstructDrive.InnerHold(c, in w, ConstructDrive.WheelSteer(c, in w, steer) * sideFade)); // (drag steering: the inner side's brake)
                if ((w.Track || w.SideDrive && c.SteerDiff) && c.SkidDrive && ConstructDrive.ModeOf(c, in w) == SteerMode.Reverse && steer * w.SideSign * throttle > 0)
                    jFwd = float.Lerp(jFwd, stop, ConstructTracks.TurnBrake); // (turning on the move, the inner track is held back: it swings the nose instead of only slowing the outer side)
            }
            if (w.Track && climbDrive > 1 && vFwd * throttle < 0 && stop * throttle > jFwd * throttle)
                jFwd = stop; // (pulling uphill, a track doesn't slide back while its pads hold: the friction circle below is all that lets go)
            if ((w.Track || c.SteerDiff) && c.SkidDrive && steer != 0)
            {
                var slide = maxFriction * MathF.Min(1, (w.Track ? ConstructTracks.TurnGrip : w.Driven ? ConstructTracks.TurnGripWheel : ConstructTracks.TurnGripFree) + MathF.Abs(vFwd) / (withPivots ? ConstructTracks.TurnSpeedPivots : ConstructTracks.TurnSpeed)); // (a skid turn: the pads slide sideways more easily than they drive; at speed they bite again, an arc, not a spin)
                jSide = Math.Clamp(jSide, -slide, slide);
            }
            // Friction circle (an ellipse when drive grip is from 1 g: side to the real load, along to the drive load; a circle at 1 g).
            float used;
            if (maxDrive == maxFriction)
            {
                var total = MathF.Sqrt(jSide * jSide + jFwd * jFwd);
                if (total > maxFriction && total > 0)
                {
                    var k2 = maxFriction / total;
                    jSide *= k2;
                    jFwd *= k2;
                }
                used = MathF.Sqrt(jSide * jSide + jFwd * jFwd);
            }
            else
            {
                var es = maxFriction > 0 ? jSide / maxFriction : jSide == 0 ? 0 : float.PositiveInfinity;
                var ef = maxDrive > 0 ? jFwd / maxDrive : 0;
                var e = MathF.Sqrt(es * es + ef * ef);
                if (e > 1)
                {
                    jSide = float.IsFinite(e) ? jSide / e : 0;
                    jFwd = float.IsFinite(e) ? jFwd / e : 0;
                    e = 1;
                }
                used = e * maxDrive;
            }
            parked++;
            spare += MathF.Max(0, maxDrive - used);
            ground += n;
            // Grip pushes at a point raised most of the way to the centre of mass: much less roll (an arcade anti-roll bar).
            var rGrip = r + up * (Vector3.Dot(-r, up) * AntiRoll);
            ApplyImpulse(c, invI, rGrip, side * jSide + fwd * jFwd);
            if (deck != null)
                DeckPush(deck, deckSeg, at, up * normalImpulse + side * jSide + fwd * jFwd);
            w.Omega = vFwd / w.Radius;
            if (w.Loop == 0)
                w.Spin += vFwd / w.Radius * dt;
            if (w.Share > 0 && w.Group < Construct.MaxGroups && ConstructDrive.GroupKind(c, w.Group) == DiffKind.Locked && c.GroupPart[w.Group] < c.PartCount && c.Parts[c.GroupPart[w.Group]].D.Role == PartRole.Differential)
                lockedTouch++;
        }
        var standSpin = standOn != null ? ConstructRide.SurfaceSpin(standOn, standSeg) : Vector3.Zero; // (a turntable's or a slowly turning ship's: 2026-11-29 review)
        if (parked > 0 && !rolling && !standMixed && standSpin.LengthSquared() < StandSame * StandSame)
            HoldStill(c, ground, spare, standVel, standSpin);
        else if (parked > 0 && driving && steer == 0 && MathF.Abs(c.Steer) < 0.01f && !onDeck && !c.Towed && c.TrackCount == 0 && !c.TrackUnits)
            HoldHeading(c, ground, spare);
        if (c.TrackCount > 0)
            TracksShare(c, dt);
        if (c.TrackUnits)
            TrackUnitsShare(c);
        // Air drag on the body: what tops out a car in a tall gear before its engine's limiter does.
        if (touching > 0 && c.SurfaceCount == 0)
            c.Vel -= c.Vel * (c.Vel.Length() * AirDragOf(c) * dt); // (what flies has real drag: ConstructAero.cs)
        // A locked axle fights the steering: its wheels can't turn at different speeds, so they scrub the turn away.
        if (lockedTouch >= 2 && !c.SkidDrive)
        {
            var yaw = Vector3.Dot(c.AngVel, up);
            c.AngVel -= up * (yaw * MathF.Min(1, 2.2f * dt));
        }
    }

    /// <summary>Held wheels' grounds move as one when their speeds there are within this (m/s), and a deck turning slower than this (rad/s) is held against.</summary>
    private const float StandSame = 0.05f;

    /// <summary>
    /// Every wheel on the ground is holding still, so the body stands. Each tyre's impulse above takes only its share of what it
    /// sees, thinned by the turn it gives the body, so on its own it leaves a little of each tick's gravity: a steady creep down
    /// any slope, sideways worst, at a speed that grows with the grade. So what is left is taken off the body as one, along
    /// the ground and about its normal, out of the grip the tyres have spare; past that (a slope too steep, a hard shove) it slides.
    /// A towed body doesn't come here (<see cref="Construct.Towed"/>), and neither does one a physics gun holds. Still is against what the
    /// wheels stand on (<paramref name="standVel"/>: the map's zero, or a deck moving straight, such as a lift platform's car), and so is its
    /// turn about the ground's normal (<paramref name="standSpin"/>: a slowly turning ship or turntable it stands on).
    /// </summary>
    private static void HoldStill(Construct c, Vector3 ground, float spare, Vector3 standVel, Vector3 standSpin)
    {
        if (c.GrabbedBy != 255)
            return;
        var n = Vector3.Normalize(ground);
        var rel = c.Vel - standVel;
        var slide = rel - n * Vector3.Dot(rel, n);
        var need = slide.Length() * c.Mass;
        var share = need <= spare ? 1f : spare / need;
        c.Vel -= slide * share;
        c.AngVel -= n * (Vector3.Dot(c.AngVel - standSpin, n) * share);
    }

    /// <summary>
    /// Driving with the wheels straight: the tyres hold the heading. All in one pass from the tick's start, they take a turn off the
    /// body only slowly, and a centre of mass off the middle turns it on every tick the drive pushes (equal drive on each side,
    /// unequal levers): the Buggy would pull right at 1.5 degrees a second. So most of the yaw left is taken off as one, about the
    /// ground's normal, out of the grip the tyres have spare; a hard spin (past that grip) goes on as it was.
    /// </summary>
    private static void HoldHeading(Construct c, Vector3 ground, float spare)
    {
        var n = Vector3.Normalize(ground);
        var spin = Vector3.Dot(c.AngVel, n);
        var need = MathF.Abs(spin) * c.Mass;
        if (need > 0)
            c.AngVel -= n * (spin * HeadingHold * MathF.Min(1, spare / need));
    }

    /// <summary>How much of the yaw <see cref="HoldHeading"/> takes off in a tick.</summary>
    private const float HeadingHold = 0.9f;

    /// <summary>Is the engine asked to run this tick: a driver in the seat, or a run signal wired into it (board item cs03: no seat needed)?</summary>
    public static bool DriveOn(Construct c) => (c.Driven || c.EngineWired || c.SteerRuns || c.RotorRuns || c.GenRuns) && c.EngineRunning && c.StallTicks == 0;

    /// <summary>
    /// Is the engine running for its drive line: a driver, a wire, a steering or rotor signal? <see cref="DriveOn"/> without a generator set's own run
    /// (ConstructGenset.cs): an engine a set starts turns its Generator Heads, never the wheels, propellers, shaft rails or drills on the same line.
    /// </summary>
    public static bool DriveAsked(Construct c) => c.ShaftReactor >= 0 ? c.ReactorShaftLive && c.StallTicks == 0 : (c.Driven || c.EngineWired || c.SteerRuns || c.RotorRuns) && c.EngineRunning && c.StallTicks == 0;

    /// <summary>Does the running engine turn its power take-offs: not when only a generator set runs it (server; a client reads the pose's set state).</summary>
    public static bool PtoLive(Construct c) => c.EngineRunning && (!c.GenRuns || c.Driven || c.EngineWired || c.SteerRuns || c.RotorRuns)
        && !(c.GenHeads > 0 && (c.Gen is GenState.Running or GenState.Overloaded or GenState.Starting) && c.Driver == 255 && !c.EngineWired && !c.SteerRuns && !c.RotorRuns);

    /// <summary>The throttle this tick: a wired engine's signal (its throttle port, or its one input), else the driver's.</summary>
    public static float DriveThrottle(Construct c) => c.EngineWired ? c.EngineSignal : c.Throttle;

    /// <summary>
    /// The engine's tick for any construct with an engine on a transmission (board item cs03), free or anchored, seat or
    /// none: its gear, rpm, torque and each driven wheel's share. On an anchored construct (<paramref name="free"/> false)
    /// the wheels touch nothing it rolls on: the engine turns each driven wheel freely, and its tread drives whatever
    /// touches it (<see cref="BodyContacts"/>: a crate on it, a vehicle against it, a conveyor of wheels).
    /// </summary>
    private static void Powertrain(Construct c, bool free, float dt)
    {
        var on = DriveOn(c);
        var throttle = ConstructGenset.Throttle(c, ConstructRotor.EngineThrottle(c, DriveThrottle(c))); // (a generator set governs an engine nobody drives)
        var steer = ConstructDrive.SteerNow(c);
        if (free)
        {
            ConstructDrive.Tick(c, on, throttle, steer, Vector3.Dot(c.Vel, Vector3.Transform(c.DriveFwd, c.Rot)), dt);
            return;
        }
        for (var k = 0; k < c.WheelCount; k++)
            c.Wheels[k].Touching = false; // (an anchored body doesn't roll on its wheels: they turn in the air, at the engine's speed)
        ConstructDrive.Tick(c, on, throttle, steer, 0, dt);
        var driving = c.CanDrive && DriveAsked(c); // (a generator set's run turns no wheels)
        for (var k = 0; k < c.WheelCount; k++)
        {
            ref var w = ref c.Wheels[k];
            w.Omega = ConstructDrive.AirOmega(c, k, driving, throttle, w.Omega, dt);
            if (w.Loop == 0)
                w.Spin += w.Omega * dt;
        }
        if (c.TrackCount > 0)
            TracksShare(c, dt);
    }

    /// <summary>Does <paramref name="c"/> turn a wheel's tread this tick (an anchored base's driven wheel: the sim list keeps it, and it wakes what sits on the wheel)?</summary>
    internal static bool TreadMoving(Construct c)
    {
        if (!c.Anchored || c.WheelCount == 0 || !c.HasPowertrain)
            return false;
        for (var k = 0; k < c.WheelCount; k++)
            if (MathF.Abs(c.Wheels[k].Omega) > 0.05f)
                return true;
        return false;
    }

    /// <summary>
    /// An anchored construct whose engine runs (or runs down, or still turns a wheel): stepped every tick like an awake
    /// body (cs03: a generator, a winch, a mill), and dropped from the list again once everything has stopped.
    /// </summary>
    internal static bool EngineLive(Construct c) =>
        c.Anchored && c.HasPowertrain && c.CarriedBy == 0 && (DriveOn(c) || c.Rpm > 0 || TreadMoving(c));

    /// <summary>
    /// A raycast wheel's tread velocity at world point <paramref name="p"/>, beyond its body's own motion (board item
    /// cs03): its spin about its axle (the sign of <see cref="CWheel.Spin"/>: positive rolls the body forward). Zero for
    /// a part that is no raycast wheel, or a wheel standing still.
    /// </summary>
    internal static Vector3 TreadVel(Construct b, int part, Vector3 p)
    {
        for (var k = 0; k < b.WheelCount; k++)
        {
            ref var w = ref b.Wheels[k];
            if (w.Part != part)
                continue;
            if (w.Track || MathF.Abs(w.Omega) < 1e-3f)
                return Vector3.Zero;
            b.HubFrame(k, out var hub, out _);
            b.WorldFrame(w.Seg, out var q, out var t);
            var centre = t + Vector3.Transform(hub, q);
            var spin = Vector3.Transform(b.RollAxis(k), q) * w.Omega;
            return Vector3.Cross(spin, p - centre);
        }
        return Vector3.Zero;
    }

    /// <summary>
    /// The spring feet (board item cs03; <see cref="CSpring"/>): each a raycast spring-damper down from its suspension's
    /// axle, carrying a share of the weight like a wheel's spring, with no tyre: its foot grips (stops the body sliding)
    /// up to the load. And the riders standing on the body: their weight, and a landing's knock (ConstructWorld.BlockPlayer).
    /// </summary>
    private static void SpringFeet(Construct c, IWorldQuery query, in Matrix4x4 invI, float dt)
    {
        var up = Vector3.Transform(Vector3.UnitY, c.Rot);
        var com = c.WorldCom;
        if (c.SpringRiders > 0 || c.SpringLanding != 0)
        {
            var at = c.SpringRiders > 0 ? c.SpringRiderSum / c.SpringRiders : com;
            var j = c.SpringRiders * Construct.RiderMass * GravityAccel * dt + c.SpringLanding;
            ApplyImpulse(c, invI, at - com, -Vector3.UnitY * j);
            c.SpringRiders = 0;
            c.SpringRiderSum = Vector3.Zero;
            c.SpringLanding = 0;
        }
        var share = c.Mass / (c.WheelCount + c.SpringCount);
        var touching = 0;
        for (var k = 0; k < c.SpringCount; k++)
            if (c.Springs[k].Touching)
                touching++;
        var g = GravityAccel;
        for (var k = 0; k < c.SpringCount; k++)
        {
            ref var f = ref c.Springs[k];
            var origin = c.ToWorld(f.Origin);
            LastRays++;
            f.PrevCompression = f.Compression;
            _rayFrom = f.Part;
            if (!GroundRay(c, query, origin + up * 0.02f, -up, f.Travel + 0.02f, out var hit, out var deck, out var deckSeg))
            {
                f.Touching = false;
                f.Compression = 0;
                continue;
            }
            var was = f.Touching;
            f.Touching = true;
            var x = MathF.Min(f.Travel + 0.02f - hit.Distance, f.Travel);
            f.Compression = x;
            if (!was)
                f.PrevCompression = x;
            ref var sp = ref c.Parts[f.Part];
            var freq = ConstructConfig.Get(sp, sp.D, CfgKey.Stiffness, f.Frequency);
            var damp = ConstructConfig.Get(sp, sp.D, CfgKey.Damping, f.Damping);
            var load = MathF.Min(share, f.MaxLoad);
            var omega = MathF.Tau * freq;
            var ks = load * omega * omega;
            var cd = 2 * damp * MathF.Sqrt(ks * load);
            var force = MathF.Max(0, ks * x + cd * (f.Compression - f.PrevCompression) / dt);
            var point = origin + up * (0.02f - hit.Distance);
            var r = point - com;
            var jn = force * dt;
            var deckVel = deck != null ? DeckVel(deck, deckSeg, point) : Vector3.Zero;
            if (x >= f.Travel)
            {
                var vn = Vector3.Dot(c.PointVel(point) - deckVel, up);
                if (vn < 0)
                    jn += -vn / InvMassAt(c, invI, r, up); // (bottomed out: a hard stop)
            }
            ApplyImpulse(c, invI, r, up * jn);
            if (deck != null)
                DeckPush(deck, deckSeg, point, up * jn);
            // The foot's grip: what slides along the ground is stopped (its share), up to the load.
            var vp = c.PointVel(point) - deckVel;
            var vt = vp - hit.Normal * Vector3.Dot(vp, hit.Normal);
            var speed = vt.Length();
            if (speed > 1e-4f)
            {
                var dir = vt / speed;
                var jt = MathF.Min(speed / InvMassAt(c, invI, r, dir) / MathF.Max(1, touching), jn);
                ApplyImpulse(c, invI, r, -dir * jt);
                if (deck != null)
                    DeckPush(deck, deckSeg, point, -dir * jt);
            }
        }
    }

    private static float InvMassAt(Construct c, in Matrix4x4 invI, Vector3 r, Vector3 dir)
    {
        var rn = Vector3.Cross(r, dir);
        return c.InvMass + Vector3.Dot(rn, Construct.Mul(invI, rn));
    }

    internal static void ApplyImpulse(Construct c, in Matrix4x4 invI, Vector3 r, Vector3 j)
    {
        c.Vel += j * c.InvMass;
        c.AngVel += Construct.Mul(invI, Vector3.Cross(r, j));
    }

    // ---- Recoil (board item dev-construct-gun-recoil-gr01) -----------------------------------------------------------

    /// <summary>Recoil asked for (N s, every shot's impulse added up) and put into the physics (each segment's tick total): the self-test.</summary>
    public static double RecoilQueued, RecoilApplied;

    /// <summary>
    /// Server: a shot's recoil, impulse <paramref name="j"/> (N s, world) at world point <paramref name="at"/> on segment
    /// <paramref name="seg"/>, for the next physics step (the guns step first). Shots on the same segment add up (their
    /// impulse and its moment), so a splitter's barrels and an MG's rounds cost one entry. No allocation after the first.
    /// </summary>
    public static void AddRecoil(Construct c, int seg, Vector3 at, Vector3 j)
    {
        if (!float.IsFinite(at.X + at.Y + at.Z + j.X + j.Y + j.Z) || j.LengthSquared() < 1e-12f)
            return;
        if (seg < 0 || seg > c.JointCount)
            seg = 0;
        var list = c.Recoils ??= new CRecoil[Construct.MaxRecoils];
        RecoilQueued += j.Length();
        c.Wake();
        for (var k = 0; k < c.RecoilCount; k++)
            if (list[k].Seg == seg || k == list.Length - 1 && c.RecoilCount == list.Length)
            {
                ref var r = ref list[k];
                r.M += Vector3.Cross(at - r.At, j);
                r.J += j;
                return;
            }
        list[c.RecoilCount++] = new CRecoil { Seg = (byte)seg, At = at, J = j };
    }

    /// <summary>
    /// This tick's recoil on body <paramref name="index"/> (after its joints' prep, before the solve). Each joint up the gun
    /// segment's chain (not a freeform weld, a locked hinge or a steering pivot) takes the impulse's part about its axis (a
    /// piston's: along it) as a jolt to its speed, and the body the rest: the impulse at its centre of mass and its moment,
    /// less what the joints took. The joints' motors and stops then hold or give in the solve as for any load (the strength
    /// model), and what they push back with passes into the body (<see cref="React"/>), so a rigid joint hands the body the
    /// whole kick and a weak or unpowered one swings instead. An anchored body doesn't move; its joints still kick.
    /// </summary>
    private static void ApplyRecoils(Construct c, int i)
    {
        var com = c.WorldCom;
        for (var k = 0; k < c.RecoilCount; k++)
        {
            ref var r = ref c.Recoils![k];
            RecoilApplied += r.J.Length();
            var lin = r.J;
            var ang = r.M + Vector3.Cross(r.At - com, r.J); // (about the centre of mass)
            if (_jact[i])
            {
                int seg = r.Seg;
                for (var guard = 0; seg > 0 && seg <= c.JointCount && guard <= Construct.MaxJoints; guard++)
                {
                    var j = seg - 1;
                    ref var jt = ref c.Joints[j];
                    seg = jt.ParentSeg;
                    if (jt.Freeform || jt.Type == JointType.Steering)
                        continue;
                    var slot = _jBase[i] + j;
                    var inv = _jInvI[slot];
                    if (!(inv > 0))
                        continue; // (locked: rigid with its parent)
                    var axis = _jAxis[slot];
                    if (jt.Slides) // (the body takes the whole kick below, as it does a contact's: what a joint keeps of it, the reaction takes back)
                        jt.Vel += inv * Vector3.Dot(axis, r.J);
                    else
                        jt.Vel += inv * Vector3.Dot(axis, r.M + Vector3.Cross(r.At - _jPivot[slot], r.J));
                }
            }
            if (_dyn[i])
            {
                c.Vel += lin * c.InvMass;
                c.AngVel += Construct.Mul(_invI[i], ang);
            }
        }
        c.RecoilCount = 0;
    }

    // ---- Contacts -----------------------------------------------------------------------------------------------

    private static bool Add(short a, short b, Vector3 p, Vector3 n, float gap, float friction, int ua = 0, int na = 0, int ub = 0, int nb = 0)
    {
        if (_contactCount >= MaxContacts)
            return false;
        ref var ct = ref _contacts[_contactCount++];
        ct = default;
        ct.A = a;
        ct.B = b;
        ct.Point = p;
        ct.Normal = n;
        ct.Gap = gap;
        ct.Friction = friction;
        ct.UA = ua;
        ct.NA = (byte)na;
        ct.UB = ub;
        ct.NB = (byte)nb;
        if (na + nb > 0)
            LastJointContacts++;
        return true;
    }

    /// <summary>
    /// Writes the joint chain of a point on segment <paramref name="seg"/> of body <paramref name="index"/> into the chain
    /// arrays (not yet kept: <see cref="_chainCount"/> moves on only when a contact uses it), and the velocity the joints may
    /// give the point this tick (for the probes). Returns how many joints, -1 when full.
    /// </summary>
    private static int Chain(Construct c, int index, int seg, Vector3 p, out Vector3 vel)
    {
        vel = Vector3.Zero;
        var n = 0;
        for (var guard = 0; seg > 0 && seg <= c.JointCount && guard <= Construct.MaxJoints; guard++)
        {
            if (_chainCount + n >= MaxChain)
                return -1;
            var j = seg - 1;
            if (c.Joints[j].Freeform)
            {
                seg = c.Joints[j].ParentSeg; // (a freeform weld: no freedom, rigid with its parent)
                continue;
            }
            var slot = _jBase[index] + j;
            var u = c.Joints[j].Slides ? _jAxis[slot] : Vector3.Cross(_jAxis[slot], p - _jPivot[slot]);
            _chainU[_chainCount + n] = u;
            _chainSlot[_chainCount + n] = slot;
            // (the speed it may reach this tick: a motor can get to what it wants, so a stalled arm still looks ahead)
            var jv = c.Joints[j].Vel;
            vel += u * (_jMotorMax[slot] > 0 && MathF.Abs(_jWant[slot]) > MathF.Abs(jv) ? _jWant[slot] : jv);
            n++;
            seg = c.Joints[j].ParentSeg;
        }
        return n;
    }

    /// <summary>Each moving body against every body near it (each pair once).</summary>
    private static void BodyContacts(ConstructWorld world, int n, float dt)
    {
        var bodies = _bodies;
        var grid = world.UseGrid && Pass != 3; // (an island's list is its own: the world's broadphase has its members' world poses, not these)
        for (var i = 0; i < n; i++)
        {
            if (Pass != 3 && (!_dyn[i] && TreadMoving(bodies[i]) || BeltMoving(bodies[i])))
                WakeOnTread(world, bodies[i], i, n); // (cs03: what sits on an anchored base's turning wheel wakes and is driven)
            if (!_dyn[i] && !_jact[i])
                continue;
            var a = bodies[i];
            // The others it may touch: in a big world the broadphase's (in list order: what is near is in this tick's list).
            var others = grid ? NearInSim(world, a, n) : null;
            var m = others?.Count ?? (Pass == 3 ? _localIsle1[i] : n);
            for (var oj = others == null && Pass == 3 ? _localIsle0[i] : 0; oj < m; oj++) // (an island's members meet only each other: islands overlap in their own coordinates)
            {
                var j = others != null ? others[oj].SimIndex : oj;
                if (i == j || j < i && (_dyn[j] || _jact[j]))
                    continue; // (a pair of moving bodies is taken from the lower index)
                var b = bodies[j];
                if (a.CarriedBy == b.Id || b.CarriedBy == a.Id || a.CarriedBy != 0 && a.CarriedBy == b.CarriedBy || a.HeldBy == b.Id || b.HeldBy == a.Id || a.HeldNear == b.Id || b.HeldNear == a.Id)
                    continue; // (a carrier and what its frozen cargo volumes carry don't collide, nor a lifter's body and what its hook holds, nor a fitted module and the ship a dock's fitter fits it to)
                if (a.FramePending || b.FramePending)
                    continue; // (loaded, waiting to be placed by its frame: ConstructFrames.Carry)
                if (Pass != 3 && (a.LocalStep || b.LocalStep))
                    continue; // (a local island's rider meets its island in its own step, and nothing else is near it: ConstructFramesLocal.cs)
                if (a.Frame == b.Id && a.Asleep || b.Frame == a.Id && b.Asleep)
                {
                    // Asleep in its frame: carried by it rigidly (ConstructFrames.Carry), so no contact with it; it wakes when the
                    // frame's motion changes, something else touches it, or a moving segment of the frame (a tailgate, a lift, a
                    // door, a turret) is within reach: then it rests on that as any body does.
                    var (frame, fi2, sleeper) = a.Frame == b.Id ? (b, j, a) : (a, i, b);
                    if (!_jact[fi2] || !JointMovesNear(frame, sleeper.WorldCom, sleeper.Radius))
                        continue;
                    sleeper.Wake();
                }
                var reach = a.Radius + b.Radius + (a.Vel - b.Vel).Length() * dt;
                if (Vector3.DistanceSquared(a.WorldCom, b.WorldCom) > reach * reach)
                {
                    if (a.LooseFrom == b.Id || b.LooseFrom == a.Id)
                        LooseFromCarrier(a, _dyn[i], b, _dyn[j], _contactCount, _chainCount, LastJointContacts); // (out of reach: clear of it)
                    continue;
                }
                if (_dyn[i] && b.Asleep && !b.Anchored && b.Frame != a.Id && b.WheelCount + b.SpringCount > 0 && (a.Vel.LengthSquared() >= StillSpeed2 || a.AngVel.LengthSquared() >= StillSpeed2) && BoxesMeet(a, b, DeckReach))
                    b.Wake(); // (a deck under way: wheels hold a body clear of the parts, so no contact would wake it; others wake when they touch)
                else if (_jact[i] && b.Asleep && !b.Anchored && b.CarriedBy == 0 && JointMoves(a) && SegMovesBy(a, b))
                    b.Wake(); // (a lift or a ramp under it: the same)
                Exclusion((short)i, (short)j);
                var loose = a.LooseFrom == b.Id || b.LooseFrom == a.Id;
                var (contactsWere, chainsWere, jointsWere) = (_contactCount, _chainCount, LastJointContacts);
                PairContacts(a, (short)i, b, (short)j, dt);
                if (loose)
                    LooseFromCarrier(a, _dyn[i], b, _dyn[j], contactsWere, chainsWere, jointsWere);
            }
        }
    }

    /// <summary>Metres a sleeper's box may be off a moving body's for the body to wake it with no contact (its wheels on that deck, a lift or ramp under it).</summary>
    private const float DeckReach = 1f;

    /// <summary>
    /// Do the two bodies' boxes (their bounds turned into the world) come within <paramref name="margin"/> of each other? Their spheres
    /// alone woke parked ships 60 m apart for good (2026-11-29, thread D's fleet bench: 16 New Horizons, 34 m spheres, each one's
    /// landing feet waking its sleeping neighbour while it settled, which woke the next: none ever slept, 0.6-1 ms a tick of ground contacts).
    /// </summary>
    private static bool BoxesMeet(Construct a, Construct b, float margin) => BoxIn(a, b, margin) && BoxIn(b, a, margin);

    /// <summary>
    /// Is one of <paramref name="a"/>'s moving segments (a lift, a ramp, a drawbridge, a crane's arm) at <paramref name="b"/>'s hull: its centre,
    /// with its spread (as <see cref="JointMovesNear"/>) and <see cref="DeckReach"/>, inside <paramref name="b"/>'s box? A segment swung out of
    /// its body's rest bounds still counts; a turret creeping on a ship 60 m off does not.
    /// </summary>
    private static bool SegMovesBy(Construct a, Construct b)
    {
        var inv = Quaternion.Conjugate(b.Rot);
        for (var j = 0; j < a.JointCount; j++)
        {
            ref var jt = ref a.Joints[j];
            if (jt.Freeform || MathF.Abs(jt.Vel) < 0.05f)
                continue;
            var seg = j + 1;
            var spread = MathF.Sqrt(MathF.Max(a.SegSpin[seg], 0) / MathF.Max(a.SegMass[seg], 1f)) * 2f + 2f + DeckReach;
            var p = Vector3.Transform(a.ToWorld(a.SegNow[seg]) - b.Pos, inv);
            if (p.X >= b.LocalMin.X - spread && p.X <= b.LocalMax.X + spread && p.Y >= b.LocalMin.Y - spread && p.Y <= b.LocalMax.Y + spread
                && p.Z >= b.LocalMin.Z - spread && p.Z <= b.LocalMax.Z + spread)
                return true;
        }
        return false;
    }

    /// <summary>Does <paramref name="b"/>'s box, turned into <paramref name="a"/>'s frame, come within <paramref name="margin"/> of <paramref name="a"/>'s (its rest bounds; joints out of their rest place may reach past them by a little)? One half of the two boxes' separating-axis test.</summary>
    private static bool BoxIn(Construct a, Construct b, float margin)
    {
        var inv = Quaternion.Conjugate(a.Rot);
        var rel = inv * b.Rot;
        var bc = Vector3.Transform(b.Pos + Vector3.Transform((b.LocalMin + b.LocalMax) * 0.5f, b.Rot) - a.Pos, inv);
        var bh = (b.LocalMax - b.LocalMin) * 0.5f;
        var m = Matrix4x4.CreateFromQuaternion(rel);
        var ext = new Vector3(
            MathF.Abs(m.M11) * bh.X + MathF.Abs(m.M21) * bh.Y + MathF.Abs(m.M31) * bh.Z,
            MathF.Abs(m.M12) * bh.X + MathF.Abs(m.M22) * bh.Y + MathF.Abs(m.M32) * bh.Z,
            MathF.Abs(m.M13) * bh.X + MathF.Abs(m.M23) * bh.Y + MathF.Abs(m.M33) * bh.Z) + new Vector3(margin);
        return bc.X - ext.X <= a.LocalMax.X && a.LocalMin.X <= bc.X + ext.X && bc.Y - ext.Y <= a.LocalMax.Y && a.LocalMin.Y <= bc.Y + ext.Y
               && bc.Z - ext.Z <= a.LocalMax.Z && a.LocalMin.Z <= bc.Z + ext.Z;
    }

    /// <summary>Overlap past this (m) between a craft just let go and the ship that held it: still in its cradle (a resting contact sits about <see cref="Slop"/> deep).</summary>
    private const float LooseOverlap = 2 * Slop;

    /// <summary>Steps in a row a craft let go must be clear of the ship that held it before they meet as any two bodies (the first step after the let-go may not pair them yet).</summary>
    private const byte LooseClearSteps = 10;

    /// <summary>
    /// A craft just let go by a dock (<see cref="Construct.LooseFrom"/>) and the ship that held it: a docked craft's pose may lie a
    /// few centimetres into its cradle or the hull round it (carried, they never met), and let go, those pieces caught it, the
    /// friction holding it against its own jets (the Limpet under the Zero Day's keel, the Shuttle in its cradle, in orbit; Karl,
    /// 2026-11-18 and 19). So while the pair overlaps deeper than a resting contact, that step's contacts between them are dropped;
    /// once it has been clear <see cref="LooseClearSteps"/> steps in a row they meet as any two bodies from then on. Meanwhile its frame gives it no deck pull (ConstructFrames.Pull), or it would fall through the hull it lies in. Only a ship out
    /// of the bubble lets go this way (weightless with it, nothing falls through): in a sky a craft on its cradle is held as before.
    /// </summary>
    private static void LooseFromCarrier(Construct a, bool aMoves, Construct b, bool bMoves, int contactsWere, int chainsWere, int jointsWere)
    {
        for (var k = contactsWere; k < _contactCount; k++)
            if (_contacts[k].Gap < -LooseOverlap)
            {
                (_contactCount, _chainCount, LastJointContacts) = (contactsWere, chainsWere, jointsWere);
                a.LooseClear = b.LooseClear = 0;
                return;
            }
        LooseCleared(a, aMoves, b);
        LooseCleared(b, bMoves, a);
    }

    private static void LooseCleared(Construct c, bool moves, Construct from)
    {
        if (c.LooseFrom != from.Id || !moves)
            return; // (only judged while it is stepped: asleep, only the carrier's moving joints are met, not its hull)
        if (++c.LooseClear >= LooseClearSteps)
            (c.LooseFrom, c.LooseClear) = (0, 0);
    }

    // ---- The solver: contacts, motors and limits on generalised velocities ------------------------------------------

    /// <summary>How easily a side moves along <paramref name="d"/> at its contact: the body's share, and each joint's up the chain.</summary>
    private static float EffSide(int body, Vector3 r, Vector3 d, int u0, int un, bool kin = false)
    {
        var e = 0f;
        if (_dyn[body] && !kin)
        {
            var c = _bodies[body];
            var rn = Vector3.Cross(r, d);
            e = c.InvMass + Vector3.Dot(rn, Construct.Mul(_invI[body], rn));
        }
        for (var k = 0; k < un; k++)
        {
            var ud = Vector3.Dot(_chainU[u0 + k], d);
            e += _jInvI[_chainSlot[u0 + k]] * ud * ud;
        }
        return e;
    }

    private static Vector3 VelSide(int body, Vector3 r, int u0, int un)
    {
        var v = Vector3.Zero;
        var c = _bodies[body];
        if (_dyn[body] || c.SpaceShip != 0 || c.CarriedBy != 0 || c.Frame != 0)
            v = c.Vel + Vector3.Cross(c.AngVel, r); // (a ship out of the bubble is posed by its flight, not stepped, but it moves: what touches it meets it at its speed, GameSpaceLaunch.cs; so do cargo carried by its carrier and a body asleep in a moving frame, both posed by what carries them)
        for (var k = 0; k < un; k++)
        {
            int slot = _chainSlot[u0 + k];
            v += _chainU[u0 + k] * _bodies[_slotBody[slot]].Joints[slot - _jBase[_slotBody[slot]]].Vel;
        }
        return v;
    }

    private static void PushSide(int body, Vector3 r, int u0, int un, Vector3 j, bool kin = false)
    {
        var c = _bodies[body];
        if (_dyn[body] && !kin)
        {
            c.Vel += j * c.InvMass;
            c.AngVel += Construct.Mul(_invI[body], Vector3.Cross(r, j));
        }
        for (var k = 0; k < un; k++)
        {
            int slot = _chainSlot[u0 + k];
            _bodies[_slotBody[slot]].Joints[slot - _jBase[_slotBody[slot]]].Vel += _jInvI[slot] * Vector3.Dot(_chainU[u0 + k], j);
        }
    }

    private static float Eff2(in Contact ct, Vector3 d) =>
        EffSide(ct.A, ct.RA, d, ct.UA, ct.NA, ct.KinA) + (ct.B >= 0 ? EffSide(ct.B, ct.RB, d, ct.UB, ct.NB, ct.KinB) : 0);

    private static Vector3 Rel(in Contact ct) =>
        VelSide(ct.A, ct.RA, ct.UA, ct.NA) - (ct.B >= 0 ? VelSide(ct.B, ct.RB, ct.UB, ct.NB) : Vector3.Zero);

    private static void Push2(in Contact ct, Vector3 j)
    {
        PushSide(ct.A, ct.RA, ct.UA, ct.NA, j, ct.KinA);
        if (ct.B >= 0)
            PushSide(ct.B, ct.RB, ct.UB, ct.NB, -j, ct.KinB);
    }

    private static void Solve(float dt)
    {
        var bodies = _bodies;
        // Prepare.
        for (var k = 0; k < _contactCount; k++)
        {
            ref var ct = ref _contacts[k];
            ct.RA = ct.Point - bodies[ct.A].WorldCom;
            ct.RB = ct.B >= 0 ? (ct.TwoPoints ? ct.PointB : ct.Point) - bodies[ct.B].WorldCom : Vector3.Zero;
            var en = Eff2(ct, ct.Normal);
            ct.MassN = en > 1e-9f ? 1f / MathF.Max(1e-6f, en) : 0; // (0: nothing on either side can move there)
            var t1 = MathF.Abs(ct.Normal.X) < 0.9f ? Vector3.Cross(ct.Normal, Vector3.UnitX) : Vector3.Cross(ct.Normal, Vector3.UnitZ);
            t1 = Vector3.Normalize(t1);
            var t2 = Vector3.Cross(ct.Normal, t1);
            ct.T1 = t1;
            ct.T2 = t2;
            var e1 = Eff2(ct, t1);
            var e2 = Eff2(ct, t2);
            ct.MassT1 = e1 > 1e-9f ? 1f / MathF.Max(1e-6f, e1) : 0;
            ct.MassT2 = e2 > 1e-9f ? 1f / MathF.Max(1e-6f, e2) : 0;
            // Speculative: approaching is fine up to the gap; overlap is pushed out a share per tick. A free pivot: its error, a share per tick.
            ct.Bias = ct.Beam > 0 ? ct.Drive : ct.Bilateral ? Math.Clamp(PivotBeta * ct.Gap / dt, -PivotMaxFix, PivotMaxFix)
                : ct.Gap > 0 ? ct.Gap / dt : 0f; // (within the slop or past it: held where it is. Let in further, a block rocks a slop's depth and a stack leans over)
            if (ct.Soft && en > 1e-9f)
            {
                // (the implicit spring row of ConstructFlex.FlexPrep, on two points: a stiff spring on a light piece can't overshoot its own push)
                var soft = dt * (ct.SoftD + dt * ct.SoftK);
                ct.Gamma = soft > 1e-9f ? 1f / soft : 0;
                ct.Bias = ct.Gap * dt * ct.SoftK * ct.Gamma;
                ct.MassN = ct.Gamma > 0 ? 1f / (en + ct.Gamma) : 0;
            }
            if (ct.Gap <= -Slop && !ct.Bilateral)
            {
                var push = MathF.Max(-2.5f, Beta * (ct.Gap + Slop) / dt);
                // Out of the overlap: by a split impulse on a plain body (speed put in by the push would rock a stack until it walks
                // off), by speed on what hangs on joints (a joint's value has no second, position-only set of numbers).
                if (ct.NA + ct.NB == 0)
                    ct.Push = push;
                else
                    ct.Bias = push;
            }
            if (ct.Bounce > 0)
            {
                var close = Vector3.Dot(Rel(ct), ct.Normal);
                if (close < -1f && ct.Gap + close * dt <= 0)
                    ct.Bias = ct.Bounce * close; // (it meets this tick: comes off at that share of the speed)
            }
        }
        WarmStart(dt);
        for (var it = 0; it < Iterations + JointIterations; it++)
        {
            // The joints first (motors, limits), then the contacts: what can't pass through has the last word. The last
            // passes are only the joints and the contacts on jointed constructs (a chain of actuators converges rigid).
            JointRows(bodies);
            ContactRows(it >= Iterations, (it & 1) != 0);
        }
        Array.Clear(_pushV, 0, _bodies.Count);
        Array.Clear(_pushW, 0, _bodies.Count);
        for (var it = 0; it < PushIterations; it++)
            PushRows((it & 1) != 0);
    }

    /// <summary>The split impulse: overlaps pushed out with a motion of their own, separate from the bodies' velocities.</summary>
    private static void PushRows(bool backwards)
    {
        for (var i = 0; i < _contactCount; i++)
        {
            ref var ct = ref _contacts[backwards ? _contactCount - 1 - i : i];
            if (ct.Push >= 0 || ct.MassN <= 0)
                continue;
            var vn = Vector3.Dot(PushVel(ct.A, ct.RA) - (ct.B >= 0 ? PushVel(ct.B, ct.RB) : Vector3.Zero), ct.Normal);
            var old = ct.Jp;
            ct.Jp = MathF.Max(0, old - (vn + ct.Push) * ct.MassN);
            var j = ct.Normal * (ct.Jp - old);
            if (j == Vector3.Zero)
                continue;
            PushSplit(ct.A, ct.RA, j);
            if (ct.B >= 0)
                PushSplit(ct.B, ct.RB, -j);
        }
    }

    private static Vector3 PushVel(int body, Vector3 r) => _dyn[body] ? _pushV[body] + Vector3.Cross(_pushW[body], r) : Vector3.Zero;

    private static void PushSplit(int body, Vector3 r, Vector3 j)
    {
        if (!_dyn[body])
            return;
        _pushV[body] += j * _bodies[body].InvMass;
        _pushW[body] += Construct.Mul(_invI[body], Vector3.Cross(r, j));
    }

    private static void JointRows(IList<Construct> bodies)
    {
        for (var a = 0; a < _activeCount; a++)
        {
            int slot = _active[a];
            var inv = _jInvI[slot];
            if (inv <= 0)
                continue;
            ref var jt = ref bodies[_slotBody[slot]].Joints[slot - _jBase[_slotBody[slot]]];
            var max = _jMotorMax[slot];
            var gamma = _jGamma[slot];
            if (gamma > 0)
            {
                var old = _jP[slot]; // (a flexible joint's spring: soft, so it can't overshoot its own push)
                var d = -(jt.Vel + _jBias[slot] + gamma * old) / (inv + gamma);
                _jP[slot] = old + d;
                jt.Vel += d * inv;
            }
            if (max > 0)
            {
                var old = _jP[slot];
                _jP[slot] = Math.Clamp(old + (_jWant[slot] - jt.Vel) / inv, -max, max);
                jt.Vel += (_jP[slot] - old) * inv;
            }
            if (float.IsFinite(_jLoB[slot]))
            {
                var old = _jLo[slot];
                _jLo[slot] = MathF.Max(0, old + (_jLoB[slot] - jt.Vel) / inv);
                jt.Vel += (_jLo[slot] - old) * inv;
            }
            if (float.IsFinite(_jHiB[slot]))
            {
                var old = _jHi[slot];
                _jHi[slot] = MathF.Min(0, old + (_jHiB[slot] - jt.Vel) / inv);
                jt.Vel += (_jHi[slot] - old) * inv;
            }
            // The body takes back what the joint's motion gained, nothing else (a physics gun's beam pushes on the player). A motor that
            // only holds a load gains none: that weight is on the body already (ArmWeight), and a push from outside on what hangs
            // on it went through the contact. Taking back the holding itself put the arm's weight on the body again, once for
            // each joint in a series.
            var net = (jt.Vel - _jVel0[slot]) / inv;
            var gain = net - _jReacted[slot];
            _jReacted[slot] = net;
            if (gain != 0 && JointReactions && jt.HeldFor == 0)
                React(slot, gain);
        }
    }

    private static void ContactRows(bool jointedOnly, bool backwards)
    {
        // (forwards and backwards in turn: a face's four points, solved in one order only, turn it a little every pass)
        for (var i = 0; i < _contactCount; i++)
        {
            ref var ct = ref _contacts[backwards ? _contactCount - 1 - i : i];
            if (ct.MassN <= 0 || jointedOnly && ct.NA + ct.NB == 0 && !_jrows[ct.A] && (ct.B < 0 || !_jrows[ct.B]))
                continue;
            var rel = Rel(ct);
            var vn = Vector3.Dot(rel, ct.Normal);
            var dj = -(vn + ct.Bias + ct.Gamma * ct.Jn) * ct.MassN;
            if (ct.Bilateral)
            {
                if (ct.Beam > 0)
                {
                    var before = ct.Jn;
                    dj = Math.Clamp(before + dj, -ct.Beam, ct.Beam) - before; // (a physics gun's beam pulls at its strength, no harder)
                }
                ct.Jn += dj; // (a free pivot holds either way)
                Push2(ct, ct.Normal * dj);
                continue;
            }
            var old = ct.Jn;
            ct.Jn = MathF.Max(0, old + dj);
            if (ct.Cap > 0)
                ct.Jn = MathF.Min(ct.Jn, ct.Cap);
            dj = ct.Jn - old;
            if (dj != 0)
                Push2(ct, ct.Normal * dj);
            if (ct.Jn <= 0 && ct.Cap <= 0 || ct.Friction <= 0)
                continue;
            // Friction (two tangents, inside the cone; against B's surface: a turning wheel's tread).
            rel = Rel(ct) - ct.Surf;
            var max = ct.Cap > 0 ? ct.Drag : ct.Friction * ct.Jn;
            var d1 = -Vector3.Dot(rel, ct.T1) * ct.MassT1;
            var o1 = ct.Jt1;
            ct.Jt1 = Math.Clamp(o1 + d1, -max, max);
            var d2 = -Vector3.Dot(rel, ct.T2) * ct.MassT2;
            var o2 = ct.Jt2;
            ct.Jt2 = Math.Clamp(o2 + d2, -max, max);
            var jt = ct.T1 * (ct.Jt1 - o1) + ct.T2 * (ct.Jt2 - o2);
            if (jt != Vector3.Zero)
                Push2(ct, jt);
        }
    }

    // ---- Couplings between constructs (milestone 3; ConstructLinks.cs) ----------------------------------------------

    /// <summary>The coupled pairs this tick and their hitch points (their parts near them don't collide with each other).</summary>
    private static void CouplingExclusions(ConstructWorld world, int n)
    {
        _exCount = 0;
        _exOn = false;
        for (var k = 0; k < world.CouplingCount; k++)
        {
            ref var cp = ref world.Couplings[k];
            if (world.Get(cp.BodyA) is not { } a || world.Get(cp.BodyB) is not { } b || (uint)a.SimIndex >= (uint)n || (uint)b.SimIndex >= (uint)n
                || cp.PartA >= a.PartCount || cp.PartB >= b.PartCount || !ReferenceEquals(_bodies[a.SimIndex], a) || !ReferenceEquals(_bodies[b.SimIndex], b))
                continue;
            _exA[_exCount] = (short)a.SimIndex;
            _exB[_exCount] = (short)b.SimIndex;
            _exPa[_exCount] = ConstructWorld.HitchPoint(a, cp.PartA);
            _exPb[_exCount] = ConstructWorld.HitchPoint(b, cp.PartB);
            _exPartA[_exCount] = cp.PartA;
            _exPartB[_exCount] = cp.PartB;
            _exCount++;
        }
    }

    private static void Exclusion(short i, short j)
    {
        _exOn = false;
        for (var k = 0; k < _exCount; k++)
            if (_exA[k] == i && _exB[k] == j || _exA[k] == j && _exB[k] == i)
            {
                _exOn = true;
                _exP0 = _exPa[k];
                _exP1 = _exPb[k];
                _exPartI = _exA[k] == i ? _exPartA[k] : _exPartB[k];
                _exPartJ = _exA[k] == i ? _exPartB[k] : _exPartA[k];
                return;
            }
    }

    private static bool NearHitch(Vector3 p) =>
        _exOn && (Vector3.DistanceSquared(p, _exP0) < HitchClear * HitchClear || Vector3.DistanceSquared(p, _exP1) < HitchClear * HitchClear);

    /// <summary>
    /// Each coupling's rows in the solve: a tow ball holds the two hitch points together (three rows that push either way:
    /// a free pivot), a chain keeps them within its length (one row that only pulls). Each side moves its body (when it is
    /// free and awake) and every joint up its hitch's chain, like a contact.
    /// </summary>
    private static void CouplingRows(ConstructWorld world, int n, float dt)
    {
        _exOn = false;
        for (var k = 0; k < world.CouplingCount; k++)
        {
            ref var cp = ref world.Couplings[k];
            if (world.Get(cp.BodyA) is not { } a || world.Get(cp.BodyB) is not { } b || (uint)a.SimIndex >= (uint)n || (uint)b.SimIndex >= (uint)n
                || cp.PartA >= a.PartCount || cp.PartB >= b.PartCount || !ReferenceEquals(_bodies[a.SimIndex], a) || !ReferenceEquals(_bodies[b.SimIndex], b))
                continue;
            var pa = ConstructWorld.HitchPoint(a, cp.PartA);
            var pb = ConstructWorld.HitchPoint(b, cp.PartB);
            int sa = a.Parts[cp.PartA].Seg, sb = b.Parts[cp.PartB].Seg;
            short ia = (short)a.SimIndex, ib = (short)b.SimIndex;
            var movesA = _dyn[ia] || sa > 0 && _jact[ia];
            var movesB = _dyn[ib] || sb > 0 && _jact[ib];
            if (!movesA && !movesB)
                continue;
            if (!movesA)
            {
                (a, b, pa, pb, sa, sb, ia, ib) = (b, a, pb, pa, sb, sa, ib, ia);
                movesB = false;
            }
            if (cp.Length > 0)
            {
                var d = pb - pa;
                var dist = d.Length();
                if (dist < cp.Length - 0.5f || dist < 1e-4f)
                    continue; // (slack: nothing to hold)
                Row(a, ia, sa, pa, b, ib, sb, pb, movesB, d / dist, cp.Length - dist, false);
            }
            else
            {
                var e = pa - pb;
                Row(a, ia, sa, pa, b, ib, sb, pb, movesB, Vector3.UnitX, e.X, true);
                Row(a, ia, sa, pa, b, ib, sb, pb, movesB, Vector3.UnitY, e.Y, true);
                Row(a, ia, sa, pa, b, ib, sb, pb, movesB, Vector3.UnitZ, e.Z, true);
            }
        }
        _ = dt;
    }

    private static void Row(Construct a, short ia, int sa, Vector3 pa, Construct b, short ib, int sb, Vector3 pb, bool movesB, Vector3 normal, float gap, bool bilateral)
    {
        if (_contactCount >= MaxContacts)
            return;
        var ua = _chainCount;
        var na = sa > 0 && _jact[ia] ? Chain(a, ia, sa, pa, out _) : 0;
        if (na < 0)
            return;
        _chainCount += na;
        var ub = _chainCount;
        var nb = movesB && sb > 0 && _jact[ib] ? Chain(b, ib, sb, pb, out _) : 0;
        if (nb < 0)
            nb = 0;
        _chainCount += nb;
        if (!Add(ia, movesB ? ib : (short)-1, pa, normal, gap, 0f, ua, na, ub, nb))
            return;
        ref var ct = ref _contacts[_contactCount - 1];
        ct.Bilateral = bilateral;
        ct.TwoPoints = true;
        ct.PointB = pb;
        // pr02: one of a coupled pair held by a physics gun leads, and the other follows on the hitch. Pulled as equals, a
        // heavier or braked partner held the hitch nearly still, so the held one swung about it instead of following the aim.
        var heldA = a.GrabbedBy != 255 && _dyn[ia];
        var heldB = movesB && b.GrabbedBy != 255 && _dyn[ib];
        if (heldA != heldB && movesB)
        {
            ct.KinA = heldA;
            ct.KinB = heldB;
        }
        if (na + nb > 0)
            LastJointContacts--; // (not a contact on a joint's parts)
    }

    /// <summary>A joint's push (from its motor or its stops) taken back by its body: a turn about its axis, or a piston's push along it at its pivot.</summary>
    private static void React(int slot, float impulse)
    {
        var body = _slotBody[slot];
        if (!_dyn[body])
            return;
        var c = _bodies[body];
        if (c.GrabbedBy != 255)
            return; // (the beam holds the body: what swings on it pushes on the beam, not back through a body it re-aims every tick)
        var axis = _jAxis[slot];
        ref var jt = ref c.Joints[slot - _jBase[body]];
        if (jt.Type == JointType.Steering)
            return; // (a steering pivot is the driver's hands on a rack: it doesn't swing the car about)
        if (jt.Slides)
        {
            var j = -axis * impulse;
            c.Vel += j * c.InvMass;
            c.AngVel += Construct.Mul(_invI[body], Vector3.Cross(_jPivot[slot] - c.WorldCom, j));
        }
        else
            c.AngVel -= Construct.Mul(_invI[body], axis * impulse);
    }

    // ---- Integration, joints, sleep -------------------------------------------------------------------------------

    /// <summary>
    /// Moves a body's origin by <paramref name="move"/> (a step's small numbers: its centre's travel and the turn's change of
    /// arm), summed with what floats couldn't hold of its earlier steps (<see cref="Construct.PosRest"/>) in doubles. Far from the
    /// World's origin a float steps by millimetres (2 mm past 16 km, 4 mm past 32 km), and rounding each tick's pose to that
    /// grid kicked resting bodies awake and let slow ones creep or stall (Karl's 4x worlds, 2026-11-19); this keeps the truth.
    /// </summary>
    private static void Place(Construct c, Vector3 move)
    {
        double x = (double)c.Pos.X + c.PosRest.X + move.X, y = (double)c.Pos.Y + c.PosRest.Y + move.Y, z = (double)c.Pos.Z + c.PosRest.Z + move.Z;
        c.Pos = new Vector3((float)x, (float)y, (float)z);
        c.PosRest = new Vector3((float)(x - c.Pos.X), (float)(y - c.Pos.Y), (float)(z - c.Pos.Z));
    }

    /// <summary>
    /// What a free body keeps of its spin each tick for the air's share <paramref name="air"/>: 0.985 in full air (it loses 60% a second), nothing
    /// lost in vacuum, so a ship or a wreck high over a planetoid keeps turning until something stops it (Karl, 2026-11-29: ships to feel their
    /// mass; it had cost every body 60% of its spin a second in space too). Off a planetoid the air is 1 everywhere, as before.
    /// </summary>
    public static float SpinKept(float air) => 1 - 0.015f * Math.Clamp(air, 0, 1);

    /// <summary>A free body's speed limit for the air's share <paramref name="air"/> (<see cref="AirAt"/>): the server's step, and a joined holder's prediction of a held piece (GameSandboxPhysGunSim.cs).</summary>
    public static float TopAt(float air, bool aeroFlying = false) =>
        air >= 1 ? aeroFlying ? AirTable.Current.FlightTop : MaxSpeed : MathF.Min(MaxFlightSpeed, MaxSpeed / MathF.Max(air, 1e-3f));

    /// <summary>The same at a world point (1: no planetoid's air there).</summary>
    private static void Integrate(Construct c, int index, float dt)
    {
        // Gentle damping (air, the axles' losses) keeps a still body from creeping.
        // On a planetoid the air thins with height (AirAt: 1 everywhere else, so nothing changes there): the damping thins
        // with it and the speed limit rises, so a flyer high up can reach the speed it takes to leave the bubble.
        var air = GravityFrames.Point != null ? AirAt(c.WorldCom) : 1f;
        if (!c.AeroFlying)
            c.Vel *= air >= 1 ? 0.999f : 1 - 0.001f * air;
        c.AngVel *= SpinKept(air);
        var top = c.ShapeFlying ? MaxFlightSpeed : TopAt(air, c.AeroFlying); // (a design going fast through air: its shape's drag slows it, no cap, so an entry from orbit comes in fast and heats: ConstructAero.ShapeStep)
        var v2 = c.Vel.LengthSquared();
        if (_struck[index] > top && _struck[index] > c.SpeedKept)
            c.SpeedKept = MathF.Min(_struck[index], MathF.Sqrt(v2)); // (struck by something faster than the limit: it keeps what it was given, slowing as below)
        if (c.SpeedKept > top)
        {
            // Come into the world moving faster than the limit (a piece off a fast ship, the ship's speed): it keeps that speed,
            // slowing as it loses it, never faster again (ConstructRideSpawn.cs).
            var v = MathF.Sqrt(v2);
            if (v > c.SpeedKept)
                c.Vel *= c.SpeedKept / v;
            c.SpeedKept = v > top ? MathF.Min(c.SpeedKept, v) : 0f;
        }
        else if (v2 > top * top)
            c.Vel *= top / MathF.Sqrt(v2);
        var w2 = c.AngVel.LengthSquared();
        if (w2 > MaxSpin * MaxSpin)
            c.AngVel *= MaxSpin / MathF.Sqrt(w2);
        var arm = Vector3.Transform(c.Com, c.Rot);
        var w = c.AngVel + _pushW[index];
        var spin = new Quaternion(w.X, w.Y, w.Z, 0) * c.Rot;
        var rot = new Quaternion(c.Rot.X + 0.5f * dt * spin.X, c.Rot.Y + 0.5f * dt * spin.Y, c.Rot.Z + 0.5f * dt * spin.Z, c.Rot.W + 0.5f * dt * spin.W);
        c.Rot = Quaternion.Normalize(rot);
        Place(c, (c.Vel + _pushV[index]) * dt + arm - Vector3.Transform(c.Com, c.Rot));
        if (!float.IsFinite(c.Pos.X + c.Pos.Y + c.Pos.Z))
        {
            // Never let a bad step poison the world: put it back still.
            c.Pos = c.PrevPos;
            c.PosRest = Vector3.Zero;
            c.Rot = c.PrevRot;
            c.Vel = c.AngVel = Vector3.Zero;
        }
    }

    /// <summary>
    /// <see cref="Integrate"/> for a body in a moving construct's frame (ConstructFrames.cs): the damping, the speed limit and the
    /// spin limit act on its motion through the frame (against the frame's motion at it as the solve met it, <see cref="Construct.FrameV"/>),
    /// never on the frame's own, so a crate on a deck at 200 m/s feels no false drag, no speed ceiling and no false spin; the frame's
    /// part of its motion is the frame's after the frame's own step (its air's damping, its limits). Then the same step as any body.
    /// </summary>
    private static void IntegrateFramed(Construct c, Construct f, int index, float dt)
    {
        var air = Pass == 3 ? 1f : GravityFrames.Point != null ? AirAt(c.WorldCom) : 1f; // (inside a ship's island: the ship's own air)
        var rel = c.Vel - c.FrameV;
        var spinRel = c.AngVel - c.FrameW;
        var solveV = c.FrameV;
        c.FrameV = f.PointVel(c.WorldCom); // (the frame after its step: what the speed through it is measured against from here, Sleep and the carry)
        c.FrameW = f.AngVel;
        if (!c.AeroFlying)
            rel *= air >= 1 ? 0.999f : 1 - 0.001f * air;
        spinRel *= 0.985f;
        if (Pass == 3 ? c.LocalSettles : ShipGravity.Mode != ShipGravityMode.Deck && ShipGravity.Settles(c, f))
        {
            rel *= 0.96f; // (0 g aboard with nobody near: it settles and sleeps, ShipGravity.cs)
            spinRel *= 0.94f;
        }
        var top = TopAt(air, c.AeroFlying);
        var v2 = rel.LengthSquared();
        if (v2 > top * top)
            rel *= top / MathF.Sqrt(v2);
        var w2 = spinRel.LengthSquared();
        if (w2 > MaxSpin * MaxSpin)
            spinRel *= MaxSpin / MathF.Sqrt(w2);
        c.Vel = c.FrameV + rel;
        c.AngVel = c.FrameW + spinRel;
        c.FrameDt += dt; // (stepped: the carry takes its move through the frame)
        var step = (c.Vel + _pushV[index]) * dt;
        // Its move through the frame, summed in small numbers for the carry (ConstructFrames.Carry): a posed frame stood through the
        // step and was met at its motion there; a stepped one moved by its own step's (its centre's velocity and push).
        var fi = f.SimIndex;
        var frameStep = f.SpaceShip != 0 || f.SpaceAway != 0 ? solveV * dt
            : (uint)fi < (uint)_bodies.Count && ReferenceEquals(_bodies[fi], f) && _dyn[fi] ? (f.Vel + _pushV[fi]) * dt : Vector3.Zero;
        c.FrameMove += step - frameStep;
        var arm = Vector3.Transform(c.Com, c.Rot);
        var w = c.AngVel + _pushW[index];
        var spin = new Quaternion(w.X, w.Y, w.Z, 0) * c.Rot;
        var rot = new Quaternion(c.Rot.X + 0.5f * dt * spin.X, c.Rot.Y + 0.5f * dt * spin.Y, c.Rot.Z + 0.5f * dt * spin.Z, c.Rot.W + 0.5f * dt * spin.W);
        c.Rot = Quaternion.Normalize(rot);
        Place(c, step + arm - Vector3.Transform(c.Com, c.Rot));
        if (!float.IsFinite(c.Pos.X + c.Pos.Y + c.Pos.Z))
        {
            c.Pos = c.PrevPos;
            c.PosRest = Vector3.Zero;
            c.Rot = c.PrevRot;
            c.Vel = c.FrameV;
            c.AngVel = c.FrameW;
            c.FrameDt = 0;
        }
    }

    /// <summary>The pull on a body at a point, as its step gives it (the integration above): its frame's in a moving construct, else the world's there.</summary>
    internal static Vector3 BodyPull(Construct c, Vector3 at)
        => c.Framed ? c.FrameG : GravityFrames.Curved || GravityFrames.HookCount > 0 ? ConstructGravity.GravityFor(c, at) : new Vector3(0, -GravityAccel, 0);

    /// <summary>
    /// A joint's load this tick: gravity on what it carries (its segment and everything hanging on it, and the riders),
    /// about its axis (N m) or along it (N), and the inertia it moves with; its axis and pivot in the world.
    /// </summary>
    private static void JointLoad(Construct c, int j, int riders, out float load, out float inertia, out Vector3 axis, out Vector3 pivot, out Vector3 com, out float mass)
    {
        ref var jt = ref c.Joints[j];
        var seg = j + 1;
        c.WorldFrame(jt.ParentSeg, out var pq, out var pt);
        axis = Vector3.Transform(jt.Axis, pq);
        pivot = pt + Vector3.Transform(jt.Pivot, pq);
        mass = c.SegMass[seg] + riders * Construct.RiderMass + c.DeckLoad(seg); // (what stands on it on wheels: ConstructDeck.cs)
        com = c.ToWorld(c.SegNow[seg]); // (as the joints further down stand: PoseCarried)
        var down = BodyPull(c, com) * mass; // (the pull the body falls by: a planetoid's towards its centre, a deck's in a frame; world -Y turned a slewing house on a round world's side against its own arm)
        if (jt.Slides)
        {
            load = Vector3.Dot(down, axis);
            inertia = MathF.Max(mass, 1f);
        }
        else
        {
            var r = com - pivot;
            load = Vector3.Dot(Vector3.Cross(r, down), axis);
            var across = r - axis * Vector3.Dot(r, axis);
            inertia = MathF.Max(mass * (across.LengthSquared() + 0.05f) + c.SegSpin[seg], 0.5f); // (the carried centre's swing, and what spreads round it)
        }
    }

    /// <summary>What a moving joint's motor wants this tick: a speed (turntable), or a speed towards the target its input asks for (the rest).</summary>
    private static float MotorWant(Construct c, in CJoint jt)
    {
        if (!ConstructPower.On(c, jt.DrivePart))
            return 0; // (milestone 3: an electrical construct's motor with no power)
        if (jt.Rail && (jt.ShaftRail || jt.Hold || jt.SpeedMode && jt.Wired))
            return ConstructLinear.Want(c, jt);
        if (jt.Aimed)
        {
            // A gunner (or a sentry) points it (milestone 3, ConstructWeapons.cs): towards the error its gun is off by.
            if (jt.Type == JointType.Turntable)
                return Math.Clamp(jt.AimErr * 6f, -jt.Speed, jt.Speed);
            var aim = Math.Clamp(jt.Angle + jt.AimErr, jt.Min, jt.Max);
            return Math.Clamp((aim - jt.Angle) * 10f, -jt.Speed, jt.Speed);
        }
        if (jt.Type == JointType.Turntable)
            return Math.Clamp(jt.Wired ? jt.Input : PtoTurn(c, jt.Hinge), -1, 1) * jt.Speed;
        float target;
        var input = jt.Wired ? jt.Input : Latched(c, jt) ? 1f : 0f;
        if (jt.Type == JointType.Steering && !jt.Wired)
        {
            // Unwired, a steering pivot follows the driver (c.Steer: right is positive; a turn about +y is to the left).
            var upRest = Vector3.Dot(jt.Axis, Vector3.UnitY) >= 0 ? 1f : -1f;
            target = -c.Steer * upRest;
        }
        else if (jt.Rail)
            target = ConstructLinear.Target(jt);
        else if (jt.Slides)
            target = Math.Clamp(input, 0, 1) * jt.Max;
        else
        {
            input = Math.Clamp(input, -1, 1);
            target = input >= 0 ? input * jt.Max : -input * jt.Min;
        }
        target = Math.Clamp(target, jt.Min, jt.Max);
        return Math.Clamp((target - jt.Angle) * 10f, -jt.Speed, jt.Speed);
    }

    /// <summary>
    /// An unwired turntable on a power take-off (board item cs03): the engine turns it, at its rpm's share of the limiter
    /// (idling: slowly), backwards on a reverse throttle. A wire into it still sets its speed (the engine then powers it).
    /// </summary>
    private static float PtoTurn(Construct c, int hinge)
    {
        if (hinge < 0 || hinge >= c.PartCount || !c.PtoDriven[hinge] || !PtoLive(c) || c.Engine < 0 || c.Engine >= c.PartCount)
            return 0;
        var max = c.EngineDef.MaxRpm;
        return max > 0 ? Math.Clamp(c.Rpm / max, 0, 1) * (DriveThrottle(c) < 0 ? -1 : 1) : 0;
    }

    /// <summary>
    /// The joints before the solve. A passive hinge swings, damped, towards its latch (or holds still while its lock is on)
    /// and falls under gravity. A moving joint is driven by a motor: a position joint (motorised hinge, piston, steering
    /// pivot) towards the angle or extension its input asks for, a turntable at the speed it asks for; the motor pushes
    /// with at most its strength (solved with the contacts) against the load (gravity on everything the joint carries,
    /// players standing on it included), so an overloaded lift sinks and a blocked arm stalls. A joint that isn't a number
    /// any more is put back at rest. Also each segment's frame in the world for this tick.
    /// </summary>
    private static void JointPrep(Construct c, int index, float dt)
    {
        if (c.JointHeld > 0)
            c.JointHeld--;
        c.PoseCarried();
        for (var j = 0; j < c.JointCount; j++)
        {
            ref var jt = ref c.Joints[j];
            if (!float.IsFinite(jt.Angle) || !float.IsFinite(jt.Vel))
            {
                jt.Angle = 0;
                jt.Vel = 0;
            }
            if (jt.Freeform)
            {
                jt.Vel = jt.Angle = 0; // (a freeform weld: nothing to solve)
                continue;
            }
            var seg = j + 1;
            var riders = System.Numerics.BitOperations.PopCount(c.RiderBits[jt.Type == JointType.Flex ? c.LeafSegOf(j) : seg]); // (a flexible joint's parts are on its last segment)
            c.RiderBits[seg] = 0;
            JointLoad(c, j, riders, out var load, out var inertia, out var axis, out var pivot, out var carried, out var mass);
            jt.Load = load;
            var slot = _jBase[index] + j;
            _jAxis[slot] = axis;
            _jPivot[slot] = pivot;
            _jCom[slot] = carried;
            _jMass[slot] = mass;
            _jVel0[slot] = jt.Vel;
            _jReacted[slot] = 0;
            if (jt.HeldFor > 0)
                jt.HeldFor--;
            _jP[slot] = _jLo[slot] = _jHi[slot] = 0;
            _jMotorMax[slot] = 0;
            _jGamma[slot] = 0;
            _jRating[slot] = jt.Strength;
            _jSide[slot] = 0;
            if (jt.Slides && jt.SideLoad > 0)
            {
                // A piston's side load: gravity across its axis on what it carries (and its riders), against what it takes.
                var w = BodyPull(c, carried).Length() * mass; // (the pull JointLoad took: its axis share is the load)
                var across = MathF.Sqrt(MathF.Max(0, w * w - load * load));
                _jSide[slot] = across / jt.SideLoad;
                _jRating[slot] = jt.Strength / MathF.Max(1, _jSide[slot]); // (pushed sideways past what it takes, it holds less along its axis)
            }
            _jWant[slot] = 0;
            _active[_activeCount++] = slot;
            if (jt.FrozenLock)
            {
                jt.Vel = 0; // (frozen on what is behind it: rigid with it, no cost in the solve)
                _jInvI[slot] = 0;
                _jLoB[slot] = _jHiB[slot] = float.NaN;
                continue;
            }
            if (jt.Type == JointType.Flex && jt.Locked)
            {
                jt.Vel = 0; // (a signal locks a flexible joint as it locks a hinge)
                _jInvI[slot] = 0;
                _jLoB[slot] = _jHiB[slot] = float.NaN;
                continue;
            }
            if (jt.Type == JointType.Flex)
                FlexPrep(jt, slot, inertia, dt);
            else if (jt.Type is JointType.Passive or JointType.Slider or JointType.Swivel)
            {
                if (jt.Locked)
                {
                    jt.Vel = 0; // a lock holds it where it is
                    _jInvI[slot] = 0;
                    _jLoB[slot] = _jHiB[slot] = float.NaN;
                    continue;
                }
                if (jt.FreeMoving)
                    jt.Vel *= MathF.Max(0, 1 - ConstructLinear.SliderDrag * dt); // (free to run: only a little drag in its rollers)
                else
                {
                    var target = jt.Open ? (jt.Max >= -jt.Min ? jt.Max : jt.Min) * 0.95f : 0f;
                    jt.Vel += (target - jt.Angle) * 30f * dt;
                    jt.Vel *= MathF.Max(0, 1 - 7f * dt);
                }
            }
            else if (jt.Frozen)
                jt.Ref = jt.Angle; // (held in the world by its pin: the motor lets go)
            else if (ConstructPower.On(c, jt.DrivePart) && !ConstructLinear.LetsGo(c, jt))
                MotorPrep(c, ref jt, slot, dt);
            else
            {
                jt.Vel *= MathF.Max(0, 1 - 2f * dt); // (no power: the motor lets go, a little drag in its gears)
                jt.Ref = jt.Angle; // (power back: it starts from where it is)
                jt.RefSet = true;
            }
            jt.Vel += load / inertia * dt; // the load acts whatever the motor does
            _jInvI[slot] = 1f / inertia;
            _jLoB[slot] = float.IsFinite(jt.Min) ? (jt.Min - jt.Angle) / dt : float.NaN;
            _jHiB[slot] = float.IsFinite(jt.Max) ? (jt.Max - jt.Angle) / dt : float.NaN;
            if (jt.Type == JointType.Flex)
            {
                var reach = FlexReach(c, jt, j);
                _jLoB[slot] = (-reach - jt.Angle) / dt;
                _jHiB[slot] = (reach - jt.Angle) / dt;
            }
        }
        if (c.CouplePairCount > 0)
            CoupleJoints(c, index);
    }

    /// <summary>
    /// The strength model (board item dev-sandbox-actuator-sizes-as01; docs/sandbox/CONSTRUCTS.md, "Actuator sizes and
    /// strength"). A moving joint's motor follows a reference: the target its input asks for (a turntable: the speed),
    /// reached at its speed. The motor holds the joint on it with at most its rating while the joint is on it, so up to
    /// its rating the joint is rigid (a velocity constraint solved with the contacts and the other joints, no spring). A
    /// load above the rating pushes the joint off its reference, and the further off it is the more the motor pushes:
    /// rating x (1 + sqrt(behind / give)), so it settles where that meets the load, give x (load / rating - 1)^2 behind
    /// (a little just over the rating, more and more as the overload grows; "give" is how far at twice the rating). It
    /// never asks to move faster than its speed, so it comes back at its speed when the load goes (and doesn't bounce:
    /// what pushes it off is resisted, what it moves back with is its speed). At OverCap times its rating it slips: the
    /// reference is dragged along. A gunner's aim and a steering pivot keep the plain motor (at most their strength).
    /// </summary>
    private static void MotorPrep(Construct c, ref CJoint jt, int slot, float dt)
    {
        if (jt.Aimed || jt.Type == JointType.Steering)
        {
            _jWant[slot] = MotorWant(c, jt);
            _jMotorMax[slot] = jt.Strength * dt;
            jt.Ref = jt.Angle;
            jt.RefSet = true;
            return;
        }
        var wraps = jt.Type == JointType.Turntable && !float.IsFinite(jt.Min);
        if (!jt.RefSet || !float.IsFinite(jt.Ref))
        {
            jt.Ref = jt.Angle;
            jt.RefSet = true;
        }
        float refVel;
        var turn = jt.Type != JointType.Turntable ? 0f : jt.Wired ? jt.Input : PtoTurn(c, jt.Hinge); // (cs03: an unwired turntable on a power take-off turns with the engine)
        var speed = jt.Speed;
        var free = jt.Type == JointType.Turntable; // (no target: with no input it holds where it is)
        if (jt.Rail)
        {
            // A rail run by speed: a shaft's turning (its speed and force come from the engine), or a Set signal in speed mode; held by its Hold signal.
            free = jt.ShaftRail || jt.Hold || jt.SpeedMode && jt.Wired;
            if (free)
                turn = ConstructLinear.Turn(c, ref jt, ref speed, ref _jRating[slot]);
        }
        if (turn != 0)
            refVel = Math.Clamp(turn, -1, 1) * speed;
        else
        {
            var to = free ? jt.Ref : PositionTarget(c, jt);
            var d = wraps ? World.WrapAngle(to - jt.Ref) : to - jt.Ref;
            refVel = Math.Clamp(d / dt, -jt.Speed, jt.Speed);
        }
        if (jt.Rail && (jt.Ref >= jt.Max && refVel > 0 || jt.Ref <= jt.Min && refVel < 0))
            refVel = 0; // (run by speed and at its stop: it doesn't push the stop at its full force)
        jt.Ref += refVel * dt;
        if (!jt.Wired && jt.Hinge < c.PartCount)
            ToeStop(c, ref jt, refVel);
        if (wraps)
            jt.Ref = World.WrapAngle(jt.Ref);
        else
            jt.Ref = Math.Clamp(jt.Ref, jt.Min, jt.Max);
        var behind = wraps ? World.WrapAngle(jt.Ref - jt.Angle) : jt.Ref - jt.Angle;
        var give = MathF.Max(jt.Give, 1e-3f);
        var lead = give * (OverCap - 1) * (OverCap - 1);
        if (MathF.Abs(behind) > lead)
        {
            // Past OverCap times its rating: it slips (the reference comes along).
            behind = MathF.CopySign(lead, behind);
            jt.Ref = wraps ? World.WrapAngle(jt.Angle + behind) : jt.Angle + behind;
        }
        if (MathF.Abs(behind) > 1e-4f && jt.Vel * behind < 0)
            jt.Vel *= MathF.Max(0, 1 - YieldDamp * dt); // (giving way, damped: it settles on its curve without bouncing)
        _jWant[slot] = Math.Clamp(refVel + behind * RefGain, -speed, speed);
        _jMotorMax[slot] = _jRating[slot] * (1 + MathF.Sqrt(MathF.Abs(behind) / give)) * dt;
    }

    /// <summary>
    /// Where an unwired joint's latch sends it this tick (<see cref="CJoint.Open"/>), but for a two-stage pair (<see cref="JointChain"/>, a
    /// design's boarding ramp): its follower stays in until its leader is open to its end, and its leader stays open until the follower is in.
    /// </summary>
    private static bool Latched(Construct c, in CJoint jt)
    {
        if (jt.Hinge >= c.PartCount)
            return jt.Open;
        switch (c.DefOf(jt.Hinge).JointChain)
        {
            case JointChain.Follows or JointChain.Relays when jt.Open:
            {
                var lead = jt.ParentSeg - 1; // (segment k moves on joint k - 1)
                if (lead < 0 || lead >= c.JointCount)
                    return true;
                ref readonly var l = ref c.Joints[lead];
                return l.Open && (l.Angle >= l.Max - ChainNear || l.Stalled);
            }
            case JointChain.Leads or JointChain.Relays when !jt.Open:
                for (var k = 0; k < c.JointCount; k++)
                {
                    ref readonly var f = ref c.Joints[k];
                    if (f.ParentSeg >= 1 && c.Joints[f.ParentSeg - 1].Hinge == jt.Hinge && f.Hinge < c.PartCount && c.DefOf(f.Hinge).JointChain is JointChain.Follows or JointChain.Relays && f.Angle > f.Min + ChainNear)
                        return true;
                }
                return false;
            default:
                return jt.Open;
        }
    }

    /// <summary>
    /// A boarding ramp's joints (any <see cref="JointChain"/> but None, Karl 2026-11-27) stop where their toe meets the ground, the terrain or
    /// another body: opening, once the segment lags its reference by <see cref="StallLag"/> and barely moves, the reference is held there
    /// (no full force pushing the ramp through or the ship up) and the joint counts as out for its follower (<see cref="Latched"/>), so the
    /// next section runs out only as far as is clear. Read only while the joint is driven; a branch and a field, no query.
    /// </summary>
    private static void ToeStop(Construct c, ref CJoint jt, float refVel)
    {
        if (!jt.Open)
        {
            jt.Stalled = false;
            return;
        }
        if (refVel <= 0 || c.DefOf(jt.Hinge).JointChain == JointChain.None)
            return;
        if (jt.Ref - jt.Angle > StallLag && jt.Vel < jt.Speed * 0.25f)
        {
            jt.Ref = jt.Angle + StallLag;
            jt.Stalled = true;
        }
    }

    private const float StallLag = 0.08f; // how far a ramp's joint lags its reference, held, before it counts as stopped by its toe (radians, or metres)

    private const float ChainNear = 0.02f; // how near its end a two-stage pair's joint counts as there (radians, or metres)

    /// <summary>Where a position joint's input sends it (a motorised hinge, a piston): inside its limits.</summary>
    private static float PositionTarget(Construct c, in CJoint jt)
    {
        var input = jt.Wired ? jt.Input : Latched(c, jt) ? 1f : 0f;
        float target;
        if (jt.Rail)
            target = ConstructLinear.Target(jt);
        else if (jt.Slides)
            target = Math.Clamp(input, 0, 1) * jt.Max;
        else
        {
            input = Math.Clamp(input, -1, 1);
            target = input >= 0 ? input * jt.Max : -input * jt.Min;
        }
        _ = c;
        return Math.Clamp(target, jt.Min, jt.Max);
    }

    /// <summary>After the solve: each joint moves at the speed it was left with, inside its limits.</summary>
    private static void IntegrateJoints(Construct c, int index, float dt)
    {
        var railLoad = 0f;
        for (var j = 0; j < c.JointCount; j++)
        {
            ref var jt = ref c.Joints[j];
            if (jt.Freeform)
                continue;
            if (jt.FrozenLock)
            {
                jt.Vel = 0;
                continue;
            }
            var slot = _jBase[index] + j;
            if (_jMotorMax[slot] > 0 && jt.Motorised) // (not a physics gun's beam on a free joint)
            {
                if (jt.ShaftRail)
                    railLoad += ConstructLinear.CrankLoad(c, jt, MathF.Abs(_jP[slot]) / dt); // (it takes its work off the engine, not the circuit)
                else
                    c.MotorWork += MathF.Abs(_jP[slot] / dt * jt.Vel); // (the power drain: torque x speed, ConstructPower.cs)
                // The load it held (the strength model): what the panel's bar and the tint show, and what overload damage counts.
                jt.Force += (MathF.Abs(_jP[slot]) / dt - jt.Force) * ForceSmooth;
                jt.Over = MathF.Max(jt.Force / MathF.Max(1, _jRating[slot]), _jSide[slot]);
                if (jt.Over > 1 && jt.Hinge < c.PartCount && c.Parts[jt.Hinge].D.OverloadDamage > 0)
                    jt.Strain += c.Parts[jt.Hinge].D.OverloadDamage * (jt.Over - 1) * dt;
            }
            else if (jt.Motorised)
            {
                jt.Force *= 1 - ForceSmooth;
                jt.Over = 0;
            }
            if (jt.Type is JointType.Passive or JointType.Flex or JointType.Slider or JointType.Swivel && jt.Locked)
            {
                jt.Vel = 0;
                continue;
            }
            if (jt.Rail && ConstructLinear.PastStop(ref jt, dt))
                continue; // (the rail under it came off: it runs back in, it doesn't jump)
            var cap = jt.Motorised ? MathF.Max(jt.Speed * 3, 2f) : MaxJointSpin;
            jt.Vel = Math.Clamp(jt.Vel, -cap, cap);
            jt.Angle += jt.Vel * dt;
            if (jt.Type is JointType.Turntable or JointType.Swivel && !float.IsFinite(jt.Min))
                jt.Angle = World.WrapAngle(jt.Angle);
            Limit(ref jt);
            if (jt.Type == JointType.Flex)
                FlexAfter(c, j, slot, dt);
        }
        c.RailLoad = railLoad;
    }

    /// <summary>
    /// A sleeping body with joints: does something ask them to move (a motor's input, the driver's steering, more riders
    /// than a motor can hold)? Then it wakes. Doors and hinges are woken by whatever pushes or opens them.
    /// </summary>
    private static void WakeCheck(Construct c)
    {
        var wake = false;
        for (var j = 0; j < c.JointCount && !wake; j++)
        {
            ref var jt = ref c.Joints[j];
            if (!jt.Motorised || jt.Frozen)
                continue;
            if (MathF.Abs(MotorWant(c, jt)) > 0.05f)
                wake = true;
            else if (jt.BackDrive)
            {
                c.PoseCarried();
                JointLoad(c, j, System.Numerics.BitOperations.PopCount(c.RiderBits[j + 1]), out var load, out _, out _, out _, out _, out _);
                wake = ConstructLinear.LoadMoves(c, jt, load) || MathF.Abs(load) > jt.Strength;
            }
            else if (c.RiderBits[j + 1] != 0 || c.DeckLoad(j + 1) > 0)
            {
                c.PoseCarried();
                JointLoad(c, j, System.Numerics.BitOperations.PopCount(c.RiderBits[j + 1]), out var load, out _, out _, out _, out _, out _);
                jt.Load = load; // (the panel's bar shows what stands on a sleeping lift)
                wake = MathF.Abs(load) > jt.Strength;
            }
        }
        if (wake)
        {
            c.Wake();
            return; // (the riders count in this tick's step)
        }
        for (var s = 0; s <= c.JointCount; s++)
            c.RiderBits[s] = 0;
    }

    private static void Limit(ref CJoint jt)
    {
        if (jt.Angle < jt.Min)
        {
            jt.Angle = jt.Min;
            jt.Vel = MathF.Max(0, jt.Vel);
        }
        else if (jt.Angle > jt.Max)
        {
            jt.Angle = jt.Max;
            jt.Vel = MathF.Min(0, jt.Vel);
        }
    }

    /// <summary>
    /// Bodies resting on each other sleep together: a body's count of still ticks can't pass that of a free body it presses on
    /// (a sleeping body is something else to the solve, and if the bottom of a stack dropped off that way, block by block,
    /// each change shook what stands on it, until it fell). Both ways through the list, so it crosses a chain in one tick.
    /// </summary>
    /// <summary>
    /// Bodies in a stepped frame (ConstructFrames.cs) are given, before the solve, what their frame's air damping will take off it
    /// after the solve (its <see cref="Integrate"/>): a cruising ship's drive puts that back each tick before the solve, so the
    /// hull met its cargo 0.2 m/s a tick faster at 200 m/s than either moved (12 m/s2, more than a deck's friction holds) and
    /// a block on its deck slid aft. The damping is the hull's air, which nothing inside feels; a frame that slows by it
    /// (coasting) still slows its cargo through the contacts.
    /// </summary>
    private static void FrameLead(int n)
    {
        for (var i = 0; i < n; i++)
        {
            if (!_dyn[i])
                continue;
            var c = _bodies[i];
            if (!c.Framed || _world?.Get(c.Frame) is not { } f || (uint)f.SimIndex >= (uint)n || !ReferenceEquals(_bodies[f.SimIndex], f) || !_dyn[f.SimIndex])
                continue;
            var air = GravityFrames.Point != null ? AirAt(f.WorldCom) : 1f;
            var loss = f.AeroFlying ? 0 : air >= 1 ? 0.001f : 0.001f * air;
            var spin = f.AngVel * (1 - SpinKept(air));
            c.Vel += f.Vel * loss + Vector3.Cross(spin, c.WorldCom - f.WorldCom);
            c.AngVel += spin;
        }
    }

    /// <summary>
    /// Does a moving joint of <paramref name="c"/> carry anything near world point <paramref name="at"/> (what its segment carries,
    /// its centre as the joints stand now and its spread, plus <paramref name="reach"/>)? A ship's turret turning on its far side
    /// leaves the cargo asleep in its hold; a tailgate under it does not.
    /// </summary>
    internal static bool JointMovesNear(Construct c, Vector3 at, float reach)
    {
        Vector3? local = null;
        for (var j = 0; j < c.JointCount; j++)
        {
            ref var jt = ref c.Joints[j];
            if (jt.Freeform || MathF.Abs(jt.Vel) < 0.05f)
                continue; // (what Sleep counts as a still joint: an idle Motor Hinge on a Zero Day in orbit creeps at 0.02-0.04 rad/s and woke a heap of bundles beside it every few ticks)
            var seg = j + 1;
            local ??= c.ToLocal(at);
            var spread = MathF.Sqrt(MathF.Max(c.SegSpin[seg], 0) / MathF.Max(c.SegMass[seg], 1f)) * 2f + 2f;
            var r = spread + reach;
            if (Vector3.DistanceSquared(local.Value, c.SegNow[seg]) <= r * r)
                return true;
        }
        return false;
    }

    /// <summary>Bodies in a moving frame that touched the map this step (ConstructFrames.Carry: held by the ground, they leave it).</summary>
    private static void FrameGround()
    {
        for (var i = 0; i < _contactCount; i++)
        {
            ref var ct = ref _contacts[i];
            if (ct.B < 0 && ct.Jn > 0 && _dyn[ct.A] && _bodies[ct.A].Frame != 0)
                _bodies[ct.A].FrameGround = true;
        }
    }

    private static void SleepTogether()
    {
        for (var pass = 0; pass < 2; pass++)
            for (var i = 0; i < _contactCount; i++)
            {
                ref var ct = ref _contacts[pass == 0 ? i : _contactCount - 1 - i];
                if (ct.B < 0 || ct.Jn <= 0 || ct.Bilateral || !_dyn[ct.A] || !_dyn[ct.B])
                    continue;
                Construct a = _bodies[ct.A], b = _bodies[ct.B];
                if (a.Frame == b.Id || b.Frame == a.Id)
                    continue; // (a body at rest in a moving frame sleeps on it: its frame carries it, ConstructFrames.cs)
                a.SleepTicks = b.SleepTicks = Math.Min(a.SleepTicks, b.SleepTicks);
            }
    }

    /// <summary>
    /// A body resting in a moving frame far from the World's origin (aboard a ship in orbit, 30 km out on Caledon): each tick its
    /// world pose and the hull's are rounded to the floats' grain there (2 mm past 16 km) at a new place, so the contacts between
    /// it, the deck and what lies on it see up to a grain of new overlap a tick, a grain times the tick rate of speed (0.12 m/s at
    /// 30 km) and that over its size of spin. That failed the still test for ever: a heap of Material Bundles spilled in a ship in
    /// orbit never slept (Karl's F9 recording over Caledon, 2026-11-21: 100 bundles awake, 2.5 ms of physics a tick). The test
    /// allows that much; asleep, the frame carries it with no step and no rounding against the hull.
    /// </summary>
    private static void FrameGrainStill(Construct c, ref float still2, ref float spin2)
    {
        var p = c.Pos;
        var far = MathF.Max(MathF.Abs(p.X), MathF.Max(MathF.Abs(p.Y), MathF.Abs(p.Z)));
        var jitter = 4f * (MathF.BitIncrement(far) - far) * World.TickRate; // (its pose's and the hull's rounding, a tick apart, and the solver's answer to it: a heap's peaks, measured)
        still2 = MathF.Max(still2, jitter * jitter);
        var turn = jitter / MathF.Max(0.5f * c.Radius, 0.1f); // (pushed at its corners: about half its bounding radius out)
        spin2 = MathF.Max(spin2, turn * turn);
    }

    /// <summary>
    /// Does <paramref name="c"/>'s frame carry it more than a float's grain a tick where it is, so its world pose rounds anew each
    /// tick? (Was a 1 m/s gate: 30 km out a frame creeping at 0.5 m/s moves 8 mm a tick, past the 2-4 mm grain, and a heap aboard a
    /// ship docking slowly never slept.)
    /// </summary>
    private static bool FrameOutGrains(Construct c)
    {
        var p = c.Pos;
        var far = MathF.Max(MathF.Abs(p.X), MathF.Max(MathF.Abs(p.Y), MathF.Abs(p.Z)));
        var grain = (MathF.BitIncrement(far) - far) * World.TickRate;
        return c.FrameV.LengthSquared() > grain * grain;
    }

    /// <summary>Does a body touching a sleeper move enough to wake it (through their shared frame when <paramref name="inFrame"/>, with its grain allowed: <see cref="FrameGrainStill"/>)?</summary>
    private static bool MovesToWake(Construct c, bool inFrame)
    {
        var v = inFrame ? c.Vel - c.FrameV : c.Vel;
        var w = inFrame ? c.AngVel - c.FrameW : c.AngVel;
        float still2 = StillSpeed2, spin2 = StillSpeed2;
        if (inFrame && FrameOutGrains(c))
            FrameGrainStill(c, ref still2, ref spin2);
        return v.LengthSquared() >= still2 || w.LengthSquared() >= spin2;
    }

    /// <summary>Every joint still and no motor pushing: the joint half of <see cref="Sleep"/>'s test.</summary>
    private static bool JointsStill(Construct c)
    {
        for (var j = 0; j < c.JointCount; j++)
        {
            ref var jt = ref c.Joints[j];
            if (jt.Freeform)
                continue;
            if (!jt.Motorised)
                return false; // (a free hinge swings with the ship's turns and burns, and is pushed by what hits it: always stepped)
            var lim = jt.Motorised && jt.Speed > 0 ? Math.Clamp(jt.Speed * 0.5f, 0.005f, 0.05f) : 0.05f;
            if (!(MathF.Abs(jt.Vel) < lim && (!jt.Motorised || jt.Frozen || MathF.Abs(MotorWant(c, jt)) <= lim && jt.Over <= 1)))
                return false;
        }
        return true;
    }

    private static void Sleep(Construct c)
    {
        // (a long body's far end moves at its spin times its length: a 300 m hull is not still at what a buggy is)
        var still2 = Pass == 2 && c.FarRate > 1 ? StillSpeed2 * c.FarRate * c.FarRate : StillSpeed2; // (a far body's coarse step jitters more: nobody is near to see it creep: ConstructFar.cs)
        var framed = c.Framed; // (in a moving construct's frame: still in it, not in the world, ConstructFrames.cs)
        var v = framed ? c.Vel - c.FrameV : c.Vel;
        var w = framed ? c.AngVel - c.FrameW : c.AngVel;
        var spin2 = still2;
        if (framed && FrameOutGrains(c))
            FrameGrainStill(c, ref still2, ref spin2);
        var still = c.Anchored || v.LengthSquared() < still2 && w.LengthSquared() * MathF.Max(1, c.Radius * c.Radius / 64f) < spin2;
        still &= (!c.Driven || (c.Throttle == 0 && c.SteerInput == 0 && c.LiftInput == 0 && c.RollInput == 0)) && !(c.EngineWired && c.EngineSignal != 0) && c.SteerSignal == 0 && !c.HoverOn && !c.ActiveSignal && !c.StabLive && c.ThrustShow <= 0 && !c.RotorLive;
        for (var j = 0; j < c.JointCount && still; j++)
        {
            ref var jt = ref c.Joints[j];
            // (a slow motor, an armour plate's rams at 4 cm/s, is still moving under 5 cm/s: its own half speed counts, 2026-11-27)
            var lim = jt.Motorised && jt.Speed > 0 ? Math.Clamp(jt.Speed * 0.5f, 0.005f, 0.05f) : 0.05f;
            still = MathF.Abs(jt.Vel) < lim && (!jt.Motorised || jt.Frozen || MathF.Abs(MotorWant(c, jt)) <= lim && jt.Over <= 1); // (a stalled or overloaded motor still pushes)
        }
        if (!still)
        {
            c.SleepTicks = 0;
            return;
        }
        c.SleepTicks += Pass == 2 && c.FarRate > 1 ? c.FarRate : 1; // (a far body's step is that many ticks: ConstructFar.cs)
        if (c.SleepTicks >= SleepAfterTicks)
        {
            c.Asleep = true;
            (c.Vel, c.AngVel) = framed ? (c.FrameV, c.FrameW) : (Vector3.Zero, Vector3.Zero); // (asleep in a frame: carried by it, ConstructFrames.Carry)
            for (var j = 0; j < c.JointCount; j++)
            {
                c.Joints[j].Vel = 0;
                c.Joints[j].CoupleSet = false;
            }
            c.RailLoad = 0;
            // (a big world steps it no more: its last two poses are made the same, so the host draws it still)
            c.PrevPos = c.Pos;
            c.PrevRot = c.Rot;
            for (var j = 0; j < c.JointCount; j++)
                c.Joints[j].PrevAngle = c.Joints[j].Angle;
        }
    }
}
