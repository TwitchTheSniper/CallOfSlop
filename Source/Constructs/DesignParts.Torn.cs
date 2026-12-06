using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Torn holes in a Ship Designer ship's skin (damage look brief D, Sean 2026-12-06: /mnt/project-files/damage-look/BRIEFS.md, brief 3). A
/// blast or a big round opens a real hole through the cut system (DesignParts.Cuts.cs: the element's key gains a
/// <see cref="HullHoles.Hole.Torn"/> entry, so the hole is walked through, vents its room, is saved and sent as text like any cut). Only its look
/// differs, and that is drawn only (Sean: deformation is visual, never physical):
/// <list type="bullet">
/// <item>a ragged outline inside the hole's ellipse (the colliders keep the round hole's eight-sided outline);</item>
/// <item>the skin round it scorched toward the edge, with a few dark cracks running out of it (vertex colours on the pieces the cut splits
/// the skin into over a square <see cref="TornScorch"/> times the hole: no extra layer, so nothing z-fights);</item>
/// <item>a rim of torn metal: the edge through the skin's thickness, and petals peeled off the skin's far face along the way the round or
/// blast went (<see cref="HullHoles.Hole.Dir"/>). A shot through a ship holes each skin it crosses with the same direction, so the petals bend
/// in where it went in and out where it came out.</item>
/// </list>
/// Everything is made once per key, when the cut part is made (off any frame); a frame draws it in the body's merged mesh as before.
/// Holes that meet are merged into one bigger torn hole (<see cref="WithTear"/>) rather than <see cref="MaxCuts"/> raised: the key's length
/// (<see cref="ConstructParts.MaxRuntimeName"/>) holds about four entries whatever the count, and a hull hammered in one place should read as
/// one big wound, not a cluster of neat ones.
/// </summary>
public static partial class DesignParts
{
    /// <summary>The scorched square round a torn hole, as a multiple of its half size.</summary>
    public const float TornScorch = 1.9f;

    /// <summary>A torn hole's ragged edge: each corner between this share of the ellipse and the ellipse.</summary>
    public const float TornRagMin = 0.72f;

    /// <summary>The biggest torn hole (half size, m): merging stops growing there.</summary>
    public const float TornMaxHalf = 3f;

    /// <summary>
    /// Two torn holes merge when their middles are nearer than this share of their half sizes added (they overlap), or, when the element
    /// has no room for another, <see cref="FullMeetShare"/> of it; past that a hit on a full element leaves its marks only.
    /// </summary>
    public const float MeetShare = 0.8f, FullMeetShare = 1.6f;

    /// <summary>Petals: their length as a share of the hole's half size, and at most (m), so one never reaches far into a room behind the skin.</summary>
    public const float PetalShare = 0.5f, PetalMax = 0.35f;

    private static readonly Vector3 TornSoot = new(0.045f, 0.04f, 0.035f), TornBare = new(0.36f, 0.35f, 0.33f), TornBurnt = new(0.09f, 0.07f, 0.055f),
        TornEdge = new(0.11f, 0.095f, 0.08f), TornLip = new(0.4f, 0.39f, 0.37f);

    /// <summary>
    /// Soot round a torn hole drawn in its own mesh (vertex colours on the skin's pieces). Off once the hit marks (damage look brief 1,
    /// ConstructHits.cs) draw the soot and streaks over any surface as decals, seamless across facets and elements (Fable's look check,
    /// 2026-12-06): it changes every torn part's mesh, so it is the same on every PC (a constant, never a setting).
    /// </summary>
    public const bool TornMeshSoot = false; // (2026-12-06: off, brief 1's marks on main: a blast's soot from AddBlastHits, a bore's from ConstructBores.Mark)

    /// <summary>How far round a torn hole its mesh is cut, as a multiple of its half size: the soot's square when the mesh draws it, else the hole's own.</summary>
    public static float TornReach => TornMeshSoot ? TornScorch : 1f;

    /// <summary>Holes this wide (half size, m) and over are a blast's or a big round's: broad flaps; smaller ones keep a ring of small petals.</summary>
    public const float FlapHalf = 0.4f;

