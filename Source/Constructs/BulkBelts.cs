using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>
/// The bulk belt (ore extraction kit, brief D, 2026-12-01; docs/sandbox/constructs/power-and-links.md "Bulk belts"): a routed link
/// (<see cref="RouteType.Belt"/>) that carries loose bulk from a bin, a hopper or a machine's output to a bin or a machine's input, as
/// runs of one material each, drawn as a heap riding on the rubber. It meets parts by their chute ports (<see cref="ConstructRoutes.PortType"/>),
/// and its width is set as a conveyor's is (<see cref="CRoute.ConvW"/>, the wheel while it is aimed at). Its numbers (design page, "The bulk
/// belt"): speed 2 + b m/s for a belt b metres wide, capacity 0.1 b^2 m3 a metre of belt, so 0.1 b^2 (2 + b) m3/s, and units by each
/// material's units a cubic metre of loose bulk (<see cref="UnitsPerM3"/>: a 1 m belt carries 18 iron ore a second, a 2 m one 96).
/// <para>
/// Runs, not particles: each belt keeps at most <see cref="MaxRuns"/> runs (a material, its front and back along the belt, its units),
/// stepped at 10 Hz with nothing allocated. The run at the head pours into the input; an input that takes no more stops the belt, and a
/// source that runs dry or changes material closes the run at the tail. A Belt Sorter's Match out loads only the material its setting names
/// and its Rest out everything else, so a belt carrying ore and spoil in runs is parted at its end. Clients hear the runs when they change
/// (<see cref="CBodyKind.Belts"/>) and move them on at the belt's speed between. What rides a belt isn't saved: a saved world's belts start
/// empty (their sources still hold what hadn't left).
/// </para>
/// </summary>
public static class BulkBelts
{
    public const int MaxRuns = 6; // runs on one belt at once (a source that changes material more often waits for the oldest to arrive)
    public const int MinWidthCm = 30, MaxWidthCm = 300, StepWidthCm = 10, DefaultWidthCm = 100;
    public const float MaxClimbDeg = 20f; // steeper and the load slides back on the rubber
    public static readonly float MaxClimbSin = MathF.Sin((MaxClimbDeg + ConstructRoutes.AngleSlackDeg) * MathF.PI / 180f);
    public const int Every = 6; // ticks a step (10 Hz)
    public const float LoadShare = 0.1f; // m3 a metre of belt b metres wide is this times b^2 (the design page's capacity)
    private const int SyncEvery = 5; // steps between a moving belt's updates to clients (0.5 s; a change of runs goes at once)

    /// <summary>
    /// How steep a belt's way <paramref name="dir"/> is for its climb rule (the sine of its grade): straight down is 0, a drop off the head
    /// into a hopper or sorter below (the load falls; drawn as a chute), so a belt can pour into a top port.
    /// </summary>
    public static float Grade(Vector3 dir) => dir.Y < -0.99f ? 0f : MathF.Abs(dir.Y);

    /// <summary>A belt's speed (m/s) at width <paramref name="widthCm"/>: 2 + b.</summary>
    public static float Speed(int widthCm) => 2f + widthCm / 100f;

    /// <summary>Cubic metres a metre of belt carries full.</summary>
    public static float M3PerMetre(int widthCm) => LoadShare * (widthCm / 100f) * (widthCm / 100f);

    /// <summary>Units of loose <paramref name="material"/> a cubic metre (ore at the design page's 60, cover dirt and stone 10, the rest 100).</summary>
    public static float UnitsPerM3(byte material)
    {
        var name = RecyclingTable.Current.NameOf(material);
        return name.EndsWith(" ore", StringComparison.Ordinal) ? 60f : name is "dirt" or "stone" or "sand" ? 10f : 100f;
    }

    /// <summary>Units a second a belt this wide carries of <paramref name="material"/> (its look line and the docs' numbers).</summary>
    public static float UnitsPerSecond(int widthCm, byte material) => M3PerMetre(widthCm) * Speed(widthCm) * UnitsPerM3(material);

    // ---- The pieces' part data ("bulkBelt" in a part file: BulkBeltParts.cs) -------------------------------------------------

    private static readonly string[] Kinds = ["idler", "pulley", "drive", "hopper", "sorter"];

