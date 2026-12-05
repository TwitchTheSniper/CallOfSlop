using System.Numerics;

namespace CallOfSlop;

/// <summary>Why a drivetrain that is built right isn't driving this tick (the HUD; it goes to clients in the pose).</summary>
public enum DriveNote : byte
{
    None,
    ClutchOut, // a clutch on the drive line is disengaged
    JointAngle, // a U joint is bent past its angle (full steering lock): its wheels lose the drive
    NeedsStarter, // a diesel or a turbine on a construct with no battery
    Flat, // an electric motor's battery is flat (or doesn't reach it)
    Slipping, // a belt is slipping (more torque than it carries)
    Shifting, // a gear change: the power is cut for a moment
    Spooling, // a turbine spooling up
}

/// <summary>
/// The drivetrain families (docs/sandbox/CONSTRUCTS.md, "Drivetrain parts"): which wheels the engine drives, through
/// what (gearboxes, shafts, U and CV joints, chains and belts, clutches, transfer cases, differentials and hubs), and
/// how hard. Built with the caches (<see cref="Construct.Rebuild"/>); <see cref="ConstructDrive.Tick"/> runs the engine
/// each tick for the wheels.
/// </summary>
public sealed partial class Construct
{
    public const int MaxGates = 16;
    public const int MaxGroups = 12;
    public float Rpm; // the engine (server; clients get it in the pose)
    public float Spool; // a turbine's spool, 0..1
    public float ShiftTimer; // seconds of a gear change's power cut left
    public float DriveTorque; // N m out of the engine this tick (after its curve, the throttle, a spool, a shift)
    public DriveNote Note; // why it isn't driving right now (with a drivetrain that is built right)
    public string DriveBlock = ""; // what in the drive line stops it (part of DriveProblem)
    public float TransEff = 1f; // the gearbox's efficiency (or 0 without one)
    public int ShiftGear = -1; // the gear the last tick ran in (a change starts the shift's power cut)
    public ushort ShiftKeys; // the driver's shift keys last tick (R up, sprint down)
    public int AutoMax = 99; // an automatic's highest gear (a wired signal)
    public Vector3 DriveFwd = -Vector3.UnitZ; // which way forward rolls, body frame (BuildRollSense)
    public bool SteerDiff; // a steering differential drives wheels here: the player chose skid steering, whatever else steers
    public float SteerSignal; // the wired steering this tick (the largest of its steering differentials': -1 to 1, 1 is right, as the seat's keys)
    public bool SteerRuns; // a steering wire asks the engine to run (no seat needed; the engine's own run wire, off, wins)
    public ushort SteerWired; // the drive groups whose steering differential has a wire in: it wins over the seat's steering
    public readonly float[] GroupSteer = new float[MaxGroups]; // ...and their signals
    public readonly byte[] GroupMode = new byte[MaxGroups]; // each drive group's SteerMode (0 but on a steering differential)
    public SteerMode SteerKind; // the first steering differential's: what a track's undriven wheels follow
    public bool SteerTorque; // the steering asks the engine for torque (not when only clutches do the steering)
    public bool SkidDrive; // the steering asks the engine for torque: SkidSteer or SteerDiff
    public bool SkidSteer; // driven wheels and none that steer: the steering drives the sides against each other (a tracked crawler)
    public readonly ushort[] GatePart = new ushort[MaxGates];
    public readonly byte[] GateKind = new byte[MaxGates]; // 0 clutch, 1 a transfer case's front, 2 a U/CV joint's angle
    public readonly float[] GateAngle = new float[MaxGates]; // a U/CV joint: the most it bends (radians)
    public readonly sbyte[] GateJoint = new sbyte[MaxGates]; // a U/CV joint: the joint whose angle it follows
    public int GateCount;
    public ushort GateOpen; // this tick
    public readonly ushort[] GroupPart = new ushort[MaxGroups]; // the differential or hub of each drive group
    public int GroupCount;
    public bool[] PtoDriven = new bool[FirstParts]; // a moving joint on a power take-off: runs while the engine does
    public bool BeltSlipping;
    public bool HasPowertrain; // a working engine with what it runs on and a working transmission on it (the drive line may end in wheels, a power take-off, or nothing), or with no transmission a drive line of its own to a drill (ConstructDrillDrive.cs)
    public readonly float[] GroupGrip = new float[MaxGroups]; // this tick: the least grip among each group's touching wheels (last tick's)

    /// <summary>The engine has what it runs on (fuel in the tanks, or it needs none).</summary>
    public bool HasFuel => Engine < 0 || Engine >= PartCount || DefOf(Engine).FuelKind != EngineFuel.Fuel || FuelLeft > 0;

    private void BuildWheels()
    {
        var old = WheelCount;
        Span<float> keep = stackalloc float[MaxWheels];
        for (var k = 0; k < old; k++)
            keep[k] = Wheels[k].Compression;
        WheelCount = 0;
        LeadCount = 0;
        TrackUnits = false;
        for (var t = 0; t < TrackPartCount; t++)
            TrackWheel[t] = ushort.MaxValue;
        foreach (var i in Specials) // (wheels are special parts: ConstructRebuild.cs)
        {
            if (WheelCount >= MaxWheels)
                break;
            if (!IsRaycastWheel(i))
                continue;
            var s = SuspensionOf(i);
            var loop = i < TrackOf.Length ? TrackOf[i] : (byte)0; // (on a track)
            var sprung = s >= 0;
            if (!sprung)
                s = i; // (a track's wheel on no suspension: the track's own pads give a little)
            var d = Parts[i].D;
            var sd = Parts[s].D;
            PartBounds(i, out var mn, out var mx);
            var centre = (mn + mx) * 0.5f;
            // The axle: the wheel's axle socket direction, turned into the body.
            var axleDir = (byte)0;
            for (var k = 0; k < d.Sockets.Length; k++)
                if (d.Sockets[k].Kind == SocketKind.Axle)
                {
                    axleDir = Rot24.ApplyDir(Parts[i].Rot, d.Sockets[k].Dir);
                    break;
                }
            var axle = ConstructParts.DirVector(axleDir);
            if (MathF.Abs(DirToRest(Parts[i].Seg, axle).Y) > 0.5f)
                continue; // a wheel lying flat doesn't roll: it is a box like any other
            var flat = Parts[i].Broken && d.FlatTyre; // a punctured tyre runs on its rim
            var rays = d.TrackRays > 0 ? d.TrackRays : 1;
            var seat = UpIn(Parts[i].Seg); // (welded on at an angle, its frame's own up isn't the body's)
            var along = Vector3.Normalize(Vector3.Cross(axle, seat)); // a track's length runs across its axle
            for (var r = 0; r < rays && WheelCount < MaxWheels; r++)
            {
                var at = rays == 1 ? centre : centre + along * ((r / (rays - 1f) - 0.5f) * (d.TrackLength - 2 * d.WheelRadius));
                if (WheelCount == Wheels.Length)
                    Array.Resize(ref Wheels, Math.Min(MaxWheels, Math.Max(8, WheelCount * 2)));
                ref var w = ref Wheels[WheelCount];
                w = new CWheel
                {
                    Part = (ushort)i,
                    Suspension = (ushort)s,
                    Centre = at + seat * (sd.Travel * 0.5f), // drawn and cast from the top of its travel
                    Up = seat,
                    Axle = axle,
                    Radius = flat ? d.WheelRadius * 0.75f : d.WheelRadius,
                    HalfWidth = 0.5f * Vector3.Dot(mx - mn, Vector3.Abs(axle)),
                    Travel = sd.Travel,
                    Frequency = sd.Frequency,
                    Damping = sd.Damping,
                    Grip = d.Grip * d.Friction * (flat ? 0.5f : 1f),
                    Offroad = d.OffroadGrip,
                    Side = d.SideGrip,
                    Roll = flat ? d.RollResist * 4 + 0.03f : d.RollResist,
                    MaxLoad = sd.MaxLoad,
                    Track = d.TrackRays > 0,
                    Drivable = d.Drivable,
                    Steers = !Rigid(Parts[i].Seg), // (steering is a joint since milestone 2: a wheel on a steering pivot)
                    Compression = WheelCount < old ? keep[WheelCount] : 0,
                    Seg = Parts[i].Seg,
                    Slew = sd.Slew,
                    UnitScale = 1,
                    Band = d.TrackRays > 0 ? ConstructTracks.Thickness(ConstructTracks.UnitLink(d.WheelRadius)) : 0,
                };
                BuildArm(ref w, in Parts[s], sd, centre);
                if (loop != 0)
                    ConstructTracks.Join(this, ref w, i, loop, sprung);
                if (w.Track && w.Slew <= 0)
                    w.Slew = ConstructTracks.Slew; // (a track bridges a kerb: its contact climbs it, it isn't hit by it)
                WheelCount++;
                TrackUnits |= d.TrackRays > 0;
                if (d.TrackRays > 0 && r == rays - 1)
                    ConstructTracks.LeadRays(this, along, centre, d, keep, old);
            }
        }
        if (WheelCount >= MaxWheels)
            Caps.Hit("wheel and track rays a construct", MaxWheels); // (a raycast each a tick: past this a wheel is a plain part)
        ConstructTracks.BuildStations(this, keep, old);
        BuildSprings();
        BuildLegs(); // (walker legs: ConstructWalk.cs)
        BuildHubMotors();
    }

