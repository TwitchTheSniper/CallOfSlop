using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Gathering modules (decision 14; docs/sandbox/CONSTRUCTS.md "Gathering"): a Saw Module cuts the trees of a forest within
/// its work box, and a Drill Module whose bit reaches the ground taps the underground deposit below it and digs a hole
/// under its bit (<see cref="DrillShaft"/>). What they gather lands in the part's own bin, and a chute carries it on (a drill's bin is a
/// small buffer: it stops when that is full). They need the electrical system in survival, like the Recycler
/// (<see cref="ConstructRecycler.Powered"/>), and draw power only while they work; a drill with a drive shaft linked runs from
/// the shaft instead (<see cref="ConstructDrillDrive"/>). Server, at 10 Hz; nothing allocates in the step except a part-cut tree's first entry.
/// </summary>
/// <summary>Why a gathering module isn't working (on its store's Blocked byte; ConstructGatherer.Stall).</summary>
public enum GatherStall : byte
{
    None,
    NoDeposit, // a drill not on a deposit (or it ran dry), a saw with no tree in reach
    TierLow, // the deposit or the trees need a higher tier
    BinFull,
    OtherMaterial, // its bin holds another material
    WorkedOut, // the spot under its bit has given all it has (ResourceField.SpotUnits): move it on (a rail it rides moves it: ConstructDrillFollow)
    Moving, // its rail is carrying it on to fresh ground
    RailJammed, // its rail is held up short of the next spot (something in the way)
    RailPower, // its rail has no power to carry it on
    NoBit, // a Rotary Head: no bit on its rig (ConstructDrillRig.cs)
    NoRods, // ...no Drill Rods
    NoHopper, // ...no Collar Hopper for the cuttings
    BitUp, // ...its bit doesn't point down
}

public static class ConstructGatherer
{
    public const int Every = 6; // ticks between steps (10 Hz)
    public const float GroundSlack = 0.25f; // how far above the ground a bit still counts as touching it
    private const int Milli = 1000; // a store's JobTicks counts thousandths of a unit here
    private const int RegrowPerStep = 32; // most trees grown back in a step (the rest follow in the next)
    private const float RegrowRetrySeconds = 10; // how soon a tree blocked by what stands on its stump tries again
    private static readonly List<Construct> _near = new(32);
    public const string RunPort = "Run"; // the data input of a gathering module, a Recycler or a production machine

    /// <summary>
    /// Does a wire hold this module, Recycler or production machine off? Nothing wired: it runs. Wired: only while the signal into Run is on. A
    /// cut cable is still wired, and carries nothing. The part's own input, never whether its construct is a vehicle.
    /// </summary>
    public static bool HeldOff(Construct c, int part)
    {
        ref var p = ref c.Parts[part];
        return p.InCount > 0 ? p.In < 0.5f : c.RoutesInto(part, RouteType.Data) > 0;
    }

    /// <summary>Marks a store held off or not (on the wire: the look line says so).</summary>
    public static void SetHeld(ConstructWorld world, CStore st, bool held)
    {
        if (st.Held == held)
            return;
        st.Held = held;
        st.Version++;
        world.StoreDirty.Add(st.Handle);
    }

    /// <summary>The work box's centre, lowest point and flat reach in the world.</summary>
    public static void WorkBox(Construct c, int part, out Vector3 centre, out float bottom, out float reach)
    {
        ref var p = ref c.Parts[part];
        var d = p.D;
        c.WorldFrame(p.Seg, out var q, out var t);
        var a = t + Vector3.Transform(p.Pos + Rot24.Apply(p.Rot, d.WorkMin), q);
        var b = t + Vector3.Transform(p.Pos + Rot24.Apply(p.Rot, d.WorkMax), q);
        centre = (a + b) * 0.5f;
        bottom = MathF.Min(a.Y, b.Y);
        var half = Vector2.Distance(new Vector2(a.X, a.Z), new Vector2(b.X, b.Z)) * 0.5f;
        reach = half;
    }

