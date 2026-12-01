using System.Numerics;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>Which trencher piece a part is (its file's <c>"trencher"</c> block; TrencherParts.cs).</summary>
public enum TrenchPiece : byte { None, Chain, Sprocket, Idler, Boom, Auger, Crumber, Pick }

/// <summary>A Cutter Chain's numbers (its file's <c>"trencher"</c> block, in the part's frame; a pressed chain's grown with it, Pressed.BuildLike).</summary>
public sealed class CutterDef
{
    public Vector3 Root, Nose; // the loop's centre line: the sprocket's middle and the idler's
    public float Half; // the loop's half height, centre line to the picks' tips (m)
    public float Width; // the cut's width (m)
    public float Pitch; // a link's pitch (m): what the drawing scrolls by

    /// <summary>This chain stretched by <paramref name="s"/> per axis (a pressed one: its blank's size over its like's).</summary>
    public CutterDef Sized(Vector3 s) => new() { Root = Root * s, Nose = Nose * s, Half = Half * s.Y, Width = Width * s.X, Pitch = Pitch * s.Z };

    /// <summary>The chain's power (W) at width <paramref name="w"/> (m): 15 kW at 0.3 m, as the width to the power 1.8 (design page, "Trenching chains").</summary>
    public static float Watts(float w) => 15000f * MathF.Pow(MathF.Max(w, 0.01f) / 0.3f, 1.8f);
}

public sealed partial class ConstructPartDef
{
    public TrenchPiece Trench; // a trencher piece (ConstructCutters.cs): None for every other part
    public CutterDef? Cutter; // a Cutter Chain's numbers (null: not a chain)
    public Vector3 TrenchThrow; // a Cutter Chain's or a Spoil Auger's spout (part frame): where what it throws leaves it
    public bool IsCutter => Cutter != null;
}

/// <summary>One Cutter Chain of a construct, server only: rebuilt with the construct, never saved (only its store is).</summary>
public struct CCutter
{
    public ushort Part;
    public bool Engaged; // its loop is in the ground: the trencher's pieces' boxes stay out of the ground's contacts, and one capped row stands for them
    public bool HasLast;
    public Vector3 LastRoot, LastNose; // the loop's ends a tick ago (the real motion, whatever moved them)
    public Vector3 Row, Up; // where the ground's hold acts, and which way
    public float Cap, Drag; // that hold (N), and its sideways drag (N)
    public float Swept; // ground the loop has passed through since its last bench cut (m3)
    public float Backlog; // ground swept faster than the chain's power cuts it (m3): the ground holds the carrier back by it
    public float Energy; // J a cubic metre of what it last cut (design page: dirt 50 kJ, sand 35, ore 100, stone 150)
    public bool HasBench;
    public Vector3 BenchA, BenchB; // the last bench cut's ends at its floor (world): the next one reaches back to it, so the slot has no gaps
    public float Linger; // how long it still shows as cutting
    public float Hard; // it found nothing it could cut: its pieces meet the ground for this long
    public byte OwedMat; // what it cut that hasn't gone into its bin yet: one material
    public float Owed; // ...that many units
    public bool Running; // powered, its sprocket on its body, its Run let it (the last look)
}

public sealed partial class Construct
{
    public CCutter[]? Cutters; // (made the first time a construct has one; ConstructScoops.RebuildScoops finds them)
    public int CutterCount;
    public bool CutterInGround; // some cutter's loop is in the ground (its trencher pieces leave the ground's contacts to its row)
}

/// <summary>
/// Trenchers (ore extraction kit, brief F, Sean 2026-12-01; docs/sandbox/constructs/gathering-and-salvage.md "Trenchers"): a Cutter
/// Chain is a continuous cutter. Each tick (server) its loop's motion is read from where its ends were, so a hinge lowering the boom, the
/// carrier's tracks or a crane move it alike; while it runs (powered, a Trencher Sprocket on its body, its Run not held off) the ground it
/// sweeps past with its loop in it adds up, and each metre of advance (or half a metre of plunge) the server lays one
/// <see cref="DigKind.BenchCut"/>: a level box the chain's width, along the trench's line from the last cut to the loop's front, down to its
/// lowest point. What that cut measures, and the ore body's share of it (<see cref="ResourceField.OreCutBox"/>), rides up into the chain's
/// own bin; from there a Spoil Auger on its body takes it, or with none it is thrown beside the trench from the chain's spout.
/// <para>
/// The ground holds the loop back as it holds a scoop (a capped row, <c>ConstructPhysicsContacts.CutterRows</c>): lightly while the chain's
/// power keeps up with the ground the carrier pushes it through (power over cutting energy, m3/s), and up to
/// <see cref="DiggingTable.ScoopFullForce"/> times harder as the uncut backlog grows, so a weak chain makes the carrier creep at volume over
/// width times depth. A chain that isn't running is held as a full scoop is: the carrier stalls against it. No allocation; nothing new on the
/// wire: the ground goes by <see cref="Msg.TerrainDig"/>, what it shows by its store (Busy: its loop runs).
/// </para>
/// </summary>
public static class ConstructCutters
{
    public const float DirtEnergy = 50_000f, SandEnergy = 35_000f, StoneEnergy = 150_000f, OreEnergy = 100_000f; // J a cubic metre (design page)
    public const float BenchEvery = 1f; // metres of advance between bench cuts
    public const float PlungeEvery = 0.5f; // metres of plunge between them
    public const float ChainSpeed = 1.2f; // m/s: how fast the drawn links go round (a look only)
    public const int Samples = 8; // points along the loop's centre line that feel the ground
    private const float MaxSpeed = 40f; // m/s: a jump in the pose, not a cut
    private const float MinWidth = 0.3f; // a bench's least half width: a narrower one could miss every half-metre column's middle
    private const float Headroom = 0.6f; // a bench's top over the ground at its deepest point
    private const float HardSeconds = 0.5f;
    private const float BusyLinger = 0.6f;
    private const float LightHold = 0.1f; // the ground's hold on a loop its chain keeps up with, a share of the cut's force
    private const int ThrowLump = 40; // units: what is thrown goes in lumps (one fill op, one bundle)
    public static long CutOre, CutGround; // units every cutter has cut since start-up, ore and ground (for --trench-check; never saved)
    private static readonly string[] Kinds = ["chain", "sprocket", "idler", "boom", "auger", "crumber", "pick"];

    // ---- The file ----------------------------------------------------------------------------------------------------

    /// <summary>A part's <c>"trencher"</c> block: which piece it is; a chain's loop, width and spout; an auger's spout.</summary>
    public static void ParseDef(ConstructPartDef d, JsonElement? block, string file)
    {
        if (block is not { } b)
            return;
        if (b.ValueKind != JsonValueKind.Object || !b.TryGetProperty("kind", out var k) || k.ValueKind != JsonValueKind.String || Array.IndexOf(Kinds, k.GetString()) is var at && at < 0)
            throw new ConstructPartException($"{file}: \"trencher\" is {{\"kind\": one of {string.Join(", ", Kinds)}, ...}}");
        ConstructParts.Known(b, ["kind", "root", "nose", "half", "width", "throw", "pitch"], file + ": trencher");
        d.Trench = (TrenchPiece)(at + 1);
        if (d.Trench is not (TrenchPiece.Chain or TrenchPiece.Auger))
            return;
        if (!d.IsBin || d.IsVolumeStore || d.IsScoop)
            throw new ConstructPartException($"{file}: a trencher's chain or auger is a bin (\"storage\": {{\"bulk\": ...}})");
        d.TrenchThrow = ConstructParts.Vec(ConstructParts.Need(b, "throw", file + ": trencher"), file, "trencher.throw");
        if (d.Trench != TrenchPiece.Chain)
            return;
        var cd = new CutterDef
        {
            Root = ConstructParts.Vec(ConstructParts.Need(b, "root", file + ": trencher"), file, "trencher.root"),
            Nose = ConstructParts.Vec(ConstructParts.Need(b, "nose", file + ": trencher"), file, "trencher.nose"),
            Half = ConstructParts.Num(ConstructParts.Need(b, "half", file + ": trencher"), file, "trencher.half"),
            Width = ConstructParts.Num(ConstructParts.Need(b, "width", file + ": trencher"), file, "trencher.width"),
            Pitch = ConstructParts.Opt(b, "pitch") is { } pt ? ConstructParts.Num(pt, file, "trencher.pitch") : 0.2f,
        };
        ConstructParts.Range(cd.Half, 0.05f, 20, file, "trencher.half");
        ConstructParts.Range(cd.Width, 0.1f, 2 * GroundShape.BenchMaxRadius, file, "trencher.width");
        if (Vector3.Distance(cd.Root, cd.Nose) < 0.5f)
            throw new ConstructPartException($"{file}: a cutter chain's root and nose are at least 0.5 m apart");
        if (d.PowerDraw <= 0)
            throw new ConstructPartException($"{file}: a cutter chain draws power (\"power\": watts)");
        d.Cutter = cd;
        d.DataIn = [ConstructGatherer.RunPort];
    }

    /// <summary>A pressed chain (Pressed.BuildLike): its loop, spout and width grown with it, its power by its new width.</summary>
    internal static void Size(ConstructPartDef d, ConstructPartDef like, Vector3 s)
    {
        d.TrenchThrow = like.TrenchThrow * s;
        if (like.Cutter is not { } cd)
            return;
        d.Cutter = cd.Sized(s);
        d.PowerDraw = Pressed.Sig3(CutterDef.Watts(d.Cutter.Width));
    }

    // ---- The step ----------------------------------------------------------------------------------------------------

    /// <summary>Is this part a trencher piece that leaves the ground's contacts to its chain's row while a chain on its body is in the ground?</summary>
    public static bool InCut(Construct c, int part) => c.CutterInGround && c.Parts[part].D.Trench is not (TrenchPiece.None or TrenchPiece.Auger or TrenchPiece.Pick);

    /// <summary>Has the body a Trencher Sprocket (what turns its chains)?</summary>
    private static bool HasSprocket(Construct c)
    {
        foreach (var i in c.Specials) // (a trencher piece is never plain: its Trench field makes it special)
            if (c.Parts[i].D.Trench == TrenchPiece.Sprocket)
                return true;
        return false;
    }

    /// <summary>Is any cutter on the body running (both peers: its store's Busy is on the wire)? The sprocket, idler and auger turn with it.</summary>
    public static bool Working(ConstructWorld world, Construct c)
    {
        for (var k = 0; k < c.CutterCount; k++)
            if (world.StoreOf(c, c.Cutters![k].Part) is { Busy: true })
                return true;
        if (c.CutterCount > 0)
            return false;
        foreach (var i in c.Specials) // (a client has no cutter list: it reads the chains' stores)
            if (c.Parts[i].D.IsCutter && world.StoreOf(c, i) is { Busy: true })
                return true;
        return false;
    }

    private static Vector3 At(in CPart p, Quaternion q, Vector3 t, Vector3 v) => t + Vector3.Transform(p.Pos + Rot24.Apply(p.Rot, v), q);

    private static Vector3 Dir(in CPart p, Quaternion q, Vector3 v) => Vector3.Transform(Rot24.Apply(p.Rot, v), q);

    /// <summary>How far a point is under the ground (below 0: above it), through <see cref="TerrainData"/> or the planetoid.</summary>
    private static float Depth(IWorldQuery query, Vector3 p)
    {
        if (query.Terrain is { } t)
            return t.GroundBelow(p.X, p.Z, p.Y) - p.Y;
        return query is PhysicsWorld { Planet: { } planet } ? -planet.Altitude(p) : float.NegativeInfinity;
    }

    /// <summary>How far a point is under the ground as the world was built (below 0: above it): the face a trench cuts lies in uncut ground.</summary>
    private static float BuiltDepth(IWorldQuery query, Vector3 p)
    {
        if (query.Terrain is { } t)
            return t.Data.BaseGroundTop(p.X, p.Z) - p.Y;
        return query is PhysicsWorld { Planet: { } planet } ? -planet.Altitude(p) : float.NegativeInfinity;
    }

    /// <summary>Server, each tick (from ConstructScoops.Step): every cutter of the body.</summary>
    internal static void Step(ConstructWorld world, IWorldQuery query, Construct c, bool slow, float dt)
    {
        var any = false;
        for (var k = 0; k < c.CutterCount; k++)
        {
            One(world, query, c, k, slow, dt);
            any |= c.Cutters![k].Engaged;
        }
        c.CutterInGround = any;
    }

    private static void One(ConstructWorld world, IWorldQuery query, Construct c, int k, bool slow, float dt)
    {
        ref var s = ref c.Cutters![k];
        s.Linger = MathF.Max(0, s.Linger - dt);
        s.Hard = MathF.Max(0, s.Hard - dt);
        if (s.Part >= c.PartCount || world.StoreOf(c, s.Part) is not { } st)
        {
            s.Engaged = false;
            return;
        }
        ref var p = ref c.Parts[s.Part];
        if (slow)
        {
            s.Running = !p.Broken && ConstructRecycler.Powered(world, c, s.Part) && !ConstructGatherer.HeldOff(c, s.Part) && HasSprocket(c);
            ConstructGatherer.SetHeld(world, st, ConstructGatherer.HeldOff(c, s.Part));
            Hand(world, query, c, ref s, st);
            ConstructGatherer.SetBusy(world, st, s.Linger > 0 && s.Running);
        }
        if (c.Asleep)
        {
            s.HasLast = false; // (Engaged stays as it was, as a scoop's does: a body woken with its boom in the slot keeps its pieces off the ground's contacts)
            return;
        }
        var d = p.D;
        var cd = d.Cutter!;
        c.WorldFrame(p.Seg, out var q, out var t);
        var root = At(p, q, t, cd.Root);
        var nose = At(p, q, t, cd.Nose);
        var moveRoot = s.HasLast ? root - s.LastRoot : Vector3.Zero;
        var moveNose = s.HasLast ? nose - s.LastNose : Vector3.Zero;
        (s.LastRoot, s.LastNose, s.HasLast) = (root, nose, true);
        if (moveRoot.Length() > MaxSpeed * dt || moveNose.Length() > MaxSpeed * dt)
            moveRoot = moveNose = Vector3.Zero;
        var g = world.ScoopGround;
        if (g is not { Live: true } || p.Broken || c.PartCount < 2 || s.Hard > 0)
        {
            s.Engaged = false;
            s.Swept = s.Backlog = 0;
            return;
        }
        // The loop's centre line felt at its samples, its ends included (round a wheel the loop reaches its whole half height down):
        // whether it is in the ground as the ground is now (engaged), and how deep it reaches under the ground as built (the face it cuts).
        var up = GravityFrames.UpAt((root + nose) * 0.5f);
        var side = Dir(p, q, Vector3.UnitY); // (square to the boom in the loop's plane)
        var boom = Vector3.Normalize(nose - root);
        var lift = Vector3.Dot(boom, up);
        var reach = cd.Half * MathF.Sqrt(MathF.Max(0, 1 - lift * lift)); // (how far below its centre line the loop's runs reach, by its tilt)
        var line = boom - up * lift; // (the trench's line: the boom's, level)
        var level = line.Length();
        line = level > 1e-3f ? line / level : Vector3.Zero;
        float deepest = float.NegativeInfinity, face = 0, span = 0;
        var low = root;
        for (var i = 0; i < Samples; i++)
        {
            var f = i / (Samples - 1f);
            var pt = Vector3.Lerp(root, nose, f);
            var r = i == 0 || i == Samples - 1 ? cd.Half : reach;
            var dep = Depth(query, pt) + r;
            if (dep > deepest)
                (deepest, low) = (dep, pt - up * (r - reach));
            var built = BuiltDepth(query, pt) + r;
            if (built <= 0)
                continue;
            face = MathF.Max(face, built);
            span += level * Vector3.Distance(root, nose) / (Samples - 1f) * (i == 0 || i == Samples - 1 ? 0.5f : 1f);
        }
        if (deepest <= -0.05f)
        {
            if (s.Engaged && s.Swept > 0.05f && slow)
                Bench(world, query, g, c, ref s, in p, cd, st, q, t, up, side, root, nose, reach, true); // (lifted out: what it swept since its last cut goes in one more)
            s.Engaged = false;
            s.Swept = s.Backlog = 0;
            s.HasBench = false;
            return;
        }
        // Ground it goes through (m3/s): the face its depth deep as it goes along the line, and its buried run as it goes down.
        var v = Vector3.Lerp(moveRoot, moveNose, 0.5f) / dt;
        var area = MathF.Abs(Vector3.Dot(v, line)) * face + MathF.Max(0, -Vector3.Dot(v, up)) * span;
        s.Engaged = true;
        var table = DiggingTable.Current;
        var depthDown = MathF.Max(face, 0.1f);
        var energy = s.Energy > 0 ? s.Energy : DirtEnergy;
        var force = energy * cd.Width * depthDown; // (N: a metre of advance through the face takes width x depth of ground, at its cutting energy a cubic metre)
        var moving = area > 0.005f;
        var way = moving ? Vector3.Normalize(v + new Vector3(1e-6f)) : Vector3.Zero;
        float hold;
        if (s.Running)
        {
            var swept = area * cd.Width * dt;
            var chew = d.PowerDraw / energy * dt; // (m3 the chain's power cuts this tick)
            s.Swept += swept;
            s.Backlog = Math.Clamp(s.Backlog + swept - chew, 0, cd.Width * depthDown * 4);
            hold = Math.Clamp(s.Backlog / MathF.Max(cd.Width * depthDown * 0.25f, 1e-3f), LightHold, table.ScoopFullForce);
            if (moving)
                s.Linger = BusyLinger;
            if (slow && (s.Swept >= cd.Width * depthDown * BenchEvery || s.Swept > 0.02f && Plunged(in s, low, up, reach)))
                Bench(world, query, g, c, ref s, in p, cd, st, q, t, up, side, root, nose, reach, false);
        }
        else
            hold = table.ScoopFullForce; // (a still chain is a solid in the ground: what pushes it stalls)
        s.Row = low - up * reach;
        s.Up = moving ? -way : up;
        s.Drag = force * LightHold;
        s.Cap = force * hold;
    }

    /// <summary>Has the loop gone half a metre deeper than its last bench's floor (a boom lowered into the cut)?</summary>
    private static bool Plunged(in CCutter s, Vector3 low, Vector3 up, float reach) =>
        !s.HasBench || Vector3.Dot(s.BenchA - (low - up * reach), up) >= PlungeEvery;

    /// <summary>
    /// One bench cut: a level box the chain's width (at least <see cref="MinWidth"/> each side of its line), along the trench's line (the
    /// boom's, level) over everything the loop has in the ground and back to the last bench, its floor at the loop's lowest point and its top
    /// <see cref="Headroom"/> over the ground there. What it measures, ore and ground, is owed to the chain's bin.
    /// </summary>
    private static void Bench(ConstructWorld world, IWorldQuery query, IScoopGround g, Construct c, ref CCutter s, in CPart p, CutterDef cd, CStore st, Quaternion q, Vector3 t, Vector3 up, Vector3 side, Vector3 root, Vector3 nose, float reach, bool last)
    {
        var table = DiggingTable.Current;
        if (!g.LogRoom)
        {
            ConstructScoops.Mark(world, st, ConstructScoops.BlockLogFull);
            return;
        }
        if (world.ScoopOps >= table.ScoopOpsPerStep)
            return; // (the world's bites this step are spent: next step)
        // The trench's line: the boom's, level; a boom standing straight up cuts along its loop's way.
        var line = nose - root;
        line -= up * Vector3.Dot(line, up);
        if (line.LengthSquared() < 0.01f)
        {
            line = side - up * Vector3.Dot(side, up);
            if (line.LengthSquared() < 1e-4f)
                return;
        }
        line = Vector3.Normalize(line);
        // The loop's lowest point and its reach along the line, as far as it is in the ground.
        float smin = float.MaxValue, smax = float.MinValue, floor = float.MaxValue, top = float.MinValue;
        var o = root;
        var boomDir = Vector3.Normalize(nose - root);
        for (var i = 0; i < Samples; i++)
        {
            var pt = Vector3.Lerp(root, nose, i / (Samples - 1f));
            var end = i == 0 ? -1 : i == Samples - 1 ? 1 : 0;
            var r = end != 0 ? cd.Half : reach;
            var dep = Depth(query, pt) + r;
            if (dep <= 0)
                continue; // (only ground not cut yet: the slot behind is reached back to below)
            foreach (var e in (ReadOnlySpan<float>)[-cd.Half, cd.Half])
            {
                var sp = Vector3.Dot(pt + side * e - o, line);
                (smin, smax) = (MathF.Min(smin, sp), MathF.Max(smax, sp));
            }
            if (end != 0)
            {
                var sp = Vector3.Dot(pt + boomDir * (end * cd.Half) - o, line);
                (smin, smax) = (MathF.Min(smin, sp), MathF.Max(smax, sp));
            }
            var h = Vector3.Dot(pt - o, up);
            floor = MathF.Min(floor, h - r);
            top = MathF.Max(top, h - r + MathF.Max(dep, BuiltDepth(query, pt) + r)); // (the ground's height over it as built: nothing is left as a roof)
        }
        if (smin > smax)
            return;
        // Back to the last bench (on the same line, near): the slot is cut whole however fast it moved.
        if (s.HasBench)
            foreach (var e in (ReadOnlySpan<Vector3>)[s.BenchA, s.BenchB])
            {
                var rel = e - o;
                var sp = Vector3.Dot(rel, line);
                var off = rel - line * sp - up * Vector3.Dot(rel, up);
                if (off.Length() <= cd.Width && sp > smax - 4 - (smax - smin) && sp < smax + 4 && MathF.Max(smax, sp) - MathF.Min(smin, sp) <= GroundShape.BenchMaxLength - 1)
                    (smin, smax) = (MathF.Min(smin, sp), MathF.Max(smax, sp));
            }
        var height = Math.Clamp(top + Headroom - floor, TerrainEdits.MinSpan + 0.05f, GroundShape.BenchMaxHeight);
        var a = o + line * smin + up * floor;
        var b = o + line * smax + up * floor;
        var op = new DigOp(DigKind.BenchCut, a, MathF.Min(MathF.Max(cd.Width * 0.5f, MinWidth), GroundShape.BenchMaxRadius), To: b + up * height).Quantised;
        Span<float> vol = stackalloc float[(int)GroundKind.COUNT];
        var total = g.Measure(in op, vol);
        world.ScoopOps++;
        (s.HasBench, s.BenchA, s.BenchB) = (true, a, b);
        s.Swept = 0;
        if (total <= 0.001f)
        {
            if (!last)
                s.Hard = HardSeconds; // (the loop is in ground a bench can't take, bedrock or the map's edge: its pieces meet the ground a while, as a scoop's do)
            return;
        }
        var ore = default(OreTake);
        var hasOre = world.Resources is { } field && field.OreCutBox(a, b, op.Radius, height, out ore);
        var share = hasOre ? ore.Share : 0f;
        if (g.Dig(op) == 0)
            return;
        // The ground's own material (the kind most of it is), and the ore of the body it passed through.
        var best = 0;
        for (var k = 1; k < vol.Length; k++)
            if (vol[k] > vol[best])
                best = k;
        var groundUnits = 0f;
        for (var k = 0; k < vol.Length; k++)
            groundUnits += vol[k] * (1 - share) * table.Units[k];
        var oreUnits = hasOre ? ore.UnitsIn(total) : 0;
        // Cutting energy of what it met: the share of each.
        var e2 = 0f;
        for (var k = 0; k < vol.Length; k++)
            e2 += vol[k] * (1 - share) * ((GroundKind)k switch { GroundKind.Stone => StoneEnergy, GroundKind.Sand => SandEnergy, _ => DirtEnergy });
        s.Energy = (e2 + total * share * OreEnergy) / total;
        CutOre += (long)oreUnits;
        CutGround += (long)groundUnits;
        if (oreUnits >= 1)
        {
            Owe(world, query, c, ref s, st, ore.Material, oreUnits);
            world.Resources?.TakeOre(ore.Deposit, (int)oreUnits);
        }
        if (groundUnits >= 0.5f)
            Owe(world, query, c, ref s, st, Game.MaterialOf((GroundKind)best), groundUnits);
    }

    /// <summary>What a bench cut gave goes into the chain's bin, or waits as owed (one material) until the bin has passed on what it holds.</summary>
    private static void Owe(ConstructWorld world, IWorldQuery query, Construct c, ref CCutter s, CStore st, byte material, float units)
    {
        if (s.Owed >= 0.5f && s.OwedMat != material)
            Pay(world, c, ref s, st);
        if (s.Owed >= 0.5f && s.OwedMat != material)
        {
            // (the bin is full of the other: the older is thrown at once, beside the trench, so nothing waits behind it)
            Throw(world, query, c, s.Part, st, ref s, force: true);
            Pay(world, c, ref s, st);
        }
        if (s.Owed >= 0.5f && s.OwedMat != material)
        {
            Console.WriteLine($"[trench] body {c.Id}'s {c.DefOf(s.Part).Name} (part {s.Part}) dropped {units:0} {RecyclingTable.Current.NameOf(material)}: its bin still owes {s.Owed:0} {RecyclingTable.Current.NameOf(s.OwedMat)}");
            return;
        }
        s.OwedMat = material;
        s.Owed += units;
        world.Yield(CYieldKind.Gathered, c, material, (int)units);
        Pay(world, c, ref s, st);
    }

    /// <summary>Owed units into the chain's bin (same material, or an empty bin).</summary>
    private static void Pay(ConstructWorld world, Construct c, ref CCutter s, CStore st)
    {
        var whole = (int)s.Owed;
        if (whole <= 0 || st.Amount > 0 && st.Material != s.OwedMat)
            return;
        var put = world.Deposit(c, s.Part, whole, s.OwedMat);
        s.Owed -= put;
    }

    // ---- Handing on and throwing -------------------------------------------------------------------------------------

    /// <summary>
    /// 10 Hz: the chain's bin hands what it holds to a Spoil Auger on its body (the nearest with room for it), pays in what it owes, and
    /// throws off its spout when nothing takes it; each auger with no belt or chute from its Spoil out throws what it holds off its own.
    /// </summary>
    private static void Hand(ConstructWorld world, IWorldQuery query, Construct c, ref CCutter s, CStore st)
    {
        if (st.Amount > 0 && Auger(world, c, s.Part, st.Material) is var aug and >= 0)
        {
            var into = world.Deposit(c, aug, st.Amount, st.Material);
            if (into > 0)
                world.Withdraw(c, s.Part, into);
        }
        Pay(world, c, ref s, st);
        var hasAuger = Auger(world, c, s.Part, 0) >= 0;
        if (!hasAuger && !LinkedOut(c, s.Part) || s.Owed >= 0.5f && st.Amount > 0 && st.Material != s.OwedMat && !hasAuger)
            Throw(world, query, c, s.Part, st, ref s, force: false);
        // The augers: throw what no belt or chute takes.
        foreach (var i in c.Specials)
        {
            ref var ap = ref c.Parts[i];
            if (ap.D.Trench != TrenchPiece.Auger || ap.Broken || world.StoreOf(c, i) is not { Amount: > 0 } ast)
                continue;
            if (LinkedOut(c, i))
                continue;
            var none = default(CCutter);
            Throw(world, query, c, i, ast, ref none, force: st.Amount > 0 && st.Material != ast.Material); // (the chain waits with another material: what the auger holds goes now, whatever its size)
            ConstructGatherer.SetBusy(world, ast, true);
        }
    }

    /// <summary>The nearest whole Spoil Auger on the body that takes <paramref name="material"/> (0: any auger at all), or -1.</summary>
    private static int Auger(ConstructWorld world, Construct c, int from, byte material)
    {
        var best = -1;
        var bestD = float.MaxValue;
        foreach (var i in c.Specials)
        {
            ref var ap = ref c.Parts[i];
            if (ap.D.Trench != TrenchPiece.Auger || ap.Broken || world.StoreOf(c, i) is not { } ast)
                continue;
            if (material != 0 && (ast.Amount > 0 && ast.Material != material || ast.Amount >= ConstructStorage.Capacity(c, i)))
                continue;
            var dd = Vector3.DistanceSquared(ap.Pos, c.Parts[from].Pos);
            if (dd < bestD)
                (best, bestD) = (i, dd);
        }
        return best;
    }

    /// <summary>Does a belt or a chute leave this part (it holds what it has for the link)?</summary>
    private static bool LinkedOut(Construct c, int part)
    {
        for (var r = 0; r < c.RouteCount; r++)
        {
            ref var rt = ref c.Routes[r];
            if (rt.Type is RouteType.Belt or RouteType.Chute && (rt.Source == part || rt.Parent == CRoute.NoParent && rt.From == part))
                return true;
        }
        return false;
    }

    /// <summary>What a bin holds, off its spout in lumps: into a store under it, else onto the ground as fill (a spoil heap), else as bundles.</summary>
    private static void Throw(ConstructWorld world, IWorldQuery query, Construct c, int part, CStore st, ref CCutter s, bool force)
    {
        if (st.Amount <= 0 || world.ScoopGround is null)
            return;
        var lump = force ? st.Amount : Math.Min(st.Amount, ThrowLump);
        if (!force && st.Amount < ThrowLump && st.Amount < ConstructStorage.Capacity(c, part) / 2)
            return; // (it waits for a lump: one op or one bundle at a time)
        ref var p = ref c.Parts[part];
        c.WorldFrame(p.Seg, out var q, out var t);
        var from = At(p, q, t, p.D.TrenchThrow);
        var gravity = ConstructGravity.GravityFor(c, from);
        var pull = gravity.Length();
        var down = pull > 0.01f ? gravity / pull : -GravityFrames.UpAt(from);
        var pour = (float)lump;
        ConstructScoops.Into(world, query, c, part, ref pour, lump, lump, true, st, from, down, lump);
        if (force && st.Amount > 0)
        {
            Console.WriteLine($"[trench] body {c.Id}'s {c.DefOf(part).Name} (part {part}) dropped {st.Amount} {RecyclingTable.Current.NameOf(st.Material)}: nowhere to throw it");
            world.Withdraw(c, part, st.Amount);
        }
    }

    // ---- The look line -----------------------------------------------------------------------------------------------

    /// <summary>"Cutter Chain: 0.30 m wide, 15 kW - cutting, 12/60 dirt - Spoil out: a Spoil Auger takes it".</summary>
    public static string Look(Construct c, int part, ConstructPartDef d, CStore st)
    {
        var tbl = RecyclingTable.Current;
        var held = st.Amount > 0 ? $"{st.Amount}/{d.BulkCapacity} {tbl.NameOf(st.Material)}" : "empty";
        if (d.Cutter is not { } cd)
            return $"{d.Name}: {held} - {(st.Busy ? "throwing" : "idle")}{(LinkedOut(c, part) ? " - its Spoil out link takes it" : " - throws off its spout")}";
        var sprocket = HasSprocket(c);
        var state = st.Held ? "held off: its Run wire is off" : !sprocket ? "no Trencher Sprocket on its body to turn it" : st.Busy ? "cutting" : "running: push it into the ground";
        var reach = Vector3.Distance(cd.Root, cd.Nose) * 0.87f;
        return $"{d.Name}: {cd.Width:0.00} m wide, {d.PowerDraw / 1000f:0} kW, digs {reach:0.0} m deep at 60 degrees - {state} - {held}";
    }
}