    /// <summary>
    /// The spring feet (board item cs03): a working suspension on the body with nothing on its axle, the axle pointing down
    /// (within about 45 degrees), is a spring the body stands on: no wheel is needed for a suspension to spring.
    /// </summary>
    private void BuildSprings()
    {
        Span<float> keep = stackalloc float[MaxSprings];
        var old = SpringCount;
        for (var k = 0; k < old; k++)
            keep[k] = Springs[k].Compression;
        SpringCount = 0;
        foreach (var i in Specials) // (suspensions are special parts)
        {
            if (SpringCount >= MaxSprings)
                break;
            ref var p = ref Parts[i];
            var d = p.D;
            if (d.Role != PartRole.Suspension || !p.Working || p.Seg != 0 || d.Travel <= 0)
                continue;
            var axle = -1;
            for (var s = 0; s < d.Sockets.Length; s++)
                if (d.Sockets[s].Kind == SocketKind.Axle)
                {
                    axle = s;
                    break;
                }
            if (axle < 0 || SocketUsed(i, axle) || SeamUsed(i, axle))
                continue;
            SocketAt(i, axle, out var at, out var dir);
            if (ConstructParts.DirVector(dir).Y > -0.7f)
                continue; // (a bare mount on a frame's side is just a bracket)
            if (SpringCount == Springs.Length)
                Array.Resize(ref Springs, Math.Min(MaxSprings, Math.Max(4, SpringCount * 2)));
            Springs[SpringCount] = new CSpring
            {
                Part = (ushort)i,
                Origin = at,
                Travel = d.Travel,
                Frequency = d.Frequency,
                Damping = d.Damping,
                MaxLoad = d.MaxLoad,
                Compression = SpringCount < old ? keep[SpringCount] : 0,
            };
            SpringCount++;
        }
    }

    /// <summary>
    /// The drivetrain (decision: it works only when connected): a working seat, a working engine in the body that has what
    /// it runs on (fuel from a working tank touching it or through working fuel lines; a battery for an electric motor),
    /// a working transmission touching the engine, then the drive line: from the transmission through working
    /// differentials and transfer parts (each through its ports), to the suspensions bolted to a differential or a hub, or
    /// on a steering pivot that a U joint or CV joint feeds. Only those wheels are driven; the rest roll.
    /// <see cref="DriveProblem"/> says what is missing.
    /// </summary>
    /// <summary>
    /// The edges of the drive line at part <paramref name="part"/> in edge order, as a walk over every edge would meet
    /// them: its own links (by the part's link index, sorted), then every edge from <paramref name="extraFrom"/> to
    /// <paramref name="end"/> (the seams and shafts: few). Returns how many went into <paramref name="into"/>.
    /// </summary>
    private int EdgesAt(int part, Span<int> into, int extraFrom, int end)
    {
        var n = 0;
        for (var e = FirstLink(part); e >= 0 && n < into.Length; e = NextLink(e))
        {
            var k = e >> 1;
            if (n > 0 && into[n - 1] == k)
                continue; // (a link from a part to itself: once)
            var at = n++;
            while (at > 0 && into[at - 1] > k)
            {
                into[at] = into[at - 1];
                at--;
            }
            into[at] = k;
        }
        for (var k = extraFrom; k < end && n < into.Length; k++)
            into[n++] = k;
        return n;
    }

