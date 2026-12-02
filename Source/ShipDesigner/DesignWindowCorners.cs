using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// A Hull window's own outline (Sean, 2026-12-02: "edit the points of the window so that a user can create trapezoidal or curved windows"):
/// shape <see cref="Shape"/>, its corners dragged where the player wants them and each edge bent out into a curve. Corners are kept in the
/// window's frame (X its height, up on a side wall; Z its width), as fractions of its half height and half width, so the Width and Height
/// sliders still scale it; the opening's box is always as tall and wide as the farthest corner. Every cut through the skin, the glass's fan
/// and the frame's rim take a convex outline round the window's middle, so an outline that would fold in, or leave its middle, is refused.
/// </summary>
public static class DesignWindowCorners
{
    public const string Shape = "Custom";
    public const int MinCorners = 3, MaxCorners = 12;

    /// <summary>The most an edge bends out: its curve's middle this share of the edge's length off the straight line.</summary>
    public const double MaxBend = 0.5;

    /// <summary>Where a corner snaps to, metres.</summary>
    public const double Step = 0.05;

    /// <summary>A rectangle's four corners (the outline a window takes when it first turns Custom), counter-clockwise as Outline runs.</summary>
    public static List<double> Square() => [-1, -1, 1, -1, 1, 1, -1, 1];

    public static bool Is(Piece p) => p.Shape == Shape && p.Pts.Count >= 2 * MinCorners;

    /// <summary>Its corners in metres in its frame (X, Z), from its fractions and its glass's size.</summary>
    public static List<(double X, double Z)> Corners(Piece p)
    {
        var (hx, hz) = (p.GlassH / 2, p.GlassW / 2);
        var r = new List<(double X, double Z)>(p.Pts.Count / 2);
        for (var i = 0; i + 1 < p.Pts.Count; i += 2)
            r.Add((p.Pts[i] * hx, p.Pts[i + 1] * hz));
        return r;
    }

    /// <summary>An edge's bend (from corner i to corner i + 1), nought when none is kept.</summary>
    public static double Bend(Piece p, int i) => i < p.Bends.Count ? p.Bends[i] : 0;

    /// <summary>
    /// The outline through <paramref name="corners"/> (any units) with each edge bent out by its <paramref name="bends"/> share, counter-clockwise,
    /// every corner kept and points about <paramref name="spacing"/> apart along each edge (more on a curve), and then <paramref name="grow"/> out all
    /// round, point for point, so a grown outline (the frame's rim) pairs with the glass's.
    /// </summary>
    public static List<(double U, double V)> Rim(IReadOnlyList<(double X, double Z)> corners, IReadOnlyList<double> bends, double spacing, double grow = 0)
    {
        var n = corners.Count;
        var r = new List<(double U, double V)>(n * 8);
        for (var i = 0; i < n; i++)
        {
            var (a, b) = (corners[i], corners[(i + 1) % n]);
            double dx = b.X - a.X, dz = b.Z - a.Z, len = Math.Sqrt(dx * dx + dz * dz);
            var bend = i < bends.Count ? Math.Clamp(bends[i], 0, MaxBend) : 0;
            if (bend < 1e-4 || len < 1e-6)
            {
                var k = Math.Max(1, (int)Math.Round(len / spacing));
                for (var j = 0; j < k; j++)
                    r.Add((a.X + dx * j / k, a.Z + dz * j / k));
                continue;
            }
            // A quadratic curve whose middle stands bend x len out from the edge's middle: its control point twice that.
            double nx = dz / len, nz = -dx / len; // (out of a counter-clockwise outline)
            double cx = (a.X + b.X) / 2 + nx * 2 * bend * len, cz = (a.Z + b.Z) / 2 + nz * 2 * bend * len;
            var m = Math.Max(8, (int)Math.Round(len * (1 + 2 * bend) / spacing));
            for (var j = 0; j < m; j++)
            {
                double t = (double)j / m, s = 1 - t;
                r.Add((s * s * a.X + 2 * s * t * cx + t * t * b.X, s * s * a.Z + 2 * s * t * cz + t * t * b.Z));
            }
        }
        if (grow == 0 || r.Count < 3)
            return r;
        // Each point out along its two edges' mean normal, as far as keeps both edges grow away (a mitre, capped at a sharp corner).
        var g = new List<(double U, double V)>(r.Count);
        for (var i = 0; i < r.Count; i++)
        {
            var (p0, p1, p2) = (r[(i + r.Count - 1) % r.Count], r[i], r[(i + 1) % r.Count]);
            var (n0, n1) = (Normal(p0, p1), Normal(p1, p2));
            double mx = n0.U + n1.U, mv = n0.V + n1.V, ml = Math.Sqrt(mx * mx + mv * mv);
            if (ml < 1e-9)
                (mx, mv, ml) = (n1.U, n1.V, 1);
            mx /= ml;
            mv /= ml;
            var k = Math.Max(0.35, mx * n1.U + mv * n1.V);
            g.Add((p1.U + mx * grow / k, p1.V + mv * grow / k));
        }
        return g;
    }

