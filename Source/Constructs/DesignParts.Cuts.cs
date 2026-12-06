using System.Globalization;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Real holes in a Ship Designer ship's elements (Karl, 2026-11-30: the Spider's cutter takes real cut-outs out of design skin in phase A3;
/// docs/sandbox/design/four-concepts/sections/04-spider-cutter-holes-crawl.md 4.4, step 2). The design and its hash never change: a holed
/// element is a variant key in the design's own namespace, <c>Design (#hash) h0.0.b3|x,y,z,dx,dy,dz,ux,uy,uz,w,h,l;...</c>, its element's id
/// and then each hole as <see cref="HullHoles.Hole.TunnelText"/> in the element's own frame (the format the construct parts' holes use), at most
/// <see cref="MaxCuts"/>. Every peer makes the same part from the key, so saves, the structure patch and blueprints carry it as text, and every
/// reader that asks a part for its element (<see cref="ElementOf"/>) gets the element it was cut from, with its id, kind and jobs, only its
/// look, its colliders and its boxes cut:
/// <list type="bullet">
/// <item>its look: each triangle the tunnel reaches clipped to the six convex pieces round it (before it, past it, and the four sides of the
/// square), and the hole lined with four scorched rim faces through the element's own thickness (a hull band's at least its plate's,
/// <see cref="PlateM"/>), a few millimetres back by kind so two elements' rims never share a plane;</item>
/// <item>its convex hulls (the skin's thin plates): each one the tunnel crosses split into the convex pieces round it;</item>
/// <item>its solid boxes (a room's walls and floor, a door's leaf): each one less the tunnel's bounds, as up to six boxes.</item>
/// </list>
/// Glass is never cut (a cutter shatters it), nor a joint, a seat or anything that works. Made once per key, off any tick (a cutter's holes
/// wait in <see cref="ConstructWorld.HolesWaiting"/>, cut by <see cref="ConstructBores.Step"/> within its budget).
/// </summary>
public static partial class DesignParts
{
    /// <summary>The mark between an element's id and its holes in a part's key.</summary>
    public const char CutMark = '|';

    /// <summary>Holes one element may take (the key holds them all, within <see cref="ConstructParts.MaxRuntimeName"/>).</summary>
    public const int MaxCuts = 4;

    /// <summary>The cut's lining: burnt steel, a little lighter than the opening so the hole reads.</summary>
    private static readonly Vector3 CutRim = new(0.16f, 0.13f, 0.11f);

    public sealed partial class Element
    {
        /// <summary>A copy to cut (the lists and jobs shared: a cut changes only its look, hulls and boxes).</summary>
        internal Element CutCopy() => (Element)MemberwiseClone();
    }

    /// <summary>The element id a design part's key names, without its holes ("h0.0.b3"), or null when it isn't a design part.</summary>
    public static string? ElementIdOf(ConstructPartDef d)
    {
        if (!IsDesign(d) || d.Name.Length <= Prefix.Length + 18)
            return null;
        var id = d.Name.AsSpan(Prefix.Length + 18);
        var k = id.IndexOf(CutMark);
        return (k < 0 ? id : id[..k]).ToString();
    }

    /// <summary>Is this design part one with holes cut in it?</summary>
    public static bool IsCut(ConstructPartDef d) => IsDesign(d) && d.Name.IndexOf(CutMark, Prefix.Length) > 0;

    /// <summary>The holes a design part has been cut with (none for a whole one), in its own frame.</summary>
    public static HullHoles.Hole[] CutsOf(ConstructPartDef d)
    {
        if (!IsDesign(d))
            return [];
        var k = d.Name.IndexOf(CutMark, Prefix.Length);
        return k < 0 ? [] : ParseCuts(d.Name.AsSpan(k + 1)) ?? [];
    }

    private static HullHoles.Hole[]? ParseCuts(ReadOnlySpan<char> list)
    {
        var holes = new List<HullHoles.Hole>(2);
        foreach (var r in list.Split(';'))
        {
            if (holes.Count >= MaxCuts || !HullHoles.Hole.TryParse(list[r].ToString(), out var h) || h.Lined)
                return null;
            holes.Add(h);
        }
        return holes.Count == 0 ? null : [.. holes];
    }

