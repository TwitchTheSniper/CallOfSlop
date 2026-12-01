using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Rivers (Tangle terrain, Sean 2026-12-01: full rivers and lakes). A <c>river</c> feature is a course from its source
/// (<c>lat</c>, <c>lon</c>) either through the <c>path</c> points given or, without them, traced down the ground the
/// features before it make (steepest way down within a turn of the heading, from <c>bearing</c>) until it meets a sea's
/// water or runs <c>length</c> m. Its water level is the ground along the course less <c>drop</c>, kept as the running
/// lowest from the source (falling at least <c>fall</c> m a km), so the water never climbs: where the ground falls fast
/// the level falls with it (rapids, and falls over cliffs) and where the ground rises the bed is cut through (a gorge).
/// The ground in the channel is the water's top (sloped water, drawn by the water shader like a sea's), the banks shelve
/// out over <c>bank</c> m, and the channel widens from <c>width</c> at the source to <c>mouth</c> at its end. A course
/// that starts in a lake (a sea feature before it) leaves at the lake's level, and one that ends in a sea meets it level.
/// Each river keeps its segments in bins over the cube's faces, so a height asks only the few segments near it.
/// </summary>
public sealed partial class Planetoid
{
    /// <summary>A river's course, levels and bins, worked out once when the features are placed.</summary>
    private sealed class RiverData
    {
        public double[] P = []; // per vertex: unit direction x, y, z
        public double[] W = []; // per vertex: the water's level
        public double[] Half = []; // per vertex: half the channel's width
        public double[] Depth = []; // per vertex: the water's depth in the middle of the channel
        public double[] Grad = []; // per vertex: how fast the level falls there (metres a metre, over the next segment)
        public bool[] Lake = []; // per vertex: on a lake's or a sea's water already (the river leaves it be)
        public double Bank, Reach, Length, Dug, Rough, Forest, Silt, MaxDepth;
        public int Falls, Rapids;
        public RiverBins Near = null!, Wide = null!; // segments binned for the banks' reach, and for the forest's
    }

    /// <summary>A river's segments in cells over the cube's faces (each in the cell of its middle on every face that sees it).</summary>
    private sealed class RiverBins
    {
        public double CellU, Lo, Limit;
        public int Grid;
        public int[] Start = [], Segs = [];
    }

    /// <summary>The longest a river may run (metres): its bound below the ground counts its fall over this.</summary>
    private const double MaxRiverLength = 60000;

    /// <summary>A river's segments (metres along the course).</summary>
    private const double RiverStep = 30;

    /// <summary>How far a river's banks reach past its water's widest half (metres), from its numbers.</summary>
    private static double RiverAcross(TerrainFeature f) =>
        Math.Max(f.Num("mouth", f.Num("width", 10) * 2.5), f.Num("width", 10)) * 0.5 * (1 + Math.Clamp(f.Num("rough", 0.3), 0, 0.8)) + RiverBank(f) * MaxBankSpread * 1.05 + 4;

    private static double RiverBank(TerrainFeature f) => Math.Max(f.Num("bank", f.Num("width", 10) * 1.5 + 10), 2);

    /// <summary>How far from its source a river can reach: its path's farthest point, or its traced length.</summary>
    private double RiverReach(TerrainFeature f)
    {
        double lat0 = f.Num("lat", 0) * Math.PI / 180, lon0 = f.Num("lon", 0) * Math.PI / 180;
        double far;
        if (f.Get("path") is double[][] pts && pts.Length > 0)
        {
            far = 0;
            foreach (var q in pts)
            {
                double lat = q[0] * Math.PI / 180, lon = q[1] * Math.PI / 180;
                var c = Math.Sin(lat0) * Math.Sin(lat) + Math.Cos(lat0) * Math.Cos(lat) * Math.Cos(lon - lon0);
                far = Math.Max(far, Math.Acos(Math.Clamp(c, -1, 1)) * Radius);
            }
            far += f.Num("wander", f.Num("width", 10) * 1.5 + 8) * 1.6 + 50 + f.Num("length", 0) + f.Num("bends", 0) * 1.5;
        }
        else
            far = f.Num("length", 20000);
        return far + RiverAcross(f) + 2;
    }

