namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The "New from..." drop-down's pictures (Karl, 2026-11-29): a start's hull (and its outside pieces) drawn in software, flat shaded, from
/// the port bow and a little above, bow to the left, fitted to <see cref="W"/> x <see cref="H"/>. One code for the web page and the game,
/// so both show the same picture: RGBA rows top first, the background clear. Drawn at twice the size and averaged down (smooth edges).
/// </summary>
public static class DesignThumb
{
    public const int W = 200, H = 120;
    private const int Ss = 2;

    private static readonly Dictionary<string, byte[]> _starts = [];

    /// <summary>A start's picture (<see cref="DesignTemplates.Starts"/>), made once and kept (one per start, so the cache is capped by the list); null for a name that is no start.</summary>
    public static byte[]? ForStart(string name)
    {
        lock (_starts)
        {
            if (_starts.TryGetValue(name, out var have))
                return have;
            if (!DesignTemplates.Starts.Contains(name) && !DesignVehicles.IsStart(name)) // (the Vehicle Designer's starts too)
                return null;
            var px = Picture(DesignTemplates.Start(name));
            _starts[name] = px;
            return px;
        }
    }

    /// <summary>A design's picture: every body's skin and caps (both copies of a mirrored one) and its pieces outside.</summary>
    public static byte[] Picture(ShipDesign d, int w = W, int h = H)
    {
        var tris = new List<double>();
        var cols = new List<byte>();
        void Add(DesignMesh m)
        {
            tris.AddRange(m.P);
            cols.AddRange(m.C);
        }
        using (new BuildContext { Holes = false }.Use())
        {
            foreach (var b in d.Hulls)
                for (var c = 0; c < b.Copies; c++)
                {
                    var (s, f, a) = DesignScene.HullMesh(d, b, c);
                    Add(s); Add(f); Add(a);
                }
            foreach (var p in d.Pieces)
                if (PieceKinds.Find(p.Kind) is { } k && k.Where != "inside" && k.Socket != "seat" && d.Hull(p.Hull) != null)
                    try { Add(DesignScene.PieceMesh(d, p)); }
                    catch (Exception ex) { Console.WriteLine($"[start thumbs] {d.Name}: no picture of {p.Kind}: {ex.Message}"); } // (the picture leaves it out)
        }
        return Draw(tris, cols, w, h);
    }

