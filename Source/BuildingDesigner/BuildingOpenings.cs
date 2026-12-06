namespace CallOfSlop;

/// <summary>
/// What fills an opening or sits on the mass without being a block of it (a door's leaf, glass and its frame, a socket's blanking
/// cover, a pass-through's liner, a casemate's mount, a roof's turret ring): a convex solid as corners and faces, in one colour.
/// Brief 3 makes them real parts on the body; here they are drawn.
/// </summary>
public sealed class BdPiece
{
    public List<(double X, double Y, double Z)> P = [];
    public List<int[]> Faces = [];
    public int Hex;
    public bool Glass;
    public string What = "";
    /// <summary>A leaf that opens (brief 3: an event door on the body): 0 not one, 1 swings by <see cref="Amount"/> degrees about <see cref="Axis"/> through <see cref="Pivot"/>, 2 slides <see cref="Amount"/> m along it.</summary>
    public int Opens;
    public int Axis; // a direction: 0 +x, 1 -x, 2 +y, 3 -y, 4 +z, 5 -z (as a part file's)
    public (double X, double Y, double Z) Pivot;
    public double Amount;

    public static BdPiece Box(double x0, double x1, double y0, double y1, double z0, double z1, int hex, string what, bool glass = false)
    {
        var p = new BdPiece { Hex = hex, What = what, Glass = glass };
        p.P.AddRange([(x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1), (x0, y1, z0), (x1, y1, z0), (x1, y1, z1), (x0, y1, z1)]);
        p.Faces.AddRange([[0, 1, 2, 3], [4, 7, 6, 5], [0, 4, 5, 1], [1, 5, 6, 2], [2, 6, 7, 3], [3, 7, 4, 0]]);
        return p;
    }
}

public sealed partial class BuildingSolids
{
    public const int LeafHex = 0x4f5a54, MetalHex = 0x5d656b, LinerHex = 0x6f777d, GlassHex = 0x9fc3cf, GunHex = 0x484d52, RingHex = 0x585f66;

