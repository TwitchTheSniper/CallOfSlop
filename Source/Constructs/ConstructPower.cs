namespace CallOfSlop;

/// <summary>
/// The electrical system (milestone 3; docs/sandbox/CONSTRUCTS.md, "Power"). A construct with a battery part is
/// <b>electrical</b>: its electrical parts (logic parts, moving joints' motors, lamps, horns, anything with a
/// <c>"power"</c> draw) work only while a working battery's links reach them (<see cref="CPart.Powered"/>: the frame is
/// the circuit, so a shot-off beam can cut it) and the batteries have charge; its engine needs the starter (a lump of
/// charge) before it runs; working alternators touching the running engine charge the batteries. A construct with no
/// battery runs as milestone 2 did (nothing needs power) unless the map requires power. Server, every tick before the
/// logic; nothing allocates.
/// </summary>
public static class ConstructPower
{
    public const float StarterKJ = 2.5f; // what the starter takes from the batteries to turn the engine over
    public const float BackOnKJ = 0.2f; // a flat battery comes back on once it holds this much (no flicker at empty)
    public const float MotorEfficiency = 0.8f; // a motor draws its work / this

    /// <summary>Does part <paramref name="i"/> work as far as power goes (always, on a construct that isn't electrical, or for a part that needs none)?</summary>
    public static bool On(Construct c, int i) =>
        i >= 0 && i < c.PartCount && (c.Parts[i].NetCut || c.ShortCount > 0 && ConstructShorts.Shorted(c, i)) ? false // (a design's part whose service cable is cut: ShipNetworkState.cs; a part a Spider's stinger shorted: ConstructShorts)
        : i >= 0 && i < c.PartCount && c.PtoDriven[i] ? ConstructPhysics.PtoLive(c) // (a joint on a power take-off runs from the engine; not one a generator set alone runs)
        : !c.Electrical || i < 0 || i >= c.PartCount || !c.Parts[i].D.Electric || c.PowerOn && c.Parts[i].Powered;

