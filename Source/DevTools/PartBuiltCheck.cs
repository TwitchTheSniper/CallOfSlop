using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--part-built-check [NAME] [--keep FILE]</c>: a part-built placing (Constructs/PartBuilt.json, ConstructPlans.cs) headless. The entry's
/// shipped design is built as the held spawn builds it and joined on the Proving Ground, its heaviest parts listed; then its parts are left
/// off: the plans and the loose parts beside it counted, the body read by a joined client (its Full, the ghosts on the copy), its plans
/// through a save's bytes, and each loose part fitted back at its ghost (merged in exactly where the plan says, as a socket attach does)
/// until it is whole, a client's copy read again after the first. NAME: an entry's name (default: the first entry). Exit code: failures.
/// </summary>
public static class PartBuiltCheck
{
    public static int Cli(string[] args)
    {
        var fails = 0;
        void Fail(string why)
        {
            fails++;
            Console.WriteLine($"[partbuilt] FAIL: {why}");
        }
        var at = Array.FindIndex(args, a => a.Equals("--part-built-check", StringComparison.OrdinalIgnoreCase));
        var name = at >= 0 && at + 1 < args.Length && !args[at + 1].StartsWith("--", StringComparison.Ordinal) ? args[at + 1] : "";
        var spec = name.Length > 0 ? ConstructPlans.FindShipped(name) : ConstructPlans.Shipped.FirstOrDefault();
        if (spec == null)
        {
            Fail($"no part-built entry \"{name}\" in Constructs/PartBuilt.json ({ConstructPlans.Shipped.Count} read)");
            return fails;
        }
        var listed = ShipDesignStore.List().FirstOrDefault(d => d.Shipped && d.Name.Equals(spec.Design, StringComparison.OrdinalIgnoreCase));
        if (listed.Json == null || DesignParts.Canon(listed.Json) is not { } text || DesignParts.Register(text) is not { } hash)
        {
            Fail($"\"{spec.Name}\": no shipped design \"{spec.Design}\" that reads ({DesignParts.LastRefusal})");
            return fails;
        }
        if (Maps.Find("Proving Ground") is { } yard)
        {
            yard.RestoreProps();
            World.SetMap(yard);
        }
        _ = ConstructParts.All.Count;
        var world = new ConstructWorld();
        var job = new ConstructBuild.GroundJob(world, DesignParts.BlueprintOf(hash, spec.Design));
        while (!job.Step(VehicleSpawner.SliceMs))
        {
        }
        var c = job.Body is null ? null : job.Join(ConstructWorld.Ground(World.Query, 0, 0), 0, out _);
        if (c == null)
        {
            Fail($"\"{spec.Design}\" wasn't built: {job.Why}");
            return fails;
        }
        Console.WriteLine($"[partbuilt] \"{spec.Design}\" built: {c.PartCount} parts, {c.Mass:0} kg, {c.JointCount} joints, bounds {c.LocalMin} .. {c.LocalMax}");
        foreach (var g in Enumerable.Range(0, c.PartCount).GroupBy(i => c.DefOf(i).Name).Select(g => (g.Key, N: g.Count(), Kg: g.Sum(i => c.DefOf(i).Mass))).OrderByDescending(x => x.Kg).Take(12))
            Console.WriteLine($"[partbuilt]   {g.Kg,7:0} kg  {g.N} x {(g.Key.Length > 60 ? g.Key[..60] : g.Key)}");
        for (var k = 0; k < 120; k++)
            world.Step(World.Query, World.TickDt);
        var bodies = world.Bodies.Count;
        var parts = c.PartCount;
        if (!spec.Loose)
        {
            // (an entry whose parts something else supplies, a cache's rack: put beside it here, so each can be fitted back)
            spec = spec.With(loose: true);
            Console.WriteLine("[partbuilt] (its parts are supplied elsewhere: laid beside it for this check)");
        }
        var n = ConstructPlans.Apply(world, c, spec, out var modules);
        var want = spec.Missing.Sum(m => m.Count > 0 ? m.Count : 1);
        var wantModules = spec.Modules.Sum(m => m.Count > 0 ? m.Count : 1);
        Console.WriteLine($"[partbuilt] \"{spec.Name}\": {n} part(s) left off ({modules} whole module(s); {ConstructPlans.Note(c)}), {c.PartCount} parts on it, {world.Bodies.Count - bodies} loose beside it");
        if (n == 0)
            Fail("nothing was left off");
        var inModules = world.Bodies.Where(b => b != c && b.PartCount > 1).Sum(b => b.PartCount);
        if (spec.Missing.All(m => m.Count > 0) && n - inModules != want)
            Fail($"{n - inModules} parts left off, the entry asks for {want}");
        if (spec.Modules.Count > 0 && modules == 0 || spec.Modules.All(m => m.Count > 0) && modules != wantModules)
            Fail($"{modules} modules left off, the entry asks for {wantModules}");
        if (c.PartCount != parts - n)
            Fail($"{parts - n - c.PartCount} part(s) split away with what was left off");
        if (spec.Loose && world.Bodies.Count - bodies != n - inModules + modules)
            Fail($"{world.Bodies.Count - bodies} loose bodies beside it for {n - inModules} parts and {modules} modules left off");
        if (spec.Unowned && (c.Owner != 255 || !c.Wreck))
            Fail("it isn't an unowned wreck");
        for (var k = 0; k < 120; k++)
            world.Step(World.Query, World.TickDt);
        // A joined client: the body's Full, with its plans.
        bool Client(string when)
        {
            var w = new PacketWriter(65536);
            ConstructNet.WriteFull(w, c, 1);
            var r = new PacketReader(w.Span[1..]);
            var client = new ConstructWorld();
            ConstructNet.Read(ref r, client, 0);
            var copy = client.Get(c.Id);
            var same = copy?.Plans?.Count == c.Plans?.Count && (c.Plans == null || c.Plans.Zip(copy!.Plans!).All(z => z.First.Def.Name == z.Second.Def.Name && Vector3.Distance(z.First.Pos, z.Second.Pos) < 0.006f && z.First.Rot == z.Second.Rot && z.First.Seg == z.Second.Seg));
            Console.WriteLine($"[partbuilt] a joined client {when}: {copy?.PartCount ?? 0} parts, {copy?.Plans?.Count ?? 0} ghosts ({(copy == null ? "no body" : ConstructPlans.Note(copy) ?? "whole")}), {w.Length} bytes");
            if (!same)
                Fail($"the client's copy {when} has other ghosts");
            return same;
        }
        Client("after the placing");
        // A save's bytes of the plans, read back.
        if (ConstructPlans.SaveBytes(c) is { } bytes)
        {
            var back = new ConstructWorld().Create(Vector3.Zero, Quaternion.Identity, 1)!;
            ConstructPlans.LoadBytes(back, bytes);
            if (back.Plans?.Count != c.Plans?.Count || !c.Plans!.Zip(back.Plans!).All(z => z.First.Def == z.Second.Def && z.First.Pos == z.Second.Pos && z.First.Rot == z.Second.Rot && z.First.Seg == z.Second.Seg))
                Fail("the save's copy of the plans differs");
            else
                Console.WriteLine($"[partbuilt] the save's PLAN block: {bytes.Length} bytes, {back.Plans!.Count} plans read back");
        }
        else
            Fail("no PLAN bytes for a part-built body");
        // Fitting: each loose part merged in exactly at its plan (as the attach tool's socket attach puts it), welded where its sockets meet.
        var first = true;
        // Whole modules first: each loose module seated onto an empty socket whose plan it fills (as a pull-in seats it).
        var edits = new ConstructEdits();
        foreach (var body in world.Bodies.Where(b => b != c && b.PartCount > 1).ToList())
        {
            var plug = ConstructEdits.RootPlug(body);
            var fitted = false;
            for (var si = 0; si < c.ModSockets.Length && plug >= 0 && !fitted; si++)
            {
                if (c.Dirty)
                    c.Rebuild();
                if (c.ModSockets[si].Module >= 0)
                    continue;
                var held = c.Plans?.Count ?? 0;
                if (edits.FitBody(world, 255, c, si, body, plug) is not null)
                    continue;
                c.Rebuild();
                ConstructPlans.Settle(c);
                fitted = true;
                Console.WriteLine($"[partbuilt] a module of {body.PartCount} parts seated on socket {c.DefOf(c.ModSockets[si].Plate).Name}: {held - (c.Plans?.Count ?? 0)} ghosts off");
                if (held - (c.Plans?.Count ?? 0) != body.PartCount)
                {
                    Fail($"the module seated on {c.DefOf(c.ModSockets[si].Plate).Name} took {held - (c.Plans?.Count ?? 0)} ghosts off for its {body.PartCount} parts");
                    for (var k = 0; k < (c.Plans?.Count ?? 0) && k < 6; k++)
                        Console.WriteLine($"[partbuilt]   ghost left: {c.Plans![k].Def.Name} at {c.Plans[k].Pos} turn {c.Plans[k].Rot} seg {c.Plans[k].Seg}");
                }
            }
            if (!fitted)
                Fail($"a loose module ({body.PartCount} parts) fits no empty socket");
            if (first && fitted)
                Client("after the first module seated");
            first &= !fitted;
        }
        while (c.Plans is { Count: > 0 } plans)
        {
            var pl = plans[^1];
            var loose = world.Bodies.FirstOrDefault(b => b != c && b.PartCount == 1 && b.DefOf(0).Name == pl.Def.Name);
            if (loose == null)
            {
                Fail($"no loose {pl.Def.Name} to fit");
                break;
            }
            var turn = Rot24.Compose(pl.Rot, Rot24.Inverse(loose.Parts[0].Rot));
            var plan = new JoinPlan { Other = loose, Turn = turn, Offset = pl.Pos - Rot24.Apply(turn, loose.Parts[0].Pos), Seg = pl.Seg };
            var before = c.PartCount;
            if (!world.MergeAt(c, plan))
            {
                Fail($"the {pl.Def.Name} couldn't be merged in ({world.CanMerge(c, loose)})");
                break;
            }
            ConstructBuild.AutoLink(world, c, before);
            c.Rebuild();
            if (!ConstructPlans.Settle(c))
            {
                Fail($"the {pl.Def.Name} fitted at its ghost didn't take the ghost off");
                break;
            }
            if (first)
                Client("after the first part fitted");
            first = false;
        }
        Console.WriteLine($"[partbuilt] fitted: {c.PartCount} parts ({parts} as built), {c.Plans?.Count ?? 0} missing, owner {c.Owner}, wreck {c.Wreck}");
        if (c.PartCount != parts)
            Fail($"{c.PartCount} parts once whole, {parts} as built");
        for (var k = 0; k < 120; k++)
            world.Step(World.Query, World.TickDt);
        // A tipping skip on it (DesignParts.Skips.cs): filled with iron ore, F on its lever, and what pours out.
        var lever = Enumerable.Range(0, c.PartCount).FirstOrDefault(i => DesignParts.IsSkip(c.DefOf(i)), -1);
        var skip = Enumerable.Range(0, c.PartCount).FirstOrDefault(i => c.DefOf(i).Name == ShipDesigner.DesignVehicles.SkipPart, -1);
        if (lever >= 0 && skip >= 0)
        {
            var ore = RecyclingTable.Current.IdOf("iron ore");
            c.Charge = c.ChargeCapacity; // (placed with a flat battery: charged from a power lead first, as a player does)
            var put = world.Deposit(c, skip, 2000, ore);
            for (var k = 0; k < 60; k++)
                world.Step(World.Query, World.TickDt);
            var full = world.StoreOf(c, skip)?.Amount ?? 0;
            var eye = c.ToWorld(c.Parts[lever].Pos) + Vector3.UnitY;
            var said = DesignParts.LiftUse(c, lever, eye);
            float most = 0;
            for (var k = 0; k < 12 * World.TickRate; k++)
            {
                world.Step(World.Query, World.TickDt);
                for (var j = 0; j < c.JointCount; j++)
                    most = MathF.Max(most, MathF.Abs(c.Joints[j].Angle));
            }
            var left = world.StoreOf(c, skip)?.Amount ?? 0;
            Console.WriteLine($"[partbuilt] skip: {put} iron ore put in ({full} held, {c.Mass:0} kg loaded), F on its lever: \"{said}\", tipped to {most * 180 / MathF.PI:0} deg, {left} left in it, {world.Bodies.Count - 1} other bodies");
            if (said != "")
                Fail($"F on the skip's lever: {said ?? "not a lever"}");
            if (most * 180 / MathF.PI < 55)
                Fail($"the skip tipped only to {most * 180 / MathF.PI:0} deg (it pours past 55)");
            if (left >= full)
                Fail("nothing poured out of the tipped skip");
            DesignParts.LiftUse(c, lever, eye);
            for (var k = 0; k < 6 * World.TickRate; k++)
                world.Step(World.Query, World.TickDt);
        }
        if (args.Any(a => a.Equals("--range", StringComparison.OrdinalIgnoreCase)))
            fails += Range(hash, spec.Design, Array.FindIndex(args, a => a.Equals("--cruise", StringComparison.OrdinalIgnoreCase)) is var ci and >= 0 && ci + 1 < args.Length && float.TryParse(args[ci + 1], System.Globalization.CultureInfo.InvariantCulture, out var cv) ? cv : 8f);
        Console.WriteLine(fails == 0 ? "[partbuilt] check: passed" : $"[partbuilt] check: {fails} failure(s)");
        return fails;
    }