    /// <summary>The torn edge's drawn width along the shot at most, as a share of the hole's half size (plate thickness, whatever the skin's slant).</summary>
    public const float EdgeShare = 0.12f;

    /// <summary>Are <paramref name="a"/> and <paramref name="b"/> the same design element, cut or not (their keys alike up to <see cref="CutMark"/>)?</summary>
    public static bool SameElement(ConstructPartDef a, ConstructPartDef b)
    {
        if (ReferenceEquals(a, b))
            return true;
        if (!IsDesign(a) || !IsDesign(b))
            return false;
        var x = a.Name.AsSpan();
        var y = b.Name.AsSpan();
        var kx = x[Prefix.Length..].IndexOf(CutMark);
        var ky = y[Prefix.Length..].IndexOf(CutMark);
        return (kx < 0 ? x : x[..(Prefix.Length + kx)]).SequenceEqual(ky < 0 ? y : y[..(Prefix.Length + ky)]);
    }

    /// <summary>A torn hole's dice: from its numbers alone (never <see cref="HashCode"/>, which differs from run to run), so every PC tears it alike.</summary>
    internal static uint TornSeed(in HullHoles.Hole h)
    {
        var x = (uint)h.X * 0x9E3779B1u ^ (uint)h.Y * 0x85EBCA77u ^ (uint)h.Z * 0xC2B2AE3Du ^ (uint)h.W * 0x27D4EB2Fu ^ (uint)(ushort)h.Dx * 0x165667B1u;
        x ^= x >> 15;
        x *= 0x2C1B3C6Du;
        x ^= x >> 12;
        return x | 1u;
    }

    /// <summary>A number 0..1 from the dice and a step.</summary>
    private static float Dice(uint seed, int i)
    {
        var x = seed + (uint)i * 0x9E3779B9u;
        x ^= x >> 16;
        x *= 0x7FEB352Du;
        x ^= x >> 15;
        x *= 0x846CA68Bu;
        x ^= x >> 16;
        return (x & 0xffffff) / 16777216f;
    }

    /// <summary>
    /// The ragged outline: <see cref="RoundHoles.Sides"/> corners on rays of the round outline, each pulled in a random share (a few deep
    /// notches). No cracks in the mesh (Fable's look check, 2026-12-06: cracks are the hit marks' streaks, drawn over any surface; thin
    /// wedges cut in the outline made the fills' pieces cross the hole).
    /// </summary>
    private static List<Vector2> TornOutline(float w, float h, uint seed)
    {
        var n = RoundHoles.Sides(MathF.Max(w, h));
        var o = new List<Vector2>(n);
        for (var i = 0; i < n; i++)
        {
            var r = Dice(seed, i);
            var k = r < 0.18f ? TornRagMin : TornRagMin + (1f - TornRagMin) * (0.35f + 0.65f * Dice(seed, i + 97));
            o.Add(RoundHoles.Corner(w * k, h * k, i, n, false));
        }
        return o;
    }

    /// <summary>The skin's colour at <paramref name="p"/> round a torn hole: sooty at the ragged edge, fading out to the scorch square, darker along a crack.</summary>
    private static uint TornScorchAt(in Cutter t, Vector3 p, uint colour)
    {
        if (colour >> 24 != 0xff)
            return colour; // (glow, animated or glass: left alone)
        var (_, u, v) = t.Local(p);
        var nu = u / MathF.Max(t.W, 1e-4f);
        var nv = v / MathF.Max(t.H, 1e-4f);
        var rn = MathF.Sqrt(nu * nu + nv * nv);
        // The scorch square's edge along this point's ray (in the hole's own units): the soot is gone by there, so no seam shows where the
        // pieces round the square keep the skin's own colour.
        var edge = rn < 1e-4f ? TornScorch : TornScorch * rn / MathF.Max(MathF.Abs(nu), MathF.Abs(nv));
        var k = Math.Clamp(1f - (rn - TornRagMin) / MathF.Max(edge - TornRagMin, 0.05f), 0f, 1f);
        k = 0.88f * k * k;
        var r = (colour & 0xff) / 255f;
        var g = (colour >> 8 & 0xff) / 255f;
        var b = (colour >> 16 & 0xff) / 255f;
        var c = Vector3.Lerp(new Vector3(r, g, b), TornSoot, k);
        return Pack(c);
    }