    public static void Step(ConstructWorld world)
    {
        if (++world.GatherTicks < Every)
            return;
        world.GatherTicks = 0;
        if (world.Resources is { } growing)
            Regrow(world, growing);
        world.ScoopsThisStep = 0;
        if (world.DrillBores.Count + world.DrillPieces.Count > 0 && (++world.DrillPrune & 127) == 0)
            ConstructDrillRig.Prune(world);
        var bodies = world.Bodies;
        for (var ci = 0; ci < bodies.Count; ci++)
        {
            var c = bodies[ci];
            if (!c.HasGatherer)
                continue;
            if (c.Dirty)
                c.Rebuild();
            var load = 0f;
            for (var i = 0; i < c.PartCount; i++)
                if (c.Parts[i].D.IsGatherer && world.StoreOf(c, i) is { } st)
                {
                    var held = HeldOff(c, i);
                    SetHeld(world, st, held);
                    var shaft = ConstructDrillDrive.Update(world, c, i, st); // (a drill with a drive shaft linked: the share of its rate; else -1)
                    var can = shaft < 0 ? ConstructRecycler.Powered(world, c, i) : shaft > 0 && !c.Parts[i].Broken;
                    var busy = !held && world.Resources is { } field && can && Work(world, field, c, i, st, shaft < 0 ? 1f : shaft);
                    if (busy || held || !can)
                        SetStall(world, st, GatherStall.None); // (Work names why it isn't working: Stall)
                    else if (world.Resources == null)
                        SetStall(world, st, GatherStall.NoDeposit);
                    SetBusy(world, st, busy);
                    if (busy && shaft > 0)
                        load += ConstructDrillDrive.Load(c, i);
                }
            c.ShaftLoad = load;
        }
    }

    /// <summary>Felled trees whose time has come stand again, unless something stands on the stump: then it waits.</summary>
    private static void Regrow(ConstructWorld world, ResourceField field)
    {
        field.RegrowTick(Every);
        var done = 0;
        while (done++ < RegrowPerStep && field.NextRegrown(out var tree))
        {
            ResourceField.UnpackKey(tree, out var ix, out var iz);
            if (!field.TreeAt(ix, iz, out var x, out var z, out _))
                continue; // (the map's own boxes changed it: nothing to grow)
            if (SpotTaken(world, field, tree, x, z))
            {
                field.PutOff(tree, RegrowRetrySeconds);
                continue;
            }
            field.Grow(tree);
            world.GrownTrees.Add(tree);
        }
    }

    /// <summary>Would a tree growing here stand in a player or a construct?</summary>
    private static bool SpotTaken(ConstructWorld world, ResourceField field, uint tree, float x, float z)
    {
        var ground = field.Ground(x, z);
        var at = new Vector3(x, ground, z);
        var trunk = new Trunk(tree, x, z, ResourceField.MaxTrunkRadius, ResourceField.MaxTreeHeight);
        for (var k = 0; k < world.PlayerSpotCount; k++)
        {
            var d = world.PlayerSpots[k] - at;
            if (d.X * d.X + d.Z * d.Z < 4f && MathF.Abs(d.Y) < ResourceField.MaxTreeHeight)
                return true;
        }
        var near = world.Near(at + new Vector3(0, ResourceField.MaxTreeHeight / 2, 0), ResourceField.MaxTreeHeight / 2 + 1, _near);
        for (var k = 0; k < near.Count; k++)
            if (ConstructPhysics.TouchesTrunk(near[k], trunk, ground))
                return true;
        return false;
    }

    /// <summary>Work's "not now", with why (on the store's Blocked byte: sent and saved as it is, so every peer's lamp and look agree).</summary>
    private static bool Stall(ConstructWorld world, CStore st, GatherStall why)
    {
        SetStall(world, st, why);
        return false;
    }

    internal static void SetStall(ConstructWorld world, CStore st, GatherStall why)
    {
        if (st.Blocked == (byte)why)
            return;
        st.Blocked = (byte)why;
        st.Version++;
        world.StoreDirty.Add(st.Handle);
    }