    /// <summary>A part's "bulkBelt" block: which piece it is; a sorter's materials become its setting (Match out's material).</summary>
    public static void ParseDef(ConstructPartDef d, JsonElement? block, string file)
    {
        if (block is not { } b)
            return;
        if (b.ValueKind != JsonValueKind.Object || !b.TryGetProperty("kind", out var k) || k.ValueKind != JsonValueKind.String || Array.IndexOf(Kinds, k.GetString()) is var at && at < 0)
            throw new ConstructPartException($"{file}: \"bulkBelt\" is {{\"kind\": one of {string.Join(", ", Kinds)}}}");
        d.BeltPiece = (BeltPiece)(at + 1);
        if (d.BeltPiece is BeltPiece.Hopper or BeltPiece.Sorter && !d.IsBin)
            throw new ConstructPartException($"{file}: a bulk belt's hopper or sorter is a bin (\"storage\": {{\"bulk\": ...}})");
        if (d.BeltPiece != BeltPiece.Sorter)
            return;
        if (!b.TryGetProperty("materials", out var mats) || mats.ValueKind != JsonValueKind.Array || mats.GetArrayLength() is < 2 or > 64)
            throw new ConstructPartException($"{file}: a sorter's \"bulkBelt\" lists its \"materials\" (2 to 64 names)");
        var names = mats.EnumerateArray().Select(m => m.GetString() ?? "").ToArray();
        d.SettingLabels = names;
        d.Settings = names.Select((_, i) => (float)i).ToArray();
        d.SettingName = "match";
        if (d.ChutePort("Match out") < 0 || d.ChutePort("Rest out") < 0)
            throw new ConstructPartException($"{file}: a sorter has chute ports \"Match out\" and \"Rest out\"");
    }

    /// <summary>The material a sorter's Match out takes (its setting), or 0.</summary>
    public static byte SorterMaterial(in CPart p, ConstructPartDef d) =>
        d.SettingLabels.Length == 0 ? (byte)0 : RecyclingTable.Current.IdOf(d.SettingLabels[Math.Min(p.Setting, (byte)(d.SettingLabels.Length - 1))]);

    /// <summary>
    /// Does a sorter keep <paramref name="material"/> from leaving by <paramref name="port"/> (Match out only its setting's, Rest out the
    /// rest)? False for any other part. Chutes from a sorter keep the same rule (ConstructRoutes.StepChute).
    /// </summary>
    public static bool SorterBlocks(Construct c, int part, byte port, byte material)
    {
        if (part < 0 || part >= c.PartCount || c.Parts[part].D is not { BeltPiece: BeltPiece.Sorter } d || material == 0)
            return false;
        var match = SorterMaterial(c.Parts[part], d) == material;
        var name = ConstructRoutes.PortOf(d, RouteType.Chute, port)?.Name;
        return name == "Match out" ? !match : name == "Rest out" && match;
    }

    // ---- The step (server) -----------------------------------------------------------------------------------------------

    /// <summary>Counts a body's belts (Construct.Rebuild): a body with none costs the step nothing.</summary>
    public static void Count(Construct c)
    {
        var n = 0;
        for (var k = 0; k < c.RouteCount; k++)
            if (c.Routes[k].Type == RouteType.Belt)
                n++;
        c.BulkBeltCount = n;
    }

    public static void Step(ConstructWorld world)
    {
        if (++world.BeltTicks < Every)
            return;
        world.BeltTicks = 0;
        const float dt = Every / (float)World.TickRate;
        var bodies = world.Bodies;
        for (var ci = 0; ci < bodies.Count; ci++)
        {
            var c = bodies[ci];
            if (c.BulkBeltCount == 0 || c.RouteCount == 0)
                continue;
            if (c.Dirty)
                c.Rebuild();
            var changed = false;
            var moving = false;
            for (var k = 0; k < c.RouteCount; k++)
                if (c.Routes[k].Type == RouteType.Belt)
                {
                    changed |= StepBelt(world, c, k, dt);
                    moving |= c.Routes[k].BeltMoving;
                }
            c.BeltStamp = ConstructConveyor.Clock; // (a listen server's own drawing moves the runs on from here)
            if (changed || moving && ++c.BeltSyncAge >= SyncEvery)
            {
                c.BeltSyncAge = 0;
                if (!world.BeltsDirty.Contains(c.Id))
                    world.BeltsDirty.Add(c.Id);
            }
        }
    }

