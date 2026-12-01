namespace CallOfSlop.ShipDesigner;

/// <summary>
/// Mining pieces (ore extraction kit, brief B, Sean 2026-12-01: "the extraction parts ... used either as a loose part to build with or a
/// part in the ship or vehicle designers"): each bucket the Bucket die presses (Constructs/Pressing.json, die "bucket"), on a mounting pad on
/// the skin. The piece's size sets the bucket's edge width, <see cref="BaseWidth"/> m at size 1 (so 0.5 to 8 m over the size slider); the
/// bucket stands on its floor on the pad, its cutting edge towards the frame's +Z. The drawing here is a guide to its size only: in the game
/// the pad is the piece's element and the bucket is the pressed part itself, fitted on the pad as the body is built
/// (DesignParts.Buckets.cs), with the part's own looks, store and scoop.
/// Frame: X across, Y out of the skin, Z the way its edge cuts.
/// </summary>
public static class DesignMining
{
    private const string Armour = PieceKinds.Armour, Gun = PieceKinds.Gun, Black = PieceKinds.Black;
    private const string Bucket = "#b8862a", Wear = "#8a6420";

    public const string Group = "Mining";

    /// <summary>The bucket's edge width at size 1 (m).</summary>
    public const double BaseWidth = 2.0;

    /// <summary>The mounting pad's half size and thickness at size 1 (m): the bucket's floor stands on its top.</summary>
    public const double PadHalf = 0.45, PadTop = 0.08;

    /// <summary>A bucket piece: its kind's name, the Bucket die's pattern it is pressed as, its depth and height as shares of its width, teeth, and its description.</summary>
    public sealed record Spec(string Name, string Pattern, double Depth, double Height, bool Teeth, string Desc);

    public static readonly Spec[] Buckets =
    [
        new("Digging bucket", "digging", 0.9, 0.7, true, "A digging bucket on a pad: pushed edge first into the ground it digs and holds what it cuts. Its size is its edge width."),
        new("Grading bucket", "grading", 0.55, 0.45, false, "A wide, shallow grading bucket: smooths and skims the ground. Its size is its edge width."),
        new("Trenching bucket", "trenching", 1.1, 0.9, true, "A deep, narrow trenching bucket. Its size is its edge width."),
        new("Rock bucket", "rock", 0.9, 0.75, true, "A ribbed rock bucket with heavy teeth, for stony ground. Its size is its edge width."),
        new("Dragline bucket", "dragline", 1.1, 0.6, true, "A dragline bucket: an arch over its mouth, dragged in on its chains. Its size is its edge width."),
        new("Dipper", "dipper", 0.9, 1.05, true, "A shovel's dipper: a deep box with a door in its back that the Trip wire drops to pour. Its size is its edge width."),
        new("Clamshell half", "clamshell", 0.5, 0.55, false, "One jaw of a clamshell grab: two face to face, on a hinge, close on what they grab. Its size is its edge width."),
        new("Wheel bucket", "wheel", 0.75, 0.7, true, "A bucket wheel's bucket, for the rim of a wheel. Its size is its edge width."),
        new("Ladder bucket", "ladder", 0.65, 0.55, false, "A ladder dredge's bucket, for its chain. Its size is its edge width."),
    ];

    public static Spec? Of(string kind) => Array.Find(Buckets, b => b.Name == kind);

    public static bool Is(string kind) => Of(kind) is not null;

    public static readonly PieceKind[] Kinds = [.. Buckets.Select(b => new PieceKind(b.Name, Group, "skin", null, "", b.Desc, m => Draw(m, b)))];

    public static (double Hx, double Hz, bool Round)? Footprint(string name) => Is(name) ? (PadHalf, PadHalf, false) : null;

    /// <summary>
    /// The pad, then the bucket as door leaf 0 (DesignParts.Pieces leaves a piece's leaves out of its element, so in the game only the pad is
    /// the piece and the pressed bucket stands on it). The bucket: its floor from the back to the edge, its back, its two sides, a lip bar and teeth.
    /// </summary>
    private static void Draw(DesignMesh m, Spec b)
    {
        m.Box(-PadHalf, 0, -PadHalf, PadHalf, PadTop, PadHalf, Armour);
        m.Box(-PadHalf + 0.06, PadTop, -PadHalf + 0.06, PadHalf - 0.06, PadTop + 0.03, PadHalf - 0.06, Gun); // (its bolt plate, 6 cm in from the pad's edge)
        m.Leaf(0, () =>
        {
            double hw = BaseWidth * 0.5, d = BaseWidth * b.Depth, h = BaseWidth * b.Height, t = Math.Max(0.04, BaseWidth * 0.03);
            double y0 = PadTop + 0.035, z0 = -d * 0.5, z1 = d * 0.5;
            m.Box(-hw, y0, z0, hw, y0 + t, z1, Bucket); // floor
            m.Box(-hw + t, y0 + t + 0.004, z0, hw - t, y0 + h, z0 + t, Bucket); // back
            m.Box(-hw, y0 + t + 0.004, z0, -hw + t, y0 + h, z1 - d * 0.3, Bucket); // sides, cut back over the mouth
            m.Box(hw - t, y0 + t + 0.004, z0, hw, y0 + h, z1 - d * 0.3, Bucket);
            m.Box(-hw - 0.02, y0 - 0.01, z1, hw + 0.02, y0 + t * 1.6, z1 + t * 1.5, Wear); // lip
            if (b.Teeth)
            {
                var n = Math.Max(3, (int)Math.Round(BaseWidth / 0.35));
                for (var i = 0; i < n; i++)
                {
                    var x = -hw + (i + 0.5) * (2 * hw / n);
                    m.Box(x - 0.05, y0, z1 + t * 1.5, x + 0.05, y0 + t * 1.2, z1 + t * 1.5 + 0.18, Black);
                }
            }
            if (b.Pattern == "dragline")
                m.Box(-hw - 0.03, y0 + h, z1 - d * 0.35, hw + 0.03, y0 + h + 0.12, z1 - d * 0.3 + 0.01, Gun); // arch
            if (b.Pattern == "rock")
                for (var i = -1; i <= 1; i++)
                    m.Box(i * hw * 0.5 - 0.04, y0 - 0.02, z0 + 0.1, i * hw * 0.5 + 0.04, y0 + 0.005, z1 - 0.1, Wear); // wear ribs under its floor
        });
    }
}