    /// <summary>A gathering module's line state (ProductionLines): its power (a shaft's turning), Run, work, then why it waits.</summary>
    public static LineState LineOf(ConstructWorld world, Construct c, int part, CStore st)
    {
        var powered = st.Drive == ShaftState.None ? ConstructRecycler.Powered(world, c, part) : st.Drive == ShaftState.Turning && !c.Parts[part].Broken;
        if (!powered)
            return LineState.NoPower;
        if (st.Held)
            return LineState.Idle;
        if (st.Busy)
            return LineState.Running;
        return (GatherStall)st.Blocked switch
        {
            GatherStall.BinFull or GatherStall.OtherMaterial or GatherStall.NoHopper => LineState.Blocked,
            GatherStall.TierLow or GatherStall.NoBit or GatherStall.NoRods or GatherStall.BitUp => LineState.Fault,
            _ => LineState.Starved, // (no deposit or no tree under it)
        };
    }

    /// <summary>Why a module waits, in a few words (the console's detail line and a monitor).</summary>
    public static string StallWord(ConstructPartDef d, GatherStall s) => s switch
    {
        GatherStall.BinFull => "bin full",
        GatherStall.OtherMaterial => "bin: other material",
        GatherStall.TierLow => "needs a higher tier",
        GatherStall.NoBit => "no bit",
        GatherStall.NoRods => "no drill rods",
        GatherStall.NoHopper => "no collar hopper",
        GatherStall.BitUp => "bit not down",
        GatherStall.WorkedOut => "worked out",
        _ => d.GatherSaw ? "no tree in reach" : "no deposit",
    };

    internal static void SetBusy(ConstructWorld world, CStore st, bool busy)
    {
        if (st.Busy == busy)
            return;
        st.Busy = busy;
        st.Version++;
        world.StoreDirty.Add(st.Handle);
    }

    private static bool Work(ConstructWorld world, ResourceField field, Construct c, int part, CStore st, float share)
    {
        var d = c.Parts[part].D;
        if (!d.GatherRotary && st.Amount >= ConstructStorage.Capacity(c, part, st))
            return Stall(world, st, GatherStall.BinFull);
        if (d.GatherRotary)
            return ConstructDrillRig.Work(world, field, c, part, st, share); // (a drill kit's Rotary Head: its rig's pieces and a bore)
        if (field.Planet is { } round)
            return WorkRound(world, field, round, c, part, st, share);
        WorkBox(c, part, out var at, out var bottom, out var reach);
        var ground = field.Ground(at.X, at.Z);
        var units = 0;
        if (d.GatherSaw)
        {
            if (d.Tier < field.WoodMinTier)
                return Stall(world, st, GatherStall.TierLow);
            if (MathF.Abs(bottom - ground) > ResourceField.SawHeight || !field.NearestTree(at, reach, out var tree))
                return Stall(world, st, GatherStall.NoDeposit);
            var wood = RecyclingTable.Current.IdOf(field.WoodMaterial);
            if (st.Amount > 0 && st.Material != wood)
                return Stall(world, st, GatherStall.OtherMaterial);
            units = Math.Min(Accrue(st, d.GatherRate * share), ConstructStorage.Capacity(c, part, st) - st.Amount); // (a fast saw's step never takes more than the bin has room for)
            if (units == 0)
                return true;
            var got = field.Cut(tree, units, out var felled);
            if (felled)
                world.FelledTrees.Add(tree);
            world.Yield(CYieldKind.Gathered, c, wood, world.Deposit(c, part, got, wood));
            return true;
        }
        if (!DrillShaft.Touches(field, at, bottom) || field.TappableAt(at.X, at.Z) is not { } kind)
            return Stall(world, st, GatherStall.NoDeposit);
        if (field.WorkedOut(at))
            return Stall(world, st, ConstructDrillFollow.Advance(world, c, part));
        if (d.Tier < kind.MinTier)
            return Stall(world, st, GatherStall.TierLow);
        var want = RecyclingTable.Current.IdOf(kind.Material);
        if (st.Amount > 0 && st.Material != want)
            return Stall(world, st, GatherStall.OtherMaterial);
        units = Math.Min(Accrue(st, d.GatherRate * share), ConstructStorage.Capacity(c, part, st) - st.Amount); // (a fast drill's step never takes more than the bin has room for)
        if (units == 0)
            return true;
        if (kind.Deep && !DrillShaft.Bored(world, field, at))
        {
            DrillShaft.Dig(world, field, c, st, at, units); // (the rock over a deep deposit: it gives nothing)
            return true;
        }
        var tapped = field.Tap(at.X, at.Z, units, out var material);
        if (tapped == 0)
            return Stall(world, st, GatherStall.NoDeposit);
        world.Yield(CYieldKind.Gathered, c, material, world.Deposit(c, part, tapped, material));
        DrillShaft.Dig(world, field, c, st, at, tapped);
        return true;
    }