    /// <summary>A belt's length along its points (its rest frame), metres.</summary>
    public static float Length(Construct c, int k)
    {
        ref var r = ref c.Routes[k];
        var len = 0f;
        var a = ConstructRoutes.RestPoint(c, k, -1);
        for (var i = 0; i <= r.Count; i++)
        {
            var b = ConstructRoutes.RestPoint(c, k, i);
            len += Vector3.Distance(a, b);
            a = b;
        }
        return len;
    }

    /// <summary>One belt's step: pour at the head, move, load at the tail. True when its runs changed in a way a client should hear at once.</summary>
    private static bool StepBelt(ConstructWorld world, Construct c, int k, float dt)
    {
        ref var r = ref c.Routes[k];
        var was = r.BeltMoving;
        var runs0 = r.RunCount;
        if (!r.FedEnd || r.To >= c.PartCount || c.FlexSectionCount > 0 && ConstructRoutes.FlexStopped(c, k) >= 0)
        {
            r.BeltMoving = false; // (cut, or held at a flexible section's limit: it stops where it is, its load on it)
            return was;
        }
        var len = MathF.Max(0.1f, Length(c, k));
        r.BeltLength = len;
        var width = Math.Clamp((int)r.ConvW, MinWidthCm, MaxWidthCm);
        var step = Speed(width) * dt;
        var move = step;
        // The head: the run at the front pours into the input as far as its front passes the end this step.
        if (r.RunCount > 0)
        {
            ref var head = ref r.Runs[0];
            var past = head.Front + step - len;
            if (past > 0)
            {
                var span = MathF.Max(head.Front - head.Back, step);
                var want = head.Units * MathF.Min(1f, past / span);
                var ask = Math.Min((int)MathF.Ceiling(want), (int)MathF.Ceiling(head.Units));
                var put = ask > 0 ? Pour(world, c, r.To, ask, head.Material) : 0;
                if (put < ask)
                    move = MathF.Max(0, len - head.Front) + MathF.Max(0, past) * (ask > 0 ? put / (float)ask : 0f); // (the input took less: it runs only as far as that)
                head.Units -= put;
                if (head.Units <= 0.01f && !head.Open)
                    RemoveHead(ref r);
                else if (head.Units <= 0.01f)
                    head.Units = 0;
            }
        }
        // Move every run (an open run's back stays at the tail: it grows as it is fed); nothing passes the end or the run ahead of it.
        var limit = len;
        for (var i = 0; i < r.RunCount; i++)
        {
            ref var run = ref r.Runs[i];
            run.Front = MathF.Min(run.Front + move, limit);
            if (!run.Open)
                run.Back = MathF.Min(run.Back + move, run.Front);
            limit = run.Back;
        }
        r.BeltMoving = move > 0.001f;
        r.BeltTravel = (r.BeltTravel + move) % 1000f;
        // The tail: load what the source gives, as much as the belt's moved length holds.
        Load(world, c, k, ref r, width, move);
        return was != r.BeltMoving || runs0 != r.RunCount;
    }

    private static void RemoveHead(ref CRoute r)
    {
        for (var i = 1; i < r.RunCount; i++)
            r.Runs[i - 1] = r.Runs[i];
        r.RunCount--;
    }

    private static void Load(ConstructWorld world, Construct c, int k, ref CRoute r, int width, float move)
    {
        var from = r.Source;
        CBeltRun last = r.RunCount > 0 ? r.Runs[r.RunCount - 1] : default;
        var open = r.RunCount > 0 && last.Open;
        if (from >= c.PartCount || move <= 0.001f || world.StoreOf(c, from) is not { } src || !c.DefOf(from).IsBin || src.Amount <= 0
            || ConstructTerminals.ReadOnly(c, r.Source, r.SourcePort) || SorterBlocks(c, from, r.SourcePort, src.Material)
            || r.RunCount >= MaxRuns && !(open && last.Material == src.Material))
        {
            if (open)
                r.Runs[r.RunCount - 1].Open = false; // (dry, refused or held: its run leaves the tail)
            return;
        }
        var mat = src.Material; // (before the withdrawal: a bin emptied forgets its material)
        r.BeltCarry += M3PerMetre(width) * move * UnitsPerM3(mat);
        var take = Math.Min((int)r.BeltCarry, src.Amount);
        if (take <= 0)
            return;
        var got = world.Withdraw(c, from, take);
        r.BeltCarry -= got;
        if (r.BeltCarry > M3PerMetre(width) * move * UnitsPerM3(mat))
            r.BeltCarry = 0; // (a source short of what the belt holds doesn't bank the rest)
        if (got <= 0)
            return;
        if (open && last.Material == mat)
            r.Runs[r.RunCount - 1].Units += got;
        else
        {
            if (open)
                r.Runs[r.RunCount - 1].Open = false;
            r.Runs[r.RunCount++] = new CBeltRun { Material = mat, Front = move, Back = 0, Units = got, Open = true };
        }
    }

