using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--pack-check</c>: welded groups on a Large Lay-down Pad, headless, in a world of its own (PackedGroups.cs): a group set down on the
/// pad goes in as one packed kind; the same group built in another order and turned a quarter goes in as the same kind; one taken out
/// becomes its group again, welded, painted and placed as before; a damaged group and a wired one are refused with their reasons; the
/// design is kept for the save. Exit code: the failures.
/// </summary>
public static class PackCheck
{
    public static int Cli(string[] args)
    {
        if (args.Any(a => a.Equals("--arm", StringComparison.OrdinalIgnoreCase)))
            return ArmCli(args);
        var fails = 0;
        void Fail(string why)
        {
            fails++;
            Console.WriteLine("FAIL " + why);
        }
        var world = new ConstructWorld();
        var pad = world.Create(new Vector3(0, 0, 0), Quaternion.Identity)!;
        world.AddPart(pad, ConstructParts.Need("Large Lay-down Pad"), Vector3.Zero, 0);
        pad.Anchored = pad.Pinned = true;
        pad.Rebuild();
        var st = world.StoreOf(pad, 0)!;

        Construct Group(bool reverse, Quaternion rot, bool damage = false)
        {
            var g = world.Create(new Vector3(0, 5, 0), rot)!;
            (string Name, Vector3 At, uint Paint)[] parts =
            [
                ("Frame Beam", Vector3.Zero, 0),
                ("Frame Block", new Vector3(0, 0, 1.25f), ConstructPaint.Rgb(200, 40, 30)),
                ("Frame Block", new Vector3(0.5f, 0, 0.75f), 0),
            ];
            if (reverse)
                Array.Reverse(parts);
            foreach (var (n, at, paint) in parts)
            {
                var i = world.AddPart(g, ConstructParts.Need(n), at, 0);
                g.Parts[i].Paint = paint;
            }
            world.AutoLinkMany(g, 0, g.PartCount);
            if (damage)
                g.Parts[0].Health *= 0.5f;
            g.Rebuild();
            Lay(g);
            return g;
        }

        // Sets a group down over the middle of the pad's hold, its lowest corner 2 cm over the hold's floor, still.
        void Lay(Construct g)
        {
            var d = pad.DefOf(0);
            Freeform.PartWorld(pad, 0, out var pp, out var pr);
            var mid = pp + Vector3.Transform(((d.RackHoldMin + d.RackHoldMax) * 0.5f) with { Y = d.RackHoldMin.Y }, pr);
            var low = float.MaxValue;
            for (var i = 0; i < g.PartCount; i++)
            {
                Freeform.PartWorld(g, i, out var at, out var rot);
                var pd = g.DefOf(i);
                for (var b = 0; b < pd.SolidBoxes; b++)
                    for (var k = 0; k < 8; k++)
                    {
                        var bx = pd.Boxes[b];
                        var corner = bx.Center + new Vector3((k & 1) != 0 ? bx.Half.X : -bx.Half.X, (k & 2) != 0 ? bx.Half.Y : -bx.Half.Y, (k & 4) != 0 ? bx.Half.Z : -bx.Half.Z);
                        low = MathF.Min(low, (at + Vector3.Transform(corner, rot)).Y);
                    }
            }
            var shift = new Vector3(mid.X - g.WorldCom.X, mid.Y + 0.02f - low, mid.Z - g.WorldCom.Z);
            g.Pos += shift;
            g.Vel = g.AngVel = Vector3.Zero;
        }

        var g1 = Group(false, Quaternion.Identity);
        var before = Parts(g1);
        var links = g1.LinkCount;
        Console.WriteLine($"group 1: {g1.PartCount} parts, {links} welds; on the pad: {ConstructLifters.PadWhy(world, pad, 0, g1) ?? "taken"}");
        if (ConstructLifters.PadTakeInNow(world, pad, 0) != 1)
            Fail($"group 1 wasn't taken in: {ConstructLifters.PadWhy(world, pad, 0, g1)}");
        var g2 = Group(true, Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2));
        Console.WriteLine($"group 2 (built the other way round, a quarter turn): {ConstructLifters.PadWhy(world, pad, 0, g2) ?? "taken"}");
        if (ConstructLifters.PadTakeInNow(world, pad, 0) != 1)
            Fail($"group 2 wasn't taken in: {ConstructLifters.PadWhy(world, pad, 0, g2)}");
        Console.WriteLine($"pad: {st.KindN} kind(s), {st.ItemCount} piece(s){(st.KindN > 0 ? $": {ConstructParts.Def(st.KindDef![0]).Name} x{st.KindCount![0]}" : "")}");
        if (st.KindN != 1 || st.ItemCount != 2)
            Fail("the two groups should be one kind, two pieces");
        if (world.Get(g1.Id) != null || world.Get(g2.Id) != null)
            Fail("a group taken in is still in the world");