    /// <summary>The work box's centre and its lowest point on a planetoid: lowest along "up" there, the way from the centre.</summary>
    public static void WorkTip(Construct c, int part, Planetoid pl, out Vector3 centre, out Vector3 tip)
    {
        ref var p = ref c.Parts[part];
        var d = p.D;
        c.WorldFrame(p.Seg, out var q, out var t);
        var a = t + Vector3.Transform(p.Pos + Rot24.Apply(p.Rot, d.WorkMin), q);
        var b = t + Vector3.Transform(p.Pos + Rot24.Apply(p.Rot, d.WorkMax), q);
        centre = (a + b) * 0.5f;
        var rel = centre - pl.Center;
        var up = rel.LengthSquared() > 1e-6f ? Vector3.Normalize(rel) : Vector3.UnitY;
        tip = centre - up * (MathF.Abs(Vector3.Dot(b - a, up)) * 0.5f);
    }

    /// <summary>A drill's step on a planetoid (docs/planets/WORLDS.md "Ore"): as on a flat map, with down towards the centre. No trees there, so a saw finds nothing.</summary>
    private static bool WorkRound(ConstructWorld world, ResourceField field, Planetoid pl, Construct c, int part, CStore st, float share)
    {
        var d = c.Parts[part].D;
        if (d.GatherSaw)
            return Stall(world, st, GatherStall.NoDeposit);
        WorkTip(c, part, pl, out var at, out var tip);
        if (!DrillShaft.Touches(pl, tip) || field.TappableAt(at) is not { } kind)
            return Stall(world, st, GatherStall.NoDeposit);
        if (field.WorkedOut(at))
            return Stall(world, st, ConstructDrillFollow.Advance(world, c, part));
        if (d.Tier < kind.MinTier)
            return Stall(world, st, GatherStall.TierLow);
        var want = RecyclingTable.Current.IdOf(kind.Material);
        if (st.Amount > 0 && st.Material != want)
            return Stall(world, st, GatherStall.OtherMaterial);
        var units = Math.Min(Accrue(st, d.GatherRate * share), ConstructStorage.Capacity(c, part, st) - st.Amount);
        if (units == 0)
            return true;
        if (kind.Deep && !DrillShaft.Bored(world, pl, at))
        {
            DrillShaft.Dig(world, pl, c, st, at, units); // (the rock over a deep deposit: it gives nothing)
            return true;
        }
        var tapped = field.Tap(at, units, out var material);
        if (tapped == 0)
            return Stall(world, st, GatherStall.NoDeposit);
        world.Yield(CYieldKind.Gathered, c, material, world.Deposit(c, part, tapped, material));
        DrillShaft.Dig(world, pl, c, st, at, tapped);
        return true;
    }

    /// <summary>A step's share of the rate (units a second), kept in thousandths so a slow rate still adds up.</summary>
    internal static int Accrue(CStore st, float rate)
    {
        st.JobTicks += (int)(rate * Every / World.TickRate * Milli);
        var units = st.JobTicks / Milli;
        st.JobTicks -= units * Milli;
        return units;
    }
}
