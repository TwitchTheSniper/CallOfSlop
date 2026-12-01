using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--rig-check</c> (docs/sandbox/constructs/gathering-and-salvage.md "Rigs"): the dragline, shovel and grab pieces tried headless on
/// the Proving Ground. A Hoist Drum and a Sheave on a mast: the drum's rope runs over the sheave to a Grab Head's eye, reels in and pays
/// out by a Switch, and the grab changes over each time it is set down; a Tub on two Walking Shoes walks forward on a Switch and stops.
/// Nothing is saved. Exit code: the failures.
/// </summary>
public static class RigCheck
{
    private static int _fails;

    public static int Run(string[] args)
    {
        using var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true }; // (Console goes to the log file)
        Console.SetOut(stdout);
        _fails = 0;
        if (Maps.Find("Proving Ground") is not { } map)
        {
            Console.WriteLine("ERROR: no Proving Ground");
            return 1;
        }
        map.RestoreProps();
        World.SetMap(map);
        try
        {
            Hoist();
            Walk();
        }
        catch (Exception e)
        {
            Fail($"threw {e}");
        }
        finally
        {
            map.RestoreProps();
            World.SetMap(Maps.All[0]);
        }
        Console.WriteLine(_fails == 0 ? "\nrig check: done" : $"\nrig check: {_fails} FAILED");
        return _fails;
    }

    private static void Fail(string why)
    {
        _fails++;
        Console.WriteLine($"FAIL: {why}");
    }

    private static int Fit(ConstructWorld w, Construct c, int on, string socket, string part, string by)
    {
        var def = ConstructParts.Need(part);
        var ts = Array.FindIndex(c.DefOf(on).Sockets, s => s.Name == socket);
        var ds = Array.FindIndex(def.Sockets, s => s.Name == by);
        if (ts < 0 || ds < 0 || ConstructBuild.Place(c, on, ts, def, ds, 0, out var g) is { } why)
        {
            Fail($"a {part} doesn't fit on {c.DefOf(on).Name} \"{socket}\" by \"{by}\": {(ts < 0 || ds < 0 ? "no such socket" : ConstructBuild.Place(c, on, ts, def, ds, 0, out _))}");
            return -1;
        }
        var i = ConstructBuild.Attach(w, c, def, g);
        c.Rebuild();
        return i;
    }

    private static void Steps(ConstructWorld w, int ticks, Action? each = null)
    {
        for (var t = 0; t < ticks; t++)
        {
            each?.Invoke();
            w.Step(World.Query, World.TickDt);
        }
    }

    /// <summary>A drum, a sheave on a mast ahead of it, and a grab on its rope: reel in, pay out, set down twice.</summary>
    private static void Hoist()
    {
        var w = new ConstructWorld();
        var q = World.Query;
        if (ConstructBuild.PlaceNew(w, ConstructParts.Need("Foundation"), ConstructWorld.Ground(q, 30, 10), 0) is not { } mast)
        {
            Fail("no Foundation");
            return;
        }
        mast.Anchored = true;
        var drum = Fit(w, mast, 0, "top10", "Hoist Drum", "-y");
        var block = Fit(w, mast, 0, "top13", "Frame Block", "-y");
        var beam = block < 0 ? -1 : Fit(w, mast, block, "+z", "Frame Beam", "end-");
        var post = beam < 0 ? -1 : Fit(w, mast, beam, "y+3", "Frame Block", "-y");
        for (var k = 0; k < 5 && post >= 0; k++)
            post = Fit(w, mast, post, "+y", "Frame Block", "-y");
        var sheave = post < 0 ? -1 : Fit(w, mast, post, "+y", "Sheave", "-y");
        var sw = Fit(w, mast, 0, "top33", "Switch", "-y");
        if (drum < 0 || sheave < 0 || sw < 0)
            return;
        if (ConstructBuild.CanWire(w, mast, sw, drum) is { } wy)
        {
            Fail($"switch to drum: {wy}");
            return;
        }
        w.AddWire(mast, sw, drum);
        mast.Rebuild();
        var lead = mast.LeadOf(drum);
        var leadAt = ConstructRigs.LeadPoint(mast, sheave);
        var hp = ConstructWorld.HitchPoint(mast, drum);
        Console.WriteLine($"hoist: drum {drum}, sheave {sheave}; the drum's lead is part {lead}; its rope hangs from {hp} (the sheave's groove {leadAt}), {ConstructWorld.Ground(q, hp.X, hp.Z).Y:0.00} ground");
        if (lead != sheave || Vector3.Distance(hp, leadAt) > 0.01f)
            Fail("the drum's rope doesn't run over the sheave");
        var ground = ConstructWorld.Ground(q, hp.X, hp.Z);
        if (ConstructBuild.PlaceNew(w, ConstructParts.Need("Grab Head"), ground, 0) is not { } grab)
        {
            Fail("no Grab Head");
            return;
        }
        Steps(w, 30);
        if (w.CanCouple(mast, drum, grab, 0) is { } cw)
        {
            Fail($"the drum doesn't couple to the grab: {cw}");
            return;
        }
        w.Couple(mast, drum, grab, 0);
        Steps(w, 60);
        var states = new List<float> { grab.Parts[0].Out };
        float Eye() => ConstructWorld.HitchPoint(grab, 0).Y - ground.Y;
        // Reel in for 2 s (3 m at 1.5 m/s): the grab lifts.
        var h0 = Eye();
        mast.Parts[sw].State |= 1;
        Steps(w, 120);
        var h1 = Eye();
        var gap = Vector3.Distance(ConstructWorld.HitchPoint(grab, 0), ConstructRigs.LeadPoint(mast, sheave));
        var len = w.Couplings[0].Length;
        states.Add(grab.Parts[0].Out);
        // Off, then pay out until the grab sits on the ground with slack: it changes over (shuts).
        mast.Parts[sw].State &= unchecked((byte)~1);
        Steps(w, 30);
        void PayOut(int ticks)
        {
            Steps(w, ticks, () => mast.Parts[drum].State |= ConstructWorld.WinchPaysOut);
            mast.Parts[drum].State &= unchecked((byte)~ConstructWorld.WinchPaysOut);
        }
        PayOut(150);
        Steps(w, 90);
        var setDown1 = grab.Parts[0].Out;
        // Lift again: it stays shut.
        mast.Parts[sw].State |= 1;
        Steps(w, 120);
        var lifted = grab.Parts[0].Out;
        var liftedTo = Eye();
        mast.Parts[sw].State &= unchecked((byte)~1);
        PayOut(150);
        Steps(w, 90);
        var setDown2 = grab.Parts[0].Out;
        Console.WriteLine($"hoist: eye {h0:0.00} m over the ground, reeled in 2 s: {h1:0.00} m, {gap:0.00} m under the sheave (rope {len:0.00} m); grab out open {states[0]:0}, lifting {states[1]:0}, "
                          + $"set down {setDown1:0}, lifted ({liftedTo:0.00} m) {lifted:0}, set down again {setDown2:0}; rope now {w.Couplings[0].Length:0.00} m");
        if (h1 < h0 + 2f)
            Fail("the drum didn't lift the grab");
        if (MathF.Abs(gap - len) > 0.3f)
            Fail("the rope's length isn't measured from the sheave");
        if (states[0] != -1 || states[1] != -1 || setDown1 != 1 || lifted != 1 || liftedTo < 1f || setDown2 != -1)
            Fail("the grab didn't change over once at each set-down");
    }

    /// <summary>A Tub with a Walking Shoe on each side: on a Switch it walks forward a step a cycle; off, it stops.</summary>
    private static void Walk()
    {
        var w = new ConstructWorld();
        var q = World.Query;
        if (ConstructBuild.PlaceNew(w, ConstructParts.Need("Tub"), ConstructWorld.Ground(q, -30, 10), 0) is not { } tub)
        {
            Fail("no Tub");
            return;
        }
        var left = Fit(w, tub, 0, "-x", "Walking Shoe", "+x");
        var right = Fit(w, tub, 0, "+x", "Walking Shoe", "-x");
        var sw = Fit(w, tub, 0, "top", "Switch", "-y");
        if (left < 0 || right < 0 || sw < 0)
            return;
        foreach (var s in new[] { left, right })
            if (ConstructBuild.CanWire(w, tub, sw, s) is { } wy)
                Fail($"switch to shoe: {wy}");
            else
                w.AddWire(tub, sw, s);
        tub.Rebuild();
        Steps(w, 120);
        var fwd = Vector3.Transform(Vector3.UnitZ, tub.Rot);
        var p0 = tub.WorldCom;
        Steps(w, 120);
        var still = Vector3.Distance(tub.WorldCom, p0);
        var r = tub.DefOf(left).Rig!;
        var cycles = 3;
        tub.Parts[sw].State |= 1;
        float most = 0, shown = 0;
        var start = tub.WorldCom;
        Steps(w, (int)(cycles * r.Cycle * World.TickRate), () =>
        {
            most = MathF.Max(most, tub.Vel.Length());
            shown = MathF.Max(shown, MathF.Abs(tub.Parts[left].Out));
        });
        var walked = Vector3.Dot(tub.WorldCom - start, fwd);
        var up = Vector3.Distance(tub.WorldCom, start) - MathF.Abs(walked);
        tub.Parts[sw].State &= unchecked((byte)~1);
        Steps(w, (int)(r.Cycle * World.TickRate) + 120);
        var p1 = tub.WorldCom;
        Steps(w, 240);
        var after = Vector3.Distance(tub.WorldCom, p1);
        Console.WriteLine($"walk: {tub.Mass:0} kg on 2 shoes (step {r.Step:0.00} m, cycle {r.Cycle:0} s): standing moved {still:0.000} m; {cycles} cycles walked {walked:0.00} m forward "
                          + $"(off line {up:0.00} m, top speed {most:0.00} m/s, shoe output to {shown:0.00}); switched off, then moved {after:0.000} m");
        if (still > 0.02f)
            Fail("a standing dragline crept");
        if (walked < cycles * r.Step * 0.5f || walked > cycles * r.Step * 1.6f)
            Fail("the shoes didn't walk the tub about a step a cycle");
        if (after > 0.05f)
            Fail("it didn't stop when switched off");
    }
}