    /// <summary>
    /// A torn hole's rim, for the surfaces the tunnel meets between <paramref name="dMin"/> and <paramref name="dMax"/> along it: at each
    /// corner of the ragged outline, where the element's own skin actually is there (a ray down the tunnel against its look's triangles, so
    /// a skin the hole crosses on a slant or a curve is edged where it lies, not along a straight sleeve through the whole span), the torn
    /// edge from the near face to the far one (at least <paramref name="minThick"/>), and petals of torn metal peeled off the far face (the
    /// one the round left by) and bent on along the tunnel, splayed out a little. Drawn both sides; never a collider.
    /// </summary>
    private static void TornRim(Look l, in Cutter t, float dMin, float dMax, float minThick, float inset, List<float> pos, List<float> nor, List<uint> col, List<byte>? clad)
    {
        var outline = t.Outline!;
        var n = outline.Count;
        var grow = 1f + inset / MathF.Max(MathF.Min(t.W, t.H), 0.01f);
        var maxEdge = MathF.Max(0.01f, MathF.Min(t.W, t.H) * EdgeShare);
        // The triangles in the tunnel's reach within this span (by bounds), then each corner's near and far face along it.
        var tris = new List<int>(64);
        for (var v0 = 0; v0 + 2 < l.Vertices; v0 += 3)
        {
            if (IsGlass(l.Colour[v0]))
                continue;
            float d0 = float.MaxValue, d1 = float.MinValue, u0 = float.MaxValue, u1 = float.MinValue, w0 = float.MaxValue, w1 = float.MinValue;
            for (var k = 0; k < 3; k++)
            {
                var (dd, uu, vv) = t.Local(new Vector3(l.Pos[(v0 + k) * 3], l.Pos[(v0 + k) * 3 + 1], l.Pos[(v0 + k) * 3 + 2]));
                (d0, d1, u0, u1, w0, w1) = (MathF.Min(d0, dd), MathF.Max(d1, dd), MathF.Min(u0, uu), MathF.Max(u1, uu), MathF.Min(w0, vv), MathF.Max(w1, vv));
            }
            if (d1 >= dMin - 0.02f && d0 <= dMax + 0.02f && u1 >= -t.W * grow && u0 <= t.W * grow && w1 >= -t.H * grow && w0 <= t.H * grow)
                tris.Add(v0);
        }
        Span<float> near = stackalloc float[n];
        Span<float> far = stackalloc float[n];
        for (var i = 0; i < n; i++)
        {
            var c = outline[i] * grow;
            var o = t.O + t.U * c.X + t.V * c.Y;
            float a = float.MaxValue, b = float.MinValue;
            foreach (var v0 in tris)
                if (RayTri(o, t.D, l, v0, out var hit) && hit >= dMin - 0.02f && hit <= dMax + 0.02f)
                    (a, b) = (MathF.Min(a, hit), MathF.Max(b, hit));
            if (a > b)
                (a, b) = (dMin, dMax); // (no face under this corner: the span's)
            near[i] = a;
            far[i] = a + Math.Clamp(b - a, MathF.Min(minThick, maxEdge), maxEdge); // (plate thickness: a skin the shot crosses on a slant isn't smeared long)
        }
        var edge = Pack(TornEdge);
        var lip = Pack(TornLip);
        Span<Vector3> q = stackalloc Vector3[4];
        for (var i = 0; i < n; i++)
        {
            var j = (i + 1) % n;
            var c0 = outline[i] * grow;
            var c1 = outline[j] * grow;
            var mid2 = (c0 + c1) * 0.5f;
            var inward = -(t.U * mid2.X + t.V * mid2.Y);
            var normal = inward.LengthSquared() > 1e-10f ? Vector3.Normalize(inward) : t.D;
            var a0 = t.O + t.U * c0.X + t.V * c0.Y;
            var a1 = t.O + t.U * c1.X + t.V * c1.Y;
            q[0] = a0 + t.D * near[i];
            q[1] = a1 + t.D * near[j];
            q[2] = a1 + t.D * far[j];
            q[3] = a0 + t.D * far[i];
            Quad(q, normal, lip, edge, pos, nor, col, clad, twoSided: false); // (a thin lighter lip where it meets the face the shot came in by)
        }
        if (MathF.Min(t.W, t.H) >= FlapHalf)
        {
            Flaps(t, outline, far, grow, pos, nor, col, clad);
            return;
        }
        // The petals: on about two edges in three, each a tongue from its edge out along the tunnel, narrowing to its tip.
        var reach = MathF.Min(MathF.Min(t.W, t.H) * PetalShare, PetalMax);
        var baseColour = Pack(TornBurnt);
        var tipColour = Pack(TornBare);
        for (var i = 0; i < n; i++)
        {
            if (Dice(t.Seed, 1000 + i) < 0.3f)
                continue;
            var j = (i + 1) % n;
            var c0 = outline[i] * grow;
            var c1 = outline[j] * grow;
            var mid2 = (c0 + c1) * 0.5f;
            var len = reach * (0.35f + 0.65f * Dice(t.Seed, 2000 + i));
            var splay = 1f + 0.12f * Dice(t.Seed, 3000 + i); // (peeled back from the hole's middle as it bends)
            var narrow = 0.3f + 0.3f * Dice(t.Seed, 4000 + i);
            var tip0 = Vector2.Lerp(c0, mid2, narrow) * splay;
            var tip1 = Vector2.Lerp(c1, mid2, narrow) * splay;
            q[0] = t.O + t.U * c0.X + t.V * c0.Y + t.D * far[i];
            q[1] = t.O + t.U * c1.X + t.V * c1.Y + t.D * far[j];
            q[2] = t.O + t.U * tip1.X + t.V * tip1.Y + t.D * (far[j] + len);
            q[3] = t.O + t.U * tip0.X + t.V * tip0.Y + t.D * (far[i] + len * (0.8f + 0.4f * Dice(t.Seed, 5000 + i)));
            var nrm = Vector3.Cross(q[1] - q[0], q[3] - q[0]);
            if (nrm.LengthSquared() < 1e-12f)
                continue;
            Quad(q, Vector3.Normalize(nrm), baseColour, tipColour, pos, nor, col, clad, twoSided: true);
        }
    }

