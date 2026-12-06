using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Design parts, a window's glass as a solid pane (Sean, 2026-12-06: "Windows currently have no collisions. They should have collisions so
/// that you could shoot a window out of a ship"). A window piece's copy is two elements: its glass (the copy's own id, so the air's way out
/// through it, saves and the glass cracks name it as before) and its frame (<see cref="FrameSuffix"/>). The glass collides as thin slabs
/// laid on its panes, kept out of no room or opening (it is what closes its own hole); a round stops on it, cracks it and wears it down
/// (DesignGlassCracks.cs, ConstructWorld.DamagePart), and at nothing left it shatters, leaving the frame round an open hole that vents
/// its room (ShipRooms: the Glass way opens when its part is gone).
/// </summary>
public static partial class DesignParts
{
    /// <summary>The frame's element id after its glass's (a window piece's copy).</summary>
    public const string FrameSuffix = ".frame";

    /// <summary>A hull window's glass's health a square metre of its drawn surface (both faces: about 80 hp a square metre of pane, so a
    /// 1.8 x 1.1 m window takes about seven 25-damage rifle rounds, cracking with each, before it shatters).</summary>
    public const float WindowHpPerM2 = 40f;

    /// <summary>How far a pane's collider stands either side of its glass (m): at least 2 cm through, so a ray or a person never slips past it.</summary>
    private const float PaneSlab = 0.01f;

    /// <summary>The most slabs one window's glass collides as (a glazed window's panes over many skin faces): past it the smallest are left out.</summary>
    private const int MaxPaneSlabs = 24;

    /// <summary>The most panes a window's frame collider is split round (the biggest; ClipHulls splits two levels deeper for each).</summary>
    private const int MaxPaneKeeps = 4;

    /// <summary>
    /// A window piece's glass and frame from its copy's mesh <paramref name="m"/>: <paramref name="glass"/> takes the panes' triangles and
    /// their slabs as its hulls; the frame (returned, or null when it draws nothing but glass) the rest, its hull as any piece's (ClipHulls
    /// keeps it out of the rooms and the opening, so its hole stays open behind the glass).
    /// </summary>
    private static Element? SplitWindow(Element glass, DesignMesh m, bool zup)
    {
        var frame = new Element { Id = glass.Id + FrameSuffix, Kind = "piece", Name = glass.Name, Mesh = new LookBuilder() };
        var framePts = new List<double>();
        for (var t = 0; t < m.Tris; t++)
        {
            if (InLeaf(m, t))
                continue;
            if (m.InPane(t))
                glass.Mesh!.AddTri(m, t, Vector3.One, new Vector3(float.NaN), m.IsGlow(t), anim: m.AnimOf(t), zup: zup);
            else
            {
                frame.Mesh.AddTri(m, t, Vector3.One, new Vector3(float.NaN), m.IsGlow(t), anim: m.AnimOf(t), zup: zup);
                framePts.AddRange(m.P.GetRange(t * 9, 9));
            }
        }
        glass.Area = glass.Mesh!.Area;
        glass.Kg = MathF.Max(0.5f, glass.Area * GlassKgPerM2);
        var panes = new List<KeepOut>();
        glass.Hulls = PaneHulls(m, panes, out glass.BoxMin, out glass.BoxMax);
        if (glass.Hulls.Length == 0)
            Console.WriteLine($"[design] the {glass.Name} {glass.Id}'s glass made no collider (its panes lie flat to nothing): a person can walk through it");
        if (framePts.Count == 0)
            return null;
        frame.Area = frame.Mesh.Area;
        frame.Kg = frame.Area * GlassKgPerM2;
        HullOf(frame, framePts);
        // (its collider kept off its glass as off a walkway's tube: ClipHulls splits it round the panes, so its hull stands round the glass,
        // never over it, and the glass gone leaves the hole open)
        if (panes.Count > 0)
            frame.PassKeeps = panes;
        return frame;
    }

