using System.Globalization;
using System.Text.Json.Nodes;

namespace CallOfSlop;

/// <summary>
/// The frame-rate benchmark (docs/perf/BENCHMARK.md). <c>--bench [SPOTS.json] [--out FILE.json] [--frames N] [--settle N]
/// [--shots] [--storm] [--trace-ticks MS]</c> turns into a window-tool run (Program.WindowShot.cs) on the spots file's world: the opening
/// skipped, VSync and caps off, then for each spot the camera flown there with the tour's <c>view</c>
/// (Program.WindowShotTour.cs), <c>--settle</c> frames to let streaming and the GPU settle, and <c>perf</c> over
/// <c>--frames</c> frames, which with <c>--bench</c> also records the profiler's whole breakdown (PerfBench.cs). After
/// every spot the run's JSON is written again (a crash keeps the spots done). <c>--bench-compare BASE NEW [--noise PCT]</c>
/// prints two runs side by side. Spots files are in tools/bench/ (found by walking up from the exe).
/// </summary>
public static partial class Program
{
    /// <summary>The run's JSON (empty: not a benchmark run).</summary>
    private static string _benchOut = "";

    private static JsonObject? _benchMeta;

    /// <summary>--bench: the window tool's arguments for the spots file (anything else on the line is kept), or the args unchanged.</summary>
    private static string[] BenchArgs(string[] args)
    {
        var at = Array.FindIndex(args, a => a.Equals("--bench", StringComparison.OrdinalIgnoreCase));
        if (at < 0)
            return args;
        string? Val(string flag) => args.SkipWhile(a => !a.Equals(flag, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        var file = at + 1 < args.Length && !args[at + 1].StartsWith("--", StringComparison.Ordinal) ? args[at + 1] : "glacier";
        var path = BenchSpotsFile(file);
        if (path == null)
        {
            Console.Error.WriteLine($"[bench] no spots file \"{file}\" (a path, or a name in tools/bench/)");
            Environment.Exit(2);
        }
        var spec = JsonNode.Parse(File.ReadAllText(path!))!;
        var map = (string?)spec["map"] ?? "Glacier";
        var frames = int.TryParse(Val("--frames"), out var f) ? f : (int?)spec["frames"] ?? 900;
        var settle = int.TryParse(Val("--settle"), out var st) ? st : (int?)spec["settle"] ?? 900;
        var size = Val("--size") ?? (string?)spec["size"] ?? "1600x900";
        var shots = args.Any(a => a.Equals("--shots", StringComparison.OrdinalIgnoreCase));
        var calm = (bool?)spec["calm"] ?? true;
        if (args.Any(a => a.Equals("--storm", StringComparison.OrdinalIgnoreCase)))
            calm = false;
        var stem = Path.GetFileNameWithoutExtension(path);
        _benchOut = Path.GetFullPath(Val("--out") ?? Path.Combine(BenchResults(), $"{stem}-{PerfBench.Stamp()}.json"));
        var names = new List<string>();
        var script = new List<string>();
        if ((bool?)spec["survival"] ?? true)
            script.Add("skip");
        script.Add("wait 120");
        if (spec["setup"] is JsonArray setup)
            foreach (var a in setup)
                script.Add((string)a!); // (window-tool actions before the spots: tools/bench/fleet.json sets down its ships)
        foreach (var s in spec["spots"]!.AsArray())
        {
            var name = ((string?)s!["name"] ?? $"spot{names.Count + 1}").Replace(' ', '_').Replace(';', '_');
            var view = (string?)s["view"];
            var act = (string?)s["do"]; // (window-tool actions in place of a view, or after it: a spot aboard a design, "local X,Y,Z LX,LY,LZ": tools/bench/litship.json)
            if (view == null && act == null)
                throw new InvalidDataException($"{path}: spot {name} has no \"view\" or \"do\"");
            names.Add(name);
            if (view != null)
                script.Add($"view {view}");
            if (act != null)
                script.Add(act); // (after a view: "hold MoveForward 5" moves the eye while the spot measures, tools/bench/factory.json's works_walk)
            script.Add($"wait {(int?)s["settle"] ?? settle}");
            script.Add($"perf {(int?)s["frames"] ?? frames} {name}");
            if (shots)
                script.Add($"shot {name}");
        }
        var shotPath = Path.ChangeExtension(_benchOut, ".png");
        var outArgs = new List<string> { "--window-shot", shotPath, "--map", map, "--uncapped", "--size", size, "--frames", "5", "--do", string.Join("; ", script) };
        if ((bool?)spec["survival"] ?? true)
            outArgs.Add("--survival");
        if (calm)
            outArgs.Add("--calm");
        if ((string?)spec["blueprint"] is { Length: > 0 } bp)
            outArgs.AddRange(["--blueprint", bp]); // (a spots file about one build: tools/bench/factory.json)
        if ((string?)spec["design"] is { Length: > 0 } design && !args.Any(a => a.Equals("--design", StringComparison.OrdinalIgnoreCase)))
            outArgs.AddRange(["--design", design]); // (a ship design spawned and boarded; --design FILE on the command line names another)
        if ((string?)spec["start"] is { Length: > 0 } start)
            outArgs.AddRange(["--start", start]);
        // Everything else the caller gave (--save-dir, --gl-no= ...), past the bench's own flags.
        PerfBench.TraceFrame = args.Any(a => a.Equals("--trace-frame", StringComparison.OrdinalIgnoreCase));
        PerfBench.TraceTicksMs = double.TryParse(Val("--trace-ticks"), NumberStyles.Float, CultureInfo.InvariantCulture, out var tt) ? tt : 0;
        var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "--out", "--frames", "--settle", "--size", "--trace-ticks" }; // (each takes a value)
        var bare = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "--bench", "--shots", "--storm", "--trace-frame" };
        for (var i = 0; i < args.Length; i++)
        {
            if (i == at && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                i++;
                continue;
            }
            if (bare.Contains(args[i]))
                continue;
            if (own.Contains(args[i]))
            {
                i++;
                continue;
            }
            outArgs.Add(args[i]);
        }
        _benchMeta = new JsonObject
        {
            ["spotsFile"] = Path.GetFileName(path), ["map"] = map, ["calm"] = calm, ["size"] = size, ["frames"] = frames, ["settle"] = settle,
            ["when"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), ["build"] = BuildInfo.Label,
            ["machine"] = $"{Environment.ProcessorCount} threads, {Environment.OSVersion.VersionString}",
        };
        Console.WriteLine($"[bench] {names.Count} spots from {path} on {map}, {settle} frames to settle and {frames} measured each; results to {_benchOut}");
        return [.. outArgs];
    }

