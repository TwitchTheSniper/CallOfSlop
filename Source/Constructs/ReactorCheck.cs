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