    /// <summary>
    /// The panes of <paramref name="m"/> (its glass triangles) as slabs: triangles that lie in one plane (within 3 cm, their faces within
    /// 11 degrees) make one, its outline the convex hull of their corners on that plane (at most 12 corners), stood <see cref="PaneSlab"/>
    /// out either side. A face of a thick pane that lies inside a bigger slab (a box pane's edges) makes none. The biggest
    /// <see cref="MaxPaneKeeps"/> slabs also go in <paramref name="keeps"/> as boxes on their planes (a little in from their outline, 60 cm
    /// either side), which the frame's collider is kept out of.
    /// </summary>
    private static ConvexHull[] PaneHulls(DesignMesh m, List<KeepOut> keeps, out Vector3 lo, out Vector3 hi)
    {
        (lo, hi) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        var groups = new List<(Vector3 N, float D, List<Vector3> Pts, float Area)>();
        for (var t = 0; t < m.Tris; t++)
        {
            if (!m.InPane(t))
                continue;
            var i = t * 9;
            var a = new Vector3((float)m.P[i], (float)m.P[i + 1], (float)m.P[i + 2]);
            var b = new Vector3((float)m.P[i + 3], (float)m.P[i + 4], (float)m.P[i + 5]);
            var c = new Vector3((float)m.P[i + 6], (float)m.P[i + 7], (float)m.P[i + 8]);
            (lo, hi) = (Vector3.Min(lo, Vector3.Min(a, Vector3.Min(b, c))), Vector3.Max(hi, Vector3.Max(a, Vector3.Max(b, c))));
            var n = Vector3.Cross(b - a, c - a);
            var area = n.Length() * 0.5f;
            if (area < 1e-6f)
                continue;
            n /= 2 * area;
            var g = groups.FindIndex(q => MathF.Abs(Vector3.Dot(q.N, n)) > 0.98f
                && MathF.Abs(Vector3.Dot(a, q.N) - q.D) < 0.03f && MathF.Abs(Vector3.Dot(b, q.N) - q.D) < 0.03f && MathF.Abs(Vector3.Dot(c, q.N) - q.D) < 0.03f);
            if (g < 0)
            {
                groups.Add((n, Vector3.Dot(a, n), [], 0));
                g = groups.Count - 1;
            }
            var gr = groups[g];
            gr.Pts.Add(a);
            gr.Pts.Add(b);
            gr.Pts.Add(c);
            groups[g] = gr with { Area = gr.Area + area };
        }
        groups.Sort((x, y) => y.Area.CompareTo(x.Area));
        var hulls = new List<ConvexHull>();
        Span<Vector3> corners = stackalloc Vector3[24];
        foreach (var (n, d, pts, _) in groups)
        {
            if (hulls.Count >= MaxPaneSlabs)
            {
                Console.WriteLine($"[design] a window's glass lies over more than {MaxPaneSlabs} planes: the smallest are left out of its collider");
                break;
            }
            if (pts.TrueForAll(p => hulls.Exists(h => Inside(h, p, 0.005f))))
                continue; // (a thick pane's edge, or the back of a face already laid)
            // The outline: the corner farthest along each of 12 ways round the plane.
            var u = Vector3.Normalize(MathF.Abs(n.X) < 0.9f ? Vector3.Cross(n, Vector3.UnitX) : Vector3.Cross(n, Vector3.UnitY));
            var v = Vector3.Cross(n, u);
            var k = 0;
            for (var w = 0; w < 12; w++)
            {
                var ang = w * MathF.PI / 6;
                var dir = u * MathF.Cos(ang) + v * MathF.Sin(ang);
                var best = pts[0];
                var at = float.MinValue;
                foreach (var p in pts)
                    if (Vector3.Dot(p, dir) is var s && s > at)
                        (at, best) = (s, p);
                var flat = best - n * (Vector3.Dot(best, n) - d); // (on the plane)
                corners[k++] = flat + n * PaneSlab;
                corners[k++] = flat - n * PaneSlab;
            }
            if (ConvexHull.Of(corners[..k]) is not { } hl)
                continue;
            hulls.Add(hl);
            if (keeps.Count < MaxPaneKeeps)
            {
                float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
                foreach (var p in pts)
                    (u0, u1, v0, v1) = (MathF.Min(u0, Vector3.Dot(p, u)), MathF.Max(u1, Vector3.Dot(p, u)), MathF.Min(v0, Vector3.Dot(p, v)), MathF.Max(v1, Vector3.Dot(p, v)));
                var mid = u * ((u0 + u1) / 2) + v * ((v0 + v1) / 2) + n * d;
                keeps.Add(new KeepOut(mid, u, n, v, new Vector3(MathF.Max(0, (u1 - u0) / 2 - 0.01f), 0.6f, MathF.Max(0, (v1 - v0) / 2 - 0.01f))));
            }
        }
        return [.. hulls];
    }