    /// <summary>Server: bulk off a belt's head into its input (a bin, a hopper, a sorter, a refiner's input, an Extruder on orders, an Assembler). How much went in.</summary>
    public static int Pour(ConstructWorld world, Construct c, int to, int units, byte material)
    {
        if (to < 0 || to >= c.PartCount || world.StoreOf(c, to) is not { } into)
            return 0;
        var td = c.DefOf(to);
        if (td.IsTerminal || td.IsPanelFormer || td.IsCraftTerminal || td.IsPress)
            return 0;
        if (td.IsAssembler)
            return world.FeedAssembler(c, to, units, material);
        if (!td.IsBin)
            return 0;
        if (td.IsExtruder)
            units = Math.Min(units, ConstructExtruder.ChuteRoom(world, c, to, into, material));
        return units <= 0 ? 0 : td.IsRefiner ? world.Feed(c, to, units, material) : world.Deposit(c, to, units, material);
    }

    /// <summary>A log line for a belt's load lost with it (taken up, or its end part gone): nothing goes silently.</summary>
    public static void LogLost(Construct c, int k, string why)
    {
        ref var r = ref c.Routes[k];
        var units = 0f;
        for (var i = 0; i < r.RunCount; i++)
            units += r.Runs[i].Units;
        if (units >= 0.5f)
            Console.WriteLine($"[belt] a bulk belt on construct {c.Id} lost {units:0} units of {RecyclingTable.Current.NameOf(r.Runs[0].Material)} and more on it: {why}");
    }

    /// <summary>The look line's words for a belt: its width, speed, what it carries and whether its input takes it.</summary>
    public static string Note(Construct c, int k)
    {
        ref var r = ref c.Routes[k];
        var units = 0f;
        for (var i = 0; i < r.RunCount; i++)
            units += r.Runs[i].Units;
        var w = Math.Clamp((int)r.ConvW, MinWidthCm, MaxWidthCm);
        var head = r.RunCount > 0 ? RecyclingTable.Current.NameOf(r.Runs[0].Material) : "";
        var state = !r.FedEnd ? "cut" : r.RunCount == 0 ? "empty" : !r.BeltMoving ? $"stopped: the input takes no more {head}" : $"{units:0} units on it, {head} at the head";
        return $"{w / 100f:0.0} m wide, {Speed(w):0.0} m/s, up to {UnitsPerSecond(w, RecyclingTable.Current.IdOf("iron ore")):0} iron ore a second; {state}";
    }

    // ---- What a piece shows (both peers) --------------------------------------------------------------------------------