    /// <summary>Works out a river's course, levels and bins from the ground the features before it make.</summary>
    private void BuildRiver(Placed[] list, int k)
    {
        var p = list[k];
        var f = p.F;
        var r = new RiverData();
        double width = f.Num("width", 10), mouth = Math.Max(f.Num("mouth", width * 2.5), width);
        double depth = f.Num("depth", 1 + width * 0.08), drop = f.Num("drop", 2.5), fall = f.Num("fall", 0.5) / 1000;
        r.Bank = RiverBank(f);
        r.Rough = Math.Clamp(f.Num("rough", 0.3), 0, 0.8);
        r.Forest = Math.Max(f.Num("forest", 150), 0);
        r.Silt = Math.Clamp(f.Num("silt", 0.35), 0, 1);
        var seed = (int)f.Num("seed", 1);

        // The course: the points given (run the way that digs the less, as a level rift floor's, then traced on from its
        // lower end if it has a length), or traced down the ground from the source.
        List<(double X, double Y, double Z)> course;
        if (f.Get("path") is double[][] { Length: > 0 } given)
        {
            course = [(p.Dx, p.Dy, p.Dz)];
            foreach (var q in given)
                course.Add(LatLonDir(q[0], q[1]));
            course = Resample(course, RiverStep);
            if (course.Count >= 2)
            {
                var g = new double[course.Count];
                var wet = new bool[course.Count];
                for (var i = 0; i < g.Length; i++)
                {
                    g[i] = HeightOver(list, k, course[i]);
                    wet[i] = WaterBefore(list, k, course[i], g[i]) >= 0;
                }
                Level(g, wet, 0, 1, drop, fall * RiverStep, out var fwd);
                Level(g, wet, g.Length - 1, -1, drop, fall * RiverStep, out var bwd);
                if (bwd < fwd)
                    course.Reverse();
                if (f.Has("length"))
                {
                    var (ax, ay, az) = course[^2];
                    var (bx, by, bz) = course[^1];
                    course.AddRange(TraceRiver(list, k, bx, by, bz, bx - ax, by - ay, bz - az, Math.Min(f.Num("length", 0), MaxRiverLength), f).Skip(1));
                }
            }
        }
        else
        {
            var b = f.Num("bearing", 0) * Math.PI / 180;
            course = TraceRiver(list, k, p.Dx, p.Dy, p.Dz, p.Ex * Math.Sin(b) + p.Nx * Math.Cos(b), p.Ey * Math.Sin(b) + p.Ny * Math.Cos(b),
                p.Ez * Math.Sin(b) + p.Nz * Math.Cos(b), Math.Min(f.Num("length", 20000), MaxRiverLength), f);
        }
        course = Resample(course, RiverStep);
        course = Smooth(course, 4);
        if (f.Num("bends", 0) > 0) // (wide loops on the flat, before the small wander)
            course = Resample(Bends(list, k, course, f.Num("bends", 0), Math.Max(f.Num("bendLength", f.Num("bends", 0) * 5), 60), Math.Clamp(f.Num("zigzag", 0), 0, 1), seed), RiverStep);
        course = Meander(course, f.Num("wander", width * 1.5 + 8), Math.Max(f.Num("meander", width * 14 + 120), 30), seed);
        course = Resample(course, RiverStep);
        if (course.Count < 2)
            course.Add(LocalDir(p, 0, RiverStep));

        // The ground along it, before the river, and which points already lie on a lake or a sea's water.
        var n = course.Count;
        var ground = new double[n];
        var lake = new bool[n];
        for (var i = 0; i < n; i++)
        {
            ground[i] = HeightOver(list, k, course[i]);
            lake[i] = WaterBefore(list, k, course[i], ground[i]) >= 0;
        }
        var w = Level(ground, lake, 0, 1, drop, fall * RiverStep, out var dug);
        // A mouth in a sea: the water meets the sea's level (a course that dipped under it on the way, through the low
        // ground by a coast, is held up to it over its last stretch).
        if (n > 1 && lake[n - 1])
        {
            var sea = ground[n - 1];
            dug = 0;
            for (var i = 0; i < n; i++)
            {
                w[i] = Math.Max(w[i], Math.Min(sea, lake[i] ? ground[i] : ground[i] - drop * 0.5));
                dug += Math.Max(ground[i] - w[i], 0);
            }
        }
        r.Dug = dug;
        r.P = new double[n * 3];
        r.W = w;
        r.Lake = lake;
        r.Half = new double[n];
        r.Depth = new double[n];
        r.Grad = new double[n];
        r.Length = (n - 1) * RiverStep;
        var widest = 0.0;
        for (var i = 0; i < n; i++)
        {
            (r.P[i * 3], r.P[i * 3 + 1], r.P[i * 3 + 2]) = course[i];
            var s = n > 1 ? i / (double)(n - 1) : 0;
            r.Half[i] = (width + (mouth - width) * s) * 0.5;
            widest = Math.Max(widest, r.Half[i]);
            r.Depth[i] = depth * (0.45 + 0.55 * s);
            var next = Math.Min(i + 1, n - 1);
            r.Grad[i] = next > i ? Math.Max(w[i] - w[next], 0) / RiverStep : i > 0 ? r.Grad[i - 1] : 0;
            if (r.Grad[i] > 0.35)
                r.Falls++;
            else if (r.Grad[i] > 0.04)
                r.Rapids++;
        }
        r.MaxDepth = r.Depth.Max();
        r.Reach = widest * (1 + r.Rough) + r.Bank * MaxBankSpread * 1.05 + 4;

        r.Near = Bin(r.P, n, r.Reach);
        r.Wide = r.Forest > 0 ? Bin(r.P, n, r.Reach + r.Forest) : r.Near;
        p.River = r;

        // Its reach from the source: its farthest point.
        var far = 0.0;
        for (var i = 0; i < n; i++)
            far = Math.Max(far, Math.Acos(Math.Clamp(r.P[i * 3] * p.Dx + r.P[i * 3 + 1] * p.Dy + r.P[i * 3 + 2] * p.Dz, -1, 1)) * Radius);
        p.CosReach = Math.Cos(Math.Min((far + r.Reach + 2) / Radius, Math.PI));

        // Bins: a height asks the 2 x 2 cells nearest it, which hold every segment whose middle lies within half a cell
        // (a cell is at least twice the reach and half a segment, measured where the faces stretch most).
        RiverBins Bin(double[] pts, int count, double limit)
        {
            var b = new RiverBins { Limit = limit };
            var reach = limit + RiverStep * 0.5;
            b.CellU = Math.Max(4.6 * reach / Radius, 1.0 / 512);
            b.Lo = -1 - b.CellU;
            b.Grid = (int)Math.Ceiling(-2 * b.Lo / b.CellU);
            var cells = 6 * b.Grid * b.Grid;
            var start = new int[cells + 1];
            var into = new List<(int Cell, int Seg)>(count * 2);
            for (var i = 0; i + 1 < count; i++)
            {
                var (mx, my, mz) = Unit(pts[i * 3] + pts[i * 3 + 3], pts[i * 3 + 1] + pts[i * 3 + 4], pts[i * 3 + 2] + pts[i * 3 + 5]);
                for (var face = 0; face < 6; face++)
                {
                    if (!FaceUv(face, mx, my, mz, out var u, out var v, 0.4))
                        continue;
                    int iu = (int)Math.Floor((u - b.Lo) / b.CellU), iv = (int)Math.Floor((v - b.Lo) / b.CellU);
                    if (iu < 0 || iv < 0 || iu >= b.Grid || iv >= b.Grid)
                        continue;
                    var cell = (face * b.Grid + iv) * b.Grid + iu;
                    into.Add((cell, i));
                    start[cell + 1]++;
                }
            }
            for (var c = 0; c < cells; c++)
                start[c + 1] += start[c];
            b.Start = start;
            b.Segs = new int[into.Count];
            var fill = (int[])start.Clone();
            foreach (var (cell, seg) in into)
                b.Segs[fill[cell]++] = seg;
            return b;
        }

        static double[] Level(double[] ground, bool[] lake, int from, int dir, double drop, double fallStep, out double dug)
        {
            var n = ground.Length;
            var w = new double[n];
            var low = double.PositiveInfinity;
            dug = 0;
            for (int c = 0, i = from; c < n; c++, i += dir)
            {
                var here = ground[i] - (lake[i] ? 0 : drop);
                low = c == 0 ? here : Math.Min(low - fallStep, here);
                w[i] = low;
                dug += Math.Max(ground[i] - low, 0);
            }
            return w;
        }
    }