    private static byte[] Draw(List<double> p, List<byte> c, int w, int h)
    {
        int bw = w * Ss, bh = h * Ss;
        var rgb = new float[bw * bh * 3];
        var depth = new float[bw * bh];
        Array.Fill(depth, float.MaxValue);
        // The eye: from the port bow and above (-x, +y, -z: the bow is low z), looking back at the middle.
        var e = Norm((-1.0, 0.8, -0.95));
        var f = (-e.X, -e.Y, -e.Z);
        var r = Norm(Cross(f, (0, 1, 0)));
        var u = Cross(r, f);
        var light = Norm((-0.35, 0.9, -0.55));
        var n = p.Count / 9;
        if (n == 0)
            return new byte[w * h * 4];
        double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
        var sp = new double[p.Count];
        for (var v = 0; v < p.Count / 3; v++)
        {
            var q = (p[v * 3], p[v * 3 + 1], p[v * 3 + 2]);
            double sx = Dot(q, r), sy = Dot(q, u), sz = Dot(q, f);
            (sp[v * 3], sp[v * 3 + 1], sp[v * 3 + 2]) = (sx, sy, sz);
            x0 = Math.Min(x0, sx); x1 = Math.Max(x1, sx); y0 = Math.Min(y0, sy); y1 = Math.Max(y1, sy);
        }
        var scale = Math.Min(bw * 0.92 / Math.Max(1e-6, x1 - x0), bh * 0.88 / Math.Max(1e-6, y1 - y0));
        double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2;
        Span<double> X = stackalloc double[3], Y = stackalloc double[3], Z = stackalloc double[3];
        for (var t = 0; t < n; t++)
        {
            for (var k = 0; k < 3; k++)
            {
                var v = t * 3 + k;
                X[k] = bw / 2.0 + (sp[v * 3] - cx) * scale;
                Y[k] = bh / 2.0 - (sp[v * 3 + 1] - cy) * scale;
                Z[k] = sp[v * 3 + 2];
            }
            var area = (X[1] - X[0]) * (Y[2] - Y[0]) - (X[2] - X[0]) * (Y[1] - Y[0]);
            if (Math.Abs(area) < 1e-9)
                continue;
            // Flat shading, two sided: the face's normal turned towards the eye.
            var i0 = t * 9;
            var a = (p[i0 + 3] - p[i0], p[i0 + 4] - p[i0 + 1], p[i0 + 5] - p[i0 + 2]);
            var b = (p[i0 + 6] - p[i0], p[i0 + 7] - p[i0 + 1], p[i0 + 8] - p[i0 + 2]);
            var nn = Cross(a, b);
            var len = Math.Sqrt(Dot(nn, nn));
            if (len < 1e-12)
                continue;
            nn = (nn.X / len, nn.Y / len, nn.Z / len);
            if (Dot(nn, e) < 0)
                nn = (-nn.X, -nn.Y, -nn.Z);
            var shade = 0.38 + 0.62 * Math.Max(0, Dot(nn, light)) + 0.12 * Math.Pow(1 - Math.Max(0, Dot(nn, e)), 2);
            float cr = 0, cg = 0, cb = 0;
            var ci = t * 9;
            if (ci + 8 < c.Count)
            {
                cr = (c[ci] + c[ci + 3] + c[ci + 6]) / 765f;
                cg = (c[ci + 1] + c[ci + 4] + c[ci + 7]) / 765f;
                cb = (c[ci + 2] + c[ci + 5] + c[ci + 8]) / 765f;
            }
            else
                cr = cg = cb = 0.75f;
            var sh = (float)shade;
            int px0 = Math.Max(0, (int)Math.Floor(Math.Min(X[0], Math.Min(X[1], X[2])))), px1 = Math.Min(bw - 1, (int)Math.Ceiling(Math.Max(X[0], Math.Max(X[1], X[2]))));
            int py0 = Math.Max(0, (int)Math.Floor(Math.Min(Y[0], Math.Min(Y[1], Y[2])))), py1 = Math.Min(bh - 1, (int)Math.Ceiling(Math.Max(Y[0], Math.Max(Y[1], Y[2]))));
            for (var py = py0; py <= py1; py++)
                for (var px = px0; px <= px1; px++)
                {
                    double qx = px + 0.5, qy = py + 0.5;
                    var w0 = ((X[1] - qx) * (Y[2] - qy) - (X[2] - qx) * (Y[1] - qy)) / area;
                    var w1 = ((X[2] - qx) * (Y[0] - qy) - (X[0] - qx) * (Y[2] - qy)) / area;
                    var w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0)
                        continue;
                    var z = (float)(w0 * Z[0] + w1 * Z[1] + w2 * Z[2]);
                    var at = py * bw + px;
                    if (z >= depth[at])
                        continue;
                    depth[at] = z;
                    rgb[at * 3] = Math.Min(1, cr * sh);
                    rgb[at * 3 + 1] = Math.Min(1, cg * sh);
                    rgb[at * 3 + 2] = Math.Min(1, cb * sh);
                }
        }
        // Down to the picture's size: each pixel the mean of the samples covered, its alpha how many were.
        var o = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                float sr = 0, sg = 0, sb = 0;
                var hit = 0;
                for (var j = 0; j < Ss; j++)
                    for (var i = 0; i < Ss; i++)
                    {
                        var at = (y * Ss + j) * bw + x * Ss + i;
                        if (depth[at] == float.MaxValue)
                            continue;
                        sr += rgb[at * 3]; sg += rgb[at * 3 + 1]; sb += rgb[at * 3 + 2];
                        hit++;
                    }
                if (hit == 0)
                    continue;
                var k = (y * w + x) * 4;
                o[k] = (byte)(sr / hit * 255);
                o[k + 1] = (byte)(sg / hit * 255);
                o[k + 2] = (byte)(sb / hit * 255);
                o[k + 3] = (byte)(255 * hit / (Ss * Ss));
            }
        return o;
    }

    private static (double X, double Y, double Z) Cross((double X, double Y, double Z) a, (double X, double Y, double Z) b) =>
        (a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    private static double Dot((double X, double Y, double Z) a, (double X, double Y, double Z) b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    private static (double X, double Y, double Z) Norm((double X, double Y, double Z) a)
    {
        var l = Math.Sqrt(Dot(a, a));
        return (a.X / l, a.Y / l, a.Z / l);
    }
}
