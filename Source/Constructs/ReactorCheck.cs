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
    private sealed record Case(string Name, Stack[] Stacks, Rads Radiators, Func<CStack, Construct, float[], string?> Expect, (int S, int P, int T, int Q)[]? Steam = null, bool Drive = false);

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
                for (var t = 0; t < seconds * World.TickRate; t++)
                {
                    c.MotorWork = st.Rated * 1000 * 1000 * ConstructPower.MotorEfficiency; // (a stand-in draw of the stack's rating, as GensetRun's)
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
            if (st.Rated > 0 && st.Fed && burnt > 0)
            {
                var want = ConstructReactor.FuelPerMw * made;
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
        string[] Stack(bool valve, bool collar)
        {
            var l = new List<string> { "End Dome", "Core Segment", "Reactor Injector" };
            if (valve)
                l.Add("Scram Valve");
            if (collar)
                l.Add("Control Collar");
            l.AddRange(["Turbine Section", "Alternator Section", "Reactor Exchanger"]);
            return l.ToArray();
        }
        (string Name, bool Valve, bool Collar, Action<Run> Do)[] cases =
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
            }),
            ("no valve: hurt to 50%, mended at once: a cold start", false, false, r =>
            {
                r.Hit(0.5f);
                r.Go(1);
                r.Mend();
                r.Say(r.State == ReactorState.Scrammed && r.S.Timer > ConstructReactor.RelightValve, $"scrams, relight {r.S.Timer:0} s");
                r.Go(ConstructReactor.RelightValve + 2);
                r.Say(r.State == ReactorState.Scrammed, "not lit after the valve's 30 s");
                r.Go(ConstructReactor.ColdStart - ConstructReactor.RelightValve);
                r.Say(r.State == ReactorState.Run, $"may light after the {ConstructReactor.ColdStart:0} s cold start ({r.State})");
            }),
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
            }),
            ("forced with a valve: the valve trips", true, true, r =>
            {
                r.Force(true);
                r.Hit(0.2f);
                r.Go(ConstructReactor.AlarmSeconds + 2);
                r.Say(!r.Burst && r.State == ReactorState.Scrammed, $"scrammed, no burst ({r.State}; {r.Events})");
            }),
            ("forced, the Force taken off mid-alarm", false, true, r =>
            {
                r.Force(true);
                r.Hit(0.2f);
                r.Go(5);
                r.Say(r.State == ReactorState.Critical, $"critical ({r.State})");
                r.Force(false);
                r.Go(ConstructReactor.AlarmSeconds + 2);
                r.Say(!r.Burst && r.State == ReactorState.Scrammed, $"shut down, no burst ({r.State}; {r.Events})");
            }),
            ("destroyed outright while lit", false, false, r =>
            {
                r.Hit(0f);
                r.Go(1);
                r.Say(r.Burst, $"bursts at once ({r.Events})");
            }),
            ("destroyed while scrammed (cold)", true, false, r =>
            {
                r.Hit(0.5f);
                r.Go(1);
                r.Hit(0f);
                r.Go(2);
                r.Say(!r.Burst, $"no burst ({r.Events})");
            }),
        ];
        foreach (var k in cases)
        {
            Console.WriteLine($"{k.Name} ({size}):");
            var bp = ConstructBuild.ParseBlueprint(Blueprint(new Case(k.Name, [new(Stack(k.Valve, k.Collar))], Rads.Near, (_, _, _) => null), size, (int)MathF.Ceiling(core / 15.5f)), "reactor check");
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

        public void Go(float seconds)
        {
            using (place.In())
                for (var t = 0; t < seconds * World.TickRate; t++)
                {
                    c.MotorWork = c.Stacks[0].Rated * 1000 * 1000 * ConstructPower.MotorEfficiency;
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
        if (k.Radiators == Rads.Wings)
            for (var i = 0; i < Math.Min(2, radiators); i++)
                steps.Add($"{{\"part\": \"Hull Radiator\", \"on\": {exchanger}, \"socket\": \"{(i == 0 ? "right" : "left")}\", \"by\": \"bottom\"}}");
        else if (k.Radiators != Rads.None)
            for (var i = 0; i < radiators; i++) // (Hull Radiators enough for the plant in air: on the slab behind, or the last along +x, over 20 m off)
                steps.Add($"{{\"part\": \"Hull Radiator\", \"on\": {far}, \"socket\": \"t{(k.Radiators == Rads.Far ? 6 - i : i)}2\", \"by\": \"bottom\"}}");
        var links = injectors.Select(j => $"{{\"type\": \"pipe\", \"from\": {tank}, \"to\": {j}, \"toPort\": \"Fuel in\", \"laid\": true}}").ToList();
        foreach (var (s, p, t, q) in k.Steam ?? [])
            links.Add($"{{\"type\": \"pipe\", \"from\": {at[s][p]}, \"fromPort\": \"Steam out\", \"to\": {at[t][q]}, \"toPort\": \"Steam in\", \"laid\": true}}");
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
