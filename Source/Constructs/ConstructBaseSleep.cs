namespace CallOfSlop;

/// <summary>
/// Grounded bases nobody is near sleep (docs/perf/LIMITS.md "Grounded bases nobody is near", sleep brief C, Sean 2026-11-28): a body held to the
/// ground (<see cref="Construct.Anchored"/>) that the far LOD marks far from every person (<see cref="ConstructFar.Mark"/>: its logic and power on the
/// coarse rate, a player's base as well as an NPC's) is looked at once a second, staggered by id. When nothing on it has changed between two looks
/// (<see cref="Signature"/>: every part's signal, state, count and health, every store's contents and work; its charge and fuel moving at a steady rate, if at all) and nothing aboard
/// runs by itself (no Timer, radio receiver or sentry gun: <see cref="Construct.DozeWatches"/>; no wire from another body; no machine with an order,
/// no station building, no Loader Arm under way, nothing riding a conveyor), it sleeps: its logic, power and Loader Arms stop
/// (<see cref="ConstructFar.LogicDue"/>, ConstructLifters.StepLifts). Its machines' own steps go on as before, so a works with work keeps producing;
/// one with work is never quiet and never sleeps.
///
/// It wakes on the look after anything changed (a delivery into a store, a part hurt, a charge or fuel rate that changed), on an edit, on a wire from
/// another body, and on the tick a person comes within the far LOD's range; a body at either end of a world link or hose never sleeps (the body is no longer far). Its charge and fuel may move while it sleeps, at the
/// steady rates measured over the looks before (lamps and draws that never change): they are settled at each look and on waking, and it stays
/// awake when they would fill, empty or run out within two looks. Bounded per body (one walk of its parts a second), nothing allocated.
/// </summary>
public static class ConstructBaseSleep
{
    /// <summary>Off: every far grounded body runs its logic and power on the far rate, as an NPC's did before (<c>--no-base-sleep</c>).</summary>
    public static bool On = true;

    /// <summary>Ticks between a far grounded body's looks.</summary>
    public const int LookEvery = World.TickRate;

    /// <summary>Looks in a row with nothing changed before it sleeps.</summary>
    public const int QuietLooks = 2;

    /// <summary>Bodies asleep at the last step (the profiler's and a tool's).</summary>
    public static int Count { get; private set; }

    /// <summary>After <see cref="ConstructFar.Mark"/>: each far grounded body looked at in its turn, put to sleep or woken.</summary>
    public static void Step(ConstructWorld world)
    {
        var tick = ConstructFar.Tick;
        var n = 0;
        // A world link or a hose moves charge, fuel or items between bodies every tick whether its ends sleep or not, so neither end sleeps
        // (a rate measured awake would be settled again on top of the flow: review of PR 835).
        for (var k = 0; k < world.WorldLinkCount; k++)
        {
            ref var l = ref world.WorldLinks[k];
            Linked(world, l.BodyFrom, tick);
            Linked(world, l.BodyTo, tick);
        }
        for (var k = 0; k < world.HoseCount; k++)
        {
            ref var h = ref world.Hoses[k];
            Linked(world, h.BodyOut, tick);
            Linked(world, h.BodyIn, tick);
        }
        foreach (var c in world.Bodies)
        {
            if (!Eligible(c) || c.BaseLinked == tick)
            {
                if (c.BaseSleep)
                    Settle(c, tick); // (a person near, an edit, a wire in: awake this tick, its charge and fuel brought up to it)
                (c.BaseSleep, c.BaseQuiet, c.BaseLookTick) = (false, 0, 0);
                continue;
            }
            if ((tick + c.Id) % LookEvery != 0)
            {
                n += c.BaseSleep ? 1 : 0;
                continue;
            }
            if (c.BaseSleep)
                Settle(c, tick);
            var sig = Signature(world, c);
            var span = c.BaseLookTick != 0 ? tick - c.BaseLookTick : 0;
            var chargeRate = span > 0 ? (c.Charge - c.BaseCharge0) / span : 0f;
            var fuelRate = span > 0 ? (c.FuelLeft - c.BaseFuel0) / span : 0f;
            var steady = c.BaseSleep || span > 0 && Close(chargeRate, c.BaseChargeRate) && Close(fuelRate, c.BaseFuelRate) && fuelRate <= 0;
            if (!c.BaseSleep)
                (c.BaseChargeRate, c.BaseFuelRate) = (chargeRate, fuelRate);
            (c.BaseCharge0, c.BaseFuel0, c.BaseLookTick) = (c.Charge, c.FuelLeft, tick);
            if (sig == 0 || sig != c.BaseSig || !steady || RunsOut(c))
            {
                (c.BaseSig, c.BaseQuiet, c.BaseSleep) = (sig, 0, false); // (something changed or works: awake, on the far rate)
                continue;
            }
            if (c.BaseQuiet < QuietLooks)
                c.BaseQuiet++;
            c.BaseSleep = c.BaseQuiet >= QuietLooks;
            n += c.BaseSleep ? 1 : 0;
        }
        Count = n;
    }

    private static void Linked(ConstructWorld world, ushort body, uint tick)
    {
        if (body != 0 && world.Get(body) is { } c)
            c.BaseLinked = tick;
    }

