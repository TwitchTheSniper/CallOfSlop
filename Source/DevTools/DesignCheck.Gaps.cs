using System.Diagnostics;
using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// <c>--design-check NAME|FILE --gaps [--gap-cm N] [--gap-list N] [--gap-trace "X,Y,Z,DX,DY,DZ;..."] [--gap-slice "Z X0 X1 Y0 Y1"] [--gap-doors]</c>: holes and poke-throughs in a design's meshes as the game draws them
/// (each element's look, DesignParts), headless, without the drop or the flight. Three checks, on the triangles alone:
/// <list type="number">
/// <item><b>Leaks.</b> From points inside every room, 64 rays each: a ray that meets nothing at all (no wall, no skin, no glass) left the ship
/// through a hole you could see the sky through.</item>
/// <item><b>Seams.</b> Every open edge of each body's bare skin (HullMeshes: the cuts for windows, sockets, joins' mouths and cutting bodies;
/// cladding left out) is measured to the nearest other mesh that should meet it (a window's frame, a join's arm, a hatch, another body's
/// skin): an edge farther than the gap (default 2 cm) from all of them is a slit.</item>
/// <item><b>Lining.</b> From the same points, 26 chords: one whose first hit is the bare skin went through a hole in the room's lining (a
/// wall cut wider than the socket or window that fills it, a strip left out).</item>
/// <item><b>Poke-through.</b> The same chords: the first thing one meets inside the room's box that belongs outside (a join, armour, an
/// outside piece: a drive's base, a turret's trunk) pokes into the room.</item>
/// </list>
/// Findings are grouped by place (within 0.6 m) and printed with the elements nearest, worst first; each group is a failure.
/// A room point counts only when at least four of its six axis rays meet a room's or a walkway's own shell first (a point of a room's box
/// outside its clipped shell, past the curve of the hull, sees skin on most sides and is left out).
/// </summary>
public static partial class DesignCheck
{
    /// <summary>A triangle soup with an owner per triangle and a BVH over it (flat arrays).</summary>
    internal sealed class TriSet
    {
        public readonly List<Vector3> V = []; // 3 a triangle
        public readonly List<int> Owner = [];
        public readonly List<bool> Glass = [];
        private int[] _order = [];
        private Node[] _nodes = [];
        private int _count;

        private struct Node
        {
            public Vector3 Min, Max;
            public int Left, Right, First, Count; // Count > 0: a leaf, triangles _order[First .. First + Count)
        }

        public int Tris => Owner.Count;

        public void Add(Vector3 a, Vector3 b, Vector3 c, int owner, bool glass)
        {
            if (Vector3.Cross(b - a, c - a).LengthSquared() < 1e-14f)
                return; // (a sliver: nothing to meet)
            V.Add(a); V.Add(b); V.Add(c);
            Owner.Add(owner);
            Glass.Add(glass);
        }

        public Vector3 A(int t) => V[t * 3];
        public Vector3 B(int t) => V[t * 3 + 1];
        public Vector3 C(int t) => V[t * 3 + 2];

        public void Build()
        {
            var n = Tris;
            _order = new int[n];
            var centres = new Vector3[n];
            for (var i = 0; i < n; i++)
                (_order[i], centres[i]) = (i, (V[i * 3] + V[i * 3 + 1] + V[i * 3 + 2]) / 3f);
            _nodes = new Node[Math.Max(1, 2 * n)];
            _count = 0;
            if (n > 0)
                Split(centres, 0, n);
        }

        private int Split(Vector3[] centres, int first, int count)
        {
            var at = _count++;
            var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
            var (cmin, cmax) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
            for (var i = first; i < first + count; i++)
            {
                var t = _order[i];
                for (var k = 0; k < 3; k++)
                    (min, max) = (Vector3.Min(min, V[t * 3 + k]), Vector3.Max(max, V[t * 3 + k]));
                (cmin, cmax) = (Vector3.Min(cmin, centres[t]), Vector3.Max(cmax, centres[t]));
            }
            _nodes[at] = new Node { Min = min, Max = max, First = first, Count = count };
            var size = cmax - cmin;
            var axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
            if (count <= 4 || size[axis] < 1e-6f)
                return at;
            Array.Sort(_order, first, count, Comparer<int>.Create((a, b) => centres[a][axis].CompareTo(centres[b][axis])));
            var half = count / 2;
            var left = Split(centres, first, half);
            var right = Split(centres, first + half, count - half);
            (_nodes[at].Left, _nodes[at].Right, _nodes[at].Count) = (left, right, 0);
            return at;
        }

