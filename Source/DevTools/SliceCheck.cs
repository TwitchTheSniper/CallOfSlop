using System.Globalization;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// <c>--slice-check [NAME|FILE] [--dir h|v] [--size M] [--snap on|off] [--limit oven|ovenXL|section] [--deck-piece M]</c> (DesignSlice.cs; Sean, 2026-11-28):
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
        if (Arg("--length") is { } ln && double.TryParse(ln, NumberStyles.Float, CultureInfo.InvariantCulture, out var len)) d.Slice.Length = SliceSettings.ClampLength(len);
        if (Arg("--joints") is { } jn) d.Slice.Joints = jn == "parallel" ? "parallel" : "stagger";
        if (Arg("--limit") is { } lim && SliceSettings.Limits.Contains(lim)) d.Slice.Limit = lim;
        if (Arg("--deck-piece") is { } dp && double.TryParse(dp, NumberStyles.Float, CultureInfo.InvariantCulture, out var dpl)) d.Slice.DeckPiece = Math.Clamp(dpl, 0, SliceSettings.MaxDeckPiece);

        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var r = DesignSlice.Slice(d);
        var ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        Console.WriteLine($"[slice] {d.Name}: {(d.Slice.Dir == "h" ? "horizontal" : "vertical")} bands of {d.Slice.Size:0.##} m, snap {(d.Slice.Snap ? "on" : "off")}, panels {(d.Slice.Length > 0 ? d.Slice.Length.ToString("0.##", CultureInfo.InvariantCulture) + " m" : "auto")} {d.Slice.Joints}, largest piece {d.Slice.Limit}: " +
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
        if (d.Stacked && d.Decks.Count > 0)
            Console.WriteLine("[slice]   decks: not sliced on a stacked design");
        var deckMade = 0;
        foreach (var g in r.Decks.GroupBy(x => x.Deck))
            Console.WriteLine($"[slice]   deck {g.Key + 1}: {g.Count()} strips, {g.Select(x => (x.Band, x.Copy)).Distinct().Count()} bands, widest {g.Max(x => x.L) / 100.0:0.00} m, cut corners on {g.Count(x => x.Corners.Count > 0)}, fit {string.Join(", ", g.GroupBy(x => x.Fits.Length == 0 ? "(none)" : x.Fits).Select(x => x.Key + " " + x.Count()))}");
        foreach (var st in r.Decks)
        {
            if (st.Why.Length > 0)
            {
                Console.WriteLine($"[slice] PAST LIMITS {st.Id}: {st.Why}");
                refused++;
                continue;
            }
            var bad = st.Key.StartsWith(HullLoft.CutPlatePrefix, StringComparison.Ordinal) ? HullLoft.CutRefusal(st.Key) : Extrusion.ParseKey(st.Key) is { } k ? HullLoft.StockRefusal(k) : "not an extrusion";
            if (bad != null)
            {
                Console.WriteLine($"[slice] REFUSED {st.Id}: {bad}: {st.Key}");
                refused++;
                continue;
            }
            if ((st.Key.StartsWith(Extrusion.Prefix, StringComparison.Ordinal) ? Extrusion.Parse(st.Key) : ConstructParts.Find(st.Key)) is null)
            {
                Console.WriteLine($"[slice] REFUSED {st.Id}: its part wasn't made (see callofslop.log): {st.Key}");
                refused++;
                continue;
            }
            deckMade++;
        }
        if (r.Decks.Count > 0)
        {
            var db = DesignSlice.DeckBlueprint(d, r.Decks[0].Deck, 0, out var dwhy);
            var dpath = Path.Combine(AppContext.BaseDirectory, "slice-check-deck.json");
            if (db != null)
                File.WriteAllText(dpath, db);
            Console.WriteLine($"[slice] {deckMade} deck strips made; deck {r.Decks[0].Deck + 1}'s blueprint {(db == null ? "not made: " + dwhy : dpath)}; first strip: {r.Decks[0].Key}");
        }
        var bp = SliceDecks.Blueprint(d, out var bwhy, out var dsaid); // (as "Send pieces to works" sends it: the skin and the deck pieces)
        if (dsaid.Length > 0)
            Console.WriteLine($"[slice] decks for the works: {dsaid}");
        var path = Path.Combine(AppContext.BaseDirectory, "slice-check.json");
        if (bp != null)
            File.WriteAllText(path, bp);
        Console.WriteLine($"[slice] {made} parts made, {refused} refused; blueprint {(bp == null ? "not made: " + bwhy : path)}{(bwhy.Length > 0 && bp != null ? " (" + bwhy + ")" : "")}");
        return refused;
    }
}
