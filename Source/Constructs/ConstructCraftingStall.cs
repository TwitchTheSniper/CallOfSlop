using System;

namespace CallOfSlop;

/// <summary>
/// A Building Station's order that waits queued at its makers and sees nothing for a long time asks again (Sean, 2026-12-01: Works II's
/// Docking Clamp kit stood at 6 of 11 for good, its 5 Circuit Boards asked once of a press across the works whose boards never came, "I'd
/// rather it re-asks than stalls"). Each order keeps a fold of what it and its chain have made, have riding and have claimed; when that
/// hasn't moved for <see cref="StallSteps"/> and the ask is dead (no machine holds a line for it) or a maker it waits on stands stuck, its
/// unstarted lines and chained inputs are taken back and it is asked again, passing over a stuck maker once. Spam guard: an order with
/// anything sent, riding or claimed is never re-asked, only <see cref="MaxReasks"/> times without progress, and then its station says it
/// is stuck (the Planner Console shows it red). Some spare small parts may come of it: the user's choice. Server only; allocates nothing
/// in a steady step.
/// </summary>
public static class ConstructCraftingStall
{
    /// <summary>Terminal steps (2 Hz) between looks at an order's progress.</summary>
    public const int LookEvery = 10;

    /// <summary>Terminal steps with nothing made, riding or claimed, its ask dead or its maker stuck, before it is asked again: 3 minutes.</summary>
    public const int StallSteps = 360;

    /// <summary>Re-asks without progress before the station says it is stuck.</summary>
    public const int MaxReasks = 2;

    /// <summary>The start of a station's note when an order gave up: the Planner Console reads it as stuck.</summary>
    public const string StuckWord = "stuck: ";

    private const ushort NoPart = ushort.MaxValue;

    /// <summary>Server, at the end of an order's terminal step (its state decided): counts the stall, and re-asks or gives up.</summary>
    public static void Look(ConstructWorld world, Construct c, int t, CraftNet net, ref CraftOrder o, ushort owner)
    {
        if (o.Done || o.Cancelled || !c.DefOf(t).IsBuildStation)
            return;
        if (o.Got != o.ReaskGot || o.Sent > 0)
        {
            (o.Reasks, o.GaveUp, o.ReaskGot) = (0, false, o.Got); // (parts come again: a later stall starts afresh)
        }
        if (o.State != CraftState.Queued || o.Asked == 0 || o.Sent > 0)
        {
            o.StallSteps = 0; // (fetching, riding, held for a reason it names: not a silent stall)
            return;
        }
        if (++o.StallSteps % LookEvery != 0)
            return;
        Span<ushort> makers = stackalloc ushort[16];
        var mn = 0;
        var key = Key(world, c, t, net, o, owner, makers, ref mn, out var queued, out var own);
        if (key != o.StallKey)
        {
            o.StallKey = key; // (something moved: its re-asks count on until a part comes, above)
            o.StallSteps = 0;
            return;
        }
        // Only a dead ask counts: no machine on the network holds a line for it (taken off, or given to another order) and nothing comes
        // from a linked network, or a machine it waits on stands stuck (a fault, blocked, no power). An order waiting its turn behind a
        // busy maker's queue, an oven's kits in need order, is never asked again: the first try re-asked those and Works II's frigate
        // fitted 148 against 183 in 2400 s (2026-12-01).
        // (dead: the lines of its kind left on the machines are fewer than every open order of the kind still counts as asked, so some
        // order's lines are gone, and nothing of it waits at a lifter's pick for the station: merge review, a kind other stations also
        // asked must not hide a dead ask, nor a made piece waiting for a busy crane read as one)
        var dead = queued < AskedAll(c, o.What) && !Remote(c, owner, o.Id) && ConstructLogistics.RidingFor(c, owner, o.Id) == 0 && ConstructLifters.AtPicks(world, c, t, ConstructCrafting.KindOf(ref o)) == 0;
        var stuckAt = -1;
        for (var i = 0; i < own && stuckAt < 0; i++) // (its own makers only: a chain's maker blocked a while by a full run is the chain's to heal)
            if (world.StoreOf(c, makers[i]) is { } st && ProductionLines.Raw(world, c, makers[i], st) is LineState.Fault or LineState.Blocked) // (no power stops every machine alike: asking again changes nothing)
                stuckAt = makers[i];
        if (!dead && stuckAt < 0)
        {
            o.StallSteps = 0;
            return;
        }
        if (o.StallSteps < StallSteps || o.GaveUp)
            return;
        o.StallSteps = 0;
        var name = ConstructParts.Get(ConstructCrafting.KindOf(ref o))?.Name ?? "a part";
        if (o.Reasks >= MaxReasks)
        {
            o.GaveUp = true;
            Console.WriteLine($"[stall] body {c.Id}: the {c.DefOf(t).Name} (part {t}) is stuck on {o.Asked} {name}: asked again {o.Reasks} times, nothing came");
            world.CraftChanged(c);
            return;
        }
        o.Reasks++;
        o.Avoid = stuckAt >= 0 ? (ushort)(stuckAt + 1) : (ushort)0;
        var asked = o.Asked;
        var back = TakeBack(world, c, t, net, ref o);
        Console.WriteLine($"[stall] body {c.Id}: the {c.DefOf(t).Name} (part {t}) asks again for {asked} {name} (try {o.Reasks} of {MaxReasks}): "
            + (stuckAt >= 0 ? $"the {c.DefOf(stuckAt).Name} (part {stuckAt}) it waits on stood stuck {StallSteps / 2} s, passed over once" : $"no machine held its order for {StallSteps / 2} s")
            + $"; {back} unstarted taken back");
        o.Asked = 0; // (asked afresh in its next step: StepTerminal's ask)
        o.StallKey = 0;
        world.CraftChanged(c);
    }

