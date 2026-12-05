using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The logic step (milestone 2; docs/sandbox/CONSTRUCTS.md, "Logic"), server only, every tick before the physics. Each
/// part puts out a signal (<see cref="CPart.Out"/>: on/off as 1/0, or a number). <b>Every wire carries the value its
/// source had last tick</b>: each tick works out every part's next output from last tick's outputs, then all of them
/// change at once. So the order parts are worked in never matters, a chain of N parts takes N ticks, and a loop (a NOT
/// wired into itself) is simply a clock: on one tick, off the next. Outputs drive the actuators the same tick: a joint's
/// motor, the engine's throttle, a brake, a passive hinge's lock. Fixed spans only: nothing allocates.
/// </summary>
public static class ConstructLogic
{
    public const float ButtonSeconds = 0.5f; // a button stays on this long
    public const float MaxSignal = 1000f;

    /// <summary>A lever's four positions (each Interact moves it one on): middle, forward, middle, back.</summary>
    public static float LeverValue(byte state) => (state & 3) switch { 1 => 1f, 3 => -1f, _ => 0f };

    /// <summary>
    /// Does a wire come into part <paramref name="part"/>'s first input? The server's logic tick counts it (<see cref="CPart.InCount"/>);
    /// a joined client never runs that tick, so it reads its copy's wires (made from the routes by the rebuild) and the cross wires it was sent.
    /// </summary>
    public static bool WiredIn(ConstructWorld? world, Construct c, int part)
    {
        if ((uint)part >= (uint)c.PartCount)
            return false;
        if (c.Parts[part].InCount > 0)
            return true;
        for (var k = 0; k < c.WireCount; k++)
            if (c.Wires[k].To == part && c.Wires[k].ToPort == 0 && c.Wires[k].From < c.PartCount)
                return true;
        if (world != null)
            for (var k = 0; k < world.XWireCount; k++)
                if (world.XWires[k].BodyTo == c.Id && world.XWires[k].To == part)
                    return true;
        return false;
    }