    /// <summary>
    /// Does part <paramref name="part"/>, a belt piece, show work: a hopper or sorter while a belt loads from it or pours into it, an idler,
    /// pulley or drive while any belt on its body runs. <paramref name="hinge"/>: a sorter's flap toward Rest out (+1) or Match out (-1), a
    /// hopper's gate open (1).
    /// </summary>
    public static bool Working(Construct c, int part, out float hinge)
    {
        hinge = 0;
        if (c.BulkBeltCount == 0 || part < 0 || part >= c.PartCount)
            return false;
        var d = c.Parts[part].D;
        var any = false;
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref var r = ref c.Routes[k];
            if (r.Type != RouteType.Belt || !r.BeltMoving)
                continue;
            if (d.BeltPiece is BeltPiece.Idler or BeltPiece.Pulley or BeltPiece.Drive)
                return true;
            var loading = r.Source == part && r.RunCount > 0 && r.Runs[r.RunCount - 1].Open;
            if (!loading && !(r.To == part && r.RunCount > 0))
                continue;
            any = true;
            if (loading && d.BeltPiece == BeltPiece.Hopper)
                hinge = 1;
            else if (loading && d.BeltPiece == BeltPiece.Sorter)
                hinge = ConstructRoutes.PortOf(d, RouteType.Chute, r.SourcePort)?.Name == "Match out" ? -1 : 1;
        }
        return any;
    }

    // ---- The wire (CBodyKind.Belts, protocol 539) -------------------------------------------------------------------------

    /// <summary>One body's belts: u16 body, u16 n, each u16 link, u8 moving, f32 travel, f32 length, u8 runs, each u8 material, u8 open, f32 front, f32 back, f32 units.</summary>
    public static void Write(PacketWriter w, Construct c)
    {
        w.Begin(Msg.CBody).U8((byte)CBodyKind.Belts).U16(c.Id);
        var n = 0;
        for (var k = 0; k < c.RouteCount; k++)
            if (c.Routes[k].Type == RouteType.Belt)
                n++;
        w.U16((ushort)n);
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref var r = ref c.Routes[k];
            if (r.Type != RouteType.Belt)
                continue;
            w.U16((ushort)k).U8((byte)(r.BeltMoving ? 1 : 0)).F32(r.BeltTravel).F32(r.BeltLength).U8(r.RunCount);
            for (var i = 0; i < r.RunCount; i++)
            {
                ref var run = ref r.Runs[i];
                w.U8(run.Material).U8((byte)(run.Open ? 1 : 0)).F32(run.Front).F32(run.Back).F32(run.Units);
            }
        }
    }

    public static void Read(ref PacketReader r, ConstructWorld world)
    {
        var id = r.U16();
        int n = r.U16();
        if (n > Construct.MaxRoutes)
            throw new MalformedPacketException($"a body of {n} belts");
        var c = world.Get(id);
        for (var j = 0; j < n; j++)
        {
            int k = r.U16();
            var moving = r.U8() != 0;
            var travel = r.F32();
            var length = r.F32();
            int m = r.U8();
            if (m > MaxRuns || !float.IsFinite(travel) || !float.IsFinite(length))
                throw new MalformedPacketException($"a belt of {m} runs");
            var ok = c != null && k < c.RouteCount && c.Routes[k].Type == RouteType.Belt;
            if (ok)
            {
                ref var rt = ref c!.Routes[k];
                rt.BeltMoving = moving;
                rt.BeltTravel = travel;
                rt.BeltLength = length;
                rt.RunCount = (byte)m;
            }
            for (var i = 0; i < m; i++)
            {
                var run = new CBeltRun { Material = r.U8(), Open = r.U8() != 0, Front = r.F32(), Back = r.F32(), Units = r.F32() };
                if (!float.IsFinite(run.Front) || !float.IsFinite(run.Back) || !float.IsFinite(run.Units))
                    throw new MalformedPacketException("a belt run nowhere");
                if (ok)
                    c!.Routes[k].Runs[i] = run;
            }
        }
        if (c != null)
            c.BeltStamp = ConstructConveyor.Clock;
    }
}

/// <summary>Which bulk belt piece a part is ("bulkBelt" in its file; BulkBeltParts.cs).</summary>
public enum BeltPiece : byte { None, Idler, Pulley, Drive, Hopper, Sorter }

/// <summary>A run on a bulk belt: one material from its front to its back (metres from the tail), its units spread along it.</summary>
public struct CBeltRun
{
    public float Front, Back, Units;
    public byte Material;
    public bool Open; // still being fed at the tail: its back stays there
}

/// <summary>A belt's runs, head first (fixed: nothing allocates).</summary>
[InlineArray(BulkBelts.MaxRuns)]
public struct CBeltRuns
{
    private CBeltRun _run;
}

public sealed partial class ConstructPartDef
{
    public BeltPiece BeltPiece; // a bulk belt piece (BulkBelts.cs)

    /// <summary>The byte of the named chute port <paramref name="name"/>, or -1.</summary>
    public int ChutePort(string name)
    {
        foreach (var p in NamedPorts)
            if (p.Type == RouteType.Chute && p.Name == name)
                return p.Byte;
        return -1;
    }
}

public sealed partial class Construct
{
    public int BulkBeltCount; // its bulk belts (made with the caches: BulkBelts.Count)
    public int BeltSyncAge; // server: belt steps since its belts were last sent
    public double BeltStamp; // client: when its belts were last heard (they move on from there at their speed)
}

public sealed partial class ConstructWorld
{
    public int BeltTicks; // server: ticks towards the next belt step
    public readonly List<ushort> BeltsDirty = new(16); // bodies whose belts changed (CBodyKind.Belts)
}