    /// <summary>Which wet sea's flat top (its index in the list) the ground at a direction, height h (the features before <paramref name="k"/>), is, or -1.</summary>
    private int WaterBefore(Placed[] list, int k, (double X, double Y, double Z) d, double h)
    {
        for (var i = 0; i < k; i++)
        {
            var p = list[i];
            if (p.F.Type != "sea" || !p.Flag || Math.Abs(h - p.G) > Quantum * 2)
                continue;
            var c = d.X * p.Dx + d.Y * p.Dy + d.Z * p.Dz;
            if (c <= p.CosReach)
                continue;
            if (SeaWeight(p, d.X, d.Y, d.Z, Math.Acos(Math.Clamp(c, -1, 1)) * Radius, out _) > 0)
                return i;
        }
        return -1;
    }

    /// <summary>
    /// A course traced down the ground from (x, y, z) along a heading: each step goes to the lowest of a fan of points
    /// ahead (a little against turning, and against ground it has been near before, so it wanders out of a hollow rather
    /// than round it), out of the lake it may start in and on until it meets another lake's or a sea's water or runs its length.
    /// </summary>
    private List<(double X, double Y, double Z)> TraceRiver(Placed[] list, int k, double x, double y, double z, double tx, double ty, double tz, double length, TerrainFeature f)
    {
        // A target (toLat, toLon): every turn away from it costs steer m a 60 degrees, so the course climbs out of a bowl
        // towards it (the level then cuts its way through) instead of circling in it.
        var to = f.Has("toLat") ? LatLonDir(f.Num("toLat", 0), f.Num("toLon", 0)) : ((double X, double Y, double Z)?)null;
        var steer = f.Num("steer", 14);
        const double Step = 40;
        var tl = Math.Sqrt(tx * tx + ty * ty + tz * tz);
        if (tl < 1e-15)
            return [(x, y, z)];
        var tu = tx * x + ty * y + tz * z; // (into the tangent plane)
        tx = (tx - tu * x) / tl; ty = (ty - tu * y) / tl; tz = (tz - tu * z) / tl;
        tl = Math.Sqrt(tx * tx + ty * ty + tz * tz);
        tx /= tl; ty /= tl; tz /= tl;
        var course = new List<(double X, double Y, double Z)> { (x, y, z) };
        var source = WaterBefore(list, k, (x, y, z), HeightOver(list, k, x, y, z)); // (the lake it starts in: it never goes back in)
        var a = Step / Radius;
        var near2 = Math.Pow(Step * 1.5 / Radius, 2);
        var hereH = HeightOver(list, k, x, y, z);
        var cand = new (double X, double Y, double Z, double H, double Base, double Pull)[7];
        double lowest = hereH;
        var sinceLow = 0; // steps since the course last got lower: wandering a hollow, so the target leads
        for (var run = 0.0; run < length; run += Step)
        {
            // side = up x heading
            double sx = y * tz - z * ty, sy = z * tx - x * tz, sz = x * ty - y * tx;
            double best = double.PositiveInfinity, bx = 0, by = 0, bz = 0, bh = 0;
            for (var turn = -3; turn <= 3; turn++)
            {
                double pull = 0;
                var t = turn * 20 * Math.PI / 180;
                double dx = tx * Math.Cos(t) + sx * Math.Sin(t), dy = ty * Math.Cos(t) + sy * Math.Sin(t), dz = tz * Math.Cos(t) + sz * Math.Sin(t);
                double qx = x * Math.Cos(a) + dx * Math.Sin(a), qy = y * Math.Cos(a) + dy * Math.Sin(a), qz = z * Math.Cos(a) + dz * Math.Sin(a);
                var h = HeightOver(list, k, qx, qy, qz);
                var score = h + Math.Abs(turn) * 0.6;
                if (to is { } tg)
                {
                    // The bearing to the target from here, against this candidate's direction (both in the tangent plane).
                    var dot = tg.X * x + tg.Y * y + tg.Z * z;
                    double gx = tg.X - dot * x, gy = tg.Y - dot * y, gz = tg.Z - dot * z;
                    var gl = Math.Sqrt(gx * gx + gy * gy + gz * gz);
                    if (gl > 1e-12)
                        pull = steer * Math.Acos(Math.Clamp((gx * dx + gy * dy + gz * dz) / gl, -1, 1)) / (Math.PI / 3);
                }
                if (source >= 0 && course.Count > 3 && WaterBefore(list, k, (qx, qy, qz), h) == source)
                    score += 1e5;
                for (var i = 0; i + 3 < course.Count; i++) // (ground it has passed: not back that way)
                {
                    double ox = qx - course[i].X, oy = qy - course[i].Y, oz = qz - course[i].Z;
                    if (ox * ox + oy * oy + oz * oz < near2)
                    {
                        score += 25;
                        break;
                    }
                }
                cand[turn + 3] = (qx, qy, qz, h, score, pull);
            }
            // Downhill: the ground leads, the target only a little; where every way climbs (a bowl, a rim), the target leads.
            for (var pass = sinceLow > 12 ? 1 : 0; pass < 2; pass++)
            {
                best = double.PositiveInfinity;
                foreach (var c in cand)
                {
                    var score = c.Base + c.Pull * (pass == 0 ? 0.25 : 1);
                    if (score < best)
                    {
                        best = score;
                        bx = c.X; by = c.Y; bz = c.Z; bh = c.H;
                    }
                }
                if (bh <= hereH + 0.5)
                    break;
            }
            hereH = bh;
            if (bh < lowest - 1)
            {
                lowest = bh;
                sinceLow = 0;
            }
            else
                sinceLow++;
            // The new heading: the step's direction carried into the tangent plane there.
            double nx = bx - x, ny = by - y, nz = bz - z;
            var up = nx * bx + ny * by + nz * bz;
            nx -= up * bx; ny -= up * by; nz -= up * bz;
            var nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (nl < 1e-12)
                break;
            tx = nx / nl; ty = ny / nl; tz = nz / nl;
            x = bx; y = by; z = bz;
            course.Add((x, y, z));
            if (to is { } end && (x - end.X) * (x - end.X) + (y - end.Y) * (y - end.Y) + (z - end.Z) * (z - end.Z) < Math.Pow(Step * 2 / Radius, 2))
                break;
            var wet = WaterBefore(list, k, (x, y, z), bh);
            if (wet >= 0 && wet != source)
            {
                // Into the water a little way, so the mouth meets it.
                for (var j = 0; j < 3; j++)
                {
                    x = x * Math.Cos(a) + tx * Math.Sin(a); y = y * Math.Cos(a) + ty * Math.Sin(a); z = z * Math.Cos(a) + tz * Math.Sin(a);
                    course.Add((x, y, z));
                }
                break;
            }
        }
        return course;
    }