    /// <summary>With the caches: which parts a working battery's links reach, what the batteries hold, the alternators on the engine.</summary>
    public static void Rebuild(Construct c)
    {
        c.HasBattery = false;
        c.MainsWired = false;
        c.ChargeCapacity = 0;
        c.AlternatorRate = 0;
        var capWas = c.CapCapacity;
        c.CapCapacity = c.CapRate = 0;
        var caps = false;
        using var scratch = Scratch.Begin();
        Span<ushort> queue = scratch.Take<ushort>(c.PartCount);
        int head = 0, tail = 0;
        for (var i = 0; i < c.PartCount; i++)
        {
            ref var p = ref c.Parts[i];
            p.Powered = false;
            caps |= p.D.CapacitorKJ > 0;
            var turner = p.D.ReactorKind is ReactorPiece.Alternator or ReactorPiece.Converter; // (a reactor stack's power side: a plant on the circuit, as a generator is, so a ship whose only source is a reactor is electrical: DesignParts.Reactor.cs)
            if (p.D.Role is not (PartRole.Battery or PartRole.Generator) && !turner)
                continue;
            c.HasBattery = true;
            if (p.D.Role == PartRole.Battery && c.RoutesInto(i, RouteType.Data) > 0)
                c.MainsWired = true;
            if (p.Broken)
                continue;
            c.ChargeCapacity += turner ? p.D.ReactorRating * 2_000f : p.D.Role == PartRole.Generator ? p.D.PlantBuffer : p.D.BatteryCapacity; // (a turner holds 2 s of its MW, as a plant's buffer) // (a plant holds a little: it feeds the circuit with no battery fitted)
            p.Powered = true;
            queue[tail++] = (ushort)i;
        }
        // Only the parts at the end of a seam, a bead or a cable look through those lists below (a big hull's plates don't).
        Span<bool> ends = scratch.Take<bool>(c.PartCount);
        ends.Clear();
        void Mark(Span<bool> list, int a, int b)
        {
            if (a < list.Length)
                list[a] = true;
            if (b < list.Length)
                list[b] = true;
        }
        for (var k = 0; k < c.SeamCount; k++)
            Mark(ends, c.SeamLinks[k].A, c.SeamLinks[k].B);
        for (var k = 0; k < c.JointCount; k++)
            if (c.Joints[k] is { Freeform: true, Cut: false } fj)
                Mark(ends, fj.Hinge, fj.Child);
        for (var k = 0; k < c.PowerEdgeCount; k++)
            Mark(ends, c.PowerEdges[k].A, c.PowerEdges[k].B);
        // Through the links of working parts (a wrecked part breaks the circuit).
        while (head < tail)
        {
            int at = queue[head++];
            for (var e = c.FirstLink(at); e >= 0; e = c.NextLink(e))
            {
                var other = c.OtherEnd(e);
                if (other >= c.PartCount || c.Parts[other].Powered || c.Parts[other].Broken)
                    continue;
                c.Parts[other].Powered = true;
                queue[tail++] = (ushort)other;
            }
            if (!ends[at])
                continue;
            // A freeform weld's bead and the sockets that meet across it (board item fd01): the circuit crosses a rigid seam.
            for (var k = 0; k < c.SeamCount + c.JointCount; k++)
            {
                int a, b;
                if (k < c.SeamCount)
                    (a, b) = (c.SeamLinks[k].A, c.SeamLinks[k].B);
                else if (c.Joints[k - c.SeamCount] is { Freeform: true, Cut: false } fj)
                    (a, b) = (fj.Hinge, fj.Child);
                else
                    continue;
                var other = a == at ? b : b == at ? a : -1;
                if (other < 0 || other >= c.PartCount || c.Parts[other].Powered || c.Parts[other].Broken)
                    continue;
                c.Parts[other].Powered = true;
                queue[tail++] = (ushort)other;
            }
            // Power cables (routed links): a cable carries the circuit to where the frame doesn't (both ways).
            for (var k = 0; k < c.PowerEdgeCount; k++)
            {
                ref var e = ref c.PowerEdges[k];
                var other = e.A == at ? e.B : e.B == at ? e.A : -1;
                if (other < 0 || other >= c.PartCount || c.Parts[other].Powered || c.Parts[other].Broken)
                    continue;
                c.Parts[other].Powered = true;
                queue[tail++] = (ushort)other;
            }
        }
        if (caps)
            Capacitors(c, capWas);
        else
            c.Cap = 0;
        if (c.Engine >= 0)
            for (var i = c.ModActive >= 0 ? 0 : c.Engine; i < (c.ModActive >= 0 ? c.PartCount : c.Engine + 1); i++) // (a modular engine: any of its pieces)
            {
                if (!c.PartOfEngine(i))
                    continue;
                for (var e = c.FirstLink(i); e >= 0; e = c.NextLink(e))
                {
                    var other = c.OtherEnd(e);
                    if (c.Parts[other].D.Role == PartRole.Alternator && c.Parts[other].Working)
                        c.AlternatorRate += c.Parts[other].D.AlternatorRate;
                }
            }
        if (c.Engine >= 0)
            for (var k = 0; k < c.SeamCount; k++)
            {
                ref var l = ref c.SeamLinks[k];
                var other = c.PartOfEngine(l.A) ? l.B : c.PartOfEngine(l.B) ? l.A : -1; // (a modular engine: any of its pieces)
                if (other >= 0 && c.Parts[other].D.Role == PartRole.Alternator && c.Parts[other].Working)
                    c.AlternatorRate += c.Parts[other].D.AlternatorRate;
            }
    }