        var bad = Group(false, Quaternion.Identity, damage: true);
        var why = ConstructLifters.PadWhy(world, pad, 0, bad);
        Console.WriteLine($"a damaged group: {why ?? "taken"}");
        if (why == null || !why.Contains("damaged"))
            Fail("a damaged group should be refused as damaged");
        bad.Parts[0].Health = bad.DefOf(0).Health; // (mended: no rebuild, so a reason kept from before mustn't stand)
        Lay(bad);
        why = ConstructLifters.PadWhy(world, pad, 0, bad);
        Console.WriteLine($"the same group mended: {why ?? "taken"}");
        if (why != null || ConstructLifters.PadTakeInNow(world, pad, 0) != 1)
            Fail("a mended group should be taken in");

        if (st.KindN > 0)
        {
            var pd = ConstructParts.Def(st.KindDef![0]);
            BakedParts.NoteInUse(world);
            if (!world.Baked.Contains(BakedParts.DesignOf(pd)!.Hash))
                Fail("the packed design isn't kept for the save");
            if (!world.StationTake(pad, 0, st, pd))
                Fail("couldn't take a piece off the pad");
            var out1 = world.Create(new Vector3(20, 1, 0), Quaternion.Identity)!;
            world.AddPart(out1, pd, Vector3.Zero, 0);
            out1.Rebuild();
            ConstructLifters.Scan(world, server: true);
            ConstructLifters.UnpackNow(world);
            var back = world.Bodies.FirstOrDefault(b => b.Id != pad.Id && b.PartCount > 1);
            if (back == null)
                Fail($"the piece taken out wasn't unpacked: {BakedParts.LastRefusal}");
            else
            {
                var after = Parts(back);
                Console.WriteLine($"taken out: {back.PartCount} parts, {back.LinkCount} welds");
                if (!before.SequenceEqual(after))
                {
                    Fail("the unpacked group differs:");
                    foreach (var l in before)
                        Console.WriteLine("  before " + l);
                    foreach (var l in after)
                        Console.WriteLine("  after  " + l);
                }
                if (back.LinkCount != links)
                    Fail($"{links} welds before, {back.LinkCount} after");
            }
        }
        if (st.KindN > 0)
        {
            // A packed piece welded onto another body before it was unpacked comes off as its group.
            var pd = ConstructParts.Def(st.KindDef![0]);
            world.StationTake(pad, 0, st, pd);
            var host = world.Create(new Vector3(-20, 1, 0), Quaternion.Identity)!;
            world.AddPart(host, ConstructParts.Need("Frame Block"), Vector3.Zero, 0);
            world.AddPart(host, pd, new Vector3(0, 0, 0.25f - pd.BoundsMin.Z + 0.01f), 0);
            world.AutoLinkMany(host, 0, host.PartCount);
            host.Rebuild();
            var n0 = world.Bodies.Count;
            ConstructLifters.Scan(world, server: true);
            ConstructLifters.UnpackNow(world);
            Console.WriteLine($"a packed piece welded on: the host has {world.Get(host.Id)?.PartCount ?? 0} part(s), bodies {n0} -> {world.Bodies.Count}");
            if (world.Get(host.Id) is not { PartCount: 1 } || world.Bodies.Count(b => b.PartCount == 3) < 1)
                Fail("a welded-on packed piece should come off as its group");
        }
        Console.WriteLine(fails == 0 ? "pack check: passed" : $"pack check: {fails} failure(s)");
        return fails;
    }

    /// <summary>
    /// <c>--pack-check --arm</c>: a packed group carried by a Kit Plasma Arm to order (storage review brief H), headless, on the ground: two
    /// Lay-down Pads either side of the arm, a welded group packed on the first, a hand order to carry it to the second. Passes when the
    /// second pad holds it as the same packed kind and the first is empty.
    /// </summary>
    private static int ArmCli(string[] args)
    {
        var fails = 0;
        void Say(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
            fails += ok ? 0 : 1;
        }
        var place = CallOfSlop.VehicleKit.VehicleDriveCheck.Place(1);
        using var inPlace = place.In();
        var w = new ConstructWorld { CreativeRecycling = true };
        var q = new SelfTest.DriveWorld();
        float G(float x, float z) => World.Map.GroundHeight(x, z);
        Construct Put(string part, float x, float z)
        {
            var b = ConstructBuild.PlaceNew(w, ConstructParts.Need(part), new Vector3(x, G(x, z), z), 0) ?? throw new InvalidOperationException("no room for a " + part);
            b.Anchored = true;
            return b;
        }
        var aj = new ConstructBuild.GroundJob(w, ConstructBuild.FindBlueprint("Kit Plasma Arm") ?? throw new InvalidOperationException("no Kit Plasma Arm blueprint"), null);
        while (!aj.Step(2)) { }
        var arm = aj.Join(new Vector3(0, G(0, 0), 0), 0, out var awhy) ?? throw new InvalidOperationException("no room for the arm: " + awhy);
        arm.Anchored = true;
        var lifter = Enumerable.Range(0, arm.PartCount).First(i => arm.DefOf(i).Lifter != null);
        var padA = Put("Lay-down Pad", -5.5f, 0);
        var padB = Put("Lay-down Pad", 5.5f, 0);
        void Step(int ticks)
        {
            for (var k = 0; k < ticks; k++)
            {
                MoverPhysics.Clock++;
                w.Step(q, World.TickDt);
            }
        }
        Step(30);
        // The group: a beam and two blocks, welded, set down over pad A's hold and taken in.
        var g = w.Create(new Vector3(-5.5f, G(-5.5f, 0) + 3, 0), Quaternion.Identity)!;
        foreach (var (n, at) in new[] { ("Frame Beam", Vector3.Zero), ("Frame Block", new Vector3(0, 0, 1.25f)), ("Frame Block", new Vector3(0.5f, 0, 0.75f)) })
            w.AddPart(g, ConstructParts.Need(n), at, 0);
        w.AutoLinkMany(g, 0, g.PartCount);
        g.Rebuild();
        var pd0 = padA.DefOf(0);
        Freeform.PartWorld(padA, 0, out var pp, out var pr);
        var mid = pp + Vector3.Transform(((pd0.RackHoldMin + pd0.RackHoldMax) * 0.5f) with { Y = pd0.RackHoldMin.Y }, pr);
        g.Pos += new Vector3(mid.X - g.WorldCom.X, mid.Y + 0.15f - (g.WorldCom.Y - 0.125f), mid.Z - g.WorldCom.Z);
        var took = ConstructLifters.PadTakeInNow(w, padA, 0);
        var sa = w.StoreOf(padA, 0)!;
        var sb = w.StoreOf(padB, 0)!;
        Say(took == 1 && sa.KindN == 1, $"group packed on pad A: {(sa.KindN > 0 ? ConstructParts.Def(sa.KindDef![0]).Name : ConstructLifters.PadWhy(w, padA, 0, g))}");
        if (sa.KindN == 0)
            return fails;
        var kind = ConstructParts.Def(sa.KindDef![0]);
        if (args.Any(a => a.Equals("--keep", StringComparison.OrdinalIgnoreCase)))
        {
            // --keep: pad B keeps 3 of the kind, holding 1; pad A holds 3 more. No hand order: the stock target asks the arm (StockTargetsPacked.cs).
            for (var k = 0; k < 3; k++)
                w.RackPut(padA, 0, kind);
            w.RackPut(padB, 0, kind);
            ConstructConfig.Put(ref padB.Parts[0], padB.DefOf(0), CfgKey.StoreKeep, 3);
            w.StructureDirty.Add(padB.Id);
            Console.WriteLine($"  pad A {sa.ItemCount}, pad B {sb.ItemCount}, pad B keeps {StockTargets.Keep(padB, 0)}");
            var kt = 0;
            for (; kt < 90 * World.TickRate && sb.ItemCount < 3; kt++)
                Step(1);
            Console.WriteLine($"  after {kt / (float)World.TickRate:0.0} s: pad A {sa.ItemCount}, pad B {sb.ItemCount}; targets {w.StockTargetN}");
            Say(sb.ItemCount == 3, "the stock target filled pad B to 3 by the arm");
            Say(sa.ItemCount == 2, "pad A gave the 2 asked for");
            Step(20 * World.TickRate);
            Say(sb.ItemCount == 3 && sa.ItemCount == 2, $"nothing more carried once kept (A {sa.ItemCount}, B {sb.ItemCount})");
            // Nothing left to carry, and the kind known as a station's build: a Building Station beside pad B starts it.
            while (sa.ItemCount > 0 && w.StationTake(padA, 0, sa, kind)) { }
            while (sb.ItemCount > 1 && w.StationTake(padB, 0, sb, kind)) { }
            const string stationText = """
                { "format": "call-of-slop-construct-blueprint/1", "name": "Stock Station", "steps": [
                  { "part": "Foundation" },
                  { "part": "Foundation", "on": 0, "socket": "x+0", "by": "x-0" },
                  { "part": "Building Station", "on": 0, "socket": "top01", "by": "-y.0.0" },
                  { "part": "Bay Block", "on": 2, "socket": "+x.0", "by": "-x" },
                  { "part": "Bay Block", "on": 3, "socket": "+z", "by": "-z" },
                  { "part": "Bay Block", "on": 3, "socket": "+x", "by": "-x" },
                  { "part": "Bay Block", "on": 4, "socket": "+x", "by": "-x" } ] }
                """;
            var sj = new ConstructBuild.GroundJob(w, ConstructBuild.ParseBlueprint(stationText, "stock-station.json"), null);
            while (!sj.Step(2)) { }
            var sc = sj.Join(new Vector3(5.5f, G(5.5f, 20), 20), 0, out var swhy) ?? throw new InvalidOperationException("the station doesn't build: " + swhy);
            sc.Anchored = true;
            var t = Enumerable.Range(0, sc.PartCount).First(i => sc.DefOf(i).IsBuildStation);
            w.PackedMakers[kind.Name] = "Storage Corner";
            Step(12 * World.TickRate);
            var job = sc.Parts[t].Station;
            Console.WriteLine($"  pad A {sa.ItemCount}, pad B {sb.ItemCount}; the station: {(job == null ? "no job" : $"{job.Name}, {job.State}")}");
            Say(job is { Name: "Storage Corner", State: StationState.Costing or StationState.Building }, "the station beside pad B builds the group's blueprint");
            Console.WriteLine(fails == 0 ? "pack arm check: passed" : $"pack arm check: {fails} failure(s)");
            return fails;
        }
        var from = new LiftPoint { Body = padA.Id, Part = 0, Kind = LiftPointKind.Rack };
        var to = new LiftPoint { Body = padB.Id, Part = 0, Kind = LiftPointKind.Rack };
        var why = ConstructLifters.Order(w, arm, lifter, LiftOrderOp.Add, 0, (ushort)kind.Id, 1, from, to);
        Say(why == null, $"hand order to carry it to pad B: {why ?? "taken"}");
        var ticks = 0;
        for (; ticks < 60 * World.TickRate && sb.ItemCount == 0; ticks++)
            Step(1);
        Console.WriteLine($"  after {ticks / (float)World.TickRate:0.0} s: pad A {sa.ItemCount}, pad B {sb.ItemCount}; {ConstructLifters.LeadsText(w)}");
        Say(sb.ItemCount == 1 && sb.KindN == 1 && sb.KindDef![0] == kind.Id, "pad B holds the packed group as the same kind");
        Say(sa.ItemCount == 0, "pad A is empty");
        Say(w.Bodies.All(b => b.PartCount < 3 || b == arm), "no loose group left in the world");
        Console.WriteLine(fails == 0 ? "pack arm check: passed" : $"pack arm check: {fails} failure(s)");
        return fails;
    }

    /// <summary>Every part relative to the group's first Frame Beam, in its frame: name, place, turn and paint, sorted.</summary>
    private static List<string> Parts(Construct c)
    {
        var b = Array.FindIndex(c.Parts, 0, c.PartCount, p => ConstructParts.Def(p.Def).Name == "Frame Beam");
        var o = c.Parts[b].Pos;
        var inv = Rot24.Inverse(c.Parts[b].Rot);
        var l = new List<string>();
        for (var i = 0; i < c.PartCount; i++)
        {
            ref var p = ref c.Parts[i];
            var at = Rot24.Apply(inv, p.Pos - o);
            l.Add($"{c.DefOf(i).Name} {at.X:0.00},{at.Y:0.00},{at.Z:0.00} turn {Rot24.Compose(inv, p.Rot)} paint {p.Paint:x}");
        }
        l.Sort(StringComparer.Ordinal);
        return l;
    }
}

public static partial class ConstructLifters
{
    /// <summary>(--pack-check) Why pad <paramref name="part"/> won't take <paramref name="lo"/> now, or null.</summary>
    internal static string? PadWhy(ConstructWorld world, Construct c, int part, Construct lo)
    {
        Freeform.PartWorld(c, part, out var pp, out var pr);
        return TakeInWhy(world, c, part, world.StoreOf(c, part)!, pp, Quaternion.Conjugate(pr), c.Radius + Vector3.Distance(c.Pos, pp) + 2f, lo);
    }

    internal static int PadTakeInNow(ConstructWorld world, Construct c, int part) => PadTakeIn(world, c, part, PadTakesAStep);

    internal static void UnpackNow(ConstructWorld world) => UnpackWaiting(world);
}
