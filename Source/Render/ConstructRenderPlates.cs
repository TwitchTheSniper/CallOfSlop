using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Loose hull plates (docs/sandbox/constructs/damage-look.md, brief 4), drawn with a band's dents (ConstructRenderDents.cs). A plate is
/// one flat facet of the skin between two rings and two of the loft's profile points (the lines the slicer cuts along too): the skin
/// triangles of a band that share edges and face the same way. How hard each was worked is read from the body's kept dents (their hits,
/// by how near), the same on every PC, so nothing more is sent or saved. Stages: bowed (pushed in or out across the plate), hanging
/// crooked (its seams open, swung out on its least hit edge) and gone. Under a plate that hangs or is gone the frames and stringers show
/// (the members along its edges, in the gap behind the skin) with a cable run. Looks only: the plate's collider, the rooms, their air
/// and the light bake are untouched (Sean, 2026-12-06: deformation is visual).
/// </summary>
public static partial class ConstructRender
{
    /// <summary>A plate's worked score (hits, weighed by how near) from which it bows, hangs and goes.</summary>
    public const float PlateBows = 2f, PlateHangs = 4f, PlateGoes = 7f;

    /// <summary>A plate wider than this (half its width, m) only bows: a whole flat side, not a panel that can work loose.</summary>
    public const float PlateMaxHalf = 1.25f;

    /// <summary>The members under the skin: how far in from it they start, how deep and wide they are (m).</summary>
    private const float MemberInset = 0.012f, MemberDepth = 0.04f, MemberWidth = 0.035f;

    private const uint MemberColour = 0xff5e6268u, MemberDark = 0xff3c3f44u, CableColour = 0xff1c6fd0u;

    private sealed class PlateSet
    {
        public int[] Of = []; // each triangle's plate, -1 when it is no skin plate's
        public byte[] Stage = []; // 0 whole, 1 bowed, 2 hanging, 3 gone
        public Vector3[] Normal = [], Centre = [], Push = [];
        public float[] Half = []; // about half its width (m)
        public List<(Vector3 A, Vector3 B)>[] Edges = [];
        public Matrix4x4[] Swing = []; // a hanging plate's turn about its hinge (its seams opened first)