    /// <summary>
    /// <c>--range [--cruise M/S]</c>: the design built whole on the flat drive floor and driven a round trip as the starter flatbed runs
    /// one (brief V: to the shuttle wreck and back on a charge): out empty, back with its skip full of iron ore, held at the cruise speed
    /// (default 8 m/s: the forward key let go over it, as a driver eases off), then the same flat out. Each leg is as long as Tangle's
    /// "start.track.wreck", or 3 km when that is shorter, and the track's climbs are paid out of the charge at each leg's start, as lifting the body
    /// up them through the motors (mass x gravity x height / <see cref="ConstructPower.MotorEfficiency"/>; nothing back going down), since
    /// the drive floor is flat (survival brief Q3). Each leg's charge used and what is left. Fails when the round trip at the cruise
    /// speed leaves less than <see cref="RangeReserve"/> of a full charge.
    /// </summary>
    public const float RangeReserve = 0.2f;

    /// <summary>
    /// Tangle's track to the shuttle wreck, from the map's places (Maps/Planetoids/Tangle.json): its length and the height climbed
    /// going out and coming back (m, sampled every 5 m), the steepest 20 m of it (degrees) and the gravity. False without it.
    /// </summary>
    private static bool WreckTrack(out double length, out double upOut, out double upBack, out double steepest, out float gravity)
    {
        (length, upOut, upBack, steepest, gravity) = (0, 0, 0, 0, 0);
        var file = Path.Combine(AppContext.BaseDirectory, "Maps", "Planetoids", "Tangle.json");
        if (!File.Exists(file))
            return false;
        Planetoid? p;
        try
        {
            p = MapFile.Load(File.ReadAllText(file), "Planetoids/Tangle.json", Path.GetDirectoryName(file)).Planetoid;
        }
        catch (Exception e) when (e is MapFileException or IOException or System.Text.Json.JsonException)
        {
            Console.WriteLine($"[partbuilt] --range: Tangle's map won't load ({e.Message}): a flat 3 km");
            return false;
        }
        if (p == null || !p.Places.TryGetValue("start.track.wreck", out var ll) || ll.Length < 4)
            return false;
        gravity = p.Strength;
        const double step = 5;
        var heights = new List<double>();
        for (var k = 0; k + 3 < ll.Length; k += 2)
        {
            var a = Planetoid.DirOfLatLon(ll[k], ll[k + 1]);
            var b = Planetoid.DirOfLatLon(ll[k + 2], ll[k + 3]);
            var angle = Math.Acos(Math.Clamp(Vector3.Dot(a, b), -1f, 1f));
            var n = Math.Max(1, (int)Math.Ceiling(angle * p.Radius / step));
            for (var i = k == 0 ? 0 : 1; i <= n; i++)
            {
                var d = Vector3.Normalize(Vector3.Lerp(a, b, i / (float)n));
                heights.Add(p.HeightAt(d.X, d.Y, d.Z));
            }
            length += angle * p.Radius;
        }
        var each = length / Math.Max(1, heights.Count - 1);
        for (var i = 1; i < heights.Count; i++)
        {
            var dh = heights[i] - heights[i - 1];
            if (dh > 0)
                upOut += dh;
            else
                upBack -= dh;
            var span = Math.Max(1, (int)Math.Round(20 / each));
            if (i >= span)
                steepest = Math.Max(steepest, Math.Atan(Math.Abs(heights[i] - heights[i - span]) / (span * each)) * 180 / Math.PI);
        }
        return true;
    }

