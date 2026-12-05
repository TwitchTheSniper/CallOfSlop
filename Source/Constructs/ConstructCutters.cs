using System.Numerics;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>Which trencher, bucket wheel, bucket ladder, boring machine or road header piece a part is (its file's <c>"trencher"</c> block; TrencherParts.cs, BucketWheelParts.cs, BoringMachineParts.cs, RoadHeaderParts.cs).</summary>
public enum TrenchPiece : byte { None, Chain, Sprocket, Idler, Boom, Auger, Crumber, Pick, Wheel, Hub, Tumbler, Chute, BoxBoom, Counterweight, LadderFrame, FaceWheel, Shield, Erector, Drum, Apron }

/// <summary>A Cutter Chain's numbers (its file's <c>"trencher"</c> block, in the part's frame; a pressed chain's grown with it, Pressed.BuildLike).</summary>
public sealed class CutterDef
{
    public Vector3 Root, Nose; // the loop's centre line: the sprocket's middle and the idler's
    public float Half; // the loop's half height, centre line to the picks' tips (m)
    public float Width; // the cut's width (m)
    public float Pitch; // a link's pitch (m): what the drawing scrolls by
    public bool IsDrum; // a road header's Cutter Drum: Root to Nose its cutting head along Axis, Half its radius (ConstructCutters.Drum.cs)
    public bool IsWheel; // a bucket wheel (or a Rim Arc of one): Root is its centre, Half its radius to the lips, Axis its axle; no Nose
    public bool IsFace; // a boring machine's Face Wheel: Root is its centre, Half the bore's radius, Axis the way it bores (its face's out), Width its depth (ConstructCutters.Bore.cs)
    public Vector3 Axis = Vector3.UnitX; // a wheel's axle (part frame)
    public float Share = 1; // a wheel's share of the whole: a Rim Arc 0.25 (four make one wheel)
    public Vector3 Mid = new(0, 0.70710677f, 0.70710677f); // a Rim Arc: the way from the centre to its middle (part frame); it covers Share x 360 degrees about it
    public float Rate; // a bucket digger's most (m3/s in dirt, harder ground slower): a wheel 0.000374 D^3 times its share, a ladder 0.105 b^2; 0: as the power cuts (a trencher)

    /// <summary>This chain stretched by <paramref name="s"/> per axis (a pressed one: its blank's size over its like's); a wheel's grown alike, so its radius by y.</summary>
    public CutterDef Sized(Vector3 s) => IsDrum
        ? new() { Root = Root * s, Nose = Nose * s, Half = Half * s.X, Width = Width * s.Y, IsDrum = true, Axis = Axis, Rate = Rate } // (a drum's axis is its blank's length, y: its radius goes with the across)
        : IsFace
        ? new() { Root = Root * s, Half = Half * s.X, Width = Width * MathF.Abs(Vector3.Dot(Axis, s)), IsFace = true, Axis = Axis } // (a face wheel grows alike: its radius by its across, its depth along its axis)
        : new() { Root = Root * s, Nose = Nose * s, Half = Half * s.Y, Width = Width * s.X, Pitch = Pitch * s.Z, IsWheel = IsWheel, Axis = Axis, Share = Share, Mid = Share < 1 ? Vector3.Normalize(Mid * s) : Mid, Rate = Rate };

    /// <summary>A bucket wheel's output (m3/s) at diameter <paramref name="d"/> (m): 0.000374 D^3 (design page, "Bucket excavators": 0.08 at 6 m, 5.2 at 24 m).</summary>
    public static float WheelRate(float d) => 0.000374f * d * d * d;

    /// <summary>A road header's Cutter Drum's output (m3/s in dirt) at diameter <paramref name="d"/> (m): the bucket wheel's law, k D^3, its k in Digging.json ("tunnelling.drumRate", 0.25: 0.25 at 1 m, 2 at 2 m).</summary>
    public static float DrumRate(float d) => DiggingTable.Current.DrumRate * d * d * d;

    /// <summary>A Cutter Drum's power (W) at its rate: Digging.json's "tunnelling.drumWatts" a cubic metre a second (350 kW, as a bucket digger's).</summary>
    public static float DrumWatts(float rate) => DiggingTable.Current.DrumWatts * rate;

    /// <summary>A bucket ladder's output (m3/s) for buckets <paramref name="b"/> m wide: 0.105 b^2.</summary>
    public static float LadderRate(float b) => 0.105f * b * b;

    /// <summary>A bucket digger's power (W) at its rate: 350 kW a cubic metre a second (design page).</summary>
    public static float BucketWatts(float rate) => 350_000f * rate;

    /// <summary>A wheel's buckets: max(6, 0.8 D).</summary>
    public static int WheelBuckets(float d) => Math.Max(6, (int)MathF.Round(0.8f * d));

    /// <summary>A Face Wheel's power (W) at bore radius <paramref name="r"/> (m): a bucket digger's 350 kW a cubic metre a second, at a tenth of a metre a second of advance.</summary>
    public static float FaceWatts(float r) => BucketWatts(MathF.PI * r * r * 0.1f);

    /// <summary>The chain's power (W) at width <paramref name="w"/> (m): 15 kW at 0.3 m, as the width to the power 1.8 (design page, "Trenching chains").</summary>
    public static float Watts(float w) => 15000f * MathF.Pow(MathF.Max(w, 0.01f) / 0.3f, 1.8f);
}

public sealed partial class ConstructPartDef
{
    public TrenchPiece Trench; // a trencher piece (ConstructCutters.cs): None for every other part
    public CutterDef? Cutter; // a Cutter Chain's numbers (null: not a chain)
    public Vector3 TrenchThrow; // a Cutter Chain's or a Spoil Auger's spout (part frame): where what it throws leaves it
    public float RamForce; // a boring machine's Shield: what its rams push with (N; ConstructCutters.Bore.cs)
    public Vector3 RamAxis = Vector3.UnitZ; // ...which way they push it (part frame: the way it bores)
    public bool IsCutter => Cutter != null;
}

/// <summary>One Cutter Chain of a construct, server only: rebuilt with the construct, never saved (only its store is).</summary>
public struct CCutter
{
    public ushort Part;
    public bool Engaged; // its loop is in the ground: the trencher's pieces' boxes stay out of the ground's contacts, and one capped row stands for them
    public bool Touched; // a Cutter Drum's boxes met the ground's contacts in the last step (ConstructPhysicsContacts: its picks bite what they touch)
    public byte TouchHold; // ticks a touched drum stays engaged with no hold while it goes on into the face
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
    public float Bits0, Bits1, Bits2; // ground it cut short of a whole unit, by kind (a mixed load: each kind is kept, terrain brief C)
    public bool Running; // powered, its sprocket on its body, its Run let it (the last look)
    public float Share; // a wheel: the share of a whole wheel its Rim Arcs on this centre make (a whole Bucket Wheel 1; ConstructCutters.MergeWheels)
    public ushort Arcs; // a wheel of Rim Arcs short of a whole: which of the WheelSamples rim points an arc covers (0: all, a whole wheel)
    public Vector3 ArcB1, ArcB2; // ...the body-frame ways (across its axle) its points' angles are read from
    public Vector3 Moved; // a wheel: how far its centre has gone in the ground since its last bench cut (the slice's way)
    public float Reclaimed; // a wheel reclaiming a stockpile: units taken from the pile not yet whole (ConstructCutters.Reclaim.cs)
    public bool Reclaiming; // ...its rim is in a heap now

    // A boring machine's Face Wheel (ConstructCutters.Bore.cs): its drive line, fixed when it starts (HasBench: one is set), so the tunnel
    // stays straight however the machine sags in its bore. BenchA is the line's start, BenchB its way.
    public float Front; // how far along the line the bore is cut (m): the face
    public float RingAt; // where along the line the next lining ring starts (m; NaN: set from the shield's tail)
    public float Chew; // ground the wheel has cut at its face towards the next step (m of advance)
    public float Need; // ...what the next step holds (m of advance; 0: not measured yet)
    public bool NeedHeld; // ...and whether it is laid held (lined)
    public bool Ahead; // a Face Wheel: its next step has ground to cut (measured each slow tick)
    public int Steps; // steps cut on this line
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
public static partial class ConstructCutters
{
    public const float DirtEnergy = 50_000f; // J a cubic metre of dirt (design page); other ground is this times its hardness (GroundHardness.cs)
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
    private const int ThrowLump = 100; // units: what is thrown goes in lumps (one fill op, one bundle): a cubic metre of loose ground
    public static long CutOre, CutGround; // units every cutter has cut since start-up, ore and ground (for --trench-check; never saved)
    public const float WheelRimSpeed = 3f; // m/s at a bucket wheel's rim, any size (design page): its look turns at this
    private const int WheelSamples = 16; // points round a wheel's rim that feel the ground
    private const float WheelEdge = 0.6f; // where a wheel feels the ground either side of its plane, a share of its width (past the bench it last cut)
    private const float SlewShare = 0.8f; // a wheel moved this close to along its axle (the cosine) since its last cut was slewed: it cuts a round slice
    public static long WheelCuts; // round slices (DigKind.WheelCut) laid since start-up (for --wheel-check; never saved)
    private static readonly string[] Kinds = ["chain", "sprocket", "idler", "boom", "auger", "crumber", "pick", "wheel", "hub", "tumbler", "chute", "boxboom", "counterweight", "ladderframe", "facewheel", "shield", "erector", "drum", "apron"];

    // ---- The file ----------------------------------------------------------------------------------------------------

    /// <summary>A part's <c>"trencher"</c> block: which piece it is; a chain's loop, width and spout; an auger's spout.</summary>
    public static void ParseDef(ConstructPartDef d, JsonElement? block, string file)
    {
        if (block is not { } b)
            return;
        if (b.ValueKind != JsonValueKind.Object || !b.TryGetProperty("kind", out var k) || k.ValueKind != JsonValueKind.String || Array.IndexOf(Kinds, k.GetString()) is var at && at < 0)
            throw new ConstructPartException($"{file}: \"trencher\" is {{\"kind\": one of {string.Join(", ", Kinds)}, ...}}");
        ConstructParts.Known(b, ["kind", "root", "nose", "half", "width", "throw", "pitch", "axis", "share", "mid", "rate", "force"], file + ": trencher");
        d.Trench = (TrenchPiece)(at + 1);
        if (d.Trench == TrenchPiece.Shield)
        {
            d.RamForce = ConstructParts.Num(ConstructParts.Need(b, "force", file + ": trencher"), file, "trencher.force");
            ConstructParts.Range(d.RamForce, 1000, 1e9f, file, "trencher.force");
            if (ConstructParts.Opt(b, "axis") is { } ra)
                d.RamAxis = ConstructParts.Vec(ra, file, "trencher.axis");
            if (MathF.Abs(d.RamAxis.Length() - 1) > 0.01f || MathF.Abs(MathF.Abs(d.RamAxis.X) + MathF.Abs(d.RamAxis.Y) + MathF.Abs(d.RamAxis.Z) - 1) > 0.01f)
                throw new ConstructPartException($"{file}: a shield's axis is one of the part's axes");
            return;
        }
        if (!HasBin(d.Trench))
            return;
        if (!d.IsBin || d.IsVolumeStore || d.IsScoop)
            throw new ConstructPartException($"{file}: a trencher's chain or auger, a bucket wheel, a face wheel, a ring chute, a cutter drum or a gathering apron is a bin (\"storage\": {{\"bulk\": ...}})");
        d.TrenchThrow = ConstructParts.Vec(ConstructParts.Need(b, "throw", file + ": trencher"), file, "trencher.throw");
        if (d.Trench == TrenchPiece.Drum)
        {
            ParseDrum(d, b, file);
            return;
        }
        if (d.Trench == TrenchPiece.FaceWheel)
        {
            var fd = new CutterDef
            {
                IsFace = true,
                Root = ConstructParts.Vec(ConstructParts.Need(b, "root", file + ": trencher"), file, "trencher.root"),
                Axis = ConstructParts.Vec(ConstructParts.Need(b, "axis", file + ": trencher"), file, "trencher.axis"),
                Half = ConstructParts.Num(ConstructParts.Need(b, "half", file + ": trencher"), file, "trencher.half"),
                Width = ConstructParts.Num(ConstructParts.Need(b, "width", file + ": trencher"), file, "trencher.width"),
            };
            ConstructParts.Range(fd.Half, GroundBore.MinRadius, GroundBore.MaxRadius, file, "trencher.half");
            ConstructParts.Range(fd.Width, 0.05f, 8, file, "trencher.width");
            if (MathF.Abs(fd.Axis.Length() - 1) > 0.01f || MathF.Abs(MathF.Abs(fd.Axis.X) + MathF.Abs(fd.Axis.Y) + MathF.Abs(fd.Axis.Z) - 1) > 0.01f)
                throw new ConstructPartException($"{file}: a face wheel's axis is one of the part's axes");
            if (d.PowerDraw <= 0)
                throw new ConstructPartException($"{file}: a face wheel draws power (\"power\": watts)");
            d.Cutter = fd;
            d.DataIn = [ConstructGatherer.RunPort];
            return;
        }
        if (d.Trench == TrenchPiece.Wheel)
        {
            var wd = new CutterDef
            {
                IsWheel = true,
                Root = ConstructParts.Vec(ConstructParts.Need(b, "root", file + ": trencher"), file, "trencher.root"),
                Axis = ConstructParts.Vec(ConstructParts.Need(b, "axis", file + ": trencher"), file, "trencher.axis"),
                Half = ConstructParts.Num(ConstructParts.Need(b, "half", file + ": trencher"), file, "trencher.half"),
                Width = ConstructParts.Num(ConstructParts.Need(b, "width", file + ": trencher"), file, "trencher.width"),
                Share = ConstructParts.Opt(b, "share") is { } sh ? ConstructParts.Num(sh, file, "trencher.share") : 1f,
            };
            if (ConstructParts.Opt(b, "mid") is { } mid)
                wd.Mid = ConstructParts.Vec(mid, file, "trencher.mid");
            if (wd.Share < 1 && (wd.Mid.LengthSquared() < 0.01f || MathF.Abs(Vector3.Dot(Vector3.Normalize(wd.Mid), wd.Axis)) > 0.05f))
                throw new ConstructPartException($"{file}: a Rim Arc's mid is a way across its axle");
            wd.Mid = Vector3.Normalize(wd.Mid);
            ConstructParts.Range(wd.Half, 0.25f, 40, file, "trencher.half");
            ConstructParts.Range(wd.Width, 0.1f, 2 * GroundShape.BenchMaxRadius, file, "trencher.width");
            ConstructParts.Range(wd.Share, 0.05f, 1, file, "trencher.share");
            if (MathF.Abs(wd.Axis.Length() - 1) > 0.01f || MathF.Abs(MathF.Abs(wd.Axis.X) + MathF.Abs(wd.Axis.Y) + MathF.Abs(wd.Axis.Z) - 1) > 0.01f)
                throw new ConstructPartException($"{file}: a bucket wheel's axis is one of the part's axes");
            if (d.PowerDraw <= 0)
                throw new ConstructPartException($"{file}: a bucket wheel draws power (\"power\": watts)");
            wd.Rate = CutterDef.WheelRate(2 * wd.Half) * wd.Share;
            d.Cutter = wd;
            d.DataIn = [ConstructGatherer.RunPort];
            return;
        }
        if (d.Trench != TrenchPiece.Chain)
            return;
        var cd = new CutterDef
        {
            Root = ConstructParts.Vec(ConstructParts.Need(b, "root", file + ": trencher"), file, "trencher.root"),
            Nose = ConstructParts.Vec(ConstructParts.Need(b, "nose", file + ": trencher"), file, "trencher.nose"),
            Half = ConstructParts.Num(ConstructParts.Need(b, "half", file + ": trencher"), file, "trencher.half"),
            Width = ConstructParts.Num(ConstructParts.Need(b, "width", file + ": trencher"), file, "trencher.width"),
            Pitch = ConstructParts.Opt(b, "pitch") is { } pt ? ConstructParts.Num(pt, file, "trencher.pitch") : 0.2f,
            Rate = ConstructParts.Opt(b, "rate") is { } rt ? ConstructParts.Num(rt, file, "trencher.rate") : 0f, // (a bucket ladder's: its buckets cap it)
        };
        ConstructParts.Range(cd.Rate, 0, 100, file, "trencher.rate");
        ConstructParts.Range(cd.Half, 0.05f, 20, file, "trencher.half");
        ConstructParts.Range(cd.Width, 0.1f, 2 * GroundShape.BenchMaxRadius, file, "trencher.width");
        if (Vector3.Distance(cd.Root, cd.Nose) < 0.5f)
            throw new ConstructPartException($"{file}: a cutter chain's root and nose are at least 0.5 m apart");
        if (d.PowerDraw <= 0)
            throw new ConstructPartException($"{file}: a cutter chain draws power (\"power\": watts)");
        d.Cutter = cd;
        d.DataIn = [ConstructGatherer.RunPort];
    }

    /// <summary>Is this piece a bin of the cutters' (its file's <c>"trencher"</c> block takes a <c>"throw"</c>)?</summary>
    public static bool HasBin(TrenchPiece t) => t is TrenchPiece.Chain or TrenchPiece.Auger or TrenchPiece.Wheel or TrenchPiece.Chute or TrenchPiece.FaceWheel or TrenchPiece.Drum or TrenchPiece.Apron;

    /// <summary>Does this piece take what a cutter on its body cuts and hand it on (a Spoil Auger, a Ring Chute, a Gathering Apron)?</summary>
    public static bool Takes(TrenchPiece t) => t is TrenchPiece.Auger or TrenchPiece.Chute or TrenchPiece.Apron;

    /// <summary>A pressed chain (Pressed.BuildLike): its loop, spout and width grown with it, its power by its new width.</summary>
    internal static void Size(ConstructPartDef d, ConstructPartDef like, Vector3 s)
    {
        d.TrenchThrow = like.TrenchThrow * s;
        if (like.Trench == TrenchPiece.Shield)
        {
            var across = MathF.Sqrt(MathF.Max(1e-6f, (s.X * s.Y * s.Z) / MathF.Max(1e-3f, MathF.Abs(Vector3.Dot(like.RamAxis, s))))); // (its across: the two axes square to its rams)
            d.RamForce = like.RamForce * across * across; // (the rams' area grows with the shield's)
            d.RamAxis = like.RamAxis;
        }
        if (like.Cutter is not { } cd)
            return;
        d.Cutter = cd.Sized(s);
        if (cd.IsDrum)
        {
            d.Cutter.Rate = CutterDef.DrumRate(2 * d.Cutter.Half);
            d.PowerDraw = Pressed.Sig3(CutterDef.DrumWatts(d.Cutter.Rate));
            return;
        }
        if (cd.IsFace)
        {
            d.Cutter.Half = Math.Clamp(d.Cutter.Half, GroundBore.MinRadius, GroundBore.MaxRadius); // (a bore is at most 6 m round: a bigger wheel cuts the biggest bore)
            d.PowerDraw = Pressed.Sig3(CutterDef.FaceWatts(d.Cutter.Half));
            return;
        }
        if (cd.IsWheel)
            d.Cutter.Rate = CutterDef.WheelRate(2 * d.Cutter.Half) * cd.Share;
        else if (cd.Rate > 0)
            d.Cutter.Rate = CutterDef.LadderRate(d.Cutter.Width);
        d.PowerDraw = Pressed.Sig3(d.Cutter.Rate > 0 ? CutterDef.BucketWatts(d.Cutter.Rate) : CutterDef.Watts(d.Cutter.Width));
    }

    /// <summary>Does this piece go into the cut (its boxes leave the ground's contacts to its cutter's row while one on its body is in the ground)?</summary>
    public static bool Digs(TrenchPiece t) => t is TrenchPiece.Chain or TrenchPiece.Sprocket or TrenchPiece.Idler or TrenchPiece.Boom or TrenchPiece.Crumber
        or TrenchPiece.Wheel or TrenchPiece.Hub or TrenchPiece.Tumbler or TrenchPiece.LadderFrame or TrenchPiece.FaceWheel or TrenchPiece.Drum;

    /// <summary>
    /// After the body's cutters are found (ConstructScoops.RebuildScoops): Rim Arcs on one centre and axle, on one segment, cut as one
    /// wheel. The first keeps its place with the sum of their shares (at most a whole wheel); the rest leave the list (they turn and draw power
    /// with it: <see cref="ArcMates"/>).
    /// </summary>
    internal static void MergeWheels(Construct c)
    {
        for (var k = 0; k < c.CutterCount; k++)
        {
            ref var s = ref c.Cutters![k];
            var d = c.Parts[s.Part].D;
            s.Share = d.Cutter is { IsWheel: true } w ? w.Share : 1;
        }
        for (var k = c.CutterCount - 1; k > 0; k--)
        {
            ref var p = ref c.Parts[c.Cutters![k].Part];
            if (p.D.Cutter is not { IsWheel: true } wk || wk.Share >= 1)
                continue;
            for (var j = 0; j < k; j++)
            {
                ref var q = ref c.Parts[c.Cutters[j].Part];
                if (q.D.Cutter is not { IsWheel: true } wj || wj.Share >= 1 || !SameWheel(c, in p, wk, in q, wj))
                    continue;
                c.Cutters[j].Share = MathF.Min(1, c.Cutters[j].Share + c.Cutters[k].Share);
                c.Cutters[k] = c.Cutters[--c.CutterCount];
                break;
            }
        }
        for (var k = 0; k < c.CutterCount; k++)
            ArcMask(c, ref c.Cutters![k]);
    }

    /// <summary>Which rim points a wheel of Rim Arcs short of a whole covers (the empty part of its circle feels and cuts nothing).</summary>
    private static void ArcMask(Construct c, ref CCutter s)
    {
        s.Arcs = 0;
        ref var p = ref c.Parts[s.Part];
        if (p.D.Cutter is not { IsWheel: true } w || w.Share >= 1 || s.Share >= 0.999f)
            return;
        var axis = Rot24.Apply(p.Rot, w.Axis);
        s.ArcB1 = Rot24.Apply(p.Rot, w.Mid);
        s.ArcB2 = Vector3.Cross(axis, s.ArcB1);
        uint mask = 0;
        foreach (var i in c.Specials)
        {
            ref var q = ref c.Parts[i];
            if (q.D.Cutter is not { IsWheel: true } wq || wq.Share >= 1 || i != s.Part && !SameWheel(c, in p, w, in q, wq))
                continue;
            var m = Rot24.Apply(q.Rot, wq.Mid);
            var th = MathF.Atan2(Vector3.Dot(m, s.ArcB2), Vector3.Dot(m, s.ArcB1));
            var span = wq.Share * MathF.PI + 0.01f;
            for (var j = 0; j < WheelSamples; j++)
            {
                var d = MathF.Abs(MathF.IEEERemainder(MathF.Tau * j / WheelSamples - th, MathF.Tau));
                if (d <= span)
                    mask |= 1u << j;
            }
        }
        s.Arcs = mask == (1u << WheelSamples) - 1 ? (ushort)0 : (ushort)mask;
    }

    /// <summary>Does a rim point (world way <paramref name="dw"/> from the centre) lie on one of the wheel's arcs? (<paramref name="qi"/>: world to body.)</summary>
    private static bool OnArc(in CCutter s, Quaternion qi, Vector3 dw)
    {
        if (s.Arcs == 0)
            return true;
        var d = Vector3.Transform(dw, qi);
        var j = (int)MathF.Round(MathF.Atan2(Vector3.Dot(d, s.ArcB2), Vector3.Dot(d, s.ArcB1)) / (MathF.Tau / WheelSamples));
        j = ((j % WheelSamples) + WheelSamples) % WheelSamples;
        return (s.Arcs & (1 << j)) != 0;
    }

    /// <summary>Do two Rim Arcs make one wheel (one segment, one centre, one axle line, one radius)?</summary>
    private static bool SameWheel(Construct c, in CPart a, CutterDef wa, in CPart b, CutterDef wb) =>
        a.Seg == b.Seg && MathF.Abs(wa.Half - wb.Half) < 0.05f * wa.Half
        && Vector3.DistanceSquared(a.Pos + Rot24.Apply(a.Rot, wa.Root), b.Pos + Rot24.Apply(b.Rot, wb.Root)) < 0.04f
        && MathF.Abs(Vector3.Dot(Rot24.Apply(a.Rot, wa.Axis), Rot24.Apply(b.Rot, wb.Axis))) > 0.99f;

    /// <summary>The 10 Hz look: the other Rim Arcs of a lead's wheel show busy with it (so they draw their power and turn).</summary>
    private static void ArcMates(ConstructWorld world, Construct c, int lead, bool busy)
    {
        ref var p = ref c.Parts[lead];
        if (p.D.Cutter is not { IsWheel: true } w || w.Share >= 1)
            return;
        foreach (var i in c.Specials)
        {
            if (i == lead)
                continue;
            ref var q = ref c.Parts[i];
            if (q.D.Cutter is { IsWheel: true } wq && wq.Share < 1 && SameWheel(c, in p, w, in q, wq) && world.StoreOf(c, i) is { } st)
            {
                ConstructGatherer.SetHeld(world, st, ConstructGatherer.HeldOff(c, lead));
                ConstructGatherer.SetBusy(world, st, busy);
            }
        }
    }

    // ---- The step ----------------------------------------------------------------------------------------------------

    /// <summary>Is this part a trencher piece that leaves the ground's contacts to its chain's row while a chain on its body is in the ground?</summary>
    public static bool InCut(Construct c, int part) => c.CutterInGround && Digs(c.Parts[part].D.Trench);

    /// <summary>The ground's contacts met a cutter's box that wasn't engaged (physics step): a turning Cutter Drum takes it as in the face.</summary>
    internal static void Touch(Construct c, int part)
    {
        for (var k = 0; k < c.CutterCount; k++)
            if (c.Cutters![k].Part == part)
                c.Cutters[k].Touched = true;
    }

    /// <summary>Has the body what turns this cutter: a Trencher Sprocket or a Tumbler for a chain, a Bucket Wheel Hub for a wheel?</summary>
    private static bool HasSprocket(Construct c, CutterDef cd)
    {
        if (cd.IsDrum)
            return true; // (a Cutter Drum turns on its own gearbox)
        foreach (var i in c.Specials) // (a trencher piece is never plain: its Trench field makes it special)
            if (cd.IsFace ? c.Parts[i].D.Trench == TrenchPiece.Shield : cd.IsWheel ? c.Parts[i].D.Trench == TrenchPiece.Hub : c.Parts[i].D.Trench is TrenchPiece.Sprocket or TrenchPiece.Tumbler)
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

    /// <summary>Where a part's lumps leave it (a chute's lip, a chain's or an auger's spout), in the world.</summary>
    internal static Vector3 Spout(Construct c, int part)
    {
        ref var p = ref c.Parts[part];
        c.WorldFrame(p.Seg, out var q, out var t);
        return At(p, q, t, p.D.TrenchThrow);
    }

    private static Vector3 Dir(in CPart p, Quaternion q, Vector3 v) => Vector3.Transform(Rot24.Apply(p.Rot, v), q);

    /// <summary>How far a point is under the ground (below 0: above it), through <see cref="TerrainData"/> or the planetoid.</summary>
    internal static float Depth(IWorldQuery query, Vector3 p)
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
            s.Running = !p.Broken && ConstructRecycler.Powered(world, c, s.Part) && !ConstructGatherer.HeldOff(c, s.Part) && HasSprocket(c, p.D.Cutter!);
            ConstructGatherer.SetHeld(world, st, ConstructGatherer.HeldOff(c, s.Part));
            Hand(world, query, c, ref s, st);
            ConstructGatherer.SetBusy(world, st, s.Linger > 0 && s.Running);
            ArcMates(world, c, s.Part, s.Linger > 0 && s.Running);
        }
        if (p.D.Cutter is { IsFace: true } fc)
        {
            Face(world, query, c, ref s, in p, fc, st, slow, dt); // (asleep too: a boring machine chewing at its face stands still, and wakes when its rams have room to push)
            return;
        }
        if (c.Asleep)
        {
            s.HasLast = false; // (Engaged stays as it was, as a scoop's does: a body woken with its boom in the slot keeps its pieces off the ground's contacts)
            if (s.Reclaiming && p.D.Cutter is { IsWheel: true } rd) // (a parked reclaimer sleeps but its turning wheel still takes from the heap: it doesn't move, so the pile is where it was)
            {
                c.WorldFrame(p.Seg, out var rq, out var rt);
                s.Reclaiming = !p.Broken && s.Running && Reclaim(world, c, ref s, rd, st, At(p, rq, rt, rd.Root), Dir(p, rq, rd.Axis), dt);
                if (s.Reclaiming)
                    s.Linger = BusyLinger;
            }
            return;
        }
        var d = p.D;
        var cd = d.Cutter!;
        if (cd.IsWheel)
        {
            Wheel(world, query, c, ref s, in p, cd, st, slow, dt);
            return;
        }
        if (cd.IsDrum)
        {
            Drum(world, query, c, ref s, in p, cd, st, slow, dt);
            return;
        }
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
            var chew = (cd.Rate > 0 ? cd.Rate * DirtEnergy / energy : d.PowerDraw / energy) * dt; // (m3 the chain's power cuts this tick; a bucket ladder's buckets cap it, slower in harder ground)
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

    /// <summary>
    /// A bucket wheel's tick (from <see cref="One"/>): its rim felt at <see cref="WheelSamples"/> points round its centre in the wheel's plane.
    /// In the ground (as it is now) it is engaged; the face it bites (its depth into the ground as built) and how its centre moves give the
    /// ground it goes through: slewed along its axle, the rim's segment under the ground; crowded in its own plane, its width by that depth;
    /// lowered, its width by the chord. Its buckets cut at most <see cref="CutterDef.Rate"/> (by its Rim Arcs' share, slower in harder
    /// ground); the rest is the backlog that holds it back, as a chain's. A slice's worth of ground (its face area by a metre) lays a bench
    /// cut over what the rim has in the ground, swept the way the centre went since the last one.
    /// </summary>
    private static void Wheel(ConstructWorld world, IWorldQuery query, Construct c, ref CCutter s, in CPart p, CutterDef cd, CStore st, bool slow, float dt)
    {
        c.WorldFrame(p.Seg, out var q, out var t);
        var centre = At(p, q, t, cd.Root);
        var axis = Dir(p, q, cd.Axis);
        var move = s.HasLast ? centre - s.LastRoot : Vector3.Zero;
        (s.LastRoot, s.LastNose, s.HasLast) = (centre, centre, true);
        if (move.Length() > MaxSpeed * dt)
            move = Vector3.Zero;
        s.Reclaiming = !p.Broken && s.Running && Reclaim(world, c, ref s, cd, st, centre, axis, dt);
        if (s.Reclaiming)
        {
            s.Engaged = false; // (in a heap, not the ground: loose ore holds it back no more than its own weight)
            s.Swept = s.Backlog = 0;
            s.Linger = BusyLinger;
            return;
        }
        var g = world.ScoopGround;
        if (g is not { Live: true } || p.Broken || c.PartCount < 2 || s.Hard > 0)
        {
            s.Engaged = false;
            s.Swept = s.Backlog = 0;
            return;
        }
        var up = GravityFrames.UpAt(centre);
        var down = up - axis * Vector3.Dot(up, axis); // (the wheel's plane's up)
        if (down.LengthSquared() < 0.01f)
        {
            s.Engaged = false; // (a wheel lying flat: its rim isn't a cutter)
            return;
        }
        var u1 = Vector3.Normalize(down);
        var u2 = Vector3.Cross(axis, u1);
        var r = cd.Half;
        var qi = Quaternion.Conjugate(q);
        float deepest = float.NegativeInfinity;
        var low = centre - u1 * r; // (the rim point deepest in the ground: the hold's row)
        for (var i = 0; i < WheelSamples; i++)
        {
            var a = MathF.Tau * i / WheelSamples;
            var dw = MathF.Cos(a) * u1 + MathF.Sin(a) * u2;
            if (!OnArc(in s, qi, dw))
                continue; // (a wheel of Rim Arcs short of a whole: no buckets there)
            var pt = centre + r * dw;
            foreach (var e in (ReadOnlySpan<float>)[-WheelEdge * cd.Width, 0, WheelEdge * cd.Width])
            {
                var dep = Depth(query, pt + axis * e);
                if (dep > deepest)
                    (deepest, low) = (dep, pt);
            } // (the buckets' sides too: a slewed wheel's leading side is in the face as it is now)
        }
        var bite = deepest; // (how deep its rim is in the ground as it is now: the slice it takes)
        if (deepest <= -0.05f)
        {
            if (s.Engaged && s.Swept > 0.05f && slow)
                WheelBench(world, query, g, c, ref s, cd, st, centre, axis, u1, up, qi, true);
            s.Engaged = false;
            s.Swept = s.Backlog = 0;
            s.Moved = Vector3.Zero;
            s.HasBench = false;
            return;
        }
        var h = Math.Clamp(bite, 0.05f, 2 * r); // (how deep the rim bites into the ground as built)
        var chord = 2 * MathF.Sqrt(MathF.Max(0, 2 * r * h - h * h));
        var seg = r * r * MathF.Acos(Math.Clamp((r - h) / r, -1, 1)) - (r - h) * MathF.Sqrt(MathF.Max(0, 2 * r * h - h * h)); // (the rim's segment under the ground)
        var w = cd.Width;
        var inPlane = Vector3.Cross(up, axis);
        inPlane = inPlane.LengthSquared() > 1e-4f ? Vector3.Normalize(inPlane) : u2;
        var v = move / dt;
        var rate = MathF.Abs(Vector3.Dot(v, axis)) * seg + MathF.Abs(Vector3.Dot(v, inPlane)) * w * h + MathF.Max(0, -Vector3.Dot(v, up)) * w * chord; // (m3/s it goes through)
        s.Engaged = true;
        var table = DiggingTable.Current;
        var energy = s.Energy > 0 ? s.Energy : DirtEnergy;
        var face = MathF.Max(seg, w * h); // (m2: what a metre of slew or crowd takes)
        var force = energy * face;
        var moving = rate > 0.005f;
        var way = moving ? Vector3.Normalize(v + new Vector3(1e-6f)) : Vector3.Zero;
        float hold;
        if (s.Running)
        {
            var swept = rate * dt;
            var chew = cd.Rate / cd.Share * MathF.Min(1, s.Share) * DirtEnergy / energy * dt; // (m3 its buckets take this tick: harder ground fills them slower)
            s.Swept += swept;
            s.Moved += move;
            s.Backlog = Math.Clamp(s.Backlog + swept - chew, 0, face * 4);
            hold = Math.Clamp(s.Backlog / MathF.Max(face * 0.25f, 1e-3f), LightHold, table.ScoopFullForce);
            if (moving)
                s.Linger = BusyLinger;
            if (slow && (s.Swept >= face * BenchEvery || s.Swept > 0.02f && (!s.HasBench || Vector3.Dot(s.BenchA - (centre - u1 * r), up) >= PlungeEvery)))
                WheelBench(world, query, g, c, ref s, cd, st, centre, axis, u1, up, qi, false);
        }
        else
            hold = table.ScoopFullForce; // (a still wheel is a solid in the face)
        s.Row = low;
        s.Up = moving ? -way : up;
        s.Drag = force * LightHold;
        s.Cap = force * hold;
    }

    /// <summary>
    /// A bucket wheel's bench cut: a level box over every rim point in the ground (and the buckets' width either side of the wheel's plane),
    /// along the way its centre went since the last cut (or along its axle: a slew) and back to the last bench, its floor at the rim's lowest.
    /// Wider than a bench can take (half <see cref="GroundShape.BenchMaxRadius"/>), it keeps the middle.
    /// </summary>
    private static void WheelBench(ConstructWorld world, IWorldQuery query, IScoopGround g, Construct c, ref CCutter s, CutterDef cd, CStore st, Vector3 centre, Vector3 axis, Vector3 u1, Vector3 up, Quaternion qi, bool last)
    {
        var table = DiggingTable.Current;
        if (!g.LogRoom)
        {
            ConstructScoops.Mark(world, st, ConstructScoops.BlockLogFull);
            return;
        }
        if (world.ScoopOps >= table.ScoopOpsPerStep)
            return;
        var line = s.Moved - up * Vector3.Dot(s.Moved, up);
        if (line.LengthSquared() < 0.01f)
            line = axis - up * Vector3.Dot(axis, up);
        if (line.LengthSquared() < 1e-4f)
            return;
        line = Vector3.Normalize(line);
        var across = Vector3.Normalize(Vector3.Cross(up, line));
        var u2 = Vector3.Cross(axis, u1);
        var r = cd.Half;
        float smin = float.MaxValue, smax = float.MinValue, cmin = float.MaxValue, cmax = float.MinValue, floor = float.MaxValue, top = float.MinValue;
        var o = centre;
        for (var i = 0; i < WheelSamples; i++)
        {
            var a = MathF.Tau * i / WheelSamples;
            var dw = MathF.Cos(a) * u1 + MathF.Sin(a) * u2;
            if (!OnArc(in s, qi, dw))
                continue;
            var pt0 = centre + r * dw;
            foreach (var e in (ReadOnlySpan<float>)[-WheelEdge * cd.Width, 0, WheelEdge * cd.Width])
            {
                var pt = pt0 + axis * e;
                var dep = Depth(query, pt);
                if (dep <= 0)
                    continue;
                var rel = pt - o;
                var sp = Vector3.Dot(rel, line);
                var cp = Vector3.Dot(rel, across);
                (smin, smax, cmin, cmax) = (MathF.Min(smin, sp), MathF.Max(smax, sp), MathF.Min(cmin, cp), MathF.Max(cmax, cp));
                var hgt = Vector3.Dot(pt - o, up);
                floor = MathF.Min(floor, hgt);
                top = MathF.Max(top, hgt + dep);
            }
        }
        if (smin > smax)
            return;
        if (s.HasBench)
            foreach (var e in (ReadOnlySpan<Vector3>)[s.BenchA, s.BenchB])
            {
                var rel = e - o;
                var sp = Vector3.Dot(rel, line);
                if (MathF.Abs(Vector3.Dot(rel, across) - (cmin + cmax) * 0.5f) <= MathF.Max(cmax - cmin, cd.Width) && sp > smin - 4 && sp < smax + 4 && MathF.Max(smax, sp) - MathF.Min(smin, sp) <= GroundShape.BenchMaxLength - 1)
                    (smin, smax) = (MathF.Min(smin, sp), MathF.Max(smax, sp));
            }
        var half = Math.Clamp((cmax - cmin) * 0.5f, MinWidth, GroundShape.BenchMaxRadius);
        var mid = o + across * ((cmin + cmax) * 0.5f);
        var height = Math.Clamp(top + Headroom - floor, TerrainEdits.MinSpan + 0.05f, GroundShape.BenchMaxHeight);
        var len = MathF.Min(smax - smin, GroundShape.BenchMaxLength);
        Cut(world, query, g, c, ref s, st, mid + line * (smax - len) + up * floor, mid + line * smax + up * floor, half, height, up, last, Slice(in s, cd, centre, axis));
        s.Moved = Vector3.Zero;
    }

    /// <summary>
    /// A whole wheel slewed (moved along its axle since its last cut, within <see cref="SlewShare"/>) cuts its disc swept that way
    /// (<see cref="DigKind.WheelCut"/>, its buckets' width either side included), so the floor and the face's toe it leaves are its rim's arc;
    /// crowded or lowered in its own plane, a wheel of Rim Arcs short of a whole or one past <see cref="GroundBore.WheelMaxRadius"/> cuts the
    /// bench box (default: no slice).
    /// </summary>
    private static DigOp Slice(in CCutter s, CutterDef cd, Vector3 centre, Vector3 axis)
    {
        var moved = s.Moved.Length();
        if (s.Arcs != 0 || cd.Half > GroundBore.WheelMaxRadius || cd.Half < GroundBore.MinRadius || moved < 0.01f)
            return default;
        var dir = s.Moved / moved;
        if (MathF.Abs(Vector3.Dot(dir, axis)) < SlewShare)
            return default;
        var hw = WheelEdge * cd.Width + 0.05f; // (as far either side of its plane as its rim feels the ground)
        var b = centre + dir * hw;
        var a = centre - s.Moved - dir * hw;
        if (Vector3.Distance(a, b) > GroundBore.MaxLength)
            a = b - dir * GroundBore.MaxLength;
        return new DigOp(DigKind.WheelCut, a, cd.Half, To: b);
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
        Cut(world, query, g, c, ref s, st, a, b, MathF.Min(MathF.Max(cd.Width * 0.5f, MinWidth), GroundShape.BenchMaxRadius), height, up, last);
    }

    /// <summary>
    /// A bench cut laid (both cutters): a level box from <paramref name="a"/> to <paramref name="b"/> (its floor's middle line),
    /// <paramref name="half"/> each side and <paramref name="height"/> up. What it measures, ore and ground, is owed to the cutter's bin.
    /// </summary>
    private static void Cut(ConstructWorld world, IWorldQuery query, IScoopGround g, Construct c, ref CCutter s, CStore st, Vector3 a, Vector3 b, float half, float height, Vector3 up, bool last, DigOp wheel = default)
    {
        var table = DiggingTable.Current;
        var op = new DigOp(DigKind.BenchCut, a, half, To: b + up * height).Quantised;
        var asked = op;
        var kept = world.PitPlans.KeepBench(ref op); // (a guarded pit plan's walls and floor: false, nothing of it may be cut; PitPlans.cs)
        var round = wheel.Kind == DigKind.WheelCut && kept && op == asked && !world.PitPlans.Guarded(wheel); // (a wheel's slice clear of every guarded plan; near one, the box kept to it)
        if (round)
            op = wheel.Quantised;
        var (oa, ob) = kept && op != asked && !round ? (op.At, PitPlan.AtHeight(op.To, PitPlan.HeightOf(op.At))) : (a, b); // (kept to the plan: the ore is looked for in what is cut)
        Span<float> vol = stackalloc float[(int)GroundKind.COUNT];
        var total = kept ? g.Measure(in op, vol) : 0;
        world.ScoopOps++;
        (s.HasBench, s.BenchA, s.BenchB) = round ? (true, op.At - up * op.Radius, op.To - up * op.Radius) : (true, a, b); // (a slice's floor under its line)
        if (round)
            WheelCuts++;
        s.Swept = 0;
        if (total <= 0.001f)
        {
            if (!last)
                s.Hard = HardSeconds; // (the loop is in ground a bench can't take, bedrock or the map's edge: its pieces meet the ground a while, as a scoop's do)
            return;
        }
        var ore = default(OreTake);
        var hasOre = world.Resources is { } field && (round ? field.OreCutBore(op.At, op.To, op.Radius, out ore)
            : field.OreCutBox(oa, ob, op.Radius, kept && op != asked ? PitPlan.HeightOf(op.To) - PitPlan.HeightOf(op.At) : height, out ore));
        var share = hasOre ? ore.Share : 0f;
        var hard = g.Hardness(in op, vol, share); // (the measure above, before the dig: hard rock, GroundHardness.cs)
        if (g.Dig(op) == 0)
            return;
        Yield(world, query, c, ref s, st, vol, total, hasOre, in ore, hard);
    }

    /// <summary>What a cut gave (its measure <paramref name="vol"/> of <paramref name="total"/>, the ore body's share of it), owed to the cutter's bin; its cutting energy is dirt's times <paramref name="hard"/>.</summary>
    private static void Yield(ConstructWorld world, IWorldQuery query, Construct c, ref CCutter s, CStore st, ReadOnlySpan<float> vol, float total, bool hasOre, in OreTake ore, float hard)
    {
        var table = DiggingTable.Current;
        var share = hasOre ? ore.Share : 0f;
        // Each kind of ground it passed through, and the ore of the body: the bin holds them as a mixed load.
        var groundUnits = 0f;
        for (var k = 0; k < vol.Length; k++)
            groundUnits += vol[k] * (1 - share) * table.Units[k];
        var oreUnits = hasOre ? ore.UnitsIn(total) : 0;
        // Cutting energy of what it met: dirt's times how hard it was (GroundHardness: each kind's share, stone by its rock layer, rubble and
        // heaps as loose ground, ore at its own; the table's stone 3, sand 0.7 and ore 2 are the design page's 150, 35 and 100 kJ).
        s.Energy = DirtEnergy * hard;
        CutOre += (long)oreUnits;
        CutGround += (long)groundUnits;
        if (oreUnits >= 1)
        {
            Owe(world, query, c, ref s, st, ore.Material, oreUnits);
            world.Resources?.TakeOre(ore.Deposit, (int)oreUnits);
        }
        OweKind(world, query, c, ref s, st, ref s.Bits0, GroundKind.Dirt, vol[(int)GroundKind.Dirt] * (1 - share) * table.Units[(int)GroundKind.Dirt]);
        OweKind(world, query, c, ref s, st, ref s.Bits1, GroundKind.Stone, vol[(int)GroundKind.Stone] * (1 - share) * table.Units[(int)GroundKind.Stone]);
        OweKind(world, query, c, ref s, st, ref s.Bits2, GroundKind.Sand, vol[(int)GroundKind.Sand] * (1 - share) * table.Units[(int)GroundKind.Sand]);
    }

    /// <summary>One kind of ground a cut gave: whole units owed to the bin, the fraction kept for the next cut.</summary>
    private static void OweKind(ConstructWorld world, IWorldQuery query, Construct c, ref CCutter s, CStore st, ref float bits, GroundKind kind, float units)
    {
        if (units <= 0)
            return;
        bits += units;
        var whole = (int)bits;
        if (whole <= 0)
            return;
        bits -= whole;
        Owe(world, query, c, ref s, st, Game.MaterialOf(kind), whole);
    }

    /// <summary>What a bench cut gave goes into the chain's bin, or waits as owed (one material) until the bin has passed on what it holds.</summary>
    private static void Owe(ConstructWorld world, IWorldQuery query, Construct c, ref CCutter s, CStore st, byte material, float units)
    {
        if (s.Owed >= 1f && s.OwedMat != material)
            Pay(world, c, ref s, st);
        if (s.Owed < 1f && s.OwedMat != material)
            s.Owed = 0; // (less than a unit of the last kind: dust)
        if (s.Owed >= 1f && s.OwedMat != material)
        {
            // (the bin is full of the other: the older is thrown at once, beside the trench, so nothing waits behind it)
            Throw(world, query, c, s.Part, st, ref s, force: true);
            Pay(world, c, ref s, st);
        }
        if (s.Owed >= 1f && s.OwedMat != material)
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
        if (whole <= 0)
            return;
        var put = world.Deposit(c, s.Part, whole, s.OwedMat); // (a cutter's bin takes a mix: BulkLoads)
        s.Owed -= put;
    }

    // ---- Handing on and throwing -------------------------------------------------------------------------------------

    /// <summary>
    /// 10 Hz: the chain's (or wheel's) bin hands what it holds to a Spoil Auger or a Ring Chute on its body (the nearest with room for it), pays in what it owes, and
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
        if (!hasAuger && !LinkedOut(c, s.Part) || s.Owed >= 1f && !hasAuger) // (owed past a Pay: its bin is full)
            Throw(world, query, c, s.Part, st, ref s, force: false);
        // The augers: throw what no belt or chute takes.
        foreach (var i in c.Specials)
        {
            ref var ap = ref c.Parts[i];
            if (!Takes(ap.D.Trench) || ap.Broken || world.StoreOf(c, i) is not { Amount: > 0 } ast)
                continue;
            if (LinkedOut(c, i))
                continue;
            var none = default(CCutter);
            Throw(world, query, c, i, ast, ref none, force: st.Amount > 0 && st.Material != ast.Material); // (the chain waits with another material: what the auger holds goes now, whatever its size)
            ConstructGatherer.SetBusy(world, ast, true);
        }
    }

    /// <summary>The nearest whole Spoil Auger, Ring Chute or Gathering Apron on the body that takes <paramref name="material"/> (0: any at all), or -1.</summary>
    private static int Auger(ConstructWorld world, Construct c, int from, byte material)
    {
        var best = -1;
        var bestD = float.MaxValue;
        foreach (var i in c.Specials)
        {
            ref var ap = ref c.Parts[i];
            if (!Takes(ap.D.Trench) || ap.Broken || world.StoreOf(c, i) is not { } ast)
                continue;
            if (material != 0 && (ast.Amount > 0 && ast.Material != material || ast.Amount >= ConstructStorage.Capacity(c, i, ast) || ast.Amount == 0 && ConstructStorage.Capacity(c, i) * RecyclingTable.Current.BinShare(material) < 1))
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
        var each = c.Parts[part].D.Trench is TrenchPiece.Wheel or TrenchPiece.Chute or TrenchPiece.Apron or TrenchPiece.Drum ? Math.Max(ThrowLump, ConstructStorage.Capacity(c, part, st) / 4) : ThrowLump; // (a bucket wheel's flow drops in bigger lumps: fewer fill ops and bundles)
        var lump = force ? st.Amount : Math.Min(st.Amount, each);
        if (!force && st.Amount < each && st.Amount < ConstructStorage.Capacity(c, part, st) / 2)
            return; // (it waits for a lump: one op or one bundle at a time)
        ref var p = ref c.Parts[part];
        c.WorldFrame(p.Seg, out var q, out var t);
        var from = p.D.Cutter is { IsFace: true } && FaceSpout(c) is { } tail ? tail : At(p, q, t, p.D.TrenchThrow); // (a boring machine's spoil leaves behind its shield)
        var gravity = ConstructGravity.GravityFor(c, from);
        var pull = gravity.Length();
        var down = pull > 0.01f ? gravity / pull : -GravityFrames.UpAt(from);
        var pour = (float)lump;
        ConstructScoops.Into(world, query, c, part, ref pour, lump, lump, true, st, from, down, lump);
        if (force && st.Amount > 0 && !ConstructFar.Unwatched(world, c))
        {
            // (what one lump didn't take is set down beside it as one bundle, not lost: a bucket ladder's mixed load with no belt or chute
            // that takes its kind, terrain brief Q)
            // (a mixed bin: each kind its own bundle, as Withdraw brings the next kind up)
            var at = from + down * 0.2f;
            for (var kind = 0; kind < 8 && st.Amount > 0; kind++)
            {
                var load = Math.Min(st.Amount, ushort.MaxValue);
                if (!world.SpillBundle(st.Material, load, at, c.PointVel(at)))
                    break;
                if (world.LastSpilled is { } spilt)
                    spilt.Origin = $"set down by body {c.Id}'s {c.DefOf(part).Name} (part {part}): another material waits behind it";
                world.Withdraw(c, part, load);
            }
        }
        if (force && st.Amount > 0)
        {
            Console.WriteLine($"[trench] body {c.Id}'s {c.DefOf(part).Name} (part {part}) dropped {st.Amount} {RecyclingTable.Current.NameOf(st.Material)}: nowhere to throw it");
            world.Withdraw(c, part, st.Amount);
        }
    }

    // ---- The look line -----------------------------------------------------------------------------------------------

    /// <summary>The share of a whole wheel this cutter's wheel has on its body (its Rim Arcs on one centre; a Bucket Wheel 1). Both peers.</summary>
    public static float WheelShare(Construct c, int part, CutterDef cd)
    {
        if (!cd.IsWheel || cd.Share >= 1)
            return 1;
        ref var p = ref c.Parts[part];
        var sum = 0f;
        foreach (var i in c.Specials)
        {
            ref var q = ref c.Parts[i];
            if (q.D.Cutter is { IsWheel: true } wq && wq.Share < 1 && (i == part || SameWheel(c, in p, cd, in q, wq)))
                sum += wq.Share;
        }
        return MathF.Min(1, sum);
    }

    /// <summary>"Cutter Chain: 0.30 m wide, 15 kW - cutting, 12/60 dirt - Spoil out: a Spoil Auger takes it".</summary>
    public static string Look(Construct c, int part, ConstructPartDef d, CStore st, ConstructWorld? world = null)
    {
        var tbl = RecyclingTable.Current;
        var held = st.Amount > 0 ? BulkLoads.Line(c, part, d, st) : "empty";
        if (d.Cutter is not { } cd)
            return $"{d.Name}: {held} - {(st.Busy ? "throwing" : "idle")}{(LinkedOut(c, part) ? $" - its {(d.Trench is TrenchPiece.Chute or TrenchPiece.Apron ? "Out" : "Spoil out")} link takes it" : d.Trench is TrenchPiece.Chute or TrenchPiece.Apron ? " - drops off its lip" : " - throws off its spout")}";
        var sprocket = HasSprocket(c, cd);
        if (cd.IsFace)
            return FaceLook(world, c, part, d, cd, st, sprocket, held);
        var rate = cd.Rate > 0 ? cd.Rate / cd.Share * MathF.Min(1, WheelShare(c, part, cd)) : 0;
        if (cd.IsDrum)
            return DrumLook(c, part, d, cd, st, held);
        if (cd.IsWheel)
        {
            var d2 = 2 * cd.Half;
            var ws = st.Held ? "held off: its Run wire is off" : !sprocket ? "no Bucket Wheel Hub on its body to turn it" : st.Busy ? "cutting" : "turning: slew or crowd it into a face";
            var whole = cd.Share < 1 ? $", {WheelShare(c, part, cd) * 4:0} of 4 arcs" : "";
            return $"{d.Name}: {d2:0.0} m wheel{whole}, {CutterDef.WheelBuckets(d2)} buckets, {rate:0.00} m3/s in dirt, {d.PowerDraw / 1000f:0} kW, benches to {0.6f * d2:0.0} m - {ws} - {held}";
        }
        if (cd.Rate > 0)
        {
            var ls = st.Held ? "held off: its Run wire is off" : !sprocket ? "no Tumbler on its body to turn it" : st.Busy ? "digging" : "running: lower it into the ground";
            return $"{d.Name}: {cd.Width:0.00} m buckets, {rate:0.00} m3/s in dirt, {d.PowerDraw / 1000f:0} kW, digs {Vector3.Distance(cd.Root, cd.Nose) * 0.7f:0.0} m deep - {ls} - {held}";
        }
        var state = st.Held ? "held off: its Run wire is off" : !sprocket ? "no Trencher Sprocket on its body to turn it" : st.Busy ? "cutting" : "running: push it into the ground";
        var reach = Vector3.Distance(cd.Root, cd.Nose) * 0.87f;
        return $"{d.Name}: {cd.Width:0.00} m wide, {d.PowerDraw / 1000f:0} kW, digs {reach:0.0} m deep at 60 degrees - {state} - {held}";
    }
}