    private void BuildDrivetrain()
    {
        CanDrive = false;
        Engine = -1;
        Transmission = -1;
        DriveBlock = "";
        GateCount = 0;
        GroupCount = 0;
        SkidSteer = false;
        SteerDiff = false;
        SkidDrive = false;
        TransEff = 0;
        Array.Clear(PtoDriven);
        for (var k = 0; k < WheelCount; k++)
        {
            ref var w = ref Wheels[k];
            w.Driven = false;
            w.Group = 255;
            w.GateMask = 0;
            w.Ratio = 1;
            w.Eff = 1;
            w.CapEq = float.PositiveInfinity;
        }
        HasPowertrain = false;
        ShaftFeedCount = 0;
        ShaftLoad = 0;
        ShaftReactor = -1;
        BuildRollSense();
        // (board item cs03: no seat is needed. The drivetrain works from its inputs and links: a seat through a Driving
        // Module, or a signal wired into the engine, runs it, on a free construct or an anchored one.)
        var anyEngine = false;
        var electricNoBattery = false;
        ConstructEngine.Build(this); // (modular engines: which pieces make which engine, and its numbers)
        foreach (var i in Specials) // (engines are special parts: ConstructRebuild.cs)
        {
            if (Parts[i].D.Role != PartRole.Engine || !Rigid(Parts[i].Seg))
                continue;
            if (Parts[i].D.EngineModular)
            {
                // A flywheel is an engine when the pieces on its crank make one: its numbers are that engine's (EngineDef).
                var k = EngineOf[i] - 1;
                if (k < 0 || ModEngines![k].Output != i || !ModEngines[k].Complete)
                    continue;
                ModEngines[k].Fuelled = FuelReaches(i, k);
                if (!ModEngines[k].Fuelled)
                {
                    ModEngines[k].Fault = EngineFault.NoTank;
                    continue;
                }
                ConstructEngine.Apply(this, k);
                Engine = i;
                break;
            }
            anyEngine = true;
            if (!Parts[i].Working)
                continue;
            var fuel = Parts[i].D.FuelKind;
            if (fuel == EngineFuel.Electric && CountRole(PartRole.Battery) == 0)
            {
                electricNoBattery = true;
                continue;
            }
            if (fuel != EngineFuel.Fuel || FuelReaches(i))
            {
                Engine = i;
                break;
            }
        }
        if (Engine < 0)
            BuildReactorShaft(); // (a reactor's Shaft Take-off turns drills, pumps and rails on a body with no engine: ConstructDrillDrive.cs)
        if (Engine < 0 && LegCount > 0)
        {
            DriveProblem = ""; // (a walker walks on its legs' own power: ConstructWalkLegs.cs, the HUD's walker line)
            return;
        }
        if (Engine < 0)
        {
            DriveProblem = !anyEngine && ConstructEngine.Problem(this) is { Length: > 0 } unbuilt ? unbuilt : !anyEngine ? "no engine" : CountRole(PartRole.Engine) == 0 ? "the engine is wrecked"
                : electricNoBattery ? "the electric motor needs a working battery"
                : CountRole(PartRole.FuelTank) == 0 ? "no working fuel tank" : "no fuel line from the tank to the engine";
            return;
        }
        // The drive line's edges: the attachments, then the shaft links (routed links: a shaft from port to port, its U
        // joints each losing a little). A shaft link may end on a suspension: a half shaft (ConstructHalfShaft.cs).
        using var scratch = Scratch.Begin();
        Span<CLink> edges = scratch.Take<CLink>(LinkCount + SeamCount + ShaftEdgeCount);
        Span<float> edgeEff = scratch.Take<float>(LinkCount + SeamCount + ShaftEdgeCount);
        var edgeCount = 0;
        for (var k = 0; k < LinkCount; k++)
        {
            edgeEff[edgeCount] = 1f;
            edges[edgeCount++] = Links[k];
        }
        for (var k = 0; k < SeamCount; k++)
        {
            edgeEff[edgeCount] = 1f; // (a freeform seam is a rigid joint: sockets that meet across it drive like a link on the grid)
            edges[edgeCount++] = SeamLinks[k];
        }
        for (var k = 0; k < ShaftEdgeCount; k++)
            if (ShaftEdges[k].A < PartCount && ShaftEdges[k].B < PartCount)
            {
                edgeEff[edgeCount] = ShaftEff[k];
                edges[edgeCount++] = ShaftEdges[k];
            }
        var shaftsFrom = LinkCount + SeamCount;
        // The transmission: on the engine.
        var anyTransmission = false;
        for (var k = 0; k < edgeCount && Transmission < 0; k++)
        {
            ref var l = ref edges[k];
            var other = l.A == Engine ? l.B : l.B == Engine ? l.A : -1;
            if (other < 0 || Parts[other].D.Role != PartRole.Transmission)
                continue;
            anyTransmission = true;
            if (Parts[other].Working)
                Transmission = other;
        }
        if (Transmission < 0)
        {
            BuildShaftFeeds(edges[..edgeCount], edgeEff); // (a drill needs no gearbox: a shaft straight from the engine turns it, ConstructDrillDrive.cs)
            DriveProblem = anyTransmission ? "the transmission is wrecked" : CountRole(PartRole.Transmission, false) > 0 ? "the transmission isn't on the engine" : "no transmission";
            return;
        }
        TransEff = DefOf(Transmission).TransEfficiency;
        HasPowertrain = true; // (an engine that runs a transmission: its rpm is worked out each tick, for wheels or a power take-off)
        // The drive line, breadth first from the transmission: each part fed once, with the reduction, efficiency, torque
        // cap and gates of the way it was reached, and the differential or hub its axle output belongs to.
        Span<bool> fed = scratch.Take<bool>(PartCount);
        Span<float> ratio = scratch.Take<float>(PartCount);
        Span<float> eff = scratch.Take<float>(PartCount);
        Span<float> cap = scratch.Take<float>(PartCount);
        Span<ushort> mask = scratch.Take<ushort>(PartCount);
        Span<ushort> group = scratch.Take<ushort>(PartCount);
        Span<ushort> queue = scratch.Take<ushort>(PartCount);
        Span<bool> halfFed = scratch.Take<bool>(PartCount); // a suspension a half shaft feeds: its numbers are in ratio, eff, cap, mask, group
        halfFed.Clear();
        Span<int> inc = scratch.Take<int>(edgeCount); // (the edges at one part, in edge order: its links by the index, then every seam and shaft)
        int head = 0, tail = 0;
        queue[tail++] = (ushort)Transmission;
        fed[Transmission] = true;
        ratio[Transmission] = 1;
        eff[Transmission] = 1;
        cap[Transmission] = DefOf(Transmission).MaxTorque > 0 ? DefOf(Transmission).MaxTorque : float.PositiveInfinity;
        group[Transmission] = ushort.MaxValue;
        var anyDiff = false;
        while (head < tail)
        {
            int at = queue[head++];
            var da = Parts[at].D;
            // Leaving this part: its own ratio and losses (a differential's final drive only on its axle outputs).
            var outRatio = ratio[at] * (da.Role == PartRole.Transfer ? da.DriveRatio : 1f);
            var outEff = eff[at] * (da.Role == PartRole.Transfer ? da.DriveEfficiency : 1f);
            var outCap = da.Role is PartRole.Transfer or PartRole.Differential && da.MaxTorque > 0 ? MathF.Min(cap[at], da.MaxTorque / MathF.Max(0.01f, ratio[at])) : cap[at];
            var outMask = mask[at];
            if (da.Role == PartRole.Transfer && da.Drive is DriveKind.Clutch && GateCount < MaxGates)
                outMask |= AddGate(at, 0, -1, 0);
            if (da.Role == PartRole.Transfer && da.Drive is DriveKind.Hub or DriveKind.Stub)
                continue; // (a hub drives only its suspension: after this loop)
            var incCount = EdgesAt(at, inc, LinkCount, edgeCount);
            for (var ki = 0; ki < incCount; ki++)
            {
                var k = inc[ki];
                ref var l = ref edges[k];
                var linkEff = edgeEff[k];
                int other, sa, sb;
                if (l.A == at) (other, sa, sb) = (l.B, l.SA, l.SB);
                else if (l.B == at) (other, sa, sb) = (l.A, l.SB, l.SA);
                else continue;
                if (fed[other])
                    continue;
                var dob = Parts[other].D;
                var joint = dob.Role is PartRole.Joint or PartRole.Hinge;
                if (dob.IsRail)
                    continue; // (a shaft rail's Drive in is a shaft feed: ConstructDrillDrive.cs)
                var half = dob.Role == PartRole.Suspension && k >= shaftsFrom;
                if (dob.Role is not (PartRole.Differential or PartRole.Transfer) && !joint && !half)
                    continue;
                if (da.Role == PartRole.Joint)
                    continue; // (a steering pivot passes the drive on only to the suspension on its leaf: after this loop)
                if (dob.Role == PartRole.Transfer && dob.Ports.Length > 0 && Array.IndexOf(dob.Ports, sb) < 0
                    || da.Role == PartRole.Transfer && da.Ports.Length > 0 && Array.IndexOf(da.Ports, sa) < 0)
                {
                    Block($"the {(dob.Role == PartRole.Transfer && dob.Ports.Length > 0 && Array.IndexOf(dob.Ports, sb) < 0 ? dob.Name : da.Name).ToLowerInvariant()} is fitted by its side: the drive goes in and out of its ends");
                    continue;
                }
                if (half)
                {
                    if (da.Role == PartRole.Transfer && da.Drive == DriveKind.Pto)
                        Block("a power take-off runs joints, not wheels");
                    else if (!halfFed[other])
                    {
                        // Out of a differential: its final drive, and the wheel is in its group. Else the line's own numbers, and a group of its own.
                        var diff = da.Role == PartRole.Differential;
                        halfFed[other] = true;
                        ratio[other] = diff ? outRatio * da.DiffRatio : outRatio;
                        eff[other] = (diff ? outEff * da.DiffEfficiency : outEff) * linkEff;
                        cap[other] = outCap;
                        group[other] = diff ? (ushort)at : group[at] != ushort.MaxValue ? group[at] : (ushort)at;
                        mask[other] = outMask;
                        if (da.Role == PartRole.Transfer && da.Drive == DriveKind.TransferCase && sa == da.FrontPort && GateCount < MaxGates)
                            mask[other] |= AddGate(at, 1, -1, 0);
                        var pivot = MoveSeg(Parts[other].Seg);
                        if (pivot > 0 && GateCount < MaxGates)
                            mask[other] |= AddGate(at, 2, (sbyte)(pivot - 1), ConstructRoutes.HalfShaftSteerRad); // (steered: a CV joint at the hub)
                    }
                    continue;
                }
                if (da.Role == PartRole.Transfer && da.Drive == DriveKind.Pto)
                {
                    if (joint && dob.JointType != JointType.Steering)
                    {
                        PtoDriven[other] = true; // (a turntable or a winch on the power take-off)
                        continue;
                    }
                }
                if (joint)
                {
                    var uj = da.Role == PartRole.Transfer && da.Drive is DriveKind.UJoint or DriveKind.CvJoint;
                    if (dob.JointType != JointType.Steering)
                    {
                        if (uj || dob.JointType == JointType.Piston)
                            Block(dob.JointType == JointType.Piston ? "a piston can't carry the drive" : $"the drive only goes through a steering pivot, not a {dob.Name.ToLowerInvariant()}");
                        continue;
                    }
                    if (!uj)
                    {
                        Block($"a steered wheel needs a U joint or CV joint to be driven (between the {da.Name.ToLowerInvariant()} and the {dob.Name.ToLowerInvariant()})");
                        continue;
                    }
                    if (!Parts[other].Working)
                        continue;
                    fed[other] = true;
                    ratio[other] = outRatio;
                    eff[other] = outEff;
                    cap[other] = outCap;
                    mask[other] = (ushort)(outMask | (GateCount < MaxGates ? AddGate(at, 2, (sbyte)JointOf(other), da.MaxAngle) : 0));
                    group[other] = group[at];
                    queue[tail++] = (ushort)other;
                    continue;
                }
                if (dob.Role == PartRole.Differential)
                    anyDiff = true;
                if (dob.Role == PartRole.Transfer && dob.Drive == DriveKind.Stub)
                {
                    Block($"a {dob.Name.ToLowerInvariant()} carries no drive: fit a hub or a differential");
                    continue;
                }
                if (!Parts[other].Working)
                {
                    Block($"the {dob.Name.ToLowerInvariant()} is wrecked");
                    continue;
                }
                if (da.Role == PartRole.Transfer && da.Drive == DriveKind.Pto)
                    continue; // (a power take-off runs joints, not wheels)
                fed[other] = true;
                var m = outMask;
                if (da.Role == PartRole.Transfer && da.Drive == DriveKind.TransferCase && sa == da.FrontPort && GateCount < MaxGates)
                    m |= AddGate(at, 1, -1, 0);
                // Out of a differential's axle (into a U or CV joint): its final drive, and its wheels are its group.
                var axleOut = da.Role == PartRole.Differential && dob.Role == PartRole.Transfer && dob.Drive is DriveKind.UJoint or DriveKind.CvJoint;
                ratio[other] = axleOut ? outRatio * da.DiffRatio : outRatio;
                eff[other] = (axleOut ? outEff * da.DiffEfficiency : outEff) * linkEff;
                cap[other] = outCap;
                mask[other] = m;
                group[other] = axleOut ? (ushort)at : group[at];
                queue[tail++] = (ushort)other;
            }
        }
        BuildShaftFeeds(edges[..edgeCount], edgeEff); // (drills on the drive line: ConstructDrillDrive.cs)
        // The wheels: a suspension on a fed differential or hub, or on the leaf of a fed steering pivot.
        var driven = 0;
        var casters = 0;
        for (var k = 0; k < WheelCount; k++)
        {
            ref var w = ref Wheels[k];
            if (w.Station)
                continue; // (a track's contact ray: the drive reaches its wheels)
            int s = w.Suspension;
            if (halfFed[s])
            {
                if (!w.Drivable)
                {
                    casters++;
                    continue;
                }
                w.Driven = true;
                w.Ratio = ratio[s];
                w.Eff = eff[s];
                w.CapEq = cap[s];
                w.GateMask = mask[s];
                var hg = -1;
                for (var q = 0; q < GroupCount; q++)
                    if (GroupPart[q] == group[s])
                        hg = q;
                if (hg < 0 && GroupCount < MaxGroups)
                {
                    hg = GroupCount++;
                    GroupPart[hg] = group[s];
                }
                w.Group = (byte)Math.Max(0, hg);
                driven++;
                continue;
            }
            var sCount = EdgesAt(s, inc, LinkCount, LinkCount + SeamCount);
            for (var si = 0; si < sCount && !w.Driven; si++)
            {
                var l = inc[si];
                int other, so;
                ref var lk = ref (l < LinkCount ? ref Links[l] : ref SeamLinks[l - LinkCount]);
                if (lk.A == s) (other, so) = (lk.B, lk.SB);
                else if (lk.B == s) (other, so) = (lk.A, lk.SA);
                else continue;
                if (!fed[other])
                    continue;
                var d = Parts[other].D;
                if (d.Role == PartRole.Transfer && d.Ports.Length > 0 && Array.IndexOf(d.Ports, so) < 0)
                    continue;
                float r, e;
                int g;
                if (d.Role == PartRole.Differential)
                    (r, e, g) = (ratio[other] * d.DiffRatio, eff[other] * d.DiffEfficiency, other); // (its rating: below)
                else if (d.Role == PartRole.Transfer && d.Drive == DriveKind.Hub)
                    (r, e, g) = (ratio[other] * d.DriveRatio, eff[other] * d.DriveEfficiency, other);
                else if (d.Role == PartRole.Joint && d.JointType == JointType.Steering && so == d.LeafIndex)
                    (r, e, g) = (ratio[other], eff[other], group[other] != ushort.MaxValue ? group[other] : other);
                else
                    continue;
                if (!w.Drivable)
                {
                    casters++;
                    break;
                }
                w.Driven = true;
                w.Ratio = r;
                w.Eff = e;
                w.CapEq = d.Role == PartRole.Differential && d.MaxTorque > 0 ? MathF.Min(cap[other], d.MaxTorque / MathF.Max(0.01f, ratio[other])) : cap[other];
                w.GateMask = mask[other];
                var gi = -1;
                for (var q = 0; q < GroupCount; q++)
                    if (GroupPart[q] == g)
                        gi = q;
                if (gi < 0 && GroupCount < MaxGroups)
                {
                    gi = GroupCount++;
                    GroupPart[gi] = (ushort)g;
                }
                w.Group = (byte)Math.Max(0, gi);
                driven++;
            }
        }
        if (driven == 0)
        {
            DriveProblem = WheelCount == 0 ? "no wheels on suspension" : casters > 0 ? "a caster wheel can't be driven"
                : DriveBlock.Length > 0 ? DriveBlock : !anyDiff ? "no differential on the transmission"
                : CountRole(PartRole.Differential) == 0 ? "the differential is wrecked" : "no wheels on the differential";
            return;
        }
        // Skid steering: driven wheels and none that steer (a tracked crawler).
        var steers = false;
        for (var k = 0; k < WheelCount; k++)
            steers |= Wheels[k].Steers;
        SkidSteer = !steers;
        var right = Vector3.Cross(DriveFwd, Vector3.UnitY);
        for (var k = 0; k < WheelCount; k++)
        {
            ref var w = ref Wheels[k];
            w.SideSign = Vector3.Dot(w.Centre - Com, right) >= 0 ? 1f : -1f;
            w.SideDrive = SkidSteer;
            if (w.Group >= GroupCount || Parts[GroupPart[w.Group]].D is not { Diff: DiffKind.Steering, Role: PartRole.Differential })
                continue;
            // (a steering differential's sides are its own: which of them a wheel is on doesn't depend on where the load sits)
            w.SideDrive = true;
            SteerDiff = true;
            PartBounds(GroupPart[w.Group], out var mn, out var mx);
            w.SideSign = Vector3.Dot(w.Centre - (mn + mx) * 0.5f, right) >= 0 ? 1f : -1f;
        }
        SkidDrive = SkidSteer || SteerDiff;
        ConstructDrive.ReadSteerModes(this);
        CanDrive = true;
        DriveProblem = "";
    }

