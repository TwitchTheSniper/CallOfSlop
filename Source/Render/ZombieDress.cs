using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// A zombie type's dress (<see cref="ZombieTypeDef.Dress"/>; the Tangle's biome types, docs/sandbox/WILDS.md "Biome types"):
/// a few boxes over the body in its upper-body, head or forearm frame (the same frames <see cref="BodyModel.ZombieParts"/>
/// and <see cref="ZombieAnim.Draw(Renderer, in ZombiePose, Vector3, Vector3, Vector3, bool, bool, bool, byte)"/> use). Drawn only
/// up close (the body's detail level), and on a dead body's ragdoll (the upper-frame pieces). No piece shares a face plane
/// with a body box (.claude/rules/z-fighting.md): each sits 5 mm or more off the faces it touches. The body's faces in the
/// upper frame: shirt x +-0.31, y 0.21-0.61, z +-0.18 (front is -z); belly y -0.02-0.22, z -0.14-0.16; cranium x +-0.175,
/// y 0.75-0.99, z -0.215-0.135; a forearm x and z +-0.06, y +-0.21 about its middle.
/// </summary>
public static class ZombieDressLook
{
    private enum On : byte { Upper, Head, ArmR, ArmL }

    private readonly record struct Piece(Vector3 Size, Vector3 Center, On Frame, Vector3 Color);

    private static readonly Vector3 Moss = new(0.25f, 0.38f, 0.16f), MossDark = new(0.18f, 0.29f, 0.12f);
    private static readonly Vector3 Bark = new(0.3f, 0.22f, 0.15f), BarkDark = new(0.22f, 0.16f, 0.11f);
    private static readonly Vector3 Reed = new(0.52f, 0.5f, 0.3f), Weed = new(0.22f, 0.3f, 0.16f);
    private static readonly Vector3 Cap = new(0.86f, 0.52f, 0.68f), CapPale = new(0.92f, 0.78f, 0.82f), Stem = new(0.82f, 0.8f, 0.7f);
    private static readonly Vector3 Vine = new(0.4f, 0.46f, 0.15f), Leaf = new(0.26f, 0.48f, 0.18f);

    /// <summary>The bark plates' colour: a bark-dressed type's armour (helmet and chest plate) is bark, not steel.</summary>
    public static readonly Vector3 BarkPlate = new(0.33f, 0.25f, 0.17f);