        /// <summary>The band's plates and their stages from the dents (positions on the 0.1 mm grid already).</summary>
        public static PlateSet? Make(float[] pos, float[] nor, uint[] col, int n, HullDent[] dents)
        {
            var tris = n / 3;
            var parent = new int[tris];
            for (var t = 0; t < tris; t++)
                parent[t] = t;
            int Find(int x)
            {
                while (parent[x] != x)
                    x = parent[x] = parent[parent[x]];
                return x;
            }
            static Vector3 V(float[] p, int k) => new(p[k * 3], p[k * 3 + 1], p[k * 3 + 2]);
            static (long, long, long, long, long, long) Key(Vector3 a, Vector3 b)
            {
                var (x, y) = (a.X < b.X || a.X == b.X && (a.Y < b.Y || a.Y == b.Y && a.Z <= b.Z)) ? (a, b) : (b, a);
                return ((long)MathF.Round(x.X * 1e4f), (long)MathF.Round(x.Y * 1e4f), (long)MathF.Round(x.Z * 1e4f),
                    (long)MathF.Round(y.X * 1e4f), (long)MathF.Round(y.Y * 1e4f), (long)MathF.Round(y.Z * 1e4f));
            }
            bool Skin(int t) => col[t * 3] >> 24 == SkinAlpha;
            var edges = new Dictionary<(long, long, long, long, long, long), int>();
            var any = false;
            for (var t = 0; t < tris; t++)
            {
                if (!Skin(t))
                    continue;
                any = true;
                for (var e = 0; e < 3; e++)
                {
                    var k = Key(V(pos, t * 3 + e), V(pos, t * 3 + (e + 1) % 3));
                    if (edges.TryGetValue(k, out var o))
                    {
                        if (Vector3.Dot(V(nor, t * 3), V(nor, o * 3)) > 0.9995f)
                            parent[Find(t)] = Find(o); // (the same facet: one plate)
                    }
                    else
                        edges[k] = t;
                }
            }
            if (!any)
                return null;
            // Number the plates and gather what each needs.
            var id = new Dictionary<int, int>();
            var of = new int[tris];
            for (var t = 0; t < tris; t++)
            {
                of[t] = -1;
                if (!Skin(t))
                    continue;
                var r = Find(t);
                if (!id.TryGetValue(r, out var p))
                    id[r] = p = id.Count;
                of[t] = p;
            }
            var np = id.Count;
            var s = new PlateSet
            {
                Of = of, Stage = new byte[np], Normal = new Vector3[np], Centre = new Vector3[np], Push = new Vector3[np], Half = new float[np],
                Swing = new Matrix4x4[np], Edges = new List<(Vector3, Vector3)>[np],
            };
            var area = new float[np];
            var lo = new Vector3[np];
            var hi = new Vector3[np];
            for (var p = 0; p < np; p++)
                (lo[p], hi[p], s.Edges[p]) = (new Vector3(float.MaxValue), new Vector3(float.MinValue), []);
            for (var t = 0; t < tris; t++)
            {
                var p = of[t];
                if (p < 0)
                    continue;
                var (a, b, c) = (V(pos, t * 3), V(pos, t * 3 + 1), V(pos, t * 3 + 2));
                var w = Vector3.Cross(b - a, c - a).Length();
                s.Centre[p] += (a + b + c) / 3 * w;
                area[p] += w;
                s.Normal[p] = V(nor, t * 3);
                (lo[p], hi[p]) = (Vector3.Min(lo[p], Vector3.Min(a, Vector3.Min(b, c))), Vector3.Max(hi[p], Vector3.Max(a, Vector3.Max(b, c))));
            }
            // Its outline: the edges that no other triangle of the same plate holds.
            var count = new Dictionary<(int, (long, long, long, long, long, long)), int>();
            for (var t = 0; t < tris; t++)
                if (of[t] >= 0)
                    for (var e = 0; e < 3; e++)
                    {
                        var k = (of[t], Key(V(pos, t * 3 + e), V(pos, t * 3 + (e + 1) % 3)));
                        count[k] = count.GetValueOrDefault(k) + 1;
                    }
            for (var t = 0; t < tris; t++)
                if (of[t] >= 0)
                    for (var e = 0; e < 3; e++)
                    {
                        var (ea, eb) = (V(pos, t * 3 + e), V(pos, t * 3 + (e + 1) % 3));
                        if (count[(of[t], Key(ea, eb))] == 1)
                            s.Edges[of[t]].Add((ea, eb));
                    }
            var worked = false;
            for (var p = 0; p < np; p++)
            {
                s.Centre[p] = area[p] > 0 ? s.Centre[p] / area[p] : (lo[p] + hi[p]) * 0.5f;
                var size = hi[p] - lo[p];
                s.Half[p] = MathF.Max(0.05f, (size.X + size.Y + size.Z - MathF.Min(size.X, MathF.Min(size.Y, size.Z))) * 0.25f);
                // How hard it was worked: each dent's hits by how near it is to the plate.
                var score = 0f;
                var push = Vector3.Zero;
                foreach (ref readonly var d in dents.AsSpan())
                {
                    var q = Vector3.Clamp(d.Pos, lo[p], hi[p]);
                    var dist = Vector3.Distance(q, d.Pos);
                    var w = 1f - dist / (d.Radius * 1.2f + 0.1f);
                    if (w <= 0f)
                        continue;
                    score += d.Hits * w;
                    push += d.Dir * (d.Hits * w);
                }
                s.Stage[p] = (byte)(score >= PlateGoes ? 3 : score >= PlateHangs ? 2 : score >= PlateBows ? 1 : 0);
                if (s.Half[p] > PlateMaxHalf && s.Stage[p] > 1)
                    s.Stage[p] = 1; // (a wide flat side, not one panel: it bows, the dents show the rest)
                s.Push[p] = push.LengthSquared() > 1e-8f ? Vector3.Normalize(push) : -s.Normal[p];
                worked |= s.Stage[p] > 0;
                if (s.Stage[p] == 2)
                {
                    // Hung from its least worked edge (the outline point farthest from the dents' pull), swung out 8 to 16 degrees.
                    var pull = Vector3.Zero;
                    var wsum = 0f;
                    foreach (ref readonly var d in dents.AsSpan())
                    {
                        var w = d.Hits / (0.1f + Vector3.Distance(d.Pos, s.Centre[p]));
                        pull += d.Pos * w;
                        wsum += w;
                    }
                    pull = wsum > 0 ? pull / wsum : s.Centre[p];
                    var hinge = s.Centre[p];
                    var far = -1f;
                    foreach (var (ea, eb) in s.Edges[p])
                        foreach (var v in (ReadOnlySpan<Vector3>)[ea, eb])
                            if (Vector3.DistanceSquared(v, pull) > far)
                                (far, hinge) = (Vector3.DistanceSquared(v, pull), v);
                    var nn = s.Normal[p];
                    var arm = s.Centre[p] - hinge;
                    arm -= nn * Vector3.Dot(arm, nn);
                    if (arm.LengthSquared() < 1e-6f)
                        continue;
                    var axis = Vector3.Normalize(Vector3.Cross(nn, arm));
                    var h = (uint)HashCode.Combine((int)(s.Centre[p].X * 100), (int)(s.Centre[p].Y * 100), (int)(s.Centre[p].Z * 100));
                    var angle = (8f + 8f * (h % 1000) / 1000f) * MathF.PI / 180f;
                    var lift = Vector3.Dot(Vector3.Transform(arm, Quaternion.CreateFromAxisAngle(axis, angle)) - arm, nn) >= 0 ? angle : -angle; // (out, away from the hull)
                    // Its seams opened: drawn 1.5 cm in towards its middle, then swung.
                    var shrink = MathF.Max(0.9f, 1f - 0.015f / s.Half[p]);
                    s.Swing[p] = Matrix4x4.CreateTranslation(-s.Centre[p]) * Matrix4x4.CreateScale(shrink) * Matrix4x4.CreateTranslation(s.Centre[p])
                        * Matrix4x4.CreateTranslation(-hinge) * Matrix4x4.CreateFromAxisAngle(axis, lift) * Matrix4x4.CreateTranslation(hinge);
                }
            }
            return worked ? s : null;
        }