    /// <summary>Why a design part can't be cut, or null when it can.</summary>
    public static string? CutRefusal(ConstructPartDef d)
    {
        if (!IsDesign(d))
            return "not a ship design's";
        if (ElementOf(d) is not { } e)
            return "its design isn't made here";
        if (e.Glass || d.HasGlass)
            return "glass (it shatters)";
        if (e.Joint != null || e.Fn.Length > 0 || !float.IsNaN(e.LadderTop))
            return "it moves or works";
        if (CutsOf(d).Length >= MaxCuts)
            return "cut to pieces already";
        return null;
    }

    /// <summary>The element a design part is made of (a cut one's cut self), or null: for the checks.</summary>
    internal static Element? ElementOfDef(ConstructPartDef d) => ElementOf(d);

    /// <summary>Why <paramref name="d"/> won't take hole <paramref name="h"/> (<see cref="CutRefusal"/>, or its key past <see cref="ConstructParts.MaxRuntimeName"/>), or null; nothing is made.</summary>
    public static string? CutKeyRefusal(ConstructPartDef d, HullHoles.Hole h)
    {
        if (CutRefusal(d) is { } why)
            return why;
        return d.Name.Length + 1 + h.TunnelText.Length > ConstructParts.MaxRuntimeName ? "it has as many holes as its name can hold" : null;
    }

    /// <summary>
    /// <paramref name="d"/> with one more hole <paramref name="h"/> (its own frame), made the first time its key is asked for. Null: it can't
    /// be cut, has all its holes, the hole misses it, or the key would be too long (<see cref="LastRefusal"/> says which).
    /// </summary>
    public static ConstructPartDef? WithCut(ConstructPartDef d, HullHoles.Hole h, bool recut = false)
    {
        var name = d.Name;
        var k = name.IndexOf(CutMark, Prefix.Length);
        if (recut && k > 0 && Array.Exists(CutsOf(d), o => o.SameLine(h)))
        {
            // A socket's cut again at another depth (ModuleCut, as HullHoles.WithHole's recut): the new one takes the old one's place, so the
            // key doesn't fill with entries down one line.
            var keep = Array.FindAll(CutsOf(d), o => !o.SameLine(h));
            name = keep.Length == 0 ? name[..k] : name[..(k + 1)] + string.Join(";", keep.Select(o => o.TunnelText));
            k = keep.Length == 0 ? -1 : k;
            if (Parse(name) is { } back)
                d = back;
        }
        if (CutRefusal(d) is { } why)
        {
            LastRefusal = why;
            return null;
        }
        var key = (k < 0 ? name + CutMark : name + ";") + h.TunnelText;
        if (key.Length > ConstructParts.MaxRuntimeName)
        {
            LastRefusal = "the key is too long";
            return null;
        }
        LastRefusal = null;
        return Parse(key);
    }

    /// <summary>The element a cut key names (Parse, for an id with <see cref="CutMark"/>): the element it was cut from, cut. Null: refused (<see cref="LastRefusal"/>).</summary>
    private static Element? CutVariant(Made made, string hash, string id)
    {
        var k = id.IndexOf(CutMark);
        var baseId = id[..k];
        Element? b = made.ById.TryGetValue(baseId, out var bi) ? made.Elements[bi] : null;
        if (b == null)
        {
            LastRefusal = $"no element \"{baseId}\" in its design";
            return null;
        }
        if (ParseCuts(id.AsSpan(k + 1)) is not { } holes)
        {
            LastRefusal = "its holes don't read";
            return null;
        }
        if (b.Glass || b.Joint != null)
        {
            LastRefusal = "glass or a joint isn't cut";
            return null;
        }
        var e = CutElement(b, holes, out var why);
        if (e == null)
            LastRefusal = why;
        return e;
    }

    /// <summary>Counts for a check: elements cut, triangles clipped and hulls split since the start.</summary>
    public static int CutsMade, CutTrisClipped, CutHullsSplit;
    public static double CutMs;