    public static void Step(ConstructWorld world, Construct c, float dt)
    {
        if (c.Dirty)
            c.Rebuild();
        c.StabOwns = false; // (a working stabilizer's step says otherwise)
        if (!c.HasLogic && c.XWireIn == 0)
        {
            SetGear(c, false, 0);
            // No logic: only a hinge's lock and the engine's wiring need clearing (nothing is wired).
            for (var i = 0; i < c.PartCount; i++)
            {
                c.Parts[i].Keys = 0;
                c.Parts[i].Stood = false;
                c.Parts[i].In = 0;
                c.Parts[i].InCount = 0;
                c.Parts[i].InCount1 = 0; // (what's left of a wire's second port: a hinge's Push)
            }
            for (var j = 0; j < c.JointCount; j++)
            {
                c.Joints[j].Wired = false;
                c.Joints[j].Locked = false;
                c.Joints[j].Hold = false;
            }
            c.EngineWired = false;
            c.SteerWired = 0;
            c.SteerSignal = 0;
            c.SteerRuns = false;
            c.BrakeSignal = 0;
            c.ActiveSignal = false;
            return;
        }
        using var scratch = Scratch.Begin();
        Span<float> sum = scratch.Take<float>(c.PartCount);
        Span<byte> count = scratch.Take<byte>(c.PartCount);
        Span<byte> high = scratch.Take<byte>(c.PartCount);
        Span<ushort> firstFrom = scratch.Take<ushort>(c.PartCount);
        Span<float> sum1 = scratch.Take<float>(c.PartCount), sum2 = scratch.Take<float>(c.PartCount); // (named data ports 1 and 2: the spawners' spawn now and rate)
        Span<byte> count1 = scratch.Take<byte>(c.PartCount), count2 = scratch.Take<byte>(c.PartCount);
        sum.Clear();
        count.Clear();
        high.Clear();
        sum1.Clear();
        sum2.Clear();
        count1.Clear();
        count2.Clear();
        var wide = c.PortBase.Length > 0;
        if (wide)
            Array.Clear(c.PortIn);
        for (var k = 0; k < c.WireCount; k++)
        {
            ref var w = ref c.Wires[k];
            if (w.From >= c.PartCount || w.To >= c.PartCount)
                continue;
            var v = c.Parts[w.From].Broken ? 0f : w.FromPort == 0 ? c.Parts[w.From].Out : w.FromPort == 1 ? c.Parts[w.From].Out1 : ConstructModules.Output(c, w.From, w.FromPort);
            if (wide && w.ToPort >= 1 && c.PortBase[w.To] >= 0)
            {
                c.PortIn[c.PortBase[w.To] + Math.Min((int)w.ToPort, LogicBlocks.PortWidth - 1)] += v;
                continue;
            }
            if (w.ToPort == 1)
            {
                sum1[w.To] += v;
                count1[w.To]++;
                continue;
            }
            if (w.ToPort >= 2)
            {
                sum2[w.To] += v;
                count2[w.To]++;
                continue;
            }
            if (count[w.To] == 0)
                firstFrom[w.To] = w.From;
            sum[w.To] += v;
            count[w.To]++;
            if (v >= 0.5f)
                high[w.To]++;
        }
        // Wires from other constructs (milestone 3): their sources' values as they were last tick (ConstructLinks.cs).
        if (c.XWireIn > 0)
            for (var k = 0; k < world.XWireCount; k++)
            {
                ref var x = ref world.XWires[k];
                if (x.BodyTo != c.Id || x.To >= c.PartCount)
                    continue;
                if (count[x.To] == 0)
                    firstFrom[x.To] = ushort.MaxValue; // (not a seat of this construct)
                sum[x.To] += x.Value;
                count[x.To]++;
                if (x.Value >= 0.5f)
                    high[x.To]++;
            }
        // World links (board item wl01): data links from another construct's output, and plugged data leads (last tick's values).
        if (c.XWireIn > 0)
            for (var k = 0; k < world.WorldLinkCount; k++)
            {
                ref var l = ref world.WorldLinks[k];
                if (l.Type != RouteType.Data || l.BodyTo != c.Id || l.To >= c.PartCount || world.Get(l.BodyFrom) is not { } cf || l.From >= cf.PartCount)
                    continue;
                var fromPort = Math.Max(0, ConstructRoutes.DataPort(l.FromPort));
                var v = cf.Parts[l.From].Broken ? 0f : fromPort == 0 ? cf.Parts[l.From].Out : fromPort == 1 ? cf.Parts[l.From].Out1 : ConstructModules.Output(cf, l.From, fromPort);
                if (count[l.To] == 0)
                    firstFrom[l.To] = ushort.MaxValue;
                sum[l.To] += v;
                count[l.To]++;
                if (v >= 0.5f)
                    high[l.To]++;
            }
        var ticks = 1f / MathF.Max(dt, 1e-4f);
        var changed = false;
        for (var i = 0; i < c.PartCount; i++)
        {
            ref var p = ref c.Parts[i];
            var d = p.D;
            float next;
            if (p.Broken || !ConstructPower.On(c, i))
            {
                next = 0; // (wrecked, or an electrical part with no power: milestone 3)
                if (d.Logic == CLogic.Utilities)
                    LogicInputs.UtilitiesOff(c, i, ref p); // (its other seven outputs too)
            }
            else if (d.Role == PartRole.Seat)
            {
                if (c.TurretModCount > 1)
                    ConstructModules.SeatCycle(c, i, ref p);
                next = (p.Keys & CPart.Occupied) != 0 ? 1 : 0;
            }
            else if (d.Role == PartRole.Hose)
                next = d.HoseCarry != HoseCarry.Data ? 0 // (a data lead: the reel takes the signal wired into it, the socket puts out what the plugged lead carries)
                    : d.HoseEnd == HoseEnd.Outlet ? count[i] > 0 ? Math.Clamp(sum[i], -MaxSignal, MaxSignal) : 0
                    : world.HoseSignal(c, i);
            else if (d.IsRouter || d.Lifter != null || d.PlantShaft > 0)
                next = p.Out; // (a Conveyor Router's Alarm: ConstructLogistics.Refresh sets it; a lifter's Busy: ConstructLifters.Ports, lifters phase 4; a Generator Head's load: ConstructGenset.Step)
            else if (d.IsExtruder)
            {
                next = p.Out; // (the length so far: ConstructExtruder.cs sets it)
                var cut = count1[i] > 0 && sum1[i] >= 0.5f;
                if (cut && p.Count == 0)
                    p.State |= ConstructExtruder.CutPending; // (a rising edge: the machine's next step cuts)
                p.Count = (ushort)(cut ? 1 : 0);
            }
            else if (d.IsCargoWinch)
            {
                next = 0;
                var grab = count1[i] > 0 && sum1[i] >= 0.5f;
                if (grab && p.Count == 0)
                    world.WinchGrab(c, i); // (a rising edge)
                p.Count = (ushort)(grab ? 1 : 0);
                p.State = (byte)(count2[i] > 0 && sum2[i] >= 0.5f ? p.State | ConstructWorld.WinchPaysOut : p.State & ~ConstructWorld.WinchPaysOut);
            }
            else if (d.TrainFn == TrainFunction.Selector)
                next = ConstructWorks.SelectorSource(c, i); // (a Fuel Selector's Source out: 1, 2 or 0)
            else if (d.TrainFn is TrainFunction.Sensor or TrainFunction.Throttle)
            {
                next = ConstructWorks.SensorPort(c, i, 0); // (level; a Sensor Ring's buffer on its second output, health and heat read as wired: ConstructModules.Output)
                if (d.TrainFn == TrainFunction.Sensor)
                    p.Out1 = ConstructWorks.SensorPort(c, i, 1);
            }
            else if (d.ReactorKind == ReactorPiece.Sensor)
            {
                next = ConstructReactor.SensorPort(c, i, 0); // (level; heat on its second output, health and state read as wired: ConstructModules.Output)
                p.Out1 = ConstructReactor.SensorPort(c, i, 1);
            }
            else if (d.Rig is { Kind: RigKind.Grab })
                next = ConstructRigs.GrabOut(world, c, i, ref p, high[i] > 0); // (shut 1, open -1: changes over each time it is set down; a high wire holds it open)
            else if (d.Rig is { Kind: RigKind.Shoe })
                next = ConstructRigs.ShoeOut(c); // (its step's share and way, for its look on every peer: ConstructRigs.Step runs the clock)
            else if (d.Role != PartRole.Logic)
                next = 0;
            else
            {
                var setting = d.Settings.Length > 0 ? d.Settings[Math.Min(p.Setting, (byte)(d.Settings.Length - 1))] : 0f;
                var on = high[i] > 0;
                switch (d.Logic)
                {
                    case CLogic.Button when CockpitFns.Of(p, d) is var bfn and not SeatFn.None:
                        next = CockpitFns.Shown(c, ref p, bfn); // (a cockpit button with a Function: it shows the craft's state, CockpitFns.cs)
                        break;
                    case CLogic.Switch when CockpitFns.Of(p, d) is var sfn and not SeatFn.None:
                        next = CockpitFns.Shown(c, ref p, sfn);
                        break;
                    case CLogic.Button:
                        // Latched (a setting): each press flips it on or off; else on for its hold time after a press.
                        if (ConstructConfig.Get(p, d, CfgKey.Latched, 0) >= 0.5f)
                        {
                            next = (p.State & 1) != 0 ? 1 : 0;
                            break;
                        }
                        next = p.Count > 0 ? 1 : 0;
                        if (p.Count > 0)
                            p.Count = (ushort)Math.Max(0, p.Count - ConstructFar.StepTicks(c)); // (a far body's step is several ticks)
                        break;
                    case CLogic.Switch:
                    case CLogic.KeySwitch:
                        // (a Switch set not latched is a button: on for its hold time)
                        next = (p.State & 1) != 0 || p.Count > 0 ? 1 : 0;
                        if (p.Count > 0)
                            p.Count = (ushort)Math.Max(0, p.Count - ConstructFar.StepTicks(c));
                        break;
                    case CLogic.Cargo:
                    {
                        // A cargo volume (ConstructCargo.cs): Interact flips it; a change of its input sets it (the last change wins).
                        if (count[i] > 0)
                        {
                            if (on != ((p.State & 2) != 0))
                                p.State = (byte)((p.State & ~3) | (on ? 3 : 0));
                        }
                        else
                            p.State = (byte)(p.State & ~2);
                        next = (p.State & 1) != 0 ? 1 : 0;
                        if ((next >= 0.5f) != (p.Out >= 0.5f))
                            world.CargoScanNow = true; // (frozen or let go: the cargo step looks at once)
                        break;
                    }
                    case CLogic.Lever:
                        next = LeverValue(p.State);
                        break;
                    case CLogic.AnalogLever:
                        next = AnalogLever.Step(world, c, i, dt);
                        break;
                    case CLogic.StationConsole:
                        next = ConstructStationConsole.Done(c, p.Watch); // (on while the station its watch link names has a build done)
                        break;
                    case CLogic.PlannerConsole:
                        next = PlannerConsoleRows.GapCount(c, i); // (how many gaps the works check found on its network)
                        break;
                    case CLogic.Utilities:
                        next = LogicInputs.Utilities(c, i, ref p, d);
                        break;
                    case CLogic.Cipher:
                        next = p.Mem; // (a data centre terminal's carrier: the server sets it, GameStoryFragments.cs)
                        break;
                    case >= CLogic.Xor and <= CLogic.BusOut and not CLogic.KeySwitch:
                        next = LogicBlocks.Step(world, c, i, ref p, d, sum[i], sum1[i], sum2[i], count[i], count1[i], high[i], count[i] > 0 ? firstFrom[i] : ushort.MaxValue, dt);
                        if (d.Logic is not (CLogic.Display or CLogic.Numpad or CLogic.CodeLock) && d.HasReading)
                            p.Reading = next; // (the look line's number)
                        break;
                    case CLogic.Launch:
                    {
                        // A catapult (ConstructLauncher.cs): State bit 0 asks it to fire (Interact, or a rising input), bit 1 the input last tick.
                        if (on && (p.State & 2) == 0)
                            p.State |= 1;
                        p.State = (byte)((p.State & 1) | (on ? 2 : 0));
                        next = p.Count != 0 ? 1 : p.Mem != 0 ? 0.25f : 0; // (a quarter: a craft hooked, ConstructCarrier.cs)
                        break;
                    }
                    case CLogic.Mooring:
                        next = count[i] == 0 ? (p.State & 1) == 0 ? 1 : 0 : on ? 1 : 0; // (unwired: Interact casts off, again ties on)
                        break;
                    case CLogic.Arrest:
                        next = count[i] == 0 || on ? 1 : 0; // (unwired: always on)
                        break;
                    case CLogic.GravityWell:
                        next = count[i] > 0 ? Math.Clamp(sum[i], -1, 1) : (p.State & 1) != 0 ? 1 : 0; // (ConstructGravity.cs: negative pushes)
                        break;
                    case CLogic.GravityGen:
                        next = count[i] > 0 ? on ? 1 : 0 : (p.State & 1) != 0 ? 1 : 0; // (ConstructGravity.cs)
                        break;
                    case CLogic.JumpDrive:
                    {
                        // A jump drive (Game/GameSpaceJump.cs): a rising input asks it to charge, or stops a charge (State bit 0;
                        // bit 1 the input last tick); the host counts the charge in Count (ticks) and jumps when it is full.
                        // Unwired, the driver's jump key does it.
                        var press = count[i] > 0 ? on : c.DriveSeat >= 0 && c.DriveSeat < c.PartCount && (c.Parts[c.DriveSeat].Keys & (ushort)Buttons.Jump) != 0;
                        if (press && (p.State & 2) == 0)
                        {
                            p.State ^= 1;
                            if ((p.State & 1) == 0)
                                p.Count = 0;
                        }
                        p.State = (byte)((p.State & 1) | (press ? 2 : 0));
                        next = d.JumpCharge > 0 ? Math.Clamp(p.Count / (d.JumpCharge * World.TickRate), 0, 1) : 0;
                        break;
                    }
                    case CLogic.Conveyor:
                        next = count[i] > 0 ? Math.Clamp(sum[i], -1, 1) : (p.State & 1) != 0 ? 1 : 0; // (ConstructDeck.cs)
                        break;
                    case CLogic.Director:
                    {
                        // A fire director (ConstructWeapons.cs): the seat wired into it, else the driver's; Count remembers it for the guns (plus one).
                        var seat = count[i] > 0 && firstFrom[i] < c.PartCount && c.Parts[firstFrom[i]].D.Role == PartRole.Seat ? firstFrom[i] : count[i] > 1 ? WiredSeat(c, i) : c.DriveSeat;
                        var manned = seat >= 0 && seat < c.PartCount && (c.Parts[seat].Keys & CPart.Occupied) != 0;
                        p.Count = (ushort)(manned ? seat + 1 : 0);
                        next = manned && (c.Parts[seat].Keys & ConstructParts.KeyFire) != 0 ? 1 : 0;
                        break;
                    }
                    case CLogic.Decoupler:
                        next = ConstructBoost.StepDecoupler(world, c, i, ref p, on);
                        break;
                    case CLogic.BombRack:
                        next = ConstructOrdnance.StepRack(world, c, i, ref p, on);
                        break;
                    case CLogic.BlastCharge:
                        ConstructBlastCharges.Step(world, c, i, ref p, on); // (a rising input fires it: after the logic, ConstructBlastCharges.Fire)
                        next = 0;
                        break;
                    case CLogic.AntiGrav:
                        next = count[i] == 0 || on ? 1 : 0;
                        if (next > 0)
                            c.AntiNext += d.AntiShare * p.Mem;
                        break;
                    case CLogic.FlightStabilizer:
                        next = ConstructFlight.Step(world, c, i, ref p, d, count[i] > 0 ? firstFrom[i] : -1, dt);
                        break;
                    case CLogic.DriveModule:
                        next = ConstructModules.StepDrive(c, ref p, count[i] > 0 ? firstFrom[i] : -1, dt);
                        break;
                    case CLogic.TurretModule:
                        next = ConstructModules.StepTurret(c, i, ref p, count[i] > 0 && firstFrom[i] < c.PartCount ? firstFrom[i] : -1);
                        break;
                    case CLogic.Plate:
                        next = p.Stood ? 1 : 0;
                        break;
                    case CLogic.Reader:
                    {
                        // The seat wired into it, else the driver's seat.
                        var seat = count[i] > 0 && firstFrom[i] < c.PartCount && c.Parts[firstFrom[i]].D.Role == PartRole.Seat ? firstFrom[i] : c.DriveSeat;
                        next = seat >= 0 && seat < c.PartCount && (c.Parts[seat].Keys & (ushort)setting) != 0 ? 1 : 0;
                        break;
                    }
                    case CLogic.Speed:
                    {
                        // In its units (m/s, km/h, mph); with a threshold above 0, on/off: 1 at or over it.
                        var units = ConstructConfig.Get(p, d, CfgKey.Units, 0);
                        var v = c.Vel.Length() * (units >= 1.5f ? 2.23694f : units >= 0.5f ? 3.6f : 1f);
                        var threshold = ConstructConfig.Get(p, d, CfgKey.Threshold, 0);
                        next = threshold > 0 ? v >= threshold ? 1 : 0 : v;
                        break;
                    }
                    case CLogic.Proximity:
                    {
                        c.WorldFrame(p.Seg, out var q, out var t);
                        c.PartBounds(i, out var mn, out var mx);
                        var at = t + Vector3.Transform((mn + mx) * 0.5f, q);
                        setting = ConstructConfig.Get(p, d, CfgKey.Radius, setting);
                        next = 0;
                        if (ConstructConfig.Get(p, d, CfgKey.Mode, 0) >= 0.5f)
                        {
                            // Watching for zombies (a zombie sentry): never people, and only with power (a building's genset or battery; creative needs none).
                            next = world.Targets != null && ConstructRecycler.Powered(world, c, i) && world.Targets.ZombieWithin(at, setting) ? 1 : 0;
                            break;
                        }
                        for (var k = 0; k < world.PlayerSpotCount; k++)
                            if (Vector3.DistanceSquared(world.PlayerSpots[k], at) <= setting * setting)
                            {
                                next = 1;
                                break;
                            }
                        break;
                    }
                    case CLogic.And:
                        next = count[i] > 0 && high[i] == count[i] ? 1 : 0;
                        break;
                    case CLogic.Or:
                        next = on ? 1 : 0;
                        break;
                    case CLogic.Not:
                        next = on ? 0 : 1;
                        break;
                    case CLogic.Timer:
                    {
                        // On for its duty share of the period, off for the rest, while enabled (no input, or an input on);
                        // "start on" begins each run with the on part.
                        var startOn = ConstructConfig.Get(p, d, CfgKey.StartOn, 0) >= 0.5f;
                        if (count[i] > 0 && !on)
                        {
                            p.Count = 0;
                            p.State = (byte)(startOn ? 1 : 0);
                            next = 0;
                            break;
                        }
                        var period = ConstructConfig.Get(p, d, CfgKey.Period, setting);
                        var duty = Math.Clamp(ConstructConfig.Get(p, d, CfgKey.Duty, 50) / 100f, 0.01f, 0.99f);
                        var phase = Math.Max(1, (int)MathF.Round(period * ((p.State & 1) != 0 ? duty : 1 - duty) * ticks));
                        if (++p.Count >= phase)
                        {
                            p.Count = 0;
                            p.State ^= 1;
                        }
                        next = (p.State & 1) != 0 ? 1 : 0;
                        break;
                    }
                    case CLogic.Delay:
                    {
                        // The output copies the input once the input has held its new value for the delay (its mode: both
                        // ways, only switching on, or only switching off; the other way follows at once).
                        var want = on ? 1f : 0f;
                        var mode = (int)ConstructConfig.Get(p, d, CfgKey.Mode, 0);
                        if (want != p.Out && (mode == 1 && want == 0 || mode == 2 && want == 1))
                        {
                            p.Count = 0;
                            next = want;
                            break;
                        }
                        if (want != p.Out)
                        {
                            if (++p.Count >= Math.Max(1, (int)MathF.Round(ConstructConfig.Get(p, d, CfgKey.Seconds, setting) * ticks)))
                            {
                                p.Count = 0;
                                next = want;
                                break;
                            }
                        }
                        else
                            p.Count = 0;
                        next = p.Out;
                        break;
                    }
                    case CLogic.Toggle:
                    {
                        // State bit 0: the output; bit 1: the input last tick (a rising edge flips the output).
                        var was = (p.State & 2) != 0;
                        if (on && !was)
                            p.State ^= 1;
                        p.State = (byte)((p.State & 1) | (on ? 2 : 0));
                        next = (p.State & 1) != 0 ? 1 : 0;
                        break;
                    }
                    case CLogic.Compare:
                    {
                        // Its operator against the threshold; hysteresis keeps it as it is until the sum is that far past.
                        var th = ConstructConfig.Get(p, d, CfgKey.Threshold, setting);
                        var hy = ConstructConfig.Get(p, d, CfgKey.Hysteresis, 0);
                        var was = p.Out >= 0.5f;
                        var x = sum[i];
                        next = (int)ConstructConfig.Get(p, d, CfgKey.Operator, 0) switch
                        {
                            1 => x >= (was ? th - hy : th) ? 1 : 0,
                            2 => MathF.Abs(x - th) <= MathF.Max(was ? hy * 2 : hy, 0.001f) ? 1 : 0,
                            3 => x <= (was ? th + hy : th) ? 1 : 0,
                            4 => x < (was ? th + hy : th) ? 1 : 0,
                            _ => x > (was ? th - hy : th) ? 1 : 0,
                        };
                        break;
                    }
                    case CLogic.Scale:
                    {
                        var lo = ConstructConfig.Get(p, d, CfgKey.Low, -MaxSignal);
                        var hi = ConstructConfig.Get(p, d, CfgKey.High, MaxSignal);
                        next = Math.Clamp(sum[i] * ConstructConfig.Get(p, d, CfgKey.Factor, setting) + ConstructConfig.Get(p, d, CfgKey.Offset, 0), MathF.Min(lo, hi), MathF.Max(lo, hi));
                        break;
                    }
                    case CLogic.FuelGauge:
                    {
                        var cap = c.FuelCapacity() + c.FluidFuelCap;
                        next = cap > 0 ? MathF.Round(Math.Clamp(c.FuelLeft / cap, 0, 1) * 100) / 100 : 0; // (in hundredths: a slow drain doesn't change it every tick)
                        break;
                    }
                    case CLogic.ChargeGauge:
                        next = MathF.Round(ConstructPower.Share(c) * 100) / 100;
                        break;
                    case CLogic.Selector:
                    {
                        // State: the position (0 .. positions - 1; Interact or a rising input steps it on); Count: the input last tick.
                        var positions = Math.Max(2, (int)setting);
                        if (on && p.Count == 0)
                            p.State = (byte)((p.State + 1) % positions);
                        p.Count = (ushort)(on ? 1 : 0);
                        if (p.State >= positions)
                            p.State = 0;
                        next = p.State + 1;
                        break;
                    }
                    case CLogic.BotSpawner:
                    case CLogic.ZombieSpawner:
                        next = p.SpawnAlive; // (how many it has alive: the game counts them, GameSandboxSpawns.cs)
                        break;
                    default: // lamp, horn, brake: on while the input is
                        next = on || d.Mains && count[i] == 0 ? 1 : 0; // (a mains lamp with no wire in: on while the circuit reaches it, gated above; ConstructLamps.Lit)
                        break;
                }
            }
            if (!float.IsFinite(next))
                next = 0;
            p.OutNext = Math.Clamp(next, -MaxSignal, MaxSignal);
        }
        if (c.AntiCount > 0)
            ConstructBoost.TakeAnti(c);
        // Everything changes at once (one tick a wire), and the actuators take their inputs.
        var hash = 2166136261u;
        c.BrakeSignal = 0;
        c.EngineWired = false;
        c.EngineSignal = 0;
        c.ActiveSignal = false;
        for (var i = 0; i < c.PartCount; i++)
        {
            ref var p = ref c.Parts[i];
            if (p.Out != p.OutNext && !p.D.Logic.IsReadout() && p.D.TrainFn is not (TrainFunction.Sensor or TrainFunction.Throttle or TrainFunction.Selector) && p.D.ReactorKind != ReactorPiece.Sensor)
                changed = true; // (a gauge's dial moving doesn't wake the body: a battery bank charging kept a 1 km ship's physics awake for minutes; what reads it wakes it by its own change)
            p.Out = p.OutNext;
            p.Keys = 0;
            p.Stood = false;
            p.In = sum[i]; // (a gun's trigger reads it next tick: ConstructWeapons.cs)
            p.InCount = count[i];
            p.In1 = sum1[i];
            p.InCount1 = count1[i];
            p.In2 = sum2[i];
            p.InCount2 = count2[i];
            var d = p.D;
            if (d.IsSignal)
                hash = (hash ^ (uint)Quantise(p.Out)) * 16777619u;
            if (d.MotorTorque > 0 && count[i] > 0 && sum[i] != 0 || d.Role == PartRole.Thruster && (count[i] > 0 && sum[i] > 0 || count1[i] > 0 && d.ThrustHolds) || d.Rotor != null && count[i] > 0 && sum[i] != 0 || d.TrainFn == TrainFunction.Throttle && count[i] > 0 && sum[i] > 0)
                c.ActiveSignal = true; // (a hub motor or a thruster asked to work: ConstructThrust.cs)
            if (d.Logic == CLogic.Brake && p.Out >= 0.5f)
                c.BrakeSignal = MathF.Max(c.BrakeSignal, Math.Clamp(ConstructConfig.Get(p, d, CfgKey.Strength, 100) / 100f, 0, 1)); // (its strength setting: how hard)
            if (i == c.Engine && count1[i] > 0)
            {
                // Its throttle port wired (board item cs03): the run port, when wired, starts and stops it; the throttle
                // port sets the throttle (a lever, a number from the logic). No driver needed, and no seat.
                c.EngineWired = count[i] == 0 || sum[i] >= 0.5f;
                c.EngineSignal = c.EngineWired ? Math.Clamp(sum1[i], -1, 1) : 0;
            }
            else if (i == c.Engine && count[i] > 0)
            {
                c.EngineWired = true;
                c.EngineSignal = Math.Clamp(sum[i], -1, 1);
            }
        }
        ConstructDrive.ReadSteerWires(c, sum, count, c.Engine >= 0 && c.Engine < c.PartCount && count1[c.Engine] > 0 && count[c.Engine] > 0 && sum[c.Engine] < 0.5f);
        for (var j = 0; j < c.JointCount; j++)
        {
            ref var jt = ref c.Joints[j];
            var part = jt.DrivePart;
            var wired = part < c.PartCount && count[part] > 0;
            var input = wired ? sum[part] : 0;
            if (wired != jt.Wired || input != jt.Input)
                changed = true;
            jt.Wired = wired;
            jt.Input = input;
            jt.Locked = !jt.Motorised && wired && high[part] > 0;
            var hold = jt.Rail && part < c.PartCount && count1[part] > 0 && sum1[part] >= 0.5f; // (an Electric rail's Hold port)
            changed |= hold != jt.Hold;
            jt.Hold = hold;
        }
        var tr = c.Transmission;
        SetGear(c, tr >= 0 && tr < c.PartCount && count[tr] > 0, tr >= 0 && tr < c.PartCount ? sum[tr] : 0);
        c.SigHash = hash;
        if (changed || c.EngineWired && c.EngineSignal != 0 || c.ActiveSignal || c.SteerSignal != 0)
            c.Wake();
    }