    /// <summary>
    /// Which way forward rolls: the facing of the seat that controls it through a Driving Module (a seat welded freeform counts), else the first seat's, or across it when the wheels roll
    /// across the seat, so <see cref="DriveFwd"/> is never square to them. Each wheel's <see cref="CWheel.RollSign"/> comes from
    /// it once, here, so no wheel's sense depends on how it was mounted or which way it is steered this tick.
    /// </summary>
    private void BuildRollSense()
    {
        var f = SeatForward();
        if (ControlSeat >= 0 && ControlSeat < PartCount && Rigid(Parts[ControlSeat].Seg))
            f = DirToRest(Parts[ControlSeat].Seg, Parts[ControlSeat].D.SeatAhead(Parts[ControlSeat].Rot));
        f.Y = 0;
        f = f.LengthSquared() > 0.01f ? Vector3.Normalize(f) : -Vector3.UnitZ;
        var along = 0f;
        for (var k = 0; k < WheelCount; k++)
            along += MathF.Abs(Vector3.Dot(Vector3.Cross(DirToRest(Wheels[k].Seg, Wheels[k].Axle), Vector3.UnitY), f));
        if (WheelCount > 0 && along / WheelCount < 0.3f)
            f = Vector3.Cross(f, Vector3.UnitY); // (the wheels roll across the seat: forward is the seat's right, for all of them alike)
        DriveFwd = f;
        var across = Vector3.Cross(f, Vector3.UnitY);
        for (var k = 0; k < WheelCount; k++)
        {
            ref var w = ref Wheels[k];
            var roll = Vector3.Cross(DirToRest(w.Seg, w.Axle), Vector3.UnitY);
            var sense = Vector3.Dot(roll, f);
            if (MathF.Abs(sense) < 0.1f)
                sense = Vector3.Dot(roll, across); // (one wheel set across the rest)
            w.RollSign = sense < 0 ? -1f : 1f;
        }
    }

