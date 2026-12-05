using System.Numerics;

namespace CallOfSlop;

public sealed partial class StationJob
{
    public readonly bool[] ArmTidy = new bool[ConstructStation.MaxArms]; // each rover's trip is a tidy move on a storage pad (its pad in ArmPad, its kind in ArmDef; ConstructStationTidy.cs)
    internal readonly bool[] TidyLast = new bool[ConstructStation.MaxArms]; // ...it has just set a tidied piece down (it looks for the next move before it drives home)
    internal readonly int[] TidyHad = new int[ConstructStation.MaxArms]; // ...how many of its kind the pad held when it set out (another take meanwhile: no move)
    internal double TidyNext; // when the station's next tidy look may be (ConstructConveyor.Clock)
}

/// <summary>
/// Idle rovers tidy the station's storage pads (Sean, 2026-12-01: "idle arms that are sitting at their station, if no piece is being
/// built, should be allowed to move pieces around storage pads to better utilize the space available"). When a station's rover has
/// nothing it can fit now (the look found no step any rover could take), it may carry one piece at a time on one of the station's own pick pads whose
/// role is storage (<see cref="ConstructPads.IsOutput"/>: a production output pad's layout is its line's), the move
/// <see cref="ConstructRackPack.TidyMove"/> gives: stacks merged, columns narrowed, columns closed up towards the pad's fill corner.
/// <list type="bullet">
/// <item>Real work first: a tidying rover counts as free to <see cref="Assign"/>, which takes it off its tidy at once; the piece moves in
/// the pad's store only when the rover sets it down, so a tidy cut short leaves the pad as it was.</item>
/// <item>Never a piece the station wants: a kind its build still has steps of is left where it lies, as is a pad a rover is taking a
/// piece off for the build (or tidying already).</item>
/// <item>Bounded: a look at most every <see cref="TidyEvery"/> ticks, one move begun a look, one pass over the pads' kinds.</item>
/// </list>
/// Server; the trip goes on the wire as any rover's (WriteArms: its pad and kind, with no step), and every peer hides the piece it carries
/// by working the same move out from the pad's store (<see cref="TidyHeld"/>).
/// </summary>
public static partial class ConstructStation
{
    public const int TidyEvery = 2 * World.TickRate; // ticks between a station's looks for a tidy move

    /// <summary>Is rover <paramref name="a"/> free for a build step: idle, driving home, or tidying (a tidy yields at once)?</summary>
    internal static bool FreeForStep(StationJob j, int a) => j.ArmStep[a] < 0 && (j.ArmTicks[a] == 0 || j.Rov[a].Home || j.ArmTidy[a]);

    /// <summary>
    /// Server: a look for a tidy move, at most every <see cref="TidyEvery"/> ticks, when it is called (after a look that found no step any rover can take
    /// now, or with no build on): the first rover standing idle takes one. True when a trip began.
    /// </summary>
    private static bool TidyLook(ConstructWorld world, Construct c, int t, StationJob j, ReadOnlySpan<StationDock> docks, int n)
    {
        if (ConstructConveyor.Clock < j.TidyNext)
            return false; // (timed on the clock, not counted in ticks: a station with no build on is stepped only while it is open)
        j.TidyNext = ConstructConveyor.Clock + TidyEvery / (double)World.TickRate;
        if (!AnyStoragePad(world, c, t) || !ConstructRecycler.Powered(world, c, t))
            return false; // (no own pad is storage with pieces on it: nothing to tidy, and no rover is looked at)
        for (var a = 0; a < n; a++)
        {
            if (j.ArmTicks[a] != 0 || j.ArmStep[a] >= 0)
                continue;
            if (TidyOne(world, c, t, j, docks, n, a))
                return true;
        }
        return false;
    }

    /// <summary>Has station <paramref name="t"/> an own pick pad whose role is storage, with pieces on it?</summary>
    private static bool AnyStoragePad(ConstructWorld world, Construct c, int t)
    {
        Span<ushort> pads = stackalloc ushort[MaxOwnPads];
        var np = OwnPads(c, t, pads);
        for (var p = 0; p < np; p++)
            if (world.StoreOf(c, pads[p]) is { ItemCount: > 1 } && !ConstructPads.IsOutput(c, pads[p]))
                return true;
        return false;
    }

    /// <summary>Does the station's build still want kind <paramref name="def"/> (a step of it not yet fitted)?</summary>
    private static bool TidyWanted(StationJob j, ushort def)
    {
        if (j.State != StationState.Building)
            return false;
        for (var i = 0; i < j.KindDef.Length && i < j.KindNeed.Length && i < j.KindFit.Length; i++)
            if (j.KindDef[i] == def && j.KindFit[i] < j.KindNeed[i])
                return true;
        return false;
    }

    /// <summary>Is any rover on a trip off or onto pad <paramref name="pad"/> (a build piece or a tidy)?</summary>
    private static bool PadBusy(StationJob j, int pad)
    {
        for (var a = 0; a < MaxArms; a++)
            if (j.ArmTicks[a] > 0 && j.ArmPad[a] == pad && !j.Rov[a].Home)
                return true;
        return false;
    }