    /// <summary>A spots file: a path, or a name (with or without .json) in tools/bench/ above the exe.</summary>
    private static string? BenchSpotsFile(string name)
    {
        if (File.Exists(name))
            return Path.GetFullPath(name);
        var file = name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? name : name + ".json";
        for (var d = new DirectoryInfo(AppFolders.Exe); d != null; d = d.Parent)
            if (Path.Combine(d.FullName, "tools", "bench", file) is var p && File.Exists(p))
                return p;
        return null;
    }

    /// <summary>Where runs go by default: bench-results/ in the repo root above the exe (ignored by git), else beside the logs.</summary>
    private static string BenchResults()
    {
        for (var d = new DirectoryInfo(AppFolders.Exe); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "tools", "bench")))
                return Path.Combine(d.FullName, "bench-results");
        return Path.Combine(Path.GetDirectoryName(AppFolders.LogPath("x"))!, "bench-results");
    }

    /// <summary>A spot was measured: its line, and the run's file written again with it.</summary>
    private static void BenchSpotDone(PerfBench.Spot s, Game? g)
    {
        if (g != null)
        {
            s.Extra["constructs"] = g.Constructs.Bodies.Count;
            s.Extra["players"] = g.Players.Count;
            s.Extra["parts"] = g.Constructs.Bodies.Sum(b => b.PartCount);
            // The construct renderer's last frame: boxes, merged chunks drawn, parts drawn one by one, bodies culled or far.
            s.Extra["lampsLit"] = ConstructLamps.LastLit; // (the dynamic lights: lamps lit of those in reach, and every light sent to the clusters)
            s.Extra["lampsNear"] = ConstructLamps.LastNear;
            s.Extra["lightsSent"] = LightGrid.LastSent;
            s.Extra["cBoxes"] = ConstructRender.LastBoxes;
            s.Extra["cChunks"] = ConstructRender.LastMergedChunks;
            s.Extra["cWalked"] = ConstructRender.LastBatchWalked;
            s.Extra["cWalkedOffScreen"] = ConstructRender.LastWalkedCulled;
            s.Extra["cFarDetailLeftOut"] = ConstructRender.LastLodDropped;
            s.Extra["cWalkedHidden"] = ConstructRender.LastWalkedHidden;
            s.Extra["cIdleMerged"] = ConstructRender.LastDormant;
            s.Extra["cOcclusionTested"] = ConstructRender.LastOccTested;
            s.Extra["cCulled"] = ConstructRender.LastCulled;
            s.Extra["cFar"] = ConstructRender.LastLod;
            // The shadow and dark-interior passes' boxes last frame (each pass draws only the caster cells it reaches: SunShadows.DrawCells).
            s.Extra["sunBoxes"] = SunShadows.LastBoxes;
            s.Extra["roomBoxes"] = RoomShade.LastBoxes;
            s.Extra["roomFarDrawn"] = RoomShade.FarDrawn; // (far dark-interior maps drawn since start: one a frame while the ring catches up)
            s.Extra["lampBoxes"] = LampShadows.LastBoxes;
            s.Extra["casterCellsSkipped"] = SunShadows.CellsSkipped;
        }
        WsSay(PerfBench.Line(s));
        if (s.FrameSections.Length > 0)
            WsSay($"[bench] {s.Name} sections (ms a frame): {s.FrameSections}");
        foreach (var t in s.SlowTicks)
            WsSay($"[bench] {s.Name} slow {t}");
        if (_benchOut.Length == 0 || _benchMeta == null)
            return;
        _benchMeta["gpu"] = RenderCaps.Renderer;
        _benchMeta["gl"] = RenderCaps.Version;
        _benchMeta["video"] = PerfBench.Video(_settings);
        _benchMeta["window"] = $"{_settings.Width}x{_settings.Height}";
        try
        {
            PerfBench.WriteJson(_benchOut, (JsonObject)_benchMeta.DeepClone());
        }
        catch (Exception e)
        {
            WsSay($"[bench] could not write {_benchOut}: {e.Message}");
        }
    }

    /// <summary>--bench-compare BASE.json NEW.json [--noise PCT]: exit code is the number of spots worse past the noise.</summary>
    private static int BenchCompare(string[] args)
    {
        var at = Array.FindIndex(args, a => a.Equals("--bench-compare", StringComparison.OrdinalIgnoreCase));
        var files = args.Skip(at + 1).TakeWhile(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
        if (files.Length != 2)
        {
            Console.Error.WriteLine("--bench-compare BASE.json NEW.json [--noise PCT]");
            return 2;
        }
        var noise = double.TryParse(args.SkipWhile(a => !a.Equals("--noise", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 5;
        using var o = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true }; // (Console.Out is the log file in this build)
        return PerfBench.Compare(files[0], files[1], noise, o);
    }
}
