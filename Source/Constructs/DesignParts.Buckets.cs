using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Design parts, the mining pieces (ore extraction kit, brief B, Sean 2026-12-01: every extraction piece is a loose part and a piece in
/// the Ship Designer). A bucket piece (<see cref="DesignMining"/>) is a mounting pad, its element, and the bucket the Bucket die presses at
/// the piece's width (<see cref="BucketKey"/>), fitted on the pad as the body is built (<see cref="FitBuckets"/>): the pressed part
/// itself, with its looks, its store and its scoop, welded to the pad by its "under" socket, so it digs, holds, pours and is taken off as
/// a loose bucket is. Element making only works out the key (it can run off the game thread, where pressing a part would share the game
/// thread's static scratch); the part is pressed when it is fitted. Creative only, as a module socket's turret is: in Survival the pad
/// stays bare for a works or a hand to fit (logged).
/// </summary>
public static partial class DesignParts
{
    public sealed partial class Element
    {
        /// <summary>A mining pad's bucket (DesignParts.Buckets.cs): the pressed part's key, fitted on it once the body is built (""; none), and the bucket's turn. Its foot's middle is <see cref="StoreAt"/>.</summary>
        public string FitPart = "";
        public byte FitRot;
    }

    private const string BucketDie = "bucket";

    /// <summary>This file's kinds: each bucket piece.</summary>
    private static void RegisterBuckets(KindTable k)
    {
        foreach (var b in DesignMining.Buckets)
            k.Piece(b.Name, BucketPiece);
    }

    /// <summary>A bucket piece's element: its pad (its mesh, the leaves left out), and the bucket it takes, where its foot stands and how it turns.</summary>
    private static void BucketPiece(in PieceAt a)
    {
        if (DesignMining.Of(a.P.Kind) is not { } spec)
            return;
        var cm = (int)Math.Round(DesignMining.BaseWidth * a.S * 100 / Extrusion.StepCm) * Extrusion.StepCm;
        if (BucketKey(spec.Pattern, cm, out var why) is not { } key)
        {
            Console.WriteLine($"[design] the {a.P.Kind} {a.E.Id} takes no bucket: {why}");
            return;
        }
        var e = a.E;
        e.FitPart = key;
        e.FitRot = Facing(a.Z, a.Y); // (its edge cuts along the piece's +Z, its mouth open out of the skin)
        e.StoreAt = a.O + a.Y * (float)(DesignMining.PadTop * a.S);
    }

    /// <summary>
    /// The pressed key of a bucket <paramref name="cm"/> wide of a Bucket die pattern: the nearest knot's plate grown alike every way to that
    /// width (its thickness and length on the 5 cm lattice), as the die presses one. Null, with why not.
    /// </summary>
    public static string? BucketKey(string pattern, int cm, out string why)
    {
        why = "";
        if (PressTable.Current.Die(BucketDie) is not { } die || die.Pattern(pattern) is not { } p)
        {
            why = $"the Bucket die has no {pattern} pattern";
            return null;
        }
        var knots = p.Knots.Length > 0 ? p.Knots.Select(q => q.Blank).ToArray() : [p.Preset];
        var near = knots.MinBy(k => MathF.Abs(MathF.Log(cm / (float)Math.Max((int)k.W, 1))));
        var g = cm / (float)Math.Max((int)near.W, 1);
        static ushort Lattice(float v) => (ushort)Math.Max(Pressed.MinCm, (int)MathF.Round(v / Extrusion.StepCm) * Extrusion.StepCm);
        var blank = near with { W = (ushort)cm, H = Lattice(near.H * g), L = Lattice(near.L * g), Growing = false };
        if (Pressed.Refusal(die, p, blank) is { } no)
        {
            why = no;
            return null;
        }
        return Pressed.KeyOf(die, p, blank);
    }

    /// <summary>
    /// Server, once a design's body is built: each mining pad's bucket pressed and added on its pad, its foot's middle on the pad's top,
    /// welded by its "under" socket. Returns how many it fitted (the body wants a rebuild after any).
    /// </summary>
    private static int FitBuckets(ConstructWorld world, Construct c, Made made, int[] partOf)
    {
        var fitted = 0;
        for (var k = 0; k < made.Elements.Count; k++)
        {
            var e = made.Elements[k];
            if (e.FitPart.Length == 0 || float.IsNaN(e.StoreAt.X))
                continue;
            if (!world.Creative)
            {
                Console.WriteLine($"[design] \"{made.E.Name}\": the bucket on {e.Id} isn't fitted in Survival: its pad stays bare for a works to supply");
                continue;
            }
            if (ConstructParts.Find(e.FitPart) is not { } def)
            {
                Console.WriteLine($"[design] REFUSED the bucket on {e.Id} of \"{made.E.Name}\": {e.FitPart} doesn't press");
                continue;
            }
            var pad = partOf[k];
            ref var pp = ref c.Parts[pad];
            var foot = pp.Pos + Vector3.Transform(e.StoreAt, Rot24.Quat(pp.Rot)); // (the pad's top middle, in the body's frame)
            var rot = Rot24.Compose(pp.Rot, e.FitRot);
            var low = new Vector3((def.BoundsMin.X + def.BoundsMax.X) * 0.5f, def.BoundsMin.Y, (def.BoundsMin.Z + def.BoundsMax.Z) * 0.5f);
            var at = foot - Vector3.Transform(low, Rot24.Quat(rot));
            var i = world.AddPart(c, def, at, rot, pp.Seg);
            if (i < 0)
            {
                Console.WriteLine($"[design] REFUSED the bucket on {e.Id} of \"{made.E.Name}\": the world is full");
                return fitted;
            }
            var under = Array.FindIndex(def.Sockets, s => s.Name == "under");
            if (!world.AddLink(c, pad, 0, i, Math.Max(0, under)))
                Console.WriteLine($"[design] the bucket on {e.Id} of \"{made.E.Name}\" stands unwelded: too many welds");
            fitted++;
        }
        if (fitted > 0)
            Console.WriteLine($"[design] \"{made.E.Name}\": fitted {fitted} bucket(s) on their pads");
        return fitted;
    }
}
