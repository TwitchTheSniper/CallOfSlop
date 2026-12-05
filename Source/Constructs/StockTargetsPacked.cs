using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Stock targets that name a packed kind (storage review brief H, Sean 2026-12-05: a works keeps N of a section in stock). A pad whose
/// "Keep what it holds" is set and that holds a welded group (<c>Packed (#hash)</c>, PackedGroups.cs) keeps that kind as it keeps a
/// piece, but no machine makes a packed group, so its refill is no chain link. When it runs low:
/// <list type="number">
/// <item><b>Carried</b>: a lifter (an arm, a crane) that reaches both this pad and another store holding the kind gets a hand order to
/// carry it (ConstructLifterOrders.cs): it shows on the lifter's panel, is saved with it, and a player may cancel it. The other store's
/// own keep is left alone.</item>
/// <item><b>Built</b>: with none to carry, an idle, powered Building Station (idle, or done with no repeats left) on the pad's body, or on a body of the same
/// owner within
/// <see cref="StationReach"/> of it, starts the blueprint the kind was last built from
/// (<see cref="ConstructWorld.PackedMakers"/>: noted when a station's build is packed onto a pad), one at a time. Where the built group
/// goes is the works' layout: a roll-out run onto a pad, or an arm or crane that packs it (then the carry above brings it on).</item>
/// </list>
/// What is coming counts as riding: the lifter orders to the pad for the kind (count less done), and a station building that blueprint.
/// Server only, with the targets' 2 Hz step: a target above its low mark costs a count; a low one walks the world's lifters and the
/// stations near at most once every <see cref="PackedEverySteps"/>.
/// </summary>
public static partial class StockTargets
{
    private const int PackedEverySteps = 10; // plan steps (5 s) between a packed target's looks once it asked or found nothing

    /// <summary>Server: a packed kind's refill for target <paramref name="t"/> on store <paramref name="part"/>, <paramref name="have"/> held.</summary>
    private static void PackedStep(ConstructWorld world, Construct c, int part, CStore st, ConstructPartDef d, int have, ref StockTarget t)
    {
        var keep = Keep(c, part);
        if (keep <= 0 || have > Low(keep))
            return; // (the usual answer, and a cheap one: the walks below run only for a low target)
        t.NextStep = (ushort)(world.ChainStepNo + PackedEverySteps); // (a low target looks again in 5 s, whatever it finds: the walks below are over the world's lifters and the stations near)
        var coming = ConstructLifters.OrdersTo(world, c.Id, part, (ushort)d.Id);
        var building = world.PackedMakers.TryGetValue(d.Name, out var bp) ? Building(world, c, bp) : 0;
        if (have + coming + building > Low(keep))
            return;
        var want = keep - have - coming - building;
        if (want <= 0)
            return;
        var carried = ConstructLifters.StockCarry(world, c, part, d, want);
        if (carried > 0)
        {
            Console.WriteLine($"[stock] body {c.Id} part {part} keeps {keep} {d.Name}: {carried} to be carried in (holds {have})");
            return;
        }
        if (bp == null)
            return; // (nothing to carry and no blueprint known: the look line says it waits)
        var at = ConstructRender.PartCentre(c, part);
        foreach (var b in world.Bodies)
        {
            if (b != c && (b.Owner != c.Owner || Vector3.Distance(b.WorldCom, at) > b.Radius + StationReach))
                continue; // (only the pad's own works, or a body of the same owner's beside it: never someone else's station)
            for (var p = 0; p < b.PartCount; p++)
            {
                if (!b.DefOf(p).IsBuildStation || b.Parts[p].Broken || b.Parts[p].Station is { State: not StationState.Idle } and not { State: StationState.Done, Repeat: 0 }
                    || b != c && Vector3.Distance(ConstructRender.PartCentre(b, p), at) > StationReach || !ConstructRecycler.Powered(world, b, p))
                    continue; // (idle, or done with no repeats left, and powered: a station busy with its own work is left alone)
                if (ConstructStation.Start(world, b, p, bp, 0) is not null)
                    continue; // (its bay isn't clear, or it is busy: the next)
                Console.WriteLine($"[stock] body {c.Id} part {part} keeps {keep} {d.Name}: none to carry, so the station {p} on body {b.Id} builds {bp} (holds {have})");
                return;
            }
        }
    }

    /// <summary>How far (m) from a packed target's store a Building Station on another body may be to build for it (one on its own body: any).</summary>
    public const float StationReach = 60f;