    private void Block(string why)
    {
        if (DriveBlock.Length == 0)
            DriveBlock = why;
    }

    private ushort AddGate(int part, byte kind, sbyte joint, float angle)
    {
        for (var g = 0; g < GateCount; g++)
            if (GatePart[g] == part && GateKind[g] == kind && GateJoint[g] == joint)
                return (ushort)(1 << g);
        var i = GateCount++;
        GatePart[i] = (ushort)part;
        GateKind[i] = kind;
        GateJoint[i] = joint;
        GateAngle[i] = angle;
        return (ushort)(1 << i);
    }
}

/// <summary>The engine each tick (server, before the wheels): gears, rpm, torque, fuel and charge, the gates.</summary>
public static class ConstructDrive
{
    public const float RpmPerRadS = 60f / MathF.Tau;

    /// <summary>
    /// The driver's shift keys (a manual or sequential box with nothing wired in): R up, sprint down, on the press. Server,
    /// every tick before the logic step (which reads and clears the seats' keys).
    /// </summary>
    public static void ShiftKeys(Construct c)
    {
        if (!c.CanDrive || c.Transmission < 0 || c.Transmission >= c.PartCount || c.DriveSeat < 0 || c.DriveSeat >= c.PartCount)
            return;
        var keys = c.Driven ? c.Parts[c.DriveSeat].Keys : (ushort)0;
        var shift = (ushort)(keys & (ConstructParts.KeyReload | (ushort)Buttons.Sprint));
        var rise = (ushort)(shift & ~c.ShiftKeys);
        c.ShiftKeys = shift;
        ref var tp = ref c.Parts[c.Transmission];
        var t = tp.D;
        var gears = t.Settings.Length;
        if (rise == 0 || t.Trans is not (TransKind.Manual or TransKind.Sequential) || gears < 2 || tp.InCount > 0)
            return;
        if ((rise & ConstructParts.KeyReload) != 0 && tp.Setting < gears - 1)
            tp.Setting++;
        if ((rise & (ushort)Buttons.Sprint) != 0 && tp.Setting > 0)
            tp.Setting--;
        c.Wake();
    }

    /// <summary>An engine's torque at <paramref name="rpm"/> as a share of its peak (0 at and past the limiter).</summary>
    public static float Curve(ConstructPartDef d, float rpm)
    {
        var max = d.MaxRpm;
        if (rpm >= max)
            return 0;
        var fade = rpm > max * 0.96f ? (max - rpm) / (max * 0.04f) : 1f;
        var idle = d.IdleRpm;
        var peak = d.PeakRpm;
        var up = Math.Clamp((rpm - idle) / MathF.Max(1, peak - idle), 0, 1);
        var down = Math.Clamp((rpm - peak) / MathF.Max(1, max - peak), 0, 1);
        var f = d.Curve switch
        {
            EngineCurve.Diesel => rpm <= peak ? 0.85f + 0.15f * up : 1 - 0.45f * down,
            EngineCurve.Electric => rpm <= peak ? 1f : peak / rpm,
            EngineCurve.Turbine => rpm <= peak ? 0.3f + 0.7f * up : 1 - 0.1f * down,
            EngineCurve.Flat => 1f,
            EngineCurve.Steam => rpm <= peak ? 1f : 1 - 0.6f * down,
            _ => rpm <= peak ? 0.55f + 0.45f * up : 1 - 0.25f * down,
        };
        return f * fade;
    }

