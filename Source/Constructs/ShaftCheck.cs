using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--shaft-check [--map NAME] [--depth M] [--bit CM] [--hours H]</c> (terrain brief K5; docs/sandbox/constructs/gathering-and-salvage.md "Shafts and hoists"): a mine
/// shaft sunk and hoisted, headless, on Tangle (or <c>--map</c>) beside the levite pipe nearest its middle. A Rotary Head, pressed bit (600 cm by default), rods and
/// Collar Hopper bore the shaft to <c>--depth</c> (120 m) through the real dug ground, its spoil emptied from the hopper each step as a chute
/// would; then a headframe (two Hoist Drums and two Sheaves on an anchored body), Shaft Guides down the wall, a full Skip wound up from the
/// foot and tipped into a Materials Bin beside the headframe, and a Cage paid down to the foot and wound back up, both measured for swing.
/// Nothing is saved; the dug ground is cleared after. Exit code: the failures.
/// </summary>
public static class ShaftCheck
{
    private static int _fails;

    private static void Say(bool ok, string what)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        _fails += ok ? 0 : 1;
    }

    public static int Run(string[] args)
    {
        using var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true }; // (Console goes to the log file)
        Console.SetOut(stdout);
        string? Flag(string f) => args.SkipWhile(a => !a.Equals(f, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
        float Num(string f, float def) => float.TryParse(Flag(f), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : def;
        var depth = Num("--depth", 120);
        var bitCm = (int)Num("--bit", 600);
        _fails = 0;
        var mapName = Flag("--map") ?? "Tangle"; // (a flat map digs only 24 m under its lowest ground: TerrainEdits.BedrockDepth)
        if (Maps.Find(mapName) is not { } map || map.Resources is not { } field || map.Terrain == null && map.Planetoid == null)
        {
            Console.WriteLine($"shaft check: no map \"{mapName}\" with ore bodies and ground");
            return 1;
        }
        map.RestoreProps();
        World.SetMap(map);
        try
        {
            var w = new ConstructWorld { Resources = field, CreativeRecycling = true };
            if (Sink(Num, w, field, map, depth, bitCm, out var collar, out var rot, out var dug))
                Hoist(w, collar, rot, dug);
        }
        catch (Exception e)
        {
            Say(false, $"threw {e}");
        }
        finally
        {
            map.RestoreProps();
            World.SetMap(Maps.All[0]);
        }
        Console.WriteLine(_fails == 0 ? "\nshaft check: done" : $"\nshaft check: {_fails} FAILED");
        return _fails;
    }

    private static ConstructPartDef? Part(string key)
    {
        var d = ConstructParts.Find(key);
        if (d == null)
            Say(false, $"no part \"{key}\"");
        return d;
    }

    /// <summary>The levite pipe nearest the spawn, and a collar beside it: 1 m of rock between the shaft's wall and the pipe at any depth.</summary>
    private static bool Beside(ResourceField field, float radius, out int di, out Vector3 top)
    {
        di = -1;
        top = default;
        var best = float.MaxValue;
        for (var i = 0; i < field.DepositCount; i++)
            if (field.KindOf(i).Name == "levite seam" && Vector3.DistanceSquared(field.MiddleOf(i), field.Planet is { } pl ? pl.Center + Vector3.UnitY * (float)pl.Radius : Vector3.Zero) is var d && d < best)
                (best, di) = (d, i);
        if (di < 0)
            return false;
        for (var a = 0f; a < 120; a += 1)
        {
            var any = false;
            for (var d = 10f; d < 200 && !any; d += 4)
                any = field.OreAt(field.PointIn(di, a, 0, d), out _, out var at) != null && at == di;
            if (any)
                continue;
            top = field.PointIn(di, a + radius + 1, 0, 0);
            return true;
        }
        return false;
    }

    /// <summary>The shaft sunk: a big-bit rig stood beside the pipe, run until its bore ops reach the depth.</summary>
    private static bool Sink(Func<string, float, float> Num, ConstructWorld w, ResourceField field, Map map, float depth, int bitCm, out Vector3 collar, out Quaternion rot, out float dug)
    {
        collar = default;
        rot = Quaternion.Identity;
        dug = 0;
        var bitKey = $"Pressed Part (bit.tricone round {bitCm}x{bitCm}x{bitCm * 6 / 5 / 5 * 5} steel)";
        var headAcross = Math.Clamp(bitCm * 2, 50, 1200);
        var headKey = $"Pressed Part (drive.rotaryhead solid {headAcross}x{headAcross}x{Math.Min(1600, headAcross * 7 / 5 / 5 * 5)} steel)";
        var rodAcross = Math.Clamp((bitCm / 4 + 4) / 5 * 5, 10, 180);
        var rodKey = $"Pressed Part (shaft.drillrod round {rodAcross}x{rodAcross}x3200 steel)";
        const string hopperKey = "Pressed Part (tank.collarhopper hollow 300x300x300 steel)";
        if (Part(bitKey) is not { } bit || Part(headKey) is not { } head || Part(rodKey) is not { } rod || Part(hopperKey) is not { } hopper)
            return false;
        var radius = Math.Clamp(bitCm / 200f, GroundBore.MinRadius, GroundBore.MaxRadius);
        if (!Beside(field, radius, out var di, out var top))
        {
            Say(false, $"no levite pipe on {map.Name}");
            return false;
        }
        Console.WriteLine($"shaft check: beside {field.BodyText(di)}");
        Console.WriteLine($"  collar at {top.X:0}, {top.Z:0}: a {bitCm / 100f:0.##} m bit, {headKey}, {rodKey}");
        var up = field.Planet is { } planet ? Vector3.Normalize(top - planet.Center) : Vector3.UnitY;
        rot = ConstructRide.TurnBetween(Vector3.UnitY, up);
        var c = w.Create(top + up * 20, rot)!;
        var hd = w.AddPart(c, head, Vector3.Zero, 0);
        var rods = (int)MathF.Ceiling((depth + 2) / 32f);
        for (var k = 0; k < rods; k++)
            w.AddPart(c, rod, new Vector3(4 + 2 * k, 0, 0), 0); // (racked beside the head: the string's reach is its rods')
        var hp = w.AddPart(c, hopper, new Vector3(-6, 0, 0), 0);
        var bp = w.AddPart(c, bit, new Vector3(0, -14, 0), 0);
        c.Anchored = true;
        c.Rebuild();
        // Its bit's foot 0.1 m into the ground as built.
        ref var b0 = ref c.Parts[bp];
        var bd = b0.D;
        c.WorldFrame(b0.Seg, out var q, out var t);
        var foot = t + Vector3.Transform(b0.Pos + Rot24.Apply(b0.Rot, new Vector3((bd.BoundsMin.X + bd.BoundsMax.X) * 0.5f, bd.BoundsMin.Y, (bd.BoundsMin.Z + bd.BoundsMax.Z) * 0.5f)), q);
        float under; // (how far under the ground as built its foot is, as ConstructDrillRig.Foot reads it)
        if (field.Planet is { } fp)
        {
            var rel = foot - fp.Center;
            var dir = Vector3.Normalize(rel);
            under = (float)(fp.Radius + fp.HeightAt(dir.X, dir.Y, dir.Z)) - rel.Length();
        }
        else
            under = DrillShaft.Surface(map.Terrain!, foot.X, foot.Z) - foot.Y;
        c.Pos += up * (under - 0.1f);
        c.Vel = Vector3.Zero;
        if (!ConstructDrillRig.Find(w, c, hd, out var rig))
        {
            Say(false, "the rig found no bit");
            return false;
        }
        Console.WriteLine($"  rig: {rig.BitAcross:0.##} m bit worked at {rig.Worked:0.##} m (limit {rig.Limit}), {rig.Rods} rods to {rig.Reach:0} m");
        Say(rig.Worked >= DiggingTable.Current.ShaftMinBit, $"the bit works at {DiggingTable.Current.ShaftMinBit} m or more: it digs a shaft");
        if (Game.DigGround is not { } g)
        {
            Say(false, "the map has no ground to dig");
            return false;
        }
        var ops = 0;
        long opTicks = 0, worstOp = 0;
        w.DrillDig = op =>
        {
            ops++;
            var s = Stopwatch.GetTimestamp();
            var n = g.Apply(op.Quantised);
            var e = Stopwatch.GetTimestamp() - s;
            opTicks += e;
            worstOp = Math.Max(worstOp, e);
            return n;
        };
        var st = w.StoreOf(c, hd)!;
        var hs = w.StoreOf(c, hp)!;
        var spoil = new Dictionary<byte, long>();
        var tbl = RecyclingTable.Current;
        var steps = 0;
        var maxSteps = (int)(Num("--hours", 8) * 3600 * World.TickRate / ConstructGatherer.Every); // (eight hours of the 10 Hz gather step at most)
        double worstStep = 0;
        long stepBytes = 0;
        var watch = new Stopwatch();
        ConstructDrillRig.Bore? bore = null;
        for (; steps < maxSteps; steps++)
        {
            w.GatherTicks = ConstructGatherer.Every - 1;
            var b = GC.GetAllocatedBytesForCurrentThread();
            watch.Restart();
            ConstructGatherer.Step(w);
            if (steps >= 100)
                worstStep = Math.Max(worstStep, watch.Elapsed.TotalMilliseconds); // (the first steps: the JIT)
            stepBytes += GC.GetAllocatedBytesForCurrentThread() - b;
            if (hs.Amount > 0)
            {
                spoil[hs.Material] = spoil.GetValueOrDefault(hs.Material) + hs.Amount;
                hs.Amount = 0; // (a chute takes it on)
            }
            bore ??= ConstructDrillRig.BoreOf(w, c, hd);
            if (bore != null && bore.DugTo >= depth || steps > 600 && bore == null)
                break;
        }
        dug = bore?.DugTo ?? 0;
        collar = bore?.Collar ?? top;
        var spoilText = string.Join(", ", spoil.Select(kv => $"{kv.Value:N0} {tbl.NameOf(kv.Key)}"));
        var minutes = steps * ConstructGatherer.Every / (float)World.TickRate / 60;
        var ms = (double)opTicks / Stopwatch.Frequency * 1000;
        Console.WriteLine($"  sunk: {dug:0} m in {minutes:0} min of game time, {ops} bore ops ({ms / Math.Max(1, ops):0.00} ms each, the worst {(double)worstOp / Stopwatch.Frequency * 1000:0.00} ms); the worst gather step {worstStep:0.00} ms, {stepBytes / Math.Max(1, steps)} B a step");
        Console.WriteLine($"  spoil into the Collar Hopper: {spoilText}");
        Say(bore?.Deposit < 0, "it went on down through ore (a shaft doesn't stop to draw)");
        Say(dug >= depth - 0.01f, $"the shaft reached {depth:0} m");
        Say(spoil.Count > 0, "its spoil came up the string");
        // The shaft as dug: open down its axis, a wall at its radius.
        if (map.Terrain is { } tr)
        {
            var floor = tr.GroundBelow(collar.X, collar.Z, collar.Y + 1);
            var wall = tr.GroundBelow(collar.X + radius + 0.8f, collar.Z, collar.Y + 1);
            Console.WriteLine($"  the ground down the axis is at {floor - collar.Y:0.0} m, {radius + 0.8f:0.0} m out at {wall - collar.Y:0.0} m");
            Say(floor < collar.Y - dug + 2 && wall > collar.Y - 3, "the shaft is open down its axis and walled outside its radius");
        }
        // Its wall as a ray meets it, out from the axis every 5 m down, 16 ways round (the dug columns' grain, and the ray's steps).
        float near = float.MaxValue, far = 0, nearAt = 0;
        for (var d = 3f; d < dug - 1; d += 5)
            for (var k = 0; k < 16; k++)
            {
                var a = k * MathF.Tau / 16;
                var from = collar + Vector3.Transform(new Vector3(0, -d, 0), rot);
                var dir = Vector3.Transform(new Vector3(MathF.Cos(a), 0, MathF.Sin(a)), rot);
                var r = World.Query.Raycast(from, dir, 10, QueryFilter.All);
                if (r < near)
                    (near, nearAt) = (r, d);
                far = MathF.Max(far, MathF.Min(r, 10));
            }
        Console.WriteLine($"  its wall stands {near:0.00} to {far:0.00} m from its axis (the nearest {nearAt:0} m down; the bit's radius {radius:0.00} m)");
        w.Remove(c);
        return dug >= depth - 0.01f;
    }

    /// <summary>The headframe, the guides, a full Skip up and tipped, the Cage down and up. Points are in the collar's frame (y up the shaft).</summary>
    private static void Hoist(ConstructWorld w, Vector3 collar, Quaternion rot, float dug)
    {
        if (Part("Pressed Part (cable.hoistdrum round 400x400x400 steel)") is not { } drumDef || Part("Sheave") is not { } sheaveDef || Part("Switch") is not { } swDef
            || Part("Skip") is not { } skipDef || Part("Cage") is not { } cageDef || Part("Shaft Guide") is not { } guideDef || Part("Pressed Part (tank.collarhopper hollow 300x300x300 steel)") is not { } binDef)
            return;
        var up = Vector3.Transform(Vector3.UnitY, rot);
        Vector3 W(Vector3 local) => collar + Vector3.Transform(local, rot);
        float Height(Vector3 world) => Vector3.Dot(world - collar, up); // (up the shaft from its collar)
        Console.WriteLine($"hoist: a Hoist Drum's rope {drumDef.HitchChain:0} m, pull {drumDef.WinchRating / 1000:0} kN");
        // The headframe: sheaves 10 m over the collar (the skip's at -x, the cage's at +x), drums 14 m back, a switch by each, the bin.
        var hf = w.Create(collar, rot)!;
        const float frameUp = 12, side = 1f; // (the cage's 2 m car and the skip side by side in a 6 m shaft, clear of its walls)
        var sheaveS = w.AddPart(hf, sheaveDef, new Vector3(-side, frameUp, 0), 0);
        var sheaveC = w.AddPart(hf, sheaveDef, new Vector3(side, frameUp, 0), 0);
        var drumS = w.AddPart(hf, drumDef, new Vector3(-side, 1, -14), 0);
        var drumC = w.AddPart(hf, drumDef, new Vector3(side, 1, -14), 0);
        var swS = w.AddPart(hf, swDef, new Vector3(-side - 1.5f, 0.5f, -16), 0);
        var swC = w.AddPart(hf, swDef, new Vector3(side + 1.5f, 0.5f, -16), 0);
        var bin = w.AddPart(hf, binDef, new Vector3(-side - binDef.BoundsMin.X - (binDef.BoundsMax.X - binDef.BoundsMin.X) / 2, 1.5f - binDef.BoundsMin.Y, 1.6f - binDef.BoundsMin.Z), 0); // (a hopper beside where the skip's door comes to, off its way up)
        hf.Anchored = hf.Pinned = true;
        hf.Rebuild();
        foreach (var (sw, dr) in new[] { (swS, drumS), (swC, drumC) })
            if (ConstructBuild.CanWire(w, hf, sw, dr) is { } wy)
                Say(false, $"switch to drum: {wy}");
            else
                w.AddWire(hf, sw, dr);
        hf.Rebuild();
        Say(hf.LeadOf(drumS) == sheaveS && hf.LeadOf(drumC) == sheaveC, $"each drum's rope runs over its own sheave ({hf.LeadOf(drumS)}, {hf.LeadOf(drumC)})");
        // The guides: one line down the -z wall from the foot to the collar, its rungs facing the shaft.
        var gb = w.Create(collar, rot)!;
        var len = guideDef.BoundsMax.Y - guideDef.BoundsMin.Y;
        var n = 0;
        for (var y = -dug + 0.2f; y + len < 0.5f; y += len)
        {
            w.AddPart(gb, guideDef, new Vector3(0, y - guideDef.BoundsMin.Y, -2.6f - guideDef.BoundsMin.Z), 0);
            n++;
        }
        gb.Anchored = gb.Pinned = true;
        gb.Rebuild();
        Console.WriteLine($"  {n} Shaft Guides down the wall ({gb.GuideCount} ridden)");
        Say(gb.GuideCount == n, "every guide is on the body's guide list");

        // The Skip at the foot, filled with stone, coupled, wound up.
        var sheaveAt = ConstructRigs.LeadPoint(hf, sheaveS);
        var skip = Hang(w, skipDef, W(new Vector3(-side, -dug + 0.3f, 0)), rot);
        var stone = Game.MaterialOf(GroundKind.Stone);
        w.Deposit(skip, 0, ConstructStorage.Capacity(skip, 0, w.StoreOf(skip, 0)!), stone); // (loose stone fills it by volume: Recycling.json looseUnitsPerM3)
        skip.Rebuild();
        var full = w.Deposit(skip, 0, 1, stone) == 0;
        var load = w.StoreOf(skip, 0)!.Amount;
        Console.WriteLine($"  the Skip at the foot ({-dug:0} m) holds {load} stone{(full ? ", full" : "")} ({skip.Mass / 1000:0.0} t)");
        Say(full, "the Skip is full");
        if (w.CanCouple(hf, drumS, skip, 0) is { } cw)
        {
            Say(false, $"the drum doesn't couple to the skip: {cw}");
            return;
        }
        w.Couple(hf, drumS, skip, 0);
        Steps(w, 60);
        Console.WriteLine($"  hung: its eye at {Height(ConstructWorld.HitchPoint(skip, 0)):0.0} m, still {w.StoreOf(skip, 0)?.Amount} stone");
        hf.Parts[swS].State |= 1;
        float swing = 0, spin = 0, lowest = float.MaxValue;
        var tipped = false;
        var ticks = 0;
        var guided = 0;
        for (; ticks < World.TickRate * 240 && !tipped; ticks++)
        {
            w.Step(World.Query, World.TickDt);
            if (skip.GuideHold.On)
                guided++;
            Track(skip, sheaveAt, collar, up, ref swing, ref spin, ref lowest);
            if (Vector3.Distance(ConstructWorld.HitchPoint(skip, 0), sheaveAt) < ConstructShaft.TipNear - 0.5f)
                hf.Parts[swS].State &= unchecked((byte)~1); // (the winder stops it under the sheave)
            tipped = w.StoreOf(hf, bin) is { Amount: > 0 };
        }
        Steps(w, World.TickRate * 6);
        var inBin = w.StoreOf(hf, bin)?.Amount ?? 0;
        var left = w.StoreOf(skip, 0)?.Amount ?? 0;
        Console.WriteLine($"  wound up in {ticks / (float)World.TickRate:0} s to {Height(ConstructWorld.HitchPoint(skip, 0)):0.0} m, on the guides {guided * 100 / Math.Max(1, ticks)}% of it; off the line {swing:0.00} m at most, turning {spin:0.00} rad/s at most; the hopper took {inBin}, the skip holds {left}");
        Say(guided > ticks / 2, "the Skip rode the guides");
        Say(swing < 1.5f && spin < 0.2f, "it didn't swing or turn in the shaft");
        Say(inBin == load && left == 0, "it tipped its whole load into the hopper at the top");
        Say(inBin + left == load, "nothing was lost in the tip");

        // The Cage: hung under its sheave, paid down to the foot, wound back up.
        var cageSheave = ConstructRigs.LeadPoint(hf, sheaveC);
        var cage = Hang(w, cageDef, W(new Vector3(side, 0.5f, 0)), rot);
        if (w.CanCouple(hf, drumC, cage, 0) is { } cc)
        {
            Say(false, $"the drum doesn't couple to the cage: {cc}");
            return;
        }
        w.Couple(hf, drumC, cage, 0);
        Steps(w, 60);
        float cageSwing = 0, cageSpin = 0, cageLow = float.MaxValue;
        var down = 0;
        for (; down < World.TickRate * 200 && Height(ConstructWorld.HitchPoint(cage, 0)) > -dug + 4; down++)
        {
            hf.Parts[drumC].State |= ConstructWorld.WinchPaysOut;
            w.Step(World.Query, World.TickDt);
            Track(cage, cageSheave, collar, up, ref cageSwing, ref cageSpin, ref cageLow);
        }
        hf.Parts[drumC].State &= unchecked((byte)~ConstructWorld.WinchPaysOut);
        Steps(w, 60);
        hf.Parts[swC].State |= 1;
        var upTicks = 0;
        for (; upTicks < World.TickRate * 200 && Height(ConstructWorld.HitchPoint(cage, 0)) < 2; upTicks++)
        {
            w.Step(World.Query, World.TickDt);
            Track(cage, cageSheave, collar, up, ref cageSwing, ref cageSpin, ref cageLow);
        }
        hf.Parts[swC].State &= unchecked((byte)~1);
        var top = Height(ConstructWorld.HitchPoint(cage, 0));
        Console.WriteLine($"  the Cage down {down / (float)World.TickRate:0} s to {cageLow:0} m, up {upTicks / (float)World.TickRate:0} s to {top:0.0} m; off the line {cageSwing:0.00} m at most, turning {cageSpin:0.00} rad/s at most");
        Say(cageLow < -dug + 6, "the Cage went down to the foot");
        Say(top >= 2, "the Cage came back up");
        Say(cageSwing < 1.5f && cageSpin < 0.2f, "it didn't swing or turn in the shaft");
    }

    /// <summary>A rider's lowest point up the shaft, and while it is under the collar's top 6 m how far its eye is off its sheave's line and how fast it turns.</summary>
    private static void Track(Construct c, Vector3 sheave, Vector3 collar, Vector3 up, ref float swing, ref float spin, ref float lowest)
    {
        var eye = ConstructWorld.HitchPoint(c, 0);
        var h = Vector3.Dot(eye - collar, up);
        lowest = MathF.Min(lowest, h);
        if (h >= -6)
            return;
        var off = eye - sheave;
        swing = MathF.Max(swing, (off - up * Vector3.Dot(off, up)).Length());
        spin = MathF.Max(spin, c.AngVel.Length());
    }

    /// <summary>A loose Skip or Cage turned as the shaft, its eye over <paramref name="at"/> and its floor at it.</summary>
    private static Construct Hang(ConstructWorld w, ConstructPartDef def, Vector3 at, Quaternion rot)
    {
        var c = w.Create(at, rot)!;
        w.AddPart(c, def, new Vector3(-def.HitchAt.X, -def.BoundsMin.Y, -def.HitchAt.Z), 0);
        c.Rebuild();
        return c;
    }

    private static void Steps(ConstructWorld w, int ticks)
    {
        for (var t = 0; t < ticks; t++)
            w.Step(World.Query, World.TickDt);
    }
}
