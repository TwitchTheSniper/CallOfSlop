using System.Numerics;

namespace CallOfSlop;

/// <summary>What its keys mean (the "keys" setting; a saved number, so add at the end). A stabilizer works out what it can do by itself; this is only how the seat asks.</summary>
public enum FlightPattern : byte
{
    Auto, // from what it found: wings make it a plane, nozzles a rocket, anything else a rotorcraft
    Rotorcraft, // anything that hangs on its thrust or floats: quadcopters, helicopters, hover platforms, airships
    Plane,
    Rocket,
    Ship, // a ship in every direction: no level held, the nose follows the seat's look, the keys push it along its own axes and stop it when let go
}

/// <summary>What the autopilot holds (the "apMode" setting; a saved number, so add at the end).</summary>
public enum FlightMode : byte
{
    Altitude,
    Heading,
    Hover,
    Waypoint,
    Home,
}

/// <summary>One Flight Stabilizer's loops (with the construct's caches; the state goes with its part by index). The first on a construct flies it; the others stand by.</summary>
public struct CStab
{
    public ushort Part;
    public ushort WiredIn; // bit k: something is wired into input port k
    public ushort Refit; // ticks to the next look at what has died or moved
    public bool Fitted; // the mix stands for the construct as it is

    public Vector3 Inertia; // kg m2 about its right, its forward, its up
    public Vector3 Turning; // N m: about half of all its effectors could twist it by, about its loops' axes (pitch, roll, yaw): what Ship keys count on to stop a turn in time
    public float Gap; // m: under it, for its landing assist
    public int GapTick;
    public float Spool; // s: the slowest thruster it works
    public bool HasRcs; // it has RCS jets by name (a design's nozzles): their spool paces its turns
    public float TurnSpool; // s: the slowest RCS jet it turns on (Spool when it has none): the attitude loop's pace on Ship keys, so slow drives don't slow its turns
    public float UpForce, FrontForce; // N: all it can push up, and on, now
    public float BackForce; // N: all it can push back (its retros, its RCS), now
    public bool Flipping; // Ship keys: turning its stern into the way it goes and braking on its main drive (flip and burn)
    public ushort FlipRef; // out in space: the ship or station it stops against (0: none near)
    public byte FlipLook; // ticks to its next look for one
    public Vector3 Auth; // a joint gimbal on the pitch, yaw or roll output: N m for a unit of output at full thrust, by its loops' axes (pitch, roll, yaw); 0: not known
    public Vector3 Most; // the most of a unit such a joint is asked to go
    public bool Repulsors; // most of its lift is repulsors: height is the gap under them
    public float RepulsorRange;

    // The loops
    public Vector3 Integral; // pitch, roll, yaw
    public Vector2 Lean; // radians: the lean a steady drift has worked out (forward, right)
    public float AltIntegral;
    public float HoldAlt, HoldHead;
    public Vector3 HoldPos; // the point it holds or flies to; only the way along the ground to it counts
    public bool Settling; // Ship keys: let go and still coasting to a stop, so HoldPos follows it until it is still (a push or a hit is flown back from)
    public Vector3 North; // what its headings are measured from: on a round world carried along with it, so a held heading is a great circle and there is no pole
    public bool AltHeld, HeadHeld, PosHeld, ApWas;
    public bool Rising; // Shift let go and still climbing: where it stops, if over the height held, is held instead (ConstructFlight, "The height")
    public float AltCfg, HeadCfg; // the settings when last read: a change takes over from the pilot's nudges
    public float Landed; // s: asked down and not going down
    public float HomeWas; // the "set home" input last tick
    public byte NumberTick; // wired numbers reach the settings twice a second, not every tick
}

public sealed partial class Construct
{
    public CStab[] Stabs = [];
    public int StabCount;
    public FlightEffectors? Effectors; // what the first stabilizer found (made when there is one)
    public bool StabLive; // a stabilizer is at work this tick: it stays awake
    public bool CrewAims; // an AI crew flies it (ConstructShipAi.cs): its stabilizer turns to the crew pilot's look as if on Mouse aim. Server only, never saved
    public bool StabOwns; // this tick the stabilizer has set its effectors (a wrecked one sets nothing: they go back to their wires and the driver)
    public Vector3 GyroNow; // N m, world: what the gyro asks for this tick
    public bool HasFlightDiag, DiagSent; // a Flight Diagnostic Panel is on it; clients were last told something non-zero
    public Vector4 StabErr; // the loops' errors now: pitch and roll degrees, yaw degrees a second, climb m/s (a Flight Diagnostic Panel; on clients too)
    public float StabBurn = -1, StabVent; // what it asks of the burners (below 0: nothing) and the cells' vents
}

/// <summary>
/// Flight Stabilizers (docs/sandbox/CONSTRUCTS.md, "Flight control"), server, in the logic step. The first on a construct flies it, from its seat (linked, else the construct's) or a drone's
/// receiver. Sensors are built in: its own frame is what it reads, so it is mounted level and facing forward. When the structure changes it looks over the construct for everything it can
/// command (<see cref="ConstructEffectors"/>) and what a unit of each does from where it sits. Each tick: what is asked (<see cref="Ask"/>), what the autopilot takes over, an attitude and a
/// rate loop per axis, a height loop, then a demand of force and torque shared among them all by least squares inside their limits (<see cref="Mix"/>). So four jets in any spacing, six,
/// a lopsided eight, or one rotor and a tail rotor fly on the same part with no wiring. Its sixteen named outputs still carry the same demands for anything wired by hand. Nothing allocates.
/// </summary>
public static partial class ConstructFlight
{
    public const int MaxStabs = 8;
    private const int RefitTicks = World.TickRate / 2;

    public const int InSeat = 0, InThrottle = 1, InPitch = 2, InYaw = 3, InRoll = 4, InLift = 5, InAutopilot = 6, InMode = 7, InAltitude = 8, InHeading = 9, InWaypointX = 10, InWaypointZ = 11, InSetHome = 12;
    public static readonly string[] InPorts = ["seat", "throttle", "pitch", "yaw", "roll", "lift", "autopilot", "mode", "altitude", "heading", "waypoint x", "waypoint z", "set home"]; // (add at the end: a link names its port by index)

    public const int OutThrottle = 0, OutReverse = 1, OutLift = 2, OutVent = 3, OutPitch = 4, OutYaw = 5, OutRoll = 6, OutLeftAileron = 7, OutRightAileron = 8, OutFlaps = 9, OutFrontLeft = 10, OutFrontRight = 11, OutRearLeft = 12, OutRearRight = 13, OutStrafeLeft = 14, OutStrafeRight = 15, OutFire = 16;
    public static readonly string[] OutPorts = ["throttle", "reverse", "lift", "vent", "pitch", "yaw", "roll", "left aileron", "right aileron", "flaps", "front left", "front right", "rear left", "rear right", "strafe left", "strafe right", "fire"]; // (add at the end, up to LogicBlocks.PortWidth, which also sizes every wide part: a link names its port by index)

    /// <summary>
    /// The ports a player seldom needs: a stabilizer finds what it flies by itself, so the linking tool shows only the seat, the main axes, the autopilot switch and the fire key
    /// unless its key is held (or a link is already on one). The rest still work and keep their numbers.
    /// </summary>
    public static bool Advanced(string port, bool input) => input
        ? port is "mode" or "altitude" or "heading" or "waypoint x" or "waypoint z" or "set home"
        : port is "vent" or "left aileron" or "right aileron" or "flaps" or "front left" or "front right" or "rear left" or "rear right" or "strafe left" or "strafe right";

    /// <summary>The limits while their settings are 0: the most it tilts (degrees), turns (degrees a second), climbs and goes (m/s).</summary>
    private static readonly Vector4 RotorLimits = new(30, 90, 8, 30), ShipLimits = new(5, 12, 3, 15), PlaneLimits = new(45, 30, 20, 120), RocketLimits = new(25, 30, 30, 300), SpaceLimits = new(80, 30, 10, 40);

    private const float LoopPlane = 1.5f, LoopRocket = 1.5f, LoopRotor = 2.5f; // (1/s: how fast an attitude comes back where nothing it knows answers it)
    private const float PlaneSpeed = 40f; // m/s: a surface's gain falls with the square of the speed past this
    private const float MinCos = 0.5f; // past this lean the height loop stops adding thrust for it
    private const float MinMargin = 0.05f; // rad: the lean left to a craft with no thrust to spare
    private const float GimbalMost = 0.35f; // rad: past this a gimbal's joint isn't asked to go
    private const float LeanErr = 3f; // m/s: a drift's lean is worked out no faster for more than this (braking from speed isn't a drift)
    private const int MixSteps = 3; // rounds of putting back what the limits took off
    private const int ShipMixSteps = 5, ShipMixWeighted = 4; // on Ship keys: more rounds, full weight until the last two (else an honest push stopped at two thirds: 2026-11-29)
    private const float ShipRateLag = 0.5f; // on Ship keys the rate loop's gain times its turning jets' spool at most (0.5: about 0.7 of critical damping)
    private const float ShipStill = 1f; // m/s over the ground: under this a ship let go holds its place
    private const float ShipBrakeShare = 0.5f; // of what its retros can do, a ship flying to a point brakes on: the rest is left for what it misjudged
    private const float DemandOver = 2f; // on Ship keys a row asks at most this many times all it has that way (over, so what can reach its limit does: at 1.25 the Zero Day's retros made 48% against 71%)
    private const float WeakWay = 0.4f; // a translation row whose strongest jet that way is under this share of its scale is "weak" that way (retros, dorsal RCS)

    /// <summary>With the caches: the stabilizers on it, what is wired into each, and (the first's) what it can command.</summary>
    public static void Build(Construct c)
    {
        var n = 0;
        foreach (var i in c.Specials) // (stabilizers and panels are special parts)
            if (c.Parts[i].D.Logic == CLogic.FlightStabilizer)
                n++;
        n = Math.Min(n, MaxStabs);
        if (n == 0)
        {
            c.StabCount = 0;
            c.StabLive = false;
            c.StabBurn = -1;
            return;
        }
        Span<CStab> keep = stackalloc CStab[MaxStabs];
        var had = Math.Min(c.StabCount, MaxStabs);
        for (var k = 0; k < had; k++)
            keep[k] = c.Stabs[k];
        if (c.Stabs.Length < n)
            c.Stabs = new CStab[n];
        c.StabCount = 0;
        foreach (var i in c.Specials)
        {
            if (c.StabCount >= n)
                break;
            if (c.Parts[i].D.Logic != CLogic.FlightStabilizer || !c.Parts[i].Working)
                continue;
            ref var s = ref c.Stabs[c.StabCount];
            s = default;
            for (var k = 0; k < had; k++)
                if (keep[k].Part == i)
                    s = keep[k];
            s.Part = (ushort)i;
            s.Fitted = false;
            s.WiredIn = 0;
            for (var w = 0; w < c.WireCount; w++)
                if (c.Wires[w].To == i)
                    s.WiredIn |= (ushort)(1 << Math.Min((int)c.Wires[w].ToPort, 15));
            c.StabCount++;
        }
        c.HasFlightDiag = false;
        foreach (var i in c.Specials)
            foreach (var pd in c.Parts[i].D.Panels)
                c.HasFlightDiag |= pd.Source == "flight.diagnostic";
        c.Effectors ??= new FlightEffectors();
        ConstructEffectors.Scan(c, c.Effectors);
        if (c.StabCount > 0)
            Refit(c, ref c.Stabs[0], c.Effectors, KeysOf(c, c.Parts[c.Stabs[0].Part], c.Parts[c.Stabs[0].Part].D));
    }

    private static int IndexOf(Construct c, int part)
    {
        for (var k = 0; k < c.StabCount; k++)
            if (c.Stabs[k].Part == part)
                return k;
        return -1;
    }

    /// <summary>Is a stabilizer's output linked to anything?</summary>
    public static bool Reaches(Construct c, int part)
    {
        for (var k = 0; k < c.WireCount; k++)
            if (c.Wires[k].From == part)
                return true;
        return false;
    }

    /// <summary>The seat a stabilizer takes its orders from: linked to it, else the construct's first (a helm before it).</summary>
    public static int SeatFor(Construct c, int part)
    {
        var seat = ConstructModules.SeatOf(c, part);
        if (seat >= 0)
            return seat;
        for (var i = 0; i < c.PartCount; i++)
            if (c.Parts[i].D.Role == PartRole.Seat && c.Parts[i].Working && (seat < 0 || c.Parts[i].D.Helm && !c.Parts[seat].D.Helm))
                seat = i;
        return seat;
    }

    private static float Rad(float degrees) => degrees * MathF.PI / 180f;

    private static float Wrap(float a)
    {
        a %= MathF.Tau;
        return a > MathF.PI ? a - MathF.Tau : a < -MathF.PI ? a + MathF.Tau : a;
    }

    /// <summary>A per cent gain of the auto value (0: auto).</summary>
    private static float Gain(in CPart p, ConstructPartDef d, CfgKey k)
    {
        var v = ConstructConfig.Get(p, d, k, 0);
        return v > 0 ? v / 100f : 1f;
    }

