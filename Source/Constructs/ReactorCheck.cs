using System.Globalization;
using System.Numerics;
using System.Text;
using CallOfSlop.VehicleKit;

namespace CallOfSlop;

/// <summary>
/// <c>--reactor-check [--size S|M|L] [--seconds N]</c>: modular reactor stacks (ConstructReactor.cs) built headless on a Works Floor
/// Slab, with a Fuel Tank piped to the injector, and run against a load of the stack's rating: a turbine stack with an exchanger and a
/// Hull Radiator, the same with no radiator (its heat store fills and cuts it), one on a Direct Converter, one with no exchanger (a
/// tenth), one with an open core end and one with no injector (neither lights). Prints each stack's sums and every few seconds what it
/// gives, its fuel and its heat; then a joined client's look line. Bounded game time (default 30 s a stack). Exit code: the failures.
/// </summary>
public static class ReactorCheck
{
    /// <summary>A stack in a case: its pieces from the one on the deck, the slab socket it stands on and its own socket there.</summary>
    private sealed record Stack(string[] Pieces, string Socket = "t30", string By = "bottom");

    /// <summary>Where a case's Hull Radiators go: on the slab behind the stacks, none, on the exchanger's side mounts, or on a slab past the pump's reach.</summary>
    private enum Rads { Near, None, Wings, Far }

    /// <summary>A case: its stacks, its steam pipes (stack, piece) to (stack, piece), its radiators and what the rule says.</summary>
    private sealed record Case(string Name, Stack[] Stacks, Rads Radiators, Func<CStack, Construct, float[], string?> Expect, (int S, int P, int T, int Q)[]? Steam = null, bool Drive = false,
        Action<Construct, int>? Tick = null, float Fuel = 1, float Draw = 1, string? Extra = null, string ExtraBy = "deck", bool ShaftToExtra = false, int ExtraOn = 1, string ExtraSocket = "t55");

    /// <summary>The run add-ons' cases' notes (a tick hook's findings, read by its Expect).</summary>
    private static float _capFull;