    /// <summary>
    /// One tick of the engine for <paramref name="c"/>'s wheels: the gates (clutches, a transfer case, U joint angles), the
    /// gear (the driver's shift keys, an automatic's choice, a CVT's ratio), the rpm from the driven wheels, the torque out
    /// of the engine, the fuel or charge it uses, and each driven wheel's share. Nothing allocates.
    /// </summary>
    public static void Tick(Construct c, bool driving, float throttle, float steer, float forwardSpeed, float dt)
    {
        ReadSteerModes(c);
        c.Note = DriveNote.None;
        c.DriveTorque = 0;
        c.BeltSlipping = false;
        c.EngineLoad = MathF.Max(0, c.EngineLoad - 2f * dt); // (what the smoke follows: it rises below, with the torque it makes)
        if (!c.HasPowertrain || c.Engine < 0 || c.Engine >= c.PartCount || c.Transmission >= c.PartCount)
        {
            if (c.ShaftReactor < 0)
                c.Rpm = 0; // (a reactor's Shaft Take-off sets it: ConstructReactor.Step)
            return;
        }
        var e = c.EngineDef;
        var open = Gates(c);
        if (c.Transmission < 0)
        {
            ConstructDrillDrive.BareEngine(c, e, driving, throttle, dt); // (an engine with only drills on it: no gearbox, no wheels)
            return;
        }
        var t = c.DefOf(c.Transmission);
        ref var tp = ref c.Parts[c.Transmission];
        var gears = t.Settings.Length;
        // Which wheels the drive reaches, and how fast the engine turns through them.
        var spin = 0f; // sum of reduction / radius over the driven, reached, touching wheels
        var reached = 0;
        for (var k = 0; k < c.WheelCount; k++)
        {
            ref var w = ref c.Wheels[k];
            if (!w.Driven || (w.GateMask & ~open) != 0)
                continue;
            if (w.Touching)
            {
                spin += w.Ratio / w.Radius;
                reached++;
            }
        }
        var anyGated = false;
        for (var k = 0; k < c.WheelCount && !anyGated; k++)
            anyGated = c.Wheels[k].Driven && (c.Wheels[k].GateMask & ~open) != 0;
        if (anyGated)
            c.Note = NoteFor(c, open);
        var avgSpin = reached > 0 ? spin / reached : 0f;
        var reverse = throttle < 0;
        var speed = MathF.Abs(forwardSpeed);
        // The gear.
        float gearRatio;
        switch (t.Trans)
        {
            case TransKind.Cvt:
                // Holds the engine at its peak (or as near as the range allows).
                gearRatio = reverse ? t.ReverseRatio : avgSpin > 0 && speed > 0.1f ? Math.Clamp(e.PeakRpm / (speed * avgSpin * ConstructDrive.RpmPerRadS), t.CvtHigh, t.CvtLow) : t.CvtLow;
                c.Gear = 0;
                break;
            case TransKind.Automatic when gears > 0:
            {
                var top = Math.Max(0, Math.Min(gears - 1, tp.InCount > 0 && tp.In >= 0.5f ? (int)MathF.Round(tp.In) - 1 : gears - 1)); // (a signal of 0.5 rounds to 0: top -1 made the clamp below throw, cs01)
                var gear = Math.Clamp(c.Gear, 0, top);
                var rpmNow = speed * avgSpin * t.Settings[gear] * ConstructDrive.RpmPerRadS;
                if (c.ShiftTimer <= 0 && !reverse)
                {
                    if (gear < top && rpmNow > e.MaxRpm * 0.9f)
                        gear++;
                    else if (gear > 0 && rpmNow * t.Settings[gear - 1] / t.Settings[gear] < e.MaxRpm * 0.7f)
                        gear--;
                }
                if (reverse)
                    gear = 0;
                c.Gear = gear;
                gearRatio = reverse ? t.ReverseRatio : t.Settings[gear];
                break;
            }
            default:
                if (gears > 0)
                {
                    var gear = Math.Min((int)tp.Setting, gears - 1);
                    if (tp.InCount > 0 && tp.In >= 0.5f)
                        gear = SafeMath.Clamp((int)MathF.Round(tp.In) - 1, 0, gears - 1);
                    c.Gear = gear;
                    gearRatio = reverse ? t.ReverseRatio : t.Settings[gear];
                }
                else
                    gearRatio = reverse ? t.ReverseRatio : 1f;
                break;
        }
        if (c.ShiftGear >= 0 && c.Gear != c.ShiftGear && t.Trans != TransKind.Cvt && speed > 0.5f) // (a gear picked standing still costs nothing)
            c.ShiftTimer = t.ShiftSeconds;
        c.ShiftGear = c.Gear;
        c.GearRatio = gearRatio;
        // The rpm: the driven wheels turn the engine (it can't go below idle: the clutch slips); in the air it revs freely.
        float rpm;
        var demandNow = MathF.Max(MathF.Abs(throttle), c.SteerTorque ? MathF.Abs(steer) : 0);
        if (!driving)
            rpm = 0;
        else if (reached > 0)
            rpm = MathF.Max(e.IdleRpm + (e.PeakRpm - e.IdleRpm) * 0.7f * demandNow, speed * avgSpin * gearRatio * ConstructDrive.RpmPerRadS); // (pulling away the clutch slips: the engine revs up towards its peak)
        else
        {
            var want = ConstructGenset.Governs(c) ? c.GenRpm : (e.IdleRpm + MathF.Abs(throttle) * (e.MaxRpm * 0.95f - e.IdleRpm)) * c.ShaftShare; // (drills it can't carry pull it down; a generator set governs its speed and sheds load)
            if (c.RpmGovern > 0)
                want = MathF.Min(want, c.RpmGovern); // (a rotor's hub: ConstructRotor.cs)
            rpm = c.Rpm + Math.Clamp(want - c.Rpm, -e.MaxRpm * 2 * dt, e.MaxRpm * 2 * dt);
        }
        c.Rpm = MathF.Min(rpm, e.MaxRpm * 1.1f); // (the wheels can spin it past the limiter, coasting downhill or in a shift; not without bound)
        if (!driving)
        {
            c.Spool = MathF.Max(0, c.Spool - dt);
            c.ShaftShare = 1;
            return;
        }
        // The torque out of the engine.
        var demand = MathF.Max(MathF.Abs(throttle), c.SteerTorque ? MathF.Abs(steer) : 0);
        float amount;
        if (e.SpoolSeconds > 0)
        {
            var rate = dt / e.SpoolSeconds;
            c.Spool = Math.Clamp(c.Spool + Math.Clamp(demand - c.Spool, -2 * rate, rate), 0, 1);
            amount = c.Spool;
            if (demand > 0 && c.Spool < 0.9f * demand)
                c.Note = DriveNote.Spooling;
        }
        else
            amount = demand;
        var torque = e.EngineTorque * Curve(e, rpm) * amount;
        if (c.ShiftTimer > 0)
        {
            c.ShiftTimer -= dt;
            torque = 0;
            if (demand > 0 && c.Note == DriveNote.None)
                c.Note = DriveNote.Shifting;
        }
        // What drills on the line take, and what it runs on.
        var drills = ConstructDrillDrive.Carry(c, e, rpm, amount);
        Burn(c, e, rpm, demand, ref torque, drills, dt);
        torque = MathF.Max(0, torque - drills);
        c.DriveTorque = torque;
        c.EngineLoad = MathF.Max(c.EngineLoad, MathF.Min(1f, c.EngineLoad + 6f * dt) * (torque > 0 ? amount : 0f));
        // Each driven wheel's share: the torque goes to the drive groups (differentials, hubs) that touch, then within
        // each by its kind: an open differential with a wheel in the air passes almost nothing, a limited-slip one most
        // of it to the wheel that grips, a locked one all of it.
        Span<byte> wheelsIn = stackalloc byte[Construct.MaxGroups];
        Span<byte> touchIn = stackalloc byte[Construct.MaxGroups];
        for (var k = 0; k < c.WheelCount; k++)
        {
            ref var w = ref c.Wheels[k];
            w.Share = 0;
            if (!w.Driven || (w.GateMask & ~open) != 0 || w.Group >= Construct.MaxGroups)
                continue;
            wheelsIn[w.Group]++;
            if (w.Touching)
                touchIn[w.Group]++;
        }
        var groups = 0;
        for (var g = 0; g < c.GroupCount; g++)
        {
            c.GroupGrip[g] = float.PositiveInfinity;
            if (touchIn[g] > 0)
                groups++;
        }
        for (var k = 0; k < c.WheelCount; k++)
        {
            ref var w = ref c.Wheels[k];
            if (w.Driven && w.Touching && !w.Track && w.Group < c.GroupCount && w.LastGrip > 0)
                c.GroupGrip[w.Group] = MathF.Min(c.GroupGrip[w.Group], w.LastGrip);
        }
        for (var k = 0; k < c.WheelCount; k++)
        {
            ref var w = ref c.Wheels[k];
            if (!w.Driven || (w.GateMask & ~open) != 0 || w.Group >= Construct.MaxGroups || !w.Touching)
                continue;
            int n = wheelsIn[w.Group], tc = touchIn[w.Group];
            var kind = GroupKind(c, w.Group);
            var within = kind switch
            {
                DiffKind.Locked or DiffKind.Steering => 1f / tc,
                DiffKind.Limited => tc < n ? 0.6f / tc : 1f / n,
                _ => tc < n ? 0.1f / n : 1f / n,
            };
            w.Share = within / MathF.Max(1, groups);
        }
        // A belt slips above what it carries.
        var atBox = torque * gearRatio;
        for (var k = 0; k < c.WheelCount; k++)
            if (c.Wheels[k].Share > 0 && atBox > c.Wheels[k].CapEq)
                c.BeltSlipping = true;
        if (c.BeltSlipping && c.Note == DriveNote.None)
            c.Note = DriveNote.Slipping;
    }

