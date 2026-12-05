using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// A Ship Designer ship's heat (Sean, 2026-12-02: the heat rule of the modular reactor page, on designer ships first). Its reactors
/// make a megawatt of heat for each megawatt of power, and each drive bell of a meganewton or more half a megawatt for each
/// meganewton it pushes (smaller bells and RCS nozzles make none). Hull Radiators shed a quarter megawatt a square metre, twice that
/// in full air; a ship with none sheds a tenth of its reactors' rated heat and a quarter of its drives' by itself. What isn't shed
/// goes into the loop's store, 2 MJ for each piece on it (sources and radiators); once the store passes nine tenths full every
/// source is cut towards what the radiators shed, all of it when full (<see cref="Construct.HeatShare"/>). The body is one loop.
/// Only a body with a design element on it has heat: the Zero Day frigate and hand-built ships are untouched.
/// </summary>
public sealed partial class Construct
{
    public bool HeatOn; // a design's body with a heat source on it (ConstructShipHeat.Build, both peers)
    public float HeatStore; // MJ in the loop's store (server; a client's from the pose)
    public float HeatCap; // MJ the store holds: 2 a piece on the loop
    public float HeatShare = 1; // what every heat source may give, of what it is asked (the server's; a client's from the pose)
    public float RadiatorArea; // m2 of working Hull Radiator fin
    public float HeatRated; // MW the radiators' absence leaves shed by the sources themselves: a tenth of the reactors', a quarter of the drives'
    public float HeatWantMj, HeatMadeMj; // since the last heat step: what the sources were asked for, and what they made at the share
    public float HeatShed; // MW the loop shed at the last step (the readout's)
}

public static class ConstructShipHeat
{
    /// <summary>A bell pushing at least this (N) makes heat; MW of heat for each newton it pushes.</summary>
    public const float HotBell = 1e6f, DriveMwPerN = 0.5e-6f;

    /// <summary>MW a Hull Radiator's square metre sheds in vacuum (twice in full air); MJ the store holds per piece on the loop.</summary>
    public const float RadiatorMwPerM2 = 0.25f, StoreMjPerPiece = 2f;

    /// <summary>With no radiator, the share of their rated heat reactors and drives shed by themselves.</summary>
    public const float ReactorSelfShed = 0.1f, DriveSelfShed = 0.25f;

    /// <summary>m2 a designer-drawn Radiator piece sheds as, on a body saved before it became the Hull Radiator part (ShipFittingParts.RadiatorArea).</summary>
    public const float OldRadiatorArea = 31f;

    /// <summary>The store's fill from which the sources are cut (all the way to the shed at full).</summary>
    public const float CutFrom = 0.9f;

    /// <summary>m from the nearest Reactor Exchanger a Hull Radiator sheds without a Coolant Pump aboard (the page: 20 m of pipe).</summary>
    public const float PumpReach = 20f;

    /// <summary>Exchangers the pump rule measures from at most: every piece of every stack a body may hold, so none is ever left out.</summary>
    private const int MaxExchangers = Construct.MaxStacks * ConstructReactor.MaxPieces;

    private static bool Within(Vector3 at, ReadOnlySpan<Vector3> near)
    {
        foreach (var e in near)
            if (Vector3.DistanceSquared(at, e) <= PumpReach * PumpReach)
                return true;
        return false;
    }

    /// <summary>Is a Hull Radiator too far from every exchanger to shed (and no Coolant Pump aboard)? For its look line.</summary>
    public static bool Unpumped(Construct c, int part)
    {
        if (c.StackCount == 0 || part >= c.PartCount || c.Parts[part].D.RadiatorArea <= 0)
            return false;
        var at = c.ToRest(c.Parts[part].Seg, c.Parts[part].Pos);
        var any = false;
        for (var i = 0; i < c.PartCount; i++)
        {
            ref var p = ref c.Parts[i];
            if (p.D.ReactorKind == ReactorPiece.Pump && p.Working)
                return false;
            if (p.D.ReactorKind == ReactorPiece.Exchanger && p.Working)
            {
                any = true;
                if (Vector3.DistanceSquared(at, c.ToRest(p.Seg, p.Pos)) <= PumpReach * PumpReach)
                    return false;
            }
        }
        return any;
    }