    /// <summary>
    /// A big hole's torn metal (Fable's look check, 2026-12-06): six to eight broad flaps, each over 25-45 degrees of the rim, uneven
    /// (10-35% of the hole's half size long), hinged on the far face and bent 40-80 degrees off the skin along the shot, with bare rim
    /// between some. Bare grey metal on the side away from the shot, burnt on the side that faced it and at the root.
    /// </summary>
    private static void Flaps(in Cutter t, List<Vector2> outline, ReadOnlySpan<float> far, float grow, List<float> pos, List<float> nor, List<uint> col, List<byte>? clad)
    {
        var n = outline.Count;
        var r = MathF.Min(t.W, t.H);
        var flaps = 6 + (int)(Dice(t.Seed, 8000) * 3); // (6 to 8: fewer read sparse, look check 2)
        var burnt = Pack(TornBurnt);
        var bare = Pack(TornBare);
        var root = Pack(Vector3.Lerp(TornBurnt, TornBare, 0.3f));
        var start = Dice(t.Seed, 8001) * MathF.Tau;
        var used = 0f;
        for (var f = 0; f < flaps; f++)
        {
            var span = (25f + 20f * Dice(t.Seed, 8100 + f)) * MathF.PI / 180f;
            var a0 = start + used;
            used += span + (MathF.Tau / flaps - span) * (0.4f + 0.6f * Dice(t.Seed, 8200 + f)); // (a gap of bare rim after it, some wider)
            if (used > MathF.Tau + span * 0.5f)
                break;
            // The rim corners the flap's base runs along: those whose angle lies in [a0, a0 + span].
            int first = -1, count = 0;
            for (var i = 0; i < n; i++)
            {
                var c = outline[i];
                var ang = MathF.Atan2(c.Y / MathF.Max(t.H, 1e-4f), c.X / MathF.Max(t.W, 1e-4f));
                var rel = ((ang - a0) % MathF.Tau + MathF.Tau) % MathF.Tau;
                if (rel > span)
                    continue;
                if (first < 0 || rel < ((MathF.Atan2(outline[first].Y / MathF.Max(t.H, 1e-4f), outline[first].X / MathF.Max(t.W, 1e-4f)) - a0) % MathF.Tau + MathF.Tau) % MathF.Tau)
                    first = i;
                count++;
            }
            if (count < 2)
                continue;
            var len = r * (0.35f - 0.25f * Dice(t.Seed, 8300 + f) * Dice(t.Seed, 8350 + f)); // (10-35% of the radius, most near the top)
            var bend = (40f + 40f * Dice(t.Seed, 8400 + f)) * MathF.PI / 180f;
            // The tip: from the middle of the base, the metal that was in the hole (toward the middle) turned bend degrees down the shot.
            var midC = Vector2.Zero;
            var baseFar = 0f;
            for (var k = 0; k < count; k++)
            {
                midC += outline[(first + k) % n] * grow;
                baseFar += far[(first + k) % n];
            }
            midC /= count;
            baseFar /= count;
            var inward2 = midC.LengthSquared() > 1e-8f ? -Vector2.Normalize(midC) : Vector2.Zero;
            var tip = t.O + t.U * (midC.X + inward2.X * len * MathF.Cos(bend)) + t.V * (midC.Y + inward2.Y * len * MathF.Cos(bend)) + t.D * (baseFar + len * MathF.Sin(bend));
            for (var k = 0; k + 1 < count; k++)
            {
                var c0 = outline[(first + k) % n] * grow;
                var c1 = outline[(first + k + 1) % n] * grow;
                var p0 = t.O + t.U * c0.X + t.V * c0.Y + t.D * far[(first + k) % n];
                var p1 = t.O + t.U * c1.X + t.V * c1.Y + t.D * far[(first + k + 1) % n];
                var nrm = Vector3.Cross(p1 - p0, tip - p0);
                if (nrm.LengthSquared() < 1e-12f)
                    continue;
                nrm = Vector3.Normalize(nrm);
                // (the face toward where the shot came from is burnt, the other bare metal; the root burnt on both)
                var faceShot = Vector3.Dot(nrm, t.D) < 0;
                var front = faceShot ? burnt : bare;
                var back = faceShot ? bare : burnt;
                AddVert(p0, nrm, root, 0, pos, nor, col, clad);
                AddVert(p1, nrm, root, 0, pos, nor, col, clad);
                AddVert(tip, nrm, front, 0, pos, nor, col, clad);
                AddVert(p0, -nrm, root, 0, pos, nor, col, clad);
                AddVert(tip, -nrm, back, 0, pos, nor, col, clad);
                AddVert(p1, -nrm, root, 0, pos, nor, col, clad);
            }
        }
    }