    /// <summary>
    /// Cuts every opening through its wall (brief 2): the hole as deep as the wall, its reveal the block's own faces, never wider than
    /// what fills it; the dress that isn't a box (a slit's splay, a casemate's mouth, a window's sloped sill) as prisms that draw only
    /// their own faces; a lintel over a hole wider than <see cref="BdDoor.LintelSpan"/>; the pieces that fill it. Then the roof rings.
    /// </summary>
    private void Openings(BuildingDesign d, int top, List<Add> adds, List<Cut> cuts, List<Add> late)
    {
        foreach (var x in d.Doors)
        {
            if (d.Room(x.Room) is not { } r || x.Storey > top || x.Storey >= d.Storeys.Count)
                continue;
            var w = r.Wall(x.Side);
            var t = w.Thick;
            var (ax, sg) = Out(x.Side);
            var face = ax == 0 ? (sg < 0 ? r.X0 : r.X1) : (sg < 0 ? r.Z0 : r.Z1);
            var yf = d.Floor(x.Storey);
            var yb = yf + x.Sill;
            var yt = yb + x.H;
            var outD = t + WallSpec.PlinthOut + 0.02; // (past the wall, a plinth band and a footing's lip)
            var mat = Mat(w.Material);

            // depth d is out from the room's face (0) through the wall (t); a is along the wall
            (double, double, double) Pt(double dd, double a, double y) => ax == 0 ? (face + sg * dd, y, a) : (a, y, face + sg * dd);
            (double, double) Across(double d0, double d1) => (Math.Min(face + sg * d0, face + sg * d1), Math.Max(face + sg * d0, face + sg * d1));
            void CutD(double d0, double d1, double a0, double a1, double y0, double y1)
            {
                var (c0, c1) = Across(d0, d1);
                cuts.Add(ax == 0 ? new Cut(c0, c1, y0, y1, a0, a1) : new Cut(a0, a1, y0, y1, c0, c1));
            }
            void Piece(double d0, double d1, double a0, double a1, double y0, double y1, int hex, string what, bool glass = false)
            {
                if (d1 - d0 < 1e-4 || a1 - a0 < 1e-4 || y1 - y0 < 1e-4)
                    return;
                var (c0, c1) = Across(d0, d1);
                Pieces.Add(ax == 0 ? BdPiece.Box(c0, c1, y0, y1, a0, a1, hex, what, glass) : BdPiece.Box(a0, a1, y0, y1, c0, c1, hex, what, glass));
            }
            // A triangle in (depth, along), stood from y0 to y1; draw says which of its five faces show (bottom, top, then the three sides).
            void Splay((double D, double A) p, (double D, double A) q, (double D, double A) u, double y0, double y1, bool[] draw)
            {
                var pr = new BdPrism { Kind = BlockKind.Wall, Mat = mat, Hide = [], Shade = 0.72 };
                pr.P.AddRange([Pt(p.D, p.A, y0), Pt(q.D, q.A, y0), Pt(u.D, u.A, y0), Pt(p.D, p.A, y1), Pt(q.D, q.A, y1), Pt(u.D, u.A, y1)]);
                pr.Faces.AddRange([[0, 1, 2], [3, 5, 4], [0, 3, 4, 1], [1, 4, 5, 2], [2, 5, 3, 0]]);
                for (var i = 0; i < 5; i++)
                    if (!draw[i])
                        pr.Hide.Add(i);
                Prisms.Add(pr);
            }

            double a0 = x.At - x.CutW / 2, a1 = x.At + x.CutW / 2;
            const double e = 0.003; // (a piece stands this far off a face it would otherwise lie on)
            switch (x.Kind)
            {
                case "Window":
                {
                    CutD(-0.01, outD, a0, a1, yb, yt);
                    var g = x.Depth * t;
                    var drop = SillDrop(x, t);
                    if (drop > 0)
                    {
                        {
                            // (cut to the wall's face only: a plinth band under a low sill keeps its own face)
                            CutD(g, t, a0, a1, yb - drop, yb);
                            var pr = new BdPrism { Kind = BlockKind.Wall, Mat = mat, Hide = [1, 2, 3, 4] };
                            pr.P.AddRange([Pt(g, a0, yb), Pt(t, a0, yb - drop), Pt(g, a0, yb - drop), Pt(g, a1, yb), Pt(t, a1, yb - drop), Pt(g, a1, yb - drop)]);
                            pr.Faces.AddRange([[0, 1, 4, 3], [1, 2, 5, 4], [0, 3, 5, 2], [0, 2, 1], [3, 4, 5]]);
                            Prisms.Add(pr);
                        }
                    }
                    var f = Math.Min(x.Frame, Math.Min(x.W, x.H) / 3);
                    double g0 = Math.Max(e, g - 0.04), g1 = Math.Min(t - e, g + 0.04);
                    if (g1 - g0 < 0.02)
                        (g0, g1) = (Math.Max(e, Math.Min(g, t - 0.02 - e)), Math.Max(e, Math.Min(g, t - 0.02 - e)) + 0.02);
                    Piece(g0, g1, a0 + e, a1 - e, yb + e, yb + e + f, MetalHex, "frame");
                    Piece(g0, g1, a0 + e, a1 - e, yt - e - f, yt - e, MetalHex, "frame");
                    Piece(g0, g1, a0 + e, a0 + e + f, yb + e + f, yt - e - f, MetalHex, "frame");
                    Piece(g0, g1, a1 - e - f, a1 - e, yb + e + f, yt - e - f, MetalHex, "frame");
                    var gm = (g0 + g1) / 2;
                    Piece(gm - 0.008, gm + 0.008, a0 + e + f + 0.002, a1 - e - f - 0.002, yb + e + f + 0.002, yt - e - f - 0.002, GlassHex, "glass", true);
                    break;
                }
                case "Slit":
                {
                    // Narrow outside (W), splayed to Splay at the room's face: a person shoots out, a body doesn't fit.
                    CutD(-0.01, t + 0.01, a0, a1, yb, yt);
                    double ow = x.W / 2, iw = Math.Max(x.W, x.Splay) / 2;
                    foreach (var sgn in (ReadOnlySpan<int>)[-1, 1])
                        Splay((0, x.At + sgn * iw), (t, x.At + sgn * iw), (t, x.At + sgn * ow), yb, yt, [false, false, false, true, true]);
                    break;
                }
                case "Casemate":
                {
                    // A gun's hole (W) at the room's face, opening out to its mouth (Splay) at the outer face.
                    CutD(-0.01, outD, a0, a1, yb, yt);
                    double gw = x.W / 2, mw = Math.Max(x.W, x.Splay) / 2;
                    foreach (var sgn in (ReadOnlySpan<int>)[-1, 1])
                        Splay((0, x.At + sgn * gw), (0, x.At + sgn * mw), (t, x.At + sgn * mw), yb, yt, [false, false, true, false, true]);
                    // The mount (a stand-in until brief 3 fits the Weapon Designer's mount): a body on a pedestal behind the hole, its barrel through it.
                    var ym = yb + x.H / 2;
                    Piece(-1.3, -0.25, x.At - 0.35, x.At + 0.35, ym - 0.3, ym + 0.3, GunHex, "mount");
                    Piece(-0.95, -0.55, x.At - 0.18, x.At + 0.18, yf + e, ym - 0.3, GunHex, "mount");
                    var bl = Math.Min(0.07, x.H / 4);
                    Piece(-0.25, t * 0.8, x.At - bl, x.At + bl, ym - bl, ym + bl, GunHex, "mount");
                    break;
                }
                case "Socket":
                {
                    // A well cut in from the outer face as deep as the module needs; deeper than the wall it goes through (a Checks warning).
                    CutD(Math.Max(-0.01, t - x.Well), outD, a0, a1, yb, yt);
                    if (x.Cover)
                        Piece(t - 0.04, t - e, a0 + e, a1 - e, yb + e, yt - e, MetalHex, "cover");
                    break;
                }
                case "Pass-through":
                {
                    // A lined hole: a steel sleeve standing 2 cm proud of both faces.
                    CutD(-0.01, outD, a0, a1, yb, yt);
                    var l = Math.Min(0.025, Math.Min(x.W, x.H) / 5);
                    Piece(-0.02, t + 0.02, a0 + e, a1 - e, yb + e, yb + e + l, LinerHex, "liner");
                    Piece(-0.02, t + 0.02, a0 + e, a1 - e, yt - e - l, yt - e, LinerHex, "liner");
                    Piece(-0.02, t + 0.02, a0 + e, a0 + e + l, yb + e + l, yt - e - l, LinerHex, "liner");
                    Piece(-0.02, t + 0.02, a1 - e - l, a1 - e, yb + e + l, yt - e - l, LinerHex, "liner");
                    break;
                }
                default:
                {
                    // Doorway, door, vehicle door: from the floor, out past the plinth.
                    CutD(-0.01, outD, a0, a1, yb, yt);
                    if (x.Kind == "Door" || (x.Kind == "Vehicle door" && x.Style == "Roller"))
                    {
                        var dl = Math.Clamp(x.Depth * t, 0.04, Math.Max(0.04, t - 0.04));
                        var leaf = x.Kind == "Door" ? 0.03 : 0.02;
                        Piece(dl - leaf, dl + leaf, a0 + 0.005, a1 - 0.005, yb + 0.01, yt - 0.005, LeafHex, x.Kind == "Door" ? "leaf" : "shutter");
                        var lp = Pieces[^1];
                        if (x.Kind == "Door")
                        {
                            // Hinged at its near end (the handle's at the far one), swinging a quarter turn into the room.
                            (lp.Opens, lp.Axis, lp.Amount, lp.Pivot) = (1, 2, ax == 0 ? -sg * 90 : sg * 90, Pt(dl - leaf, a0 + 0.005, yb + 0.01));
                        }
                        else
                            (lp.Opens, lp.Axis, lp.Amount, lp.Pivot) = (2, 2, Math.Max(0.05, Math.Min(x.H - 0.1, 20)), Pt(dl, x.At, yb)); // (a roller shutter runs up into its box)
                        if (x.Kind == "Door")
                            Piece(dl - leaf - 0.06, dl - leaf, a1 - 0.16, a1 - 0.08, yb + 1.0, yb + 1.05, MetalHex, "handle");
                        else
                            Piece(-0.45, -e, a0 - 0.1, a1 + 0.1, yt, Math.Min(yt + 0.45, yf + x.Headroom(d) - e), MetalHex, "shutter box");
                    }
                    else if (x.Kind == "Vehicle door")
                    {
                        // A sliding leaf just inside the room, on a rail over the hole that runs on past it to where the leaf parks.
                        double lo = (x.Side < 2 ? r.Z0 : r.X0), hi = (x.Side < 2 ? r.Z1 : r.X1);
                        var park = a1 + x.W <= hi ? 1 : -1;
                        Piece(-0.1, -0.04, a0 - 0.05, a1 + 0.05, yb + 0.01, yt + 0.02, LeafHex, "leaf");
                        {
                            // (slides along the wall to where it parks)
                            var lp = Pieces[^1];
                            var dir = ax == 0 ? (park > 0 ? 4 : 5) : (park > 0 ? 0 : 1);
                            (lp.Opens, lp.Axis, lp.Amount, lp.Pivot) = (2, dir, Math.Min(x.W + 0.1, 20), Pt(-0.07, x.At, yb));
                        }
                        double r0 = park > 0 ? a0 - 0.05 : Math.Max(lo, a0 - x.W), r1 = park > 0 ? Math.Min(hi, a1 + x.W) : a1 + 0.05;
                        Piece(-0.14, -e, r0, r1, yt + 0.03, yt + 0.14, MetalHex, "rail");
                    }
                    break;
                }
            }

            // A lintel over a wide hole (Sean's decision 5): a beam block through the wall, bearing 30 cm each side, as deep as the span wants.
            if (x.CutW > BdDoor.LintelSpan && Lintel(d, x) is var (ly0, ly1) && ly1 - ly0 > 0.149)
            {
                double lo = (x.Side < 2 ? r.Z0 : r.X0) - r.Wall(x.Side < 2 ? 2 : 0).Thick, hi = (x.Side < 2 ? r.Z1 : r.X1) + r.Wall(x.Side < 2 ? 3 : 1).Thick;
                double b0 = Math.Max(lo, a0 - 0.3), b1 = Math.Min(hi, a1 + 0.3);
                var (c0, c1) = Across(0, t);
                var code = Code(BlockKind.Lintel, mat);
                adds.Add(ax == 0 ? new Add(c0, c1, ly0, ly1, b0, b1, code, Priority(BlockKind.Lintel)) : new Add(b0, b1, ly0, ly1, c0, c1, code, Priority(BlockKind.Lintel)));
            }
        }

        foreach (var g in d.Rings)
        {
            if (d.Room(g.Room) is not { } r || r.Top > top || r.Roof is not ("Flat" or "Thrown slab"))
                continue;
            if (d.Rooms.Any(o => o.Storey == r.Top + 1 && o.X0 < g.X + g.D / 2 && o.X1 > g.X - g.D / 2 && o.Z0 < g.Z + g.D / 2 && o.Z1 > g.Z - g.D / 2))
                continue;
            var y = d.Ceiling(r.Top);
            var yr = y + r.RoofThick;
            var h = g.HoleHalf;
            cuts.Add(new Cut(g.X - h, g.X + h, y - 0.01, yr + 0.01, g.Z - h, g.Z + h));
            Ring(g.X, g.Z, h * 0.85, g.D / 2, yr + 0.003, yr + 0.3);
        }
    }

