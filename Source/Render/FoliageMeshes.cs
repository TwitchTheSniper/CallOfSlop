using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The low-poly plant meshes the foliage renderer instances, all generated in code into one shared vertex and
/// index buffer. Each <see cref="FoliageType"/> has two levels of detail: [type * 2] is the near mesh, [type * 2 + 1]
/// the cheaper far one. Small plants are modelled at scale 1 (an instance's Scale multiplies them); trees are
/// modelled 1 unit tall, so an instance's Scale is the tree's height in metres. Tree trunks are not part of these
/// meshes: they are solid boxes in the map and drawn with the rest of the boxes.
///
/// Vertex layout (9 floats): position (3), normal (3), sway weight (0 at the root, 1 at the tip; drives the wind),
/// shade (a baked darkening towards the root, a cheap stand-in for ambient occlusion) and tint (see <see cref="Tint"/>).
///
/// Tree crowns are faceted (Tangle redesign, 2026-12-01): low-poly leaf clusters with a flat normal per face, so each
/// face catches the sun on its own, instead of smooth balls; their clusters carry tints, so a crown is several shades
/// and a flowering crown blooms on some clusters among green ones.
/// </summary>
public static class FoliageMeshes
{
    public const int FloatsPerVertex = 9;
    public const int TypeCount = 40;

    /// <summary>
    /// A vertex's tint, read by the foliage shader (FoliageRenderer.Tinted): 0.5 leaves the plant's colour as it is;
    /// other values from 0 to 1 make a leaf cluster darker (0) or lighter and warmer (1); on a warm, flowering colour,
    /// clusters over <see cref="LeafTint"/> turn leaf green and the rest keep the blooms. Below 0 is wood (bark brown).
    /// </summary>
    public const float Tint = 0.5f, LeafTint = 0.55f, Wood = -1f;

    /// <summary>A range of the shared index buffer.</summary>
    public readonly record struct Range(int FirstIndex, int IndexCount);

    /// <summary>Every mesh's vertices (see the layout above).</summary>
    public static readonly float[] Vertices;

    /// <summary>Every mesh's triangles, indexing <see cref="Vertices"/> directly.</summary>
    public static readonly ushort[] Indices;

    /// <summary>[type * 2 + lod]: where each mesh is in <see cref="Indices"/>.</summary>
    public static readonly Range[] Meshes = new Range[TypeCount * 2];

    /// <summary>Per type: how far the mesh reaches sideways from its origin and how tall it is, at scale 1 (for culling bounds).</summary>
    public static readonly (float Radius, float Height)[] Extent = new (float, float)[TypeCount];

    public static Range Mesh(FoliageType t, int lod) => Meshes[(int)t * 2 + lod];

    public static int Triangles(FoliageType t, int lod) => Mesh(t, lod).IndexCount / 3;

    private static readonly List<float> V = new();
    private static readonly List<ushort> I = new();

    static FoliageMeshes()
    {
        for (var t = 0; t < TypeCount; t++)
        {
            for (var lod = 0; lod < 2; lod++)
            {
                var first = I.Count;
                var firstVertex = V.Count / FloatsPerVertex;
                Build((FoliageType)t, lod);
                Meshes[t * 2 + lod] = new Range(first, I.Count - first);
                for (var v = firstVertex; v < V.Count / FloatsPerVertex; v++)
                {
                    float x = V[v * FloatsPerVertex], y = V[v * FloatsPerVertex + 1], z = V[v * FloatsPerVertex + 2];
                    var (r, h) = Extent[t];
                    Extent[t] = (MathF.Max(r, MathF.Sqrt(x * x + z * z)), MathF.Max(h, y));
                }
            }
        }
        Vertices = V.ToArray();
        Indices = I.ToArray();
        V.Clear();
        I.Clear();
    }