    private static (double X, double Y, double Z) LatLonDir(double latDeg, double lonDeg)
    {
        double lat = latDeg * Math.PI / 180, lon = lonDeg * Math.PI / 180;
        return (Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat), Math.Cos(lat) * Math.Cos(lon));
    }

    private static (double X, double Y, double Z) Unit(double x, double y, double z)
    {
        var l = Math.Sqrt(x * x + y * y + z * z);
        return (x / l, y / l, z / l);
    }

    /// <summary>A course with its points every <paramref name="step"/> m along it (along the great circles between them).</summary>
    private List<(double X, double Y, double Z)> Resample(List<(double X, double Y, double Z)> pts, double step)
    {
        var o = new List<(double, double, double)>();
        if (pts.Count == 0)
            return o;
        o.Add(pts[0]);
        var carry = 0.0; // metres walked past the last point put down
        for (var i = 0; i + 1 < pts.Count; i++)
        {
            var (ax, ay, az) = pts[i];
            var (bx, by, bz) = pts[i + 1];
            var seg = Math.Acos(Math.Clamp(ax * bx + ay * by + az * bz, -1, 1)) * Radius;
            if (seg < 1e-6)
                continue;
            var at = step - carry;
            while (at <= seg)
            {
                var t = at / seg;
                o.Add(Unit(ax + (bx - ax) * t, ay + (by - ay) * t, az + (bz - az) * t));
                at += step;
            }
            carry = seg - (at - step);
        }
        if (carry > step * 0.3)
            o.Add(pts[^1]);
        return o;
    }

    /// <summary>Rounds a course's corners: passes of a three-point average, its ends kept.</summary>
    private static List<(double X, double Y, double Z)> Smooth(List<(double X, double Y, double Z)> pts, int passes)
    {
        for (var pass = 0; pass < passes && pts.Count > 2; pass++)
        {
            var o = new List<(double X, double Y, double Z)>(pts.Count) { pts[0] };
            for (var i = 1; i + 1 < pts.Count; i++)
                o.Add(Unit(pts[i - 1].X + 2 * pts[i].X + pts[i + 1].X, pts[i - 1].Y + 2 * pts[i].Y + pts[i + 1].Y, pts[i - 1].Z + 2 * pts[i].Z + pts[i + 1].Z));
            o.Add(pts[^1]);
            pts = o;
        }
        return pts;
    }

    /// <summary>Bends a course from side to side (meanders <paramref name="amount"/> m either way, about <paramref name="wavelength"/> m apart), fading in and out at its ends.</summary>
    private List<(double X, double Y, double Z)> Meander(List<(double X, double Y, double Z)> pts, double amount, double wavelength, int seed)
    {
        if (amount <= 0 || pts.Count < 3)
            return pts;
        var o = new List<(double X, double Y, double Z)>(pts.Count);
        var s = 0.0;
        var total = 0.0;
        for (var i = 0; i + 1 < pts.Count; i++)
            total += Math.Acos(Math.Clamp(pts[i].X * pts[i + 1].X + pts[i].Y * pts[i + 1].Y + pts[i].Z * pts[i + 1].Z, -1, 1)) * Radius;
        for (var i = 0; i < pts.Count; i++)
        {
            if (i > 0)
                s += Math.Acos(Math.Clamp(pts[i - 1].X * pts[i].X + pts[i - 1].Y * pts[i].Y + pts[i - 1].Z * pts[i].Z, -1, 1)) * Radius;
            var (x, y, z) = pts[i];
            var (ax, ay, az) = pts[Math.Max(i - 1, 0)];
            var (bx, by, bz) = pts[Math.Min(i + 1, pts.Count - 1)];
            double tx = bx - ax, ty = by - ay, tz = bz - az;
            // side = up x along
            double sx = y * tz - z * ty, sy = z * tx - x * tz, sz = x * ty - y * tx;
            var sl = Math.Sqrt(sx * sx + sy * sy + sz * sz);
            if (sl < 1e-15)
            {
                o.Add(pts[i]);
                continue;
            }
            var ends = Math.Min(Math.Min(s, total - s) / Math.Max(wavelength * 0.5, 1), 1);
            var off = amount * TerrainGen.Smoothstep(ends) * Fbm3(s / wavelength, 0.31, 0.77, 1, 2, 0.4, 2.1, seed + 77) * 1.6 / Radius;
            o.Add(Unit(x + sx / sl * off, y + sy / sl * off, z + sz / sl * off));
        }
        return o;
    }

    /// <summary>
    /// Swings a course into wide loops (Sean, 2026-12-01: "a meandering, zigzaggy path"): bends <paramref name="amount"/> m
    /// either way about <paramref name="wavelength"/> m apart, their spacing and size wandering, leaning downstream (a
    /// second harmonic along the course, so loops overhang a little), sharpened towards a zigzag by <paramref name="zigzag"/>
    /// (0 round bends, 1 straight reaches between sharp turns). A river loops where its ground is flat and runs nearly
    /// straight down steep ground (the slope along the course, averaged over a few hundred metres, sets each bend's size),
    /// so it doesn't cut trenches through hills. Fades in and out at its ends.
    /// </summary>
    private List<(double X, double Y, double Z)> Bends(Placed[] list, int k, List<(double X, double Y, double Z)> pts, double amount, double wavelength, double zigzag, int seed)
    {
        var n = pts.Count;
        if (n < 5)
            return pts;
        var s = new double[n];
        var g = new double[n];
        for (var i = 0; i < n; i++)
        {
            if (i > 0)
                s[i] = s[i - 1] + Math.Acos(Math.Clamp(pts[i - 1].X * pts[i].X + pts[i - 1].Y * pts[i].Y + pts[i - 1].Z * pts[i].Z, -1, 1)) * Radius;
            g[i] = HeightOver(list, k, pts[i]);
        }
        var total = s[^1];
        // How flat the ground is along the course: 1 under a 1 in 50 fall, nothing past 1 in 6, averaged out to either side.
        var flat = new double[n];
        const int Span = 5;
        for (var i = 0; i < n; i++)
        {
            int a = Math.Max(i - Span, 0), b = Math.Min(i + Span, n - 1);
            var slope = b > a ? Math.Abs(g[b] - g[a]) / Math.Max(s[b] - s[a], 1) : 0;
            flat[i] = 1 - TerrainGen.Smoothstep((slope - 0.02) / 0.14);
        }
        var soft = new double[n];
        const int Avg = 12;
        for (var i = 0; i < n; i++)
        {
            double sum = 0;
            int a = Math.Max(i - Avg, 0), b = Math.Min(i + Avg, n - 1);
            for (var j = a; j <= b; j++)
                sum += flat[j];
            soft[i] = sum / (b - a + 1);
        }
        var o = new List<(double X, double Y, double Z)>(n);
        var lean = Math.Min(0.3, 0.75 * wavelength / (4 * Math.PI * amount)); // (kept under a slope that would fold the course back)
        for (var i = 0; i < n; i++)
        {
            var (x, y, z) = pts[i];
            var (ax, ay, az) = pts[Math.Max(i - 1, 0)];
            var (bx, by, bz) = pts[Math.Min(i + 1, n - 1)];
            double tx = bx - ax, ty = by - ay, tz = bz - az;
            var tl = Math.Sqrt(tx * tx + ty * ty + tz * tz);
            double sx = y * tz - z * ty, sy = z * tx - x * tz, sz = x * ty - y * tx; // (side = up x along)
            var sl = Math.Sqrt(sx * sx + sy * sy + sz * sz);
            if (sl < 1e-15 || tl < 1e-15)
            {
                o.Add(pts[i]);
                continue;
            }
            var phase = 2 * Math.PI * s[i] / wavelength + 2.4 * Fbm3(s[i] / (wavelength * 3), 0.61, 0.13, 1, 2, 0.5, 2, seed + 91);
            var size = amount * (0.85 + 0.35 * Fbm3(s[i] / (wavelength * 2.5), 0.29, 0.83, 1, 2, 0.5, 2, seed + 92)) * (0.3 + 0.7 * soft[i]);
            var ends = TerrainGen.Smoothstep(Math.Min(Math.Min(s[i], total - s[i]) / Math.Max(wavelength * 0.75, 1), 1));
            var sw = Math.Sin(phase);
            var tri = 2 / Math.PI * Math.Asin(Math.Clamp(sw, -1, 1)); // (a triangle wave: straight reaches, sharp turns)
            var side = size * ends * (sw + (tri - sw) * zigzag) / Radius;
            var along = size * ends * lean * Math.Sin(2 * phase) / Radius;
            o.Add(Unit(x + sx / sl * side + tx / tl * along, y + sy / sl * side + ty / tl * along, z + sz / sl * side + tz / tl * along));
        }
        return o;
    }

    /// <summary>A unit direction projected onto a cube face's plane (u, v), when the face sees it (its axis share over <paramref name="min"/>).</summary>
    private static bool FaceUv(int face, double x, double y, double z, out double u, out double v, double min)
    {
        double c, a, b;
        switch (face >> 1)
        {
            case 0: c = x; a = y; b = z; break;
            case 1: c = y; a = x; b = z; break;
            default: c = z; a = x; b = y; break;
        }
        if ((face & 1) == 1)
            c = -c;
        u = v = 0;
        if (c <= min)
            return false;
        u = a / c;
        v = b / c;
        return true;
    }

    /// <summary>
    /// The river segment nearest a point, if within its reach: how far from the course's middle (metres, roughened along
    /// the banks), the water's level, half the channel's width and the middle's depth there, and the course's gradient.
    /// </summary>
    private bool RiverNear(RiverData r, double x, double y, double z, out double dist, out double w, out double half, out double depth, out double grad, out bool lake) =>
        RiverNear(r, r.Near, x, y, z, out dist, out w, out half, out depth, out grad, out lake);

    private bool RiverNear(RiverData r, RiverBins bins, double x, double y, double z, out double dist, out double w, out double half, out double depth, out double grad, out bool lake)
    {
        dist = w = half = depth = grad = 0;
        lake = false;
        int face;
        double ax = Math.Abs(x), ay = Math.Abs(y), az = Math.Abs(z);
        if (ax >= ay && ax >= az)
            face = x >= 0 ? 0 : 1;
        else if (ay >= az)
            face = y >= 0 ? 2 : 3;
        else
            face = z >= 0 ? 4 : 5;
        FaceUv(face, x, y, z, out var u, out var v, 0);
        int iu = (int)Math.Floor((u - bins.Lo) / bins.CellU - 0.5), iv = (int)Math.Floor((v - bins.Lo) / bins.CellU - 0.5);
        var best = double.PositiveInfinity;
        var bi = -1;
        var bt = 0.0;
        var pts = r.P;
        for (var dv = 0; dv <= 1; dv++)
        {
            var jv = iv + dv;
            if (jv < 0 || jv >= bins.Grid)
                continue;
            for (var du = 0; du <= 1; du++)
            {
                var ju = iu + du;
                if (ju < 0 || ju >= bins.Grid)
                    continue;
                var cell = (face * bins.Grid + jv) * bins.Grid + ju;
                for (int e = bins.Start[cell], end = bins.Start[cell + 1]; e < end; e++)
                {
                    var i = bins.Segs[e] * 3;
                    double px = pts[i], py = pts[i + 1], pz = pts[i + 2];
                    double ex = pts[i + 3] - px, ey = pts[i + 4] - py, ez = pts[i + 5] - pz;
                    double rx = x - px, ry = y - py, rz = z - pz;
                    var ee = ex * ex + ey * ey + ez * ez;
                    var t = ee > 0 ? Math.Clamp((rx * ex + ry * ey + rz * ez) / ee, 0, 1) : 0;
                    rx -= ex * t; ry -= ey * t; rz -= ez * t;
                    var d2 = rx * rx + ry * ry + rz * rz;
                    if (d2 < best)
                    {
                        best = d2;
                        bi = bins.Segs[e];
                        bt = t;
                    }
                }
            }
        }
        if (bi < 0)
            return false;
        dist = Math.Sqrt(best) * Radius;
        if (dist >= bins.Limit)
            return false;
        w = r.W[bi] + (r.W[bi + 1] - r.W[bi]) * bt;
        half = r.Half[bi] + (r.Half[bi + 1] - r.Half[bi]) * bt;
        depth = r.Depth[bi] + (r.Depth[bi + 1] - r.Depth[bi]) * bt;
        grad = r.Grad[bi];
        lake = bt < 0.5 ? r.Lake[bi] : r.Lake[bi + 1];
        if (r.Rough > 0 && dist > half * 0.5) // (banks that bulge and bite: only the water's edge and the shelf move)
            dist *= 1 + r.Rough * Noise3(x * Radius / 23, y * Radius / 23, z * Radius / 23, 4001) * Math.Min((dist - half * 0.5) / Math.Max(half, 1), 1);
        return true;
    }

    /// <summary>How far a river's banks spread out over the ground at a cut this deep: a deep cut opens into a V, not a slot.</summary>
    private static double BankAt(RiverData r, double cut) => r.Bank * (1 + Math.Clamp((cut - 6) / 40, 0, MaxBankSpread - 1));

    private const double MaxBankSpread = 2.5;

    /// <summary>A river's ground: the water's top across the channel, the banks shelving out to the ground round it.</summary>
    private double River(Placed p, double h, double x, double y, double z)
    {
        var r = p.River!;
        if (!RiverNear(r, x, y, z, out var dist, out var w, out var half, out _, out _, out var lake) || lake)
            return h;
        if (dist <= half)
            return w;
        var e = (dist - half) / BankAt(r, h - w);
        if (e >= 1)
            return h;
        return w + (h - w) * TerrainGen.Smoothstep(e);
    }

    [NotBaked]
    private Placed[]? _rivers;

    private Placed[] Rivers => _rivers ??= PlacedFeatures.Where(p => p.F.Type == "river").ToArray();

    /// <summary>Is a river's water at this direction and height (its channel, at its level)? Depth and gradient out.</summary>
    private bool RiverWater(double x, double y, double z, double h, out double depth, out double grad, out Placed? which)
    {
        depth = grad = 0;
        which = null;
        foreach (var p in Rivers)
        {
            if (x * p.Dx + y * p.Dy + z * p.Dz <= p.CosReach)
                continue;
            if (!RiverNear(p.River!, x, y, z, out var dist, out var w, out var half, out var mid, out var g, out var lake) || lake || dist > half || Math.Abs(h - w) > Quantum)
                continue;
            var t = dist / Math.Max(half, 0.01);
            depth = mid * (1 - t * t);
            grad = g;
            which = p;
            return true;
        }
        return false;
    }

    /// <summary>
    /// How far the ground lies over a calm river's water near it (its banks, for the plants of a shore), or +infinity.
    /// Fast water (rapids, falls) has no shore plants.
    /// </summary>
    private double OverRiver(double x, double y, double z, double h)
    {
        var best = double.PositiveInfinity;
        foreach (var p in Rivers)
        {
            if (x * p.Dx + y * p.Dy + z * p.Dz <= p.CosReach)
                continue;
            if (!RiverNear(p.River!, x, y, z, out var dist, out var w, out var half, out _, out var g, out var lake) || lake || g > 0.01 || dist > half + p.River!.Bank)
                continue;
            var above = h - w;
            if (above >= -Quantum)
                best = Math.Min(best, Math.Max(above, 0));
        }
        return best;
    }

    /// <summary>A river's banks for the ground's marks: wet up the shelf, wettest at the water.</summary>
    private void RiverMarks(Placed p, double x, double y, double z, double h, ref double wet)
    {
        if (!RiverNear(p.River!, x, y, z, out var dist, out var w, out var half, out _, out _, out var lake) || lake || dist <= half)
            return;
        var above = h - w;
        if (above <= Quantum || above >= WetShore)
            return;
        var shelf = 1 - TerrainGen.Smoothstep(Math.Clamp((dist - half) / (BankAt(p.River!, above) * 1.2), 0, 1));
        wet = Math.Max(wet, shelf * (1 - TerrainGen.Smoothstep(above / WetShore)));
    }

    /// <summary>
    /// How wet the features make the ground for the biomes (0 to 1): a river's valley out to its <c>forest</c> m (only
    /// down near its level) and a gorge's floor. <see cref="PlanetBiomes.FeatureWet"/> adds it to the climate's wetness.
    /// </summary>
    public float FeatureWetness(double x, double y, double z, double h)
    {
        double wet = 0;
        foreach (var p in Rivers)
        {
            var r = p.River!;
            if (r.Forest <= 0 || x * p.Dx + y * p.Dy + z * p.Dz <= p.CosReach)
                continue;
            if (!RiverNear(r, r.Wide, x, y, z, out var dist, out var w, out var half, out _, out _, out var lake) || lake)
                continue;
            var near = 1 - TerrainGen.Smoothstep(Math.Clamp((dist - half) / r.Forest, 0, 1));
            var low = 1 - TerrainGen.Smoothstep(Math.Clamp((h - w) / 40, 0, 1));
            wet = Math.Max(wet, near * low);
        }
        foreach (var p in _gorges ??= PlacedFeatures.Where(q => q.Local && q.F.Type == "rift" && q.A >= 15).ToArray())
        {
            var c = x * p.Dx + y * p.Dy + z * p.Dz;
            if (c <= p.CosReach)
                continue;
            Local(p, x, y, z, c, out var lx, out var lz, out _);
            double sc = 0;
            RiftMarks(p, lx, lz, ref wet, ref sc);
        }
        return (float)wet;
    }

    [NotBaked]
    private Placed[]? _gorges;

    /// <summary>Each river in a line: its length, how far it falls, its falls and rapids and how much it cut.</summary>
    public IEnumerable<string> RiverSummary() => Rivers.Select(p =>
    {
        var r = p.River!;
        return $"river from {LatOf(r, 0)}: {r.Length / 1000:0.0} km, {r.W[0]:0} m to {r.W[^1]:0} m, "
               + $"{r.Falls} falls and {r.Rapids} rapids segments, cut {r.Dug / Math.Max(r.W.Length, 1):0.0} m on average; ends at {LatOf(r, r.W.Length - 1)}; steepest at {LatOf(r, Steepest(r))}";
    });

    private static int Steepest(RiverData r)
    {
        var best = 0;
        for (var i = 1; i < r.Grad.Length; i++)
            if (r.Grad[i] > r.Grad[best])
                best = i;
        return best;
    }

    private static string LatOf(RiverData r, int i) =>
        $"{Math.Asin(Math.Clamp(r.P[i * 3 + 1], -1, 1)) * 180 / Math.PI:0.###}, {Math.Atan2(r.P[i * 3], r.P[i * 3 + 2]) * 180 / Math.PI:0.###}";

    /// <summary>A river's water colour: the sea's, deeper in the middle, muddied by its silt.</summary>
    private Vector3 RiverColour(Placed p, double depth)
    {
        var s = Surface;
        var r = p.River!;
        var deep = TerrainGen.Smoothstep(Math.Clamp((depth - 0.5) / Math.Max(r.MaxDepth * 0.9, 1), 0, 1));
        var col = Vector3.Lerp(s.Sea ?? DefaultSea, s.SeaDeep ?? DefaultSeaDeep, (float)deep);
        return Vector3.Lerp(col, RiverSilt, (float)r.Silt);
    }

    private static readonly Vector3 RiverSilt = new(0.30f, 0.27f, 0.17f);
}
