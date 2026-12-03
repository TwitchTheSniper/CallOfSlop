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
        foreach (var start in ReactorDesign.Starts)
        {
            Console.WriteLine($"{start.Name}: {start.About()}");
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
            Say(MathF.Abs(s.Rated - MathF.Min(s.Make, MathF.Min(s.Turn, s.Carry))) < 1e-3f, "it gives the least of its three sums");
            var core = ConstructReactor.CoreMwPerM3 * MathF.Pow((float)ReactorDesign.BoreOf(start.Bore), 3);
            var cores = start.Pieces.Count(k => k == ReactorPiece.Core);
            Say(MathF.Abs(s.Make - cores * core) < 0.02f * core, string.Create(ci, $"its cores make {cores} x {core:0.##} MW"));
            Say(start.Refusal() == null, "it may be kept and sent");
            var back = ReactorDesign.FromText(start.Text(), out var why);
            Say(back != null && back.Bore == start.Bore && back.Pieces.SequenceEqual(start.Pieces) && back.Name == start.Name, $"its blueprint reads back{(back == null ? ": " + why : "")}");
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
            for (var i = 0; i < c.PartCount; i++)
            {
                var d = ReactorDesign.FromBody(c, i, out var bwhy);
                if (d == null || d.Bore != start.Bore || !d.Pieces.SequenceEqual(start.Pieces))
                {
                    Console.WriteLine($"  read from piece {i}: {(d == null ? bwhy : d.About())}");
                    same = false;
                }
            }
            Say(same, $"read back from each of its {c.PartCount} pieces in the world");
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
}