    /// <summary>This tick's gates (clutches, a transfer case, U joint angles): the bit of each that lets the drive through.</summary>
    private static ushort Gates(Construct c)
    {
        ushort open = 0;
        for (var g = 0; g < c.GateCount; g++)
        {
            ref var gp = ref c.Parts[c.GatePart[g]];
            var on = c.GateKind[g] switch
            {
                0 => gp.InCount == 0 || gp.In >= 0.5f, // a clutch: engaged unless a wire says no
                1 => gp.InCount > 0 ? gp.In >= 0.5f : gp.Setting == 1, // a transfer case: 4WD
                _ => c.GateJoint[g] < 0 || c.GateJoint[g] >= c.JointCount || MathF.Abs(c.Joints[c.GateJoint[g]].Angle) <= c.GateAngle[g] + 0.002f,
            };
            if (on)
                open |= (ushort)(1 << g);
        }
        c.GateOpen = open;
        return open;
    }

    /// <summary>
    /// What the engine runs on this tick: fuel by the throttle and the rpm, or an electric motor's charge. A drive-line load
    /// (<paramref name="load"/>, N m at the crank) counts like throttle: the work comes from somewhere.
    /// </summary>
    internal static void Burn(Construct c, ConstructPartDef e, float rpm, float demand, ref float torque, float load, float dt)
    {
        var omega = rpm / RpmPerRadS;
        switch (e.FuelKind)
        {
            case EngineFuel.Fuel:
                var work = load > 0 ? MathF.Max(demand, MathF.Min(1, load / MathF.Max(1, e.EngineTorque))) : demand;
                if (work > 0)
                    c.UseFuel(e.BurnRate * (0.15f + 0.85f * work) * (0.4f + 0.6f * rpm / e.MaxRpm) * dt);
                else if (e.SpoolSeconds > 0)
                    c.UseFuel(e.BurnRate * 0.25f * dt); // (a turbine burns at idle too)
                break;
            case EngineFuel.Electric:
                if (!c.PowerOn || !ConstructPower.On(c, c.Engine))
                {
                    torque = 0;
                    c.Note = DriveNote.Flat;
                }
                else if (torque > 0 || load > 0)
                    c.UseCharge(MathF.Max(torque, load) * MathF.Max(omega, MathF.Min(40f, 0.4f * e.PeakRpm / RpmPerRadS)) / 0.9f / 1000f * dt); // kW out of the batteries (a slow capital motor's floor goes with its speed)
                break;
        }
    }

    /// <summary>
    /// How fast wheel <paramref name="k"/> turns off the ground (rad/s; board item cs03): a driven wheel whose gates are
    /// open at the engine's rpm through the gear and its drive line (backwards on a reverse throttle; nothing in a shift),
    /// any other running down from <paramref name="omega"/>.
    /// </summary>
    public static float AirOmega(Construct c, int k, bool driving, float throttle, float omega, float dt)
    {
        ref var w = ref c.Wheels[k];
        var reduction = MathF.Abs(c.GearRatio) * w.Ratio;
        if (driving && w.Driven && (w.GateMask & ~c.GateOpen) == 0 && reduction > 1e-4f && c.ShiftTimer <= 0)
        {
            var dir = throttle < 0 ? -1f : 1f;
            if (c.SteerDiff && w.SideDrive)
                dir = SideDir(c, in w, throttle, WheelSteer(c, in w, SteerNow(c))); // (the sides counter-rotate: on a stand, or a side off the ground)
            return c.Rpm / RpmPerRadS / reduction * dir;
        }
        omega *= MathF.Max(0, 1 - 4f * dt);
        return MathF.Abs(omega) < 0.05f ? 0 : omega;
    }

    /// <summary>The steering this tick: a wire into a steering differential wins over the seat's keys. -1 to 1, 1 is right.</summary>
    public static float SteerNow(Construct c) => c.SteerWired != 0 ? c.SteerSignal : c.Driven ? c.SteerInput : 0f;

    /// <summary>What steers wheel <paramref name="w"/>'s side: its own differential's wire, or <paramref name="steer"/> (<see cref="SteerNow"/>).</summary>
    public static float WheelSteer(Construct c, in CWheel w, float steer) => w.Group < Construct.MaxGroups && (c.SteerWired & (1 << w.Group)) != 0 ? c.GroupSteer[w.Group] : steer;

    /// <summary>Each steering differential's kind this tick (its setting), and whether steering alone asks for torque.</summary>
    public static void ReadSteerModes(Construct c)
    {
        c.SteerTorque = c.SkidSteer && c.GroupCount == 0;
        c.SteerKind = SteerMode.Reverse;
        var first = true;
        for (var g = 0; g < c.GroupCount; g++)
        {
            c.GroupMode[g] = 0;
            int part = c.GroupPart[g];
            if (part < c.PartCount && c.Parts[part].D is { Diff: DiffKind.Steering, Role: PartRole.Differential } d)
            {
                var mode = (SteerMode)(byte)ConstructConfig.Get(c.Parts[part], d, CfgKey.SteerKind, 0);
                c.GroupMode[g] = (byte)mode;
                if (first)
                    c.SteerKind = mode;
                first = false;
                c.SteerTorque |= mode != SteerMode.Clutch;
            }
            else
                c.SteerTorque |= c.SkidSteer;
        }
    }

    /// <summary>The steering kind wheel <paramref name="w"/> follows.</summary>
    public static SteerMode ModeOf(Construct c, in CWheel w) => w.Group < c.GroupCount ? (SteerMode)c.GroupMode[w.Group] : c.SteerKind;

    /// <summary>
    /// A side-driven wheel's throttle, -1 to 1, with steering <paramref name="s"/> (1 is right), by its differential's kind: in proportion to
    /// how far it is steered. Reverse: <c>throttle - s x side</c>. Drag and clutch: the outer side keeps the throttle and the inner loses it
    /// (with no throttle, drag still drives the outer side, so it turns about the stopped one; a clutch does nothing).
    /// </summary>
    public static float SideDir(Construct c, in CWheel w, float throttle, float s)
    {
        var mode = ModeOf(c, in w);
        if (mode == SteerMode.Reverse)
            return Math.Clamp(throttle - s * w.SideSign, -1, 1);
        var a = MathF.Abs(s);
        var power = mode == SteerMode.Drag && throttle == 0 ? a : throttle;
        return s * w.SideSign > 0 ? power * (1 - a) : power;
    }

    /// <summary>How hard a drag steered inner side is braked, 0 to 1.</summary>
    public static float InnerHold(Construct c, in CWheel w, float s) => ModeOf(c, in w) == SteerMode.Drag && s * w.SideSign > 0 ? MathF.Abs(s * s * s) : 0f; // (it acts every tick: half way is a light touch)

    /// <summary>What a steering kind does (the look line).</summary>
    public static string SteerModeLine(SteerMode m) => m switch
    {
        SteerMode.Drag => "Drag: inner side braked, turns about it",
        SteerMode.Clutch => "Clutch: inner side coasts, a wide turn",
        _ => "Reverse: inner side backwards, pivots",
    };