    /// <summary>The throttle as its curve has it: above 0 finer low down, below 0 finer high up.</summary>
    private static float Curved(float x, float curve) => curve == 0 ? x : curve > 0 ? MathF.Pow(x, 1 + curve / 50f) : 1 - MathF.Pow(1 - x, 1 - curve / 50f);

    private static readonly Vector3[] Presets = [new(1, 1, 1), new(0.6f, 0.75f, 0.7f), new(1.5f, 1.25f, 1.2f)]; // Normal, Docile, Sport: x the rates, y the responses, z the limits

    private static float Setting(in CPart p, ConstructPartDef d, CfgKey k, float limit)
    {
        var v = ConstructConfig.Get(p, d, k, 0);
        return v > 0 ? v : limit;
    }

    /// <summary>What the driver's HUD says the keys do.</summary>
    public static string KeyHint(Construct c)
    {
        if (c.StabCount == 0)
            return SandboxKeys.Fly;
        ref var p = ref c.Parts[c.Stabs[0].Part];
        return KeysOf(c, p, p.D) switch
        {
            FlightPattern.Plane => SandboxKeys.FlyPlane,
            FlightPattern.Rocket => SandboxKeys.FlyRocket,
            FlightPattern.Ship => ConstructConfig.Get(p, p.D, CfgKey.MouseAim, 0) >= 0.5f && !LevelOffShip(c, p, p.D) ? SandboxKeys.FlyShip : SandboxKeys.FlyShipKeys,
            _ => SandboxKeys.FlyRotor,
        };
    }

    /// <summary>The keys it answers to: what the setting says, or on Auto what it found.</summary>
    public static FlightPattern KeysOf(Construct c, in CPart p, ConstructPartDef d)
    {
        var set = (FlightPattern)Math.Clamp((int)ConstructConfig.Get(p, d, CfgKey.Keys, 0), 0, (int)FlightPattern.Ship);
        if (set != FlightPattern.Auto)
            return set;
        var f = c.Effectors;
        return f == null ? FlightPattern.Rotorcraft : f.Winged(Quaternion.Conjugate(Rot24.Quat(p.Rot))) ? FlightPattern.Plane : f.Gimbals > 0 ? FlightPattern.Rocket : FlightPattern.Rotorcraft;
    }

    /// <summary>
    /// The mix, for the construct as it is: what a unit of each effector does in the stabilizer's frame, each row on one scale, and the least squares share of each row, A^T (A A^T)^-1. A row nothing
    /// much answers is left out (four thrusters all pushing up have no yaw: the gyro has it). Runs when the structure changes, or something died or woke, or the centre of mass moved.
    /// </summary>
    private static void Refit(Construct c, ref CStab s, FlightEffectors f, FlightPattern pattern)
    {
        ref var me = ref c.Parts[s.Part];
        var frame = Rot24.Quat(me.Rot);
        var inv = Quaternion.Conjugate(frame);
        s.Fitted = true;
        s.Spool = 0;
        s.TurnSpool = 0;
        s.Auth = default;
        s.Most = Vector3.One;
        s.Repulsors = false;
        f.ComFitted = c.Com;
        var repulsorForce = 0f;
        var upForce = 0f;
        var turning = Vector3.Zero;
        var n = f.Count;
        var a = f.A;
        ulong aliveA = 0, aliveB = 0;
        for (var k = 0; k < n; k++)
        {
            ref var e = ref f.Items[k];
            var live = e.Auth > 0 || e.Kind is EffectorKind.Gimbal or EffectorKind.Cyclic or EffectorKind.Surface; // (a nozzle has no authority until it is lit, a surface until it moves, and they are no less there)
            if (live)
            {
                if (k < 64)
                    aliveA |= 1ul << k;
                else
                    aliveB |= 1ul << (k - 64);
            }
            var force = Vector3.Transform(e.Force, inv);
            var torque = Vector3.Transform(Vector3.Cross(e.At - c.Com, e.Force) + e.Torque, inv);
            var at = k * FlightEffectors.Rows;
            var share = live ? 1f : 0f;
            var turns = e.Kind is EffectorKind.Gimbal or EffectorKind.Cyclic ? 0f : share; // (a nozzle or a disc tipping is for turning: the push it leans is small, and a craft isn't flown on it)
            a[at + FlightEffectors.Forward] = -force.Z * turns;
            a[at + FlightEffectors.Up] = force.Y * turns;
            a[at + FlightEffectors.Right] = force.X * turns;
            a[at + FlightEffectors.Pitch] = torque.X * share;
            a[at + FlightEffectors.Roll] = -torque.Z * share;
            a[at + FlightEffectors.Yaw] = -torque.Y * share;
            turning += new Vector3(MathF.Abs(torque.X), MathF.Abs(torque.Z), MathF.Abs(torque.Y)) * share;
            if (e.Kind is EffectorKind.Thruster or EffectorKind.Repulsor or EffectorKind.Rotor && live)
            {
                upForce += MathF.Max(0, force.Y);
                s.Spool = MathF.Max(s.Spool, c.Parts[e.Part].D.Rotor is { } rotor ? rotor.Heli ? 0 : rotor.Spool : c.Parts[e.Part].D.ThrustSpool); // (a helicopter's blades take a while to wind up; then its pitch answers at once)
                if (e.Rcs)
                    s.TurnSpool = MathF.Max(s.TurnSpool, c.Parts[e.Part].D.ThrustSpool);
            }
            if (e.Kind == EffectorKind.Repulsor && live)
            {
                repulsorForce += MathF.Max(0, force.Y);
                s.RepulsorRange = c.Parts[e.Part].D.RepulsorRange;
            }
        }
        s.Turning = turning * 0.5f; // (each way: about half of them push it)
        s.HasRcs = s.TurnSpool > 0;
        if (!s.HasRcs)
            s.TurnSpool = s.Spool;
        f.AliveA = aliveA;
        f.AliveB = aliveB;
        s.Repulsors = repulsorForce > 0.5f * upForce && upForce > 0;
        for (var w = 0; w < c.WireCount; w++)
        {
            ref var wire = ref c.Wires[w];
            if (wire.From == s.Part && wire.FromPort is OutPitch or OutYaw or OutRoll && wire.To < c.PartCount && c.Parts[wire.To].D.ThrustGimbal <= 0)
                GimbalAuth(c, ref s, wire.To, wire.FromPort, pattern, inv);
        }
        Solve(f, pattern, c.CellCount > 0);
        s.UpForce = 0;
        s.FrontForce = 0;
        s.BackForce = 0;
        for (var k = 0; k < n; k++)
        {
            s.UpForce += MathF.Max(0, a[k * FlightEffectors.Rows + FlightEffectors.Up]) * f.Scale[FlightEffectors.Up];
            s.FrontForce += MathF.Max(0, a[k * FlightEffectors.Rows + FlightEffectors.Forward]) * f.Scale[FlightEffectors.Forward];
            s.BackForce += MathF.Max(0, -a[k * FlightEffectors.Rows + FlightEffectors.Forward]) * f.Scale[FlightEffectors.Forward];
        }
        Vector3 unit;
        unit.X = Inertia(c, Vector3.Transform(Vector3.UnitX, frame));
        unit.Y = Inertia(c, Vector3.Transform(-Vector3.UnitZ, frame));
        unit.Z = Inertia(c, Vector3.Transform(Vector3.UnitY, frame));
        s.Inertia = unit;
    }

    /// <summary>The rows on one scale, the rows that count, and P = A^T (A A^T + a little)^-1.</summary>
    private static void Solve(FlightEffectors f, FlightPattern pattern, bool floats)
    {
        const int R = FlightEffectors.Rows;
        var n = f.Count;
        var a = f.A;
        Span<float> scale = stackalloc float[R];
        scale.Clear();
        for (var k = 0; k < n * R; k++)
            scale[k % R] = MathF.Max(scale[k % R], MathF.Abs(a[k]));
        Span<int> ways = stackalloc int[R];
        ways.Clear();
        for (var k = 0; k < n * R; k++)
            ways[k % R] |= a[k] > 0 ? 1 : a[k] < 0 ? 2 : 0;
        var rotor = pattern == FlightPattern.Rotorcraft;
        var forces = MathF.Max(scale[0], MathF.Max(scale[1], scale[2]));
        // The strongest turn of anything but a gyro: a gyro turns about one axis only, so a big one (the Docket's) made roll and pitch
        // look like crumbs beside its yaw and switched them off (Q/E did nothing). A row is left out when it is small beside the turns
        // the jets make; a row a gyro answers is kept by its own scale.
        var torques = 0f;
        for (var k = 0; k < n; k++)
            if (f.Items[k].Kind != EffectorKind.Gyro)
                for (var r = 3; r < 6; r++)
                    torques = MathF.Max(torques, MathF.Abs(a[k * R + r]));
        f.Can = 0;
        for (var r = 0; r < R; r++)
        {
            var off = scale[r] <= 0 || scale[r] < 0.05f * (r < 3 ? forces : torques);
            off |= pattern == FlightPattern.Plane && r is FlightEffectors.Up or FlightEffectors.Right || pattern == FlightPattern.Rocket && r is FlightEffectors.Forward or FlightEffectors.Right;
            if (rotor && r is FlightEffectors.Forward or FlightEffectors.Right && !(ways[r] == 3 || floats))
                off = true; // (a tail rotor pushes one way: that is a turn, not a way of going sideways, and the craft leans instead)
            if (off)
                scale[r] = 0;
            else
                f.Can |= 1 << r;
            f.Scale[r] = scale[r];
        }
        for (var k = 0; k < n; k++)
            for (var r = 0; r < R; r++)
                a[k * R + r] = scale[r] > 0 ? a[k * R + r] / scale[r] : 0;
        for (var r = 0; r < 3; r++)
        {
            // The strongest single push each way along each translation row, on its scale (one of the two is 1): which way it is weak.
            float pos = 0, neg = 0;
            for (var k = 0; k < n; k++)
            {
                pos = MathF.Max(pos, a[k * R + r]);
                neg = MathF.Max(neg, -a[k * R + r]);
            }
            f.PeakPos[r] = pos;
            f.PeakNeg[r] = neg;
        }
        // Each effector's share of the least that does what is asked: the least sum of squared throttles, which leans on the strongest
        // jets for everything. On Ship keys the first share is the least sum of squared forces instead, so a turn goes to the jets with
        // the longest levers (the RCS) and a main drive fires to go its way, not to turn; what they can't do (out of reach, limits) is
        // made up as before (Karl, 2026-11-18: the Zero Day turned on its drive bells and retros, so they flamed with its dampeners off).
        Span<float> lean = stackalloc float[n];
        lean.Fill(1);
        Shares(f, a, scale, lean, f.P);
        f.Leans = false;
        f.RcsNamed = false;
        if (pattern == FlightPattern.Ship)
        {
            var most = 0f;
            var rcs = false;
            for (var k = 0; k < n; k++)
                if (f.Items[k].Kind == EffectorKind.Thruster)
                {
                    most = MathF.Max(most, f.Items[k].Force.Length());
                    rcs |= f.Items[k].Rcs;
                }
            // With RCS jets (a design's nozzles) the lean is on them by name, the drives at 1: a small RCS is still the one to turn on,
            // and a drive the one to go on. Without, by force as before (the weaker a jet, the more it leans).
            for (var k = 0; k < n; k++)
                if (f.Items[k].Kind == EffectorKind.Thruster && most > 0)
                    lean[k] = !rcs ? most / MathF.Max(f.Items[k].Force.Length(), most / 30) : f.Items[k].Rcs ? most / MathF.Max(f.Items[k].Force.Length(), most / 40) : 1f;
            Shares(f, a, scale, lean, f.Lean);
            // A weak way's push leans by force whatever the jets are called: by name a design's retros (Drive Nozzle XS, a jet as strong as its
            // RCS's) took 2% of a stop and the RCS the rest (brief E, 2026-12-03).
            if (rcs)
            {
                for (var k = 0; k < n; k++)
                    if (f.Items[k].Kind == EffectorKind.Thruster && most > 0)
                        lean[k] = most / MathF.Max(f.Items[k].Force.Length(), most / 30);
                Shares(f, a, scale, lean, f.LeanPush);
            }
            f.Leans = true;
            f.RcsNamed = rcs;
        }
    }