    /// <summary>
    /// The transmission's gear (milestone 3): a signal wired into it picks the gear (1 the first; rounded, held inside the
    /// gears it has); unwired, or a signal below 0.5, it stays in the gear of its setting (the linking tool's R).
    /// </summary>
    /// <summary>A Fire Director's seat when more than one wire comes in and the first isn't a seat (a radar wired in beside it): the first seat wired into it, else the driver's.</summary>
    private static int WiredSeat(Construct c, int director)
    {
        for (var w = 0; w < c.WireCount; w++)
            if (c.Wires[w].To == director && c.Wires[w].From < c.PartCount && c.Parts[c.Wires[w].From].D.Role == PartRole.Seat)
                return c.Wires[w].From;
        return c.DriveSeat;
    }

    private static void SetGear(Construct c, bool wired, float signal)
    {
        var tr = c.Transmission;
        if (tr < 0 || tr >= c.PartCount || c.Parts[tr].D is not { HasGears: true } d)
        {
            c.Gear = 0;
            c.GearRatio = 1f;
            return;
        }
        if (d.Trans is TransKind.Automatic or TransKind.Cvt)
            return; // (they pick their own gear: ConstructDrive.Tick)
        var gear = Math.Min(c.Parts[tr].Setting, (byte)(d.Settings.Length - 1));
        if (wired && signal >= 0.5f)
            gear = (byte)SafeMath.Clamp((int)MathF.Round(signal) - 1, 0, d.Settings.Length - 1);
        if (gear != c.Gear)
            c.Wake();
        c.Gear = gear;
        c.GearRatio = d.Settings[gear];
    }

    /// <summary>A signal on the wire to clients: tenths, -12.7 to 12.7.</summary>
    public static sbyte Quantise(float v) => (sbyte)Math.Clamp(MathF.Round(v * 10), -127, 127);
}