    /// <summary>Is <paramref name="p"/> inside hull <paramref name="h"/>, or within <paramref name="give"/> of it?</summary>
    private static bool Inside(ConvexHull h, Vector3 p, float give)
    {
        for (var f = 0; f + 1 < h.FaceStart.Length; f++)
            if (Vector3.Dot(h.N[f], p - h.V[h.FaceIdx[h.FaceStart[f]]]) > give)
                return false;
        return true;
    }

    /// <summary>
    /// A room out to the hull's colliders (<paramref name="solids"/>, its shell's boxes, and <paramref name="hulls"/>, the bent cells and hull
    /// shell strips) cut round each glazed pane that opens it, as its look is (<see cref="DesignScene.GlazeCut"/>): a collider that reaches into
    /// the box round a pane's cut (its outline's bounds on its plane, as deep as the lining lies) is split into the pieces outside that box. A
    /// shell over a raked windscreen otherwise stood 10 cm inside its glass, so nobody could reach the glass, nor leave by it once shot out.
    /// </summary>
    private static void CutGlazedColliders(ShipDesign d, Room r, List<ElementBox> solids, List<Vector3[]> hulls)
    {
        if (!r.ToHull || DesignScene.LiningCuts(d, DesignScene.ShellInset + Math.Clamp(r.WallThick, 0, Room.WallThickMax) + DesignScene.LiningUnder) is not { Count: > 0 } cuts)
            return;
        var keeps = new List<KeepOut>(cuts.Count);
        foreach (var c in cuts)
        {
            double a0 = double.MaxValue, a1 = double.MinValue, b0 = double.MaxValue, b1 = double.MinValue;
            foreach (var (a, b) in c.Poly)
                (a0, a1, b0, b1) = (Math.Min(a0, a), Math.Max(a1, a), Math.Min(b0, b), Math.Max(b1, b));
            static Vector3 V(double[] v) => new((float)v[0], (float)v[1], (float)v[2]);
            var (x, z, n) = (V(c.X), V(c.Z), V(c.N));
            var (nIn, nOut) = ((float)-c.Deep, 0.1f); // (as the look's cut: from the lining's depth to a little past the pane's plane)
            var mid = V(c.O) + x * (float)((a0 + a1) / 2) + z * (float)((b0 + b1) / 2) + n * ((nIn + nOut) / 2);
            keeps.Add(new KeepOut(mid, x, n, z, new Vector3((float)(a1 - a0) / 2, (nOut - nIn) / 2, (float)(b1 - b0) / 2)));
        }
        var cutN = 0;
        for (var i = solids.Count - 1; i >= 0; i--)
        {
            var (lo, hi) = (solids[i].Min, solids[i].Max);
            var box = new Vector3[8];
            for (var k = 0; k < 8; k++)
                box[k] = new Vector3((k & 1) == 0 ? lo.X : hi.X, (k & 2) == 0 ? lo.Y : hi.Y, (k & 4) == 0 ? lo.Z : hi.Z);
            if (!keeps.Exists(k => Meets(box, k)))
                continue;
            solids.RemoveAt(i);
            hulls.Add(box); // (cut below as a hull)
        }
        var outList = new List<Vector3[]>(hulls.Count);
        foreach (var h in hulls)
        {
            var pieces = new List<Vector3[]> { h };
            foreach (var k in keeps)
            {
                var next = new List<Vector3[]>(pieces.Count + 4);
                foreach (var pc in pieces)
                {
                    if (!Meets(pc, k))
                    {
                        next.Add(pc);
                        continue;
                    }
                    cutN++;
                    // (its six faces in turn: what lies past each goes, the rest is cut by the next; what is left inside the box goes)
                    var rest = pc;
                    for (var f = 0; f < 6 && rest.Length >= 4; f++)
                    {
                        var (ax, sg) = (f / 2, f % 2 == 0 ? -1f : 1f);
                        var axis = ax == 0 ? k.X : ax == 1 ? k.Y : k.Z;
                        var half = ax == 0 ? k.Half.X : ax == 1 ? k.Half.Y : k.Half.Z;
                        float Out(Vector3 v) => sg * Vector3.Dot(v - k.C, axis) - half; // (> 0: past this face, outside the box)
                        if (ClipPoints(rest, Out) is { Length: >= 4 } past && ConvexHull.Of(past) != null)
                            next.Add(past);
                        rest = ClipPoints(rest, v => -Out(v));
                    }
                }
                pieces = next;
            }
            outList.AddRange(pieces);
        }
        hulls.Clear();
        hulls.AddRange(outList);
        if (cutN > 0)
            Console.WriteLine($"[design] {DesignScene.Name(r)}: {cutN} shell collider(s) cut round its glazed windows' panes");

        // (the convex hull of points cut by f(v) >= 0: the points kept, and where each pair across the plane crosses it)
        static Vector3[] ClipPoints(Vector3[] pts, Func<Vector3, float> f)
        {
            var o = new List<Vector3>(pts.Length + 8);
            for (var i = 0; i < pts.Length; i++)
            {
                var fi = f(pts[i]);
                if (fi >= 0)
                    o.Add(pts[i]);
                for (var j = i + 1; j < pts.Length; j++)
                {
                    var fj = f(pts[j]);
                    if (fi >= 0 != fj >= 0)
                        o.Add(Vector3.Lerp(pts[i], pts[j], fi / (fi - fj)));
                }
            }
            return Thin(o);
        }

        // (repeats dropped, and at most ConvexHull.MaxCorners kept: the farthest along each of the 26 ways and the rest in order)
        static Vector3[] Thin(List<Vector3> pts)
        {
            var o = new List<Vector3>(pts.Count);
            foreach (var p in pts)
                if (!o.Exists(q => Vector3.DistanceSquared(p, q) < 1e-8f))
                    o.Add(p);
            if (o.Count <= ConvexHull.MaxCorners)
                return [.. o];
            var keep = new List<Vector3>(26);
            foreach (var dir in Dirs)
            {
                var best = o[0];
                foreach (var p in o)
                    if (Vector3.Dot(p, dir) > Vector3.Dot(best, dir))
                        best = p;
                if (!keep.Contains(best))
                    keep.Add(best);
            }
            return [.. keep];
        }

        // (does a convex piece reach into the box: separating axes of the box's three ways and the world's three; enough for the cut)
        static bool Meets(Vector3[] pts, KeepOut k)
        {
            ReadOnlySpan<int> axes = [0, 1, 2];
            foreach (var ax in axes)
            {
                var axis = ax == 0 ? k.X : ax == 1 ? k.Y : k.Z;
                var half = ax == 0 ? k.Half.X : ax == 1 ? k.Half.Y : k.Half.Z;
                float lo = float.MaxValue, hi = float.MinValue;
                foreach (var p in pts)
                {
                    var s = Vector3.Dot(p - k.C, axis);
                    (lo, hi) = (MathF.Min(lo, s), MathF.Max(hi, s));
                }
                if (lo >= half - 1e-4f || hi <= -half + 1e-4f)
                    return false;
            }
            return true;
        }
    }
}
