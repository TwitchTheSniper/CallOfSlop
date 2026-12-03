using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--ore-check [--map NAME] [--kind NAME] [--dig] [--drill [--seconds S]]</c> (docs/sandbox/constructs/gathering-and-salvage.md "Ore bodies"): a Sandbox
/// world's ore bodies, headless. Per kind: its deposits and what they hold, then the deposit nearest the world's first spawn in
/// words and as a section (cover dots, ore by the kind's letter, gas as ~), and with <c>--dig</c> a hand-drill column dug down
/// through its body on the real dug ground, scoop by scoop: what came out as ore and what as spoil; with <c>--drill</c> the shipped
/// Rotary Drill Rig (the drill kit) stood over the same column in a creative world, its hopper emptied as a chute would, run for S
/// seconds (default 1200): its bore and its draw minute by minute; <c>--core</c> fits it with a Core Crown instead (a core hole: brief K6),
/// prints its core log and reads the log back through the save and the wire. The default map is the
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
        var drill = args.Any(a => a.Equals("--drill", StringComparison.OrdinalIgnoreCase));
        _core = args.Any(a => a.Equals("--core", StringComparison.OrdinalIgnoreCase));
        var drillSeconds = float.TryParse(Flag("--seconds"), System.Globalization.CultureInfo.InvariantCulture, out var ds) ? ds : 1200f;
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
                if (drill)
                    failures += DrillColumn(map, field, nearest, kind, drillSeconds) ? 0 : 1;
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

    /// <summary>The richest column of a deposit's body near the top: where a player would start (on the map, not past its edge).</summary>
    private static bool RichColumn(Map map, ResourceField field, int di, out float ba, out float bb, out float bestDepth)
    {
        var (ra, rb) = field.PlanOf(di);
        var bestScore = float.MinValue;
        (bestDepth, ba, bb) = (float.MaxValue, 0f, 0f);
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
        return bestDepth != float.MaxValue;
    }

    /// <summary>
    /// The Rotary Drill Rig (the drill kit's blueprint) built over a deposit's richest column, anchored, with its bit's foot just
    /// under the ground as built (a planetoid's ground by its own up: the rig stands as built, so only flat ground is fair). Null,
    /// with why, when there is no such column, blueprint or rig. The self-test's "Gathering" stands it too.
    /// </summary>
    internal static Construct? StandRig(Map map, ConstructWorld w, ResourceField field, int di, out int head, out ConstructDrillRig.Rig rig,
        out float ba, out float bb, out float oreFrom, out string why)
    {
        head = -1;
        rig = default;
        if (!RichColumn(map, field, di, out ba, out bb, out oreFrom))
        {
            why = "no ore within 80 m of the surface on the map";
            return null;
        }
        if (ConstructBuild.FindBlueprint("Rotary Drill Rig") is not { } bp)
        {
            why = "no Rotary Drill Rig blueprint";
            return null;
        }
        var top = field.PointIn(di, ba, bb, 0);
        if (ConstructBuild.Build(w, bp, top + new Vector3(0, 8, 0), Quaternion.Identity, out why) is not { } c)
        {
            why = $"the rig didn't build ({why})";
            return null;
        }
        c.Anchored = true;
        c.Vel = Vector3.Zero;
        head = ConstructDrillRig.HeadOf(c);
        if (head < 0 || !ConstructDrillRig.Find(w, c, head, out rig) || rig.Bit < 0 || rig.Hopper < 0)
        {
            why = "the rig has no head, bit or hopper";
            w.Remove(c);
            return null;
        }
        ref var bp0 = ref c.Parts[rig.Bit];
        var bd = bp0.D;
        c.WorldFrame(bp0.Seg, out var q, out var t);
        var foot = t + Vector3.Transform(bp0.Pos + Rot24.Apply(bp0.Rot, new Vector3((bd.BoundsMin.X + bd.BoundsMax.X) * 0.5f, bd.BoundsMin.Y, (bd.BoundsMin.Z + bd.BoundsMax.Z) * 0.5f)), q);
        var ground = field.Terrain is { } tr ? DrillShaft.Surface(tr, foot.X, foot.Z) : field.Ground(foot.X, foot.Z);
        c.Pos += new Vector3(0, ground - 0.1f - foot.Y, 0);
        why = "";
        return c;
    }

    /// <summary>
    /// The Rotary Drill Rig (the drill kit's blueprint) stood with its bit's foot at the ground over a deposit's richest column, in a
    /// creative world, for <paramref name="seconds"/> of its 10 Hz gather step: its bore and draw a minute at a time, its hopper emptied
    /// each step as a chute would. False when it drew no ore of the deposit.
    /// </summary>
    private static bool _core;

    private static bool DrillColumn(Map map, ResourceField field, int di, ResourceKind kind, float seconds)
    {
        var w = new ConstructWorld { Resources = field, CreativeRecycling = true };
        if (StandRig(map, w, field, di, out var head, out var rig, out var ba, out var bb, out var oreFrom, out var why) is not { } c)
        {
            Console.WriteLine($"  drill: {why}: FAILED");
            return false;
        }
        if (_core)
            c.Parts[rig.Bit].Def = ConstructParts.Need("Core Crown").Id; // (the Bit die's bits are one size: the crown sits where the tricone did)
        var st = w.StoreOf(c, head)!;
        var hopper = w.StoreOf(c, rig.Hopper)!;
        var left = field.LeftOf(di);
        Console.WriteLine($"  drill: a Rotary Drill Rig ({rig.BitAcross:0.##} m bit, rods to {rig.Reach:0.#} m) at {ba:0}, {bb:0} m in the deposit's frame, ore from {oreFrom:0.0} m:");
        var got = 0;
        var mat = RecyclingTable.Current.IdOf(kind.Material);
        var ticks = (int)(seconds * World.TickRate);
        string Look() => ConstructDrillRig.Look(w, c, head, c.Parts[head].D, st);
        for (var k = 0; k < ticks; k++)
        {
            ConstructGatherer.Step(w);
            if (hopper.Amount > 0)
            {
                if (hopper.Material == mat)
                    got += hopper.Amount;
                hopper.Amount = 0; // (a chute takes it on)
            }
            if ((k + 1) % (World.TickRate * 60) == 0)
                Console.WriteLine($"    {(k + 1) / World.TickRate / 60,3} min: {Look()}, {got} {kind.Material} drawn");
        }
        Console.WriteLine($"  drill: {seconds / 60:0.#} min drew {got} {kind.Material}; the deposit went from {left:N0} to {field.LeftOf(di):N0}{(got > 0 ? "" : ": FAILED")}");
        return got > 0 & (!_core || CoreLogBack(w.CoreLogs, rig.Reach));
    }

    /// <summary>The core rig's log: printed, its depth against the rods' reach, and read back through the save's bytes and the wire's.</summary>
    private static bool CoreLogBack(CoreLogSet set, float reach)
    {
        if (set.Logs.Count != 1)
        {
            Console.WriteLine($"  core: {set.Logs.Count} logs, not one: FAILED");
            return false;
        }
        var l = set.Logs[0];
        Console.WriteLine($"  core: {l.Describe()}");
        var ok = l.Depth >= MathF.Min(reach, CoreLogSet.MaxSamples * CoreLogSet.Step) - CoreLogSet.Step;
        var saved = new CoreLogSet();
        saved.Load(set.SaveBytes());
        var w = new PacketWriter();
        w.Begin(Msg.CoreLogs);
        CoreLogSet.Write(w, l);
        var sent = new CoreLogSet();
        var r = new PacketReader(w.Span[1..]);
        var read = sent.Read(ref r);
        bool Same(CoreLog? b) => b != null && b.Id == l.Id && b.Collar == l.Collar && b.Down == l.Down && b.Count == l.Count
            && l.Material.AsSpan(0, l.Count).SequenceEqual(b.Material.AsSpan(0, b.Count)) && l.Grade.AsSpan(0, l.Count).SequenceEqual(b.Grade.AsSpan(0, b.Count)) && l.Hard.AsSpan(0, l.Count).SequenceEqual(b.Hard.AsSpan(0, b.Count));
        ok &= read && Same(saved.Get(l.Id)) && Same(sent.Get(l.Id)) && saved.NextId == set.NextId;
        Console.WriteLine($"  core: {l.Depth:0.#} m logged of {reach:0.#} m reach; save {(Same(saved.Get(l.Id)) ? "same" : "DIFFERS")}, wire {(read && Same(sent.Get(l.Id)) ? "same" : "DIFFERS")}{(ok ? "" : ": FAILED")}");
        return ok;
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
        if (!RichColumn(map, field, di, out var ba, out var bb, out var bestDepth))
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