    private static void Build(FoliageType t, int lod)
    {
        switch (t)
        {
            case FoliageType.Trunk:
                // A tapered bark column for a tree 1 unit tall, as wide as Foliage.TrunkBox at usual heights (far: fewer sides).
                Column(lod == 0 ? 8 : 4, 0.055f, 0.03f, 0.62f);
                break;

            case FoliageType.Stump:
                // What a saw leaves of that trunk, for a tree 1 unit tall: a low cut column with a flat top (far: fewer sides).
                Column(lod == 0 ? 8 : 4, 0.058f, 0.05f, 0.05f);
                Cap(lod == 0 ? 8 : 4, 0.05f, 0.05f);
                break;

            case FoliageType.Outcrop:
                // A rock 1 unit tall, sunk a little by its placing, with a smaller lump beside it (far: one coarse rock). No sway.
                FlatBlob(new Vector3(0, 0.45f, 0), new Vector3(0.7f, 0.55f, 0.55f), lod == 0 ? 1 : 0, 37, 0.22f, 0f, 0f, 0.45f);
                if (lod == 0)
                    FlatBlob(new Vector3(0.5f, 0.2f, 0.3f), new Vector3(0.34f, 0.26f, 0.3f), 0, 53, 0.2f, 0f, 0f, 0.45f);
                break;

            case FoliageType.Grass:
                // A clump of tapered blades crossing at different angles (near: 5 blades, far: 2 crossed cards).
                if (lod == 0)
                {
                    for (var k = 0; k < 5; k++)
                    {
                        var a = k * 2.39996f; // golden angle, so no two blades line up
                        var off = new Vector3(MathF.Cos(a * 1.7f), 0, MathF.Sin(a * 1.7f)) * 0.07f;
                        Blade(off, a, 0.16f, 0.015f, 0.5f + 0.06f * (k % 3), 0.12f + 0.03f * (k % 2));
                    }
                }
                else
                {
                    Blade(Vector3.Zero, 0.3f, 0.34f, 0.12f, 0.52f, 0.05f);
                    Blade(Vector3.Zero, 0.3f + MathF.PI / 2, 0.34f, 0.12f, 0.52f, 0.05f);
                }
                break;

            case FoliageType.Bush:
                // A lumpy leaf ball, about 1.2 m wide and 1 m tall, plus a smaller lobe (far: one coarse ball).
                if (lod == 0)
                {
                    FlatBlob(new Vector3(0, 0.48f, 0), new Vector3(0.62f, 0.48f, 0.6f), 1, 11, 0.16f, 0f, 1f, 0.45f, 0.25f);
                    FlatBlob(new Vector3(0.32f, 0.34f, 0.18f), new Vector3(0.36f, 0.32f, 0.36f), 1, 23, 0.14f, 0f, 1f, 0.7f);
                }
                else
                    FlatBlob(new Vector3(0.05f, 0.46f, 0.03f), new Vector3(0.7f, 0.48f, 0.66f), 0, 11, 0.1f, 0f, 1f, 0.45f, 0.3f);
                break;

            case FoliageType.Shrub:
                // Fern-like fronds arching out of the ground (near: 7, far: 4).
                var fronds = lod == 0 ? 7 : 4;
                for (var k = 0; k < fronds; k++)
                    Frond(k * MathF.Tau / fronds + 0.4f * (k % 2), 0.75f + 0.12f * (k % 3), lod == 0 ? 0.2f : 0.28f, 0.55f + 0.15f * (k % 2));
                break;

            case FoliageType.Tree:
                // Broadleaf canopy for a tree 1 unit tall (the trunk box reaches 0.62): faceted leaf clusters round a core, a
                // crown cluster on top and one hanging low, on forked limbs out of the stem (near: 8 clusters, far: 2).
                if (lod == 0)
                {
                    var fork = new Vector3(0, 0.56f, 0);
                    FlatBlob(new Vector3(0, 0.72f, 0), new Vector3(0.24f, 0.12f, 0.23f), 0, 5, 0.12f, 0.45f, 1f, 0.65f);
                    FlatBlob(new Vector3(0.03f, 0.84f, -0.04f), new Vector3(0.18f, 0.1f, 0.17f), 0, 9, 0.16f, 0.45f, 1f, 0.25f, 0.08f);
                    for (var k = 0; k < 5; k++)
                    {
                        var a = k * MathF.Tau / 5 + 0.26f;
                        var c = new Vector3(MathF.Cos(a) * (0.22f + 0.03f * (k % 2)), 0.64f + 0.06f * (k % 3), MathF.Sin(a) * (0.22f + 0.03f * (k % 2)));
                        var tint = k % 2 == 0 ? 0.3f : 0.75f - 0.1f * (k % 3);
                        FlatBlob(c, new Vector3(0.16f, 0.095f, 0.15f) * (0.85f + 0.1f * (k % 3)), 0, 17 + k * 6, 0.16f, 0.45f, 1f, tint, tint < LeafTint ? 0.08f : 0f);
                        if (k < 3)
                            Branch(fork, fork + (c - fork) * 0.8f, 0.018f, 0.008f, 0f, 0.55f);
                    }
                    FlatBlob(new Vector3(-0.06f, 0.57f, 0.12f), new Vector3(0.14f, 0.09f, 0.13f), 0, 47, 0.14f, 0.4f, 0.8f, 0.85f);
                }
                else
                {
                    FlatBlob(new Vector3(0.02f, 0.7f, 0), new Vector3(0.3f, 0.22f, 0.29f), 0, 5, 0.1f, 0.45f, 1f, 0.7f, 0f);
                    FlatBlob(new Vector3(0.02f, 0.85f, -0.03f), new Vector3(0.2f, 0.12f, 0.19f), 0, 9, 0.1f, 0.45f, 1f, 0.3f, 0.2f);
                }
                break;

            case FoliageType.Pine:
                // Conifer for a tree 1 unit tall (the trunk box reaches 0.5): stacked cones (near: 3 x 9 sides, far: 2 x 6).
                if (lod == 0)
                {
                    Cone(0.22f, 0.62f, 0.25f, 9, 0f);
                    Cone(0.44f, 0.82f, 0.19f, 9, 0.35f);
                    Cone(0.64f, 1.0f, 0.12f, 9, 0.7f);
                }
                else
                {
                    Cone(0.22f, 0.7f, 0.25f, 6, 0f);
                    Cone(0.52f, 1.0f, 0.16f, 6, 0.5f);
                }
                break;

            case FoliageType.Stem:
                // A planet tree's trunk 1 unit tall, thin and tapering (far: four sides). Its tree's canopy hides the top.
                // Near, four root fins flare out at its foot, so a big tree stands on buttresses rather than a pole.
                Column(lod == 0 ? 7 : 4, 0.03f, 0.014f, 1f);
                if (lod == 0)
                    for (var k = 0; k < 4; k++)
                        Fin(k * MathF.Tau / 4 + 0.4f, 0.028f, 0.11f, 0.11f, 0.008f);
                break;

            case FoliageType.Birch:
                // A tall, narrow broadleaf for a tree 1 unit tall: a long oval crown high on the stem and two small lobes (far: one oval).
                if (lod == 0)
                {
                    FlatBlob(new Vector3(0, 0.72f, 0), new Vector3(0.17f, 0.26f, 0.16f), 1, 61, 0.18f, 0.45f, 1f, 0.5f, 0.15f);
                    FlatBlob(new Vector3(0.09f, 0.52f, 0.05f), new Vector3(0.11f, 0.12f, 0.1f), 0, 67, 0.16f, 0.4f, 0.8f, 0.75f);
                    FlatBlob(new Vector3(-0.07f, 0.6f, -0.06f), new Vector3(0.1f, 0.12f, 0.1f), 0, 71, 0.16f, 0.4f, 0.8f, 0.3f);
                }
                else
                    FlatBlob(new Vector3(0, 0.7f, 0), new Vector3(0.18f, 0.3f, 0.17f), 0, 61, 0.1f, 0.45f, 1f, 0.5f, 0.2f);
                break;

            case FoliageType.Spruce:
                // A narrow spire for a tree 1 unit tall: tiers of short cones almost to the ground (near: 5 x 8 sides, far: 2 x 5).
                if (lod == 0)
                {
                    Cone(0.08f, 0.42f, 0.17f, 8, 0f);
                    Cone(0.26f, 0.58f, 0.145f, 8, 0.3f);
                    Cone(0.44f, 0.74f, 0.12f, 8, 0.6f);
                    Cone(0.61f, 0.88f, 0.09f, 8, 0.15f);
                    Cone(0.77f, 1.0f, 0.06f, 8, 0.45f);
                }
                else
                {
                    Cone(0.08f, 0.62f, 0.17f, 5, 0f);
                    Cone(0.5f, 1.0f, 0.11f, 5, 0.5f);
                }
                break;

            case FoliageType.ScotsPine:
                // A crown at the top of a long bare stem (the trunk reaches 0.8): flat, broken masses of needles (far: two).
                if (lod == 0)
                {
                    var fork = new Vector3(0, 0.78f, 0);
                    FlatPad(new Vector3(0, 0.86f, 0), 0.24f, 0.07f, 0.22f, 8, 79, 0.5f, 0.75f);
                    FlatPad(new Vector3(0.13f, 0.79f, 0.09f), 0.14f, 0.05f, 0.13f, 7, 83, 0.7f, 0.7f);
                    FlatPad(new Vector3(-0.12f, 0.82f, -0.08f), 0.13f, 0.05f, 0.12f, 7, 89, 0.35f, 0.7f);
                    FlatPad(new Vector3(0.02f, 0.94f, -0.02f), 0.12f, 0.05f, 0.11f, 7, 97, 0.6f, 0.85f);
                    Branch(fork, new Vector3(0.12f, 0.8f, 0.08f), 0.012f, 0.006f, 0f, 0.6f);
                    Branch(fork, new Vector3(-0.11f, 0.83f, -0.07f), 0.012f, 0.006f, 0f, 0.6f);
                }
                else
                {
                    FlatPad(new Vector3(0, 0.85f, 0), 0.26f, 0.08f, 0.24f, 6, 79, 0.5f, 0.75f);
                    FlatPad(new Vector3(0.02f, 0.94f, -0.02f), 0.13f, 0.05f, 0.12f, 5, 97, 0.6f, 0.85f);
                }
                break;

            case FoliageType.Palm:
                // A crown for a palm 1 unit tall at the top of its long bare stem (the stem reaches 0.9): long fronds arching
                // out and drooping, every other one held higher, round a small knot (near: 10 fronds, far: 5).
                {
                    var palmFronds = lod == 0 ? 10 : 5;
                    var top = new Vector3(0, 0.9f, 0);
                    for (var k = 0; k < palmFronds; k++)
                    {
                        var a = k * MathF.Tau / palmFronds + 0.3f * (k % 2);
                        var tint = 0.35f + 0.12f * (k % 4);
                        if (lod == 0)
                            CreasedFrond(a, 0.36f + 0.04f * (k % 3), 0.11f, k % 2 == 0 ? -0.11f : -0.03f, top, tint);
                        else
                            Frond(a, 0.36f + 0.04f * (k % 3), 0.13f, k % 2 == 0 ? -0.11f : -0.03f, top, tint);
                    }
                    if (lod == 0)
                        Blob(top + new Vector3(0, 0.01f, 0), new Vector3(0.035f, 0.03f, 0.035f), 0, 113, 0.2f, 0.6f, 0.7f);
                }
                break;

            case FoliageType.Heather:
                // A spray of short woody stems fanning out of one root, about 0.6 m across and 0.35 m high, widest at the
                // flowering tips (near: 11 sprigs, far: 4). Sean (2026-11-23) read the old solid cushions as rocks.
                if (lod == 0)
                {
                    for (var k = 0; k < 11; k++)
                    {
                        var a = k * 2.39996f;
                        var off = new Vector3(MathF.Cos(a * 1.9f), 0, MathF.Sin(a * 1.9f)) * (0.03f + 0.025f * (k % 3));
                        Blade(off, a, 0.03f, 0.13f + 0.03f * (k % 2), 0.24f + 0.05f * (k % 4), 0.14f + 0.05f * (k % 3));
                    }
                }
                else
                {
                    for (var k = 0; k < 4; k++)
                        Blade(Vector3.Zero, 0.3f + k * MathF.PI / 4, 0.1f, 0.42f, 0.3f, 0.08f);
                }
                break;

            case FoliageType.Reed:
                // A stand of tall thin stems about 1.6 m high (near: 9 stems, far: 3 crossed cards).
                if (lod == 0)
                {
                    for (var k = 0; k < 9; k++)
                    {
                        var a = k * 2.39996f;
                        var off = new Vector3(MathF.Cos(a * 1.3f), 0, MathF.Sin(a * 1.3f)) * (0.06f + 0.03f * (k % 3));
                        Blade(off, a, 0.05f, 0.012f, 1.3f + 0.12f * (k % 4), 0.1f + 0.04f * (k % 2));
                    }
                }
                else
                {
                    for (var k = 0; k < 3; k++)
                        Blade(Vector3.Zero, 0.2f + k * MathF.PI / 3, 0.28f, 0.1f, 1.45f, 0.06f);
                }
                break;

            case FoliageType.Bracken:
                // A fern with broad flat fronds held high, waist deep (near: 6, far: 3).
                var brakes = lod == 0 ? 6 : 3;
                for (var k = 0; k < brakes; k++)
                    Frond(k * MathF.Tau / brakes + 0.5f * (k % 2), 0.85f + 0.1f * (k % 3), lod == 0 ? 0.42f : 0.55f, 0.85f + 0.1f * (k % 2));
                break;

            case FoliageType.Boulder:
                // A loose rock 1 unit across, sunk a third into the ground, with a chip beside it (far: one coarse rock). No sway.
                FlatBlob(new Vector3(0, 0.18f, 0), new Vector3(0.5f, 0.42f, 0.44f), lod == 0 ? 1 : 0, 107, 0.28f, 0f, 0f, 0.45f);
                if (lod == 0)
                    FlatBlob(new Vector3(0.46f, 0.02f, 0.22f), new Vector3(0.2f, 0.13f, 0.17f), 0, 109, 0.25f, 0f, 0f, 0.4f);
                break;

            case FoliageType.Log:
                // A fallen trunk 1 unit long along X, lying a little sunk (near: 8 sides, the torn root plate standing up at its
                // foot and two broken branches; far: 5 sides and the plate). Ends lighter (the torn wood). No sway.
                {
                    var sides = lod == 0 ? 8 : 5;
                    Tube(new Vector3(-0.5f, 0.055f, 0), new Vector3(0.5f, 0.045f, 0.015f), 0.085f, 0.06f, sides, 0.8f, 1f, 1.15f);
                    RootPlate(new Vector3(-0.5f, 0.06f, 0), lod == 0 ? 9 : 6, 0.21f, 0.04f);
                    if (lod == 0)
                    {
                        Tube(new Vector3(0.1f, 0.09f, 0.03f), new Vector3(0.19f, 0.2f, 0.1f), 0.022f, 0.012f, 5, 0.85f, 1f, 1.1f);
                        Tube(new Vector3(0.28f, 0.07f, -0.035f), new Vector3(0.34f, 0.08f, -0.17f), 0.018f, 0.01f, 5, 0.85f, 1f, 1.1f);
                    }
                }
                break;

            case FoliageType.MossyStones:
                // Four weathered stones about 1 unit across, sunk into the ground: one big, three smaller round it (far: the two
                // biggest). Flat faces, darker at the foot. No sway.
                Stone(new Vector3(0, 0.12f, 0), new Vector3(0.34f, 0.24f, 0.28f), 0.35f, 401);
                Stone(new Vector3(0.36f, 0.05f, 0.18f), new Vector3(0.2f, 0.12f, 0.17f), -0.5f, 402);
                if (lod == 0)
                {
                    Stone(new Vector3(-0.3f, 0.03f, 0.26f), new Vector3(0.14f, 0.08f, 0.12f), 1.1f, 403);
                    Stone(new Vector3(-0.1f, 0.02f, -0.36f), new Vector3(0.16f, 0.07f, 0.11f), 0.2f, 404);
                }
                break;

            case FoliageType.Scree:
                // A scatter of small flat stones over about a metre (near: 5, far: 2). No sway.
                var stones = lod == 0 ? 5 : 2;
                for (var k = 0; k < stones; k++)
                {
                    var a = k * 2.39996f;
                    var r = 0.12f + 0.09f * k;
                    Blob(new Vector3(MathF.Cos(a) * r, 0.02f, MathF.Sin(a) * r), new Vector3(0.13f, 0.05f, 0.1f) * (1f + 0.25f * (k % 3)), 0, 113 + k, 0.2f, 0f, 0f);
                }
                break;

            case FoliageType.FarBroadleaf:
                // Only a far mesh (one in nine trees, seen from 500 m on): a coarse leaf mass three times a canopy's width,
                // standing for the tree and its neighbours. Its near mesh is empty.
                // Faceted, and on a flowering colour half its faces leaf green, so a far flowering tree is speckled, not a ball.
                if (lod == 1)
                    FlatBlob(new Vector3(0, 0.66f, 0), new Vector3(0.75f, 0.27f, 0.72f), 0, 5, 0.14f, 0f, 0f, 0.35f, 0.5f);
                break;

            case FoliageType.FarConifer:
                if (lod == 1)
                    Cone(0.2f, 1f, 0.55f, 6, 0.3f);
                break;

            case FoliageType.Emergent:
                // A jungle giant 1 unit tall (its buttressed stem reaches 0.72): forked limbs holding tiers of flat faceted
                // umbrella pads, the widest on top (near: 6 pads, far: 2).
                if (lod == 0)
                {
                    var fork = new Vector3(0, 0.62f, 0);
                    ReadOnlySpan<float> pads =
                    [
                        // x, y, z, radius, tint
                        // (the lower tiers sit clear under the top pad's rim, so no two pads cut through each other)
                        0f, 0.95f, 0f, 0.28f, 0.3f,
                        0.217f, 0.8f, 0.125f, 0.16f, 0.7f, // (four round it, a quarter turn apart: 0.25 out)
                        -0.125f, 0.84f, 0.217f, 0.16f, 0.35f,
                        -0.217f, 0.81f, -0.125f, 0.16f, 0.75f,
                        0.125f, 0.85f, -0.217f, 0.15f, 0.6f,
                        0.06f, 0.71f, 0.02f, 0.12f, 0.85f,
                    ];
                    for (var k = 0; k < pads.Length / 5; k++)
                    {
                        var c = new Vector3(pads[k * 5], pads[k * 5 + 1], pads[k * 5 + 2]);
                        var r = pads[k * 5 + 3];
                        FlatPad(c, r, r * 0.3f, r * 0.93f, 8, 131 + k * 7, pads[k * 5 + 4], 0.6f + 0.3f * (c.Y - 0.77f) / 0.18f, pads[k * 5 + 4] < LeafTint ? 0.1f : 0f);
                        if (k < 4)
                            Branch(fork, c - new Vector3(0, 0.01f, 0), k == 0 ? 0.014f : 0.01f, 0.005f, 0f, 0.55f);
                    }
                }
                else
                {
                    FlatPad(new Vector3(0, 0.93f, 0), 0.32f, 0.09f, 0.3f, 6, 131, 0.3f, 0.8f, 0.35f);
                    FlatPad(new Vector3(0.02f, 0.83f, -0.02f), 0.3f, 0.05f, 0.28f, 6, 138, 0.75f, 0.6f);
                }
                break;

            case FoliageType.Acacia:
                // A flat-topped umbrella 1 unit tall (its stem reaches 0.6): a wide thin faceted pad and two smaller ones,
                // on limbs leaning out from the fork (near: 3 pads, far: 1).
                if (lod == 0)
                {
                    var fork = new Vector3(0, 0.52f, 0);
                    FlatPad(new Vector3(0.05f, 0.87f, 0.02f), 0.42f, 0.05f, 0.38f, 10, 151, 0.5f, 0.8f, 0.15f);
                    FlatPad(new Vector3(0.22f, 0.8f, 0.1f), 0.24f, 0.04f, 0.22f, 8, 157, 0.75f, 0.7f);
                    FlatPad(new Vector3(-0.2f, 0.82f, -0.1f), 0.22f, 0.04f, 0.2f, 8, 163, 0.3f, 0.7f, 0.2f);
                    Branch(fork, new Vector3(0.18f, 0.8f, 0.08f), 0.016f, 0.008f, 0f, 0.6f);
                    Branch(fork, new Vector3(-0.16f, 0.82f, -0.08f), 0.016f, 0.008f, 0f, 0.6f);
                    Branch(fork, new Vector3(0.04f, 0.86f, 0.02f), 0.014f, 0.007f, 0f, 0.7f);
                }
                else
                    FlatPad(new Vector3(0.05f, 0.85f, 0.02f), 0.46f, 0.06f, 0.42f, 8, 151, 0.5f, 0.8f, 0.2f);
                break;

            case FoliageType.Understory:
                // A small pagoda tree 1 unit tall under the canopy (its stem reaches 0.44): three tiers of flat faceted
                // pads, widest at the bottom, on a thin leader (near: 3 tiers, far: 2).
                if (lod == 0)
                {
                    FlatPad(new Vector3(0, 0.48f, 0), 0.48f, 0.07f, 0.45f, 9, 171, 0.75f, 0.6f, 0.1f);
                    FlatPad(new Vector3(0.03f, 0.7f, 0.02f), 0.34f, 0.06f, 0.32f, 8, 177, 0.45f, 0.8f, 0.2f);
                    FlatPad(new Vector3(0, 0.9f, 0), 0.2f, 0.06f, 0.19f, 7, 183, 0.3f, 1f, 0.2f);
                    Branch(new Vector3(0, 0.42f, 0), new Vector3(0, 0.9f, 0), 0.02f, 0.008f, 0f, 0.8f);
                }
                else
                {
                    FlatPad(new Vector3(0, 0.5f, 0), 0.48f, 0.08f, 0.45f, 6, 171, 0.75f, 0.6f, 0.1f);
                    FlatPad(new Vector3(0.02f, 0.78f, 0.01f), 0.3f, 0.1f, 0.28f, 6, 177, 0.35f, 0.9f, 0.2f);
                }
                break;

            case FoliageType.GiantFern:
                // A wide fan of big arched fronds about 2 m across at scale 1, each creased down its middle so the two halves
                // light differently (near: 8 creased, far: 4 flat).
                {
                    var n = lod == 0 ? 8 : 4;
                    for (var k = 0; k < n; k++)
                    {
                        var a = k * MathF.Tau / n + 0.35f * (k % 2);
                        var tint = 0.35f + 0.1f * (k % 4);
                        if (lod == 0)
                            CreasedFrond(a, 0.95f + 0.12f * (k % 3), 0.32f, 0.7f + 0.15f * (k % 2), Vector3.Zero, tint);
                        else
                            Frond(a, 1f, 0.4f, 0.75f, Vector3.Zero, tint);
                    }
                }
                break;

            case FoliageType.Bamboo:
                // A grove clump 1 unit tall (its scale is its height): jointed culms leaning out from a tight root and arching
                // over at the top, each with drooping leaf sprays on its upper half; culms lighter and warmer than the leaves
                // (near: 9 culms of 4 joints, 4 sprays each; far: 4 culms of 2 joints, 2 sprays). Sways from the top.
                {
                    var culms = lod == 0 ? 9 : 4;
                    for (var k = 0; k < culms; k++)
                    {
                        var a = k * 2.39996f + 0.4f;
                        var outward = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
                        var h = 0.78f + 0.22f * (((k * 7) % 5) / 4f);
                        var root = outward * (0.015f + 0.012f * (k % 3));
                        Culm(root, outward, h, 0.14f + 0.05f * (k % 3), lod == 0 ? 0.0075f : 0.011f, lod == 0 ? 4 : 3, lod == 0 ? 4 : 2, 0.78f);
                        var sprays = lod == 0 ? 4 : 2;
                        for (var q = 0; q < sprays; q++)
                        {
                            var up = 0.5f + 0.48f * (q + 1) / sprays;
                            var at = CulmAt(root, outward, h, 0.14f + 0.05f * (k % 3), up);
                            var sa = a + (q % 2 == 0 ? 1.1f : -1.1f) + 0.3f * q;
                            Frond(sa, lod == 0 ? 0.12f : 0.16f, lod == 0 ? 0.045f : 0.07f, -0.06f, at, 0.28f + 0.08f * ((k + q) % 3), up * up);
                        }
                    }
                }
                break;

            case FoliageType.TreeFern:
                // A tree fern 1 unit tall (its slim stem reaches 0.88): a wide crown of long creased fronds held out flat
                // and curling down at the tips, a few young ones rising in the middle, and a skirt of dead brown fronds
                // hanging under the crown (near: 10 + 4 + 6; far: 6 flat fronds and 3 dead ones).
                {
                    var top = new Vector3(0, 0.87f, 0);
                    var n = lod == 0 ? 10 : 6;
                    for (var k = 0; k < n; k++)
                    {
                        var a = k * MathF.Tau / n + 0.2f * (k % 2);
                        var tint = 0.4f + 0.08f * (k % 3);
                        if (lod == 0)
                            CreasedFrond(a, 0.4f + 0.05f * (k % 3), 0.13f, 0.02f - 0.05f * (k % 2), top, tint);
                        else
                            Frond(a, 0.42f, 0.15f, -0.01f, top, tint);
                    }
                    if (lod == 0)
                        for (var k = 0; k < 4; k++)
                            CreasedFrond(k * MathF.Tau / 4 + 0.6f, 0.2f, 0.07f, 0.12f, top + new Vector3(0, 0.01f, 0), 0.72f);
                    var dead = lod == 0 ? 6 : 3;
                    for (var k = 0; k < dead; k++)
                        Frond(k * MathF.Tau / dead + 0.35f, 0.07f, 0.07f, -0.2f, top - new Vector3(0, 0.015f, 0), -0.75f);
                    if (lod == 0)
                        Blob(top + new Vector3(0, 0.005f, 0), new Vector3(0.03f, 0.025f, 0.03f), 0, 191, 0.2f, 0.4f, 0.5f);
                }
                break;

            case FoliageType.Mangrove:
                // A mangrove 1 unit tall (its stem reaches 0.52): a low, broad faceted crown of five leaf masses over a cage of
                // stilt roots arching out from the stem's foot to the ground (or the water) all round (near: 5 masses, 9 roots
                // of two bends; far: 2 masses, 5 roots of one).
                if (lod == 0)
                {
                    FlatBlob(new Vector3(0, 0.82f, 0), new Vector3(0.3f, 0.17f, 0.28f), 1, 201, 0.18f, 0.5f, 0.8f, 0.45f);
                    FlatBlob(new Vector3(0.26f, 0.7f, 0.08f), new Vector3(0.18f, 0.12f, 0.17f), 0, 203, 0.2f, 0.45f, 0.7f, 0.7f);
                    FlatBlob(new Vector3(-0.22f, 0.72f, 0.15f), new Vector3(0.18f, 0.12f, 0.16f), 0, 207, 0.2f, 0.45f, 0.7f, 0.3f);
                    FlatBlob(new Vector3(-0.08f, 0.7f, -0.25f), new Vector3(0.17f, 0.11f, 0.17f), 0, 211, 0.2f, 0.45f, 0.7f, 0.62f);
                    FlatBlob(new Vector3(0.12f, 0.95f, -0.06f), new Vector3(0.16f, 0.09f, 0.15f), 0, 213, 0.2f, 0.6f, 0.9f, 0.8f);
                    Branch(new Vector3(0, 0.5f, 0), new Vector3(0.22f, 0.68f, 0.07f), 0.012f, 0.006f, 0f, 0.4f);
                    Branch(new Vector3(0, 0.48f, 0), new Vector3(-0.19f, 0.7f, 0.13f), 0.012f, 0.006f, 0f, 0.4f);
                    Branch(new Vector3(0, 0.5f, 0), new Vector3(-0.07f, 0.68f, -0.22f), 0.012f, 0.006f, 0f, 0.4f);
                }
                else
                {
                    FlatBlob(new Vector3(0, 0.8f, 0), new Vector3(0.36f, 0.18f, 0.34f), 0, 201, 0.18f, 0.5f, 0.8f, 0.45f);
                    FlatBlob(new Vector3(0.1f, 0.68f, -0.05f), new Vector3(0.3f, 0.1f, 0.28f), 0, 205, 0.2f, 0.4f, 0.6f, 0.7f);
                }
                {
                    var roots = lod == 0 ? 9 : 5;
                    for (var k = 0; k < roots; k++)
                    {
                        var a = k * MathF.Tau / roots + 0.3f * (k % 2);
                        var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
                        var from = d * 0.012f + new Vector3(0, 0.13f + 0.05f * (k % 3), 0);
                        var reach = 0.14f + 0.04f * (k % 3);
                        var foot = d * reach - new Vector3(0, 0.05f, 0);
                        if (lod == 0)
                        {
                            var bend = d * (reach * 0.55f) + new Vector3(0, from.Y + 0.03f, 0);
                            Branch(from, bend, 0.008f, 0.007f, 0f, 0f);
                            Branch(bend, foot, 0.007f, 0.006f, 0f, 0f);
                        }
                        else
                            Branch(from, foot, 0.009f, 0.007f, 0f, 0f);
                    }
                }
                break;

            case FoliageType.Snag:
                // A dead tree 1 unit tall (its bare stem reaches 0.8): the stem's last stretch snapped off at a slant, and a
                // few bare limbs, some broken short, in weathered grey (the plant's own colour; no leaves, no sway). Near: 5
                // limbs and 2 twigs on 5 sides; far: the top and 2 limbs on 3 sides.
                {
                    var sides = lod == 0 ? 5 : 3;
                    Tube(new Vector3(0, 0.76f, 0), new Vector3(0.01f, 0.93f, 0.005f), 0.019f, 0.011f, sides, 0.8f, 1f, 1.15f);
                    ReadOnlySpan<float> limbs =
                    [
                        // from y, to x, y, z, radius
                        0.72f, 0.2f, 0.9f, 0.06f, 0.009f,
                        0.66f, -0.17f, 0.8f, -0.1f, 0.008f,
                        0.58f, 0.05f, 0.66f, 0.15f, 0.007f, // (broken short)
                        0.82f, -0.08f, 0.98f, 0.1f, 0.006f,
                        0.5f, -0.12f, 0.56f, 0.02f, 0.007f, // (a stub)
                    ];
                    var count = lod == 0 ? 5 : 2;
                    for (var k = 0; k < count; k++)
                    {
                        var a = new Vector3(0, limbs[k * 5], 0);
                        var b = new Vector3(limbs[k * 5 + 1], limbs[k * 5 + 2], limbs[k * 5 + 3]);
                        Tube(a, b, limbs[k * 5 + 4], limbs[k * 5 + 4] * 0.45f, sides, 0.75f, 1f, 1.1f);
                    }
                    if (lod == 0)
                    {
                        Tube(new Vector3(0.12f, 0.82f, 0.036f), new Vector3(0.17f, 0.95f, -0.04f), 0.004f, 0.002f, 4, 0.8f, 1f, 1f);
                        Tube(new Vector3(-0.11f, 0.75f, -0.065f), new Vector3(-0.2f, 0.78f, -0.02f), 0.004f, 0.002f, 4, 0.8f, 1f, 1f);
                    }
                }
                break;

            case FoliageType.TermiteMound:
                // A termite mound 1 unit tall: a knobbly fluted spire on a low apron of spoil, with two shorter turrets grown
                // onto its sides (near: 7 sides in 4 rings and both turrets; far: 5 sides in 2 rings and one). Flat faces,
                // darker at the foot. No sway.
                {
                    var sides = lod == 0 ? 7 : 5;
                    var rings = lod == 0 ? 4 : 2;
                    Spire(new Vector3(0, -0.02f, 0), 0.26f, 1f, sides, rings, 221);
                    Spire(new Vector3(0.2f, -0.02f, 0.08f), 0.15f, 0.58f, sides, rings, 223);
                    if (lod == 0)
                        Spire(new Vector3(-0.15f, -0.02f, -0.15f), 0.12f, 0.42f, 5, 3, 227);
                    FlatBlob(new Vector3(0.02f, 0f, 0.01f), new Vector3(0.42f, 0.09f, 0.4f), 0, 229, 0.3f, 0f, 0f, 0.42f);
                }
                break;

            case FoliageType.Flowers:
                // A low carpet about 0.6 m across: a ring of leaf blades and flower heads held up on thin stems. The heads
                // take the plant's (warm) colour; the leaves and stems tint leaf green (near: 6 heads, 5 leaves; far: 3, 2).
                {
                    var heads = lod == 0 ? 6 : 3;
                    var leaves = lod == 0 ? 5 : 2;
                    for (var k = 0; k < leaves; k++)
                        Blade(Vector3.Zero, k * MathF.Tau / leaves + 0.3f, 0.07f, 0.03f, 0.2f, 0.16f, 0.8f);
                    for (var k = 0; k < heads; k++)
                    {
                        var a = k * 2.39996f;
                        var at = new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * (0.06f + 0.05f * (k % 3));
                        var hgt = 0.22f + 0.05f * (k % 4);
                        if (lod == 0)
                            Blade(at * 0.6f, a, 0.015f, 0.01f, hgt, 0f, 0.8f, at * 0.4f);
                        Head(at + new Vector3(0, hgt, 0), lod == 0 ? 0.065f : 0.09f, lod == 0 ? 6 : 4, 0.3f + 0.06f * (k % 3), a);
                    }
                }
                break;

            case FoliageType.Rice:
                // A rice clump about 0.8 m high: stiff upright blades fanning a little, and nodding heads (thin bent blades
                // with a lighter, warmer tip) over them (near: 8 blades, 3 heads; far: 2 crossed cards).
                if (lod == 0)
                {
                    for (var k = 0; k < 8; k++)
                    {
                        var a = k * 2.39996f;
                        var off = new Vector3(MathF.Cos(a * 1.3f), 0, MathF.Sin(a * 1.3f)) * 0.04f;
                        Blade(off, a, 0.05f, 0.012f, 0.62f + 0.06f * (k % 3), 0.06f + 0.03f * (k % 2), 0.45f);
                    }
                    for (var k = 0; k < 3; k++)
                    {
                        var a = 0.7f + k * 2.1f;
                        var dir = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
                        Blade(dir * 0.03f, a + 1.57f, 0.03f, 0.05f, 0.72f + 0.04f * k, 0f, 0.8f, dir * 0.16f - new Vector3(0, 0.08f, 0));
                    }
                }
                else
                {
                    Blade(Vector3.Zero, 0.4f, 0.3f, 0.16f, 0.74f, 0.04f, 0.55f);
                    Blade(Vector3.Zero, 0.4f + MathF.PI / 2, 0.3f, 0.16f, 0.74f, 0.04f, 0.55f);
                }
                break;

            case FoliageType.Banana:
                // A banana plant 1 unit tall (its scale is its height): a soft tapering pseudostem to 0.55, and a crown of big
                // paddle leaves arching out and drooping, creased down the midrib, a young one rolled upright in the middle
                // (near: 7 leaves; far: 4 flat). Sways from the crown.
                {
                    Tube(new Vector3(0, -0.02f, 0), new Vector3(0, 0.56f, 0), 0.055f, 0.035f, lod == 0 ? 6 : 4, 0.55f, 0.85f, 0.8f);
                    var top = new Vector3(0, 0.55f, 0);
                    var n = lod == 0 ? 7 : 4;
                    for (var k = 0; k < n; k++)
                    {
                        var a = k * 2.39996f;
                        var tint = 0.32f + 0.08f * (k % 3);
                        if (lod == 0)
                            CreasedFrond(a, 0.42f + 0.06f * (k % 3), 0.17f, k % 2 == 0 ? 0.18f : 0.08f, top, tint);
                        else
                            Frond(a, 0.46f, 0.2f, 0.14f, top, tint, 0.3f);
                    }
                    if (lod == 0)
                        Blade(top, 0.6f, 0.05f, 0.02f, 0.4f, 0.03f, 0.5f);
                }
                break;

            case FoliageType.TeaBush:
                // A length of clipped tea hedge, 2.6 m along +X (a row plant is turned along its row), 1 m wide and about a
                // metre high: a lumpy body under a flat plucking table of fresher green (near: three blobs and two pads;
                // far: one long blob).
                if (lod == 0)
                {
                    for (var k = 0; k < 3; k++)
                        FlatBlob(new Vector3(-0.85f + 0.85f * k, 0.42f, 0.03f * (k - 1)), new Vector3(0.58f, 0.44f, 0.5f), 1, 241 + k * 2, 0.12f, 0f, 0.6f, 0.4f, 0.2f);
                    FlatPad(new Vector3(-0.62f, 0.9f, 0), 0.72f, 0.1f, 0.5f, 7, 247, 0.62f, 0.8f);
                    FlatPad(new Vector3(0.64f, 0.88f, 0.02f), 0.7f, 0.1f, 0.5f, 7, 249, 0.6f, 0.8f);
                }
                else
                    FlatBlob(new Vector3(0, 0.48f, 0), new Vector3(1.3f, 0.5f, 0.52f), 0, 241, 0.08f, 0f, 0.7f, 0.45f, 0.2f);
                break;

            case FoliageType.Maize:
                // A length of a maize row, 2.4 m along +X (a row plant is turned along its row): four stalks about 2.2 m tall,
                // strap leaves arching out up each on alternate sides and a pale tassel on top (near: 6 leaves a stalk; far:
                // two long cards).
                if (lod == 0)
                {
                    for (var q = 0; q < 4; q++)
                    {
                        var foot = new Vector3(-0.9f + 0.6f * q, 0, 0.05f * ((q * 5) % 3 - 1));
                        var tall = 2.05f + 0.12f * ((q * 7) % 3);
                        Tube(foot + new Vector3(0, -0.02f, 0), foot + new Vector3(0, tall, 0), 0.022f, 0.012f, 4, 0.6f, 0.9f, 0.9f);
                        for (var k = 0; k < 6; k++)
                        {
                            var a = (k % 2 == 0 ? 1.57f : -1.57f) + 0.35f * ((k + q) % 3 - 1);
                            var y = 0.4f + 0.27f * k;
                            Frond(a, 0.6f - 0.05f * k, 0.09f, 0.16f, foot + new Vector3(0, y, 0), 0.4f + 0.05f * ((k + q) % 3), y / tall);
                        }
                        for (var k = 0; k < 3; k++)
                            Blade(foot + new Vector3(0, tall - 0.04f, 0), k * 2.1f, 0.03f, 0.01f, 0.26f, 0.08f, 0.85f);
                    }
                }
                else
                {
                    Blade(Vector3.Zero, 0f, 2.4f, 2.0f, 2.2f, 0.03f, 0.45f);
                    Blade(Vector3.Zero, 0.02f, 2.3f, 1.9f, 2.1f, -0.25f, 0.45f);
                }
                break;

            case FoliageType.Pillar or FoliageType.Arch or FoliageType.Needle or FoliageType.Tor:
                // Big standing rocks: the same blocks the planet's solid boxes are made of (PlanetFlora.MonolithBoxes), each
                // corner pulled in a little by its own hash so no two faces are flat or meet edge to edge. No sway.
                var boxes = PlanetFlora.MonolithBoxes(t);
                for (var k = 0; k < boxes.Length; k++)
                    RockBlock(boxes[k].Mid, boxes[k].Half, (int)t * 64 + k);
                break;
        }
    }

