using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The low-poly plant meshes the foliage renderer instances, all generated in code into one shared vertex and
/// index buffer. Each <see cref="FoliageType"/> has two levels of detail: [type * 2] is the near mesh, [type * 2 + 1]
/// the cheaper far one. Small plants are modelled at scale 1 (an instance's Scale multiplies them); trees are
/// modelled 1 unit tall, so an instance's Scale is the tree's height in metres. Tree trunks are not part of these
/// meshes: they are solid boxes in the map and drawn with the rest of the boxes.
///
/// Vertex layout (8 floats): position (3), normal (3), sway weight (0 at the root, 1 at the tip; drives the wind)
/// and shade (a baked darkening towards the root, a cheap stand-in for ambient occlusion).
/// </summary>
public static class FoliageMeshes
{
    public const int FloatsPerVertex = 8;
    public const int TypeCount = 26;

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
                Blob(new Vector3(0, 0.45f, 0), new Vector3(0.7f, 0.55f, 0.55f), lod == 0 ? 1 : 0, 37, 0.22f, 0f, 0f);
                if (lod == 0)
                    Blob(new Vector3(0.5f, 0.2f, 0.3f), new Vector3(0.34f, 0.26f, 0.3f), 0, 53, 0.2f, 0f, 0f);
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
                    Blob(new Vector3(0, 0.48f, 0), new Vector3(0.62f, 0.48f, 0.6f), 1, 11, 0.16f, 0f, 1f);
                    Blob(new Vector3(0.32f, 0.34f, 0.18f), new Vector3(0.36f, 0.32f, 0.36f), 1, 23, 0.14f, 0f, 1f);
                }
                else
                    Blob(new Vector3(0.05f, 0.46f, 0.03f), new Vector3(0.7f, 0.48f, 0.66f), 0, 11, 0.1f, 0f, 1f);
                break;

            case FoliageType.Shrub:
                // Fern-like fronds arching out of the ground (near: 7, far: 4).
                var fronds = lod == 0 ? 7 : 4;
                for (var k = 0; k < fronds; k++)
                    Frond(k * MathF.Tau / fronds + 0.4f * (k % 2), 0.75f + 0.12f * (k % 3), lod == 0 ? 0.2f : 0.28f, 0.55f + 0.15f * (k % 2));
                break;

            case FoliageType.Tree:
                // Broadleaf canopy for a tree 1 unit tall (the trunk box reaches 0.62): three overlapping leaf masses.
                if (lod == 0)
                {
                    Blob(new Vector3(0, 0.66f, 0), new Vector3(0.27f, 0.2f, 0.26f), 1, 5, 0.14f, 0.45f, 1f);
                    Blob(new Vector3(0.02f, 0.84f, -0.03f), new Vector3(0.18f, 0.14f, 0.18f), 1, 9, 0.14f, 0.45f, 1f);
                    Blob(new Vector3(0.14f, 0.6f, 0.1f), new Vector3(0.16f, 0.13f, 0.15f), 1, 17, 0.14f, 0.45f, 1f);
                }
                else
                {
                    Blob(new Vector3(0.02f, 0.7f, 0), new Vector3(0.29f, 0.25f, 0.28f), 0, 5, 0.08f, 0.45f, 1f);
                    Blob(new Vector3(0.02f, 0.86f, -0.03f), new Vector3(0.17f, 0.13f, 0.17f), 0, 9, 0.08f, 0.45f, 1f);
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
                Column(lod == 0 ? 7 : 4, 0.03f, 0.014f, 1f);
                break;

            case FoliageType.Birch:
                // A tall, narrow broadleaf for a tree 1 unit tall: a long oval crown high on the stem and two small lobes (far: one oval).
                if (lod == 0)
                {
                    Blob(new Vector3(0, 0.72f, 0), new Vector3(0.17f, 0.26f, 0.16f), 1, 61, 0.18f, 0.45f, 1f);
                    Blob(new Vector3(0.09f, 0.52f, 0.05f), new Vector3(0.11f, 0.12f, 0.1f), 0, 67, 0.16f, 0.4f, 0.8f);
                    Blob(new Vector3(-0.07f, 0.6f, -0.06f), new Vector3(0.1f, 0.12f, 0.1f), 0, 71, 0.16f, 0.4f, 0.8f);
                }
                else
                    Blob(new Vector3(0, 0.7f, 0), new Vector3(0.18f, 0.3f, 0.17f), 0, 61, 0.1f, 0.45f, 1f);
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
                    Blob(new Vector3(0, 0.88f, 0), new Vector3(0.24f, 0.08f, 0.22f), 1, 79, 0.25f, 0.5f, 1f);
                    Blob(new Vector3(0.13f, 0.8f, 0.09f), new Vector3(0.14f, 0.06f, 0.13f), 0, 83, 0.25f, 0.5f, 1f);
                    Blob(new Vector3(-0.12f, 0.83f, -0.08f), new Vector3(0.13f, 0.06f, 0.12f), 0, 89, 0.25f, 0.5f, 1f);
                    Blob(new Vector3(0.02f, 0.97f, -0.02f), new Vector3(0.12f, 0.05f, 0.11f), 0, 97, 0.25f, 0.5f, 1f);
                }
                else
                {
                    Blob(new Vector3(0, 0.87f, 0), new Vector3(0.26f, 0.09f, 0.24f), 0, 79, 0.15f, 0.5f, 1f);
                    Blob(new Vector3(0.02f, 0.96f, -0.02f), new Vector3(0.13f, 0.05f, 0.12f), 0, 97, 0.15f, 0.5f, 1f);
                }
                break;

            case FoliageType.Palm:
                // A crown for a palm 1 unit tall at the top of its long bare stem (the stem reaches 0.9): long fronds arching
                // out and drooping, every other one held higher, round a small knot (near: 10 fronds, far: 5).
                {
                    var palmFronds = lod == 0 ? 10 : 5;
                    var top = new Vector3(0, 0.9f, 0);
                    for (var k = 0; k < palmFronds; k++)
                        Frond(k * MathF.Tau / palmFronds + 0.3f * (k % 2), 0.34f + 0.04f * (k % 3), lod == 0 ? 0.075f : 0.1f, k % 2 == 0 ? -0.11f : -0.03f, top);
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
                Blob(new Vector3(0, 0.18f, 0), new Vector3(0.5f, 0.42f, 0.44f), lod == 0 ? 1 : 0, 107, 0.28f, 0f, 0f);
                if (lod == 0)
                    Blob(new Vector3(0.46f, 0.02f, 0.22f), new Vector3(0.2f, 0.13f, 0.17f), 0, 109, 0.25f, 0f, 0f);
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
                if (lod == 1)
                    Blob(new Vector3(0, 0.66f, 0), new Vector3(0.75f, 0.27f, 0.72f), 0, 5, 0.12f, 0f, 0f);
                break;

            case FoliageType.FarConifer:
                if (lod == 1)
                    Cone(0.2f, 1f, 0.55f, 6, 0.3f);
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

    private static ushort Vert(Vector3 p, Vector3 n, float sway, float shade)
    {
        var index = V.Count / FloatsPerVertex;
        if (index > ushort.MaxValue)
            throw new InvalidOperationException("foliage meshes have too many vertices for 16-bit indices");
        n = Vector3.Normalize(n);
        V.AddRange([p.X, p.Y, p.Z, n.X, n.Y, n.Z, sway, shade]);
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
    private static void Blade(Vector3 root, float angle, float widthBottom, float widthTop, float height, float lean)
    {
        var along = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle));
        var facing = new Vector3(-along.Z, 0, along.X);
        var tip = root + facing * lean + new Vector3(0, height, 0);
        var n = facing * 0.35f + Vector3.UnitY;
        var a = Vert(root - along * (widthBottom / 2), n, 0f, 0.55f);
        var b = Vert(root + along * (widthBottom / 2), n, 0f, 0.55f);
        var c = Vert(tip + along * (widthTop / 2), n, 1f, 1.1f);
        var d = Vert(tip - along * (widthTop / 2), n, 1f, 1.1f);
        Tri(a, b, c);
        Tri(a, c, d);
    }

    /// <summary>A frond: a leaf-shaped strip arching out from the root at <paramref name="angle"/>.</summary>
    private static void Frond(float angle, float length, float width, float rise, Vector3 origin = default)
    {
        var dir = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle));
        var side = new Vector3(-dir.Z, 0, dir.X);
        // Root, two points along the arch, tip; the leaf is widest in the middle.
        Vector3 P(float t) => origin + dir * (length * t) + new Vector3(0, rise * (1 - (1 - t) * (1 - t)) - 0.25f * rise * t * t, 0);
        var n = Vector3.UnitY + dir * 0.3f;
        var root = Vert(P(0), n, 0f, 0.6f);
        var l1 = Vert(P(0.35f) - side * width * 0.5f, n, 0.4f, 0.85f);
        var r1 = Vert(P(0.35f) + side * width * 0.5f, n, 0.4f, 0.85f);
        var l2 = Vert(P(0.7f) - side * width * 0.4f, n, 0.75f, 1.0f);
        var r2 = Vert(P(0.7f) + side * width * 0.4f, n, 0.75f, 1.0f);
        var tip = Vert(P(1f), n, 1f, 1.1f);
        Tri(root, r1, l1);
        Tri(l1, r1, r2);
        Tri(l1, r2, l2);
        Tri(l2, r2, tip);
    }

    /// <summary>
    /// A lumpy ellipsoid (an icosphere, subdivided <paramref name="subdiv"/> times, with each vertex pushed in or out a
    /// little by a fixed hash). Shared vertices keep it watertight; normals are smooth.
    /// </summary>
    private static void Blob(Vector3 center, Vector3 radii, int subdiv, int seed, float lumpiness, float swayBase, float swayTop)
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