    /// <summary>
    /// The Capacitor Banks the circuit reaches (ship-works.md 8): what they hold and how fast it refills them. A bank lost (broken, cut off)
    /// takes its share of the charge with it; a new one comes empty.
    /// </summary>
    private static void Capacitors(Construct c, float capWas)
    {
        for (var i = 0; i < c.PartCount; i++)
        {
            ref var p = ref c.Parts[i];
            if (p.D.CapacitorKJ <= 0 || p.Broken || !p.Powered)
                continue;
            c.CapCapacity += p.D.CapacitorKJ;
            c.CapRate += p.D.CapacitorKW;
        }
        if (c.CapCapacity < capWas && capWas > 0)
            c.Cap *= c.CapCapacity / capWas;
        c.Cap = Math.Clamp(c.Cap, 0, c.CapCapacity);
    }

    /// <summary>The share of the batteries the capacitors never take: the starter, the lamps and the logic keep it.</summary>
    public const float CapReserve = 0.25f;

    /// <summary>
    /// kJ the circuit puts into the capacitors this tick: their rate, up to what they lack and what the batteries hold over
    /// <see cref="CapReserve"/> of their size (and the engine's starter), so a bank never flattens the batteries: once they are
    /// down to it, the banks fill only as fast as the plants and alternators make more.
    /// </summary>
    private static float Refill(Construct c, float dt)
    {
        if (c.CapRate <= 0 || c.Cap >= c.CapCapacity)
            return 0;
        var spare = c.Charge - MathF.Max(c.ChargeCapacity * CapReserve, StarterKJ * 2);
        return MathF.Max(0, MathF.Min(c.CapRate * dt, MathF.Min(c.CapCapacity - c.Cap, spare)));
    }

    /// <summary>The capacitors' charge as a share of what they hold (0 without any).</summary>
    public static float CapShare(Construct c) => c.CapCapacity > 0 ? Math.Clamp(c.Cap / c.CapCapacity, 0, 1) : 0;

    /// <summary>Takes a shot's <paramref name="kj"/> from the capacitors: false (and nothing taken) when they hold less (in creative too, as batteries).</summary>
    public static bool Draw(Construct c, float kj)
    {
        if (kj <= 0)
            return true;
        if (c.Cap < kj)
            return false;
        c.Cap -= kj;
        return true;
    }