    private static int Range(string hash, string name, float cruise)
    {
        var fails = 0;
        var track = WreckTrack(out var length, out var upOut, out var upBack, out var steepest, out var g);
        if (!track)
            g = 10;
        var each = Math.Max(3000, length); // (a driver wanders off the line: never under the 3 km each way the run was laid out as)
        Console.WriteLine(track
            ? $"[partbuilt] --range: Tangle's track to the wreck: {length / 1000:0.00} km, {upOut:0} m climbed going out and {upBack:0} m coming back, steepest {steepest:0} deg over 20 m, gravity {g:0.#}"
            : "[partbuilt] --range: no Tangle track to the wreck: a flat 3 km each way");
        foreach (var limit in (ReadOnlySpan<float>)[cruise, 1000f])
        {
            var q = new SelfTest.DriveWorld();
            var w = new ConstructWorld();
            var c = ConstructBuild.BuildOnGround(w, DesignParts.BlueprintOf(hash, name), Vector3.Zero, 0, out var why);
            if (c == null)
            {
                Console.WriteLine($"[partbuilt] FAIL: --range: it doesn't build: {why}");
                return 1;
            }
            for (var t = 0; t < 30; t++)
                w.Step(q, World.TickDt);
            c.Charge = c.ChargeCapacity;
            var full = c.Charge;
            c.Driver = 1;
            c.DriverSeat = c.DriveSeat;
            var skip = Enumerable.Range(0, c.PartCount).FirstOrDefault(i => c.DefOf(i).Name == ShipDesigner.DesignVehicles.SkipPart, -1);
            var legs = new List<string>();
            double total = 0;
            float top = 0;
            var flat = false;
            for (var leg = 0; leg < 2 && !flat; leg++)
            {
                if (leg == 1 && skip >= 0)
                    w.Deposit(c, skip, 2000, RecyclingTable.Current.IdOf("iron ore")); // (full of ore for the way back)
                var at = c.WorldCom;
                double dist = 0;
                var used = c.Charge;
                var climb = (float)(c.Mass * g * (leg == 0 ? upOut : upBack) / ConstructPower.MotorEfficiency / 1000); // kJ: the track's climbs
                c.Charge = MathF.Max(0, c.Charge - climb);
                var ticks = 0;
                while (dist < each && ticks < 30 * 60 * World.TickRate)
                {
                    var v = new Vector2(c.Vel.X, c.Vel.Z).Length();
                    var go = v < limit ? Buttons.Forward : 0;
                    if (c.DriveSeat >= 0)
                        c.Parts[c.DriveSeat].Keys = (ushort)((ushort)go | CPart.Occupied);
                    ConstructEdits.DriveInput(c, go, World.TickDt);
                    w.Step(q, World.TickDt);
                    var now = c.WorldCom;
                    dist += new Vector2(now.X - at.X, now.Z - at.Z).Length();
                    at = now;
                    top = MathF.Max(top, v);
                    ticks++;
                    if (c.Charge <= 0.5f)
                    {
                        flat = true;
                        break;
                    }
                }
                total += dist;
                legs.Add($"{(leg == 0 ? "out empty" : "back full")} {dist / 1000:0.00} km in {ticks / (float)World.TickRate / 60:0.0} min, {(used - c.Charge) / 1000:0.0} MJ of which {climb / 1000:0.0} climbing ({c.Mass:0} kg)");
            }
            var left = c.Charge;
            Console.WriteLine($"[partbuilt] --range {(limit < 999 ? $"at {limit:0} m/s" : "flat out")} (top {top:0.0} m/s): {string.Join("; ", legs)}; {total / 1000:0.00} km on {full / 1000:0.0} MJ, {left / 1000:0.0} MJ left ({left / MathF.Max(1, full) * 100:0}%){(flat ? ": FLAT" : "")}");
            if (limit < 999 && (flat || total < 2 * each - 1 || left < RangeReserve * full))
            {
                Console.WriteLine($"[partbuilt] FAIL: --range: the round trip at {limit:0} m/s leaves under {RangeReserve * 100:0}% of a charge");
                fails++;
            }
        }
        return fails;
    }
}