    /// <summary>Two rates a look apart alike (charge or fuel a tick)?</summary>
    private static bool Close(float a, float b) => MathF.Abs(a - b) <= 0.01f * MathF.Max(MathF.Abs(a), MathF.Abs(b)) + 1e-4f;

    /// <summary>Would its batteries fill or empty, or its fuel run out, within two looks at the rates it slept on? Then it stays awake to meet that.</summary>
    private static bool RunsOut(Construct c)
    {
        var ahead = 2f * LookEvery;
        var charge = c.Charge + c.BaseChargeRate * ahead;
        if (c.BaseChargeRate != 0 && (charge <= 0 || charge >= c.ChargeCapacity))
            return true;
        return c.BaseFuelRate < 0 && c.FuelLeft + c.BaseFuelRate * ahead <= 0;
    }

    /// <summary>The ticks it slept since its last look: its charge and fuel taken (or its charge given) at the rates measured before it slept.</summary>
    private static void Settle(Construct c, uint tick)
    {
        var ticks = c.BaseLookTick != 0 ? tick - c.BaseLookTick : 0;
        if (ticks == 0)
            return;
        if (c.BaseChargeRate != 0)
            c.UseCharge(-c.BaseChargeRate * ticks);
        if (c.BaseFuelRate < 0)
            c.UseFuel(-c.BaseFuelRate * ticks);
        (c.BaseCharge0, c.BaseFuel0, c.BaseLookTick) = (c.Charge, c.FuelLeft, tick);
    }

    /// <summary>Could it sleep at all: held to the ground, far from every person, unchanged since its rebuild, nothing aboard that runs by itself?</summary>
    private static bool Eligible(Construct c) => On && c.Anchored && c.FarLogic > 1 && !c.Dirty && c.XWireIn == 0 && c.ConveyedCount == 0 && !c.DozeWatches;

    /// <summary>
    /// A hash of everything its logic reads or makes (0: it works, and never sleeps): each part's signal, state, count, memory, reading, health and settings
    /// (a gauge or display wired to nothing left out: it only shows the charge that <see cref="Settle"/> moves); each store's contents and work. A
    /// machine with an order, a station costing or building, or a Loader Arm under way counts as working. Its charge and fuel are not in it: they
    /// may move, at a steady rate (<see cref="Step"/>).
    /// </summary>
    internal static ulong Signature(ConstructWorld world, Construct c)
    {
        var h = 14695981039346656037UL;
        void Mix(uint v) => h = (h ^ v) * 1099511628211UL;
        Mix((uint)c.PartCount);
        Span<bool> wiredOut = c.PartCount <= 16384 ? stackalloc bool[c.PartCount] : new bool[c.PartCount];
        for (var k = 0; k < c.WireCount; k++)
            if (c.Wires[k].From < c.PartCount)
                wiredOut[c.Wires[k].From] = true;
        for (var i = 0; i < c.PartCount; i++)
        {
            ref var p = ref c.Parts[i];
            if (p.Orders is { Count: > 0 } || p.Station is { State: StationState.Costing or StationState.Building or StationState.Done })
                return 0; // (a done build in the bay is charged and fuelled from the base: ConstructStation)
            if (p.D.Logic.IsReadout() && !wiredOut[i])
            {
                Mix((uint)BitConverter.SingleToInt32Bits(p.Health));
                continue; // (it shows what it reads; nothing reads it)
            }
            Mix((uint)BitConverter.SingleToInt32Bits(p.Out) ^ (uint)p.State << 24 ^ p.Count);
            for (var s = 0; s < ConstructConfig.NearSlots; s++)
                Mix((uint)BitConverter.SingleToInt32Bits(p.Cfg[s])); // (its settings)
            if (p.D.Role == PartRole.FluidTank)
                Mix((uint)BitConverter.SingleToInt32Bits(ConstructFluid.Litres(p, p.D))); // (its fill, a setting that may be past the near slots)
            Mix((uint)BitConverter.SingleToInt32Bits(p.Mem) ^ (uint)BitConverter.SingleToInt32Bits(p.Reading) ^ (uint)BitConverter.SingleToInt32Bits(p.Health) * 31);
            if (p.Store == 0 || world.StoreOf(c, i) is not { } st)
                continue;
            if (st.JobTicks > 0 || st.Busy)
                return 0;
            Mix((uint)st.Amount ^ (uint)st.Material << 24);
            Mix((uint)st.InAmount ^ (uint)st.InMaterial << 24);
            Mix((uint)st.ItemCount ^ (uint)st.KindN << 20 ^ (uint)st.MixN << 28);
            for (var k = 0; k < st.MixN; k++)
                Mix((uint)st.MixAmount![k]);
            for (var k = 0; k < st.SlotCount; k++)
                Mix((uint)st.Def[k] << 8 ^ st.Count[k]);
        }
        foreach (var lb in world.LiftBodies)
            if (lb.Body == c.Id)
                for (var k = 0; k < lb.N; k++)
                    if (lb.Lifts[k].State != LiftState.Idle)
                        return 0;
        return h == 0 ? 1 : h;
    }
}
