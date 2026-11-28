using System.Globalization;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// <c>--slice-check [NAME|FILE] [--dir h|v] [--size M] [--snap on|off] [--limit oven|ovenXL|section]</c> (DesignSlice.cs; Sean, 2026-11-28):
/// a ship design sliced into production pieces headless: a designer template, a kept design by name or a design file (default the Zero
/// Day template). Prints the pieces' count, their sizes and the smallest machine each fits, the ones too big for the chosen largest piece,
/// and every key the game's Hull Section reader refuses (each key made into its part, as the works would). Writes the sliced blueprint to
/// slice-check.json beside the DLL (the works' test input). The exit code is the count of refused keys.
/// </summary>
public static class SliceCheck
{
    public static int Cli(string[] args)
    {
        string? Arg(string flag)
        {
            var i = Array.FindIndex(args, a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));
            return i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[i + 1] : null;
        }
        var what = Arg("--slice-check") ?? "New Horizon";
        string? json = File.Exists(what) ? File.ReadAllText(what) : ShipDesignStore.List().FirstOrDefault(x => x.Name.Equals(what, StringComparison.OrdinalIgnoreCase)).Json;
        ShipDesign d;
        try
        {
            d = json != null ? ShipDesign.FromJson(json) : DesignTemplates.Start(DesignTemplates.Starts.FirstOrDefault(n => n.Equals(what, StringComparison.OrdinalIgnoreCase)) ?? "New Horizon");
        }
        catch (FormatException e)
        {
            Console.WriteLine($"[slice] {what}: not a ship design: {e.Message}");
            return 1;
        }
        if (json == null && d.Name == "New ship")
            d.Name = what;
        if (Arg("--dir") is { } dir) d.Slice.Dir = dir == "v" ? "v" : "h";
        if (Arg("--size") is { } sz && double.TryParse(sz, NumberStyles.Float, CultureInfo.InvariantCulture, out var size)) d.Slice.Size = Math.Clamp(size, SliceSettings.MinSize, SliceSettings.MaxSize);
        if (Arg("--snap") is { } sn) d.Slice.Snap = sn != "off";
        if (Arg("--limit") is { } lim && SliceSettings.Limits.Contains(lim)) d.Slice.Limit = lim;

        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var r = DesignSlice.Slice(d);
        var ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        Console.WriteLine($"[slice] {d.Name}: {(d.Slice.Dir == "h" ? "horizontal" : "vertical")} bands of {d.Slice.Size:0.##} m, snap {(d.Slice.Snap ? "on" : "off")}, largest piece {d.Slice.Limit}: " +
            $"{r.Pieces.Count} pieces, {r.TooBig} too big for any limit, {r.Lines.Count} cut lines, in {ms:0.0} ms");
        foreach (var h in d.Hulls)
            Console.WriteLine($"[slice]   {h.Name}: runs {string.Join(", ", DesignSlice.Runs(h).Select(x => $"{x.A:0.##}..{x.B:0.##}"))} m");
        foreach (var g in r.Pieces.GroupBy(p => p.Fits.Length == 0 ? "(none)" : p.Fits))
            Console.WriteLine($"[slice]   fit {g.Key}: {g.Count()} (longest {g.Max(p => Math.Max(p.Len, p.Width)):0.00} m, widest {g.Max(p => Math.Min(p.Len, p.Width)):0.00} m)");
        foreach (var sk in r.Skipped)
            Console.WriteLine($"[slice] SKIPPED {sk}");
        var refused = r.Skipped.Count;
        var made = 0;
        foreach (var p in r.Pieces)
        {
            if (p.Why.Length > 0)
            {
                Console.WriteLine($"[slice] PAST LIMITS {p.Id}: {p.Why}");
                refused++;
                continue;
            }
            if (HullLoft.SectionOf(p.Key, out var why) is not { } sh)
            {
                Console.WriteLine($"[slice] REFUSED {p.Id}: {why}: {p.Key}");
                refused++;
                continue;
            }
            if (p.Key.Length > ConstructParts.MaxRuntimeName)
            {
                Console.WriteLine($"[slice] REFUSED {p.Id}: the key is {p.Key.Length} characters, the most {ConstructParts.MaxRuntimeName}");
                refused++;
                continue;
            }
            HullLoft.SectionFlat(sh, out var along, out var across, out _);
            if (Math.Abs(Math.Max(along, across) - Math.Max(p.Len, p.Width)) > 0.05 || Math.Abs(Math.Min(along, across) - Math.Min(p.Len, p.Width)) > 0.05)
                Console.WriteLine($"[slice]   note {p.Id}: flat {along:0.00} x {across:0.00} m in the game, {p.Len:0.00} x {p.Width:0.00} m here");
            if (ConstructParts.Find(p.Key) is null)
            {
                Console.WriteLine($"[slice] REFUSED {p.Id}: its part wasn't made (see callofslop.log): {p.Key}");
                refused++;
                continue;
            }
            made++;
        }
        var bp = DesignSlice.Blueprint(d, out var bwhy);
        var path = Path.Combine(AppContext.BaseDirectory, "slice-check.json");
        if (bp != null)
            File.WriteAllText(path, bp);
        Console.WriteLine($"[slice] {made} parts made, {refused} refused; blueprint {(bp == null ? "not made: " + bwhy : path)}{(bwhy.Length > 0 && bp != null ? " (" + bwhy + ")" : "")}");
        return refused;
    }
}