    /// <summary>P = W A^T (A W A^T + a little)^-1, W the squared leans: each effector's share of each row.</summary>
    private static void Shares(FlightEffectors f, float[] a, ReadOnlySpan<float> scale, ReadOnlySpan<float> lean, float[] into)
    {
        const int R = FlightEffectors.Rows;
        var n = f.Count;
        Span<float> m = stackalloc float[R * R * 2];
        for (var r = 0; r < R; r++)
        {
            for (var q = 0; q < R; q++)
            {
                var dot = 0f;
                for (var k = 0; k < n; k++)
                    dot += a[k * R + r] * a[k * R + q] * lean[k] * lean[k];
                m[r * 2 * R + q] = dot;
                m[r * 2 * R + R + q] = r == q ? 1 : 0;
            }
            m[r * 2 * R + r] += scale[r] > 0 ? 1e-3f : 1f; // (a little give: a line of thrusters can't be twisted across it)
        }
        for (var col = 0; col < R; col++)
        {
            var best = col;
            for (var r = col + 1; r < R; r++)
                if (MathF.Abs(m[r * 2 * R + col]) > MathF.Abs(m[best * 2 * R + col]))
                    best = r;
            if (best != col)
                for (var q = 0; q < 2 * R; q++)
                    (m[col * 2 * R + q], m[best * 2 * R + q]) = (m[best * 2 * R + q], m[col * 2 * R + q]);
            var pivot = m[col * 2 * R + col];
            if (MathF.Abs(pivot) < 1e-9f)
                continue;
            for (var q = 0; q < 2 * R; q++)
                m[col * 2 * R + q] /= pivot;
            for (var r = 0; r < R; r++)
            {
                if (r == col)
                    continue;
                var x = m[r * 2 * R + col];
                for (var q = 0; q < 2 * R; q++)
                    m[r * 2 * R + q] -= x * m[col * 2 * R + q];
            }
        }
        for (var k = 0; k < n; k++)
            for (var r = 0; r < R; r++)
            {
                var share = 0f;
                for (var q = 0; q < R; q++)
                    share += a[k * R + q] * m[q * 2 * R + R + r];
                into[k * R + r] = scale[r] > 0 ? share * lean[k] * lean[k] : 0;
            }
    }

    /// <summary>
    /// A demand (N and N m, on <see cref="FlightEffectors"/>' rows) shared among the effectors: the mix, then a few rounds of putting back what each one's limits took off, turning first,
    /// so a thruster that can only push and one that has run out both leave the others to make it up. <paramref name="weights"/>: how much each row counts when they can't all be met.
    /// </summary>
    private static void Mix(Construct c, FlightEffectors f, ReadOnlySpan<float> demand, ReadOnlySpan<float> weights)
    {
        const int R = FlightEffectors.Rows;
        var n = f.Count;
        Span<float> want = stackalloc float[R];
        Span<float> left = stackalloc float[R];
        for (var r = 0; r < R; r++)
            want[r] = f.Scale[r] > 0 ? demand[r] / f.Scale[r] : 0;
        var u = f.U;
        for (var k = 0; k < n; k++)
        {
            ref var e = ref f.Items[k];
            var has = MathF.Max(e.Auth, 0);
            f.Low[k] = e.Lo * has;
            f.High[k] = e.Hi * has * (e.Kind == EffectorKind.Rotor ? f.RotorShare : e.Kind is EffectorKind.Thruster or EffectorKind.Repulsor ? f.ThrustShare : 1f);
            u[k] = 0;
        }
        // Each row's share is a column of P or of Lean, and either column alone does its row and nothing else (A P = A Lean = I), so they can be picked
        // row by row. On Ship keys: turns always lean on the RCS; a push goes by P (the drives) the way the ship has a strong jet, and by Lean (the RCS) the
        // way it is weak, so S on the retros and W on the main drive each get their whole push (with one share for everything, W fired the RCS at full and
        // the drive at half, and S got under half: Neon, 2026-11-29). The rows are weighted only in the last rounds, once what can be met has been, and
        // there the turns go by P, so what the RCS couldn't turn the drives and lift jets make up (all rounds on Lean, the Zero Day's side keys rolled it).
        // A ship with RCS by name (a design's nozzles) turns on them alone: with them a twentieth of a drive, the drives turning it on the last rounds pushed
        // it on at 3 m/s2 as it came round (New Horizon on D).
        Span<bool> byLean = stackalloc bool[R];
        var ship = f.Leans;
        if (ship)
            for (var r = 0; r < R; r++)
            {
                // No row asks for more than all its effectors could give it that way: a key's push of many times that (the speed hold's 96 m/s2 from a
                // standstill) swamped the full-weight rounds, and the jets that push a little up or on as they push sideways went with it.
                float most = 0, least = 0;
                for (var k = 0; k < n; k++)
                {
                    var ak = f.A[k * R + r];
                    most += MathF.Max(ak * f.Low[k], ak * f.High[k]);
                    least += MathF.Min(ak * f.Low[k], ak * f.High[k]);
                }
                want[r] = Math.Clamp(want[r], least * DemandOver, most * DemandOver);
            }
        var steps = ship ? ShipMixSteps : MixSteps;
        for (var step = 0; step <= steps; step++)
        {
            want.CopyTo(left);
            for (var k = 0; k < n; k++)
                if (u[k] != 0)
                    for (var r = 0; r < R; r++)
                        left[r] -= f.A[k * R + r] * u[k];
            var weighted = ship ? step >= ShipMixWeighted : step > 0;
            for (var r = 0; r < R; r++)
            {
                if (weighted)
                    left[r] *= weights[r];
                byLean[r] = ship && (r >= 3 ? f.RcsNamed || !weighted : want[r] != 0 && (want[r] > 0 ? f.PeakPos[r] : f.PeakNeg[r]) < WeakWay); // (by the way the row is asked, not the round's leftover: a row flipping between them fought itself)
            }
            for (var k = 0; k < n; k++)
            {
                var add = 0f;
                for (var r = 0; r < R; r++)
                    add += (byLean[r] ? r < 3 && f.RcsNamed ? f.LeanPush : f.Lean : f.P)[k * R + r] * left[r];
                u[k] = Math.Clamp(u[k] + add, f.Low[k], f.High[k]);
            }
        }
        for (var k = 0; k < n; k++)
        {
            ref var e = ref f.Items[k];
            e.Cmd = e.Auth > 0.001f ? Math.Clamp(u[k] / e.Auth, e.Lo, e.Hi) : 0;
            ConstructEffectors.Sources[e.Source].Command(c, e, e.Cmd);
        }
    }

    private static void Idle(Construct c, FlightEffectors f)
    {
        for (var k = 0; k < f.Count; k++)
        {
            ref var e = ref f.Items[k];
            if (e.Cmd != 0 || e.Kind != EffectorKind.Gyro)
                ConstructEffectors.Sources[e.Source].Command(c, e, 0);
            e.Cmd = 0;
        }
    }

    /// <summary>The moment of inertia about a body-frame axis, as the physics will answer a torque about it.</summary>
    private static float Inertia(Construct c, Vector3 axis) => 1f / MathF.Max(1e-12f, Vector3.Dot(axis, Construct.Mul(c.InvInertiaLocal, axis)));

    /// <summary>A joint on the pitch, yaw or roll port that carries a thruster: what a whole unit of that output does to the craft, signed, so it can't be fitted backwards.</summary>
    private static void GimbalAuth(Construct c, ref CStab s, int part, int port, FlightPattern pattern, Quaternion inv)
    {
        for (var j = 0; j < c.JointCount; j++)
        {
            ref var jt = ref c.Joints[j];
            if (jt.DrivePart != part || jt.Slides)
                continue;
            var range = MathF.Max(MathF.Abs(jt.Min), MathF.Abs(jt.Max));
            if (range < 1e-3f)
                continue;
            var most = MathF.Min(1, GimbalMost / range);
            var axis = Axis(pattern, port);
            s.Most = axis == 0 ? s.Most with { X = most } : axis == 1 ? s.Most with { Y = most } : s.Most with { Z = most };
            for (var k = 0; k < c.ThrusterCount; k++)
            {
                ref var t = ref c.Thrusters[k];
                if (!OnJoint(c, t.Seg, j))
                    continue;
                var force = c.ThrustOf(k); // (what its works let it push)
                // The push turning about the joint: its change with the angle, and the arm from the centre of mass.
                var dir = Vector3.Cross(jt.Axis, t.Dir);
                var torque = Vector3.Transform(Vector3.Cross(t.At - c.Com, dir * force) * jt.Max, inv);
                var along = axis == 0 ? torque.X : axis == 1 ? -torque.Z : -torque.Y;
                s.Auth = axis == 0 ? s.Auth with { X = s.Auth.X + along } : axis == 1 ? s.Auth with { Y = s.Auth.Y + along } : s.Auth with { Z = s.Auth.Z + along };
            }
        }
    }

    private static bool OnJoint(Construct c, int seg, int joint)
    {
        for (var guard = 0; guard <= Construct.MaxJoints && seg > 0 && seg <= c.JointCount; guard++)
        {
            if (seg - 1 == joint)
                return true;
            seg = c.Joints[seg - 1].ParentSeg;
        }
        return false;
    }

    /// <summary>Which loop an output carries: 0 pitch, 1 roll, 2 yaw. A rocket's gimbal leans it on "pitch" and "yaw", and "roll" spins it about its length.</summary>
    private static int Axis(FlightPattern pattern, int port) =>
        port == OutPitch ? 0 : pattern == FlightPattern.Rocket ? port == OutYaw ? 1 : 2 : port == OutRoll ? 1 : 2;

    /// <summary>One tick of a Flight Stabilizer. Returns its first output; the others go to its ports.</summary>
    public static float Step(ConstructWorld world, Construct c, int part, ref CPart p, ConstructPartDef d, int from, float dt)
    {
        var first = FlyStep(world, c, part, ref p, d, from, dt);
        if (c.PortBase.Length > 0 && c.PortBase[part] >= 0)
        {
            // The pilot's fire key, whatever the stabilizer is doing: a rack or a gun on it works on the ground and with the engine off too.
            var seat = from >= 0 && from < c.PartCount && c.Parts[from].D.Role == PartRole.Seat ? from : c.DriveSeat;
            c.PortOut[c.PortBase[part] + OutFire] = seat >= 0 && seat < c.PartCount && (c.Parts[seat].Keys & ConstructParts.KeyFire) != 0 ? 1 : 0;
        }
        return first;
    }

    private static float FlyStep(ConstructWorld world, Construct c, int part, ref CPart p, ConstructPartDef d, int from, float dt)
    {
        var k = IndexOf(c, part);
        if (c.PortBase.Length == 0 || c.PortBase[part] < 0)
            return 0;
        var output = c.PortOut.AsSpan(c.PortBase[part], LogicBlocks.PortWidth);
        if (k != 0 || c.Effectors is not { } f)
        {
            output.Clear(); // (the first on a construct flies it: ConstructFlight.Problem says so)
            return 0;
        }
        c.StabLive = false;
        c.GyroNow = Vector3.Zero;
        c.StabOwns = true;
        c.StabBurn = -1;
        c.StabVent = 0;
        ref var s = ref c.Stabs[0];
        var input = c.PortIn.AsSpan(c.PortBase[part], LogicBlocks.PortWidth);
        var seat = from >= 0 && from < c.PartCount && c.Parts[from].D.Role == PartRole.Seat ? from : c.DriveSeat;
        var keys = seat >= 0 && seat < c.PartCount ? c.Parts[seat].Keys : (ushort)0;
        var manned = (keys & CPart.Occupied) != 0;
        p.Count = (ushort)(manned ? seat + 1 : 0);
        var pattern = KeysOf(c, p, d);
        var autopilot = Autopilot(world, c, ref s, ref p, d, input);
        var ask = Ask(pattern, keys, input, ConstructConfig.Get(p, d, CfgKey.InvertPitch, 0) >= 0.5f, MouseOn(c, p, d, seat));
        ask.Pitch = ConstructAero.Curve(ask.Pitch, ConstructConfig.Get(p, d, CfgKey.PitchExpo, 0) / 100f);
        ask.Forward = ConstructAero.Curve(ask.Forward, ConstructConfig.Get(p, d, CfgKey.PitchExpo, 0) / 100f);
        ask.Roll = ConstructAero.Curve(ask.Roll, ConstructConfig.Get(p, d, CfgKey.RollExpo, 0) / 100f);
        ask.Side = ConstructAero.Curve(ask.Side, ConstructConfig.Get(p, d, CfgKey.RollExpo, 0) / 100f);
        ask.Yaw = ConstructAero.Curve(ask.Yaw, ConstructConfig.Get(p, d, CfgKey.YawExpo, 0) / 100f);
        ask.Lift = ConstructAero.Curve(ask.Lift, ConstructConfig.Get(p, d, CfgKey.ClimbExpo, 0) / 100f);
        if ((s.WiredIn & 1 << InSetHome) != 0)
        {
            if (input[InSetHome] >= 0.5f && s.HomeWas < 0.5f)
                SetHome(world, c, part);
            s.HomeWas = input[InSetHome];
        }
        // Armed: at work. It stays armed with nobody at the controls: a craft in the air isn't dropped by its pilot getting up.
        var armed = (p.State & 1) != 0;
        var flies = pattern is FlightPattern.Plane or FlightPattern.Rocket; // (a throttle that stays where it is left; a rotorcraft and a ship hold where they are)
        if (flies && ask.Lift != 0)
            p.Mem = Math.Clamp(p.Mem + ask.Lift * 0.5f * dt, 0, 1); // (Shift and Ctrl work a throttle that stays where it is left)
        var wants = autopilot || (flies ? p.Mem > 0 || ask.Throttle > 0 : ask.Lift > 0 || ask.Forward != 0 && (c.CellCount > 0 || pattern == FlightPattern.Ship) || ask.Side != 0 && pattern == FlightPattern.Ship);
        if (wants && !armed)
        {
            armed = true;
            SetHome(world, c, part); // (home is where it took off from, until something says otherwise)
            s.AltHeld = s.HeadHeld = s.PosHeld = false;
            s.AltIntegral = 0;
            s.Integral = default;
            s.Landed = 0;
        }
        var height = s.Repulsors && !flies ? c.RepulsorGap : ConstructPhysics.HoldHeight(c.WorldCom);
        var up = ConstructPhysics.BodyUp(c, dt);
        var climb = Vector3.Dot(c.Vel, up);
        if (!flies && !autopilot)
        {
            // Asked down and not going down: it has landed, and lets go.
            s.Landed = ask.Lift < 0 && climb > -0.3f ? s.Landed + dt : 0;
            if (s.Landed > 0.6f)
                armed = false;
        }
        if (flies && !autopilot && p.Mem <= 0)
            armed = false;
        p.State = (byte)(armed ? p.State | 1 : p.State & ~1);
        if (!armed && !(manned && flies))
        {
            output.Clear();
            Idle(c, f);
            s.Integral = default;
            s.AltIntegral = 0;
            s.ApWas = false;
            s.Flipping = false;
            return 0;
        }
        c.StabLive |= armed;
        if (armed)
            c.Wake();
        // What each has now; what died or woke, or a shifted load, wants a new mix.
        var stale = !s.Fitted;
        var look = s.Refit == 0;
        s.Refit = (ushort)(look ? RefitTicks : s.Refit - 1);
        for (var e = 0; e < f.Count; e++)
        {
            ref var it = ref f.Items[e];
            it.Auth = ConstructEffectors.Sources[it.Source].Authority(c, it);
            if (look && it.Kind is not (EffectorKind.Gimbal or EffectorKind.Cyclic or EffectorKind.Surface))
                stale |= (it.Auth > 0) != ((e < 64 ? f.AliveA >> e : f.AliveB >> (e - 64)) % 2 != 0);
        }
        if (stale || look && Vector3.DistanceSquared(c.Com, f.ComFitted) > 0.04f)
            Refit(c, ref s, f, pattern);
        Fly(world, c, ref s, f, ref p, d, pattern, in ask, autopilot, armed, seat, height, climb, up, output, dt);
        p.Out1 = output[1];
        return output[0];
    }