    /// <summary>Where a ray from <paramref name="o"/> along <paramref name="d"/> meets triangle <paramref name="v0"/> of the look (m along it, either side), or false.</summary>
    private static bool RayTri(Vector3 o, Vector3 d, Look l, int v0, out float t)
    {
        t = 0;
        var a = new Vector3(l.Pos[v0 * 3], l.Pos[v0 * 3 + 1], l.Pos[v0 * 3 + 2]);
        var b = new Vector3(l.Pos[v0 * 3 + 3], l.Pos[v0 * 3 + 4], l.Pos[v0 * 3 + 5]);
        var c = new Vector3(l.Pos[v0 * 3 + 6], l.Pos[v0 * 3 + 7], l.Pos[v0 * 3 + 8]);
        var e1 = b - a;
        var e2 = c - a;
        var p = Vector3.Cross(d, e2);
        var det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-9f)
            return false;
        var inv = 1f / det;
        var s = o - a;
        var u = Vector3.Dot(s, p) * inv;
        if (u < 0 || u > 1)
            return false;
        var qv = Vector3.Cross(s, e1);
        var v = Vector3.Dot(d, qv) * inv;
        if (v < 0 || u + v > 1)
            return false;
        t = Vector3.Dot(e2, qv) * inv; // (o lies on the tunnel's mouth plane: t is the depth down it, as Cutter.Local gives it)
        return true;
    }

    /// <summary>A quad q0..q3 as two triangles (and the same facing back, <paramref name="twoSided"/>), its first two corners in <paramref name="near"/>, its last two in <paramref name="far"/>.</summary>
    private static void Quad(ReadOnlySpan<Vector3> q, Vector3 normal, uint near, uint far, List<float> pos, List<float> nor, List<uint> col, List<byte>? clad, bool twoSided)
    {
        AddVert(q[0], normal, near, 0, pos, nor, col, clad);
        AddVert(q[1], normal, near, 0, pos, nor, col, clad);
        AddVert(q[2], normal, far, 0, pos, nor, col, clad);
        AddVert(q[0], normal, near, 0, pos, nor, col, clad);
        AddVert(q[2], normal, far, 0, pos, nor, col, clad);
        AddVert(q[3], normal, far, 0, pos, nor, col, clad);
        if (!twoSided)
            return;
        var back = -normal;
        AddVert(q[0], back, near, 0, pos, nor, col, clad);
        AddVert(q[2], back, far, 0, pos, nor, col, clad);
        AddVert(q[1], back, near, 0, pos, nor, col, clad);
        AddVert(q[0], back, near, 0, pos, nor, col, clad);
        AddVert(q[3], back, far, 0, pos, nor, col, clad);
        AddVert(q[2], back, far, 0, pos, nor, col, clad);
    }

    /// <summary>
    /// <paramref name="d"/> torn by hole <paramref name="h"/> (its own frame, <see cref="HullHoles.Hole.Torn"/>). A torn hole it already has that
    /// meets the new one is merged with it into one that covers both (up to <see cref="TornMaxHalf"/>); so is the nearest torn one when the
    /// element has all its holes or the key would be too long. Other cuts (a socket's, a cutter's) are kept as they are. Null: it can't be torn
    /// (<see cref="LastRefusal"/> says why), and the hit leaves only its marks.
    /// </summary>
    public static ConstructPartDef? WithTear(ConstructPartDef d, HullHoles.Hole h) => WithTear(d, h, out _);

    /// <summary><see cref="WithTear(ConstructPartDef, HullHoles.Hole)"/>, with the torn hole as it went into the key (<paramref name="h"/>, or what it merged into).</summary>
    public static ConstructPartDef? WithTear(ConstructPartDef d, HullHoles.Hole h, out HullHoles.Hole made)
    {
        made = h;
        if (!IsDesign(d))
        {
            LastRefusal = "not a ship design's";
            return null;
        }
        if (ElementOf(d) is not { } e)
        {
            LastRefusal = "its design isn't made here";
            return null;
        }
        if (e.Glass || d.HasGlass || e.Joint != null || e.Fn.Length > 0 || !float.IsNaN(e.LadderTop))
        {
            LastRefusal = "glass, or it moves or works";
            return null;
        }
        if (!TornMeets(d, h))
        {
            LastRefusal = HullHoles.Misses; // (a band beside a hole that the tunnel and its scorch don't reach: said here, not as a REFUSED part)
            return null;
        }
        var cuts = CutsOf(d);
        var name = d.Name;
        var k = name.IndexOf(CutMark, Prefix.Length);
        var head = k < 0 ? name : name[..k];
        // The torn hole to merge with: one that meets it, else (when there's no room for another) the nearest.
        int meet = -1, nearest = -1;
        var best = float.MaxValue;
        for (var i = 0; i < cuts.Length; i++)
        {
            if (!cuts[i].Torn)
                continue;
            var gap = Vector3.Distance(cuts[i].Origin, h.Origin);
            if (gap < best)
                (best, nearest) = (gap, i);
            if (gap < (cuts[i].HalfW + h.HalfW) * MeetShare && meet < 0)
                meet = i;
        }
        var full = cuts.Length >= MaxCuts || KeyLength(head, cuts, -1, h) > ConstructParts.MaxRuntimeName;
        var with = meet >= 0 ? meet : full && nearest >= 0 && best < (cuts[nearest].HalfW + h.HalfW) * FullMeetShare ? nearest : -1;
        if (full && with < 0)
        {
            LastRefusal = "it has all its holes, none near"; // (the hit leaves its marks only: a far hole never swallows the skin between)
            return null;
        }
        var add = with < 0 ? h : Merge(cuts[with], h);
        made = add;
        if (with >= 0 && add.TunnelText == cuts[with].TunnelText)
        {
            LastRefusal = "already torn there";
            return null; // (the new one lies inside the old: nothing changes)
        }
        if (KeyLength(head, cuts, with, add) > ConstructParts.MaxRuntimeName)
        {
            LastRefusal = "the key is too long";
            return null;
        }
        var sb = new System.Text.StringBuilder(head, ConstructParts.MaxRuntimeName);
        var first = true;
        for (var i = 0; i < cuts.Length; i++)
        {
            if (i == with)
                continue;
            sb.Append(first ? CutMark : ';').Append(cuts[i].Text);
            first = false;
        }
        sb.Append(first ? CutMark : ';').Append(add.TunnelText);
        LastRefusal = null;
        var torn = Parse(sb.ToString());
        if (torn == null)
            LastRefusal ??= "the torn part couldn't be made";
        return torn;
    }

    /// <summary>Does torn hole <paramref name="h"/>'s tunnel or scorch square meet any triangle of <paramref name="d"/>'s look (by bounds)?</summary>
    private static bool TornMeets(ConstructPartDef d, in HullHoles.Hole h)
    {
        if (LookOf(d) is not { } l)
            return false;
        var t = new Cutter(h);
        for (var v0 = 0; v0 + 2 < l.Vertices; v0 += 3)
        {
            float d0 = float.MaxValue, d1 = float.MinValue, u0 = float.MaxValue, u1 = float.MinValue, w0 = float.MaxValue, w1 = float.MinValue;
            for (var k = 0; k < 3; k++)
            {
                var (dd, uu, vv) = t.Local(new Vector3(l.Pos[(v0 + k) * 3], l.Pos[(v0 + k) * 3 + 1], l.Pos[(v0 + k) * 3 + 2]));
                (d0, d1, u0, u1, w0, w1) = (MathF.Min(d0, dd), MathF.Max(d1, dd), MathF.Min(u0, uu), MathF.Max(u1, uu), MathF.Min(w0, vv), MathF.Max(w1, vv));
            }
            if (!t.MissesLook(d0, d1, u0, u1, w0, w1))
                return true;
        }
        return false;
    }

    private static int KeyLength(string head, HullHoles.Hole[] cuts, int skip, in HullHoles.Hole add)
    {
        var n = head.Length + 1 + add.TunnelText.Length;
        for (var i = 0; i < cuts.Length; i++)
            if (i != skip)
                n += cuts[i].Text.Length + 1;
        return n;
    }

    /// <summary>One torn hole that covers <paramref name="a"/> and <paramref name="b"/>: their middle weighted by size, wide enough for both, the old one's way and depth kept (its petals stay put).</summary>
    private static HullHoles.Hole Merge(in HullHoles.Hole a, in HullHoles.Hole b)
    {
        var gap = Vector3.Distance(a.Origin, b.Origin);
        if (gap + b.HalfW <= a.HalfW * 1.02f)
            return a; // (inside the old one: nothing changes, and a hole spread to the bands beside it settles)
        if (gap + a.HalfW <= b.HalfW * 1.02f)
            return b with { Torn = true }; // (the old one inside it: the new one as it is)
        var wa = a.HalfW * a.HalfW;
        var wb = b.HalfW * b.HalfW;
        var mid = (a.Origin * wa + b.Origin * wb) / MathF.Max(wa + wb, 1e-6f);
        var reach = MathF.Max(Vector3.Distance(mid, a.Origin) + a.HalfW, Vector3.Distance(mid, b.Origin) + b.HalfW);
        var half = Math.Clamp(MathF.Max(reach * 0.85f, MathF.Max(a.HalfW, b.HalfW)), 0.05f, TornMaxHalf);
        return HullHoles.Hole.Of(mid, a.Dir, a.Up, half, half, MathF.Max(a.Depth, b.Depth)) with { Torn = true };
    }
}