    /// <summary><paramref name="b"/> with <paramref name="holes"/> taken out of its look, hulls and boxes; null when none of them reaches it.</summary>
    private static Element? CutElement(Element b, HullHoles.Hole[] holes, out string why)
    {
        why = "";
        var clock = System.Diagnostics.Stopwatch.GetTimestamp();
        var look = b.Look;
        var hulls = b.Hulls;
        var boxes = b.Boxes;
        var any = false;
        var inset = b.Kind == "band" ? BandInset(b.Id) : b.AirShell ? 0.009f : 0.012f; // (each kind's rim a hair further back: never two in one plane)
        foreach (var h in holes)
        {
            var t = new Cutter(h);
            if (CutLook(look, t, inset, b.Kind == "band" ? PlateM : 0.02f) is { } l)
                (look, any) = (l, true);
            if (CutHulls(hulls, t) is { } hl)
                (hulls, any) = (hl, true);
            if (boxes != null && CutBoxes(boxes, t) is { } bx)
                (boxes, any) = (bx, true);
        }
        if (!any)
        {
            why = HullHoles.Misses;
            return null;
        }
        if (hulls.Length > ConvexHullsMaxPerElement)
        {
            why = $"over {ConvexHullsMaxPerElement} colliders";
            return null;
        }
        var e = b.CutCopy();
        e.Look = look;
        e.Hulls = hulls;
        e.Boxes = boxes;
        e.NoCollider = b.NoCollider && hulls.Length == 0;
        CutsMade++;
        CutMs += System.Diagnostics.Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
        return e;
    }

    private const int ConvexHullsMaxPerElement = 512;

    /// <summary>
    /// A band's rim inset: 0 or 4 mm by the parity of the numbers in its id (<c>h{hull}.{copy}.b{band}</c>), so the two bands either side of a
    /// seam, or of the centre line between a hull's copies, never line one hole's tunnel in one plane.
    /// </summary>
    private static float BandInset(string id)
    {
        int sum = 0, run = 0;
        foreach (var ch in id)
            if (char.IsAsciiDigit(ch))
                run = run * 10 + (ch - '0');
            else
                (sum, run) = (sum + run, 0);
        return (sum + run) % 2 * 0.004f;
    }

