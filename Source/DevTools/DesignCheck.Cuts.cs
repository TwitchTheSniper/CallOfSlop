using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

public static partial class DesignCheck
{
    /// <summary>
    /// <c>--design-check NAME --cuts</c>: the service cables at run time (ShipNetworkState.cs, phase B2) on the spawned body: what each part is
    /// fed through; a hit on a branch run (through ConstructWorld.DamagePart, as a round's) cuts it and its room goes dark; a hit on one side
    /// of a doubled trunk leaves everything fed; the cut bits through the wire and a save and back; the splices; and the reach worked out
    /// again allocating nothing.
    /// </summary>
    private static void Cuts(Run run)
    {
        var c = run.Body;
        var world = run.World;
        if (c.NetState is not { } S)
        {
            run.Fail(c.HasDesign ? "the body has no service network" : "not a design body");
            return;
        }
        var net = S.N;
        int fed = 0, data = 0;
        for (var i = 0; i < S.PartLoad.Length; i++)
            (fed, data) = (fed + (S.PartLoad[i] >= 0 ? 1 : 0), data + (S.PartData[i] ? 1 : 0));
        Console.WriteLine($"[cuts] {net.Edges.Count} runs: {net.Edges.Count(e => e.Power)} with power, {net.Edges.Count(e => e.Data)} with data, {net.Edges.Count(e => e.Trunk)} trunk; "
            + $"power from {string.Join(", ", net.PowerSources.Select(n => net.Nodes[n].Label))}, data from {string.Join(", ", net.DataSources.Select(n => net.Nodes[n].Label))}");
        Console.WriteLine($"[cuts] {fed} of {c.PartCount} parts fed through the network ({data} need its data)");
        if (fed == 0)
            run.Fail("no part is fed through the network");
        int Dark()
        {
            var n = 0;
            for (var i = 0; i < c.PartCount; i++)
                if (c.DefOf(i).Lamps.Length > 0 && DesignLightSwitches.Baked(c, i) == Vector3.Zero)
                    n++;
            return n;
        }
        var dark0 = Dark();
        var darkUncut = dark0;
        // The critical loads: the ports and hatches at the ends of the doubled trunks (DesignNetwork.Cables).
        var critical = new bool[net.Nodes.Count];
        foreach (var e in net.Edges)
            if (e.Trunk && e.Power)
                foreach (var n in (ReadOnlySpan<int>)[e.A, e.B])
                    critical[n] |= net.Nodes[n].Kind is NetNodeKind.Port or NetNodeKind.Hatch && S.Powered[n];
        bool CriticalFed()
        {
            for (var n = 0; n < critical.Length; n++)
                if (critical[n] && !S.Powered[n])
                    return false;
            return true;
        }
        // A branch: the run whose cut leaves the most loads unfed, alone (tried on a copy of the bits, put back after); a trunk: a doubled
        // run whose cut leaves every critical load fed.
        int branch = -1, worst = 0, trunk = -1;
        for (var k = 0; k < net.Edges.Count; k++)
        {
            if (!net.Edges[k].Power || net.Edges[k].Class == NetEdgeClass.PortBranch)
                continue;
            S.EdgeCut[k] = ShipNetworkState.CutPower;
            ShipNetworkState.Recompute(c);
            if (S.LoadsOff > worst)
                (worst, branch) = (S.LoadsOff, k);
            if (net.Edges[k].Trunk && trunk < 0 && CriticalFed())
                trunk = k;
            S.EdgeCut[k] = 0;
        }
        ShipNetworkState.Recompute(c);
        Vector3 Mid(int k)
        {
            var e = net.Edges[k];
            var (a, b) = (net.Nodes[e.A], net.Nodes[e.B]);
            var m = new Vector3((float)(a.X + b.X) / 2, (float)(a.Y + b.Y) / 2, (float)(a.Z + b.Z) / 2);
            return c.Pos + Vector3.Transform(m, c.Rot);
        }
        void Shoot(int k)
        {
            // (a round's hit, as ConstructBores lays it: the damage where it landed, on the part it struck, here the first floor)
            var part = 0;
            for (var i = 0; i < c.PartCount; i++)
                if (DesignParts.PlainForSplice(c.DefOf(i)))
                {
                    part = i;
                    break;
                }
            world.DamageAt = Mid(k);
            world.DamagePart(c, part, 40, out _, raw: true);
            world.DamageAt = null;
            // (what the hit itself broke, with no cable cut: the lamps it took are the damage's, not the network's)
            var cutNow = (byte[])c.NetState!.EdgeCut.Clone();
            Array.Clear(c.NetState.EdgeCut);
            ShipNetworkState.Recompute(c);
            darkUncut = Dark();
            cutNow.CopyTo(c.NetState.EdgeCut, 0);
            ShipNetworkState.Recompute(c);
        }
        if (trunk >= 0)
        {
            Shoot(trunk);
            Console.WriteLine($"[cuts] a hit on the trunk at FR {ShipNetworkState.FrameOf(S, trunk):0} ({DesignNetwork.Name(net.Edges[trunk].Class)}): {S.Cuts} cut, {S.LoadsOff} loads off; alarm \"{S.Alarm}\"");
            if (S.EdgeCut[trunk] == 0)
                run.Fail("the hit on the trunk cut nothing");
            if (!CriticalFed())
                run.Fail("one side of a doubled trunk cut left a critical load unfed");
            for (var k = 0; k < net.Edges.Count; k++)
                ShipNetworkState.Splice(c, k); // (the hit may have cut runs beside it too)
        }
        else
            Console.WriteLine($"[cuts] no doubled trunk run whose cut leaves the {critical.Count(x => x)} critical loads fed (no second way round)");
        if (branch < 0)
        {
            run.Fail("no run whose cut leaves anything unfed");
            return;
        }
        Shoot(branch);
        var dark1 = Dark();
        var offParts = 0;
        for (var i = 0; i < c.PartCount; i++)
            offParts += c.Parts[i].NetCut ? 1 : 0;
        Console.WriteLine($"[cuts] a hit on the {DesignNetwork.Name(net.Edges[branch].Class)} at FR {ShipNetworkState.FrameOf(S, branch):0}: {S.Cuts} run(s) cut, {S.LoadsOff} loads and {offParts} parts off, lamps dark {dark0} -> {dark1}; alarm \"{S.Alarm}\"");
        if (S.EdgeCut[branch] == 0 || offParts == 0)
            run.Fail("the hit on the branch cut nothing off");
        // The wire: a client's copy reads the server's bits.
        var pw = new PacketWriter(512);
        S.NetDirty = true;
        if (!ShipNetworkState.Write(pw, c))
            run.Fail("nothing written for a changed network");
        else
        {
            var bits = (byte[])S.EdgeCut.Clone();
            Array.Clear(S.EdgeCut);
            ShipNetworkState.Recompute(c);
            var r = new PacketReader(pw.Span[1..]);
            ConstructNet.Read(ref r, world, 0);
            Console.WriteLine($"[cuts] the wire: {pw.Span.Length} bytes; read back {(bits.AsSpan().SequenceEqual(S.EdgeCut) ? "the same" : "DIFFERENT")}, {S.LoadsOff} loads off");
            if (!bits.AsSpan().SequenceEqual(S.EdgeCut))
                run.Fail("the wire's bits differ from the server's");
        }
        // A save: the bits back through a rebuild.
        var saved = ShipNetworkState.SaveBytes(c);
        var before = (byte[])S.EdgeCut.Clone();
        Array.Clear(S.EdgeCut);
        ShipNetworkState.Load(c, saved ?? []);
        Console.WriteLine($"[cuts] a save: {saved?.Length ?? 0} bytes; loaded {(before.AsSpan().SequenceEqual(c.NetState!.EdgeCut) ? "the same" : "DIFFERENT")}");
        if (saved == null || !before.AsSpan().SequenceEqual(c.NetState!.EdgeCut))
            run.Fail("the cut bits didn't come back from a save");
        // The reach again, allocating nothing.
        ShipNetworkState.Recompute(c);
        var a0 = GC.GetAllocatedBytesForCurrentThread();
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        for (var k = 0; k < 1000; k++)
            ShipNetworkState.Recompute(c);
        var us = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        var bytes = GC.GetAllocatedBytesForCurrentThread() - a0;
        Console.WriteLine($"[cuts] working the reach out again: {us:0.000} us each, {bytes} bytes over 1000");
        if (bytes > 0)
            run.Fail("working the reach out allocates");
        // Spliced: everything fed again.
        for (var k = 0; k < net.Edges.Count; k++)
            ShipNetworkState.Splice(c, k);
        Console.WriteLine($"[cuts] spliced: {S.Cuts} cut, {S.LoadsOff} loads off, lamps dark {Dark()} (the hits' own damage, no cable cut: {darkUncut}; before the hits {dark0})");
        if (S.Cuts != 0 || S.LoadsOff != 0 || Dark() != darkUncut)
            run.Fail("the splices didn't feed everything again");
    }
}
