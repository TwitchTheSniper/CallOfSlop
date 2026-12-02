using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--belt-check [--seconds S]</c>: bulk belts headless, in a world of their own (BulkBelts.cs): a Surge Hopper fed 500 iron ore and then 1,200
/// copper ore feeds a belt that climbs to a Belt Sorter set to iron ore; Match out's belt fills one Materials Bin, Rest out's another.
/// Prints what each bin got, the belts' runs, the step's time and what it allocated, and a wire round trip of the belts.
/// Exit code: the failures.
/// </summary>
public static class BeltCheck
{
    public static int Cli(string[] args)
    {
        var fails = 0;
        void Fail(string why)
        {
            fails++;
            Console.WriteLine("FAIL " + why);
        }
        var at = Array.FindIndex(args, a => a.Equals("--seconds", StringComparison.OrdinalIgnoreCase));
        var seconds = at >= 0 && at + 1 < args.Length && float.TryParse(args[at + 1], System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : 60f;
        var world = new ConstructWorld();
        var c = world.Create(Vector3.Zero, Quaternion.Identity)!;
        var hopper = world.AddPart(c, ConstructParts.Need("Surge Hopper"), Vector3.Zero, 0);
        var sorter = world.AddPart(c, ConstructParts.Need("Belt Sorter"), new Vector3(0.25f, 0, 8f), 0);
        var binA = world.AddPart(c, ConstructParts.Need("Materials Bin"), new Vector3(0.875f, 0, 12f), 0);
        var binB = world.AddPart(c, ConstructParts.Need("Materials Bin"), new Vector3(4.25f, 0, 8.625f), 0);
        c.Anchored = c.Pinned = true;
        var sd = c.DefOf(sorter);
        c.Parts[sorter].Setting = (byte)Math.Max(0, Array.IndexOf(sd.SettingLabels, "iron ore"));
        c.Rebuild();

        int Belt(int from, string outPort, int to, string inPort, params Vector3[] points)
        {
            var fp = (byte)c.DefOf(from).ChutePort(outPort);
            var tp = inPort.Length == 0 ? (byte)255 : (byte)c.DefOf(to).ChutePort(inPort);
            var nodes = points.Select(p => new CRouteNode { Pos = ConstructWorld.Quantise(p), Host = (ushort)from, Health = ConstructRoutes.Health(RouteType.Belt) }).ToArray();
            if (ConstructRoutes.Check(world, c, RouteType.Belt, from, fp, CRoute.NoParent, 0, default, nodes, to, tp) is { } why)
            {
                Fail($"belt {c.DefOf(from).Name} {outPort} -> {c.DefOf(to).Name}: {why}");
                return -1;
            }
            var k = ConstructRoutes.Add(world, c, RouteType.Belt, from, fp, CRoute.NoParent, 0, default, nodes, to, tp);
            c.Rebuild();
            return k;
        }
        // A climb too steep is refused.
        var steep = ConstructRoutes.Check(world, c, RouteType.Belt, hopper, (byte)c.DefOf(hopper).ChutePort("Chute out"), CRoute.NoParent, 0, default,
            new[] { new CRouteNode { Pos = new(0.875f, 0.175f, 2.5f), Host = (ushort)hopper }, new CRouteNode { Pos = new(0.875f, 2f, 3.5f), Host = (ushort)hopper }, new CRouteNode { Pos = new(0.875f, 2f, 8.625f), Host = (ushort)hopper } },
            sorter, (byte)sd.ChutePort("Chute in"));
        Console.WriteLine($"a 60 degree climb: {steep ?? "taken"}");
        if (steep == null || !steep.Contains("climbs"))
            Fail("a belt climbing 60 degrees was taken");
        var main = Belt(hopper, "Chute out", sorter, "Chute in", new(0.875f, 0.175f, 2.5f), new(0.875f, 1.6f, 7f), new(0.875f, 1.6f, 8.625f));
        var match = Belt(sorter, "Match out", binA, "", new(0.875f, 0.475f, 10f), new(0.875f, 0.95f, 11.5f), new(0.875f, 0.95f, 12f));
        var rest = Belt(sorter, "Rest out", binB, "", new(2.25f, 0.475f, 8.625f), new(3.75f, 0.95f, 8.625f), new(4.25f, 0.95f, 8.625f));
        if (main < 0 || match < 0 || rest < 0)
            return fails;
        Console.WriteLine($"belts: {c.BulkBeltCount}, main {BulkBelts.Length(c, main):0.0} m, {BulkBelts.Note(c, main)}");

        var iron = RecyclingTable.Current.IdOf("iron ore");
        var copper = RecyclingTable.Current.IdOf("copper ore");
        var ironIn = world.Deposit(c, hopper, 120, iron); // (a Materials Bin holds 150 loose ore: brief C)
        Console.WriteLine($"hopper: {ironIn} iron ore in");
        var ticks = (int)(seconds * World.TickRate);
        var watch = new Stopwatch();
        long bytes = 0;
        var copperIn = 0;
        for (var t = 0; t < ticks * 2; t++)
        {
            if (t == ticks)
            {
                Console.Write($"after {seconds:0} s: hopper {world.StoreOf(c, hopper)!.Amount}, bin A {world.StoreOf(c, binA)!.Amount}, bin B {world.StoreOf(c, binB)!.Amount}; ");
                copperIn = world.Deposit(c, hopper, 300, copper);
                Console.WriteLine($"{copperIn} copper ore in");
            }
            var b0 = t > World.TickRate ? GC.GetAllocatedBytesForCurrentThread() : 0;
            watch.Start();
            BulkBelts.Step(world);
            watch.Stop();
            if (t > World.TickRate)
                bytes += GC.GetAllocatedBytesForCurrentThread() - b0;
            world.BeltsDirty.Clear();
        }
        var a = world.StoreOf(c, binA)!;
        var b = world.StoreOf(c, binB)!;
        string Mat(CStore st) => st.Amount > 0 ? RecyclingTable.Current.NameOf(st.Material) : "-";
        Console.WriteLine($"after {seconds * 2:0} s: hopper {world.StoreOf(c, hopper)!.Amount}, bin A {a.Amount} {Mat(a)}, bin B {b.Amount} {Mat(b)}");
        for (var k = 0; k < c.RouteCount; k++)
            Console.WriteLine($"  belt {k}: {BulkBelts.Note(c, k)}");
        Console.WriteLine($"step: {watch.Elapsed.TotalMilliseconds / (ticks * 2.0) * 1000:0.0} us a tick on average, {bytes} bytes allocated after the first second");
        if (bytes > 0)
            Fail($"the belt step allocated {bytes} bytes");
        if (a.Amount == 0 || a.Material != iron)
            Fail("bin A (Match out, iron ore) got no iron ore");
        if (b.Amount > 0 && b.Material != copper)
            Fail("bin B (Rest out) got something other than copper ore");
        if (b.Amount == 0)
            Fail("bin B (Rest out) got no copper ore");

        // The wire: the belts written and read back onto the same body.
        var w = new PacketWriter();
        BulkBelts.Write(w, c);
        var units = 0f;
        for (var k = 0; k < c.RouteCount; k++)
            for (var i = 0; i < c.Routes[k].RunCount; i++)
                units += c.Routes[k].Runs[i].Units;
        var data = w.Span.ToArray();
        var rd = new PacketReader(data);
        rd.U8();
        rd.U8();
        BulkBelts.Read(ref rd, world);
        var back = 0f;
        for (var k = 0; k < c.RouteCount; k++)
            for (var i = 0; i < c.Routes[k].RunCount; i++)
                back += c.Routes[k].Runs[i].Units;
        Console.WriteLine($"wire: {data.Length} bytes, {units:0} units on the belts, {back:0} read back");
        if (MathF.Abs(units - back) > 0.01f)
            Fail("the belts' runs didn't survive the wire");
        Console.WriteLine(fails == 0 ? "belt check: ok" : $"belt check: {fails} failure(s)");
        return fails;
    }
}