    /// <summary>A point a share <paramref name="t"/> up a bamboo culm (see <see cref="Culm"/>).</summary>
    private static Vector3 CulmAt(Vector3 root, Vector3 outward, float h, float lean, float t) =>
        root + outward * (lean * t * t) + new Vector3(0, h * t - 0.06f * h * t * t * t * t, 0); // (leaning out more as it climbs, nodding at the tip)

    /// <summary>
    /// A bamboo culm from <paramref name="root"/>: <paramref name="segs"/> straight joints along <see cref="CulmAt"/>, each a
    /// little narrower, with a pale ring of shade at each node; sways from nothing at the root to 1 at the tip.
    /// </summary>
    private static void Culm(Vector3 root, Vector3 outward, float h, float lean, float r, int sides, int segs, float tint)
    {
        for (var s = 0; s < segs; s++)
        {
            float t0 = (float)s / segs, t1 = (float)(s + 1) / segs;
            Vector3 a = CulmAt(root, outward, h, lean, t0), b = CulmAt(root, outward, h, lean, t1);
            var axis = Vector3.Normalize(b - a);
            var ex = Vector3.Normalize(Vector3.Cross(MathF.Abs(axis.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX, axis));
            var ez = Vector3.Cross(axis, ex);
            float ra = r * (1 - 0.5f * t0), rb = r * (1 - 0.5f * t1);
            for (var k = 0; k < sides; k++)
            {
                float a0 = k * MathF.Tau / sides, a1 = (k + 1) * MathF.Tau / sides;
                var d0 = ex * MathF.Cos(a0) + ez * MathF.Sin(a0);
                var d1 = ex * MathF.Cos(a1) + ez * MathF.Sin(a1);
                var n = d0 + d1;
                var p0 = Vert(a + d0 * ra, n, t0 * t0, 1.05f, tint); // (the node: lighter)
                var p1 = Vert(a + d1 * ra, n, t0 * t0, 1.05f, tint);
                var q0 = Vert(b + d0 * rb, n, t1 * t1, 0.8f, tint);
                var q1 = Vert(b + d1 * rb, n, t1 * t1, 0.8f, tint);
                Tri(p0, q0, q1);
                Tri(p0, q1, p1);
            }
        }
    }

    /// <summary>
    /// A termite mound's spire on the ground at <paramref name="foot"/>: <paramref name="rings"/> rings of corners narrowing
    /// up to a blunt tip, each corner pushed in or out by its own hash (flutes and knobs); flat faces, darker at the foot.
    /// </summary>
    private static void Spire(Vector3 foot, float r0, float h, int sides, int rings, int seed)
    {
        Span<Vector3> pts = stackalloc Vector3[(rings + 1) * sides];
        for (var j = 0; j <= rings; j++)
        {
            var t = (float)j / (rings + 1);
            var rr = r0 * MathF.Pow(1 - t, 0.8f);
            for (var k = 0; k < sides; k++)
            {
                var hh = Foliage.Hash((uint)(seed * 977 + j * 61 + k * 7));
                var bump = 0.78f + 0.4f * ((hh >> 8) & 0xff) / 255f;
                var a = (k + 0.5f * (j % 2)) * MathF.Tau / sides;
                pts[j * sides + k] = foot + new Vector3(MathF.Cos(a) * rr * bump, h * t * (0.94f + 0.12f * ((hh >> 16) & 0xff) / 255f), MathF.Sin(a) * rr * bump);
            }
        }
        var tip = foot + new Vector3(r0 * 0.08f, h, 0);
        float Shade(Vector3 p) => 0.62f + 0.5f * Math.Clamp((p.Y - foot.Y) / h, 0f, 1f);
        void Face(Vector3 a, Vector3 b, Vector3 c)
        {
            var n = Vector3.Cross(b - a, c - a);
            var mid = (a + b + c) / 3f;
            var outward = new Vector3(mid.X - foot.X, 0.3f * r0, mid.Z - foot.Z);
            if (Vector3.Dot(n, outward) < 0)
            {
                (b, c) = (c, b);
                n = -n;
            }
            Tri(Vert(a, n, 0f, Shade(a)), Vert(b, n, 0f, Shade(b)), Vert(c, n, 0f, Shade(c)));
        }
        for (var j = 0; j < rings; j++)
        for (var k = 0; k < sides; k++)
        {
            int k1 = (k + 1) % sides;
            Vector3 a = pts[j * sides + k], b = pts[j * sides + k1], c = pts[(j + 1) * sides + k], d = pts[(j + 1) * sides + k1];
            Face(a, b, c);
            Face(b, d, c);
        }
        for (var k = 0; k < sides; k++)
            Face(pts[rings * sides + k], pts[rings * sides + (k + 1) % sides], tip);
    }

    /// <summary>A flower head: a small flat star of <paramref name="petals"/> points round a raised middle, facing up.</summary>
    private static void Head(Vector3 c, float r, int petals, float tint, float turn)
    {
        var mid = Vert(c + new Vector3(0, r * 0.25f, 0), Vector3.UnitY, 1f, 1.15f, tint);
        Span<ushort> rim = stackalloc ushort[petals * 2];
        for (var k = 0; k < petals * 2; k++)
        {
            var a = turn + k * MathF.PI / petals;
            var rr = k % 2 == 0 ? r : r * 0.45f;
            var p = c + new Vector3(MathF.Cos(a) * rr, k % 2 == 0 ? -r * 0.15f : 0f, MathF.Sin(a) * rr);
            rim[k] = Vert(p, Vector3.UnitY + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * 0.3f, 1f, k % 2 == 0 ? 1.05f : 0.9f, tint);
        }
        for (var k = 0; k < petals * 2; k++)
            Tri(mid, rim[(k + 1) % (petals * 2)], rim[k]);
    }

    /// <summary>A rock block: a box whose eight corners are each pulled in up to 7% (flat faces, darker towards the foot).</summary>
    private static void RockBlock(Vector3 mid, Vector3 half, int seed)
    {
        Span<Vector3> c = stackalloc Vector3[8];
        for (var k = 0; k < 8; k++)
        {
            var sx = (k & 1) == 0 ? -1f : 1f;
            var sy = (k & 2) == 0 ? -1f : 1f;
            var sz = (k & 4) == 0 ? -1f : 1f;
            float J(int axis) => 1f - 0.07f * ((Foliage.Hash((uint)(seed * 131 + k * 7 + axis)) >> 8) * (1f / 16777216f));
            c[k] = mid + new Vector3(sx * half.X * J(0), sy * half.Y * (sy > 0 ? J(1) : 1f), sz * half.Z * J(2));
        }
        // Faces as corner quads, wound outwards: -X, +X, -Y, +Y, -Z, +Z.
        ReadOnlySpan<int> q = [0, 4, 6, 2, 1, 3, 7, 5, 0, 1, 5, 4, 2, 6, 7, 3, 0, 2, 3, 1, 4, 5, 7, 6];
        for (var f = 0; f < 6; f++)
        {
            Vector3 a = c[q[f * 4]], b = c[q[f * 4 + 1]], cc = c[q[f * 4 + 2]], d = c[q[f * 4 + 3]];
            var n = Vector3.Cross(cc - a, b - d);
            if (Vector3.Dot(n, (a + b + cc + d) * 0.25f - mid) < 0)
                n = -n;
            float Shade(Vector3 p) => 0.72f + 0.38f * Math.Clamp((p.Y + 3f) / 26f, 0f, 1f);
            var ia = Vert(a, n, 0f, Shade(a));
            var ib = Vert(b, n, 0f, Shade(b));
            var ic = Vert(cc, n, 0f, Shade(cc));
            var id = Vert(d, n, 0f, Shade(d));
            Tri(ia, ib, ic);
            Tri(ia, ic, id);
        }
    }

    /// <summary>
    /// A tube from <paramref name="a"/> to <paramref name="b"/> (any direction), tapering from <paramref name="ra"/> to
    /// <paramref name="rb"/>, flat-faced, with lids. Shade runs from <paramref name="shadeLow"/> on its underside to
    /// <paramref name="shadeHigh"/> on top; the lids take <paramref name="shadeEnd"/> (cut or torn wood shows lighter).
    /// </summary>
    private static void Tube(Vector3 a, Vector3 b, float ra, float rb, int sides, float shadeLow, float shadeHigh, float shadeEnd)
    {
        var axis = Vector3.Normalize(b - a);
        var side = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY));
        var up = Vector3.Cross(side, axis);
        Vector3 Ring(int k) => side * MathF.Cos(k * MathF.Tau / sides) + up * MathF.Sin(k * MathF.Tau / sides);
        float Shade(Vector3 d) => shadeLow + (shadeHigh - shadeLow) * (0.5f + 0.5f * d.Y);
        for (var k = 0; k < sides; k++)
        {
            Vector3 d0 = Ring(k), d1 = Ring(k + 1);
            var n = d0 + d1;
            var p0 = Vert(a + d0 * ra, n, 0f, Shade(d0));
            var p1 = Vert(a + d1 * ra, n, 0f, Shade(d1));
            var p2 = Vert(b + d1 * rb, n, 0f, Shade(d1));
            var p3 = Vert(b + d0 * rb, n, 0f, Shade(d0));
            Tri(p0, p2, p1);
            Tri(p0, p3, p2);
        }
        for (var end = 0; end < 2; end++)
        {
            var c = end == 0 ? a : b;
            var r = end == 0 ? ra : rb;
            var n = end == 0 ? -axis : axis;
            var mid = Vert(c, n, 0f, shadeEnd);
            for (var k = 0; k < sides; k++)
            {
                var e0 = Vert(c + Ring(k) * r, n, 0f, shadeEnd * 0.92f);
                var e1 = Vert(c + Ring(k + 1) * r, n, 0f, shadeEnd * 0.92f);
                if (end == 0)
                    Tri(mid, e1, e0);
                else
                    Tri(mid, e0, e1);
            }
        }
    }

    /// <summary>A fallen tree's torn root plate: a ragged upright disc across the trunk's foot (normal along X), a little thick.</summary>
    private static void RootPlate(Vector3 c, int points, float radius, float thick)
    {
        Span<Vector3> rim = stackalloc Vector3[16];
        for (var k = 0; k < points; k++)
        {
            var ang = k * MathF.Tau / points;
            var r = radius * (0.7f + 0.3f * ((Foliage.Hash((uint)(k * 977 + 31)) >> 8) * (1f / 16777216f)));
            rim[k] = new Vector3(0, MathF.Max(MathF.Sin(ang) * r + radius * 0.45f, -0.02f), MathF.Cos(ang) * r);
        }
        for (var face = 0; face < 2; face++)
        {
            var x = face == 0 ? -thick : thick * 0.3f;
            var n = face == 0 ? -Vector3.UnitX : Vector3.UnitX;
            var mid = Vert(c + new Vector3(x, radius * 0.45f, 0), n, 0f, face == 0 ? 0.85f : 0.7f);
            for (var k = 0; k < points; k++)
            {
                var e0 = Vert(c + rim[k] + new Vector3(x, 0, 0), n, 0f, 0.75f);
                var e1 = Vert(c + rim[(k + 1) % points] + new Vector3(x, 0, 0), n, 0f, 0.75f);
                if (face == 0)
                    Tri(mid, e1, e0);
                else
                    Tri(mid, e0, e1);
            }
        }
        for (var k = 0; k < points; k++)
        {
            Vector3 r0 = rim[k], r1 = rim[(k + 1) % points];
            var n = new Vector3(0, r0.Y + r1.Y - radius * 0.9f, r0.Z + r1.Z);
            var q0 = Vert(c + r0 + new Vector3(-thick, 0, 0), n, 0f, 0.7f);
            var q1 = Vert(c + r1 + new Vector3(-thick, 0, 0), n, 0f, 0.7f);
            var q2 = Vert(c + r1 + new Vector3(thick * 0.3f, 0, 0), n, 0f, 0.7f);
            var q3 = Vert(c + r0 + new Vector3(thick * 0.3f, 0, 0), n, 0f, 0.7f);
            Tri(q0, q2, q1);
            Tri(q0, q3, q2);
        }
    }

    /// <summary>A weathered stone: a rock block turned <paramref name="yaw"/> radians, its top corners pulled in (rounded shoulders).</summary>
    private static void Stone(Vector3 mid, Vector3 half, float yaw, int seed)
    {
        Span<Vector3> c = stackalloc Vector3[8];
        float cy = MathF.Cos(yaw), sy = MathF.Sin(yaw);
        for (var k = 0; k < 8; k++)
        {
            var bx = (k & 1) == 0 ? -1f : 1f;
            var by = (k & 2) == 0 ? -1f : 1f;
            var bz = (k & 4) == 0 ? -1f : 1f;
            float J(int axis) => 1f - 0.22f * ((Foliage.Hash((uint)(seed * 131 + k * 7 + axis)) >> 8) * (1f / 16777216f));
            var pull = by > 0 ? 0.72f : 1f; // (rounded shoulders: the top is narrower than the foot)
            var l = new Vector3(bx * half.X * J(0) * pull, by * half.Y * (by > 0 ? J(1) : 1f), bz * half.Z * J(2) * pull);
            c[k] = mid + new Vector3(l.X * cy - l.Z * sy, l.Y, l.X * sy + l.Z * cy);
        }
        ReadOnlySpan<int> q = [0, 4, 6, 2, 1, 3, 7, 5, 0, 1, 5, 4, 2, 6, 7, 3, 0, 2, 3, 1, 4, 5, 7, 6];
        for (var f = 0; f < 6; f++)
        {
            if (f == 2)
                continue; // (the underside: never seen)
            Vector3 a = c[q[f * 4]], b = c[q[f * 4 + 1]], cc = c[q[f * 4 + 2]], d = c[q[f * 4 + 3]];
            var n = Vector3.Cross(cc - a, b - d);
            if (Vector3.Dot(n, (a + b + cc + d) * 0.25f - mid) < 0)
                n = -n;
            float Shade(Vector3 p) => 0.7f + 0.35f * Math.Clamp((p.Y - mid.Y + half.Y) / (2 * half.Y), 0f, 1f);
            var ia = Vert(a, n, 0f, Shade(a));
            var ib = Vert(b, n, 0f, Shade(b));
            var ic = Vert(cc, n, 0f, Shade(cc));
            var id = Vert(d, n, 0f, Shade(d));
            if (Vector3.Dot(Vector3.Cross(b - a, cc - a), n) >= 0)
            {
                Tri(ia, ib, ic);
                Tri(ia, ic, id);
            }
            else
            {
                Tri(ia, ic, ib);
                Tri(ia, id, ic);
            }
        }
    }

    private static ushort Vert(Vector3 p, Vector3 n, float sway, float shade, float tint = Tint)
    {
        var index = V.Count / FloatsPerVertex;
        if (index > ushort.MaxValue)
            throw new InvalidOperationException("foliage meshes have too many vertices for 16-bit indices");
        n = Vector3.Normalize(n);
        V.AddRange([p.X, p.Y, p.Z, n.X, n.Y, n.Z, sway, shade, tint]);
        return (ushort)index;
    }

    private static void Tri(ushort a, ushort b, ushort c) => I.AddRange([a, b, c]);

    /// <summary>A tapered column from the ground up, open at both ends (the canopy hides the top).</summary>
    private static void Column(int sides, float bottom, float top, float height)
    {
        for (var k = 0; k < sides; k++)
        {
            float a0 = k * MathF.Tau / sides, a1 = (k + 1) * MathF.Tau / sides;
            Vector3 d0 = new(MathF.Cos(a0), 0, MathF.Sin(a0)), d1 = new(MathF.Cos(a1), 0, MathF.Sin(a1));
            var b0 = Vert(d0 * bottom, d0, 0f, 0.75f);
            var b1 = Vert(d1 * bottom, d1, 0f, 0.75f);
            var t0 = Vert(d0 * top + new Vector3(0, height, 0), d0, 0f, 1f);
            var t1 = Vert(d1 * top + new Vector3(0, height, 0), d1, 0f, 1f);
            Tri(b0, t0, t1);
            Tri(b0, t1, b1);
        }
    }

    /// <summary>A flat lid on a <see cref="Column"/>.</summary>
    private static void Cap(int sides, float radius, float height)
    {
        var mid = Vert(new Vector3(0, height, 0), Vector3.UnitY, 0f, 1f);
        for (var k = 0; k < sides; k++)
        {
            float a0 = k * MathF.Tau / sides, a1 = (k + 1) * MathF.Tau / sides;
            var e0 = Vert(new Vector3(MathF.Cos(a0) * radius, height, MathF.Sin(a0) * radius), Vector3.UnitY, 0f, 1f);
            var e1 = Vert(new Vector3(MathF.Cos(a1) * radius, height, MathF.Sin(a1) * radius), Vector3.UnitY, 0f, 1f);
            Tri(mid, e0, e1);
        }
    }

    /// <summary>A tapered blade (a quad narrowing to the tip), leaning outwards. Normals lean up, so grass lights softly from any side.</summary>
    private static void Blade(Vector3 root, float angle, float widthBottom, float widthTop, float height, float lean, float tint = Tint, Vector3 tipShift = default)
    {
        var along = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle));
        var facing = new Vector3(-along.Z, 0, along.X);
        var tip = root + facing * lean + new Vector3(0, height, 0) + tipShift;
        var n = facing * 0.35f + Vector3.UnitY;
        var a = Vert(root - along * (widthBottom / 2), n, 0f, 0.55f, tint);
        var b = Vert(root + along * (widthBottom / 2), n, 0f, 0.55f, tint);
        var c = Vert(tip + along * (widthTop / 2), n, 1f, 1.1f, tint);
        var d = Vert(tip - along * (widthTop / 2), n, 1f, 1.1f, tint);
        Tri(a, b, c);
        Tri(a, c, d);
    }

    /// <summary>A frond: a leaf-shaped strip arching out from the root at <paramref name="angle"/>.</summary>
    private static void Frond(float angle, float length, float width, float rise, Vector3 origin = default, float tint = Tint, float swayRoot = 0f)
    {
        var dir = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle));
        var side = new Vector3(-dir.Z, 0, dir.X);
        // Root, two points along the arch, tip; the leaf is widest in the middle.
        Vector3 P(float t) => origin + dir * (length * t) + new Vector3(0, rise * (1 - (1 - t) * (1 - t)) - 0.25f * rise * t * t, 0);
        var n = Vector3.UnitY + dir * 0.3f;
        float Sw(float t) => swayRoot + (1 - swayRoot) * t; // (a spray on a swaying culm sways with it from its root)
        var root = Vert(P(0), n, Sw(0f), 0.6f, tint);
        var l1 = Vert(P(0.35f) - side * width * 0.5f, n, Sw(0.4f), 0.85f, tint);
        var r1 = Vert(P(0.35f) + side * width * 0.5f, n, Sw(0.4f), 0.85f, tint);
        var l2 = Vert(P(0.7f) - side * width * 0.4f, n, Sw(0.75f), 1.0f, tint);
        var r2 = Vert(P(0.7f) + side * width * 0.4f, n, Sw(0.75f), 1.0f, tint);
        var tip = Vert(P(1f), n, 1f, 1.1f, tint);
        Tri(root, r1, l1);
        Tri(l1, r1, r2);
        Tri(l1, r2, l2);
        Tri(l2, r2, tip);
    }

    /// <summary>
    /// A frond like <see cref="Frond"/> with its middle raised into a crease: each half is its own flat faces, so the two
    /// sides of a leaf catch the light differently. Darker at the root (0.4) than the tip (1.15).
    /// </summary>
    private static void CreasedFrond(float angle, float length, float width, float rise, Vector3 origin, float tint)
    {
        var dir = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle));
        var side = new Vector3(-dir.Z, 0, dir.X);
        Vector3 P(float t) => origin + dir * (length * t) + new Vector3(0, rise * (1 - (1 - t) * (1 - t)) - 0.25f * rise * t * t, 0);
        var crease = new Vector3(0, width * 0.18f, 0);
        Vector3 root = P(0), m1 = P(0.35f) + crease, m2 = P(0.7f) + crease * 0.7f, tip = P(1f);
        Vector3 l1 = P(0.35f) - side * width * 0.5f, r1 = P(0.35f) + side * width * 0.5f;
        Vector3 l2 = P(0.7f) - side * width * 0.4f, r2 = P(0.7f) + side * width * 0.4f;
        void Face(Vector3 a, float ta, Vector3 b, float tb, Vector3 c, float tc)
        {
            var n = Vector3.Cross(b - a, c - a);
            if (n.Y < 0)
                n = -n;
            n += dir * 0.15f * n.Length();
            static float Sh(float t) => 0.4f + 0.75f * t;
            Tri(Vert(a, n, ta, Sh(ta), tint), Vert(b, n, tb, Sh(tb), tint), Vert(c, n, tc, Sh(tc), tint));
        }
        Face(root, 0f, m1, 0.4f, l1, 0.4f);
        Face(root, 0f, r1, 0.4f, m1, 0.4f);
        Face(l1, 0.4f, m1, 0.4f, m2, 0.75f);
        Face(l1, 0.4f, m2, 0.75f, l2, 0.75f);
        Face(m1, 0.4f, r1, 0.4f, r2, 0.75f);
        Face(m1, 0.4f, r2, 0.75f, m2, 0.75f);
        Face(l2, 0.75f, m2, 0.75f, tip, 1f);
        Face(m2, 0.75f, r2, 0.75f, tip, 1f);
    }

    /// <summary>A root fin at the foot of a stem: a thin wedge from the stem's side out along the ground (bark coloured).</summary>
    private static void Fin(float angle, float rStem, float reach, float height, float halfWidth)
    {
        var dir = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle));
        var side = new Vector3(-dir.Z, 0, dir.X);
        Vector3 botL = dir * rStem - side * halfWidth, botR = dir * rStem + side * halfWidth;
        var top = dir * (rStem * 0.8f) + new Vector3(0, height, 0);
        var outer = dir * reach - new Vector3(0, 0.004f, 0);
        var nl = -side + dir * 0.2f + Vector3.UnitY * 0.3f;
        var nr = side + dir * 0.2f + Vector3.UnitY * 0.3f;
        Tri(Vert(botL, nl, 0f, 0.6f), Vert(outer, nl, 0f, 0.7f), Vert(top, nl, 0f, 0.9f));
        Tri(Vert(botR, nr, 0f, 0.6f), Vert(top, nr, 0f, 0.9f), Vert(outer, nr, 0f, 0.7f));
    }

    /// <summary>A four-sided wooden limb from <paramref name="a"/> to <paramref name="b"/>, open at both ends (wood tint).</summary>
    private static void Branch(Vector3 a, Vector3 b, float r0, float r1, float swayA, float swayB)
    {
        var axis = Vector3.Normalize(b - a);
        var ex = Vector3.Normalize(Vector3.Cross(MathF.Abs(axis.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX, axis));
        var ez = Vector3.Cross(axis, ex);
        const int sides = 4;
        for (var k = 0; k < sides; k++)
        {
            float a0 = (k + 0.5f) * MathF.Tau / sides, a1 = (k + 1.5f) * MathF.Tau / sides;
            var d0 = ex * MathF.Cos(a0) + ez * MathF.Sin(a0);
            var d1 = ex * MathF.Cos(a1) + ez * MathF.Sin(a1);
            var n = d0 + d1;
            var p0 = Vert(a + d0 * r0, n, swayA, 0.6f, Wood);
            var p1 = Vert(a + d1 * r0, n, swayA, 0.6f, Wood);
            var q0 = Vert(b + d0 * r1, n, swayB, 0.85f, Wood);
            var q1 = Vert(b + d1 * r1, n, swayB, 0.85f, Wood);
            Tri(p0, q0, q1);
            Tri(p0, q1, p1);
        }
    }

    /// <summary>
    /// A faceted lumpy ellipsoid: the corners of <see cref="Blob"/> (pushed in or out by a fixed hash) with every face drawn
    /// flat with its own normal. Each face takes <paramref name="tint"/> give or take a little (never across
    /// <see cref="LeafTint"/>), and on a bloom cluster (tint under it) a share <paramref name="leafy"/> of faces is leaf.
    /// </summary>
    private static void FlatBlob(Vector3 center, Vector3 radii, int subdiv, int seed, float lumpiness, float swayBase, float swayTop,
        float tint, float leafy = 0f)
    {
        var (pts, faces) = Ico(subdiv);
        var pos = new Vector3[pts.Count];
        for (var i = 0; i < pts.Count; i++)
        {
            var bump = 1f + lumpiness * ((Foliage.Hash((uint)(i * 2654435761u) ^ (uint)seed) >> 8) * (2f / 16777216f) - 1f);
            pos[i] = center + pts[i] * radii * bump;
        }
        var f = 0;
        foreach (var (a, b, c) in faces)
        {
            Vector3 pa = pos[a], pb = pos[b], pc = pos[c];
            var n = Vector3.Cross(pb - pa, pc - pa);
            var outward = (pa + pb + pc) / 3f - center;
            if (Vector3.Dot(n, outward) < 0)
                n = -n;
            // Mostly the face's own normal, a little of the way out from the middle: flat faces, but no face turned away.
            n = Vector3.Normalize(n) * 0.8f + Vector3.Normalize(outward / radii) * 0.2f;
            var h = Foliage.Hash((uint)(seed * 977 + f++ * 131));
            var jitter = ((h >> 8) & 0xffff) * (1f / 65536f) - 0.5f;
            var t = tint + 0.16f * jitter;
            t = tint < LeafTint ? MathF.Min(MathF.Max(t, 0f), LeafTint - 0.02f) : MathF.Max(MathF.Min(t, 1f), LeafTint + 0.02f);
            if (tint < LeafTint && (h >> 24) * (1f / 256f) < leafy)
                t = 0.8f;
            Tri(BlobVert(pa, pts[a]), BlobVert(pb, pts[b]), BlobVert(pc, pts[c]));

            ushort BlobVert(Vector3 p, Vector3 u)
            {
                var up = u.Y * 0.5f + 0.5f;
                return Vert(p, n, swayBase + (swayTop - swayBase) * up, 0.62f + 0.48f * up, t);
            }
        }
    }

    /// <summary>
    /// A flat faceted leaf pad: a low dome over a ragged rim (each rim corner dips by its own hash), with a shallow dark
    /// underside. <paramref name="sides"/> corners round; four triangles per corner.
    /// </summary>
    private static void FlatPad(Vector3 c, float rx, float ry, float rz, int sides, int seed, float tint, float sway, float leafy = 0f)
    {
        Span<Vector3> rim = stackalloc Vector3[sides];
        Span<Vector3> mid = stackalloc Vector3[sides];
        for (var k = 0; k < sides; k++)
        {
            var h = Foliage.Hash((uint)(seed * 313 + k * 17));
            var r = 0.86f + 0.24f * ((h >> 8) & 0xff) / 255f;
            var dip = ry * 0.45f * ((h >> 16) & 0xff) / 255f;
            var a = k * MathF.Tau / sides + seed * 0.37f;
            rim[k] = c + new Vector3(MathF.Cos(a) * rx * r, -dip, MathF.Sin(a) * rz * r);
            var am = a + MathF.PI / sides;
            var rm = 0.5f + 0.2f * ((h >> 24) & 0xff) / 255f;
            mid[k] = c + new Vector3(MathF.Cos(am) * rx * rm, ry * (0.55f + 0.2f * (k % 2)), MathF.Sin(am) * rz * rm);
        }
        // The top off the middle by the pad's own hash, so no pad is a neat umbrella of spokes.
        var ht = Foliage.Hash((uint)seed * 2654435761u);
        var top = c + new Vector3(rx * 0.22f * (((ht >> 8) & 0xff) / 127.5f - 1f), ry, rz * 0.22f * (((ht >> 16) & 0xff) / 127.5f - 1f));
        var under = c - new Vector3(0, ry * 0.35f, 0);
        var f = 0;
        void Face(Vector3 a, Vector3 b, Vector3 d, float shade, bool down)
        {
            var n = Vector3.Cross(b - a, d - a);
            if (n.Y < 0 != down)
                n = -n;
            var h = Foliage.Hash((uint)(seed * 977 + f++ * 131));
            var t = tint + 0.16f * (((h >> 8) & 0xffff) * (1f / 65536f) - 0.5f);
            t = tint < LeafTint ? MathF.Min(MathF.Max(t, 0f), LeafTint - 0.02f) : MathF.Max(MathF.Min(t, 1f), LeafTint + 0.02f);
            if (tint < LeafTint && (h >> 24) * (1f / 256f) < leafy)
                t = 0.8f;
            Tri(Vert(a, n, sway, shade, t), Vert(b, n, sway, shade, t), Vert(d, n, sway, shade * 1.05f, t));
        }
        for (var k = 0; k < sides; k++)
        {
            var k1 = (k + 1) % sides;
            Face(mid[k], mid[k1], top, 1.12f, false);
            Face(rim[k], rim[k1], mid[k], 0.92f, false);
            Face(rim[k1], mid[k1], mid[k], 0.98f, false);
            Face(rim[k], under, rim[k1], 0.62f, true);
        }
    }

    /// <summary>A unit icosphere subdivided <paramref name="subdiv"/> times: its corners and faces.</summary>
    private static (List<Vector3> Pts, List<(int, int, int)> Faces) Ico(int subdiv)
    {
        var t = (1f + MathF.Sqrt(5f)) / 2f;
        var pts = new List<Vector3>
        {
            new(-1, t, 0), new(1, t, 0), new(-1, -t, 0), new(1, -t, 0),
            new(0, -1, t), new(0, 1, t), new(0, -1, -t), new(0, 1, -t),
            new(t, 0, -1), new(t, 0, 1), new(-t, 0, -1), new(-t, 0, 1),
        };
        for (var i = 0; i < pts.Count; i++)
            pts[i] = Vector3.Normalize(pts[i]);
        var faces = new List<(int, int, int)>
        {
            (0, 11, 5), (0, 5, 1), (0, 1, 7), (0, 7, 10), (0, 10, 11), (1, 5, 9), (5, 11, 4), (11, 10, 2), (10, 7, 6), (7, 1, 8),
            (3, 9, 4), (3, 4, 2), (3, 2, 6), (3, 6, 8), (3, 8, 9), (4, 9, 5), (2, 4, 11), (6, 2, 10), (8, 6, 7), (9, 8, 1),
        };
        for (var s = 0; s < subdiv; s++)
        {
            var mid = new Dictionary<long, int>();
            int Mid(int a, int b)
            {
                var key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (!mid.TryGetValue(key, out var m))
                {
                    m = pts.Count;
                    pts.Add(Vector3.Normalize(pts[a] + pts[b]));
                    mid[key] = m;
                }
                return m;
            }
            var next = new List<(int, int, int)>();
            foreach (var (a, b, c) in faces)
            {
                int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                next.Add((a, ab, ca));
                next.Add((b, bc, ab));
                next.Add((c, ca, bc));
                next.Add((ab, bc, ca));
            }
            faces = next;
        }
        return (pts, faces);
    }


    /// <summary>
    /// A lumpy ellipsoid (an icosphere, subdivided <paramref name="subdiv"/> times, with each vertex pushed in or out a
    /// little by a fixed hash). Shared vertices keep it watertight; normals are smooth.
    /// </summary>
    private static void Blob(Vector3 center, Vector3 radii, int subdiv, int seed, float lumpiness, float swayBase, float swayTop)
    {
        var (pts, faces) = Ico(subdiv);
        var ids = new ushort[pts.Count];
        for (var i = 0; i < pts.Count; i++)
        {
            var u = pts[i];
            var bump = 1f + lumpiness * ((Foliage.Hash((uint)(i * 2654435761u) ^ (uint)seed) >> 8) * (2f / 16777216f) - 1f);
            var p = center + u * radii * bump;
            // Underside darker (self-shadowed), top brighter; sway grows with height.
            var up = u.Y * 0.5f + 0.5f;
            var n = u / radii; // ellipsoid normal direction
            ids[i] = Vert(p, n, swayBase + (swayTop - swayBase) * up, 0.62f + 0.48f * up);
        }
        foreach (var (a, b, c) in faces)
            Tri(ids[a], ids[b], ids[c]);
    }

    /// <summary>A closed cone from <paramref name="y0"/> (base, radius <paramref name="r"/>) to an apex at <paramref name="y1"/>.</summary>
    private static void Cone(float y0, float y1, float r, int sides, float phase)
    {
        var slope = r / (y1 - y0);
        var apex = new Vector3(0, y1, 0);
        var baseCenter = Vert(new Vector3(0, y0 + (y1 - y0) * 0.15f, 0), -Vector3.UnitY, 0.3f + 0.6f * y0, 0.5f);
        for (var k = 0; k < sides; k++)
        {
            float a0 = (k + phase) * MathF.Tau / sides, a1 = (k + 1 + phase) * MathF.Tau / sides, am = (a0 + a1) / 2;
            var d0 = new Vector3(MathF.Cos(a0), 0, MathF.Sin(a0));
            var d1 = new Vector3(MathF.Cos(a1), 0, MathF.Sin(a1));
            var dm = new Vector3(MathF.Cos(am), 0, MathF.Sin(am));
            // Separate vertices per side: faceted shading reads as layered needles.
            var n = dm + new Vector3(0, slope, 0);
            var b0 = Vert(new Vector3(0, y0, 0) + d0 * r, n, 0.3f + 0.6f * y0, 0.7f);
            var b1 = Vert(new Vector3(0, y0, 0) + d1 * r, n, 0.3f + 0.6f * y0, 0.7f);
            var top = Vert(apex, n, 0.3f + 0.6f * y1, 1.1f);
            Tri(b0, top, b1);
            Tri(b0, b1, baseCenter); // underside, slightly raised so it reads as a dark hollow
        }
    }
}