    /// <summary>Mouse aim is on and somebody is in its seat.</summary>
    private static bool MouseOn(Construct c, in CPart p, ConstructPartDef d, int seat) =>
        (c.CrewAims || ConstructConfig.Get(p, d, CfgKey.MouseAim, 0) >= 0.5f && !LevelOffShip(c, p, d)) && seat >= 0 && seat < c.PartCount && (c.Parts[seat].Keys & CPart.Occupied) != 0;

    /// <summary>On Ship keys with stability control off (Level): then the mouse doesn't steer the nose, it only looks round, and the turn keys only burn (Karl, 2026-12-02).</summary>
    private static bool LevelOffShip(Construct c, in CPart p, ConstructPartDef d) => ConstructConfig.Get(p, d, CfgKey.Level, 1) < 0.5f && KeysOf(c, p, d) == FlightPattern.Ship;

    /// <summary>
    /// Does the look of whoever sits in <paramref name="seat"/> steer this craft's nose (a stabilizer on Ship keys with mouse aim, taking its orders from that seat)? Then the view
    /// doesn't turn with the seat (the craft turns to it, and would chase it for ever), and in third person the orbit camera is the look. On every peer, from the structure alone.
    /// </summary>
    public static bool MouseSteers(Construct c, int seat)
    {
        if (c.StabCount == 0 || c.Stabs[0].Part >= c.PartCount || seat < 0 || seat >= c.PartCount)
            return false;
        ref var p = ref c.Parts[c.Stabs[0].Part];
        return KeysOf(c, p, p.D) == FlightPattern.Ship && ConstructConfig.Get(p, p.D, CfgKey.MouseAim, 0) >= 0.5f && !LevelOffShip(c, p, p.D) && SeatFor(c, c.Stabs[0].Part) == seat;
    }

    /// <summary>Is it a ship (its first stabilizer on Ship keys)? Its pilot flies by the mouse and the couch's side sticks, so no steering wheel is drawn (Karl, 2026-11-18). On every peer, from the structure alone.</summary>
    public static bool ShipKeyed(Construct c)
    {
        if (c.StabCount == 0 || c.Stabs[0].Part >= c.PartCount)
            return false;
        ref var p = ref c.Parts[c.Stabs[0].Part];
        return KeysOf(c, p, p.D) == FlightPattern.Ship;
    }

    /// <summary>Is a stabilizer on Ship keys flying this craft this tick (in space it then turns by its jets, not held level: GameSpaceLaunch.cs)?</summary>
    public static bool FliesShip(Construct c)
    {
        if (!c.StabOwns || c.StabCount == 0 || c.Stabs[0].Part >= c.PartCount || c.NavThrottle >= 0) // (under an order the nav computer turns and burns it: Game/GameNav.cs)
            return false;
        ref var p = ref c.Parts[c.Stabs[0].Part];
        return KeysOf(c, p, p.D) == FlightPattern.Ship;
    }

    /// <summary>Flip and burn: above this speed (m/s) it may flip to brake, and below <see cref="FlipDone"/> it stops flipping.</summary>
    public const float FlipSpeed = 60f, FlipDone = 6f;
    /// <summary>m over the ground: under it a ship never flips (no room to turn).</summary>
    public const float FlipHeight = 400f;
    /// <summary>It flips when turning and stopping on the main drive takes under this share of the stop on its retros.</summary>
    public const float FlipGain = 0.8f;

    /// <summary>m: out in space it flips to stop against the nearest ship or station this near (its speed over the planet is its orbit).</summary>
    public const float FlipNear = 10000f;
    private const int FlipLookTicks = 30; // (how often, held S out in space, it looks again for what it stops against)

    /// <summary>
    /// Ship keys: whether it brakes by flip and burn this tick (<see cref="CStab.Flipping"/>), kept from tick to tick, and the speed it stops
    /// against: the ground's under the sky's edge, out in space the nearest ship's or station's within <see cref="FlipNear"/> (none near: no flip,
    /// and S burns its retros). Only S flips it: let go, or a mouse-aimed ship letting go of W in a fight, never turns its nose away.
    /// </summary>
    private static Vector3 FlipCheck(ConstructWorld world, Construct c, ref CStab s, in CPart p, ConstructPartDef d, FlightPattern pattern, in Asked ask, bool autopilot, float height, float pitchRate)
    {
        var brakes = pattern == FlightPattern.Ship && !autopilot && !c.CrewAims && c.NavThrottle < 0 && !Coasts(c, p, d, autopilot) && c.Mass > 0
                     && ask.Forward < 0 && ask.Side == 0 && ask.Lift == 0 && (c.SpaceShip != 0 || height > FlipHeight) && s.FrontForce > 0;
        if (!brakes)
        {
            (s.Flipping, s.FlipRef) = (false, 0);
            return Vector3.Zero;
        }
        var against = Vector3.Zero;
        if (c.SpaceShip != 0)
        {
            if (s.FlipLook == 0) // (twice a second at most, whether or not one was near: the scan is over every body)
            {
                s.FlipRef = NearestShip(world, c);
                s.FlipLook = FlipLookTicks;
            }
            s.FlipLook--;
            if (world.Get(s.FlipRef) is not { } near)
            {
                s.Flipping = false;
                return Vector3.Zero;
            }
            against = near.Vel;
        }
        var v = (c.Vel - against).Length();
        if (v < FlipDone)
            s.Flipping = false;
        if (s.Flipping || v < FlipSpeed)
            return against;
        // Its turn of half a circle: as fast as its rate limit, or a stop-start on half its turning authority, whichever is slower.
        var alpha = 0.5f * s.Turning.X / MathF.Max(s.Inertia.X, 1f);
        var turn = MathF.Max(MathF.PI / MathF.Max(pitchRate, 0.05f), 2 * MathF.Sqrt(MathF.PI / MathF.Max(alpha, 1e-3f)));
        var onRetros = v * c.Mass / MathF.Max(s.BackForce, 1f);
        s.Flipping = turn + v * c.Mass / s.FrontForce < FlipGain * onRetros;
        return against;
    }

    /// <summary>The nearest other ship out in space or station within <see cref="FlipNear"/> (not one riding with it), or 0.</summary>
    private static ushort NearestShip(ConstructWorld world, Construct c)
    {
        var at = c.WorldCom;
        var best = FlipNear * FlipNear;
        ushort id = 0;
        foreach (var o in world.Bodies)
        {
            if (o == c || o.PartCount < 8 || o.Frame == c.Id || o.CarriedBy == c.Id || (o.SpaceShip == 0 && !o.IsStation))
                continue;
            var dd = Vector3.DistanceSquared(o.WorldCom, at);
            if (dd < best)
                (best, id) = (dd, o.Id);
        }
        return id;
    }

    /// <summary>
    /// Are its inertia dampeners off and nothing else flying it (Ship keys only)? Then the keys only burn and it coasts on what it has. Its autopilot, an order from
    /// the command view (Game/GameNav.cs) and an AI crew always fly with them on, whatever the setting says: they hold speeds and points, which a coast can't.
    /// </summary>
    private static bool Coasts(Construct c, in CPart p, ConstructPartDef d, bool autopilot) =>
        !autopilot && !c.CrewAims && c.NavThrottle < 0 && ConstructConfig.Get(p, d, CfgKey.Dampeners, 1) < 0.5f;

    /// <summary>Does this craft fly on Ship keys, so its seat's dampener key means something (on every peer, from the structure alone)?</summary>
    public static bool HasDampeners(Construct c)
    {
        if (c.StabCount == 0 || c.Stabs[0].Part >= c.PartCount)
            return false;
        ref var p = ref c.Parts[c.Stabs[0].Part];
        return KeysOf(c, p, p.D) == FlightPattern.Ship && p.D.CfgSlot[(int)CfgKey.Dampeners] >= 0;
    }

    /// <summary>Its inertia dampeners' setting is off (whether or not the autopilot is overriding it just now).</summary>
    public static bool DampenersOff(Construct c)
    {
        if (!HasDampeners(c))
            return false;
        ref var p = ref c.Parts[c.Stabs[0].Part];
        return ConstructConfig.Get(p, p.D, CfgKey.Dampeners, 1) < 0.5f;
    }

    /// <summary>
    /// Its stability control is off (Ship keys: the stabilizer's "Stabilise level" setting, which the seat's stability key flips; Karl, 2026-12-02). Off, nothing
    /// holds its attitude: the turn keys only burn while held, a turn goes on when they are let go and it is never brought level. The mouse doesn't steer the
    /// nose then (it looks round, as with mouse steering off), and the autopilot, an order and a crew always fly with it on, as with the dampeners.
    /// </summary>
    public static bool StabilityOff(Construct c)
    {
        if (!HasDampeners(c))
            return false;
        ref var p = ref c.Parts[c.Stabs[0].Part];
        return ConstructConfig.Get(p, p.D, CfgKey.Level, 1) < 0.5f;
    }

    /// <summary>Server: the seat's stability key flips its stabilizer's Stabilise level setting (Ship keys only). A refusal's reason, or null.</summary>
    public static string? ToggleStability(ConstructWorld world, Construct c)
    {
        if (!HasDampeners(c))
            return "this craft has no stability control (a Flight Stabilizer on Ship keys)";
        ref var p = ref c.Parts[c.Stabs[0].Part];
        Put(ref p, p.D, CfgKey.Level, StabilityOff(c) ? 1 : 0);
        world.StructureDirty.Add(c.Id);
        c.Wake();
        return null;
    }

    /// <summary>Does this craft fly on Ship keys with a Mouse aim setting, so its seat's mouse steering key means something (on every peer, from the structure alone)?</summary>
    public static bool HasMouseSteer(Construct c)
    {
        if (c.StabCount == 0 || c.Stabs[0].Part >= c.PartCount)
            return false;
        ref var p = ref c.Parts[c.Stabs[0].Part];
        return KeysOf(c, p, p.D) == FlightPattern.Ship && p.D.CfgSlot[(int)CfgKey.MouseAim] >= 0;
    }

    /// <summary>Its Mouse aim setting is off: the mouse looks round, the nose holds and A and D turn it.</summary>
    public static bool MouseSteerOff(Construct c)
    {
        if (!HasMouseSteer(c))
            return false;
        ref var p = ref c.Parts[c.Stabs[0].Part];
        return ConstructConfig.Get(p, p.D, CfgKey.MouseAim, 0) < 0.5f;
    }

    /// <summary>Server: the seat's mouse steering key flips its stabilizer's Mouse aim setting (Karl, 2026-11-18: take control of the ship, or let the mouse look round). A refusal's reason, or null.</summary>
    public static string? ToggleMouseSteer(ConstructWorld world, Construct c)
    {
        if (!HasMouseSteer(c))
            return "this craft has no mouse steering (a Flight Stabilizer on Ship keys)";
        ref var p = ref c.Parts[c.Stabs[0].Part];
        Put(ref p, p.D, CfgKey.MouseAim, MouseSteerOff(c) ? 1 : 0);
        world.StructureDirty.Add(c.Id);
        c.Wake();
        return null;
    }