    /// <summary>A hole's tunnel in an element's frame, and the six convex pieces of space round it (each a list of half-spaces: n . p &gt;= c).</summary>
    private readonly struct Cutter
    {
        public readonly Vector3 O, D, U, V;
        public readonly float W, H, L, dO, uO, vO;

        /// <summary>
        /// A round hole (<see cref="HullHoles.Hole.Round"/>): its outline (corners on the ellipse) and the pieces of its square outside it, in
        /// (u, v) round its middle; the look takes <see cref="LookFills"/>, the colliders the eight-sided <see cref="HullFills"/> (an outline round
        /// the ellipse: four corner wedges), so a collider never stands where the hole is seen open. Null for a square hole.
        /// </summary>
        public readonly List<Vector2>? Outline;
        public readonly List<List<Vector2>>? LookFills, HullFills;

        /// <summary>
        /// A torn hole (<see cref="HullHoles.Hole.Torn"/>, DesignParts.Torn.cs): its outline ragged inside the ellipse, and its look cut over a
        /// square <see cref="SW"/> x <see cref="SH"/> (half sizes) wider than the hole, so the skin round it is split into pieces that take the
        /// scorch. <see cref="SW"/>, <see cref="SH"/> are <see cref="W"/>, <see cref="H"/> for any other hole. <see cref="Seed"/>: its own dice,
        /// the same on every PC.
        /// </summary>
        public readonly bool Torn;
        public readonly float SW, SH;
        public readonly uint Seed;

        public Cutter(in HullHoles.Hole h)
        {
            O = h.Origin;
            D = h.Dir;
            V = h.Up;
            U = Vector3.Normalize(Vector3.Cross(V, D));
            W = h.HalfW;
            H = h.HalfH;
            L = h.Depth;
            dO = Vector3.Dot(D, O);
            uO = Vector3.Dot(U, O);
            vO = Vector3.Dot(V, O);
            SW = W;
            SH = H;
            if (h.Torn)
            {
                Torn = true;
                Seed = TornSeed(h);
                SW = W * TornScorch;
                SH = H * TornScorch;
                Outline = TornOutline(W, H, Seed);
                LookFills = new List<List<Vector2>>(Outline.Count);
                RoundHoles.Fills(Outline, new Vector2(-SW, -SH), new Vector2(SW, SH), LookFills);
                var hullLine = new List<Vector2>(8);
                for (var i = 0; i < 8; i++)
                    hullLine.Add(RoundHoles.Corner(W, H, i, 8, true));
                HullFills = new List<List<Vector2>>(4);
                RoundHoles.Fills(hullLine, new Vector2(-W, -H), new Vector2(W, H), HullFills);
                return;
            }
            if (!h.Round)
                return;
            var n = RoundHoles.Sides(MathF.Max(W, H));
            Outline = new List<Vector2>(n);
            for (var i = 0; i < n; i++)
                Outline.Add(RoundHoles.Corner(W, H, i, n, false));
            LookFills = new List<List<Vector2>>(n);
            RoundHoles.Fills(Outline, new Vector2(-W, -H), new Vector2(W, H), LookFills);
            var coarse = new List<Vector2>(8);
            for (var i = 0; i < 8; i++)
                coarse.Add(RoundHoles.Corner(W, H, i, 8, true));
            HullFills = new List<List<Vector2>>(4);
            RoundHoles.Fills(coarse, new Vector2(-W, -H), new Vector2(W, H), HullFills);
        }

        /// <summary>How many pieces of space round it there are: six for a square hole, and a round one's fills (<paramref name="hull"/>: the colliders').</summary>
        public int Pieces(bool hull) => 6 + ((hull ? HullFills : LookFills)?.Count ?? 0);

        /// <summary>The most half-spaces a piece takes.</summary>
        public const int MaxPlanes = 16;

        public (float d, float u, float v) Local(Vector3 p) => (Vector3.Dot(D, p) - dO, Vector3.Dot(U, p) - uO, Vector3.Dot(V, p) - vO);

        /// <summary>Piece <paramref name="k"/>'s half-spaces into <paramref name="into"/>; their count.</summary>
        public int Piece(int k, Span<(Vector3 N, float C)> into, bool hull = false)
        {
            if (k >= 6)
            {
                // A round hole's fill: between its depth's two ends, inside each side of the fill's polygon.
                var f = (hull ? HullFills : LookFills)![k - 6];
                into[0] = (D, dO);
                into[1] = (-D, -(dO + L));
                var m = 2;
                for (var i = 0; i < f.Count && m < MaxPlanes; i++)
                {
                    var e = f[(i + 1) % f.Count] - f[i];
                    var inward = new Vector2(-e.Y, e.X);
                    if (inward.LengthSquared() < 1e-12f)
                        continue;
                    into[m++] = (U * inward.X + V * inward.Y, Vector2.Dot(inward, f[i]) + inward.X * uO + inward.Y * vO);
                }
                return m;
            }
            switch (k)
            {
                case 0:
                    into[0] = (-D, -dO);
                    return 1;
                case 1:
                    into[0] = (D, dO + L);
                    return 1;
            }
            into[0] = (D, dO);
            into[1] = (-D, -(dO + L));
            var (w, ht) = hull ? (W, H) : (SW, SH); // (a torn hole's look is cut over its wider square: the scorch's pieces)
            switch (k)
            {
                case 2:
                    into[2] = (U, uO + w);
                    return 3;
                case 3:
                    into[2] = (-U, -(uO - w));
                    return 3;
            }
            into[2] = (U, uO - w);
            into[3] = (-U, -(uO + w));
            into[4] = k == 4 ? (V, vO + ht) : (-V, -(vO - ht));
            return 5;
        }

        /// <summary>Do points with these local ranges miss the tunnel's box (all on one side of one of its planes)?</summary>
        public bool Misses(float d0, float d1, float u0, float u1, float v0, float v1) =>
            d1 <= 0 || d0 >= L || u1 <= -W || u0 >= W || v1 <= -H || v0 >= H;

        /// <summary><see cref="Misses"/> for the look: a torn hole's wider square (<see cref="SW"/>).</summary>
        public bool MissesLook(float d0, float d1, float u0, float u1, float v0, float v1) =>
            d1 <= 0 || d0 >= L || u1 <= -SW || u0 >= SW || v1 <= -SH || v0 >= SH;

        /// <summary>Its box's corners' bounds.</summary>
        public void Bounds(out Vector3 lo, out Vector3 hi)
        {
            lo = new Vector3(float.MaxValue);
            hi = new Vector3(float.MinValue);
            for (var k = 0; k < 8; k++)
            {
                var p = O + D * ((k & 1) != 0 ? L : 0) + U * ((k & 2) != 0 ? W : -W) + V * ((k & 4) != 0 ? H : -H);
                lo = Vector3.Min(lo, p);
                hi = Vector3.Max(hi, p);
            }
        }
    }