    /// <summary>The steering differentials' wires, from this tick's signals (the logic step; <paramref name="runOff"/>: the engine's own run wire says off).</summary>
    public static void ReadSteerWires(Construct c, Span<float> sum, Span<byte> count, bool runOff)
    {
        c.SteerWired = 0;
        c.SteerSignal = 0;
        for (var g = 0; g < c.GroupCount; g++)
        {
            int part = c.GroupPart[g];
            if (part >= c.PartCount || count[part] == 0 || c.Parts[part].D is not { Diff: DiffKind.Steering, Role: PartRole.Differential })
                continue;
            c.SteerWired |= (ushort)(1 << g);
            c.GroupSteer[g] = Math.Clamp(sum[part], -1, 1);
            if (MathF.Abs(c.GroupSteer[g]) > MathF.Abs(c.SteerSignal))
                c.SteerSignal = c.GroupSteer[g];
        }
        c.SteerRuns = c.SteerSignal != 0 && !runOff;
    }

    /// <summary>A drive group's kind now (a lockable differential follows its setting or its wire; a hub, a joint: locked).</summary>
    public static DiffKind GroupKind(Construct c, int g)
    {
        int part = c.GroupPart[g];
        if (part >= c.PartCount)
            return DiffKind.Open;
        ref var p = ref c.Parts[part];
        var d = p.D;
        if (d.Role != PartRole.Differential)
            return DiffKind.Locked;
        if (d.Diff == DiffKind.Lockable)
            return (p.InCount > 0 ? p.In >= 0.5f : p.Setting == 1) ? DiffKind.Locked : DiffKind.Open;
        return d.Diff;
    }

    private static DriveNote NoteFor(Construct c, ushort open)
    {
        for (var g = 0; g < c.GateCount; g++)
            if ((open & (1 << g)) == 0 && c.GateKind[g] != 1) // (2WD is no fault)
                return c.GateKind[g] == 0 ? DriveNote.ClutchOut : DriveNote.JointAngle;
        return DriveNote.None;
    }

    /// <summary>The wheel-side torque cap for wheel <paramref name="k"/>: what its drive line carries (a belt).</summary>
    public static float WheelTorque(Construct c, int k)
    {
        ref var w = ref c.Wheels[k];
        var t = MathF.Min(c.DriveTorque * c.GearRatio, w.CapEq); // (a belt slips: no more than it carries)
        return t * c.TransEff * w.Ratio * w.Eff * w.Share;
    }

    /// <summary>A blueprint built at the origin: its size (length along its seat's facing, width, height), mass and drive (<c>--check-construct-parts</c>, the self-test).</summary>
    public static string Describe(ConstructBuild.Blueprint bp)
    {
        var c = ConstructBuild.Build(new ConstructWorld(), bp, Vector3.Zero, Quaternion.Identity, out var why);
        if (c == null)
            return $"doesn't build: {why}";
        Size(c, out var length, out var width, out var height);
        var driven = 0;
        for (var k = 0; k < c.WheelCount; k++)
            if (c.Wheels[k].Driven)
                driven++;
        if (c.LegCount > 0)
        {
            // A walker (ConstructWalk.cs): its legs and what feeds them, not an engine and wheels.
            var fed = ConstructPhysics.PowerLegs(null, c, false);
            var problem = ConstructPhysics.WalkerProblem(c);
            return $"{length:0.00} x {width:0.00} x {height:0.00} m, {c.Mass:0} kg, " + (problem.Length > 0 ? $"doesn't walk: {problem}" : $"walks on {c.LegCount} legs ({fed} with power){(c.DriveSeat >= 0 ? "" : " (no seat: wired)")}");
        }
        return $"{length:0.00} x {width:0.00} x {height:0.00} m, {c.Mass:0} kg, " + (c.CanDrive ? $"drives {driven} of {c.WheelCount} wheel contacts{(c.DriveSeat >= 0 ? "" : c.CountRole(PartRole.Seat) > 0 ? " (no Driving Module: only its wires run it)" : " (no seat: wired)")}" : c.DriveSeat < 0 && c.Engine < 0 ? "no seat" : $"doesn't drive: {c.DriveProblem}");
    }

    /// <summary>A construct's size in its rest frame: length along its seat's facing, width across it, height.</summary>
    public static void Size(Construct c, out float length, out float width, out float height)
    {
        var ext = c.LocalMax - c.LocalMin;
        var f = c.SeatForward();
        var alongX = MathF.Abs(f.X) > 0.5f;
        length = alongX ? ext.X : ext.Z;
        width = alongX ? ext.Z : ext.X;
        height = ext.Y;
    }

    /// <summary>How fast <paramref name="c"/> goes at its engine's limiter with gear reduction <paramref name="gearRatio"/> (m/s; its slowest driven wheel).</summary>
    public static float TopSpeed(Construct c, float gearRatio)
    {
        if (c.Engine < 0 || c.Engine >= c.PartCount)
            return 0;
        var omega = c.EngineDef.MaxRpm / RpmPerRadS;
        var top = float.PositiveInfinity;
        for (var k = 0; k < c.WheelCount; k++)
            if (c.Wheels[k].Driven)
                top = MathF.Min(top, omega / (gearRatio * c.Wheels[k].Ratio) * c.Wheels[k].Radius);
        return float.IsFinite(top) ? top : 0;
    }

    /// <summary>What a note says on the HUD (empty for none).</summary>
    public static string NoteText(DriveNote n) => n switch
    {
        DriveNote.ClutchOut => "the clutch is out: nothing reaches the wheels",
        DriveNote.JointAngle => "the U joint is bent past its angle: the steered wheels lose the drive",
        DriveNote.NeedsStarter => "Won't start: needs a battery for its starter",
        DriveNote.Flat => "the electric motor's battery is flat (or doesn't reach it)",
        DriveNote.Slipping => "the drive line is over its rating: it slips",
        DriveNote.Shifting => "shifting",
        DriveNote.Spooling => "spooling up",
        _ => "",
    };

    /// <summary>A steering differential's state for the look line, and <paramref name="problem"/> when it can't steer.</summary>
    public static string SteerDiffLook(Construct c, int part, out string? problem)
    {
        int left = 0, right = 0;
        var pivots = false;
        for (var k = 0; k < c.WheelCount; k++)
        {
            ref var w = ref c.Wheels[k];
            pivots |= w.Steers;
            if (w.Driven && w.Group < c.GroupCount && c.GroupPart[w.Group] == part)
            {
                if (w.SideSign > 0)
                    right++;
                else
                    left++;
            }
        }
        problem = left + right == 0 ? "nothing to drive on its outputs" : left == 0 || right == 0 ? "wheels on one side only: it can't turn" : null;
        var kind = SteerModeLine((SteerMode)(byte)ConstructConfig.Get(c.Parts[part], c.DefOf(part), CfgKey.SteerKind, 0));
        return c.RoutesInto(part, RouteType.Data) > 0 ? $"{kind}, wired (1 is right)" : pivots ? $"{kind}, with the pivots" : kind;
    }

    /// <summary>A transfer part's numbers for the look line.</summary>
    public static string TransferLine(ConstructPartDef d, in CPart p) => d.Drive switch
    {
        DriveKind.Clutch => p.InCount > 0 && p.In < 0.5f ? "disengaged" : "engaged",
        DriveKind.TransferCase => (p.InCount > 0 ? p.In >= 0.5f : p.Setting == 1) ? "4WD" : "2WD",
        DriveKind.UJoint or DriveKind.CvJoint or DriveKind.Stub or DriveKind.Pto => "",
        _ => d.DriveRatio != 1 ? $"{d.DriveRatio:0.##}:1{(d.MaxTorque > 0 ? $", rated {d.MaxTorque:0} N m" : "")}" : d.MaxTorque > 0 ? $"rated {d.MaxTorque:0} N m" : "",
    };

}