        /// <summary>How far point <paramref name="v"/> is from plate <paramref name="p"/>'s outline.</summary>
        public float EdgeDist(int p, Vector3 v)
        {
            var edge = float.MaxValue;
            foreach (var (a, b) in Edges[p])
            {
                var ab = b - a;
                var u = Math.Clamp(Vector3.Dot(v - a, ab) / MathF.Max(ab.LengthSquared(), 1e-12f), 0f, 1f);
                edge = MathF.Min(edge, Vector3.DistanceSquared(a + ab * u, v));
            }
            return MathF.Sqrt(edge);
        }

        /// <summary>How far point <paramref name="v"/> of a bowed plate is pushed: most at its middle, none at its outline.</summary>
        public Vector3 Bow(int p, Vector3 v)
        {
            var t = Math.Clamp(EdgeDist(p, v) / Half[p], 0f, 1f);
            var depth = MathF.Min(0.03f, Half[p] * 0.06f);
            return Push[p] * (depth * MathF.Sin(t * MathF.PI * 0.5f));
        }
    }

    /// <summary>The frames and stringers along a plate's outline, in the gap behind the skin, and a cable run along its longest edge.</summary>
    private static void Members(PlateSet s, int p, Action<Vector3, Vector3, Vector3, uint> tri)
    {
        var n = s.Normal[p];
        var longest = (A: Vector3.Zero, B: Vector3.Zero);
        foreach (var (a, b) in s.Edges[p])
        {
            Bar(a, b, n, MemberInset, MemberDepth, MemberWidth, MemberColour, MemberDark, tri);
            if (Vector3.DistanceSquared(a, b) > Vector3.DistanceSquared(longest.A, longest.B))
                longest = (a, b);
        }
        if (longest.A == longest.B)
            return;
        // The cable: a thin run 9 cm in from the longest edge, towards the plate's middle, held off the skin.
        var e = longest.B - longest.A;
        var side = Vector3.Normalize(Vector3.Cross(n, e));
        if (Vector3.Dot(side, s.Centre[p] - longest.A) < 0)
            side = -side;
        var off = side * 0.09f;
        Bar(longest.A + off, longest.B + off, n, MemberInset + 0.012f, 0.018f, 0.018f, CableColour, CableColour, tri);
    }

    /// <summary>A bar from <paramref name="a"/> to <paramref name="b"/> behind a skin facing <paramref name="n"/>: <paramref name="inset"/> in, <paramref name="depth"/> deep, <paramref name="width"/> wide.</summary>
    private static void Bar(Vector3 a, Vector3 b, Vector3 n, float inset, float depth, float width, uint face, uint dark, Action<Vector3, Vector3, Vector3, uint> tri)
    {
        var e = b - a;
        if (e.LengthSquared() < 1e-6f)
            return;
        var s = Vector3.Normalize(Vector3.Cross(n, e)) * (width * 0.5f);
        var i0 = -n * inset;
        var i1 = -n * (inset + depth);
        Span<Vector3> c = stackalloc Vector3[8];
        c[0] = a + i0 - s; c[1] = a + i0 + s; c[2] = a + i1 + s; c[3] = a + i1 - s;
        c[4] = b + i0 - s; c[5] = b + i0 + s; c[6] = b + i1 + s; c[7] = b + i1 - s;
        void Quad(int q0, int q1, int q2, int q3, uint col, Span<Vector3> v)
        {
            tri(v[q0], v[q1], v[q2], col);
            tri(v[q0], v[q2], v[q3], col);
        }
        Quad(0, 1, 5, 4, face, c); // (the face towards the skin's outside: seen through the gap)
        Quad(1, 2, 6, 5, dark, c);
        Quad(3, 0, 4, 7, dark, c);
        Quad(2, 3, 7, 6, dark, c);
        Quad(0, 3, 2, 1, dark, c);
        Quad(4, 5, 6, 7, dark, c);
    }
}