    /// <summary>Is part of order <paramref name="id"/> asked of a linked network (linked-logistics.md 4.2)? Allocates nothing.</summary>
    private static bool Remote(Construct c, ushort owner, ushort id)
    {
        var lines = LinkLedger.Lines;
        for (var i = 0; i < lines.Count; i++)
            if (lines[i].CBody == c.Id && lines[i].Owner == owner && lines[i].OwnerId == id && lines[i].State != LinkLineState.Closed)
                return true;
        return false;
    }

    /// <summary>Should an order's re-ask pass over machine <paramref name="m"/>? Once only: when nothing else takes it, it is cleared.</summary>
    public static bool Avoids(in CraftOrder o, int m) => o.Avoid != 0 && o.Avoid - 1 == m;

    /// <summary>
    /// What the order and its chain have made, have riding and have claimed, folded into one number; its makers into <paramref name="makers"/>
    /// (the root's own first). Allocates nothing.
    /// </summary>
    private static uint Key(ConstructWorld world, Construct c, int t, CraftNet net, in CraftOrder o, ushort owner, Span<ushort> makers, ref int mn, out int queued, out int own)
    {
        queued = 0;
        var h = 2166136261u;
        h = (h ^ o.Got) * 16777619u;
        h = (h ^ o.Asked) * 16777619u;
        h = (h ^ (uint)world.Reserve.Held(owner, o.Id)) * 16777619u;
        h = (h ^ (uint)ConstructLogistics.RidingFor(c, owner, o.Id)) * 16777619u;
        for (var i = 0; i < net.MachineN; i++)
        {
            var m = net.Machines[i];
            if (c.Parts[m].Orders is not { Bill: false } q)
                continue;
            for (var k = 0; k < q.Count; k++)
            {
                ref readonly var mo = ref q.Items[k];
                if (mo.Chain != 0 || !Same(mo, o.What))
                    continue;
                h = (h ^ (uint)m ^ (uint)mo.Made << 16 ^ (uint)k << 8) * 16777619u; // (its lines: one made, one going or coming is progress)
                queued += mo.Left;
                if (mn < makers.Length && (mn == 0 || makers[mn - 1] != m))
                    makers[mn++] = (ushort)m;
            }
        }
        own = mn;
        return ConstructLogisticsPlan.StallFold(world, c, t, o.Id, h, makers, ref mn) is var f and not 0 ? f : 1;
    }

    /// <summary>What every open order on the body still counts as asked of machines for this kind. Allocates nothing.</summary>
    private static int AskedAll(Construct c, in WorkOrder what)
    {
        var n = 0;
        for (var p = 0; p < c.PartCount; p++)
            if (c.Parts[p].Craft is { } q)
                for (var k = 0; k < q.Count; k++)
                    if (q.Items[k] is { Done: false, Cancelled: false, Asked: > 0 } oo && Same(oo.What, what))
                        n += oo.Asked;
        return n;
    }

    private static bool Same(in WorkOrder a, in WorkOrder b) => a.Part == b.Part && a.Name == b.Name && (!a.IsPiece || a.Key == b.Key);

    /// <summary>
    /// The order's asks leave its makers: its chained inputs go (their unstarted lines with them), and its own unstarted lines at the
    /// machines, as many as it asked, unless other open orders still count on them. How many pieces' lines went.
    /// </summary>
    private static int TakeBack(ConstructWorld world, Construct c, int t, CraftNet net, ref CraftOrder o)
    {
        ConstructLogisticsPlan.Cancelled(world, c, t, o.Id);
        var left = (int)o.Asked;
        var back = 0;
        for (var i = 0; i < net.MachineN && left > 0; i++)
        {
            var m = net.Machines[i];
            if (c.Parts[m].Orders is not { Bill: false } mq)
                continue;
            var md = c.DefOf(m);
            var idle = md.IsExtruder && !md.IsPanelFormer ? ConstructExtruder.ProductOf(c, m) < 0 // (an Extruder's JobTicks are often 0 mid-piece: the piece on its die says, as Unask reads it)
                : world.StoreOf(c, m) is not { JobTicks: > 0 };
            for (var j = mq.Count - 1; j >= 0 && left > 0; j--)
            {
                ref var mo = ref mq.Items[j];
                if (mo.Chain != 0 || mo.Made != 0 || mo.Count > left || !Same(mo, o.What) || j == 0 && !idle
                    || ConstructCrafting.OthersNeed(c, net, t, o.Id, o.What, mo.Count))
                    continue;
                left -= mo.Count;
                back += mo.Count;
                mq.RemoveAt(j);
                world.OrdersChanged(c);
            }
        }
        return back;
    }

    /// <summary>The first of station <paramref name="t"/>'s orders that gave up, or -1. Allocates nothing.</summary>
    public static int StuckAt(Construct c, int t)
    {
        if (c.Parts[t].Craft is { } q)
            for (var k = 0; k < q.Count; k++)
                if (q.Items[k] is { GaveUp: true, Done: false, Cancelled: false })
                    return k;
        return -1;
    }

    /// <summary>Its station's note for order <paramref name="k"/> that gave up: "stuck: 5 Circuit Board asked again 2 times, nothing came ...".</summary>
    public static string StuckNote(Construct c, int t, int k)
    {
        ref var o = ref c.Parts[t].Craft!.Items[k];
        return $"{StuckWord}{o.What.Count - o.Got} {ConstructParts.Get(ConstructCrafting.KindOf(ref o))?.Name ?? "parts"} asked again {o.Reasks} times, nothing came: look at the machines it was asked of";
    }
}
