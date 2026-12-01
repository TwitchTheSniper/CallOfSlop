using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--ore-check [--map NAME] [--kind NAME] [--dig]</c> (docs/sandbox/constructs/gathering-and-salvage.md "Ore bodies"): a Sandbox
/// world's ore bodies, headless. Per kind: its deposits and what they hold, then the deposit nearest the world's first spawn in
/// words and as a section (cover dots, ore by the kind's letter, gas as ~), and with <c>--dig</c> a hand-drill column dug down
/// through its body on the real dug ground, scoop by scoop: what came out as ore and what as spoil. The default map is the
/// Proving Ground; a planetoid works the same (<c>--map Caledon</c>). Nothing is saved; the dug ground is cleared after.
/// </summary>
public static class OreCheck
{
    public static int Run(string[] args)
    {
        using var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true }; // (Console goes to the log file)
        Console.SetOut(stdout);
        string? Flag(string name) => args.SkipWhile(a => !a.Equals(name, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        var mapName = Flag("--map") ?? "Proving Ground";
        var only = Flag("--kind");
        var dig = args.Any(a => a.Equals("--dig", StringComparison.OrdinalIgnoreCase));
        var table = ResourceTable.Current;
        if (table.Problem.Length > 0)
        {
            Console.WriteLine($"REFUSED: Resources.json: {table.Problem}");
            return 1;
        }
        if (Maps.Find(mapName) is not { } map || map.Resources is not { } field)
        {
            Console.WriteLine($"ERROR: no Sandbox map \"{mapName}\"");
            return 1;
        }
        map.RestoreProps();
        World.SetMap(map);
        var failures = 0;
        try
        {
            var spawn = map.Spawns.Count > 0 ? map.Spawns[0] : Vector3.Zero;
            Console.WriteLine($"OK: '{map.Name}': {field.DepositCount} deposits ({field.Summary()})");
            for (var k = 0; k < table.Kinds.Count; k++)
            {
                var kind = table.Kinds[k];
                if (kind.Surface || only != null && !kind.Name.Equals(only, StringComparison.OrdinalIgnoreCase))
                    continue;
                long total = 0;
                int count = 0, nearest = -1;
                var best = float.MaxValue;
                for (var i = 0; i < field.DepositCount; i++)
                {
                    if (field.KindOf(i) != kind)
                        continue;
                    count++;
                    total += field.TotalOf(i);
                    var dist = Vector3.DistanceSquared(field.MiddleOf(i), spawn);
                    if (dist < best)
                        (best, nearest) = (dist, i);
                }
                Console.WriteLine();
                Console.WriteLine($"{kind.Name} ({kind.Body?.Family.ToString().ToLowerInvariant()}): {count} deposits, {total:N0} {kind.Material} in all" + (count > 0 ? $", {total / count:N0} each" : ""));
                if (nearest < 0)
                    continue;
                Console.WriteLine($"  nearest the spawn ({MathF.Sqrt(best):0} m): {field.BodyText(nearest)}");
                Section(field, nearest, kind);
                if (dig && !(kind.Body?.DrillOnly ?? false))
                    failures += DigColumn(map, field, nearest, kind) ? 0 : 1;
            }
        }
        finally
        {
            map.RestoreProps();
            World.SetMap(Maps.All[0]);
        }
        Console.WriteLine(failures == 0 ? "\nore check: done" : $"\nore check: {failures} FAILED");
        return failures;
    }

    /// <summary>A section through a deposit: across a bed (its dip shows), along anything else; depth down, the ground as built on top.</summary>
    private static void Section(ResourceField field, int di, ResourceKind kind)
    {
        const int cols = 72, rows = 18;
        var (ra, rb) = field.PlanOf(di);
        var across = kind.Body?.Family == OreFamily.Bed;
        var half = (across ? rb : ra) * 1.3f;
        var deep = MathF.Min(240, field.DeepestOf(di) + 6);
        var letter = char.ToUpperInvariant(kind.Material[0]);
        Console.WriteLine($"  section {(across ? "across" : "along")} it, {2 * half:0} m wide, 0 to {deep:0} m down:");
        Span<char> line = stackalloc char[cols];
        for (var r = 0; r < rows; r++)
        {
            var depth = (r + 0.5f) / rows * deep;
            for (var c = 0; c < cols; c++)
            {
                var t = ((c + 0.5f) / cols * 2 - 1) * half;
                var p = across ? field.PointIn(di, 0, t, depth) : field.PointIn(di, t, 0, depth);
                var ore = field.OreAt(p, out _, out var at);
                line[c] = ore == null ? '.' : at != di ? '+' : ore.Body?.DrillOnly == true ? '~' : letter;
            }
            Console.WriteLine($"  {depth,6:0.0} m |{line}|");
        }
    }

    /// <summary>A hand-drill column down through a deposit's body on the real dug ground: ore and spoil, scoop by scoop. False when no ore came out.</summary>
    private static bool DigColumn(Map map, ResourceField field, int di, ResourceKind kind)
    {
        IDigGround? e = map.Terrain is { } t ? t.Edits : map.Planetoid?.Edits;
        if (e == null)
        {
            Console.WriteLine("  dig: this map has no ground to dig");
            return true;
        }
        var table = DiggingTable.Current;
        // The richest column of the body near the top: where a player would start (on the map, not past its edge).
        var (ra, rb) = field.PlanOf(di);
        var (bestScore, bestDepth, ba, bb) = (float.MinValue, float.MaxValue, 0f, 0f);
        for (var j = -6; j <= 6; j++)
            for (var i = -6; i <= 6; i++)
            {
                float a = i / 7f * ra, b = j / 7f * rb;
                var top = field.PointIn(di, a, b, 0);
                if (map.Planetoid == null && (MathF.Abs(top.X) > map.HalfX - 10 || MathF.Abs(top.Z) > map.HalfZ - 10))
                    continue;
                var first = float.NaN;
                var hits = 0;
                for (var d = 0.5f; d < 80 && (float.IsNaN(first) || d < first + 6); d += 0.5f)
                    if (field.OreAt(field.PointIn(di, a, b, d), out _, out var at) != null && at == di)
                    {
                        if (float.IsNaN(first))
                            first = d;
                        hits++;
                    }
                if (!float.IsNaN(first) && hits - first * 0.1f > bestScore)
                    (bestScore, bestDepth, ba, bb) = (hits - first * 0.1f, first, a, b);
            }
        if (bestDepth == float.MaxValue)
        {
            Console.WriteLine("  dig: no ore within 80 m of the surface on the map: FAILED");
            return false;
        }
        var radius = table.ScoopRadius;
        var stop = bestDepth + 6;
        Span<float> vol = stackalloc float[(int)GroundKind.COUNT];
        var spoil = new float[(int)GroundKind.COUNT];
        var (ore, other, oreFrom, scoops) = (0f, 0f, float.NaN, 0);
        var left = field.LeftOf(di);
        Console.WriteLine($"  dig: a ground drill column at {ba:0}, {bb:0} m in the deposit's frame (ore from {bestDepth:0.0} m), {radius} m scoops to {stop:0.0} m:");
        for (var d = radius * 0.5f; d < stop; d += radius * 0.75f)
        {
            var op = new DigOp(DigKind.Scoop, field.PointIn(di, ba, bb, d), radius).Quantised;
            var total = e.Measure(in op, table.Ground, table.StoneDepth, vol);
            if (total <= 0)
                continue;
            var share = field.OreCut(op.At, op.Radius, out var take) ? take.Share : 0f;
            if (e.Apply(op) == 0)
                continue;
            scoops++;
            var got = share > 0 ? take.UnitsIn(total) : 0;
            if (got > 0 && take.Deposit == di && float.IsNaN(oreFrom))
                oreFrom = d;
            if (got > 0)
                field.TakeOre(take.Deposit, (int)got);
            if (take.Deposit == di)
                ore += got;
            else
                other += got;
            for (var k = 0; k < vol.Length; k++)
                spoil[k] += vol[k] * (1 - share) * table.Units[k];
        }
        var spoilText = string.Join(", ", Enumerable.Range(0, spoil.Length).Where(k => spoil[k] >= 1).Select(k => $"{spoil[k]:0} {DiggingTable.KindNames[k]}"));
        Console.WriteLine($"  dig: {scoops} scoops gave {ore:0} {kind.Material} (first at {oreFrom:0.0} m){(other > 0 ? $", {other:0} ore of other deposits over it" : "")} and {(spoilText.Length > 0 ? spoilText : "no spoil")}; the deposit went from {left:N0} to {field.LeftOf(di):N0}");
        return ore > 0;
    }
}