    private static readonly string[] Plain = ["End Dome", "Core Segment", "Reactor Injector", "Turbine Section", "Alternator Section", "Reactor Exchanger"];
    public static int Cli(string[] args)
    {
        var ci = CultureInfo.InvariantCulture;
        string? Arg(string n) => args.SkipWhile(a => !a.Equals(n, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        var size = (Arg("--size") ?? "S").ToUpperInvariant();
        if (args.Any(a => a.Equals("--damage", StringComparison.OrdinalIgnoreCase)))
            return Damage(size);
        var seconds = int.TryParse(Arg("--seconds"), out var s) ? s : 30;
        var d = size switch { "M" => 1.5f, "L" => 2.4f, _ => 1.0f };
        var core = ConstructReactor.CoreMwPerM3 * d * d * d;
        var fails = 0;
        void Say(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
            fails += ok ? 0 : 1;
        }
        // Each stack from its back: a dome, a core, then the pieces welded on in front of each other.
        string? Full(CStack st, float want, float[] outs) =>
            MathF.Abs(st.Rated - want) > 0.02f * want ? $"rated {st.Rated:0.##} MW, not {want:0.##}" : outs[^1] < 0.95f * want * 1000 ? $"gives {outs[^1] / 1000:0.##} MW at the end" : null;
        Case[] cases =
        [
            new("turbine, exchanger, radiator", [new(Plain)], Rads.Near, (st, c, outs) => Full(st, core, outs)),
            new("turbine, exchanger, no radiator", [new(Plain)], Rads.None,
                (st, c, outs) => c.HeatShare > 0.5f ? $"its heat never cut it (share {c.HeatShare:0.##})" : null),
            new("direct converter", [new(["End Dome", "Core Segment", "Reactor Injector", "Direct Converter", "Reactor Exchanger"])], Rads.Near,
                (st, c, outs) => MathF.Abs(st.Rated - 0.65f * core) > 0.02f * core ? $"rated {st.Rated:0.##} MW, not {0.65f * core:0.##}" : outs[0] < 0.9f * st.Rated * 1000 ? $"follows slowly: {outs[0] / 1000:0.##} MW after a second" : null),
            new("no exchanger", [new(["End Dome", "Core Segment", "Reactor Injector", "Turbine Section", "Alternator Section"])], Rads.None,
                (st, c, outs) => MathF.Abs(st.Rated - 0.1f * core) > 0.01f * core ? $"rated {st.Rated:0.##} MW, not a tenth ({0.1f * core:0.##})" : null),
            new("open core end", [new(["Core Segment", "Reactor Injector", "Turbine Section", "Alternator Section", "Reactor Exchanger"])], Rads.None,
                (st, c, outs) => st.Why != 3 || outs[^1] > 0 ? $"why {st.Why}, gives {outs[^1]:0} kW" : null),
            new("no injector", [new(["End Dome", "Core Segment", "Turbine Section", "Alternator Section", "Reactor Exchanger"])], Rads.None,
                (st, c, outs) => st.Why != 1 || outs[^1] > 0 ? $"why {st.Why}, gives {outs[^1]:0} kW" : null),
            // The page's layouts. B, twin loop: two cores and one turbine pair, the spare core's steam piped to a second leg (a tenth lost).
            new("twin loop", [new(["End Dome", "Core Segment", "Reactor Injector", "Core Segment", "Turbine Section", "Alternator Section", "Reactor Exchanger"]),
                    new(["Turbine Section", "Alternator Section", "Reactor Exchanger"], "t00")], Rads.Near,
                (st, c, outs) => Full(st, 1.9f * core, outs), [(0, 3, 1, 0)]),
            // C, cluster: two core stacks with no turners, both piped into one turbine stack's Steam in.
            new("cluster", [new(["End Dome", "Core Segment", "Reactor Injector", "Reactor Exchanger"]), new(["End Dome", "Core Segment", "Reactor Injector", "Reactor Exchanger"], "t00"),
                    new(["Turbine Section", "Alternator Section", "Turbine Section", "Alternator Section"], "t60")], Rads.Near,
                (st, c, outs) => Full(st, 1.8f * core, outs), [(0, 1, 2, 0), (1, 1, 2, 0)]),
            // D, tower: the stack stood on its dome's foot.
            new("tower", [new(Plain, By: "foot")], Rads.Near, (st, c, outs) => Full(st, core, outs)),
            // E, outboard pod: radiators on the exchanger's side mounts.
            new("pod wings", [new(Plain)], Rads.Wings, (st, c, outs) => Full(st, core, outs)),
            // ...its radiators past the pump's reach: with no Coolant Pump they shed nothing, with one they do.
            new("far radiators, no pump", [new(Plain)], Rads.Far,
                (st, c, outs) => c.RadiatorArea > 0 ? $"{c.RadiatorArea:0} m2 sheds though over {ConstructShipHeat.PumpReach:0} m off" : c.HeatShare > 0.5f ? $"its heat never cut it (share {c.HeatShare:0.##})" : null),
            new("far radiators, pump", [new(["End Dome", "Core Segment", "Reactor Injector", "Turbine Section", "Alternator Section", "Coolant Pump", "Reactor Exchanger"])], Rads.Far,
                (st, c, outs) => c.RadiatorArea <= 0 ? "its radiators shed nothing with a pump" : Full(st, core, outs)),
            // The run add-ons. A Confinement Sleeve: 30% more heat, which a second turbine pair turns, less its 5% draw (its exchangers first: an L stack this long puts its far end past the pump's reach).
            new("confinement sleeve", [new(["End Dome", "Core Segment", "Reactor Injector", "Confinement Sleeve", "Reactor Exchanger", "Reactor Exchanger", "Turbine Section", "Alternator Section", "Turbine Section", "Alternator Section"])], Rads.Near,
                (st, c, outs) => MathF.Abs(st.Make - 1.3f * core) > 0.01f * core ? $"makes {st.Make:0.##} MW, not {1.3f * core:0.##}" : Full(st, 1.3f * core * (1 - ConstructReactor.SleeveDraw), outs)),
            // A Governor at Economy: 80% of its output, 70% of the fuel for the output it would give.
            new("governor at economy", [new(["End Dome", "Core Segment", "Reactor Injector", "Governor", "Turbine Section", "Alternator Section", "Reactor Exchanger"])], Rads.Near,
                (st, c, outs) => outs[^1] < 0.79f * core * 1000 || outs[^1] > 0.81f * core * 1000 ? $"gives {outs[^1] / 1000:0.##} MW, not {0.8f * core:0.##}" : null,
                Tick: (c, t) => { if (t == 0) Governor(c, -100); }, Fuel: 0.7f / 0.8f),
            // ...at Power: 110% at 130%.
            new("governor at power", [new(["End Dome", "Core Segment", "Reactor Injector", "Governor", "Turbine Section", "Alternator Section", "Reactor Exchanger"])], Rads.Near,
                (st, c, outs) => outs[^1] < 1.09f * core * 1000 || outs[^1] > 1.11f * core * 1000 ? $"gives {outs[^1] / 1000:0.##} MW, not {1.1f * core:0.##}" : null,
                Tick: (c, t) => { if (t == 0) Governor(c, 100); }, Fuel: 1.3f / 1.1f, Draw: 1.2f),
            // A Surge Ring held on from 10 s: 125% for 20 s, then 90% while it recovers (a 40 s run).
            new("surge ring", [new(["End Dome", "Core Segment", "Reactor Injector", "Surge Ring", "Turbine Section", "Alternator Section", "Reactor Exchanger"])], Rads.Near,
                (st, c, outs) => outs[19] < 1.2f * core * 1000 ? $"gives {outs[19] / 1000:0.##} MW surging, not {1.25f * core:0.##}" : outs[^1] > 0.91f * core * 1000 || outs[^1] < 0.85f * core * 1000 ? $"gives {outs[^1] / 1000:0.##} MW spent, not {0.9f * core:0.##}" : !st.SurgeSpent && !c.Stacks[0].SurgeSpent ? "never spent" : null,
                Tick: (c, t) => Surge(c, t >= 10 * World.TickRate), Fuel: 0, Draw: 1.3f),
            // A Heat Sink: 90 s of its rating more in the loop's store.
            new("heat sink", [new(["End Dome", "Core Segment", "Reactor Injector", "Heat Sink", "Turbine Section", "Alternator Section", "Reactor Exchanger"])], Rads.Near,
                (st, c, outs) => c.HeatCap < st.Sink * ConstructReactor.HeatSinkSeconds || st.Sink < 0.99f * core ? $"store {c.HeatCap:0} MJ, sink {st.Sink:0.##} MW" : Full(st, core, outs)),
            // A Core Fuel Buffer: its fuel cut at 10 s, it runs on 15 s and goes out.
            new("core fuel buffer", [new(["End Dome", "Core Segment", "Reactor Injector", "Core Fuel Buffer", "Turbine Section", "Alternator Section", "Reactor Exchanger"])], Rads.Near,
                (st, c, outs) => outs[20] < 0.95f * core * 1000 ? $"gives {outs[20] / 1000:0.##} MW 10 s after its fuel was cut" : outs[^1] > 0 ? $"still gives {outs[^1] / 1000:0.##} MW 20 s after" : null,
                Tick: (c, t) => { if (t >= 10 * World.TickRate) c.UseFuel(c.FuelLeft); }, Fuel: 0),
            // A Capacitor Tap: the circuit asks half; the tap fills an emptied Capacitor Bank S (400 kW refill) with the rest, well before its own refill would (the turbine spools 8 s first).
            new("capacitor tap", [new(["End Dome", "Core Segment", "Reactor Injector", "Capacitor Tap", "Turbine Section", "Alternator Section", "Reactor Exchanger"])], Rads.Near,
                (st, c, outs) => _capFull <= 0 || _capFull > 0.85f * c.CapCapacity / 400 ? $"its bank filled at {_capFull:0.#} s (its own refill alone takes {c.CapCapacity / 400:0.#} s)" : null,
                Tick: (c, t) => { if (t == 0) (c.Cap, _capFull) = (0, 0); else if (_capFull <= 0 && c.CapCapacity > 0 && c.Cap >= 0.95f * c.CapCapacity) { _capFull = t / (float)World.TickRate; Console.WriteLine($"  its bank full at {_capFull:0.0} s"); } }, Fuel: 0, Draw: 0.5f, Extra: "Capacitor Bank S"),
            // A Shaft Take-off: a shaft link to a Hydraulic Pump, and a stand-in shaft load of half the take-off's rating, then twice it at 20 s.
            // The pump turns at the take-off's speed; the Alternator gives what the shaft leaves; past the rating the shaft lugs at half.
            new("shaft take-off", [new(["End Dome", "Core Segment", "Reactor Injector", "Shaft Take-off", "Turbine Section", "Alternator Section", "Reactor Exchanger"])], Rads.Near,
                (st, c, outs) => ShaftTakeOff(st, c, outs),
                Tick: (c, t) => c.ShaftLoad = (t < 20 * World.TickRate ? 0.5f : 2f) * c.Stacks[0].ShaftCap * 1e6f / (ConstructReactor.TakeOffRpm * MathF.PI / 30f),
                Fuel: 0, Extra: "Hydraulic Pump", ExtraBy: "bottom", ShaftToExtra: true, ExtraOn: 0, ExtraSocket: "t64"),
            // A Baffle: the plant at 70%, and the ship shows on radar at half its range.
            new("baffle", [new(["End Dome", "Core Segment", "Reactor Injector", "Baffle", "Turbine Section", "Alternator Section", "Reactor Exchanger"])], Rads.Near,
                (st, c, outs) => MathF.Abs(st.Rated - ConstructReactor.BaffleOutput * core) > 0.01f * core ? $"rated {st.Rated:0.###} MW, not {ConstructReactor.BaffleOutput * core:0.###}"
                    : c.Mark != ConstructReactor.BaffleMark ? $"its radar mark {c.Mark:0.##}" : Full(st, ConstructReactor.BaffleOutput * core, outs)),
            // F, hot tap: half the core's heat piped to a drive's chamber (an XS train stood on the slab), the rest turned.
            new("hot tap", [new(["End Dome", "Core Segment", "Reactor Injector", "Hot Tap", "Turbine Section", "Alternator Section", "Reactor Exchanger"])], Rads.Near,
                (st, c, outs) => HotTap(st, c, outs, core), Drive: true),
        ];
        foreach (var k in cases)
        {
            Console.WriteLine($"{k.Name} ({size}):");
            var bp = ConstructBuild.ParseBlueprint(Blueprint(k, size, (int)MathF.Ceiling(1.9f * core / RadiatorMw)), "reactor check");
            if (bp == null)
            {
                Say(false, "the blueprint reads");
                continue;
            }
            var place = VehicleDriveCheck.Place(1);
            var w = new ConstructWorld { PowerRequired = true };
            var q = new SelfTest.DriveWorld();
            var job = new ConstructBuild.GroundJob(w, bp, null);
            while (!job.Step(2))
            {
            }
            Construct? c;
            string? why;
            using (place.In())
                c = job.Join(Vector3.Zero, 0, out why);
            if (c == null)
            {
                Say(false, $"it builds: {why}");
                continue;
            }
            if (c.StackCount != k.Stacks.Length || ConstructReactor.PlantOf(c, 0) != k.Stacks.Length)
            {
                Say(false, $"{k.Stacks.Length} stack(s) in one plant ({c.StackCount}, {ConstructReactor.PlantOf(c, 0)} in the first's plant)");
                continue;
            }
            var st = c.Stacks[0]; // (the first stack is its plant's head)
            Console.WriteLine(string.Create(ci, $"  {st.Pieces} pieces: makes {st.Make:0.##}, turns {st.Turn:0.##}, carries {st.Carry:0.##} MW{(st.OnLoop ? " into the loop" : "")}; rated {st.Rated:0.##} MW; fed {st.Fed}; {(st.Why != 0 ? ConstructReactor.Whys[st.Why] : "can light")}"));
            var outs = new List<float>();
            var fuel0 = c.FuelLeft;
            double worst = 0;
            using (place.In())
                for (var t = 0; t < (k.Tick != null ? Math.Max(seconds, 40) : seconds) * World.TickRate; t++)
                {
                    k.Tick?.Invoke(c, t);
                    c.MotorWork = k.Draw * st.Rated * 1000 * 1000 * ConstructPower.MotorEfficiency; // (a stand-in draw of the stack's rating, as GensetRun's)
                    var c0 = SelfTest.ThreadCpu.NowMs();
                    var j0 = System.Runtime.JitInfo.GetCompilationTime(true);
                    w.Step(q, World.TickDt);
                    var ms = SelfTest.ThreadCpu.NowMs() - c0 - (System.Runtime.JitInfo.GetCompilationTime(true) - j0).TotalMilliseconds;
                    if (t > World.TickRate)
                        worst = Math.Max(worst, ms);
                    if ((t + 1) % World.TickRate == 0)
                        outs.Add(c.PlantOut);
                    if ((t + 1) % (5 * World.TickRate) == 0)
                        Console.WriteLine(string.Create(ci, $"  {(t + 1) / World.TickRate,4} s  gives {c.PlantOut / 1000,7:0.###} MW  level {c.Stacks[0].Level:0.00}  heat {ConstructShipHeat.Fill(c) * 100,3:0}% (share {c.HeatShare:0.00}, shed {c.HeatShed:0.##} MW)  fuel {c.FuelLeft:0.0} l"));
                }
            var burnt = fuel0 - c.FuelLeft;
            var made = outs.Sum() / 1000f; // (MJ over the run, a second a sample)
            Console.WriteLine(string.Create(ci, $"  {burnt:0.###} l for {made:0.#} MJ{(made > 0 ? $" ({burnt / made * 1000:0.###} l a GJ)" : "")}; tick worst {worst:0.00} ms"));
            Console.WriteLine($"  look: {ConstructReactor.Look(c, c.Stacks[0].First)}");
            var fault = outs.Count == 0 ? "no samples" : k.Expect(c.Stacks[0], c, outs.ToArray());
            Say(fault == null, fault ?? "as the rule says");
            if (st.Rated > 0 && st.Fed && burnt > 0 && k.Fuel > 0)
            {
                var want = ConstructReactor.FuelPerMw * made * k.Fuel;
                Say(MathF.Abs(burnt - want) <= 0.05f * want + 0.01f, string.Create(ci, $"fuel {burnt:0.###} l against {want:0.###} l by the rule"));
            }
            // A joined client's copy: its stacks are built from the parts alone.
            var client = new ConstructWorld();
            var pw = new PacketWriter(1 << 18);
            ConstructNet.WriteFull(pw, c);
            var r = new PacketReader(pw.Span[1..]);
            ConstructNet.Read(ref r, client, 0);
            var copy = client.Get(c.Id);
            if (copy != null)
            {
                // ...then a pose: the plants' share comes with it for a body with a stack and no plant part (protocol 563).
                c.Asleep = false;
                var cursor = 0;
                uint last = 0;
                pw = new PacketWriter(1 << 16);
                ConstructNet.WritePoses(pw, w, 100, ref cursor);
                var pr = new PacketReader(pw.Span[1..]);
                ConstructNet.ReadPoses(ref pr, client, 1.0, ref last);
                Say(MathF.Abs(copy.PlantShow - c.PlantShow) < 0.01f, string.Create(ci, $"a joined client's share {copy.PlantShow * 100:0}% (host {c.PlantShow * 100:0}%)"));
            }
            Say(copy != null && copy.StackCount == c.StackCount && MathF.Abs(copy.Stacks[0].Rated - c.Stacks[0].Rated) < 0.001f && copy.Stacks[0].Why == c.Stacks[0].Why, "a joined client's copy has the same plant");
        }
        Console.WriteLine(fails == 0 ? "reactor check: works" : $"reactor check: {fails} failure(s)");
        return fails;
    }

    /// <summary>
    /// <c>--reactor-check --damage [--size S|M|L]</c>: the damage rule (scram, relight, critical, burst) on a turbine stack with an exchanger,
    /// with and without a Scram Valve and a Control Collar: its core hurt to a share of its health by hand, mended, or destroyed, and the
    /// stack's state, output and the world's events read; a joined client's copy of a critical stack.
    /// </summary>
    private static int Damage(string size)
    {
        var ci = CultureInfo.InvariantCulture;
        var fails = 0;
        void Say(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
            fails += ok ? 0 : 1;
        }
        var d = size switch { "M" => 1.5f, "L" => 2.4f, _ => 1.0f };
        var core = ConstructReactor.CoreMwPerM3 * d * d * d;
        string[] Stack(bool valve, bool collar, string? extra)
        {
            var l = new List<string> { "End Dome", "Core Segment", "Reactor Injector" };
            if (extra != null)
                l.Add(extra);
            if (valve)
                l.Add("Scram Valve");
            if (collar)
                l.Add("Control Collar");
            l.AddRange(["Turbine Section", "Alternator Section", "Reactor Exchanger"]);
            return l.ToArray();
        }
        (string Name, bool Valve, bool Collar, Action<Run> Do, string? Extra)[] cases =
        [
            ("valve: hurt to 50%, mended", true, false, r =>
            {
                r.Hit(0.5f);
                r.Go(1);
                r.Say(r.State == ReactorState.Scrammed && r.Out < 1, $"scrams ({r.State}, gives {r.Out:0} kW, relight {r.S.Timer:0} s)");
                r.Go(35);
                r.Say(r.State == ReactorState.Scrammed, $"not mended: still scrammed after 35 s ({r.State})");
                r.Mend();
                r.Go(ConstructReactor.RelightValve + 1);
                r.Say(r.State == ReactorState.Run, $"mended: may light {ConstructReactor.RelightValve:0} s on ({r.State})");
                r.Go(12);
                r.Say(r.Out > 0.9f * r.Rated, $"relit: gives {r.Out / 1000:0.##} of {r.Rated / 1000:0.##} MW");
            }, null),
            ("no valve: hurt to 50%, mended at once: a cold start", false, false, r =>
            {
                r.Load = 0; // (the ship sheds its load: the stack fills its batteries, which then keep the cold start's charge)
                r.Go(5);
                r.Hit(0.5f);
                r.Go(1);
                r.Mend();
                r.Say(r.State == ReactorState.Scrammed && r.S.Timer > ConstructReactor.RelightValve, $"scrams, relight {r.S.Timer:0} s");
                r.Go(ConstructReactor.RelightValve + 2);
                r.Say(r.State == ReactorState.Scrammed, "not lit after the valve's 30 s");
                r.Go(ConstructReactor.ColdStart - ConstructReactor.RelightValve);
                r.Say(r.State == ReactorState.Run, $"may light after the {ConstructReactor.ColdStart:0} s cold start ({r.State})");
            }, null),
            ("no valve, load kept on: the batteries go flat and the cold start lights slowly", false, false, r =>
            {
                r.Hit(0.5f);
                r.Go(1);
                r.Mend();
                r.Go(ConstructReactor.ColdStart + 2);
                r.Say(r.State == ReactorState.Scrammed && r.S.NoCharge, $"waits for charge ({r.State}, no charge {r.S.NoCharge}; {r.Events})");
                r.Say(ConstructReactor.StateLine(r.S, false)?.Contains("Start Cell") == true, $"says so: {ConstructReactor.StateLine(r.S, false)}");
                r.Go(ConstructReactor.FlatStart);
                r.Say(r.State == ReactorState.Run, $"lights slowly {ConstructReactor.FlatStart:0} s on ({r.State})");
            }, null),
            ("...with a Start Cell: it lights with no charge, once", false, false, r =>
            {
                r.Hit(0.5f);
                r.Go(1);
                r.Mend();
                r.Go(ConstructReactor.ColdStart + 2);
                r.Say(r.State == ReactorState.Run && r.S.CellWait > 0, $"lit by its Start Cell ({r.State}, recharges in {r.S.CellWait:0} s)");
                r.Go(12);
                r.Say(r.Out > 0.9f * r.Rated, $"relit: gives {r.Out / 1000:0.##} of {r.Rated / 1000:0.##} MW");
            }, "Start Cell"),
            ("Core Armour: 15 off a hit on its core", false, false, r =>
            {
                r.Say(MathF.Abs(r.CoreArmour - ConstructReactor.CoreArmourEach) < 0.01f, $"its core's armour {r.CoreArmour:0.#} over its own");
            }, "Core Armour"),
            ("forced, no valve: runs hurt, goes critical, bursts", false, true, r =>
            {
                r.Force(true);
                r.Hit(0.5f);
                r.Go(3);
                r.Say(r.State == ReactorState.Run && r.Out > 0.5f * r.Rated, $"forced at 50%: still gives {r.Out / 1000:0.##} MW");
                r.Hit(0.2f);
                r.Go(1);
                r.Say(r.State == ReactorState.Critical, $"at 20%: {r.State}, bursts in {r.S.Timer:0} s");
                r.Client();
                r.Go(ConstructReactor.AlarmSeconds + 1);
                r.Say(r.Burst && !r.Lit, $"burst after its alarm ({r.Events})");
            }, null),
            ("forced with a valve: the valve trips", true, true, r =>
            {
                r.Force(true);
                r.Hit(0.2f);
                r.Go(ConstructReactor.AlarmSeconds + 2);
                r.Say(!r.Burst && r.State == ReactorState.Scrammed, $"scrammed, no burst ({r.State}; {r.Events})");
            }, null),
            ("forced, the Force taken off mid-alarm", false, true, r =>
            {
                r.Force(true);
                r.Hit(0.2f);
                r.Go(5);
                r.Say(r.State == ReactorState.Critical, $"critical ({r.State})");
                r.Force(false);
                r.Go(ConstructReactor.AlarmSeconds + 2);
                r.Say(!r.Burst && r.State == ReactorState.Scrammed, $"shut down, no burst ({r.State}; {r.Events})");
            }, null),
            ("destroyed outright while lit", false, false, r =>
            {
                r.Hit(0f);
                r.Go(1);
                r.Say(r.Burst, $"bursts at once ({r.Events})");
            }, null),
            ("destroyed while scrammed (cold)", true, false, r =>
            {
                r.Hit(0.5f);
                r.Go(1);
                r.Hit(0f);
                r.Go(2);
                r.Say(!r.Burst, $"no burst ({r.Events})");
            }, null),
        ];
        foreach (var k in cases)
        {
            Console.WriteLine($"{k.Name} ({size}):");
            var bp = ConstructBuild.ParseBlueprint(Blueprint(new Case(k.Name, [new(Stack(k.Valve, k.Collar, k.Extra))], Rads.Near, (_, _, _) => null), size, (int)MathF.Ceiling(core / 15.5f)), "reactor check");
            if (bp == null)
            {
                Say(false, "the blueprint reads");
                continue;
            }
            var place = VehicleDriveCheck.Place(1);
            var w = new ConstructWorld { PowerRequired = true };
            var job = new ConstructBuild.GroundJob(w, bp, null);
            while (!job.Step(2))
            {
            }
            Construct? c;
            string? why;
            using (place.In())
                c = job.Join(Vector3.Zero, 0, out why);
            if (c == null || c.StackCount != 1)
            {
                Say(false, $"it builds as one stack ({c?.StackCount}{(why != null ? $": {why}" : "")})");
                continue;
            }
            var run = new Run(w, c, place, Say);
            run.Go(12);
            Say(run.Out > 0.9f * run.Rated, string.Create(ci, $"lit: gives {run.Out / 1000:0.##} of {run.Rated / 1000:0.##} MW"));
            k.Do(run);
            Console.WriteLine($"  look: {ConstructReactor.Look(c, run.CoreAt)}");
        }
        Console.WriteLine(fails == 0 ? "reactor damage check: works" : $"reactor damage check: {fails} failure(s)");
        return fails;
    }

    /// <summary>One damage case's world: steps it under a load of the stack's rating, hurts and mends its core, reads its state.</summary>
    private sealed class Run(ConstructWorld w, Construct c, VehicleDriveCheck.CheckPlace place, Action<bool, string> say)
    {
        private readonly SelfTest.DriveWorld _q = new();
        public readonly int CoreAt = Enumerable.Range(0, c.PartCount).First(i => c.Parts[i].D.ReactorKind == ReactorPiece.Core);
        public ref CStack S => ref c.Stacks[0];
        public ReactorState State => c.Stacks[0].State;
        public float Out => c.PlantOut;
        public float Rated => c.Stacks[0].Rated * 1000;
        public bool Lit => c.Stacks[0].Level > 0;
        public bool Burst => w.Events.Any(e => e.Contains("BURSTS"));
        public string Events => string.Join("; ", w.Events.Where(e => e.Contains("reactor")).Select(e => e[(e.IndexOf(':') + 2)..]));

        public void Say(bool ok, string what) => say(ok, what);

        /// <summary>The load's share of the stack's rating.</summary>
        public float Load = 1;

        /// <summary>The armour a hit on its core meets over the part's own.</summary>
        public float CoreArmour => ConstructWorks.ArmourOf(c, CoreAt) - c.Parts[CoreAt].D.Armour;

        public void Go(float seconds)
        {
            using (place.In())
                for (var t = 0; t < seconds * World.TickRate; t++)
                {
                    c.MotorWork = Load * c.Stacks[0].Rated * 1000 * 1000 * ConstructPower.MotorEfficiency;
                    w.Step(_q, World.TickDt);
                }
        }

        public void Hit(float share)
        {
            ref var p = ref c.Parts[CoreAt];
            var full = p.D.Health;
            w.DamagePart(c, CoreAt, MathF.Max(0.01f, p.Health - share * full), out _, raw: true);
        }

        public void Mend()
        {
            c.Parts[CoreAt].Health = c.Parts[CoreAt].D.Health;
        }

        public void Force(bool on)
        {
            for (var i = 0; i < c.PartCount; i++)
                if (c.Parts[i].D.ReactorKind == ReactorPiece.Collar)
                    ConstructConfig.Put(ref c.Parts[i], c.Parts[i].D, CfgKey.Latched, on ? 1 : 0);
        }

        /// <summary>A joined client's copy, then a pose: its stack's state and look line.</summary>
        public void Client()
        {
            var client = new ConstructWorld();
            var pw = new PacketWriter(1 << 18);
            ConstructNet.WriteFull(pw, c);
            var r = new PacketReader(pw.Span[1..]);
            ConstructNet.Read(ref r, client, 0);
            var copy = client.Get(c.Id);
            if (copy == null)
            {
                say(false, "a joined client's copy");
                return;
            }
            c.Asleep = false;
            var cursor = 0;
            uint last = 0;
            pw = new PacketWriter(1 << 16);
            ConstructNet.WritePoses(pw, w, 100, ref cursor);
            var pr = new PacketReader(pw.Span[1..]);
            ConstructNet.ReadPoses(ref pr, client, 1.0, ref last);
            var look = ConstructReactor.Look(copy, CoreAt);
            say(copy.StackCount == 1 && copy.Stacks[0].State == State && look.Contains("CRITICAL"), $"a joined client's copy: {copy.Stacks[0].State}, look \"{look}\"");
        }
    }

    /// <summary>The hot tap case: the stack gives what the tap leaves, the drive knows its tap, and burns less only above half load.</summary>
    /// <summary>The Shaft Take-off case: the pump turned by the shaft, the Alternator's share before 20 s and after, the shaft lugged past its rating.</summary>
    private static string? ShaftTakeOff(CStack st, Construct c, float[] outs)
    {
        var pump = -1;
        for (var i = 0; i < c.PartCount; i++)
            if (c.Parts[i].D.Hyd == HydKind.Pump)
                pump = i;
        var state = pump >= 0 ? ConstructLinear.ShaftOf(c, pump, out var rpm, out _) : ShaftState.None;
        Console.WriteLine($"  shaft: take-off part {c.ShaftReactor}, {st.ShaftCap:0.###} MW at most; the pump {state} at {(pump >= 0 ? c.Rpm : 0):0} rpm; share {c.ShaftShare:0.00}; gives {outs[18] / 1000:0.###} MW at 19 s, {outs[^1] / 1000:0.###} MW at the end");
        if (c.ShaftReactor < 0 || st.TakeOff < 0)
            return "no drive line from the Shaft Take-off";
        if (state != ShaftState.Turning)
            return $"the pump's shaft: {state}";
        var half = st.Rated - 0.5f * st.ShaftCap;
        if (MathF.Abs(outs[18] / 1000 - half) > 0.05f * st.Rated)
            return $"gives {outs[18] / 1000:0.###} MW with half the shaft's rating taken, not {half:0.###}";
        var full = st.Rated - st.ShaftCap;
        if (MathF.Abs(outs[^1] / 1000 - full) > 0.05f * st.Rated)
            return $"gives {outs[^1] / 1000:0.###} MW with the shaft at its rating, not {full:0.###}";
        return MathF.Abs(c.ShaftShare - 0.5f) > 0.05f ? $"a shaft load of twice its rating carried at {c.ShaftShare:0.00}, not 0.5" : null;
    }

    private static string? HotTap(CStack st, Construct c, float[] outs, float core)
    {
        var rating = 0f;
        for (var i = 0; i < c.PartCount; i++)
            rating += c.Parts[i].D.ReactorKind == ReactorPiece.Tap ? c.Parts[i].D.ReactorRating : 0;
        var left = core - MathF.Min(rating, core);
        if (MathF.Abs(st.Tapped - (core - left)) > 0.02f * core || MathF.Abs(st.Rated - left) > 0.02f * core)
            return $"taps {st.Tapped:0.##} and rated {st.Rated:0.##} MW, not {core - left:0.##} and {left:0.##}";
        if (outs[^1] < 0.95f * left * 1000)
            return $"gives {outs[^1] / 1000:0.##} MW at the end";
        if (c.ThrusterCount != 1 || c.Thrusters[0].Tap < 0)
        {
            var tap = -1;
            for (var i = 0; i < c.PartCount; i++)
                tap = c.Parts[i].D.ReactorKind == ReactorPiece.Tap ? i : tap;
            return $"{c.ThrusterCount} drive(s), the first's tap {(c.ThrusterCount > 0 ? c.Thrusters[0].Tap : -1)} (works heads {c.WorksHeadCount}, assembly {(c.WorksHeadCount > 0 ? c.WorksHeads[0].Asm : -1)}, pieces {c.WorksPieceCount}; the tap pipes to part {ConstructReactor.TapsDrive(c, tap)})";
        }
        var hi = ConstructReactor.TapBurn(c, c.Thrusters[0].Tap, 0.8f);
        if (!c.Stacks[st.Head].TapDrawn)
            return "a drive drawing on the tap isn't burnt for";
        var lo = ConstructReactor.TapBurn(c, c.Thrusters[0].Tap, 0.4f);
        return MathF.Abs(hi - (1 - ConstructReactor.TapSaving)) > 0.001f || lo != 1 ? $"burn share {hi:0.##} at 80%, {lo:0.##} at 40%" : null;
    }

    /// <summary>Sets the case's Governor's dial (%).</summary>
    private static void Governor(Construct c, float pct)
    {
        for (var i = 0; i < c.PartCount; i++)
            if (c.Parts[i].D.ReactorKind == ReactorPiece.Governor)
                ConstructConfig.Put(ref c.Parts[i], c.Parts[i].D, CfgKey.Strength, pct);
    }

    /// <summary>Holds the case's Surge Ring's wire on or off (as a wired lever would, after the logic step: the body has no wires).</summary>
    private static void Surge(Construct c, bool on)
    {
        for (var i = 0; i < c.PartCount; i++)
            if (c.Parts[i].D.ReactorKind == ReactorPiece.Surge)
                (c.Parts[i].InCount, c.Parts[i].In) = ((byte)(on ? 1 : 0), on ? 1f : 0f);
    }

    /// <summary>MW a Hull Radiator sheds on the check's ground, in full air (twice its 7.75 in space).</summary>
    private const float RadiatorMw = 15.5f;

    /// <summary>
    /// The case's blueprint: a Works Floor Slab for the stacks (each from its first piece, along +z from the slab's back row: x -3, 0
    /// and 3), a slab behind it (-z) with a Fuel Tank piped to every injector, a battery and the radiators, and for far radiators three
    /// more slabs along +x from that one, the radiators on the last (over 25 m from the exchanger); then the steam pipes.
    /// </summary>
    private static string Blueprint(Case k, string size, int radiators)
    {
        var steps = new List<string> { "{\"part\": \"Works Floor Slab 8 m\"}", "{\"part\": \"Works Floor Slab 8 m\", \"on\": 0, \"socket\": \"-z\", \"by\": \"+z\"}" };
        var far = 1;
        for (var i = 0; k.Radiators == Rads.Far && i < 3; i++)
        {
            steps.Add($"{{\"part\": \"Works Floor Slab 8 m\", \"on\": {far}, \"socket\": \"+x\", \"by\": \"-x\"}}");
            far = steps.Count - 1;
        }
        var at = new int[k.Stacks.Length][];
        var injectors = new List<int>();
        var exchanger = -1;
        for (var s = 0; s < k.Stacks.Length; s++)
        {
            var st = k.Stacks[s];
            at[s] = new int[st.Pieces.Length];
            for (var i = 0; i < st.Pieces.Length; i++)
            {
                // A dome has only its front: the next piece's back goes on it; after that each piece's back on the last one's front.
                steps.Add(i == 0 ? $"{{\"part\": \"{st.Pieces[0]} {size}\", \"on\": 0, \"socket\": \"{st.Socket}\", \"by\": \"{st.By}\"}}"
                    : $"{{\"part\": \"{st.Pieces[i]} {size}\", \"on\": {at[s][i - 1]}, \"socket\": \"front\", \"by\": \"back\"}}");
                at[s][i] = steps.Count - 1;
                if (st.Pieces[i] == "Reactor Injector")
                    injectors.Add(at[s][i]);
                if (st.Pieces[i] == "Reactor Exchanger")
                    exchanger = at[s][i];
            }
        }
        int chamber = -1, tap = -1;
        if (k.Drive)
        {
            // An XS drive on a Hull Mount S stood on its edge beside the stack, nozzle out +z, its chamber and injector behind it: the
            // injector fed from the tank, the chamber from the tap.
            steps.Add("{\"part\": \"Hull Mount S\", \"on\": 0, \"socket\": \"t62\", \"by\": \"edge-y\"}");
            var mount = steps.Count - 1;
            steps.Add($"{{\"part\": \"Drive Nozzle XS\", \"on\": {mount}, \"socket\": \"out\", \"by\": \"mount\"}}");
            steps.Add($"{{\"part\": \"Reaction Chamber XS\", \"on\": {mount}, \"socket\": \"in\", \"by\": \"front\"}}");
            chamber = steps.Count - 1;
            steps.Add($"{{\"part\": \"Fuel Injector XS\", \"on\": {chamber}, \"socket\": \"back\", \"by\": \"front\"}}");
            injectors.Add(steps.Count - 1);
            for (var s = 0; s < k.Stacks.Length; s++)
                for (var i = 0; i < k.Stacks[s].Pieces.Length; i++)
                    if (k.Stacks[s].Pieces[i] == "Hot Tap")
                        tap = at[s][i];
        }
        steps.Add("{\"part\": \"Fuel Tank\", \"on\": 1, \"socket\": \"t35\", \"by\": \"-y\"}");
        var tank = steps.Count - 1;
        steps.Add("{\"part\": \"Ship Battery S\", \"on\": 1, \"socket\": \"t61\", \"by\": \"bottom\"}"); // (a circuit: a body with no battery is never on)
        var extra = k.Extra != null ? steps.Count : -1;
        if (k.Extra != null)
            steps.Add($"{{\"part\": \"{k.Extra}\", \"on\": {k.ExtraOn}, \"socket\": \"{k.ExtraSocket}\", \"by\": \"{k.ExtraBy}\"}}");
        if (k.Radiators == Rads.Wings)
            for (var i = 0; i < Math.Min(2, radiators); i++)
                steps.Add($"{{\"part\": \"Hull Radiator\", \"on\": {exchanger}, \"socket\": \"{(i == 0 ? "right" : "left")}\", \"by\": \"bottom\"}}");
        else if (k.Radiators != Rads.None)
            for (var i = 0; i < radiators; i++) // (Hull Radiators enough for the plant in air: on the slab behind, or the last along +x, over 20 m off)
                steps.Add($"{{\"part\": \"Hull Radiator\", \"on\": {far}, \"socket\": \"t{(k.Radiators == Rads.Far ? 6 - i : i)}2\", \"by\": \"bottom\"}}");
        var links = injectors.Select(j => $"{{\"type\": \"pipe\", \"from\": {tank}, \"to\": {j}, \"toPort\": \"Fuel in\", \"laid\": true}}").ToList();
        foreach (var (s, p, t, q) in k.Steam ?? [])
            links.Add($"{{\"type\": \"pipe\", \"from\": {at[s][p]}, \"fromPort\": \"Steam out\", \"to\": {at[t][q]}, \"toPort\": \"Steam in\", \"laid\": true}}");
        if (k.ShaftToExtra && extra >= 0) // (from the stack's Shaft Take-off's Drive out to the extra part's Drive in)
            for (var t = 0; t < k.Stacks.Length; t++)
                for (var i = 0; i < k.Stacks[t].Pieces.Length; i++)
                    if (k.Stacks[t].Pieces[i] == "Shaft Take-off")
                        links.Add($"{{\"type\": \"shaft\", \"from\": {at[t][i]}, \"fromPort\": \"Drive out\", \"to\": {extra}, \"toPort\": \"Drive in\", \"laid\": true}}");
        if (chamber >= 0 && tap >= 0)
            links.Add($"{{\"type\": \"pipe\", \"from\": {tap}, \"fromPort\": \"Steam out\", \"to\": {chamber}, \"toPort\": \"Steam in\", \"laid\": true}}");
        var sb = new StringBuilder("{\"format\": \"call-of-slop-construct-blueprint/1\", \"name\": \"Reactor check\", \"steps\": [\n  ");
        sb.AppendJoin(",\n  ", steps).Append("\n]");
        if (links.Count > 0)
            sb.Append(",\n\"links\": [").AppendJoin(", ", links).Append(']');
        sb.Append("\n}\n");
        return sb.ToString();
    }
}