        /// <summary>The first triangle the ray meets within maxT (dir of unit length), skipping those <paramref name="skip"/> names: its index (t in hitT), or -1.</summary>
        public int Ray(Vector3 o, Vector3 dir, float maxT, out float hitT, Func<int, bool>? skip = null)
        {
            hitT = maxT;
            var best = -1;
            if (_count == 0)
                return -1;
            // (a zero component would give 0 * infinity = NaN in the slab test on a bound the ray's origin lies on, and drop that node)
            static float Inv(float v) => 1f / (MathF.Abs(v) < 1e-9f ? (v < 0 ? -1e-9f : 1e-9f) : v);
            var inv = new Vector3(Inv(dir.X), Inv(dir.Y), Inv(dir.Z));
            Span<int> stack = stackalloc int[256];
            var sp = 0;
            stack[sp++] = 0;
            while (sp > 0)
            {
                var nd = _nodes[stack[--sp]];
                if (!Slab(o, inv, nd.Min, nd.Max, hitT))
                    continue;
                if (nd.Count > 0)
                {
                    for (var i = nd.First; i < nd.First + nd.Count; i++)
                    {
                        var t = _order[i];
                        if (skip != null && skip(t))
                            continue;
                        if (HitTri(o, dir, V[t * 3], V[t * 3 + 1], V[t * 3 + 2], out var tt) && tt > 1e-4f && tt < hitT)
                            (hitT, best) = (tt, t);
                    }
                    continue;
                }
                if (sp + 2 <= stack.Length)
                {
                    stack[sp++] = nd.Left;
                    stack[sp++] = nd.Right;
                }
            }
            return best;
        }

        /// <summary>The nearest triangle within <paramref name="reach"/> of p, skipping those <paramref name="skip"/> names: its index (distance in dist), or -1.</summary>
        public int Near(Vector3 p, float reach, out float dist, Func<int, bool>? skip = null)
        {
            dist = reach;
            var best = -1;
            if (_count == 0)
                return -1;
            Span<int> stack = stackalloc int[256];
            var sp = 0;
            stack[sp++] = 0;
            while (sp > 0)
            {
                var nd = _nodes[stack[--sp]];
                if ((Vector3.Clamp(p, nd.Min, nd.Max) - p).LengthSquared() > dist * dist)
                    continue;
                if (nd.Count > 0)
                {
                    for (var i = nd.First; i < nd.First + nd.Count; i++)
                    {
                        var t = _order[i];
                        if (skip != null && skip(t))
                            continue;
                        var d = (Closest(p, V[t * 3], V[t * 3 + 1], V[t * 3 + 2]) - p).Length();
                        if (d < dist)
                            (dist, best) = (d, t);
                    }
                    continue;
                }
                if (sp + 2 <= stack.Length)
                {
                    stack[sp++] = nd.Left;
                    stack[sp++] = nd.Right;
                }
            }
            return best;
        }

        private static bool Slab(Vector3 o, Vector3 inv, Vector3 min, Vector3 max, float maxT)
        {
            var t0 = (min - o) * inv;
            var t1 = (max - o) * inv;
            var lo = Vector3.Min(t0, t1);
            var hi = Vector3.Max(t0, t1);
            var near = MathF.Max(MathF.Max(lo.X, lo.Y), MathF.Max(lo.Z, 0));
            var far = MathF.Min(MathF.Min(hi.X, hi.Y), MathF.Min(hi.Z, maxT));
            return near <= far;
        }
    }