    private static readonly Piece[][] Pieces =
    [
        [], // None
        [ // Moss: a cap on the crown, pads on the shoulders, a patch down the back, a beard hanging off the jaw
            new(new(0.3f, 0.04f, 0.3f), new(0, 1.005f, -0.04f), On.Head, Moss),
            new(new(0.2f, 0.05f, 0.3f), new(0.17f, 0.625f, 0.005f), On.Upper, Moss),
            new(new(0.18f, 0.045f, 0.26f), new(-0.17f, 0.62f, 0.01f), On.Upper, MossDark),
            new(new(0.4f, 0.25f, 0.03f), new(0, 0.42f, 0.19f), On.Upper, MossDark),
            new(new(0.16f, 0.12f, 0.03f), new(0.02f, 0.66f, -0.235f), On.Upper, Moss),
        ],
        [ // Bark: a slab down the back, a ridge over the crown and a broken branch off the shoulder (the chest is its plate)
            new(new(0.56f, 0.36f, 0.06f), new(-0.01f, 0.425f, 0.195f), On.Upper, Bark),
            new(new(0.3f, 0.2f, 0.05f), new(0.08f, 0.15f, 0.18f), On.Upper, BarkDark),
            new(new(0.12f, 0.08f, 0.36f), new(0.03f, 1.02f, -0.04f), On.Head, BarkDark),
            new(new(0.07f, 0.3f, 0.07f), new(0.22f, 0.74f, 0.06f), On.Upper, Bark),
            new(new(0.045f, 0.16f, 0.045f), new(-0.2f, 0.705f, 0.1f), On.Upper, BarkDark),
        ],
        [ // Reeds: stems stuck up out of the back and weed hanging over the belly
            new(new(0.025f, 0.5f, 0.025f), new(0.12f, 0.7f, 0.16f), On.Upper, Reed),
            new(new(0.025f, 0.62f, 0.025f), new(0.02f, 0.76f, 0.15f), On.Upper, Reed),
            new(new(0.022f, 0.42f, 0.022f), new(-0.1f, 0.66f, 0.155f), On.Upper, Reed * 0.85f),
            new(new(0.3f, 0.12f, 0.02f), new(0.05f, 0.12f, -0.165f), On.Upper, Weed),
            new(new(0.12f, 0.2f, 0.02f), new(-0.2f, 0.33f, -0.195f), On.Upper, Weed),
            new(new(0.025f, 0.35f, 0.025f), new(0.24f, 0.78f, 0), On.Upper, Reed),
            new(new(0.022f, 0.28f, 0.022f), new(0.2f, 0.745f, -0.05f), On.Upper, Reed * 0.9f),
        ],
        [ // Fungus: pink caps on stems at the shoulders and the crown, a bracket on the back
            new(new(0.05f, 0.06f, 0.05f), new(0.2f, 0.62f, 0.02f), On.Upper, Stem),
            new(new(0.16f, 0.05f, 0.16f), new(0.2f, 0.66f, 0.02f), On.Upper, Cap),
            new(new(0.11f, 0.04f, 0.11f), new(-0.22f, 0.635f, -0.04f), On.Upper, CapPale),
            new(new(0.04f, 0.04f, 0.04f), new(-0.08f, 1f, 0), On.Head, Stem),
            new(new(0.14f, 0.045f, 0.14f), new(-0.08f, 1.03f, 0), On.Head, Cap),
            new(new(0.18f, 0.12f, 0.05f), new(0.08f, 0.35f, 0.2f), On.Upper, Cap * 0.9f),
        ],
        [ // Vines: two bands round the chest, leaves, a trailer off the back and a wrap on each forearm
            new(new(0.64f, 0.035f, 0.38f), new(0, 0.33f, 0), On.Upper, Vine),
            new(new(0.635f, 0.03f, 0.375f), new(0, 0.52f, 0), On.Upper, Vine),
            new(new(0.1f, 0.08f, 0.02f), new(0.18f, 0.45f, -0.205f), On.Upper, Leaf),
            new(new(0.08f, 0.07f, 0.02f), new(-0.15f, 0.27f, 0.205f), On.Upper, Leaf),
            new(new(0.03f, 0.3f, 0.03f), new(0.15f, 0.7f, 0.16f), On.Upper, Vine),
            new(new(0.08f, 0.06f, 0.02f), new(0.06f, 0.95f, -0.23f), On.Head, Leaf),
            new(new(0.135f, 0.035f, 0.135f), new(0, -0.05f, 0), On.ArmR, Vine),
            new(new(0.135f, 0.035f, 0.135f), new(0, 0.08f, 0), On.ArmL, Vine),
        ],
    ];

    private static readonly Matrix4x4[][] Local = Pieces.Select(d => d.Select(q => Matrix4x4.CreateScale(q.Size) * Matrix4x4.CreateTranslation(q.Center)).ToArray()).ToArray();

    /// <summary>
    /// Draws <paramref name="dress"/> on a posed body (after <see cref="ZombieAnim.Scale"/> and <see cref="ZombieAnim.Stand"/>,
    /// so it follows the type's size and the planet's curve). A lost arm (<paramref name="limbs"/> bits 0 and 1) takes its
    /// wrap with it. Returns the boxes drawn.
    /// </summary>
    public static int Draw(Renderer g, in ZombiePose p, ZombieDress dress, byte limbs)
    {
        var i = (int)dress;
        if (i <= 0 || i >= Pieces.Length)
            return 0;
        var set = Pieces[i];
        var local = Local[i];
        var n = 0;
        for (var k = 0; k < set.Length; k++)
        {
            switch (set[k].Frame)
            {
                case On.Upper: g.Draw(local[k] * p.Upper, set[k].Color); break;
                case On.Head: g.Draw(local[k] * p.Head, set[k].Color); break;
                case On.ArmR when (limbs & 1) == 0: g.Draw(local[k] * p.ArmLoR, set[k].Color); break;
                case On.ArmL when (limbs & 2) == 0: g.Draw(local[k] * p.ArmLoL, set[k].Color); break;
                default: continue;
            }
            n++;
        }
        return n;
    }

    /// <summary>How many pieces <paramref name="dress"/> has (see <see cref="UpperPiece"/>).</summary>
    public static int Count(ZombieDress dress) => (int)dress < Pieces.Length ? Pieces[(int)dress].Length : 0;

    /// <summary>
    /// Piece <paramref name="k"/> of <paramref name="dress"/> if it rides the upper body or the head (a ragdoll carries both on
    /// its torso frame; the forearm wraps are left off): its size, centre and colour. Allocation free.
    /// </summary>
    public static bool UpperPiece(ZombieDress dress, int k, out Vector3 size, out Vector3 center, out Vector3 color)
    {
        var q = Pieces[(int)dress][k];
        (size, center, color) = (q.Size, q.Center, q.Color);
        return q.Frame is On.Upper or On.Head;
    }
}
