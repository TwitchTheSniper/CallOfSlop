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
    private sealed record Case(string Name, string[] Pieces, bool Radiator, Func<CStack, Construct, float[], string?> Expect);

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
        Case[] cases =
        [
            new("turbine, exchanger, radiator", ["End Dome", "Core Segment", "Reactor Injector", "Turbine Section", "Alternator Section", "Reactor Exchanger"], true,
                (st, c, outs) => st.Rated < core * 0.99f ? $"rated {st.Rated:0.##} MW, not {core:0.##}" : outs[^1] < 0.95f * core * 1000 ? $"gives {outs[^1] / 1000:0.##} MW at the end" : null),
            new("turbine, exchanger, no radiator", ["End Dome", "Core Segment", "Reactor Injector", "Turbine Section", "Alternator Section", "Reactor Exchanger"], false,
                (st, c, outs) => c.HeatShare > 0.5f ? $"its heat never cut it (share {c.HeatShare:0.##})" : null),
            new("direct converter", ["End Dome", "Core Segment", "Reactor Injector", "Direct Converter", "Reactor Exchanger"], true,
                (st, c, outs) => MathF.Abs(st.Rated - 0.65f * core) > 0.02f * core ? $"rated {st.Rated:0.##} MW, not {0.65f * core:0.##}" : outs[0] < 0.9f * st.Rated * 1000 ? $"follows slowly: {outs[0] / 1000:0.##} MW after a second" : null),
            new("no exchanger", ["End Dome", "Core Segment", "Reactor Injector", "Turbine Section", "Alternator Section"], false,
                (st, c, outs) => MathF.Abs(st.Rated - 0.1f * core) > 0.01f * core ? $"rated {st.Rated:0.##} MW, not a tenth ({0.1f * core:0.##})" : null),
            new("open core end", ["Core Segment", "Reactor Injector", "Turbine Section", "Alternator Section", "Reactor Exchanger"], false,
                (st, c, outs) => st.Why != 3 || outs[^1] > 0 ? $"why {st.Why}, gives {outs[^1]:0} kW" : null),
            new("no injector", ["End Dome", "Core Segment", "Turbine Section", "Alternator Section", "Reactor Exchanger"], false,
                (st, c, outs) => st.Why != 1 || outs[^1] > 0 ? $"why {st.Why}, gives {outs[^1]:0} kW" : null),
        ];
        foreach (var k in cases)
        {
            Console.WriteLine($"{k.Name} ({size}):");
            var bp = ConstructBuild.ParseBlueprint(Blueprint(k, size, k.Radiator ? (int)MathF.Ceiling(core / 15.5f) : 0), "reactor check");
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
            if (c.StackCount != 1)
            {
                Say(false, $"one stack ({c.StackCount})");
                continue;
            }
            var st = c.Stacks[0];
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
            Say(copy is { StackCount: 1 } && MathF.Abs(copy.Stacks[0].Rated - c.Stacks[0].Rated) < 0.001f && copy.Stacks[0].Why == c.Stacks[0].Why, "a joined client's copy has the same stack");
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
            var bp = ConstructBuild.ParseBlueprint(Blueprint(new Case(k.Name, Stack(k.Valve, k.Collar), true, (_, _, _) => null), size, (int)MathF.Ceiling(core / 15.5f)), "reactor check");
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

    /// <summary>The case's blueprint: a slab, the stack along it from its back piece on the slab, a Fuel Tank piped to the injector, a battery, a radiator.</summary>
    private static string Blueprint(Case k, string size, int radiators)
    {
        var sb = new StringBuilder("{\"format\": \"call-of-slop-construct-blueprint/1\", \"name\": \"Reactor check\", \"steps\": [\n");
        sb.Append("  {\"part\": \"Works Floor Slab 8 m\"},\n");
        sb.Append($"  {{\"part\": \"{k.Pieces[0]} {size}\", \"on\": 0, \"socket\": \"t30\", \"by\": \"bottom\"}}");
        var injector = k.Pieces[0] == "Reactor Injector" ? 1 : -1;
        for (var i = 1; i < k.Pieces.Length; i++)
        {
            // A dome has only its front: the next piece's back goes on it; after that each piece's back on the last one's front.
            sb.Append($",\n  {{\"part\": \"{k.Pieces[i]} {size}\", \"on\": {i}, \"socket\": \"front\", \"by\": \"back\"}}");
            if (k.Pieces[i] == "Reactor Injector")
                injector = i + 1;
        }
        var n = k.Pieces.Length + 1;
        sb.Append(",\n  {\"part\": \"Fuel Tank\", \"on\": 0, \"socket\": \"t06\", \"by\": \"-y\"}");
        var tank = n++;
        sb.Append(",\n  {\"part\": \"Ship Battery S\", \"on\": 0, \"socket\": \"t66\", \"by\": \"bottom\"}"); // (a circuit: a body with no battery is never on)
        n++;
        for (var i = 0; i < radiators; i++) // (Hull Radiators enough for the stack in air, 15.5 MW each: one for S and M, two for L)
            sb.Append($",\n  {{\"part\": \"Hull Radiator\", \"on\": 0, \"socket\": \"t{6 - i}0\", \"by\": \"bottom\"}}");
        sb.Append("\n]");
        if (injector >= 0)
            sb.Append($",\n\"links\": [{{\"type\": \"pipe\", \"from\": {tank}, \"to\": {injector}, \"toPort\": \"Fuel in\", \"laid\": true}}]");
        sb.Append("\n}\n");
        return sb.ToString();
    }
}