    /// <summary>Möller-Trumbore, both faces.</summary>
    private static bool HitTri(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c, out float t)
    {
        t = 0;
        var e1 = b - a;
        var e2 = c - a;
        var p = Vector3.Cross(d, e2);
        var det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-12f)
            return false;
        var inv = 1f / det;
        var s = o - a;
        var u = Vector3.Dot(s, p) * inv;
        if (u < 0 || u > 1)
            return false;
        var q = Vector3.Cross(s, e1);
        var v = Vector3.Dot(d, q) * inv;
        if (v < 0 || u + v > 1)
            return false;
        t = Vector3.Dot(e2, q) * inv;
        return true;
    }

    /// <summary>The closest point to p on triangle abc (Ericson, Real-Time Collision Detection 5.1.5).</summary>
    private static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var ab = b - a;
        var ac = c - a;
        var ap = p - a;
        float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0) return a;
        var bp = p - b;
        float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3) return b;
        var vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 / (d1 - d3));
        var cp = p - c;
        float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6) return c;
        var vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 / (d2 - d6));
        var va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) return b + (c - b) * ((d4 - d3) / (d4 - d3 + (d5 - d6)));
        var den = 1f / (va + vb + vc);
        return a + ab * (vb * den) + ac * (vc * den);
    }

    /// <summary>One finding: what kind, where, how bad (m), and a line about it.</summary>
    private readonly record struct GapHit(string Check, Vector3 At, float Size, string What);

    /// <summary>What an element is to the checks: a room's or walkway's own shell, something that belongs inside, or something that belongs outside.</summary>
    private enum Side { Room, Inside, Outside }

    private static Side SideOf(DesignParts.Element e)
    {
        switch (e.Kind)
        {
            case "floor":
                return Side.Room;
            case "band" or "join" or "armour" or "nozzle" or "gear" or "turret":
                return Side.Outside;
            case "piece":
                var k = e.Name;
                if (DesignFurnishings.Is(k) || DesignSeats.IsSeat(k) || k == DesignLightBars.Room || DesignSwitchPieces.Is(k) || k == DesignArmour.Console)
                    return Side.Inside;
                if (k is "Hull window" or "Room glass" || PieceKinds.Find(k) is { Socket: not null })
                    return Side.Inside; // (a socket's frame, sleeve and glass reach in to its room's wall: the seam check measures them)
                return Side.Outside;
            default:
                return Side.Inside; // doors, ladders, lifts, lights, logic
        }
    }

    /// <summary>The gap check (see the class): prints its findings and adds a failure per group. Returns the groups found.</summary>
    /// <summary>Does the line from <paramref name="a"/> to <paramref name="b"/> pass through one of the modules' bores (sampled every 10 cm)?</summary>
    private static bool ThroughBore(List<DesignScene.Void> bores, Vector3 a, Vector3 b)
    {
        if (bores.Count == 0)
            return false;
        var n = Math.Max(2, (int)((b - a).Length() / 0.1f));
        for (var k = 0; k <= n; k++)
        {
            var q = Vector3.Lerp(a, b, k / (float)n);
            foreach (var v in bores)
                if (v.Holds([q.X, q.Y, q.Z]))
                    return true;
        }
        return false;
    }

    private static int Gaps(Run run, ShipDesign d, IReadOnlyList<DesignParts.Element> els)
    {
        var bores = DesignScene.Bores(d);
        var skinHoles = DesignScene.SkinHoles(d);
        var t0 = Stopwatch.GetTimestamp();
        var gapAt = run.Args.ToList().IndexOf("--gap-cm");
        var gap = gapAt >= 0 && gapAt + 1 < run.Args.Length && float.TryParse(run.Args[gapAt + 1], System.Globalization.CultureInfo.InvariantCulture, out var gcm) ? gcm / 100f : 0.02f;
        var listAt = run.Args.ToList().IndexOf("--gap-list");
        var list = listAt >= 0 && listAt + 1 < run.Args.Length && int.TryParse(run.Args[listAt + 1], out var ln) ? ln : 25;

        // Every element's look, in the ship's frame, as the renderer places it (Origin, then Rot).
        var all = new TriSet();
        var sides = els.Select(SideOf).ToArray();
        for (var ei = 0; ei < els.Count; ei++)
        {
            var e = els[ei];
            var l = e.Look;
            var q = Rot24.Quat(e.Rot);
            for (var v = 0; v + 2 < l.Vertices; v += 3)
            {
                Vector3 P(int k) => e.Origin + Vector3.Transform(new Vector3(l.Pos[k * 3], l.Pos[k * 3 + 1], l.Pos[k * 3 + 2]), q);
                var glass = v < l.Colour.Length && DesignParts.IsGlass(l.Colour[v]);
                all.Add(P(v), P(v + 1), P(v + 2), ei, glass);
            }
        }
        all.Build();
        var (lo, hi) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var v in all.V)
            (lo, hi) = (Vector3.Min(lo, v), Vector3.Max(hi, v));
        var reach = (hi - lo).Length() + 1;
        Console.WriteLine($"[gaps] {all.Tris} triangles from {els.Count} elements, BVH in {Ms(t0):0} ms; a seam's gap over {gap * 100:0.#} cm counts");

        var hits = new List<GapHit>();
        var sliceAt = run.Args.ToList().IndexOf("--gap-slice");
        if (sliceAt >= 0 && sliceAt + 1 < run.Args.Length)
        {
            // --gap-slice "Z X0 X1 Y0 Y1": the triangles crossing the plane z = Z inside that window, as segments (a seam looked into)
            var a = run.Args[sliceAt + 1].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            for (var t = 0; t < all.Tris; t++)
            {
                var pts = new List<Vector3>();
                var vs = new[] { all.A(t), all.B(t), all.C(t) };
                for (var k = 0; k < 3; k++)
                {
                    var (u, w) = (vs[k], vs[(k + 1) % 3]);
                    if ((u.Z - a[0]) * (w.Z - a[0]) < 0)
                        pts.Add(Vector3.Lerp(u, w, (a[0] - u.Z) / (w.Z - u.Z)));
                }
                if (pts.Count == 2 && pts.Any(q => q.X >= a[1] && q.X <= a[2] && q.Y >= a[3] && q.Y <= a[4]))
                    Console.WriteLine($"[gaps] slice {els[all.Owner[t]].Id}: ({pts[0].X:0.0000}, {pts[0].Y:0.0000}) - ({pts[1].X:0.0000}, {pts[1].Y:0.0000})");
            }
        }
        // --gap-trace "X,Y,Z,DX,DY,DZ;...": what each ray meets first, and what lies along it, every 5 cm, within 10 cm of it (a finding looked into).
        var traceAt = run.Args.ToList().IndexOf("--gap-trace");
        foreach (var one in traceAt >= 0 && traceAt + 1 < run.Args.Length ? run.Args[traceAt + 1].Split(';', StringSplitOptions.RemoveEmptyEntries) : [])
        {
            var nums = one.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var (o, dv) = (new Vector3(nums[0], nums[1], nums[2]), Vector3.Normalize(new Vector3(nums[3], nums[4], nums[5])));
            var firstHit = all.Ray(o, dv, reach, out var ft);
            Console.WriteLine($"[gaps] trace from {F(o)} along {F(dv)}: first hit {(firstHit < 0 ? "none" : $"{els[all.Owner[firstHit]].Name} ({els[all.Owner[firstHit]].Id}) at {ft:0.00} m, its triangle {F(all.A(firstHit))} {F(all.B(firstHit))} {F(all.C(firstHit))}")}");
            var lastE = -2;
            for (var tt = 0f; tt < 8; tt += 0.05f)
            {
                var q = o + dv * tt;
                var ti = all.Near(q, 0.1f, out var dd);
                var en = ti < 0 ? -1 : all.Owner[ti];
                if (en != lastE)
                    Console.WriteLine($"[gaps]   {tt:0.00} m {F(q)}: {(en < 0 ? "nothing within 10 cm" : $"{els[en].Name} ({els[en].Id}) {dd * 100:0.0} cm")}");
                lastE = en;
            }
        }
        // --gap-doors: each room's doorways as its shell takes them ([x, y, z, half, top, type, ...]: DesignClad.DoorAt).
        if (run.Has("--gap-doors"))
        {
            var scene = DesignScene.Run(d);
            foreach (var r in d.Rooms)
                foreach (var q in DesignScene.DoorsOf(d, r, scene.Doors))
                    Console.WriteLine($"[gaps] door of {DesignScene.Name(r)} (room{r.Id}): [{string.Join(", ", q.Select(v => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)))}]");
        }
        // ---- Room points: a grid in each room's outer box, kept where a room's own shell is round it.
        var dirs = Sphere(64);
        var chords = new List<Vector3>();
        for (var x = -1; x <= 1; x++)
            for (var y = -1; y <= 1; y++)
                for (var z = -1; z <= 1; z++)
                    if (x != 0 || y != 0 || z != 0)
                        chords.Add(Vector3.Normalize(Vector3.Normalize(new Vector3(x, y, z)) + new Vector3(0.031f, 0.017f, 0.023f))); // (tilted off the axes: a ray along a grid line slips through the seam where a wall meets a floor)
        var axes = new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ };
        int points = 0, tried = 0, rays = 0;
        for (var ri = 0; ri < d.Rooms.Count; ri++)
        {
            var r = d.Rooms[ri];
            var b = DesignScene.Outer(d, r);
            var bmin = new Vector3((float)b[0], (float)b[2], (float)b[4]);
            var bmax = new Vector3((float)b[1], (float)b[3], (float)b[5]);
            var size = bmax - bmin;
            if (size.X < 0.4f || size.Y < 0.4f || size.Z < 0.4f)
                continue;
            var name = $"{DesignScene.Name(r)} (deck {r.Deck + 1})";
            var step = 0.75f;
            while ((size.X / step + 1) * (size.Y / step + 1) * (size.Z / step + 1) > 400)
                step *= 1.25f;
            var inset = MathF.Min(0.3f, MathF.Min(size.X, MathF.Min(size.Y, size.Z)) * 0.3f);
            var inLo = bmin + new Vector3(inset);
            var inHi = bmax - new Vector3(inset);
            var mine = 0;
            for (var px = inLo.X; px <= inHi.X + 1e-4f; px += Math.Max(step, 1e-3f))
                for (var py = inLo.Y; py <= inHi.Y + 1e-4f; py += Math.Max(step, 1e-3f))
                    for (var pz = inLo.Z; pz <= inHi.Z + 1e-4f; pz += Math.Max(step, 1e-3f))
                    {
                        var p = new Vector3(px, py, pz) + Jitter(px, py, pz); // (off the grid by up to 3 cm, for the same reason)
                        tried++;
                        if (all.Near(p, 0.12f, out _) >= 0)
                            continue; // (in or against something: a piece, a wall)
                        var own = 0;
                        foreach (var a in axes)
                            if (all.Ray(p, a, reach, out _) is var t and >= 0 && sides[all.Owner[t]] == Side.Room)
                                own++;
                        if (own < 4)
                            continue;
                        points++;
                        mine++;
                        // Leaks: a ray that meets nothing at all.
                        foreach (var dir in dirs)
                        {
                            rays++;
                            if (all.Ray(p, dir, reach, out _) >= 0)
                                continue;
                            var exit = ExitOf(p, dir, bmin, bmax);
                            if (ThroughBore(bores, p, exit + dir) || ThroughBore(skinHoles, p, exit + dir))
                                continue; // (out down a module's bore and through the skin's hole under its socket: its module and the socket's plate, game parts, close it)
                            hits.Add(new GapHit("leak", exit, 1, $"{name}: a ray from {F(p)} along {F(dir)} meets nothing; it leaves the room's box at {F(exit)}{NearNames(all, els, exit, 0.6f)}"));
                        }
                        // Poke-through: the first thing a chord meets, inside the room's box, belongs outside.
                        foreach (var dir in chords)
                        {
                            rays++;
                            if (all.Ray(p, dir, reach, out var ht) is not (var t and >= 0) || sides[all.Owner[t]] != Side.Outside)
                                continue;
                            var at = p + dir * ht;
                            var e = els[all.Owner[t]];
                            if (e.Kind == "band")
                            {
                                if (ThroughBore(bores, p, at))
                                    continue; // (down a module's bore: its module fills it, framed where it goes through the lining, DesignScene.Bores)
                                // The bare skin seen from inside a room: a hole in its lining (a wall cut wider than what fills it, a strip left out).
                                hits.Add(new GapHit("lining", at, 1, $"{name}: the bare skin ({e.Name}) is seen from {F(p)} along {F(dir)}, at {F(at)}, {ht:0.0} m off{NearNames(all, els, at, 0.8f, t2 => els[all.Owner[t2]].Kind == "band")}"));
                                continue;
                            }
                            var depth = InsideBy(at, bmin, bmax);
                            if (depth < 0.02f)
                                continue;
                            hits.Add(new GapHit("poke", at, depth, $"{name}: {e.Name} ({e.Id}, {e.Kind}) is the first thing seen from {F(p)} along {F(dir)}, at {F(at)}, {depth * 100:0} cm inside the room's box"));
                        }
                    }
            Console.WriteLine(mine == 0 ? $"[gaps]   {name}: no point inside its shell to look from (box {F(bmin)} .. {F(bmax)})" : $"[gaps]   {name}: {mine} points, box {F(bmin)} .. {F(bmax)}");
        }
        Console.WriteLine($"[gaps] rooms: {points} points inside of {tried} tried, {rays} rays, {Ms(t0):0} ms so far");

        // ---- Seams: each body copy's bare skin and end caps, their open edges against everything else.
        var seamEdges = 0;
        var covered = 0; // (edges off from everything but with no line through: under a collar or a frame)
        for (var hi2 = 0; hi2 < d.Hulls.Count; hi2++)
        {
            var h = d.Hulls[hi2];
            if (h.Ring.Count < 2)
                continue;
            for (var copy = 0; copy < h.Copies; copy++)
            {
                var (skin, fore, aft, _, _, _) = DesignScene.HullMeshes(d, h, copy);
                var own = new TriSet();
                foreach (var m in new[] { skin, fore, aft })
                    for (var tr = 0; tr < m.Tris; tr++)
                    {
                        Vector3 P(int k) => new((float)m.P[tr * 9 + k * 3], (float)m.P[tr * 9 + k * 3 + 1], (float)m.P[tr * 9 + k * 3 + 2]);
                        own.Add(P(0), P(1), P(2), 0, false);
                    }
                own.Build();
                // Edges used once (welded at 0.5 mm) are open.
                var count = new Dictionary<(long, long), (int N, int Tri, int K)>();
                (long, long, long) Key(Vector3 v) => ((long)MathF.Round(v.X * 2000), (long)MathF.Round(v.Y * 2000), (long)MathF.Round(v.Z * 2000));
                long Pack((long X, long Y, long Z) k) => (k.X & 0x1fffff) | (k.Y & 0x1fffff) << 21 | (k.Z & 0x1fffff) << 42;
                for (var t = 0; t < own.Tris; t++)
                    for (var k = 0; k < 3; k++)
                    {
                        var (ka, kb) = (Pack(Key(own.V[t * 3 + k])), Pack(Key(own.V[t * 3 + (k + 1) % 3])));
                        var key = ka < kb ? (ka, kb) : (kb, ka);
                        count[key] = count.TryGetValue(key, out var c) ? (c.N + 1, c.Tri, c.K) : (1, t, k);
                    }
                var bodyName = $"{h.Name}{(h.Copies > 1 ? copy == 0 ? " (right)" : " (left)" : "")}";
                foreach (var (_, c) in count)
                {
                    if (c.N != 1)
                        continue;
                    var a = own.V[c.Tri * 3 + c.K];
                    var bb = own.V[c.Tri * 3 + (c.K + 1) % 3];
                    var len = (bb - a).Length();
                    if (len < 0.005f)
                        continue;
                    // A T-junction or a split cell: the edge lies on another triangle of the same skin.
                    var inner = true;
                    foreach (var f in new[] { 0.25f, 0.5f, 0.75f })
                        if (own.Near(Vector3.Lerp(a, bb, f), 0.002f, out _, t => t == c.Tri) < 0)
                        {
                            inner = false;
                            break;
                        }
                    if (inner)
                        continue;
                    seamEdges++;
                    // Its samples (each 10 cm), each against everything but this copy's own bands' skin (other bodies' skins count: a cutting body
                    // meets the cut). A sample farther than the gap from all of them is looked through: from a point 3 cm into the hole, is there a
                    // line from something (the ship's inside) through it to the sky? A collar or a frame that stands off the cut but covers it
                    // leaves no such line, and isn't a fault.
                    var tri = c.Tri;
                    var third = own.V[tri * 3 + (c.K + 2) % 3];
                    var along = Vector3.Normalize(bb - a);
                    var off = third - a - along * Vector3.Dot(third - a, along);
                    var into = off.LengthSquared() > 1e-12f ? -Vector3.Normalize(off) : Vector3.Zero; // (in the triangle's plane, away from it: into the hole)
                    float worst = 0;
                    var worstAt = a;
                    var seen = "";
                    var n = Math.Max(1, (int)MathF.Ceiling(len / 0.1f));
                    for (var s = 0; s <= n; s++)
                    {
                        var at = Vector3.Lerp(a, bb, s / (float)n);
                        if (own.Near(at, 0.002f, out _, t => t == tri) >= 0)
                            continue; // (this stretch of the edge lies on the skin's next cell: a T-junction)
                        all.Near(at, 0.3f, out var dist, t => IsOwnBand(els[all.Owner[t]], hi2, copy));
                        if (dist <= gap)
                            continue;
                        if (seen.Length == 0 && SeeThrough(all, at + into * 0.03f, dirs, reach) is { } line)
                            (seen, worstAt) = (line, at);
                        worst = Math.Max(worst, dist);
                    }
                    if (seen.Length > 0 && skinHoles.Any(v => v.Holds([worstAt.X, worstAt.Y, worstAt.Z])))
                        (seen, worst) = ("", 0); // (the skin's hole under a socket's plate: the plate, a game part, laps it: DesignScene.SkinBore)
                    if (seen.Length > 0)
                        hits.Add(new GapHit("seam", worstAt, worst, $"{bodyName}: an open skin edge {len * 100:0} cm long at {F(worstAt)}, {(worst >= 0.299f ? "30+" : (worst * 100).ToString("0.0"))} cm from anything, {seen}{NearNames(all, els, worstAt, 1.2f, t => IsOwnBand(els[all.Owner[t]], hi2, copy))}"));
                    else if (worst > gap)
                        covered++;
                }
            }
        }
        Console.WriteLine($"[gaps] seams: {seamEdges} open skin edges measured, {covered} off from everything but covered; {Ms(t0):0} ms in all");

        // ---- Grouped by place and printed, worst first.
        var groups = 0;
        foreach (var kind in new[] { "leak", "seam", "lining", "poke" })
        {
            var mine = hits.Where(x => x.Check == kind).OrderByDescending(x => x.Size).ToList();
            var clusters = new List<(GapHit Head, int N)>();
            foreach (var x in mine)
            {
                var i = clusters.FindIndex(c => (c.Head.At - x.At).Length() < 0.6f);
                if (i >= 0)
                    clusters[i] = (clusters[i].Head, clusters[i].N + 1);
                else
                    clusters.Add((x, 1));
            }
            var label = kind switch { "leak" => "leaks (rays out to the sky)", "seam" => "seams (open skin edges nothing meets)", "lining" => "lining (bare skin seen from inside a room)", _ => "poke-through (outside things seen inside rooms)" };
            Console.WriteLine($"[gaps] {label}: {clusters.Count} place(s), {mine.Count} finding(s)");
            foreach (var (head, n) in clusters.Take(list))
                Console.WriteLine($"[gaps]   {head.What}{(n > 1 ? $" (+{n - 1} more within 0.6 m)" : "")}");
            if (clusters.Count > list)
                Console.WriteLine($"[gaps]   ... {clusters.Count - list} more place(s) (--gap-list N)");
            groups += clusters.Count;
            for (var k = 0; k < clusters.Count; k++)
                run.Fails++;
        }
        Console.WriteLine(groups == 0 ? $"[gaps] clean, {Ms(t0):0} ms" : $"[gaps] {groups} place(s) found, {Ms(t0):0} ms");
        return groups;
    }

    /// <summary>A line through p from something to the sky: a direction whose ray meets nothing while its opposite meets something; or null.</summary>
    private static string? SeeThrough(TriSet all, Vector3 p, Vector3[] dirs, float reach)
    {
        foreach (var d in dirs)
            if (all.Ray(p, d, reach, out _) < 0 && all.Ray(p, -d, reach, out var bt) >= 0)
                return $"seen through to the sky along {F(d)} (from {bt:0.0} m behind)";
        return null;
    }

    private static bool IsOwnBand(DesignParts.Element e, int hull, int copy) => e.Kind == "band" && e.Id.StartsWith($"h{hull}.{copy}.b", StringComparison.Ordinal);

    /// <summary>The names of the elements within <paramref name="r"/> of p, nearest first (up to three).</summary>
    private static string NearNames(TriSet all, IReadOnlyList<DesignParts.Element> els, Vector3 p, float r, Func<int, bool>? skip = null)
    {
        var found = new List<(float D, int E)>();
        var seen = new HashSet<int>();
        for (var k = 0; k < 3; k++)
        {
            if (all.Near(p, r, out var dist, t => seen.Contains(all.Owner[t]) || skip?.Invoke(t) == true) is not (var t and >= 0))
                break;
            seen.Add(all.Owner[t]);
            found.Add((dist, all.Owner[t]));
        }
        return found.Count == 0 ? "; nothing within " + r.ToString("0.0") + " m" : "; near " + string.Join(", ", found.Select(f => $"{els[f.E].Name} ({els[f.E].Id}) {f.D * 100:0} cm"));
    }

    private static Vector3 Jitter(float x, float y, float z)
    {
        var h = unchecked((uint)(int)MathF.Round(x * 100) * 73856093u ^ (uint)(int)MathF.Round(y * 100) * 19349663u ^ (uint)(int)MathF.Round(z * 100) * 83492791u); // (the same each run)
        h ^= h >> 13;
        h *= 0x5bd1e995u;
        return new Vector3((h & 255) / 255f - 0.5f, (h >> 8 & 255) / 255f - 0.5f, (h >> 16 & 255) / 255f - 0.5f) * 0.06f;
    }

    private static Vector3 ExitOf(Vector3 p, Vector3 dir, Vector3 min, Vector3 max)
    {
        var t = float.MaxValue;
        for (var k = 0; k < 3; k++)
            if (MathF.Abs(dir[k]) > 1e-6f)
                t = MathF.Min(t, ((dir[k] > 0 ? max[k] : min[k]) - p[k]) / dir[k]);
        return p + dir * MathF.Max(0, t);
    }

    private static float InsideBy(Vector3 p, Vector3 min, Vector3 max) =>
        MathF.Min(MathF.Min(MathF.Min(p.X - min.X, max.X - p.X), MathF.Min(p.Y - min.Y, max.Y - p.Y)), MathF.Min(p.Z - min.Z, max.Z - p.Z));

    internal static Vector3[] Sphere(int n)
    {
        var o = new Vector3[n];
        var g = MathF.PI * (3 - MathF.Sqrt(5));
        for (var i = 0; i < n; i++)
        {
            var y = 1 - (i + 0.5f) * 2 / n;
            var rr = MathF.Sqrt(1 - y * y);
            o[i] = Vector3.Normalize(new Vector3(MathF.Cos(g * i) * rr, y, MathF.Sin(g * i) * rr) + new Vector3(1e-4f, 2e-4f, 3e-4f));
        }
        return o;
    }

    private static string F(Vector3 v) => FormattableString.Invariant($"({v.X:0.00}, {v.Y:0.00}, {v.Z:0.00})");
}