    /// <summary>
    /// One tick: whether it is electrical, the engine starting (the starter) and stopping, the draw of everything that is
    /// on (last tick's signals and the motors' work), the alternators' charge, and whether there is power.
    /// </summary>
    public static void Step(ConstructWorld world, Construct c, float dt)
    {
        if (c.Dirty)
            c.Rebuild();
        Mains(c);
        ConstructShipHeat.Step(c, dt); // (a design's heat loop: what the last steps made, its store and the share its sources may give)
        var electrical = c.HasBattery || world.PowerRequired;
        var wants = c.Engine >= 0 && (c.Driven || c.EngineWired || c.SteerRuns || c.RotorRuns || c.GenRuns) && c.HasFuel; // (an engine with nothing to drive still runs: a power take-off)
        if (electrical != c.Electrical)
        {
            c.Electrical = electrical;
            c.Wake();
        }
        var engineDef = c.Engine >= 0 && c.Engine < c.PartCount ? c.EngineDef : null;
        if (!electrical)
        {
            c.PowerOn = true;
            // (no battery: it runs whenever it could, unless it needs a starter: a diesel, a turbine)
            var asked = c.Driven && (c.Throttle != 0 || c.AeroTrim > 0 || c.SteerTorque && c.SteerInput != 0) || c.EngineWired && c.EngineSignal != 0 || c.SteerRuns || c.RotorRuns; // (a skid steerer pivots from a standstill)
            c.EngineRunning = wants && engineDef is not { NeedsStarter: true };
            c.StarterFailed = wants && asked && engineDef is { NeedsStarter: true };
            c.PowerUse = 0;
            c.MotorWork = 0;
            ConstructPlant.Step(c, 0, dt); // (a stack shows a running engine with no battery too)
            if (c.ReactorNews)
                ConstructReactor.After(world, c);
            return;
        }
        if (engineDef is { FuelKind: EngineFuel.Electric })
        {
            // An electric motor needs no starter: it runs while the battery reaches it and has charge.
            c.EngineRunning = wants && c.PowerOn && c.Parts[c.Engine].Powered;
            c.StarterFailed = false;
        }
        // The engine: asked to go (throttle, or a signal into it) it needs the starter; it stops when nobody asks it to.
        else if (!wants)
        {
            c.EngineRunning = false;
            c.StarterFailed = false;
        }
        else if (!c.EngineRunning && (c.Driven && (c.Throttle != 0 || c.AeroTrim > 0 || c.RotorGoverned || c.SteerTorque && c.SteerInput != 0) || c.EngineWired && c.EngineSignal != 0 || c.SteerRuns || c.RotorRuns || c.GenRuns)) // (a generator head asks it: ConstructGenset.cs)
        {
            var starter = engineDef?.StarterKJ ?? StarterKJ;
            if (c.PowerOn && c.Engine >= 0 && c.Parts[c.Engine].Powered && c.Charge >= starter)
            {
                c.UseCharge(starter);
                c.EngineRunning = true;
                c.StarterFailed = false;
                world.Events.Add($"construct {c.Id}: the engine started");
            }
            else
                c.StarterFailed = true;
        }
        // The draw: what is on (last tick's signals), idling motors, and the motors' work.
        var watts = 0f;
        if (c.PowerOn)
        {
            for (var i = 0; i < c.PartCount; i++)
            {
                ref var p = ref c.Parts[i];
                var d = p.D;
                if (!p.Powered || p.Broken || d.PowerDraw <= 0)
                    continue;
                if (d.IsBuildStation)
                {
                    if (p.Station is { State: StationState.Costing or StationState.Building })
                        watts += d.PowerDraw; // (a Building Station draws its wattage while it builds, nothing idle; its rack's Data out is no on or off)
                    continue;
                }
                if (d.Lifter != null)
                {
                    if (p.Out >= 0.5f)
                        watts += d.Lifter.Kit && ConstructLifters.DefOf(c, i) is { Spec.Valid: true } kd ? kd.Spec!.Watts : d.PowerDraw; // (an Arm Core: its Drive Packs' and its own, ArmKit.cs; a lifter draws its wattage while it moves, nothing idle: its Busy output, ConstructLifters.Ports)
                    continue;
                }
                if (d.WorksKind == WorksKind.Hoist)
                {
                    if (p.Cool > 0)
                        watts += d.PowerDraw; // (a reload hoist draws its wattage while it moves a weapon, nothing idle: ConstructHoists.cs)
                    continue;
                }
                if (d.IsCutter)
                {
                    if (world.StoreOf(c, i) is { Busy: true, Held: false })
                        watts += d.PowerDraw; // (a Cutter Chain draws while it cuts, nothing idle: ConstructCutters.cs)
                    continue;
                }
                if (d.IsAuger)
                {
                    if (world.StoreOf(c, i) is { Blocked: ConstructScoops.PourInto })
                        watts += d.PowerDraw; // (an Unloading Auger draws while it pours, nothing idle: ConstructAugers.cs)
                    continue;
                }
                var machine = d.IsRecycler || d.IsGatherer || d.IsGrower || d.IsRefiner || d.IsAssembler || d.IsPress || d.IsBeacon || d.IsTerminal || d.IsExtruder || d.IsBakeOven;
                if (machine && world.StoreOf(c, i) is not { Busy: true, Held: false, Drive: ShaftState.None })
                    continue; // (a Recycler, gathering module, production machine or beacon draws only while it works; one a wire holds off doesn't, even with a job in hand; a drill on a drive shaft never does)
                if (d.Hyd == HydKind.Pump && !ConstructHydraulics.Pumping(c, i))
                    continue; // (a pump on power draws only while a valve is open on it)
                if (d.IsJumpDrive ? (p.State & 1) != 0 // (a jump drive: while it charges)
                    : d.Role == PartRole.Joint ? JointMoving(c, i) : machine || !d.IsSignal || p.Out >= 0.5f || p.Out <= -0.5f) // (a working machine draws whatever its output says: an Extruder's is a length, a monitored machine's Data out is no on or off)
                    watts += d.ExtBlockPower > 0 ? ConstructExtruder.PowerOf(c, i) : d.IsLaserCutter ? ConstructLaserCutter.PowerOf(c, i) : d.IsBakeOven ? ConstructBakeOven.PowerOf(world, c, i) : d is { IsPress: true, BlockRole: BlockRole.Core } ? ConstructPress.PowerOf(c, i) : d is { IsAssembler: true, BlockRole: BlockRole.Core } ? ConstructAssembling.PowerOf(c, i) : d is { BlockSquares: true, IsRefiner: true } or { BlockSquares: true, IsRecycler: true } ? ConstructRefining.PowerOf(c, i) : d.PowerDraw; // (a squares Core: a share for it and each whole block of its squares; an Extruder Core: and each Die Block in its die; a Laser Cutter: each head on its bridge; a Bake Oven: each bed block while it heats; a Press Core: each of its cells)
            }
            watts += c.MotorWork / MotorEfficiency;
            watts += c.ModCutWatts; // (module sockets' cutting rings while they burn a well: ModuleCut.cs)
            watts += c.ModFitWatts; // (Module Fitters while they weld or cut: ConstructModuleFitters.cs)
            var refill = Refill(c, dt);
            if (refill > 0)
            {
                c.Cap += refill; // (the circuit refills the capacitors at their rate: a draw like any other, so the plants spool up for it)
                watts += refill / dt * 1000f;
            }
        }
        c.MotorWork = 0;
        c.PowerUse = watts;
        ConstructPlant.Step(c, watts / 1000f, dt); // (the power plants, and what the construct's stacks show)
        if (c.ReactorNews)
            ConstructReactor.After(world, c); // (a reactor stack scrammed, relit, went critical or bursts: ConstructReactor.cs)
        var kw = (c.EngineRunning ? c.AlternatorRate : 0f) + c.PlantOut - watts / 1000f;
        c.UseCharge(-kw * dt);
        var on = c.PowerOn ? c.Charge > 0 : c.Charge >= BackOnKJ;
        if (on != c.PowerOn)
        {
            c.PowerOn = on;
            c.Wake(); // (motors let go or take hold; the logic's outputs change)
            world.Events.Add($"construct {c.Id}: power {(on ? "back on" : "out: the battery is flat")}");
        }
    }