    /// <summary>Server: rover <paramref name="a"/> (idle) begins a tidy move on one of the station's storage pads, if any is to make. True when it began.</summary>
    private static bool TidyOne(ConstructWorld world, Construct c, int t, StationJob j, ReadOnlySpan<StationDock> docks, int n, int a)
    {
        var rc = StationRovers.Classes[docks[a].Cls];
        var kg = MathF.Min(rc.Kg, LiftKg(c, t));
        Span<ushort> pads = stackalloc ushort[MaxOwnPads];
        var np = OwnPads(c, t, pads);
        var g = GroundOf(c, t, j);
        var blocked = 0;
        for (var p = 0; p < np; p++)
        {
            int pad = pads[p];
            if (ConstructPads.IsOutput(c, pad) || PadBusy(j, pad) || world.StoreOf(c, pad) is not { ItemCount: > 0 } st)
                continue;
            var rd = ConstructPads.RackDef(c, pad);
            ConstructRackPack.Ensure(rd, st);
            for (var k = 0; k < st.KindN; k++)
            {
                if (st.KindCount![k] <= 0 || ConstructParts.Get(st.KindDef![k]) is not { } d || d.Mass > kg || TidyWanted(j, (ushort)d.Id))
                    continue;
                if (!ConstructRackPack.TidyMove(rd, st, d, out var m) || !ConstructRackPack.TidyTo(rd, st, d, out var toO))
                    continue;
                var from = TidyPoint(c, t, pad, rd, d, ConstructRackPack.Origin(rd, st.Slabs![m.FromSlab], d, m.FromLane, st.SlabLanes![m.FromSlab * ConstructRackPack.MaxLanes + m.FromLane] - 1));
                var to = TidyPoint(c, t, pad, rd, d, toO);
                if (!StationRovers.Reaches(rc, StationRovers.StandFor(g, rc, from), from) || !Lifts(rc, g, from, to))
                    continue;
                Freeform.PartWorld(c, pad, out _, out var prot);
                var turn = Quaternion.Normalize(Quaternion.Conjugate(BayRot(c, t)) * prot * ConstructRackPack.Turn(rd, d));
                var planned = Plan(world, c, t, j, docks, n, a, from, to, d, g, turn);
                if (planned == PlanBlocked && ++blocked >= BlockedLooks)
                    return false;
                if (planned != PlanOk)
                    continue;
                Begin(world, c, j, a, -1, (ushort)d.Id, (ushort)pad);
                j.ArmTidy[a] = true;
                j.TidyHad[a] = st.KindCount[k];
                j.Rov[a].Turn = turn;
                return true;
            }
        }
        return false;
    }

    /// <summary>A piece's top middle (bay frame) on pad <paramref name="pad"/>, its origin <paramref name="o"/> in the pad's frame: where the hook takes or sets it.</summary>
    private static Vector3 TidyPoint(Construct c, int t, int pad, ConstructPartDef rd, ConstructPartDef d, Vector3 o)
    {
        Vector3 plo = ConstructRackPack.Lo(rd, d), phi = ConstructRackPack.Hi(rd, d); // (its box as it lies or stands there, turned: a toast rack's piece's top is its middle side, ConstructRackPack.StandTurn)
        var top = o + new Vector3((plo.X + phi.X) * 0.5f, phi.Y, (plo.Z + phi.Z) * 0.5f);
        Bay(c, t, out var floor, out var rot, out _);
        Freeform.PartWorld(c, pad, out var pos, out var prot);
        return Vector3.Transform(pos + Vector3.Transform(top, prot) - floor, Quaternion.Conjugate(rot));
    }

    /// <summary>Server: rover <paramref name="a"/> sets its tidied piece down: the move made in the pad's store.</summary>
    private static void TidyDone(ConstructWorld world, Construct c, int t, StationJob j, int a)
    {
        int pad = j.ArmPad[a];
        var def = j.ArmDef[a];
        (j.ArmTidy[a], j.ArmPad[a], j.ArmDef[a]) = (false, None, None);
        j.TidyLast[a] = true;
        world.StationChanged(c);
        if (pad >= c.PartCount || world.StoreOf(c, pad) is not { } st || ConstructParts.Get(def) is not { } d)
            return;
        if (st.KindIndex(d.Id) is not (var ki and >= 0) || st.KindCount![ki] != j.TidyHad[a])
            return; // (pieces of its kind came or went while it carried one: the move it set out on may not be the one now, so none)
        var rd = ConstructPads.RackDef(c, pad);
        ConstructRackPack.Ensure(rd, st);
        if (ConstructRackPack.Tidy(rd, st, d))
        {
            world.StoreTidied(st);
            Console.WriteLine($"[station] body {c.Id} part {t}: rover {a + 1} tidied a {d.Name} on its storage pad (part {pad}): {st.SlabN} columns");
        }
    }

    /// <summary>
    /// Either peer: the stack whose top piece a rover is tidying off pad <paramref name="pad"/> at <paramref name="now"/> (gripped, not
    /// yet set down); false when none. The pad doesn't draw it while it is carried.
    /// </summary>
    public static bool TidyHeld(Construct c, int pad, CStore st, ConstructPartDef rd, double now, out int slab, out int lane)
    {
        slab = lane = -1;
        Note(c);
        for (var k = 0; k < c.StationPadN; k++)
        {
            if (c.StationPadPairs[2 * k + 1] != pad || c.StationPadPairs[2 * k] is var t && t >= c.PartCount || c.Parts[t].Station is not { } j)
                continue;
            for (var a = 0; a < MaxArms; a++)
            {
                if (!j.ArmTidy[a] || j.ArmPad[a] != pad || j.ArmTicks[a] == 0)
                    continue;
                var u = now - j.ArmStart[a];
                if (u >= j.Rov[a].GripT && u < j.Rov[a].FitT && ConstructParts.Get(j.ArmDef[a]) is { } d)
                    return ConstructRackPack.TidyFrom(rd, st, d, out slab, out lane);
            }
        }
        return false;
    }
}

public sealed partial class ConstructWorld
{
    /// <summary>Server: a pad's columns changed in place by a tidy (no piece came or went): sent on as any store change.</summary>
    public void StoreTidied(CStore st) => Changed(st);
}