    /// <summary>Server: the seat's dampener key flips its stabilizer's Inertia dampeners setting. A refusal's reason, or null.</summary>
    public static string? ToggleDampeners(ConstructWorld world, Construct c)
    {
        if (!HasDampeners(c))
            return "this craft has no inertia dampeners (a Flight Stabilizer on Ship keys)";
        ref var p = ref c.Parts[c.Stabs[0].Part];
        Put(ref p, p.D, CfgKey.Dampeners, DampenersOff(c) ? 1 : 0);
        world.StructureDirty.Add(c.Id);
        c.Wake();
        return null;
    }

    /// <summary>The axes asked of it this tick, by its keys, with what is wired in added.</summary>
    private struct Asked
    {
        public float Pitch, Roll, Yaw, Lift, Throttle, Forward, Side; // -1..1: nose up, right wing down, nose right, up, the main engines; forward and right over the ground
    }

    private static Asked Ask(FlightPattern pattern, ushort keys, ReadOnlySpan<float> input, bool invert, bool mouse)
    {
        var ws = ((keys & (ushort)Buttons.Forward) != 0 ? 1f : 0f) - ((keys & (ushort)Buttons.Back) != 0 ? 1f : 0f);
        if (invert && pattern != FlightPattern.Ship) // (a ship's W and S push it along, they never pitch it)
            ws = -ws;
        var ad = ((keys & (ushort)Buttons.Right) != 0 ? 1f : 0f) - ((keys & (ushort)Buttons.Left) != 0 ? 1f : 0f);
        var qe = ConstructEdits.RollOf(keys);
        var lift = ((keys & (ushort)Buttons.Sprint) != 0 ? 1f : 0f) - ((keys & (ushort)Buttons.Crouch) != 0 ? 1f : 0f);
        var a = default(Asked);
        a.Lift = Math.Clamp(lift + input[InLift], -1, 1);
        a.Yaw = Math.Clamp(ad + input[InYaw], -1, 1);
        a.Pitch = Math.Clamp(input[InPitch], -1, 1);
        a.Roll = Math.Clamp(input[InRoll], -1, 1);
        a.Throttle = Math.Clamp(input[InThrottle], -1, 1);
        switch (pattern)
        {
            case FlightPattern.Plane:
                a.Pitch = Math.Clamp(a.Pitch - ws, -1, 1); // (W: the nose goes down)
                a.Roll = Math.Clamp(a.Roll + ad, -1, 1); // (A and D bank it, and the rudder follows; Q and E are the rudder)
                a.Yaw = Math.Clamp(input[InYaw] + qe, -1, 1);
                break;
            case FlightPattern.Rocket:
                a.Pitch = Math.Clamp(a.Pitch - ws, -1, 1);
                a.Roll = Math.Clamp(a.Roll + ad, -1, 1); // (A and D lean it; Q and E spin it)
                a.Yaw = Math.Clamp(input[InYaw] + qe, -1, 1);
                break;
            case FlightPattern.Ship:
                a.Forward = Math.Clamp(ws + a.Throttle, -1, 1); // (along its own nose, whichever way that points)
                a.Roll = Math.Clamp(a.Roll + qe, -1, 1);
                if (mouse)
                {
                    a.Side = ad; // (the mouse has the nose: A and D slide it)
                    a.Yaw = Math.Clamp(input[InYaw], -1, 1);
                }
                break;
            default:
                a.Forward = Math.Clamp(ws + a.Throttle - a.Pitch, -1, 1); // (W: forward, by a push if it has one, else it leans into it)
                a.Side = Math.Clamp(qe + a.Roll, -1, 1);
                a.Pitch = a.Roll = 0;
                break;
        }
        return a;
    }

    /// <summary>Its wired inputs on the settings; true while the autopilot is on. A change a wire makes goes in the settings, so a panel anywhere shows it.</summary>
    private static bool Autopilot(ConstructWorld world, Construct c, ref CStab s, ref CPart p, ConstructPartDef d, ReadOnlySpan<float> input)
    {
        var on = ConstructConfig.Get(p, d, CfgKey.Autopilot, 0) >= 0.5f;
        var dirty = false;
        if ((s.WiredIn & 1 << InAutopilot) != 0 && on != input[InAutopilot] >= 0.5f)
        {
            on = !on;
            dirty |= Put(ref p, d, CfgKey.Autopilot, on ? 1 : 0);
        }
        if ((s.WiredIn & 1 << InMode) != 0 && input[InMode] >= 0.5f)
            dirty |= Put(ref p, d, CfgKey.ApMode, MathF.Round(input[InMode]) - 1);
        if (++s.NumberTick >= RefitTicks)
        {
            s.NumberTick = 0;
            if ((s.WiredIn & 1 << InAltitude) != 0)
                dirty |= Put(ref p, d, CfgKey.TargetAlt, input[InAltitude]);
            if ((s.WiredIn & 1 << InHeading) != 0)
                dirty |= Put(ref p, d, CfgKey.TargetHeading, (input[InHeading] % 360 + 360) % 360);
            if ((s.WiredIn & 1 << InWaypointX) != 0)
                dirty |= Put(ref p, d, CfgKey.WaypointX, input[InWaypointX]);
            if ((s.WiredIn & 1 << InWaypointZ) != 0)
                dirty |= Put(ref p, d, CfgKey.WaypointZ, input[InWaypointZ]);
        }
        if (dirty)
            world.StructureDirty.Add(c.Id);
        return on;
    }

    private static bool Put(ref CPart p, ConstructPartDef d, CfgKey k, float v)
    {
        var slot = d.CfgSlot[(int)k];
        return slot >= 0 && ConstructConfig.Set(ref p, d, slot, v);
    }

    /// <summary>
    /// The nav computer's hand on the autopilot (Game/GameNav.cs): on, in <paramref name="mode"/>, flying to
    /// <paramref name="waypoint"/> (Waypoint mode) and holding <paramref name="altitude"/> (as the Altitude setting shows it;
    /// 0: where it is). False when the construct has no Flight Stabilizer that works.
    /// </summary>
    public static bool NavEngage(ConstructWorld world, Construct c, FlightMode mode, Vector3 waypoint, float altitude)
    {
        if (c.StabCount == 0 || c.Stabs[0].Part >= c.PartCount || !c.Parts[c.Stabs[0].Part].Working)
            return false;
        ref var p = ref c.Parts[c.Stabs[0].Part];
        var d = p.D;
        if (mode == FlightMode.Waypoint)
        {
            Put(ref p, d, CfgKey.WaypointX, waypoint.X);
            Put(ref p, d, CfgKey.WaypointY, waypoint.Y);
            Put(ref p, d, CfgKey.WaypointZ, waypoint.Z);
        }
        Put(ref p, d, CfgKey.TargetAlt, altitude);
        Put(ref p, d, CfgKey.ApMode, (int)mode);
        Put(ref p, d, CfgKey.Autopilot, 1);
        world.StructureDirty.Add(c.Id);
        c.Wake();
        return true;
    }

    /// <summary>The nav computer lets the autopilot go (the ship is out of the sky: its drive is steered from Game/GameNav.cs now).</summary>
    public static void NavRelease(ConstructWorld world, Construct c)
    {
        if (c.StabCount == 0 || c.Stabs[0].Part >= c.PartCount)
            return;
        ref var p = ref c.Parts[c.Stabs[0].Part];
        if (Put(ref p, p.D, CfgKey.Autopilot, 0))
            world.StructureDirty.Add(c.Id);
    }

    /// <summary>The nav computer moves the point its autopilot flies to (a ship coming to a player who walks on).</summary>
    public static void NavMoveWaypoint(ConstructWorld world, Construct c, Vector3 waypoint)
    {
        if (c.StabCount == 0 || c.Stabs[0].Part >= c.PartCount)
            return;
        ref var p = ref c.Parts[c.Stabs[0].Part];
        var d = p.D;
        if (Put(ref p, d, CfgKey.WaypointX, waypoint.X) | Put(ref p, d, CfgKey.WaypointY, waypoint.Y) | Put(ref p, d, CfgKey.WaypointZ, waypoint.Z))
            world.StructureDirty.Add(c.Id);
    }

    /// <summary>An order has set it down: its autopilot off and its stabilizer at rest, as a pilot who landed leaves it (it arms again at a touch of the keys).</summary>
    public static void NavSetDown(ConstructWorld world, Construct c)
    {
        NavRelease(world, c);
        c.HoverOn = false;
        for (var k = 0; k < c.StabCount; k++)
            if (c.Stabs[k].Part < c.PartCount)
                c.Parts[c.Stabs[k].Part].State &= unchecked((byte)~1);
    }

    /// <summary>Is its autopilot on (the first stabilizer's setting)?</summary>
    public static bool AutopilotOn(Construct c) =>
        c.StabCount > 0 && c.Stabs[0].Part < c.PartCount && ConstructConfig.Get(c.Parts[c.Stabs[0].Part], c.Parts[c.Stabs[0].Part].D, CfgKey.Autopilot, 0) >= 0.5f;

    /// <summary>Home is here, now.</summary>
    public static void SetHome(ConstructWorld world, Construct c, int part)
    {
        ref var p = ref c.Parts[part];
        var at = c.WorldCom;
        var moved = Put(ref p, p.D, CfgKey.HomeX, at.X) | Put(ref p, p.D, CfgKey.HomeY, at.Y) | Put(ref p, p.D, CfgKey.HomeZ, at.Z);
        if (moved)
            world.StructureDirty.Add(c.Id);
    }

    /// <summary>What it reads now, in its own frame: its axes, its attitude against the way up and its turning.</summary>
    private struct Attitude
    {
        public Vector3 Right, Up, Front, FlatFront, FlatRight;
        public float Pitch, Roll, Heading; // rad: nose up, right wing down, clockwise from north
        public Vector3 Rate; // rad/s: nose up, right wing down, nose right
    }

    /// <summary>North here, for a heading on the compass.</summary>
    public static Vector3 CompassNorth(Vector3 at)
    {
        GravityFrames.Frame(at, out _, out _, out var north);
        return north;
    }

    /// <summary>The way along the ground under <paramref name="up"/>: flat maps and round ones alike.</summary>
    private static Vector3 Along(Vector3 v, Vector3 up) => v - up * Vector3.Dot(v, up);

    /// <summary>A stabilizer's north carried to where the craft is now.</summary>
    private static Vector3 Carried(ref CStab s, Vector3 at, Vector3 up)
    {
        if (!GravityFrames.Curved)
            return -Vector3.UnitZ;
        var n = Along(s.North, up);
        if (n.LengthSquared() < 1e-4f)
            n = Along(CompassNorth(at), up);
        return s.North = Vector3.Normalize(n);
    }

    private static Attitude Read(Construct c, in CPart p, Vector3 up) => Read(c, p, up, CompassNorth(c.WorldCom));

    private static Attitude Read(Construct c, in CPart p, Vector3 up, Vector3 north)
    {
        c.WorldFrame(p.Seg, out var q, out _);
        var frame = q * Rot24.Quat(p.Rot);
        var a = default(Attitude);
        a.Right = Vector3.Transform(Vector3.UnitX, frame);
        a.Up = Vector3.Transform(Vector3.UnitY, frame);
        a.Front = Vector3.Transform(-Vector3.UnitZ, frame);
        float fu = Vector3.Dot(a.Front, up), ru = Vector3.Dot(a.Right, up), uu = Vector3.Dot(a.Up, up);
        a.Pitch = MathF.Atan2(fu, MathF.Sqrt(ru * ru + uu * uu));
        a.Roll = MathF.Atan2(-ru, uu);
        var flat = a.Front - up * fu;
        if (flat.LengthSquared() < 0.01f)
            flat = a.Up * (fu > 0 ? -1 : 1) - up * Vector3.Dot(a.Up, up) * (fu > 0 ? -1 : 1); // (nose straight up: its belly gives the heading)
        a.FlatFront = flat.LengthSquared() > 1e-6f ? Vector3.Normalize(flat) : Vector3.UnitZ;
        a.FlatRight = Vector3.Cross(a.FlatFront, up);
        a.Heading = HeadingOf(a.FlatFront, up, north);
        a.Rate = new Vector3(Vector3.Dot(c.AngVel, a.Right), Vector3.Dot(c.AngVel, a.Front), -Vector3.Dot(c.AngVel, a.Up));
        return a;
    }

    private static float HeadingOf(Vector3 flat, Vector3 up, Vector3 north) => MathF.Atan2(Vector3.Dot(flat, Vector3.Cross(north, up)), Vector3.Dot(flat, north));

