using System.Numerics;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>A drill kit piece (a part's "drill": {"piece": ...}; ConstructDrillRig).</summary>
public enum DrillPiece : byte { None, Bit, Rod, Head, Mast, Hopper, Pick }

/// <summary>A drill bit's kind: how fast it bores each ground, and how much it draws.</summary>
public enum DrillBitKind : byte { None, Tricone, Drag, Auger, Core }

/// <summary>
/// The drill kit's rig (ore extraction kit, brief E, Sean 2026-12-01; docs/sandbox/constructs/gathering-and-salvage.md "The drill kit").
/// A rig is pieces on one construct: a Rotary Head (the machine: power or a drive shaft, Run, its line state and look line), Drill Rods
/// and a bit under it, a Collar Hopper the cuttings land in, a mast to hang it on. Every piece is pressed at any size; the numbers come
/// from the pieces' sizes:
/// <list type="bullet">
/// <item>The bit's diameter d sets the rate, 10 x (d / 0.25)^2 ore a second, and the draw cone, radius 6 d. A head turns a bit up to half
/// its own width across, a rod one up to 4 times its own: past either the rig works the bit as that size, and its look line names the piece.</item>
/// <item>The string is the rods: how deep a rig bores is the length of every Drill Rod on it (in its string, welded on as spares or held in a Piece Rack on it). The
/// string below the collar isn't simulated: the bit stays at the collar, and the bore is a depth on the head's store (JobAmount, mm,
/// saved), 3 m a minute over the ground's hardness (a bit's own factor for dirt, stone and ore), with 15 s at every rod's joint.</item>
/// <item>Only a 1 m collar is dug (one ball op as it starts): a bore is a cased hole, not dug ground.</item>
/// <item>Once the bore reaches an ore body (<see cref="ResourceField.OreAt"/> at its tip), the head draws that body's ore from every 3 m
/// spot within the cone, half of what each spot's column holds down to the rig's reach (the rest stays for an excavator). When every
/// spot is worked out, a drill-follow rail steps it on 2 x 6 d (<see cref="ConstructDrillFollow"/>), and a moved bit starts a new bore.</item>
/// <item>A Core Crown bores on through any ore to the rods' reach, logging what it passes (<see cref="CoreLogSet.Note"/>: the Planner's Section
/// view), and draws only there, from the first body down its hole.</item>
/// </list>
/// Server, from the gatherer's 10 Hz step. A bore's spot list is made once (its columns read a few spots a step), so a step allocates
/// nothing but a new bore's arrays.
/// </summary>
public static class ConstructDrillRig
{
    public const float RefBit = 0.25f; // m: the bit the rate is quoted at
    public const float RefRate = 10f; // ore a second at RefBit
    public const float ConeRadius = 6f; // the draw cone's radius, in bit diameters
    public const float BoreMetresPerSecond = 3f / 60f; // in ground of hardness 1
    public const float RodChangeSeconds = 15f;
    public const float OreHardness = 2f; // the ore band's (between dirt and stone)
    public const float DrawShare = 0.5f; // of what a spot's column holds: the rest stays for an excavator
    public const float CollarRadius = 1f; // the collar's dig (m)
    public const float Moved = 0.5f; // m: a bit this far off its collar has left its bore
    public const float StartAbove = 0.3f, StartBelow = 1.6f; // m: how near the ground a bit's foot must be to start a bore
    public const float HeadBitShare = 0.5f, RodBitTimes = 4f; // the most bit a head (by its width) and a rod (by its own) turn
    private const int ColumnsPerStep = 8; // spot columns a step reads
    private const float ColumnStep = 1f; // m between a column's samples
    public const int MaxSpots = 160; // a 3 m bit's cone holds about 113

    public static void ReadPiece(ConstructPartDef d, JsonElement e, string file)
    {
        if (e.ValueKind != JsonValueKind.Object)
            throw new ConstructPartException($"{file}: \"drill\" is an object (piece, and a bit's kind)");
        ConstructParts.Known(e, ["piece", "bit"], "drill");
        d.Drill = ConstructParts.Str(ConstructParts.Need(e, "piece", "drill"), file, "drill.piece") switch
        {
            "bit" => DrillPiece.Bit,
            "rod" => DrillPiece.Rod,
            "head" => DrillPiece.Head,
            "mast" => DrillPiece.Mast,
            "hopper" => DrillPiece.Hopper,
            "pick" => DrillPiece.Pick,
            var s => throw new ConstructPartException($"{file}: drill.piece \"{s}\" is bit, rod, head, mast, hopper or pick"),
        };
        if (ConstructParts.Opt(e, "bit") is { } b)
            d.DrillBit = ConstructParts.Str(b, file, "drill.bit") switch
            {
                "tricone" => DrillBitKind.Tricone,
                "drag" => DrillBitKind.Drag,
                "auger" => DrillBitKind.Auger,
                "core" => DrillBitKind.Core,
                var s => throw new ConstructPartException($"{file}: drill.bit \"{s}\" is tricone, drag, auger or core"),
            };
        if (d.Drill == DrillPiece.Bit && d.DrillBit == DrillBitKind.None)
            throw new ConstructPartException($"{file}: a drill bit names its kind (drill.bit)");
    }

    /// <summary>A bit kind's boring speed in dirt (and sand), stone and ore, and its share of the rate it draws at.</summary>
    public static (float Dirt, float Stone, float Ore, float Draw) Factors(DrillBitKind k) => k switch
    {
        DrillBitKind.Tricone => (0.8f, 1f, 1f, 1f),
        DrillBitKind.Drag => (1.5f, 0.35f, 0.6f, 1f),
        DrillBitKind.Auger => (1.3f, 0.25f, 0.5f, 1.1f),
        DrillBitKind.Core => (0.6f, 0.6f, 0.6f, 0.25f),
        _ => (0, 0, 0, 0),
    };

    public static string BitWord(DrillBitKind k) => k switch
    {
        DrillBitKind.Tricone => "tricone bit",
        DrillBitKind.Drag => "drag bit",
        DrillBitKind.Auger => "auger head",
        DrillBitKind.Core => "core crown",
        _ => "bit",
    };

    /// <summary>A piece's width across its axis (the part's y) and its length along it, from its solid bounds (a pressed piece's are its blank's).</summary>
    public static float Across(ConstructPartDef d) => MathF.Min(d.BoundsMax.X - d.BoundsMin.X, d.BoundsMax.Z - d.BoundsMin.Z);

    public static float Along(ConstructPartDef d) => d.BoundsMax.Y - d.BoundsMin.Y;

    /// <summary>The rig's rate in ore a second for a bit worked at <paramref name="bit"/> m by head <paramref name="head"/> (the head's own rate is quoted at its rated bit).</summary>
    public static float Rate(ConstructPartDef head, float bit) => head.GatherRate * MathF.Pow(bit / MathF.Max(RatedBit(head), 0.01f), 2);

    /// <summary>The widest bit a head turns: half its own width.</summary>
    public static float RatedBit(ConstructPartDef head) => Across(head) * HeadBitShare;

    /// <summary>The power a rate takes (W): 0.9 kW x (rate / 10)^0.9.</summary>
    public static float PowerFor(float rate) => 900f * MathF.Pow(MathF.Max(rate, 0) / RefRate, 0.9f);

    /// <summary>What a rig is made of, found from its head: the bit (lowest), the rods, the hopper, and the size it works the bit at.</summary>
    public struct Rig
    {
        public int Bit, Hopper, Rods;
        public float BitAcross, Worked, Reach, RodLength, ThinRod;
        public byte Limit; // 0: the bit's own size; 1: the head's; 2: a rod's
    }

    /// <summary>A head's own pieces on its body (the drill pieces and Piece Racks nearer it than any other Rotary Head), made again when the body is rebuilt.</summary>
    public sealed class Pieces
    {
        public int Stamp = -1, Count, PartCount = -1;
        public int[] Parts = [];
    }

    /// <summary>
    /// The pieces that are this head's: on a body with several rigs (an extraction post's), each drill piece and Piece Rack goes with the
    /// Rotary Head nearest it. Kept per head (<see cref="ConstructWorld.DrillPieces"/>) until the body's next rebuild, so a step scans only them.
    /// </summary>
    private static Pieces PiecesOf(ConstructWorld world, Construct c, int head)
    {
        var key = KeyOf(c, head);
        if (!world.DrillPieces.TryGetValue(key, out var own))
            world.DrillPieces[key] = own = new Pieces();
        if (own.Stamp == c.RebuildStamp && own.PartCount == c.PartCount)
            return own;
        own.Stamp = c.RebuildStamp;
        own.PartCount = c.PartCount; // (with the stamp: a reused body id whose new rig has its head at the same index and stamp)
        own.Count = 0;
        var heads = 0;
        for (var i = 0; i < c.PartCount; i++)
            if (c.Parts[i].D.GatherRotary)
                heads++;
        var at = c.Parts[head].Pos;
        for (var i = 0; i < c.PartCount; i++)
        {
            var d = c.Parts[i].D;
            if (d.Drill is DrillPiece.None or DrillPiece.Head && !d.IsPieceRack)
                continue;
            var mine = Vector3.DistanceSquared(c.Parts[i].Pos, at);
            var nearest = true;
            if (heads > 1)
                for (var h = 0; h < c.PartCount && nearest; h++)
                    if (h != head && c.Parts[h].D.GatherRotary && Vector3.DistanceSquared(c.Parts[i].Pos, c.Parts[h].Pos) < mine)
                        nearest = false;
            if (!nearest)
                continue;
            if (own.Count == own.Parts.Length)
                Array.Resize(ref own.Parts, Math.Max(8, own.Count * 2));
            own.Parts[own.Count++] = i;
        }
        return own;
    }

    /// <summary>The Rotary Head nearest part <paramref name="i"/> (the one <see cref="PiecesOf"/> gives it to), or -1: what a drawn piece moves with.</summary>
    public static int HeadNearest(Construct c, int i)
    {
        var (best, head) = (float.MaxValue, -1);
        var at = c.Parts[i].Pos;
        for (var h = 0; h < c.PartCount; h++)
            if (c.Parts[h].D.GatherRotary && Vector3.DistanceSquared(at, c.Parts[h].Pos) is var d2 && d2 < best)
                (best, head) = (d2, h);
        return head;
    }

    public static bool Find(ConstructWorld world, Construct c, int head, out Rig r)
    {
        r = new Rig { Bit = -1, Hopper = -1, ThinRod = float.MaxValue };
        var low = float.MaxValue;
        c.WorldFrame(c.Parts[head].Seg, out var q, out var t);
        var down = Vector3.Transform(Rot24.Apply(c.Parts[head].Rot, -Vector3.UnitY), q);
        var own = PiecesOf(world, c, head);
        for (var n = 0; n < own.Count; n++)
        {
            var i = own.Parts[n];
            if (i >= c.PartCount)
                continue;
            ref var p = ref c.Parts[i];
            if (p.Broken)
                continue;
            var d = p.D;
            switch (d.Drill)
            {
                case DrillPiece.Bit:
                {
                    var at = Vector3.Dot(p.Pos, down); // (the lowest along the head's down: the string's foot)
                    if (r.Bit < 0 || -at < low)
                        (r.Bit, low) = (i, -at);
                    break;
                }
                case DrillPiece.Rod:
                    r.Rods++;
                    r.Reach += Along(d);
                    r.ThinRod = MathF.Min(r.ThinRod, Across(d));
                    break;
                case DrillPiece.Hopper when r.Hopper < 0:
                    r.Hopper = i;
                    break;
                case DrillPiece.None when d.IsPieceRack && world.StoreOf(c, i) is { KindDef: { } kinds, KindCount: { } counts } st:
                    for (var k = 0; k < st.KindN; k++) // (spare rods in a Piece Rack on the rig: the string's reach, as welded ones)
                        if (ConstructParts.Get(kinds[k]) is { Drill: DrillPiece.Rod } rd)
                        {
                            r.Rods += counts[k];
                            r.Reach += Along(rd) * counts[k];
                            r.ThinRod = MathF.Min(r.ThinRod, Across(rd));
                        }
                    break;
            }
        }
        if (r.Bit < 0)
            return false;
        r.BitAcross = Across(c.Parts[r.Bit].D);
        r.RodLength = r.Rods > 0 ? r.Reach / r.Rods : 0;
        r.Worked = r.BitAcross;
        var rated = RatedBit(c.Parts[head].D);
        if (rated < r.Worked)
            (r.Worked, r.Limit) = (rated, 1);
        if (r.Rods > 0 && r.ThinRod * RodBitTimes < r.Worked)
            (r.Worked, r.Limit) = (r.ThinRod * RodBitTimes, 2);
        return true;
    }

    /// <summary>A bore under way (server only: rebuilt from the head's store after a load).</summary>
    public sealed class Bore
    {
        public Vector3 Collar, Down;
        public int Deposit = -1;
        public byte Material;
        public float Grade, Radius, Reach, Carry; // (Carry: the bore's depth past the store's whole millimetres)
        public uint[] Keys = [];
        public Vector3[] Spots = [];
        public int[] Caps = [];
        public int Count, Known;
        public bool Dug;
        public float BarrenAt = -1; // (a core hole bored to this reach with no ore down it)
        public float DugTo; // a shaft's (a bit worked at DiggingTable.ShaftMinBit or more): how deep its bore ops reach (m)
        public byte[] SpoilMaterial = new byte[4]; // ...and the spoil of its last op still to go into the Collar Hopper, by material
        public float[] Spoil = new float[4];
        public int SpoilCount;
    }

    private static long KeyOf(Construct c, int part) => (long)c.Id << 32 | (uint)part;

    /// <summary>The bit's foot and the way down at it (the planetoid's centre, or -y), and where its foot meets the ground as built.</summary>
    private static void Foot(ResourceField field, Construct c, int bit, out Vector3 foot, out Vector3 down, out Vector3 axis, out float ground)
    {
        ref var p = ref c.Parts[bit];
        var d = p.D;
        c.WorldFrame(p.Seg, out var q, out var t);
        var mid = (d.BoundsMin + d.BoundsMax) * 0.5f;
        foot = t + Vector3.Transform(p.Pos + Rot24.Apply(p.Rot, new Vector3(mid.X, d.BoundsMin.Y, mid.Z)), q);
        axis = Vector3.Transform(Rot24.Apply(p.Rot, -Vector3.UnitY), q);
        if (field.Planet is { } pl)
        {
            var rel = foot - pl.Center;
            var len = rel.Length();
            down = len > 1e-3f ? -rel / len : -Vector3.UnitY;
            var dir = -down;
            ground = (float)(pl.Radius + pl.HeightAt(dir.X, dir.Y, dir.Z)) - len; // (how far under the ground as built; negative: above it)
            return;
        }
        down = -Vector3.UnitY;
        ground = (field.Terrain is { } tr ? DrillShaft.Surface(tr, foot.X, foot.Z) : field.Ground(foot.X, foot.Z)) - foot.Y;
    }

    /// <summary>One step of a Rotary Head (ConstructGatherer.Step): true while it bores or draws; else its store says why not.</summary>
    public static bool Work(ConstructWorld world, ResourceField field, Construct c, int head, CStore st, float share)
    {
        var hd = c.Parts[head].D;
        var key = KeyOf(c, head);
        if (!Find(world, c, head, out var rig))
            return Forget(world, key, st, GatherStall.NoBit);
        if (rig.Rods == 0)
            return Forget(world, key, st, GatherStall.NoRods);
        if (rig.Hopper < 0)
            return Stall(world, st, GatherStall.NoHopper);
        Foot(field, c, rig.Bit, out var foot, out var down, out var axis, out var under);
        if (Vector3.Dot(axis, down) < 0.9f)
            return Forget(world, key, st, GatherStall.BitUp);
        world.DrillBores.TryGetValue(key, out var bore);
        if (bore != null && (Vector3.DistanceSquared(bore.Collar, foot) > Moved * Moved || MathF.Abs(bore.Radius - rig.Worked * ConeRadius) > 0.01f))
        {
            world.DrillBores.Remove(key); // (moved off its collar, or a new bit: a new bore)
            bore = null;
            st.JobAmount = st.JobTicks = 0; // (JobTicks: a rod change while boring, the draw's thousandths after: neither carries to a new bore)
        }
        if (bore == null)
        {
            if (under < -StartAbove || under > StartBelow)
                return Stall(world, st, GatherStall.NoDeposit); // (its foot isn't at the ground)
            if (c.Vel.LengthSquared() > DrillShaft.StillSpeed * DrillShaft.StillSpeed)
                return Stall(world, st, GatherStall.Moving);
            bore = new Bore { Collar = foot, Down = down, Radius = rig.Worked * ConeRadius };
            world.DrillBores[key] = bore;
        }
        bore.Reach = rig.Reach;
        var hopper = world.StoreOf(c, rig.Hopper);
        if (hopper == null)
            return Stall(world, st, GatherStall.NoHopper);
        if (hopper.Amount >= ConstructStorage.Capacity(c, rig.Hopper, hopper))
            return Stall(world, st, GatherStall.BinFull);
        var kind = c.Parts[rig.Bit].D.DrillBit;
        var f = Factors(kind);
        var depth = st.JobAmount / 1000f;
        var dt = ConstructGatherer.Every / (float)World.TickRate;
        var shaft = rig.Worked >= DiggingTable.Current.ShaftMinBit - 1e-3f && world.DrillDig != null && Game.DigGround != null; // (a big bit digs a real shaft: ShaftDig)
        if (!bore.Dug)
        {
            if (shaft)
                bore.Dug = true; // (its first bore op is its collar)
            else
                Collar(world, field, c, bore);
        }
        if (bore.Deposit < 0)
        {
            // Boring: on down through the cover until the tip finds ore or the rods run out. A core crown logs what it passes and bores on
            // through the ore to its rods' reach (a core hole: CoreLogs.cs); there it draws from the first body it met.
            var tip = bore.Collar + bore.Down * depth;
            var core = kind == DrillBitKind.Core;
            if (core)
                world.CoreLogs.Note(field, bore.Collar, bore.Down, depth);
            if (core && depth >= rig.Reach - 1e-3f && bore.BarrenAt != rig.Reach && FirstOre(field, bore, rig.Reach, out var firstGrade, out var firstDep) is { } first)
            {
                bore.Deposit = firstDep;
                bore.Grade = firstGrade;
                bore.Material = RecyclingTable.Current.IdOf(first.Material);
                Columns(bore, field, rig.Reach);
                st.JobTicks = 0;
                SetProgress(world, st, 100);
                return true;
            }
            if (!core && !shaft && field.OreAt(tip, out var grade, out var dep) is { } ore && grade > 0) // (a shaft goes on down through ore: its ore comes up with its spoil)
            {
                bore.Deposit = dep;
                bore.Grade = grade;
                bore.Material = RecyclingTable.Current.IdOf(ore.Material);
                Columns(bore, field, rig.Reach); // (the cone's spots: their columns read over the next steps)
                st.JobTicks = 0; // (no rod change left: from here JobTicks is the draw's thousandths, ConstructGatherer.Accrue)
                SetProgress(world, st, 100);
                return true;
            }
            if (depth >= rig.Reach - 1e-3f)
            {
                bore.BarrenAt = core ? rig.Reach : -1; // (a core hole with no ore down it: FirstOre isn't read again each step, until more rods reach further)
                SetProgress(world, st, 100);
                return Stall(world, st, shaft ? GatherStall.WorkedOut : GatherStall.NoDeposit); // (no ore within its rods' reach; a shaft: sunk as deep as its rods go)
            }
            if (st.JobTicks > 0)
            {
                st.JobTicks = Math.Max(0, st.JobTicks - ConstructGatherer.Every); // (a rod change)
                return true;
            }
            var stone = depth > DiggingTable.Current.StoneDepth;
            var hard = stone ? DiggingTable.Current.Hardness[(int)GroundKind.Stone] * GroundHardness.Layer(bore.Collar + bore.Down * depth, DiggingTable.Current) : 1f; // (by the rock layer at the bit: hard rock)
            var speed = BoreMetresPerSecond / hard * (stone ? f.Stone : f.Dirt) * share;
            var next = MathF.Min(depth + bore.Carry + speed * dt, rig.Reach);
            if (shaft)
            {
                if (bore.SpoilCount > 0 && !Unload(world, c, rig.Hopper, hopper, bore, out var why))
                    return Stall(world, st, why); // (the last op's spoil waits for room in the Collar Hopper)
                var step = DiggingTable.Current.ShaftStep;
                if (next > bore.DugTo + 1e-3f && !ShaftDig(world, field, c, bore, rig, MathF.Min(rig.Reach, bore.DugTo + step)))
                    next = MathF.Min(next, bore.DugTo); // (the world's dig this step is taken: it waits at the face)
            }
            if (rig.RodLength > 0 && MathF.Floor(next / rig.RodLength) > MathF.Floor(depth / rig.RodLength) && next < rig.Reach)
                st.JobTicks = (int)(RodChangeSeconds * World.TickRate); // (a joint: the head picks the next rod and screws it on)
            st.JobAmount = (int)(next * 1000);
            bore.Carry = next - st.JobAmount / 1000f; // (under a millimetre a step: a core crown in hard rock bores 0.5 mm a step, which the whole millimetres lost)
            world.NoteHole(bore.Collar, bore.Down, next); // (a hole a Blast Charge can go down once the rig moves on: ConstructBlastCharges.cs)
            SetProgress(world, st, (byte)Math.Clamp((int)(next / MathF.Max(rig.Reach, 0.01f) * 99), 0, 99));
            return true;
        }
        // Drawing: the cone's spots, read a few columns a step, each giving half its column's ore.
        for (var n = 0; n < ColumnsPerStep && bore.Known < bore.Count; n++)
            ReadColumn(bore, field, bore.Known++);
        if (st.Amount > 0 && st.Material != bore.Material)
            st.Amount = 0; // (the head's swivel holds nothing between bores)
        if (hopper.Amount > 0 && hopper.Material != bore.Material)
            return Stall(world, st, GatherStall.OtherMaterial);
        if (field.LeftOf(bore.Deposit) <= 0)
            return Advance(world, c, head, st, rig, key);
        var rate = Rate(hd, rig.Worked) * f.Draw * share; // (the bit's draw share)
        var units = Math.Min(ConstructGatherer.Accrue(st, rate), ConstructStorage.Capacity(c, rig.Hopper, hopper) - hopper.Amount); // (ore by volume: Recycling.json looseUnitsPerM3)
        if (units == 0)
            return true;
        var took = Take(bore, field, units);
        if (took == 0)
            return bore.Known < bore.Count || Advance(world, c, head, st, rig, key);
        field.TakeOre(bore.Deposit, took);
        world.Yield(CYieldKind.Gathered, c, bore.Material, world.Deposit(c, rig.Hopper, took, bore.Material));
        return true;
    }

    /// <summary>A core hole at its reach: the first ore body down it (read once, as the bore turns to drawing), or null.</summary>
    private static ResourceKind? FirstOre(ResourceField field, Bore bore, float reach, out float grade, out int deposit)
    {
        for (var y = CoreLogSet.Step * 0.5f; y < reach; y += CoreLogSet.Step)
            if (field.OreAt(bore.Collar + bore.Down * y, out grade, out deposit) is { } ore && grade > 0)
                return ore;
        (grade, deposit) = (0, -1);
        return null;
    }

    /// <summary>Every spot is worked out: step a drill-follow rail on 2 x 6 d, and forget the bore (the moved bit starts a new one).</summary>
    private static bool Advance(ConstructWorld world, Construct c, int head, CStore st, in Rig rig, long key)
    {
        var why = ConstructDrillFollow.Advance(world, c, head, 2 * ConeRadius * rig.Worked);
        return Stall(world, st, why);
    }

    /// <summary>
    /// A shaft's next bore op (terrain brief K5): from where its ops reach down its string to <paramref name="to"/>, as round as the bit it
    /// works, flat at its foot, held (lined) through the top <see cref="DiggingTable.ShaftHeldDepth"/> m. What it cuts is measured first
    /// (ground by kind, an ore body's share) and waits on the bore as spoil for the Collar Hopper. False: the world's dig is taken this step.
    /// </summary>
    private static bool ShaftDig(ConstructWorld world, ResourceField field, Construct c, Bore bore, in Rig rig, float to)
    {
        if (world.DrillDig is not { } dig || Game.DigGround is not { } g || world.ScoopsThisStep >= DrillShaft.MaxScoopsPerStep)
            return false;
        if (c.Vel.LengthSquared() > DrillShaft.StillSpeed * DrillShaft.StillSpeed)
            return false;
        var table = DiggingTable.Current;
        var radius = Math.Clamp(rig.Worked * 0.5f, GroundBore.MinRadius, GroundBore.MaxRadius);
        var held = bore.DugTo < table.ShaftHeldDepth;
        var op = new DigOp(GroundBore.Kind(true, held), bore.Collar + bore.Down * bore.DugTo, radius, To: bore.Collar + bore.Down * to).Quantised;
        world.ScoopsThisStep++;
        Span<float> volume = stackalloc float[(int)GroundKind.COUNT];
        var total = GroundHardness.Measure(g, in op, table, volume, 0, out _);
        var hasOre = field.OreCutBore(op.At, op.To, op.Radius, out var ore);
        dig(op);
        bore.DugTo = to;
        if (total <= 0)
            return true;
        var share = hasOre ? ore.Share : 0f;
        bore.SpoilCount = 0;
        for (var k = 0; k < volume.Length; k++)
            AddSpoil(bore, Game.MaterialOf((GroundKind)k), volume[k] * (1 - share) * table.Units[k]);
        if (hasOre)
        {
            var units = ore.UnitsIn(total);
            AddSpoil(bore, ore.Material, units);
            field.TakeOre(ore.Deposit, (int)units);
        }
        return true;
    }

    private static void AddSpoil(Bore bore, byte material, float units)
    {
        if (units < 1)
            return;
        for (var i = 0; i < bore.SpoilCount; i++)
            if (bore.SpoilMaterial[i] == material)
            {
                bore.Spoil[i] += units;
                return;
            }
        if (bore.SpoilCount == bore.Spoil.Length)
            return; // (four kinds at most: dirt, stone, sand and one ore)
        bore.SpoilMaterial[bore.SpoilCount] = material;
        bore.Spoil[bore.SpoilCount++] = units;
    }

    /// <summary>The waiting spoil into the Collar Hopper, a material at a time as its room and what it holds allow. True: all of it went.</summary>
    private static bool Unload(ConstructWorld world, Construct c, int hopperPart, CStore hopper, Bore bore, out GatherStall why)
    {
        why = GatherStall.BinFull;
        for (var i = 0; i < bore.SpoilCount; i++)
        {
            var whole = (int)bore.Spoil[i];
            if (whole <= 0)
                continue;
            if (hopper.Amount > 0 && hopper.Material != bore.SpoilMaterial[i])
            {
                why = GatherStall.OtherMaterial;
                continue;
            }
            var room = ConstructStorage.Capacity(c, hopperPart, hopper) - hopper.Amount;
            if (room <= 0)
                continue;
            var put = world.Deposit(c, hopperPart, Math.Min(room, whole), bore.SpoilMaterial[i]);
            if (put > 0)
                world.Yield(CYieldKind.Gathered, c, bore.SpoilMaterial[i], put);
            bore.Spoil[i] -= put;
        }
        var left = 0;
        for (var i = 0; i < bore.SpoilCount; i++)
            if (bore.Spoil[i] >= 1)
            {
                bore.Spoil[left] = bore.Spoil[i];
                bore.SpoilMaterial[left++] = bore.SpoilMaterial[i];
            }
        bore.SpoilCount = left;
        return left == 0;
    }

    /// <summary>The 1 m collar a bore starts with: one ball op at its mouth (as the old hole's scoops, through the world's dig).</summary>
    private static void Collar(ConstructWorld world, ResourceField field, Construct c, Bore bore)
    {
        bore.Dug = true;
        if (world.DrillDig is not { } dig || world.ScoopsThisStep >= DrillShaft.MaxScoopsPerStep)
        {
            bore.Dug = world.DrillDig == null;
            return;
        }
        if (c.Vel.LengthSquared() > DrillShaft.StillSpeed * DrillShaft.StillSpeed)
            return;
        world.ScoopsThisStep++;
        dig(new DigOp(DigKind.Scoop, bore.Collar - bore.Down * (CollarRadius * 0.4f), CollarRadius).Quantised);
    }

    /// <summary>The cone's spots: 3 m cells whose middles lie within its radius of the collar, across the way down (made once a bore).</summary>
    private static void Columns(Bore bore, ResourceField field, float reach)
    {
        var r = MathF.Max(bore.Radius, ResourceField.SpotSize * 0.5f);
        var side = Vector3.Normalize(MathF.Abs(bore.Down.Y) > 0.9f ? Vector3.Cross(bore.Down, Vector3.UnitX) : Vector3.Cross(bore.Down, Vector3.UnitY));
        var fwd = Vector3.Cross(bore.Down, side);
        var n = (int)MathF.Ceiling(r / ResourceField.SpotSize);
        var keys = new List<uint>(Math.Min(MaxSpots, (2 * n + 1) * (2 * n + 1)));
        var spots = new List<Vector3>(keys.Capacity);
        var flat = field.Planet == null;
        // (on a flat map the grid is the spots' own, so each cell is met once at its middle; on a planetoid steps across the tangent plane)
        var o = flat ? new Vector3(MathF.Floor(bore.Collar.X / ResourceField.SpotSize) + 0.5f, 0, MathF.Floor(bore.Collar.Z / ResourceField.SpotSize) + 0.5f) * ResourceField.SpotSize : bore.Collar;
        for (var i = -n; i <= n && keys.Count < MaxSpots; i++)
            for (var j = -n; j <= n && keys.Count < MaxSpots; j++)
            {
                var p = flat ? o + new Vector3(i, 0, j) * ResourceField.SpotSize : o + (side * i + fwd * j) * ResourceField.SpotSize;
                var off = flat ? new Vector2(p.X - bore.Collar.X, p.Z - bore.Collar.Z).Length() : (p - bore.Collar).Length();
                if (off > r && !(i == 0 && j == 0))
                    continue;
                var k = ResourceField.SpotKey(flat ? p with { Y = 0 } : p);
                if (keys.Contains(k))
                    continue;
                keys.Add(k);
                spots.Add(flat ? p with { Y = bore.Collar.Y } : p);
            }
        bore.Keys = [.. keys];
        bore.Spots = [.. spots];
        bore.Count = keys.Count;
        bore.Caps = new int[bore.Count];
        bore.Known = 0;
        bore.Reach = reach;
    }

    /// <summary>A spot's share: half the bore's body's ore in its column (3 x 3 m) down to the rig's reach.</summary>
    private static void ReadColumn(Bore bore, ResourceField field, int i)
    {
        var top = bore.Spots[i];
        var sum = 0f;
        for (var y = ColumnStep * 0.5f; y < bore.Reach; y += ColumnStep)
            if (field.OreAt(top + bore.Down * y, out var g, out var dep) != null && dep == bore.Deposit)
                sum += g;
        bore.Caps[i] = (int)(sum * ColumnStep * ResourceField.SpotSize * ResourceField.SpotSize * ResourceField.UnitsPerGrade * DrawShare);
    }

    /// <summary>Takes up to <paramref name="want"/> from the known spots, the nearest first (the field keeps what each has given).</summary>
    private static int Take(Bore bore, ResourceField field, int want)
    {
        var took = 0;
        for (var i = 0; i < bore.Known && took < want; i++)
        {
            var left = bore.Caps[i] - field.SpotTaken(bore.Keys[i]);
            if (left <= 0)
                continue;
            var n = Math.Min(left, want - took);
            field.SpotSpend(bore.Keys[i], n);
            took += n;
        }
        return took;
    }

    /// <summary>Drops the bores and piece lists of bodies that are gone or whose head is no longer at its place (a part removed before it): every 128th gather step.</summary>
    public static void Prune(ConstructWorld world)
    {
        foreach (var (key, _) in world.DrillBores)
        {
            var part = (int)(uint)key;
            if (world.Get((ushort)(key >> 32)) is not { } c || part >= c.PartCount || !c.Parts[part].D.GatherRotary)
                world.DrillBores.Remove(key); // (allowed while enumerating a Dictionary)
        }
        foreach (var (key, _) in world.DrillPieces)
        {
            var part = (int)(uint)key;
            if (world.Get((ushort)(key >> 32)) is not { } c || part >= c.PartCount || !c.Parts[part].D.GatherRotary)
                world.DrillPieces.Remove(key);
        }
    }

    private static bool Forget(ConstructWorld world, long key, CStore st, GatherStall why)
    {
        if (world.DrillBores.Remove(key))
            st.JobAmount = st.JobTicks = 0;
        return Stall(world, st, why);
    }

    private static bool Stall(ConstructWorld world, CStore st, GatherStall why)
    {
        ConstructGatherer.SetStall(world, st, why);
        return false;
    }

    private static void SetProgress(ConstructWorld world, CStore st, byte pct)
    {
        if (st.Progress == pct)
            return;
        st.Progress = pct;
        st.Version++;
        world.StoreDirty.Add(st.Handle);
    }

    /// <summary>A head's draw on the server (the look line on a host: the bore's ore and grade, for a core crown's reading), or null.</summary>
    public static Bore? BoreOf(ConstructWorld world, Construct c, int head) => world.DrillBores.GetValueOrDefault(KeyOf(c, head));

    /// <summary>The first Rotary Head on a construct, or -1 (the drawing: every drill piece shows its head's work).</summary>
    public static int HeadOf(Construct c)
    {
        if (!c.HasGatherer)
            return -1;
        for (var i = 0; i < c.PartCount; i++)
            if (c.Parts[i].D.GatherRotary)
                return i;
        return -1;
    }

    /// <summary>A Rotary Head's look line (after its name): what it bores, draws or waits for, from its store and the rig's pieces, the same on every peer.</summary>
    public static string Look(ConstructWorld world, Construct? c, int head, ConstructPartDef d, CStore st)
    {
        if (st.Held)
            return " - Stopped: its Run wire is off";
        var rig = default(Rig);
        var found = c != null && Find(world, c, head, out rig);
        var size = "";
        if (found)
        {
            var bit = BitWord(c!.Parts[rig.Bit].D.DrillBit);
            size = $"{rig.BitAcross:0.##} m {bit}, rods to {rig.Reach:0.#} m, {Rate(d, rig.Worked) * Factors(c.Parts[rig.Bit].D.DrillBit).Draw:0.#} ore/s";
            if (rig.Limit == 1)
                size += $" - the Rotary Head turns a {RatedBit(d):0.##} m bit at most: works it as that";
            else if (rig.Limit == 2)
                size += $" - its thinnest Drill Rod ({rig.ThinRod:0.##} m) turns a {rig.ThinRod * RodBitTimes:0.##} m bit at most: works it as that";
        }
        if (st.Busy)
        {
            var coring = found && c!.Parts[rig.Bit].D.DrillBit == DrillBitKind.Core;
            var what = st.Progress < 100 ? $", boring ({st.Progress}% of its reach){(coring ? ", logging its core: the Planner's Section view" : "")}" : ", drawing ore";
            if (c != null && BoreOf(world, c, head) is { Deposit: >= 0 } b && found && c.Parts[rig.Bit].D.DrillBit == DrillBitKind.Core)
                what += $", core reads {RecyclingTable.Current.NameOf(b.Material)} grade {b.Grade:0.00}";
            return $"{what}{(st.Drive == ShaftState.Turning ? $", {st.DriveRpm}/{d.GatherRpm:0} rpm" : "")} - {size}";
        }
        var why = (GatherStall)st.Blocked switch
        {
            GatherStall.NoBit => "no bit: weld a bit under its string",
            GatherStall.NoRods => "no Drill Rods: weld rods under its spindle, the bit at the foot",
            GatherStall.NoHopper => "no Collar Hopper on the rig: the cuttings need one",
            GatherStall.BitUp => "its bit doesn't point down",
            GatherStall.BinFull => "its Collar Hopper is full: chute it on",
            GatherStall.OtherMaterial => "its Collar Hopper holds another material: empty it",
            GatherStall.WorkedOut when found && rig.Worked >= DiggingTable.Current.ShaftMinBit - 1e-3f && st.Progress >= 100 => "its shaft is sunk as deep as its rods reach: more rods to go on",
            GatherStall.WorkedOut => $"the cone is worked out: move the rig on {(found ? 2 * ConeRadius * rig.Worked : 3):0.#} m",
            GatherStall.Moving => "moving on to fresh ground",
            GatherStall.RailJammed => "its rail is jammed short of fresh ground",
            GatherStall.RailPower => "its rail has no power to carry it on",
            GatherStall.NoDeposit when st.Progress >= 100 => "no ore within its rods' reach: more rods, or move it",
            _ => "set its bit's foot on the ground",
        };
        var stop = ConstructDrillDrive.StopLook(c, head, d, st);
        return $" - {(stop.Length > 0 ? stop[3..] : why)}{(size.Length > 0 ? $" ({size})" : "")}";
    }
}