    /// <summary>
    /// The mains (docs/sandbox/constructs/production.md "Production lines"): a wire into a Battery is its isolator. When every working battery
    /// has one and every one says off, <see cref="Construct.MainsOff"/>: production machines, recyclers, gatherers and beacons get no power
    /// (in creative too), while logic, lamps and motors stay on the batteries, so the switch that opened it can close it. Server, each tick;
    /// a body whose batteries have no wire costs one test.
    /// </summary>
    private static void Mains(Construct c)
    {
        var off = false;
        if (c.MainsWired && c.HasBattery)
        {
            var on = false;
            for (var i = 0; i < c.PartCount && !on; i++)
            {
                ref var p = ref c.Parts[i];
                if (p.D.Role != PartRole.Battery || p.Broken)
                    continue;
                if (ConstructGatherer.HeldOff(c, i))
                    off = true;
                else
                    on = true; // (an unwired battery, or one whose wire says on, keeps the mains on)
            }
            off &= !on;
        }
        if (off != c.MainsOff)
        {
            c.MainsOff = off;
            c.Wake();
        }
    }

    private static bool JointMoving(Construct c, int part)
    {
        var j = c.RailJointOf(part);
        return j >= 0 && MathF.Abs(c.Joints[j].Vel) > 0.05f;
    }

    /// <summary>The charge as a share of what the batteries hold (0 without batteries).</summary>
    public static float Share(Construct c) => c.ChargeCapacity > 0 ? Math.Clamp(c.Charge / c.ChargeCapacity, 0, 1) : 0;
}