    private static (double U, double V) Normal((double U, double V) a, (double U, double V) b)
    {
        double du = b.U - a.U, dv = b.V - a.V, l = Math.Sqrt(du * du + dv * dv);
        return l < 1e-12 ? (0, 0) : (dv / l, -du / l);
    }

    /// <summary>A Custom window's outline in its frame's units (its glass's size over its Size), as <see cref="DesignWindowPieces.Outline"/> gives it.</summary>
    public static List<(double U, double V)> Outline(Piece p, double grow)
    {
        var s = Math.Max(0.05, p.Size);
        var c = Corners(p).Select(q => (q.X / s, q.Z / s)).ToList();
        return Rim(c, p.Bends, 0.1, grow);
    }

    /// <summary>
    /// Why an outline through these corners (metres) and bends can't be a window's, or "": at least three and at most twelve corners, as tall
    /// and wide as a window may be, convex all round (no edge folding in, no corner turned past its neighbours) and round the window's middle.
    /// </summary>
    public static string Check(IReadOnlyList<(double X, double Z)> corners, IReadOnlyList<double> bends)
    {
        if (corners.Count < MinCorners)
            return $"a window needs at least {MinCorners} corners";
        if (corners.Count > MaxCorners)
            return $"a window has at most {MaxCorners} corners";
        double mx = corners.Max(q => Math.Abs(q.X)), mz = corners.Max(q => Math.Abs(q.Z));
        for (var i = 0; i < corners.Count; i++)
        {
            var (a, b) = (corners[i], corners[(i + 1) % corners.Count]);
            if (Math.Abs(a.X - b.X) + Math.Abs(a.Z - b.Z) < Step * 0.9)
                return "two corners are on top of each other";
        }
        var rim = Rim(corners, bends, 0.05);
        // (its bent edges as well as its corners kept inside a window's largest size)
        if (2 * rim.Max(q => Math.Abs(q.U)) > DesignWindowPieces.MaxH + 1e-6)
            return $"a window is at most {DesignWindowPieces.MaxH:0.#} m tall";
        if (2 * rim.Max(q => Math.Abs(q.V)) > DesignWindowPieces.MaxW + 1e-6)
            return $"a window is at most {DesignWindowPieces.MaxW:0.#} m wide";
        double turn = 0, area = 0;
        for (var i = 0; i < rim.Count; i++)
        {
            var (p0, p1, p2) = (rim[i], rim[(i + 1) % rim.Count], rim[(i + 2) % rim.Count]);
            double ax = p1.U - p0.U, az = p1.V - p0.V, bx = p2.U - p1.U, bz = p2.V - p1.V;
            var cross = ax * bz - az * bx;
            if (cross < -1e-7 * (Math.Abs(ax) + Math.Abs(az) + 1e-9) * (Math.Abs(bx) + Math.Abs(bz) + 1e-9) * 1e3)
                return "that would fold the window's outline in (it has to bulge out all round)";
            turn += Math.Atan2(cross, ax * bx + az * bz);
            area += p0.U * p1.V - p1.U * p0.V;
        }
        if (area <= 0 || Math.Abs(turn - 2 * Math.PI) > 0.05)
            return "the corners have to run round the window in order";
        // Its middle inside, with room round it: the glass is a fan from there.
        for (var i = 0; i < rim.Count; i++)
        {
            var (a, b) = (rim[i], rim[(i + 1) % rim.Count]);
            double du = b.U - a.U, dv = b.V - a.V, l = Math.Sqrt(du * du + dv * dv);
            if (l > 1e-9 && (du * (0 - a.V) - dv * (0 - a.U)) / l < 0.05)
                return "the window's middle has to stay inside it";
        }
        if (2 * mx < DesignWindowPieces.MinSide - 1e-6 || 2 * mz < DesignWindowPieces.MinSide - 1e-6)
            return $"a window is at least {DesignWindowPieces.MinSide * 100:0} cm across";
        return "";
    }