    private static void Fly(ConstructWorld world, Construct c, ref CStab s, FlightEffectors f, ref CPart p, ConstructPartDef d, FlightPattern pattern, in Asked ask, bool autopilot, bool armed, int seat, float height, float climb, Vector3 up, Span<float> output, float dt)
    {
        var com = c.WorldCom;
        var north = Carried(ref s, com, up);
        var a = Read(c, p, up, north);
        var rotor = pattern == FlightPattern.Rotorcraft;
        var g = GravityFrames.Curved ? GravityFrames.GravityAt(com).Length() : ConstructPhysics.GravityAccel;
        var carried = 1 - c.AntiShare;
        var weight = c.Mass * g * carried;
        var floats = c.CellCount > 0 && c.LiftNow > 0.4f * MathF.Max(1, weight); // (her gas keeps her level, and she goes as a ship goes)
        var lim = pattern == FlightPattern.Plane ? PlaneLimits : pattern == FlightPattern.Rocket ? RocketLimits : pattern == FlightPattern.Ship ? SpaceLimits : floats ? ShipLimits : RotorLimits;
        var preset = Presets[Math.Clamp((int)ConstructConfig.Get(p, d, CfgKey.FlightPreset, 0), 0, Presets.Length - 1)];
        var maxTilt = Rad(Setting(p, d, CfgKey.MaxTilt, lim.X * preset.Z));
        var maxTurn = Rad(Setting(p, d, CfgKey.MaxTurn, lim.Y * preset.X));
        var maxClimb = MathF.Max(Setting(p, d, CfgKey.MaxClimb, lim.Z * preset.Z), c.NavClimb); // (an order out of the sky climbs faster: Game/GameNav.cs)
        var maxDescent = Setting(p, d, CfgKey.MaxDescent, maxClimb);
        // On Ship keys the speed the keys ask for is the air's (40 m/s low down, as the free-body limit rises as the air thins: ConstructPhysics.TopAt),
        // up to 2,000 m/s in vacuum: out of the air a ship has no top speed but its drive's (Karl, 2026-11-29). A Max speed setting is a cruise limit.
        var thin = pattern == FlightPattern.Ship && GravityFrames.Curved ? MathF.Max(ConstructPhysics.AirAt(com), lim.W * preset.Z / ConstructPhysics.MaxFlightSpeed) : 1f;
        var maxSpeed = Setting(p, d, CfgKey.MaxSpeed, lim.W * preset.Z / thin);
        var rates = new Vector3(Rad(Setting(p, d, CfgKey.PitchRate, maxTurn * 180f / MathF.PI)), Rad(Setting(p, d, CfgKey.RollRate, maxTurn * 180f / MathF.PI)), Rad(Setting(p, d, CfgKey.YawRate, maxTurn * 180f / MathF.PI)));
        var response = new Vector3(Gain(p, d, CfgKey.PitchResponse), Gain(p, d, CfgKey.RollResponse), Gain(p, d, CfgKey.YawResponse)) * preset.Y;
        var damping = new Vector3(Gain(p, d, CfgKey.PitchDamping), Gain(p, d, CfgKey.RollDamping), Gain(p, d, CfgKey.YawDamping));
        var hold = new Vector3(Gain(p, d, CfgKey.PitchHold), Gain(p, d, CfgKey.RollHold), Gain(p, d, CfgKey.YawHold));
        var climbResponse = Gain(p, d, CfgKey.ClimbResponse) * preset.Y;
        var strength = ConstructConfig.Get(p, d, CfgKey.Strength, 100) / 100f;
        var level = ConstructConfig.Get(p, d, CfgKey.Level, 1) >= 0.5f;
        var mouse = MouseOn(c, p, d, seat);
        // Ship keys with stability control off (Level, the seat's stability key): the turn keys only burn, nothing holds the attitude. The autopilot, an order
        // and a crew fly it with it on, as with the dampeners (they level a ship to land it). The mouse doesn't steer it then (MouseOn): it looks round.
        // Nobody at the controls (the pilot got up, a joined pilot left), it holds its attitude and its weight whatever the switches say, as it stays armed.
        var piloted = seat >= 0 && seat < c.PartCount && (c.Parts[seat].Keys & CPart.Occupied) != 0;
        var freeTurn = pattern == FlightPattern.Ship && !level && piloted && !autopilot && !c.CrewAims && c.NavThrottle < 0;
        if (pattern == FlightPattern.Ship && (autopilot || c.CrewAims || c.NavThrottle >= 0 || !piloted))
            level = true;
        var trimPitch = Rad(ConstructConfig.Get(p, d, CfgKey.TrimPitch, 0));
        var trimRoll = Rad(ConstructConfig.Get(p, d, CfgKey.TrimRoll, 0));
        if (s.Repulsors)
            maxTilt = MathF.Min(maxTilt, Rad(6)); // (a field pushes along its part: lean far and it slides off what it rides)
        var maxPitch = Rad(Setting(p, d, CfgKey.MaxPitchAngle, maxTilt * 180f / MathF.PI));
        var maxBank = Rad(Setting(p, d, CfgKey.MaxBank, maxTilt * 180f / MathF.PI));
        if (rotor && s.UpForce > 0)
        {
            var room = MathF.Max(MinMargin, MathF.Acos(MathF.Min(1, 1.15f * MathF.Max(0, weight - c.LiftNow) / s.UpForce))); // (the lean it has the thrust to hold up)
            maxPitch = MathF.Min(maxPitch, room);
            maxBank = MathF.Min(maxBank, room);
        }
        var spool = s.Spool > 0 ? MathF.Max(0.05f, s.Spool) : 0.4f;
        var turnSpool = pattern == FlightPattern.Ship && s.TurnSpool > 0 ? MathF.Max(0.05f, s.TurnSpool) : spool; // (a ship turns on its RCS: their pace, not its drives')
        var knows = (f.Can & (1 << FlightEffectors.Pitch | 1 << FlightEffectors.Roll)) != 0;
        var loop = knows && pattern != FlightPattern.Plane ? MathF.Min(4f, 1.2f / turnSpool) * MathF.Min(strength, 1.5f) // (it knows what its thrusters do: as quick as they follow, and no quicker for the slider)
            : (pattern == FlightPattern.Plane ? LoopPlane : pattern == FlightPattern.Rocket ? LoopRocket : LoopRotor) * strength;
        var driveLoop = knows && pattern == FlightPattern.Ship ? MathF.Min(4f, 1.2f / spool) * MathF.Min(strength, 1.5f) : loop;
        var ground = MathF.Min(0.8f, 0.4f * driveLoop); // (the speed loop stays well inside the attitude loop, or a big slow craft swings about what it asks)

        // The autopilot: what it holds, and the point it flies to.
        var pos = com;
        var mode = (FlightMode)Math.Clamp((int)ConstructConfig.Get(p, d, CfgKey.ApMode, 0), 0, 4);
        if (autopilot && !s.ApWas)
        {
            s.AltHeld = s.HeadHeld = false;
            s.PosHeld = false;
            s.AltCfg = s.HeadCfg = float.NaN;
        }
        s.ApWas = autopilot;
        var holdAlt = autopilot && mode != FlightMode.Heading;
        var holdHead = autopilot && mode is FlightMode.Heading or FlightMode.Hover;
        var holdPos = autopilot && mode is FlightMode.Hover or FlightMode.Waypoint or FlightMode.Home;
        var byGap = s.Repulsors && rotor;
        if (autopilot)
        {
            var offset = height - ConstructPhysics.HoldShown(height);
            var alt = ConstructConfig.Get(p, d, CfgKey.TargetAlt, 0);
            if (alt != s.AltCfg)
            {
                s.AltCfg = alt;
                s.HoldAlt = alt > 0 && !byGap ? alt + offset : height;
                s.AltHeld = true;
            }
            var head = ConstructConfig.Get(p, d, CfgKey.TargetHeading, -1);
            if (head != s.HeadCfg)
            {
                s.HeadCfg = head;
                if (head >= 0 && GravityFrames.Curved)
                {
                    // (a number is on the compass here: its north is where headings count from, from now on)
                    north = s.North = Vector3.Normalize(Along(CompassNorth(com), up));
                    a.Heading = HeadingOf(a.FlatFront, up, north);
                }
                s.HoldHead = head >= 0 ? Rad(head) : a.Heading;
                s.HeadHeld = true;
            }
            s.PosHeld &= mode == FlightMode.Hover;
            if (mode == FlightMode.Hover && !s.PosHeld)
            {
                s.HoldPos = pos;
                s.PosHeld = true;
            }
            else if (mode == FlightMode.Waypoint)
                s.HoldPos = new Vector3(ConstructConfig.Get(p, d, CfgKey.WaypointX, 0), ConstructConfig.Get(p, d, CfgKey.WaypointY, 0), ConstructConfig.Get(p, d, CfgKey.WaypointZ, 0));
            else if (mode == FlightMode.Home)
                s.HoldPos = new Vector3(ConstructConfig.Get(p, d, CfgKey.HomeX, 0), ConstructConfig.Get(p, d, CfgKey.HomeY, 0), ConstructConfig.Get(p, d, CfgKey.HomeZ, 0));
        }

        // The height: the pilot's hand moves what is held.
        var stopping = MathF.Max(0.5f, g * carried * 0.8f);
        float climbWant;
        if (ask.Lift != 0 && rotor)
        {
            climbWant = ask.Lift * (ask.Lift > 0 ? maxClimb : maxDescent);
            s.HoldAlt = height + (climb > 0 ? climb * climb / (2 * stopping) : 0); // (let go, it stops as soon as it can: a craft that hardly weighs can't be pulled down)
            s.AltHeld = true;
            s.Rising = ask.Lift > 0;
            if (byGap && ask.Lift > 0 && height > 0.7f * s.RepulsorRange)
                climbWant = 0; // (its field gives out above this)
        }
        else
        {
            if (!s.AltHeld)
            {
                s.HoldAlt = byGap ? MathF.Max(height, 0.25f * s.RepulsorRange) : height;
                s.AltHeld = true;
            }
            // Let go on the way up, it holds where it stops: drives that take a second or more to spool down (a design's Drive Nozzles) carry it
            // past the stop the hold was set for, and pulled back down from there, it sank a metre or two as W was pressed (brief E, 2026-12-03).
            if (s.Rising && climb <= 0.05f)
            {
                s.Rising = false;
                s.HoldAlt = MathF.Max(s.HoldAlt, height);
            }
            var off = s.HoldAlt - height;
            climbWant = Math.Clamp(0.8f * climbResponse * off, -maxDescent, maxClimb);
            if (off > 0)
                climbWant = MathF.Min(climbWant, MathF.Sqrt(2 * stopping * off));
        }

        var assist = ConstructConfig.Get(p, d, CfgKey.LandingAssist, 0);
        var setDown = autopilot && c.NavLand > 0 && !(ask.Lift != 0 && rotor); // (an order from the command view sets it down: Game/GameNavLand.cs)
        if (setDown || assist > 0 && climbWant < 0)
        {
            // Near the ground it comes down no faster than it can stop.
            if (++s.GapTick >= 6 || s.GapTick == 1)
            {
                s.GapTick = 1;
                var reach = setDown ? MathF.Max(assist, Game.NavLandLook) : assist;
                s.Gap = World.Query.Raycast(c.WorldCom, -up, reach + c.Radius, QueryFilter.All) - MathF.Max(0, c.Com.Y - c.LocalMin.Y);
            }
            if (setDown)
            {
                // Down at the order's speed, slowing as the ground comes near: a fifth of the gap a second, and no faster than
                // half of what its lift has to spare over its weight can stop in that gap (a heavy hauler comes down slowly).
                var brake = MathF.Max(0.3f, 0.5f * (s.UpForce + c.LiftNow - weight) / MathF.Max(1, c.Mass));
                climbWant = -MathF.Min(c.NavLand, MathF.Max(0.6f, MathF.Min(0.2f * s.Gap + 0.6f, MathF.Sqrt(2 * brake * MathF.Max(0, s.Gap)))));
                if (s.Gap < 30 && MathF.Max(MathF.Abs(a.Pitch), MathF.Abs(a.Roll)) > Rad(10))
                    climbWant = MathF.Max(climbWant, 0); // (near the ground it waits to come level first: it sets down on its feet, not a corner)
                s.HoldAlt = height;
                s.AltHeld = true;
            }
            else if (s.Gap < assist)
                climbWant = MathF.Max(climbWant, -MathF.Max(0.6f, 0.5f * s.Gap));
        }

        // The way it goes: to a point, by the mouse, or by hand.
        var line = s.HoldPos - pos;
        var toward = Along(line, up);
        var far = toward.Length();
        var course = far > 1 ? HeadingOf(toward, up, north) : a.Heading;
        if (GravityFrames.Curved)
        {
            // Round the far side the way along the ground is short, and the point isn't near: the straight distance, but to
            // the point brought to the craft's own height (a craft 1 km over its point is at it: measured whole, a hover that
            // had climbed flew at full speed after every centimetre it was off).
            far = line.Length();
            if (GravityFrames.Point is { } ball)
            {
                var out1 = s.HoldPos - ball.Center;
                var len = out1.Length();
                if (len > 1)
                    far = (ball.Center + out1 * ((pos - ball.Center).Length() / len) - pos).Length();
            }
        }
        // Where it would be going, flying to its point: slowing on the way in, and on a ship no faster than its retros can stop it in half
        // their reach (a 335 t design on one retro, asked to its point at 0.4 of the way a second, came in at 86 m/s, overshot by 400 m and
        // went round it for minutes, 2026-12-01).
        var goSpeed = MathF.Min(0.5f * ground * far, maxSpeed);
        if (pattern == FlightPattern.Ship && s.BackForce > 0)
            goSpeed = MathF.Min(goSpeed, MathF.Max(ShipStill, MathF.Sqrt(ShipBrakeShare * 2 * s.BackForce / MathF.Max(1, c.Mass) * far)));
        var toLen = toward.Length();
        var wish = holdPos && toLen > 0.01f ? toward / toLen * goSpeed : Vector3.Zero;
        var look = default(Vector3);
        var aiming = false;
        if (mouse)
        {
            look = GravityFrames.Forward(com, c.Parts[seat].AimYaw, c.Parts[seat].AimPitch);
            var flat = look - up * Vector3.Dot(look, up);
            aiming = flat.LengthSquared() > 1e-4f;
            if (aiming)
                s.HoldHead = HeadingOf(flat, up, north);
        }
        else if (holdPos && far > (floats ? 25 : 6) && !(setDown && pattern == FlightPattern.Ship))
            s.HoldHead = course; // (a ship near the point stops turning for it: she can only go forward, and would hunt round it. Set down by an order, a ship
                                 // holds her heading all the way: her drive and retros take the drift fore and aft, her RCS across. Turned for the point as she
                                 // drifted, her push went round with her nose and the Gleaner spiralled out to 75 m/s and 700 m off, and rolled over on touching down, 2026-12-01)
        else if (!s.HeadHeld || ask.Yaw != 0)
        {
            s.HoldHead = a.Heading;
            s.HeadHeld = true;
        }
        var headErr = Wrap(s.HoldHead - a.Heading);

        // Over the ground: the speed each way it is asked to go at.
        var vel = Along(c.Vel, up);
        var vFront = Vector3.Dot(vel, a.FlatFront);
        var vSide = Vector3.Dot(vel, a.FlatRight);
        float wantFront, wantSide;
        if (s.Settling && vel.LengthSquared() <= ShipStill * ShipStill)
            s.Settling = false;
        if (s.Settling && holdPos && mode == FlightMode.Hover && pattern == FlightPattern.Ship)
            s.HoldPos = pos; // (let go, a ship holds where it comes to rest, not where the keys were let go: on its retros it takes 60 m to stop from 37 m/s, and flew back)
        if (ask.Forward != 0 || ask.Side != 0 || !holdPos)
        {
            wantFront = ask.Forward * maxSpeed;
            wantSide = ask.Side * maxSpeed;
            if (holdPos && mode == FlightMode.Hover)
            {
                s.HoldPos = pos;
                s.Settling = true;
            }
        }
        else
        {
            wantFront = Vector3.Dot(wish, a.FlatFront);
            wantSide = Vector3.Dot(wish, a.FlatRight);
        }

        // Flip and burn (Karl, 2026-11-29: bow retros near the ground and for docking, flip and burn at high speed in space). Dampened and braking fast,
        // high over the ground or out in space, where its retros would take far longer than turning its stern into the way it goes and stopping on the
        // main drive, it turns (the nose on the way back, as a mouse look would) and the stop it asks for comes on the drive once it is round. Only S
        // flips it (letting go never turns the nose away); out in space it stops against the nearest ship or station, not the planet (its orbit).
        // Slow again, the nose goes back to the look.
        var flipAgainst = FlipCheck(world, c, ref s, p, d, pattern, ask, autopilot, height, rates.X);

        // What each loop is asked for.
        float tiltPitch = trimPitch, tiltRoll = trimRoll;
        var yawRate = ask.Yaw != 0 ? ask.Yaw * rates.Z : Math.Clamp(1.5f * strength * response.Z * headErr, -rates.Z, rates.Z);
        var acroPitch = float.NaN;
        var acroRoll = float.NaN;
        var pushes = f.CanDo(FlightEffectors.Forward);
        var slides = f.CanDo(FlightEffectors.Right);
        switch (pattern)
        {
            case FlightPattern.Plane:
            {
                var speed = MathF.Max(c.Vel.Length(), 1f);
                if (holdPos && far < 3 * speed)
                    headErr = Wrap(course + MathF.PI / 2 - a.Heading); // (it can't stop: it goes round the point)
                var turn = holdHead || holdPos || aiming ? Math.Clamp(1.2f * headErr, -maxBank, maxBank) : 0f;
                tiltRoll += ask.Roll * maxBank + turn;
                if (holdAlt)
                    tiltPitch += Math.Clamp(MathF.Asin(Math.Clamp(climbWant / speed, -1, 1)), -maxPitch, maxPitch) + ask.Pitch * maxPitch * 0.5f;
                else
                    tiltPitch += ask.Pitch * maxPitch + (aiming ? Math.Clamp(MathF.Asin(Math.Clamp(Vector3.Dot(look, up), -1, 1)), -maxPitch, maxPitch) : 0);
                yawRate = (speed > 5 ? g * MathF.Tan(Math.Clamp(a.Roll, -1.2f, 1.2f)) / speed * Gain(p, d, CfgKey.TurnCoord) : 0) + ask.Yaw * rates.Z; // (the rudder follows the bank)
                if (!level && !holdAlt && !holdHead && !holdPos && !aiming)
                {
                    acroPitch = ask.Pitch * rates.X;
                    acroRoll = ask.Roll * rates.Y * 2;
                }
                break;
            }
            case FlightPattern.Rocket:
                tiltPitch += ask.Pitch * maxPitch;
                tiltRoll += ask.Roll * maxBank;
                if (aiming)
                {
                    // The nose (its up) on the look.
                    tiltPitch += Math.Clamp(MathF.Asin(Math.Clamp(Vector3.Dot(look, a.FlatFront), -1, 1)), -maxPitch, maxPitch);
                    tiltRoll += Math.Clamp(MathF.Asin(Math.Clamp(Vector3.Dot(look, a.FlatRight), -1, 1)), -maxBank, maxBank);
                }
                else if (holdPos)
                {
                    tiltPitch += -LeanFor(ground * (wantFront - vFront), g, maxPitch);
                    tiltRoll += LeanFor(ground * (wantSide - vSide), g, maxBank);
                }
                yawRate = ask.Yaw * rates.Z;
                break;
            case FlightPattern.Ship:
            {
                // No level held: the nose goes where the seat looks, by the shortest turn, whichever way it points now (straight down too).
                float pitchTo = 0, yawTo = 0;
                if (mouse || s.Flipping)
                {
                    var to = s.Flipping ? -Vector3.Normalize(c.Vel - flipAgainst) : look; // (flip and burn: the nose on the way back, its stern into the way it goes; on keys alone it stays as it came round)
                    var cos = Math.Clamp(Vector3.Dot(a.Front, to), -1, 1);
                    var axis = Vector3.Cross(a.Front, to);
                    var sin = axis.Length();
                    var turn = sin > 1e-5f ? axis * (MathF.Atan2(sin, cos) / sin) : cos < 0 ? a.Up * MathF.PI : Vector3.Zero; // (right behind: over the top)
                    pitchTo = Vector3.Dot(turn, a.Right);
                    yawTo = -Vector3.Dot(turn, a.Up);
                }
                else if (level && ask.Pitch == 0 && g > 0.3f)
                    pitchTo = -a.Pitch; // (in a sky, nobody pitching it: nose level to the ground's up, as Level says, or an order lands it tipped as it came in.
                                        // Its rate loop has no integral on Ship keys, so held at a rate of nought alone a steady push off the centre of mass
                                        // (lift jets at full on Shift) tipped a design's nose up 21 deg, and W then sank it 1.4 m: 2026-11-29)
                acroPitch = Math.Clamp(Toward(pitchTo, loop * response.X, s.Turning.X, s.Inertia.X) + ask.Pitch * rates.X, -rates.X, rates.X);
                if (!(autopilot && !mouse && ask.Yaw == 0)) // (its autopilot, nobody steering: the heading it holds or the way to its point, as worked out above)
                    yawRate = Math.Clamp(Toward(yawTo, loop * response.Z, s.Turning.Z, s.Inertia.Z) + ask.Yaw * rates.Z, -rates.Z, rates.Z);
                if (ask.Roll != 0 || !level)
                    acroRoll = ask.Roll * rates.Y;
                else
                    acroRoll = Math.Clamp(-loop * response.Y * a.Roll * Math.Clamp(2f * MathF.Cos(a.Pitch), 0, 1), -rates.Y, rates.Y); // (let go, it rolls back upright, but not while it points up or down)
                break;
            }
            default:
                if (!level)
                {
                    acroPitch = -ask.Forward * rates.X;
                    acroRoll = ask.Side * rates.Y;
                }
                else
                {
                    // It leans only along what it has no jet for: a hover platform stays level.
                    // A steady push from something it can't cancel (a tail rotor's side force, a load off the mast, the wind) is worked out slowly, or it would drift for ever.
                    // (A speed loop of gain k holding on an integral of k * k / 4 is the least it can be and not swing: more, and with the attitude's own lag it rings for ever.)
                    var ease = armed ? 0.2f * ground * ground / MathF.Max(g, 0.1f) * dt * Gain(p, d, CfgKey.WindHold) : 0;
                    if (!pushes && !floats)
                    {
                        s.Lean.X = Math.Clamp(s.Lean.X + (ask.Forward != 0 ? 0 : ease * Math.Clamp(wantFront - vFront, -LeanErr, LeanErr)), -maxPitch * 0.5f, maxPitch * 0.5f);
                        tiltPitch += -LeanFor(ground * (wantFront - vFront), g, maxPitch) - s.Lean.X;
                    }
                    if (!slides && !floats)
                    {
                        s.Lean.Y = Math.Clamp(s.Lean.Y + (ask.Side != 0 ? 0 : ease * Math.Clamp(wantSide - vSide, -LeanErr, LeanErr)), -maxBank * 0.5f, maxBank * 0.5f);
                        tiltRoll += LeanFor(ground * (wantSide - vSide), g, maxBank) + s.Lean.Y;
                    }
                }
                break;
        }

        // Attitude to turning, turning to torque.
        var idle = ask.Pitch == 0 && ask.Roll == 0 && ask.Forward == 0 && ask.Side == 0 ? Gain(p, d, CfgKey.AutoLevel) : 1f; // (how hard it comes level when let go)
        var pitchErr = Wrap(tiltPitch - a.Pitch);
        var rollErr = Wrap(tiltRoll - a.Roll);
        var want = new Vector3(
            !float.IsNaN(acroPitch) ? acroPitch : Math.Clamp(loop * response.X * idle * pitchErr, -rates.X, rates.X),
            !float.IsNaN(acroRoll) ? acroRoll : Math.Clamp(loop * response.Y * idle * rollErr, -rates.Y, rates.Y),
            yawRate);
        var rateErr = freeTurn && !s.Flipping ? want : want - a.Rate; // (stability off: what the keys ask, whatever it turns at now, and nought let go)
        var torque = default(Vector3); // (N m, for the mix)
        var units = default(Vector3); // (-1..1, for the outputs)
        var kRate = (pattern == FlightPattern.Ship && s.HasRcs ? MathF.Min(3f * loop, ShipRateLag / turnSpool) : 3f * loop) * preset.Y; // (a ship's rate loop over its jets' spool lag, damped: with no air to stop its turns any more it rang)
        var speedNow = c.Vel.Length();
        var surface = pattern == FlightPattern.Plane ? MathF.Min(1, PlaneSpeed / MathF.Max(speedNow, PlaneSpeed * 0.5f)) : 1f;
        surface *= surface;
        var settling = armed && pattern != FlightPattern.Ship && (c.Vel.LengthSquared() > 0.25f || !float.IsNaN(acroPitch) || pattern != FlightPattern.Plane); // (a plane parked: its surfaces just follow the stick; a ship's turns are long and one way, and a hold wound up on one would swing it past the next)
        if (pattern == FlightPattern.Ship)
            s.Integral = default;
        var mainLevel = MathF.Max(0.1f, pattern == FlightPattern.Rocket ? p.Mem : 1f);
        for (var axis = 0; axis < 3; axis++)
        {
            var known = axis == 0 ? s.Inertia.X : axis == 1 ? s.Inertia.Y : s.Inertia.Z;
            var auth = axis == 0 ? s.Auth.X : axis == 1 ? s.Auth.Y : s.Auth.Z;
            var integral = axis == 0 ? s.Integral.X : axis == 1 ? s.Integral.Y : s.Integral.Z;
            var err = axis == 0 ? rateErr.X : axis == 1 ? rateErr.Y : rateErr.Z;
            var accel = kRate * (axis == 0 ? damping.X : axis == 1 ? damping.Y : damping.Z) * err + integral;
            var t = accel * known;
            var most = axis == 0 ? s.Most.X : axis == 1 ? s.Most.Y : s.Most.Z;
            var unit = auth != 0 ? Math.Clamp(t / (auth * mainLevel), -most, most) : Math.Clamp((0.5f * strength * err + 0.1f * integral) * surface, -1, 1);
            if (settling && MathF.Abs(unit) < most)
                integral = Math.Clamp(integral + 0.6f * loop * (axis == 0 ? hold.X : axis == 1 ? hold.Y : hold.Z) * err * dt, -2f, 2f);
            if (axis == 0)
            {
                torque.X = t;
                units.X = unit;
                s.Integral.X = integral;
            }
            else if (axis == 1)
            {
                torque.Y = t;
                units.Y = unit;
                s.Integral.Y = integral;
            }
            else
            {
                torque.Z = t;
                units.Z = unit;
                s.Integral.Z = integral;
            }
        }

        if (pattern == FlightPattern.Plane)
        {
            // A stick moves the surface as well as asking for a rate: what the keys do doesn't wait for a loop, and it pulls a tail down on the ground.
            torque.X += ask.Pitch * 0.6f * f.Scale[FlightEffectors.Pitch];
            torque.Y += ask.Roll * 0.6f * f.Scale[FlightEffectors.Roll];
            torque.Z += ask.Yaw * 0.6f * f.Scale[FlightEffectors.Yaw];
        }

        // The height loop.
        var kv = 2.4f * MathF.Min(1.2f, 0.8f / spool) * strength * Gain(p, d, CfgKey.ClimbDamping);
        var climbErr = climbWant - climb;
        c.StabErr = new Vector4(pitchErr * 180f / MathF.PI, rollErr * 180f / MathF.PI, (want.Z - a.Rate.Z) * 180f / MathF.PI, climbErr);
        var lean = MathF.Max(MinCos, Vector3.Dot(a.Up, up));
        var climbAccel = Math.Clamp(kv * climbErr + s.AltIntegral, -0.9f * g, 2f * g);
        var liftForce = MathF.Max(0, (c.Mass * (g * carried + climbAccel) - c.LiftNow) / lean);

        // The demand, and everything it found shares it.
        Span<float> demand = stackalloc float[FlightEffectors.Rows];
        demand.Clear();
        ReadOnlySpan<float> weights = [0.25f, 0.6f, 0.25f, 1, 1, 1];
        demand[FlightEffectors.Pitch] = floats ? 0 : torque.X;
        demand[FlightEffectors.Roll] = floats ? 0 : torque.Y;
        demand[FlightEffectors.Yaw] = torque.Z;
        var forwardPush = 0f;
        var side = 0f;
        if (rotor)
        {
            demand[FlightEffectors.Up] = liftForce;
            forwardPush = pushes ? Math.Clamp(c.Mass * ground * 2 * (wantFront - vFront) / MathF.Max(1, s.FrontForce), -1, 1) : Math.Clamp(ground * (wantFront - vFront) / 3, -1, 1);
            side = Math.Clamp(ground * (wantSide - vSide) / 3, -1, 1);
            if (pushes)
                demand[FlightEffectors.Forward] = c.Mass * ground * 2 * (wantFront - vFront);
            if (slides)
                demand[FlightEffectors.Right] = c.Mass * ground * 2 * (wantSide - vSide);
            if (!f.CanDo(FlightEffectors.Up) || c.BurnerCount + c.CellCount > 0)
                Height(c, ref s, ref p, liftForce, climbErr, height, climb, output, dt);
        }
        else if (pattern == FlightPattern.Ship)
        {
            // Along its own axes: what the keys ask for, else stopped (every way it has a push for); its weight held up whichever way it lies.
            // Let go, it holds its height as a rotorcraft does (the height loop above), from where it can stop.
            // Its autopilot flies it the same way: to the height it holds, and over the ground to its point (an order from the
            // command view climbs a ship out of the sky like this: Game/GameNav.cs). Hands on the keys come first.
            var letGo = ask.Forward == 0 && ask.Side == 0 && ask.Lift == 0;
            // Out in space (a ship of the star system's flight, GameSpaceLaunch.cs) its speed over the planet is its orbit: the dampeners don't fight
            // it (they stopped it dead over the ground and held it up there on its drives). Hands off it coasts and the keys burn, as with them off; S
            // at speed flips and burns. Its autopilot, an order and a crew still fly it their own way.
            var spaceFree = c.SpaceShip != 0 && !s.Flipping && !autopilot && !c.CrewAims && c.NavThrottle < 0;
            if (Coasts(c, p, d, autopilot) || spaceFree)
            {
                // Dampeners off (the pilot's seat key, CfgKey.Dampeners): no drift is cancelled. The keys burn along its axes as hard as they would from a
                // standstill, and let go it coasts on whatever it has, so a pilot can match another ship's speed by hand. Its weight isn't held up either
                // (Karl, 2026-12-02: dampeners off left the lift jets burning): let go under a sky, it falls, and Shift burns it up. Its turns are the
                // stability control's (Level, its own seat key): only the way it goes is left alone here. Out in the star system (GameSpaceLaunch.cs) the
                // orbit is the space flight's.
                s.HoldAlt = height;
                s.AltHeld = true;
                var burn = c.Mass * 3 * ground * (a.Front * (ask.Forward * maxSpeed) + a.Right * (ask.Side * maxSpeed) + a.Up * (ask.Lift * (ask.Lift > 0 ? maxClimb : maxDescent)))
                           + (c.SpaceShip == 0 && !piloted ? up * MathF.Max(0, weight - c.LiftNow) : Vector3.Zero); // (left with nobody at the controls: held up, not dropped)
                demand[FlightEffectors.Forward] = Vector3.Dot(burn, a.Front);
                demand[FlightEffectors.Up] = Vector3.Dot(burn, a.Up);
                demand[FlightEffectors.Right] = Vector3.Dot(burn, a.Right);
            }
            else
            {
            // Level held on the keys in a sky (no mouse steering): W and the side keys go along the flat, whatever the nose does, and the height is held
            // until Shift or Ctrl moves it (a ship flown straight ahead sank 7 m in 5 s when only its vertical speed was pushed at, with nothing to bring
            // it back: 2026-11-26). Steered by the mouse, or not levelled, the keys go along its own axes; the height is still held while what they ask
            // hardly climbs or dives (within about 6 degrees), else it is let go and held again from wherever it gets to.
            var levelKeys = level && !mouse && g > 0.3f;
            var (front, right) = levelKeys ? (a.FlatFront, a.FlatRight) : (a.Front, a.Right);
            var holdsHeight = ask.Lift == 0 && (levelKeys || MathF.Abs(Vector3.Dot(front, up) * ask.Forward) + MathF.Abs(Vector3.Dot(right, up) * ask.Side) < 0.1f);
            if (!holdsHeight)
            {
                s.HoldAlt = height + (climb > 0 ? climb * climb / (2 * stopping) : 0);
                s.AltHeld = true;
                s.Rising = climb > 0;
            }
            var wantVel = front * (ask.Forward * maxSpeed) + right * (ask.Side * maxSpeed) + a.Up * (ask.Lift * (ask.Lift > 0 ? maxClimb : maxDescent)) + (holdsHeight ? up * climbWant : Vector3.Zero);
            if (letGo && holdPos)
                wantVel += a.FlatFront * wantFront + a.FlatRight * wantSide;
            if (s.Flipping)
                wantVel = flipAgainst; // (stopping, against the ground or what is near out in space: S asks for a stop, not to go back along a nose that now points back)
            var push = c.Mass * 3 * ground * (wantVel - c.Vel) + (c.SpaceShip == 0 ? up * MathF.Max(0, weight - c.LiftNow) : Vector3.Zero);
            demand[FlightEffectors.Forward] = Vector3.Dot(push, a.Front);
            demand[FlightEffectors.Up] = Vector3.Dot(push, a.Up);
            demand[FlightEffectors.Right] = Vector3.Dot(push, a.Right);
            }
            forwardPush = s.FrontForce > 0 ? Math.Clamp(demand[FlightEffectors.Forward] / s.FrontForce, -1, 1) : 0;
            side = s.UpForce > 0 ? Math.Clamp(demand[FlightEffectors.Right] / s.UpForce, -1, 1) : 0;
        }
        else if (pattern == FlightPattern.Rocket)
        {
            if (holdAlt)
                p.Mem = s.UpForce > 0 ? Math.Clamp(liftForce / s.UpForce, 0, 1) : Math.Clamp(p.Mem + climbErr * 0.05f * dt, 0, 1);
            demand[FlightEffectors.Up] = Curved(p.Mem, ConstructConfig.Get(p, d, CfgKey.ThrottleCurve, 0)) * s.UpForce;
        }
        else
            demand[FlightEffectors.Forward] = Curved(p.Mem, ConstructConfig.Get(p, d, CfgKey.ThrottleCurve, 0)) * s.FrontForce;
        f.ThrustShare = Gain(p, d, CfgKey.ThrustLimit);
        f.RotorShare = Gain(p, d, CfgKey.CollectiveRange);
        Mix(c, f, demand, weights);

        // The same demands on its outputs, for whatever is wired by hand.
        output.Clear();
        var top = rotor ? s.UpForce > 0 ? Math.Clamp(liftForce / s.UpForce, 0, 1) : output[OutLift] : 0;
        if (pattern == FlightPattern.Ship)
        {
            output[OutThrottle] = MathF.Max(0, forwardPush);
            output[OutReverse] = MathF.Max(0, -forwardPush);
            output[OutStrafeRight] = MathF.Max(0, side);
            output[OutStrafeLeft] = MathF.Max(0, -side);
            output[OutLift] = s.UpForce > 0 ? Math.Clamp(demand[FlightEffectors.Up] / s.UpForce, 0, 1) : 0;
        }
        else if (rotor)
        {
            output[OutThrottle] = MathF.Max(0, forwardPush);
            output[OutReverse] = MathF.Max(0, -forwardPush);
            output[OutStrafeRight] = MathF.Max(0, side);
            output[OutStrafeLeft] = MathF.Max(0, -side);
            output[OutLift] = s.UpForce > 0 ? top : c.StabBurn >= 0 ? c.StabBurn : Math.Clamp(0.5f + climbAccel / (2 * g), 0, 1);
            output[OutVent] = c.StabVent;
            output[OutFrontLeft] = Math.Clamp(output[OutLift] + 0.25f * (units.X + units.Y), 0, 1);
            output[OutFrontRight] = Math.Clamp(output[OutLift] + 0.25f * (units.X - units.Y), 0, 1);
            output[OutRearLeft] = Math.Clamp(output[OutLift] + 0.25f * (units.Y - units.X), 0, 1);
            output[OutRearRight] = Math.Clamp(output[OutLift] - 0.25f * (units.X + units.Y), 0, 1);
        }
        else
        {
            output[OutThrottle] = Math.Clamp(p.Mem + MathF.Max(0, ask.Throttle), 0, 1);
            output[OutReverse] = MathF.Max(0, -ask.Throttle);
            if (pattern == FlightPattern.Plane)
                output[OutFlaps] = Math.Clamp(1 - speedNow / MathF.Max(1, 0.5f * maxSpeed), 0, 1);
        }
        output[OutPitch] = units.X;
        if (pattern == FlightPattern.Rocket)
        {
            output[OutYaw] = units.Y;
            output[OutRoll] = units.Z;
        }
        else
        {
            output[OutYaw] = units.Z;
            output[OutRoll] = units.Y;
            output[OutLeftAileron] = units.Y; // (down, more lift: the right wing goes down)
            output[OutRightAileron] = -units.Y;
        }
        s.AltIntegral = Math.Clamp(s.AltIntegral + 0.3f * kv * Gain(p, d, CfgKey.ClimbHold) * climbErr * dt, -0.5f * g, 0.5f * g);
    }