    /// <summary>Stations on <paramref name="c"/> building blueprint <paramref name="bp"/> now (each a group on its way).</summary>
    private static int Building(ConstructWorld world, Construct c, string bp)
    {
        var n = 0;
        var at = ConstructRender.PartCentre(c, 0);
        foreach (var b in world.Bodies)
        {
            if (b != c && (b.Owner != c.Owner || Vector3.Distance(b.WorldCom, at) > b.Radius + c.Radius + StationReach))
                continue;
            for (var p = 0; p < b.PartCount; p++)
                if (b.Parts[p].Station is { State: StationState.Costing or StationState.Building } j && j.Name == bp && b.DefOf(p).IsBuildStation)
                    n++;
        }
        return n;
    }
}

public sealed partial class ConstructWorld
{
    /// <summary>
    /// Server: the blueprint each packed kind was last built from (its name, by the packed kind's name): noted when a station's build is
    /// packed onto a pad (ConstructLifterPads.cs), so a stock target of that kind can have it built again. Not saved: after a load it is
    /// known again once one is packed.
    /// </summary>
    public readonly Dictionary<string, string> PackedMakers = [];
}

public static partial class ConstructLifters
{
    /// <summary>Server: the pieces of <paramref name="def"/> the lifters' orders still have to carry to store <paramref name="part"/> on body <paramref name="body"/>.</summary>
    public static int OrdersTo(ConstructWorld world, ushort body, int part, ushort def)
    {
        var n = 0;
        foreach (var lb in world.LiftSeen.Values)
            for (var i = 0; i < lb.N; i++)
            {
                var l = lb.Lifts[i];
                for (var oi = 0; oi < l.OrderN; oi++)
                {
                    ref readonly var o = ref l.Orders![oi];
                    if (o.Def == def && o.To.Body == body && o.To.Part == part && o.To.Kind == LiftPointKind.Rack)
                        n += Math.Max(0, o.Count - o.Done);
                }
            }
        return n;
    }

    /// <summary>
    /// Server: a stock target's carry (StockTargetsPacked.cs): the first lifter that reaches store <paramref name="part"/> on
    /// <paramref name="c"/> and another store holding <paramref name="d"/> (one that doesn't keep it, or holds more than it keeps) gets a
    /// hand order for up to <paramref name="want"/>. How many it was asked to carry (0: no lifter, no store or the order was refused).
    /// </summary>
    public static int StockCarry(ConstructWorld world, Construct c, int part, ConstructPartDef d, int want)
    {
        var to = new LiftPoint { Body = c.Id, Part = (ushort)part, Kind = LiftPointKind.Rack };
        foreach (var lb in world.LiftSeen.Values)
        {
            if (world.Get(lb.Body) is not { } lc)
                continue;
            for (var i = 0; i < lb.N; i++)
            {
                var l = lb.Lifts[i];
                if (DefOf(lc, l.Part) is not { } ld || !Carries(ld, d) || l.OrderN >= MaxOrders)
                    continue;
                if (l.Points == null || world.LiftTick - l.PointsAt >= PointEvery)
                    FindPoints(world, lc, l, ld);
                if (PointIndex(l, to) < 0)
                    continue;
                for (var k = 0; k < l.PointN; k++)
                {
                    ref readonly var pt = ref l.Points![k];
                    if (pt.Kind != LiftPointKind.Rack || Same(pt, to) || world.Get(pt.Body) is not { } fb || pt.Part >= fb.PartCount || world.StoreOf(fb, pt.Part) is not { } fs)
                        continue;
                    var spare = ConstructCrafting.Available(world, fs, (ushort)d.Id);
                    if (spare > 0 && StockTargets.Keep(fb, pt.Part) is var k2 and > 0 && StockTargets.Keeps(world, fb, fs.Handle, (ushort)d.Id))
                        spare = Math.Min(spare, ConstructCrafting.Holds(fs, (ushort)d.Id) - k2); // (another store keeping it gives only what it holds past its own keep)
                    if (spare <= 0)
                        continue;
                    var n = Math.Min(Math.Min(want, spare), MaxOrderCount);
                    if (Order(world, lc, l.Part, LiftOrderOp.Add, 0, (ushort)d.Id, n, pt, to) is { } why)
                    {
                        Console.WriteLine($"[stock] the {lc.DefOf(l.Part).Name} on body {lc.Id} won't carry {d.Name} for a stock target: {why}");
                        continue;
                    }
                    return n;
                }
            }
        }
        return 0;
    }

    /// <summary>Server: a welded group about to be packed onto a pad: the blueprint it was built from, when a Building Station built it.</summary>
    internal static void NotePackedMaker(ConstructWorld world, Construct lo, ConstructPartDef packed)
    {
        foreach (var b in world.Bodies)
            for (var p = 0; p < b.PartCount; p++)
                if (b.Parts[p].Station is { Body: var built } j && built == lo.Id && j.Name.Length > 0 && b.DefOf(p).IsBuildStation)
                {
                    world.PackedMakers[packed.Name] = j.Name;
                    return;
                }
    }
}