    /// <summary>
    /// Sets a window's outline to these corners (metres, in its frame, snapped to <see cref="Step"/>) and bends: its Width and Height become the
    /// box round them. The reason it can't, or "".
    /// </summary>
    public static string Set(Piece p, IReadOnlyList<(double X, double Z)> corners, IReadOnlyList<double> bends)
    {
        var c = corners.Select(q => (Snap(q.X), Snap(q.Z))).ToList();
        var b = Enumerable.Range(0, c.Count).Select(i => i < bends.Count ? Math.Round(Math.Clamp(bends[i], 0, MaxBend) * 100) / 100 : 0).ToList();
        if (Check(c, b) is { Length: > 0 } err)
            return err;
        double mx = c.Max(q => Math.Abs(q.Item1)), mz = c.Max(q => Math.Abs(q.Item2));
        p.GlassH = 2 * mx;
        p.GlassW = 2 * mz;
        p.Pts = [.. c.SelectMany(q => new[] { q.Item1 / mx, q.Item2 / mz })];
        p.Bends = b.Any(x => x > 0) ? b : [];
        p.Shape = Shape;
        return "";
    }

    private static double Snap(double v) => Math.Round(v / Step) * Step;

    /// <summary>Why a Custom window can't take this width and height (the sliders scale its corners), or "".</summary>
    public static string CheckSize(Piece p, double glassW, double glassH)
    {
        if (!Is(p))
            return "";
        var c = new List<(double X, double Z)>(p.Pts.Count / 2);
        for (var i = 0; i + 1 < p.Pts.Count; i += 2)
            c.Add((p.Pts[i] * glassH / 2, p.Pts[i + 1] * glassW / 2));
        return Check(c, p.Bends);
    }

    /// <summary>Turns a window Custom, from a rectangle of its size when it has no corners of its own yet.</summary>
    public static void Start(Piece p)
    {
        if (p.Pts.Count < 2 * MinCorners)
        {
            p.Pts = Square();
            p.Bends = [];
        }
        p.Shape = Shape;
    }

    public static void Write(Piece p, JsonObject o)
    {
        if (p.Shape != Shape)
            return;
        o["pts"] = new JsonArray([.. p.Pts.Select(v => (JsonNode)ShipDesign.R4(v))]);
        if (p.Bends.Any(b => b > 0))
            o["bends"] = new JsonArray([.. p.Bends.Select(v => (JsonNode)ShipDesign.R(v))]);
    }

    /// <summary>Reads a Custom window's corners; one whose corners are missing or refused is a plain rectangle again.</summary>
    public static void Read(JsonObject o, Piece p)
    {
        if (p.Shape != Shape)
            return;
        var pts = (o["pts"] as JsonArray)?.Select(v => ShipDesign.F(v, 0)).ToList() ?? [];
        var bends = (o["bends"] as JsonArray)?.Select(v => ShipDesign.F(v, 0)).ToList() ?? [];
        var (hx, hz) = (p.GlassH / 2, p.GlassW / 2);
        var c = new List<(double X, double Z)>();
        for (var i = 0; i + 1 < pts.Count; i += 2)
            c.Add((pts[i] * hx, pts[i + 1] * hz));
        if ((pts.Count % 2 != 0 ? "an odd count of corner numbers" : Check(c, bends)) is { Length: > 0 } why)
        {
            Console.WriteLine($"REFUSED Ship Designer: Hull window {p.Id}'s own corners ({why}): drawn as a rectangle");
            p.Shape = "Rect";
            return;
        }
        p.Pts = pts;
        p.Bends = [.. bends.Take(c.Count).Select(b => Math.Clamp(b, 0, MaxBend))];
    }
}