    /// <summary>
    /// The turning rate (rad/s) that takes an angle <paramref name="err"/> away: <paramref name="gain"/> times it, but never faster than it can be stopped in what is left with
    /// half the twist it has (<paramref name="torque"/> N m on <paramref name="inertia"/> kg m2), so a heavy ship with small jets comes round slowly and doesn't swing past.
    /// </summary>
    private static float Toward(float err, float gain, float torque, float inertia)
    {
        var most = torque > 0 && inertia > 0 ? MathF.Sqrt(2 * 0.5f * torque / inertia * MathF.Abs(err)) : float.MaxValue;
        return Math.Clamp(gain * err, -most, most);
    }

    /// <summary>The lean that gives this acceleration over the ground.</summary>
    private static float LeanFor(float accel, float g, float most) => Math.Clamp(MathF.Atan2(accel, MathF.Max(g, 0.1f)), -most, most);

    /// <summary>Burners and vents: a slow trim, as the air in a bag takes a while to answer.</summary>
    private static void Height(Construct c, ref CStab s, ref CPart p, float force, float climbErr, float height, float climb, Span<float> output, float dt)
    {
        if (c.BurnerCount > 0)
        {
            p.Mem = Math.Clamp(p.Mem + (0.02f * (s.HoldAlt - height) - 0.25f * climb) * dt, 0, 1);
            c.StabBurn = Math.Clamp(p.Mem + 0.03f * (s.HoldAlt - height) - 0.4f * climb, 0, 1);
        }
        if (climbErr < -0.5f && force <= 0 && c.CellCount > 0)
            c.StabVent = Math.Clamp(-0.2f * climbErr, 0, 1);
    }
}
