using System.Globalization;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--reactor-design</c>: the Reactor Designer's stacks headless (ReactorDesign.cs). Each ready stack's numbers as the designer shows
/// them, against the kit's rule (the least of make, turn and carry); its blueprint read back from its text and from the body it builds
/// (ReactorDesign.FromText, FromBody, from every piece); and the designer's refusals and hints on a few bad stacks. Exit code: failures.
/// </summary>
public static class ReactorDesignCli
{
    public static int Cli(string[] args)
    {
        var ci = CultureInfo.InvariantCulture;
        var fails = 0;
        void Say(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
            fails += ok ? 0 : 1;
        }
        // --write DIR: each start's blueprint as a file there, to spawn one in a window run (--window-shot --blueprint NAME).
        var write = args.SkipWhile(a => !a.Equals("--write", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        foreach (var start in ReactorDesign.Starts)
        {
            Console.WriteLine($"{start.Name}: {start.About()}");
            if (write != null)
            {
                Directory.CreateDirectory(write);
                File.WriteAllText(Path.Combine(write, start.Name.Replace(' ', '_') + ".json"), start.Text());
            }
            var r = ReactorDesignCheck.Run(start);
            if (r.Refused != null)
            {
                Say(false, $"it builds: {r.Refused}");
                continue;
            }
            var s = r.Stack;
            Console.WriteLine(string.Create(ci, $"  makes {s.Make:0.##}, turns {s.Turn:0.##}, carries {s.Carry:0.##} MW; gives {s.Rated:0.##} MW (held by {r.Least}); fuel {r.FuelLps:0.###} L/s; heat {r.HeatMw:0.##} MW, {r.Radiators} radiators; {r.LengthM:0.0#} m, {r.MassKg:0} kg"));
            foreach (var n in r.Notes)
                Console.WriteLine($"  note: {n}");
            Say(r.Ok, "it can light");
            var core = ConstructReactor.CoreMwPerM3 * MathF.Pow((float)ReactorDesign.BoreOf(start.Bore), 3);
            if (start.Stacks.Count == 1)
                Say(MathF.Abs(s.Rated - MathF.Min(s.Make, MathF.Min(s.Turn, s.Carry))) < 1e-3f, "it gives the least of its three sums");
            else
            {
                // (the page's layouts: a twin loop gives 1.9 cores, a cluster 1.8: the piped steam loses a tenth)
                var want = start.Name.StartsWith("Twin Loop", StringComparison.Ordinal) ? 1.9f * core : 1.8f * core;
                Say(r.Plants == 1 && MathF.Abs(s.Rated - want) < 0.02f * want, string.Create(ci, $"one plant giving {want:0.##} MW ({r.Plants} plant(s), {s.Rated:0.##} MW)"));
            }
            var cores = start.Stacks.Sum(st => st.Pieces.Count(k => k == ReactorPiece.Core));
            Say(MathF.Abs(s.Make - cores * core) < 0.02f * core, string.Create(ci, $"its cores make {cores} x {core:0.##} MW"));
            Say(start.Refusal() == null, "it may be kept and sent");
            var back = ReactorDesign.FromText(start.Text(), out var why);
            Say(back != null && Same(back, start) && back.Name == start.Name, $"its blueprint reads back{(back == null ? ": " + why : $" ({back.About()})")}");
            // The body it builds read back from each piece, as F at a placed piece does.
            var bp = ConstructBuild.ParseBlueprint(start.Text(), "reactor design");
            var w = new ConstructWorld();
            var c = bp != null ? ConstructBuild.Build(w, bp, Vector3.Zero, Quaternion.Identity, out _) : null;
            if (c == null)
            {
                Say(false, "it builds as a body");
                continue;
            }
            var same = true;
            var read = 0;
            for (var i = 0; i < c.PartCount; i++)
            {
                if (c.DefOf(i).ReactorKind == ReactorPiece.None)
                    continue;
                read++;
                var d = ReactorDesign.FromBody(c, i, out var bwhy);
                if (d == null || !Same(d, start))
                {
                    Console.WriteLine($"  read from piece {i}: {(d == null ? bwhy : d.About())}");
                    same = false;
                }
            }
            Say(same, $"read back from each of its {read} pieces in the world{(start.OnDeck ? $" ({c.PartCount - read} more parts: the deck and radiators)" : "")}");
        }
        Console.WriteLine("Bad stacks:");
        (string Name, ReactorPiece[] Pieces, Func<ReactorDesign, ReactorDesignCheck.Result, bool> Ok, string Want)[] bad =
        [
            ("dome in the middle", [ReactorPiece.Dome, ReactorPiece.Core, ReactorPiece.Dome, ReactorPiece.Injector], (d, r) => r.Refused != null && d.StackRefusal() != null, "refused"),
            ("no injector", [ReactorPiece.Dome, ReactorPiece.Core, ReactorPiece.Converter, ReactorPiece.Exchanger], (d, r) => r.Refused == null && r.Stack.Why == 1, "can't light: needs an injector"),
            ("open core end", [ReactorPiece.Core, ReactorPiece.Injector, ReactorPiece.Converter, ReactorPiece.Exchanger], (d, r) => r.Refused == null && r.Stack.Why == 3, "can't light: open end"),
            ("turbine, no alternator", [ReactorPiece.Dome, ReactorPiece.Core, ReactorPiece.Injector, ReactorPiece.Turbine, ReactorPiece.Exchanger], (d, r) => r.Notes.Count > 0, "a hint"),
            ("no exchanger", [ReactorPiece.Dome, ReactorPiece.Core, ReactorPiece.Injector, ReactorPiece.Converter, ReactorPiece.Converter], (d, r) => r.Ok && !r.Stack.OnLoop && r.Notes.Count > 0, "a tenth, with a hint"),
            ("dome at the front", [ReactorPiece.Core, ReactorPiece.Injector, ReactorPiece.Converter, ReactorPiece.Exchanger, ReactorPiece.Dome], (d, r) => r.Refused == null && r.Stack.Why == 3, "builds; the core's back is still open"),
            ("with a Scram Valve and a Control Collar", [ReactorPiece.Dome, ReactorPiece.Core, ReactorPiece.ScramValve, ReactorPiece.Collar, ReactorPiece.Injector, ReactorPiece.Turbine, ReactorPiece.Alternator, ReactorPiece.Exchanger], (d, r) => r.Ok && r.Stack.Pieces == 8, "lights, all 8 pieces in one stack"),
            ("domes both ends", [ReactorPiece.Dome, ReactorPiece.Core, ReactorPiece.Injector, ReactorPiece.Turbine, ReactorPiece.Alternator, ReactorPiece.Exchanger, ReactorPiece.Dome], (d, r) => r.Ok, "lights"),
        ];
        // Layouts that go wrong: unpiped stacks, a pipe that can't be laid, an upright stack with no dome, too much for the biggest deck.
        ReactorPiece[] plain = [ReactorPiece.Dome, ReactorPiece.Core, ReactorPiece.Injector, ReactorPiece.Turbine, ReactorPiece.Alternator, ReactorPiece.Exchanger];
        (string Name, ReactorDesign D, Func<ReactorDesign, ReactorDesignCheck.Result, bool> Ok, string Want)[] layouts =
        [
            ("two stacks, no pipe", new ReactorDesign { Name = "Bad", Bore = 'S', Stacks = [new() { Pieces = [.. plain] }, new() { Pieces = [.. plain] }] },
                (d, r) => r.Ok && r.Plants == 2 && r.Notes.Any(n => n.Contains("plants", StringComparison.Ordinal)), "two plants added up, a note"),
            ("a pipe from a dome", new ReactorDesign { Name = "Bad", Bore = 'S', Stacks = [new() { Pieces = [.. plain] }, new() { Pieces = [.. plain] }], Pipes = [new(0, 0, 1, 3)] },
                (d, r) => r.Refused != null, "refused"),
            ("upright with no dome", new ReactorDesign { Name = "Bad", Bore = 'S', Upright = true, Stacks = [new() { Pieces = [.. plain[1..], ReactorPiece.Dome] }] },
                (d, r) => r.Refused != null, "refused"),
            ("four L stacks with wings", new ReactorDesign { Name = "Bad", Bore = 'L', Stacks = [.. Enumerable.Range(0, 4).Select(_ => new ReactorStackDesign { Pieces = [.. plain], Wings = 2 })] },
                (d, r) => r.Refused != null, "refused: no deck holds it"),
            ("a piece taken out under a pipe", Cut(), (d, r) => d.Pipes.Count == 0, "the pipe goes with it"),
            ("two stacks, one with a radiator", new ReactorDesign { Name = "Bad", Bore = 'S', Stacks = [new() { Pieces = [.. plain], Wings = 1 }, new() { Pieces = [.. plain] }] },
                (d, r) => r.Refused == null && r.Wings == 1, "builds: the fin clear of the next stack"),
            ("the exchanger taken off a pod", Pod(), (d, r) => d.Stacks[0].Wings == 0 && r.Refused == null, "its radiators go with it"),
        ];
        foreach (var (name, d, ok, want) in layouts)
        {
            var r = ReactorDesignCheck.Run(d);
            var got = r.Refused ?? (r.Stack.Why != 0 ? ConstructReactor.Whys[r.Stack.Why] : string.Create(ci, $"gives {r.Stack.Rated:0.##} MW")) + (r.Notes.Count > 0 ? $" ({r.Notes[0]})" : "");
            Say(ok(d, r), $"{name}: {got} (want {want})");
        }
        foreach (var (name, pieces, ok, want) in bad)
        {
            var d = new ReactorDesign { Name = "Bad", Bore = 'S', Pieces = [.. pieces] };
            var r = ReactorDesignCheck.Run(d);
            var got = r.Refused ?? (r.Stack.Why != 0 ? ConstructReactor.Whys[r.Stack.Why] : string.Create(ci, $"gives {r.Stack.Rated:0.##} MW")) + (r.Notes.Count > 0 ? $" ({r.Notes[0]})" : "");
            Say(ok(d, r), $"{name}: {got} (want {want})");
        }
        Console.WriteLine(fails == 0 ? "reactor design: works" : $"reactor design: {fails} failure(s)");
        return fails;
    }

    /// <summary>The twin loop with its spare core taken out: its pipe goes with it, and the pipe's other end keeps its place.</summary>
    private static ReactorDesign Cut()
    {
        var d = ReactorDesign.Starts.First(s => s.Name.StartsWith("Twin Loop", StringComparison.Ordinal)).Copy();
        d.RemoveAt(0, 3);
        return d;
    }

    /// <summary>The outboard pod with its exchanger taken off: its radiators go with it, so it isn't refused for them.</summary>
    private static ReactorDesign Pod()
    {
        var d = ReactorDesign.Starts.First(s => s.Name.StartsWith("Outboard Pod", StringComparison.Ordinal)).Copy();
        d.RemoveAt(0, d.Pieces.IndexOf(ReactorPiece.Exchanger));
        return d;
    }

    /// <summary>Two designs alike: bore, upright, each stack's pieces and radiators, and the same steam pipes.</summary>
    private static bool Same(ReactorDesign a, ReactorDesign b) =>
        a.Bore == b.Bore && a.Upright == b.Upright && a.Stacks.Count == b.Stacks.Count
        && a.Stacks.Zip(b.Stacks).All(p => p.First.Pieces.SequenceEqual(p.Second.Pieces) && p.First.Wings == p.Second.Wings)
        && a.Pipes.ToHashSet().SetEquals(b.Pipes);
}