    /// <summary>At a rebuild (after HasDesign): its radiators, its rated heat and its store.</summary>
    public static void Build(Construct c)
    {
        c.HeatOn = false;
        c.RadiatorArea = 0;
        c.HeatRated = 0;
        if (!c.HasDesign && c.StackCount == 0)
        {
            c.HeatStore = 0;
            c.HeatShare = 1;
            return;
        }
        var pieces = 0;
        var old = 0;
        var real = 0;
        var oldArea = 0f;
        var reactors = 0f;
        var drives = 0f;
        var sinkMj = 0f;
        for (var k = 0; k < c.StackCount; k++)
            if (c.Stacks[k].OnLoop)
            {
                // A reactor stack with an exchanger is on the loop on any body: 1 MW of heat per MW it gives (ConstructReactor.cs).
                pieces += c.Stacks[k].PlantPieces; // (a plant's head: every stack steam pipes join to it)
                reactors += c.Stacks[k].Rated;
                sinkMj += c.Stacks[k].Sink * ConstructReactor.HeatSinkSeconds; // (a Heat Sink holds 90 s of its rating)
            }
        // A reactor's exchangers pump its loop only so far (the page's outboard pod): a radiator further than PumpReach from every one
        // of them sheds only with a working Coolant Pump in a stack aboard.
        Span<Vector3> near = stackalloc Vector3[MaxExchangers];
        var exchangers = 0;
        var pumped = false;
        if (c.StackCount > 0)
            for (var i = 0; i < c.PartCount; i++)
            {
                ref var p = ref c.Parts[i];
                if (p.D.ReactorKind == ReactorPiece.Pump && p.Working)
                    pumped = true;
                else if (p.D.ReactorKind == ReactorPiece.Exchanger && p.Working && exchangers < MaxExchangers)
                    near[exchangers++] = c.ToRest(p.Seg, p.Pos);
            }
        for (var i = 0; i < c.PartCount; i++)
        {
            ref var p = ref c.Parts[i];
            var d = p.D;
            if (!c.HasDesign && d.RadiatorArea <= 0)
                continue; // (a body with no design element: its stacks and radiators only; its plants and bells make no heat)
            if (d.RadiatorArea > 0)
            {
                pieces++;
                real++;
                if (p.Working && (pumped || exchangers == 0 || Within(c.ToRest(p.Seg, p.Pos), near[..exchangers])))
                    c.RadiatorArea += d.RadiatorArea;
            }
            else if (DesignParts.IsOldRadiator(d))
            {
                old++; // (a Radiator piece's element: the pad under a Hull Radiator, or a whole designer-drawn fin on a body saved before the part)
                if (p.Working)
                    oldArea += OldRadiatorArea;
            }
            else if (d.Role == PartRole.Generator && d.PlantShaft <= 0 && d.PlantRate > 0)
            {
                pieces++;
                reactors += d.PlantRate / 1000f;
            }
            else if (d.ThrustForce >= HotBell)
            {
                pieces++;
                drives += d.ThrustForce * DriveMwPerN;
            }
        }
        if (real == 0)
        {
            // A body saved before the Hull Radiator part: its drawn fins shed as the part does (with real ones aboard, these are their pads).
            c.RadiatorArea = oldArea;
            pieces += old;
        }
        c.HeatOn = reactors + drives > 0;
        c.HeatRated = reactors * ReactorSelfShed + drives * DriveSelfShed;
        c.HeatCap = pieces * StoreMjPerPiece + sinkMj;
        c.HeatStore = Math.Clamp(c.HeatStore, 0, c.HeatCap);
        if (!c.HeatOn)
            c.HeatShare = 1;
    }

    /// <summary>A drive's push this step (N): its heat is counted, and the share it may give returned (1 for any bell that makes none).</summary>
    public static float DriveShare(Construct c, ConstructPartDef d, float push, float dt)
    {
        if (!c.HeatOn || d.ThrustForce < HotBell || push <= 0)
            return 1f;
        var mj = push * DriveMwPerN * dt;
        if (c.HeatWantMj < 1e6f) // (a peer that never steps the loop doesn't grow it for ever)
        {
            c.HeatWantMj += mj;
            c.HeatMadeMj += mj * c.HeatShare;
        }
        return c.HeatShare;
    }

    /// <summary>A reactor asked for <paramref name="want"/> of its rate this step: its heat is counted and the share it may run at returned.</summary>
    public static float PlantWant(Construct c, ConstructPartDef d, float want, float dt) => PlantWant(c, d.PlantRate, want, dt);

    /// <summary>As the reactor's, for a plant of <paramref name="rateKw"/> (a reactor stack's rating).</summary>
    public static float PlantWant(Construct c, float rateKw, float want, float dt)
    {
        if (!c.HeatOn || want <= 0)
            return want;
        if (c.HeatWantMj < 1e6f)
            c.HeatWantMj += want * rateKw / 1000f * dt;
        return MathF.Min(want, c.HeatShare);
    }

    /// <summary>A reactor's output this step (kW): its heat into the loop.</summary>
    public static void PlantMade(Construct c, float kw, float dt)
    {
        if (c.HeatOn && c.HeatMadeMj < 1e6f)
            c.HeatMadeMj += kw / 1000f * dt;
    }

    /// <summary>MW the loop sheds now: its radiators (twice in full air), or the sources themselves with none.</summary>
    public static float Shed(Construct c) =>
        c.RadiatorArea > 0 ? c.RadiatorArea * RadiatorMwPerM2 * (1 + Math.Clamp(ConstructAir.DragShare(c.Pos), 0, 1)) : c.HeatRated;

    /// <summary>One power step (server): what was made goes into the store, the radiators take theirs out, and the share follows the fill.</summary>
    public static void Step(Construct c, float dt)
    {
        if (!c.HeatOn)
            return;
        var shed = Shed(c);
        c.HeatShed = shed;
        var want = c.HeatWantMj;
        c.HeatStore = Math.Clamp(c.HeatStore + c.HeatMadeMj - shed * dt, 0, c.HeatCap);
        c.HeatWantMj = c.HeatMadeMj = 0;
        var fill = c.HeatCap > 0 ? c.HeatStore / c.HeatCap : 1f;
        if (fill <= CutFrom || want <= 0)
        {
            c.HeatShare = 1;
            return;
        }
        var balance = Math.Clamp(shed * dt / want, 0, 1); // (the share at which the sources make what is shed)
        var t = Math.Clamp((fill - CutFrom) / (1 - CutFrom), 0, 1);
        c.HeatShare = 1 + (balance - 1) * t;
    }

    /// <summary>The store's fill, 0 to 1 (the readouts').</summary>
    public static float Fill(Construct c) => c.HeatCap > 0 ? Math.Clamp(c.HeatStore / c.HeatCap, 0, 1) : 0;

    /// <summary>The seat's line while the loop is cutting its sources, or null: "HOT: output 86%".</summary>
    public static string? HotLine(Construct c) => c.HeatOn && c.HeatShare < 0.995f ? $"HOT: output {c.HeatShare * 100:0}%" : null;
}
