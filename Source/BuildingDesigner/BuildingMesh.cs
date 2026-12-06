namespace CallOfSlop;

/// <summary>
/// The Building Designer's meshes (docs/sandbox/BUILDING-DESIGNER.md "Looks"): the solid mass of <see cref="BuildingSolids"/> as one
/// merged mesh, with no face between two solid cells (so touching blocks show one surface and nothing is coplanar), each face merged
/// with its neighbours of the same kind and material. Concrete is board-marked (buildings.md "Brutalism": bare, walls #a29e94,
/// what carries or caps #858179): its walls in 30 cm bands a shade apart, as boards leave poured concrete.
/// </summary>
public static class BuildingMesh
{
    /// <summary>The height of a board mark's band on a concrete wall.</summary>
    public const double Board = 0.3;

    /// <summary>A block's colour (RGB) by its material and whether it walls or caps (slabs, roofs, footings, steps, parapets' tops).</summary>
    public static (byte R, byte G, byte B) Colour(BlockKind k, string material)
    {
        var cap = k is BlockKind.Lintel or BlockKind.Slab or BlockKind.Roof or BlockKind.Step or BlockKind.Foundation or BlockKind.Plinth or BlockKind.Parapet;
        var hex = material switch
        {
            "concrete" => cap ? 0x858179 : 0xa29e94,
            "stone" => cap ? 0x7f786b : 0x9a9384,
            "steel" or "metal" => cap ? 0x5d656b : 0x6f777d,
            "wood" or "planks" => cap ? 0x74583a : 0x8a6a45,
            "bronze" => 0x8c6a3a,
            "copper" => 0xa8643e,
            "laminate" => 0x9a8f75,
            "glass" => 0x9fc3cf,
            "rubber" => 0x3a3a3a,
            _ => cap ? 0x7a7a72 : 0x8e8e86,
        };
        if (k == BlockKind.Foundation)
            hex = Shade(hex, 0.82);
        else if (k == BlockKind.Lintel)
            hex = Shade(hex, 0.93);
        else if (k == BlockKind.Roof)
            hex = Shade(hex, 0.86); // (a roof a tone under the walls, so its outline reads against them)
        return ((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);
    }

    private static int Shade(int hex, double f) =>
        ((int)Math.Min(255, (hex >> 16 & 255) * f) << 16) | ((int)Math.Min(255, (hex >> 8 & 255) * f) << 8) | (int)Math.Min(255, (hex & 255) * f);

    private static uint Pack(byte r, byte g, byte b, byte a = 255) => (uint)(r | g << 8 | b << 16 | a << 24);

    private static uint Pack((byte R, byte G, byte B) c, double f) => Pack((byte)Math.Min(255, c.R * f), (byte)Math.Min(255, c.G * f), (byte)Math.Min(255, c.B * f));

    /// <summary>The mass as triangles (vertex colours).</summary>
    public static DesignGeo Solid(BuildingSolids s)
    {
        var p = new List<float>();
        var c = new List<uint>();
        void Tri((double, double, double) a, (double, double, double) b, (double, double, double) d, uint col)
        {
            foreach (var (x, y, z) in (ReadOnlySpan<(double, double, double)>)[a, b, d])
            {
                p.Add((float)x);
                p.Add((float)y);
                p.Add((float)z);
                c.Add(col);
            }
        }
        void Quad((double, double, double) a, (double, double, double) b, (double, double, double) e, (double, double, double) f, uint col)
        {
            Tri(a, b, e, col);
            Tri(a, e, f, col);
        }

        int[] n = [s.Nx, s.Ny, s.Nz];
        double[][] edges = [s.Xs, s.Ys, s.Zs];
        for (var ax = 0; ax < 3; ax++)
        {
            int bAx = (ax + 1) % 3, cAx = (ax + 2) % 3;
            int nb = n[bAx], nc = n[cAx];
            if (n[ax] == 0 || nb == 0 || nc == 0)
                continue;
            var mask = new int[nb * nc];
            var used = new bool[nb * nc];
            for (var plane = 0; plane <= n[ax]; plane++)
            {
                Array.Clear(mask);
                Array.Clear(used);
                var any = false;
                for (var b = 0; b < nb; b++)
                    for (var e = 0; e < nc; e++)
                    {
                        var lo = plane > 0 ? Cell(s, ax, plane - 1, bAx, b, cAx, e) : (ushort)0;
                        var hi = plane < n[ax] ? Cell(s, ax, plane, bAx, b, cAx, e) : (ushort)0;
                        if ((lo != 0) == (hi != 0))
                            continue;
                        var up = lo != 0; // (the face looks +ax, out of the low cell)
                        if (ax == 1 && up && Capped(s, edges[bAx], edges[cAx], b, e, bAx, s.Ys[plane]))
                            continue;
                        mask[b * nc + e] = (up ? lo : hi) | (up ? 1 << 16 : 2 << 16);
                        any = true;
                    }
                if (!any)
                    continue;
                var at = edges[ax][plane];
                for (var b = 0; b < nb; b++)
                    for (var e = 0; e < nc; e++)
                    {
                        var m = mask[b * nc + e];
                        if (m == 0 || used[b * nc + e])
                            continue;
                        var e1 = e + 1;
                        while (e1 < nc && mask[b * nc + e1] == m && !used[b * nc + e1])
                            e1++;
                        var b1 = b + 1;
                        while (b1 < nb && Run(b1))
                            b1++;
                        for (var bb = b; bb < b1; bb++)
                            for (var ee = e; ee < e1; ee++)
                                used[bb * nc + ee] = true;
                        var code = (ushort)(m & 0xffff);
                        var kind = BuildingSolids.KindOf(code);
                        var mat = s.Materials[BuildingSolids.MatOf(code)];
                        var col = Colour(kind, mat);
                        double b0 = edges[bAx][b], bv1 = edges[bAx][b1], c0 = edges[cAx][e], cv1 = edges[cAx][e1];
                        (double, double, double) P(double a, double bv, double cv)
                        {
                            var v = new double[3];
                            v[ax] = a;
                            v[bAx] = bv;
                            v[cAx] = cv;
                            return (v[0], v[1], v[2]);
                        }
                        // Board marks: a concrete wall's upright face in bands of Board, a shade apart.
                        if (ax != 1 && mat == "concrete" && kind is BlockKind.Wall or BlockKind.Parapet)
                        {
                            var yAx = bAx == 1 ? 0 : 1; // (which of b, c is up)
                            double y0 = yAx == 0 ? b0 : c0, y1 = yAx == 0 ? bv1 : cv1;
                            var k0 = (int)Math.Floor(y0 / Board + 1e-6);
                            for (var k = k0; k * Board < y1 - 1e-6; k++)
                            {
                                double ya = Math.Max(y0, k * Board), yb = Math.Min(y1, (k + 1) * Board);
                                var cc = Pack(col, (k & 1) == 0 ? 1.0 : 0.972);
                                if (yAx == 0)
                                    Quad(P(at, ya, c0), P(at, yb, c0), P(at, yb, cv1), P(at, ya, cv1), cc);
                                else
                                    Quad(P(at, b0, ya), P(at, bv1, ya), P(at, bv1, yb), P(at, b0, yb), cc);
                            }
                        }
                        else
                            Quad(P(at, b0, c0), P(at, bv1, c0), P(at, bv1, cv1), P(at, b0, cv1), Pack(col, 1));

                        bool Run(int row)
                        {
                            for (var ee = e; ee < e1; ee++)
                                if (mask[row * nc + ee] != m || used[row * nc + ee])
                                    return false;
                            return true;
                        }
                    }
            }
        }

        foreach (var pr in s.Prisms)
        {
            var col = Pack(Colour(pr.Kind, s.Materials[pr.Mat]), pr.Shade);
            for (var fi = 0; fi < pr.Faces.Count; fi++)
            {
                if (pr.Hide?.Contains(fi) == true)
                    continue;
                var f = pr.Faces[fi];
                for (var i = 1; i + 1 < f.Length; i++)
                    Tri(pr.P[f[0]], pr.P[f[i]], pr.P[f[i + 1]], col);
            }
        }
        return new DesignGeo { P = [.. p], C = [.. c] }.Bound();
    }

    /// <summary>The pieces in the openings (leaves, frames, covers, liners, mounts, rings), or their glass alone; null when there are none.</summary>
    public static DesignGeo? Pieces(BuildingSolids s, bool glass)
    {
        var p = new List<float>();
        var c = new List<uint>();
        foreach (var pc in s.Pieces)
        {
            if (pc.Glass != glass)
                continue;
            var col = Rgba(pc.Hex, glass ? (byte)90 : (byte)255);
            foreach (var f in pc.Faces)
                for (var i = 1; i + 1 < f.Length; i++)
                    foreach (var (x, y, z) in (ReadOnlySpan<(double, double, double)>)[pc.P[f[0]], pc.P[f[i]], pc.P[f[i + 1]]])
                    {
                        p.Add((float)x);
                        p.Add((float)y);
                        p.Add((float)z);
                        c.Add(col);
                    }
        }
        return p.Count == 0 ? null : new DesignGeo { P = [.. p], C = [.. c] }.Bound();
    }

    private static ushort Cell(BuildingSolids s, int ax, int a, int bAx, int b, int cAx, int c)
    {
        Span<int> i = stackalloc int[3];
        i[ax] = a;
        i[bAx] = b;
        i[cAx] = c;
        return s.At(i[0], i[1], i[2]);
    }

    /// <summary>Is a top face under a prism's foot (its cell's middle in a cap's plan at that height)?</summary>
    private static bool Capped(BuildingSolids s, double[] eb, double[] ec, int b, int e, int bAx, double y)
    {
        if (s.Caps.Count == 0)
            return false;
        // (ax is y: b is z, c is x)
        var z = (eb[b] + eb[b + 1]) / 2;
        var x = (ec[e] + ec[e + 1]) / 2;
        foreach (var cap in s.Caps)
            if (Math.Abs(cap.Y - y) < 1e-4 && x > cap.X0 && x < cap.X1 && z > cap.Z0 && z < cap.Z1)
                return true;
        return false;
    }

    /// <summary>Every block's edges as lines (the joints a works and a site see), a shade under the faces.</summary>
    public static DesignGeo Joints(BuildingSolids s)
    {
        var p = new List<float>();
        var col = new List<uint>();
        var c = Pack(40, 44, 48, 255);
        void L(double x0, double y0, double z0, double x1, double y1, double z1)
        {
            p.Add((float)x0); p.Add((float)y0); p.Add((float)z0);
            p.Add((float)x1); p.Add((float)y1); p.Add((float)z1);
            col.Add(c);
            col.Add(c);
        }
        foreach (var k in s.Blocks)
        {
            foreach (var y in (ReadOnlySpan<double>)[k.Y0, k.Y1])
            {
                L(k.X0, y, k.Z0, k.X1, y, k.Z0); L(k.X1, y, k.Z0, k.X1, y, k.Z1);
                L(k.X1, y, k.Z1, k.X0, y, k.Z1); L(k.X0, y, k.Z1, k.X0, y, k.Z0);
            }
            L(k.X0, k.Y0, k.Z0, k.X0, k.Y1, k.Z0); L(k.X1, k.Y0, k.Z0, k.X1, k.Y1, k.Z0);
            L(k.X1, k.Y0, k.Z1, k.X1, k.Y1, k.Z1); L(k.X0, k.Y0, k.Z1, k.X0, k.Y1, k.Z1);
        }
        foreach (var pr in s.Prisms)
            foreach (var f in pr.Faces)
                for (var i = 0; i < f.Length; i++)
                {
                    var (a, b) = (pr.P[f[i]], pr.P[f[(i + 1) % f.Length]]);
                    L(a.X, a.Y, a.Z, b.X, b.Y, b.Z);
                }
        return new DesignGeo { P = [.. p], C = [.. col], Lines = true }.Bound();
    }

    /// <summary>Boxes as triangles in one colour (a room's floor tint, a pick, a handle).</summary>
    public static DesignGeo Boxes(IEnumerable<(double X0, double X1, double Y0, double Y1, double Z0, double Z1)> boxes, uint col)
    {
        var p = new List<float>();
        var c = new List<uint>();
        foreach (var (x0, x1, y0, y1, z0, z1) in boxes)
        {
            (double, double, double)[] v = [(x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1), (x0, y1, z0), (x1, y1, z0), (x1, y1, z1), (x0, y1, z1)];
            int[][] faces = [[0, 1, 2, 3], [4, 7, 6, 5], [0, 4, 5, 1], [1, 5, 6, 2], [2, 6, 7, 3], [3, 7, 4, 0]];
            foreach (var f in faces)
                foreach (var i in (ReadOnlySpan<int>)[f[0], f[1], f[2], f[0], f[2], f[3]])
                {
                    p.Add((float)v[i].Item1);
                    p.Add((float)v[i].Item2);
                    p.Add((float)v[i].Item3);
                    c.Add(col);
                }
        }
        return new DesignGeo { P = [.. p], C = [.. c] }.Bound();
    }

    /// <summary>Line segments in one colour.</summary>
    public static DesignGeo Lines(IEnumerable<(float X0, float Y0, float Z0, float X1, float Y1, float Z1)> segs, uint col)
    {
        var p = new List<float>();
        var c = new List<uint>();
        foreach (var (x0, y0, z0, x1, y1, z1) in segs)
        {
            p.AddRange([x0, y0, z0, x1, y1, z1]);
            c.Add(col);
            c.Add(col);
        }
        return new DesignGeo { P = [.. p], C = [.. c], Lines = true }.Bound();
    }

    public static uint Rgba(int hex, byte a = 255) => Pack((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex, a);
}