    /// <summary>A convex polygon clipped to n . p &gt;= c (Sutherland-Hodgman), with a value carried along (none: positions only).</summary>
    private static void Clip(List<Vector3> poly, Vector3 n, float c, List<Vector3> scratch)
    {
        scratch.Clear();
        for (var i = 0; i < poly.Count; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % poly.Count];
            var da = Vector3.Dot(n, a) - c;
            var db = Vector3.Dot(n, b) - c;
            if (da >= 0)
                scratch.Add(a);
            if (da >= 0 != db >= 0)
                scratch.Add(a + (b - a) * (da / (da - db)));
        }
        poly.Clear();
        poly.AddRange(scratch);
    }

    /// <summary>Surfaces a tunnel meets nearer than this along it (m) share one rim sleeve; farther apart, the open space between is left bare.</summary>
    private const float RimJoin = 0.3f;

    /// <summary>A hole's rim: faces round its outline from <paramref name="dMin"/> to <paramref name="d1"/> along the tunnel, each facing its middle.</summary>
    private static void Rim(in Cutter t, float dMin, float d1, float inset, uint rimColour, List<float> pos, List<float> nor, List<uint> col, List<byte>? clad)
    {
        var (w, h) = (t.W + inset, t.H + inset);
        if (t.Outline is { } outline)
        {
            // (a round hole's: a face a side of its outline, a hair outside it)
            var on = outline.Count;
            for (var i = 0; i < on; i++)
            {
                var c0 = RoundHoles.Corner(w, h, i, on, false);
                var c1 = RoundHoles.Corner(w, h, i + 1, on, false);
                var mid2 = (c0 + c1) * 0.5f;
                var normal = Vector3.Normalize(-(t.U * mid2.X + t.V * mid2.Y));
                var q00 = t.O + t.U * c0.X + t.V * c0.Y + t.D * dMin;
                var q01 = t.O + t.U * c1.X + t.V * c1.Y + t.D * dMin;
                var q10 = t.O + t.U * c0.X + t.V * c0.Y + t.D * d1;
                var q11 = t.O + t.U * c1.X + t.V * c1.Y + t.D * d1;
                foreach (var p in (ReadOnlySpan<Vector3>)[q00, q01, q11, q00, q11, q10])
                    AddVert(p, normal, rimColour, 0, pos, nor, col, clad);
            }
            return;
        }
        for (var side = 0; side < 4; side++)
        {
            var (axis, across, half, along, normal) = side switch
            {
                0 => (t.U, t.V, w, h, -t.U),
                1 => (-t.U, t.V, w, h, t.U),
                2 => (t.V, t.U, h, w, -t.V),
                _ => (-t.V, t.U, h, w, t.V),
            };
            var mid = t.O + axis * half;
            var p00 = mid - across * along + t.D * dMin;
            var p01 = mid + across * along + t.D * dMin;
            var p10 = mid - across * along + t.D * d1;
            var p11 = mid + across * along + t.D * d1;
            foreach (var p in (ReadOnlySpan<Vector3>)[p00, p01, p11, p00, p11, p10])
                AddVert(p, normal, rimColour, 0, pos, nor, col, clad);
        }
    }

    private static void AddVert(Vector3 p, Vector3 n, uint colour, byte tag, List<float> pos, List<float> nor, List<uint> col, List<byte>? clad)
    {
        pos.Add(p.X);
        pos.Add(p.Y);
        pos.Add(p.Z);
        nor.Add(n.X);
        nor.Add(n.Y);
        nor.Add(n.Z);
        col.Add(colour);
        clad?.Add(tag);
    }

    /// <summary>The look with the tunnel cut out and lined; null when no triangle meets it.</summary>
    private static Look? CutLook(Look l, in Cutter t, float inset, float minThick)
    {
        var n = l.Vertices / 3;
        if (n == 0)
            return null;
        var pos = new List<float>(l.Pos.Length + 256);
        var nor = new List<float>(l.Normal.Length + 256);
        var col = new List<uint>(l.Colour.Length + 96);
        var clad = l.Clad != null ? new List<byte>(l.Clad.Length + 96) : null;
        var poly = new List<Vector3>(12);
        var scratch = new List<Vector3>(12);
        Span<(Vector3 N, float C)> planes = stackalloc (Vector3, float)[Cutter.MaxPlanes];
        var pieces = t.Pieces(false);
        var spans = new List<(float D0, float D1)>(4); // (where the element's surfaces meet the tunnel inside it, along its depth: each lined on its own)
        var cut = false;
        var rimColour = Pack(CutRim);
        for (var tr = 0; tr < n; tr++)
        {
            var v0 = tr * 3;
            var a = new Vector3(l.Pos[v0 * 3], l.Pos[v0 * 3 + 1], l.Pos[v0 * 3 + 2]);
            var b = new Vector3(l.Pos[v0 * 3 + 3], l.Pos[v0 * 3 + 4], l.Pos[v0 * 3 + 5]);
            var c = new Vector3(l.Pos[v0 * 3 + 6], l.Pos[v0 * 3 + 7], l.Pos[v0 * 3 + 8]);
            var (da, ua, va) = t.Local(a);
            var (db, ub, vb) = t.Local(b);
            var (dc, uc, vc) = t.Local(c);
            var glass = IsGlass(l.Colour[v0]);
            if (glass || t.MissesLook(MathF.Min(da, MathF.Min(db, dc)), MathF.Max(da, MathF.Max(db, dc)), MathF.Min(ua, MathF.Min(ub, uc)), MathF.Max(ua, MathF.Max(ub, uc)),
                    MathF.Min(va, MathF.Min(vb, vc)), MathF.Max(va, MathF.Max(vb, vc))))
            {
                for (var k = 0; k < 3; k++)
                    Copy(l, v0 + k, pos, nor, col, clad);
                continue;
            }
            cut = true;
            CutTrisClipped++;
            // The share of the triangle inside the tunnel, along its depth: a room's lining is crossed at its floor and its ceiling (or two
            // walls), and the room between is open, so its rim is two short sleeves, not one through the room (Sean, 2026-12-04: "brown
            // cylinders extending into your ship"). A triangle whose bounds touch the tunnel but which never enters it adds nothing.
            poly.Clear();
            poly.Add(a);
            poly.Add(b);
            poly.Add(c);
            Clip(poly, t.D, t.dO, scratch);
            Clip(poly, -t.D, -(t.dO + t.L), scratch);
            Clip(poly, t.U, t.uO - t.W, scratch);
            Clip(poly, -t.U, -(t.uO + t.W), scratch);
            Clip(poly, t.V, t.vO - t.H, scratch);
            Clip(poly, -t.V, -(t.vO + t.H), scratch);
            if (poly.Count >= 3)
            {
                float s0 = float.MaxValue, s1 = float.MinValue;
                foreach (var p in poly)
                {
                    var dd = Math.Clamp(Vector3.Dot(t.D, p) - t.dO, 0, t.L);
                    (s0, s1) = (MathF.Min(s0, dd), MathF.Max(s1, dd));
                }
                spans.Add((s0, s1));
            }
            var nv = new Vector3(l.Normal[v0 * 3], l.Normal[v0 * 3 + 1], l.Normal[v0 * 3 + 2]);
            var colour = l.Colour[v0];
            var tag = l.Clad?[v0] ?? (byte)0;
            for (var piece = 0; piece < pieces; piece++)
            {
                poly.Clear();
                poly.Add(a);
                poly.Add(b);
                poly.Add(c);
                var np = t.Piece(piece, planes);
                for (var q = 0; q < np && poly.Count >= 3; q++)
                    Clip(poly, planes[q].N, planes[q].C, scratch);
                if (poly.Count < 3)
                    continue;
                var scorch = TornMeshSoot && t.Torn && piece >= 6; // (a torn hole's skin round it: scorched toward the edge, cracks out of it)
                for (var f = 1; f + 1 < poly.Count; f++)
                {
                    var p1 = poly[f];
                    var p2 = poly[f + 1];
                    if (Vector3.Cross(p1 - poly[0], p2 - poly[0]).LengthSquared() < 1e-12f)
                        continue;
                    AddVert(poly[0], nv, scorch ? TornScorchAt(t, poly[0], colour) : colour, tag, pos, nor, col, clad);
                    AddVert(p1, nv, scorch ? TornScorchAt(t, p1, colour) : colour, tag, pos, nor, col, clad);
                    AddVert(p2, nv, scorch ? TornScorchAt(t, p2, colour) : colour, tag, pos, nor, col, clad);
                }
            }
        }
        if (!cut)
            return null;
        // The lining: four faces round the opening through the element's thickness, each facing the tunnel's middle; one sleeve for each
        // run of surfaces the tunnel meets, runs nearer than RimJoin along it joined (a lining's two faces, a panel on it).
        spans.Sort();
        for (var k = 0; k < spans.Count;)
        {
            var (dMin, dMax) = spans[k++];
            while (k < spans.Count && spans[k].D0 <= dMax + RimJoin)
                dMax = MathF.Max(dMax, spans[k++].D1);
            if (t.Torn)
                TornRim(l, t, dMin, dMax, minThick, inset, pos, nor, col, clad);
            else
                Rim(t, dMin, MathF.Max(dMax, dMin + minThick), inset, rimColour, pos, nor, col, clad);
        }
        var o = new Look
        {
            Pos = [.. pos], Normal = [.. nor], Colour = [.. col], Clad = clad != null ? [.. clad] : null, CladFaces = l.CladFaces, SkinFaces = l.SkinFaces,
            Min = new Vector3(float.MaxValue), Max = new Vector3(float.MinValue),
        };
        for (var i = 0; i + 2 < o.Pos.Length; i += 3)
        {
            var v = new Vector3(o.Pos[i], o.Pos[i + 1], o.Pos[i + 2]);
            (o.Min, o.Max) = (Vector3.Min(o.Min, v), Vector3.Max(o.Max, v));
        }
        foreach (var c in o.Colour)
            if (IsGlass(c))
                o.GlassVertices++;
        return o;

        static void Copy(Look l, int v, List<float> pos, List<float> nor, List<uint> col, List<byte>? clad)
        {
            pos.Add(l.Pos[v * 3]);
            pos.Add(l.Pos[v * 3 + 1]);
            pos.Add(l.Pos[v * 3 + 2]);
            nor.Add(l.Normal[v * 3]);
            nor.Add(l.Normal[v * 3 + 1]);
            nor.Add(l.Normal[v * 3 + 2]);
            col.Add(l.Colour[v]);
            clad?.Add(l.Clad![v]);
        }

    }

    private static uint Pack(Vector3 srgb)
    {
        static uint L(float v) => (uint)MathF.Round(Math.Clamp(v, 0, 1) * 255f);
        return L(srgb.X) | L(srgb.Y) << 8 | L(srgb.Z) << 16 | 0xff000000u;
    }

    /// <summary>The hulls with the tunnel taken out of each one it crosses (as its convex pieces round it); null when it crosses none.</summary>
    private static ConvexHull[]? CutHulls(ConvexHull[] hulls, in Cutter t)
    {
        List<ConvexHull>? into = null;
        var poly = new List<Vector3>(12);
        var scratch = new List<Vector3>(12);
        var pts = new List<Vector3>(48);
        Span<(Vector3 N, float C)> planes = stackalloc (Vector3, float)[Cutter.MaxPlanes];
        var pieces = t.Pieces(true);
        for (var i = 0; i < hulls.Length; i++)
        {
            var hl = hulls[i];
            float d0 = float.MaxValue, d1 = float.MinValue, u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
            foreach (var p in hl.V)
            {
                var (d, u, v) = t.Local(p);
                (d0, d1, u0, u1, v0, v1) = (MathF.Min(d0, d), MathF.Max(d1, d), MathF.Min(u0, u), MathF.Max(u1, u), MathF.Min(v0, v), MathF.Max(v1, v));
            }
            if (t.Misses(d0, d1, u0, u1, v0, v1))
            {
                into?.Add(hl);
                continue;
            }
            if (into == null)
            {
                into = new List<ConvexHull>(hulls.Length + 8);
                for (var k = 0; k < i; k++)
                    into.Add(hulls[k]);
            }
            CutHullsSplit++;
            for (var piece = 0; piece < pieces; piece++)
            {
                pts.Clear();
                var np = t.Piece(piece, planes, hull: true);
                for (var f = 0; f + 1 < hl.FaceStart.Length; f++)
                {
                    poly.Clear();
                    for (var k = hl.FaceStart[f]; k < hl.FaceStart[f + 1]; k++)
                        poly.Add(hl.V[hl.FaceIdx[k]]);
                    for (var q = 0; q < np && poly.Count >= 3; q++)
                        Clip(poly, planes[q].N, planes[q].C, scratch);
                    if (poly.Count >= 3)
                        pts.AddRange(poly);
                }
                if (pts.Count >= 4 && ConvexHull.Of(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(pts)) is { } piece2)
                    into.Add(piece2);
            }
        }
        return into?.ToArray();
    }

    /// <summary>The boxes with the tunnel's bounds taken out of each one it reaches (as up to six boxes round it); null when it reaches none.</summary>
    private static List<ElementBox>? CutBoxes(List<ElementBox> boxes, in Cutter t)
    {
        t.Bounds(out var lo, out var hi);
        List<ElementBox>? into = null;
        for (var i = 0; i < boxes.Count; i++)
        {
            var b = boxes[i];
            if (b.Min.X >= hi.X || b.Max.X <= lo.X || b.Min.Y >= hi.Y || b.Max.Y <= lo.Y || b.Min.Z >= hi.Z || b.Max.Z <= lo.Z)
            {
                into?.Add(b);
                continue;
            }
            if (into == null)
            {
                into = new List<ElementBox>(boxes.Count + 8);
                for (var k = 0; k < i; k++)
                    into.Add(boxes[k]);
            }
            var vol = Volume(b.Min, b.Max);
            var hmn = Vector3.Max(lo, b.Min);
            var hmx = Vector3.Min(hi, b.Max);
            // Slabs along x either side, then along y inside x's span, then along z inside both.
            void Add(Vector3 mn, Vector3 mx)
            {
                if (mx.X - mn.X < 0.004f || mx.Y - mn.Y < 0.004f || mx.Z - mn.Z < 0.004f)
                    return;
                into!.Add(new ElementBox(mn, mx, vol > 0 ? b.Kg * Volume(mn, mx) / vol : 0));
            }
            Add(b.Min, new Vector3(hmn.X, b.Max.Y, b.Max.Z));
            Add(new Vector3(hmx.X, b.Min.Y, b.Min.Z), b.Max);
            Add(new Vector3(hmn.X, b.Min.Y, b.Min.Z), new Vector3(hmx.X, hmn.Y, b.Max.Z));
            Add(new Vector3(hmn.X, hmx.Y, b.Min.Z), new Vector3(hmx.X, b.Max.Y, b.Max.Z));
            Add(new Vector3(hmn.X, hmn.Y, b.Min.Z), new Vector3(hmx.X, hmx.Y, hmn.Z));
            Add(new Vector3(hmn.X, hmn.Y, hmx.Z), new Vector3(hmx.X, hmx.Y, b.Max.Z));
        }
        return into;

        static float Volume(Vector3 a, Vector3 b) => MathF.Max(0, b.X - a.X) * MathF.Max(0, b.Y - a.Y) * MathF.Max(0, b.Z - a.Z);
    }

    /// <summary>
    /// The span of an element's look a tunnel crosses, for a cutter choosing its layer: the nearest and furthest depth (m along the tunnel from
    /// its mouth) of the triangles it meets within <paramref name="reach"/>, false when it meets none.
    /// </summary>
    public static bool CutSpan(ConstructPartDef d, in HullHoles.Hole h, out float near, out float far)
    {
        (near, far) = (float.MaxValue, float.MinValue);
        if (LookOf(d) is not { } l)
            return false;
        var t = new Cutter(h);
        var n = l.Vertices / 3;
        for (var tr = 0; tr < n; tr++)
        {
            var v0 = tr * 3;
            float d0 = float.MaxValue, d1 = float.MinValue, u0 = float.MaxValue, u1 = float.MinValue, w0 = float.MaxValue, w1 = float.MinValue;
            for (var k = 0; k < 3; k++)
            {
                var p = new Vector3(l.Pos[(v0 + k) * 3], l.Pos[(v0 + k) * 3 + 1], l.Pos[(v0 + k) * 3 + 2]);
                var (dd, uu, vv) = t.Local(p);
                (d0, d1, u0, u1, w0, w1) = (MathF.Min(d0, dd), MathF.Max(d1, dd), MathF.Min(u0, uu), MathF.Max(u1, uu), MathF.Min(w0, vv), MathF.Max(w1, vv));
            }
            // (only a triangle across the hole's middle: its depth there, so a slanted big facet beside it doesn't stretch the span)
            if (t.Misses(d0, d1, u0, u1, w0, w1))
                continue;
            (near, far) = (MathF.Min(near, Math.Clamp(d0, 0, t.L)), MathF.Max(far, Math.Clamp(d1, 0, t.L)));
        }
        return near <= far;
    }

    /// <summary>A short text of a cut part for a log line.</summary>
    public static string CutShown(ConstructPartDef d) =>
        string.Create(CultureInfo.InvariantCulture, $"{ElementOf(d)?.Name ?? d.Name} ({CutsOf(d).Length} hole{(CutsOf(d).Length == 1 ? "" : "s")}, {LookOf(d)?.Vertices / 3 ?? 0} triangles, {d.Hulls?.Length ?? 0} hulls)");
}