    /// <summary>How far a window's sloped sill falls outside its glass: 15 degrees to the outer face (rain runs off), at most 15 cm; 0 none.</summary>
    public static double SillDrop(BdDoor x, double t)
    {
        var outer = t - x.Depth * t;
        if (x.Kind != "Window" || !x.SlopedSill || outer <= 0.05)
            return 0;
        var drop = Math.Min(Math.Min(outer * Math.Tan(15 * Math.PI / 180), 0.15), Math.Max(0, x.Sill - 0.05));
        return drop > 0.005 ? drop : 0;
    }

    /// <summary>A lintel's height over an opening (its foot at the hole's head, at most up to the storey's ceiling).</summary>
    public static (double Y0, double Y1) Lintel(BuildingDesign d, BdDoor x)
    {
        var y0 = d.Floor(x.Storey) + x.Sill + x.H;
        var want = Math.Clamp(0.2 + 0.1 * x.CutW, 0.3, 0.9);
        return (y0, Math.Min(y0 + want, d.Floor(x.Storey) + x.Headroom(d)));
    }

    /// <summary>A round ring as 24 short straight segments, each a convex piece.</summary>
    private void Ring(double cx, double cz, double ri, double ro, double y0, double y1)
    {
        const int n = 24;
        for (var i = 0; i < n; i++)
        {
            double t0 = i * 2 * Math.PI / n, t1 = (i + 1) * 2 * Math.PI / n;
            var p = new BdPiece { Hex = RingHex, What = "ring" };
            foreach (var y in (ReadOnlySpan<double>)[y0, y1])
                p.P.AddRange([(cx + ri * Math.Cos(t0), y, cz + ri * Math.Sin(t0)), (cx + ro * Math.Cos(t0), y, cz + ro * Math.Sin(t0)),
                              (cx + ro * Math.Cos(t1), y, cz + ro * Math.Sin(t1)), (cx + ri * Math.Cos(t1), y, cz + ri * Math.Sin(t1))]);
            p.Faces.AddRange([[0, 1, 2, 3], [4, 7, 6, 5], [1, 5, 6, 2], [3, 7, 4, 0]]);
            Pieces.Add(p);
        }
    }
}
