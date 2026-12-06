namespace CallOfSlop;

/// <summary>What a block of a building is: how it is made and shown, and what a check reads it as.</summary>
public enum BlockKind : byte { None, Slab, Roof, Foundation, Plinth, Wall, Parapet, Solid, Step, Lintel }

/// <summary>An axis-aligned block of a building: its box, what it is and its material (an index into <see cref="BuildingSolids.Materials"/>).</summary>
public readonly record struct BdBlock(double X0, double X1, double Y0, double Y1, double Z0, double Z1, BlockKind Kind, int Mat)
{
    public double Volume => (X1 - X0) * (Y1 - Y0) * (Z1 - Z0);
}

/// <summary>A block that isn't a box (a pitched roof's mass, a battered wall's foot, a ramp): a convex solid as its corners and faces.</summary>
public sealed class BdPrism
{
    public List<(double X, double Y, double Z)> P = [];
    public List<int[]> Faces = [];
    public BlockKind Kind;
    public int Mat;
    /// <summary>Faces not drawn (they lie on a face of the grid's mass and would fight it), still counted in its volume.</summary>
    public HashSet<int>? Hide;
    /// <summary>A shade on its colour (a slit's splay a tone darker, so the slit reads from afar).</summary>
    public double Shade = 1;

    /// <summary>Its volume (a fan of tetrahedra from its first corner over each face).</summary>
    public double Volume
    {
        get
        {
            var v = 0.0;
            var o = P[0];
            foreach (var f in Faces)
                for (var i = 1; i + 1 < f.Length; i++)
                {
                    var (a, b, c) = (P[f[0]], P[f[i]], P[f[i + 1]]);
                    double ax = a.X - o.X, ay = a.Y - o.Y, az = a.Z - o.Z, bx = b.X - o.X, by = b.Y - o.Y, bz = b.Z - o.Z, cx = c.X - o.X, cy = c.Y - o.Y, cz = c.Z - o.Z;
                    v += ax * (by * cz - bz * cy) - ay * (bx * cz - bz * cx) + az * (bx * cy - by * cx);
                }
            return Math.Abs(v) / 6;
        }
    }

    /// <summary>A prism: a convex section (u across, v up) laid along a line. along: 0 the section is in z-y and runs along x, 1 in x-y along z.</summary>
    public static BdPrism Extrude(IReadOnlyList<(double U, double V)> sec, int along, double a0, double a1, double uBase, double yBase, BlockKind kind, int mat)
    {
        var p = new BdPrism { Kind = kind, Mat = mat };
        var n = sec.Count;
        foreach (var a in (ReadOnlySpan<double>)[a0, a1])
            foreach (var (u, v) in sec)
                p.P.Add(along == 0 ? (a, yBase + v, uBase + u) : (uBase + u, yBase + v, a));
        p.Faces.Add([.. Enumerable.Range(0, n)]);
        p.Faces.Add([.. Enumerable.Range(n, n).Reverse()]);
        for (var i = 0; i < n; i++)
            p.Faces.Add([i, (i + 1) % n, n + (i + 1) % n, n + i]);
        return p;
    }
}

/// <summary>
/// A building design made solid (docs/sandbox/BUILDING-DESIGNER.md "How the walls grow"): every room's walls, floors, roofs, footings,
/// parapets, plinths and Solids as boxes, laid into one grid on every box's edges so that boxes that touch or overlap become one mass
/// (no face between them, no coplanar faces), with the rooms, doorways and stair wells cut out of it. The few blocks that are not
/// boxes (pitched roofs, battered feet, ramps) are <see cref="Prisms"/>. <see cref="Blocks"/> splits the mass into boxes of one kind
/// and material: the blocks a works makes and a site fits (bricks 3 and 4).
/// </summary>
public sealed partial class BuildingSolids
{
    public double[] Xs = [], Ys = [], Zs = [];
    /// <summary>Each cell's (kind, material): 0 empty, else 1 + material + 32 x kind; index (ix * Ny + iy) * Nz + iz.</summary>
    public ushort[] Cells = [];
    public int Nx, Ny, Nz;
    public List<string> Materials = [];
    public List<BdPrism> Prisms = [];
    /// <summary>Plan rectangles at a height where a prism sits on the grid: the grid's top faces under them are not drawn.</summary>
    public List<(double X0, double X1, double Z0, double Z1, double Y)> Caps = [];
    public List<BdBlock> Blocks = [];
    /// <summary>What fills the openings and sits on the mass but is not a block of it: door leaves, glass, frames, covers, liners, rings.</summary>
    public List<BdPiece> Pieces = [];

    public const int MaxMaterials = 31;

    public static ushort Code(BlockKind k, int mat) => (ushort)(1 + mat + 32 * (int)k);
    public static BlockKind KindOf(ushort c) => c == 0 ? BlockKind.None : (BlockKind)((c - 1) / 32);
    public static int MatOf(ushort c) => (c - 1) % 32;

    public ushort At(int ix, int iy, int iz) => Cells[(ix * Ny + iy) * Nz + iz];

    private readonly record struct Add(double X0, double X1, double Y0, double Y1, double Z0, double Z1, ushort Code, int Pri);
    private readonly record struct Cut(double X0, double X1, double Y0, double Y1, double Z0, double Z1);

    private static int Priority(BlockKind k) => k switch
    {
        BlockKind.Lintel => 10, BlockKind.Step => 9, BlockKind.Solid => 8, BlockKind.Parapet => 7, BlockKind.Wall => 6, BlockKind.Plinth => 5,
        BlockKind.Foundation => 4, BlockKind.Roof => 3, BlockKind.Slab => 2, _ => 0,
    };

    private int Mat(string m)
    {
        var i = Materials.FindIndex(x => x.Equals(m, StringComparison.OrdinalIgnoreCase));
        if (i >= 0)
            return i;
        if (Materials.Count >= MaxMaterials)
            return 0;
        Materials.Add(m.ToLowerInvariant());
        return Materials.Count - 1;
    }

    /// <summary>Which way is out of a room's side: (axis 0 x / 1 z, sign).</summary>
    public static (int Axis, int Sign) Out(int side) => (side < 2 ? 0 : 1, side % 2 == 0 ? -1 : 1);

    /// <summary>
    /// Builds the solids of <paramref name="d"/>. <paramref name="upTo"/> leaves out the storeys over it (a cutaway, its walls cut
    /// <paramref name="cutAbove"/> over its floor; nothing cut when that is null).
    /// </summary>
    public static BuildingSolids Build(BuildingDesign d, int upTo = int.MaxValue, double? cutAbove = null)
    {
        var s = new BuildingSolids();
        s.Mat("concrete");
        var adds = new List<Add>();
        var cuts = new List<Cut>();
        var late = new List<Add>(); // (laid after the cuts: steps in a room)
        var top = Math.Min(upTo, d.Storeys.Count - 1);
        var rooms = d.Rooms.Where(r => r.Storey <= top).ToList();
        double Floor(int k) => d.Floor(k);
        double Ceil(int k) => d.Ceiling(k);

        void Box(List<Add> to, double x0, double x1, double y0, double y1, double z0, double z1, BlockKind k, string mat)
        {
            if (x1 - x0 < 1e-4 || y1 - y0 < 1e-4 || z1 - z0 < 1e-4)
                return;
            to.Add(new Add(x0, x1, y0, y1, z0, z1, Code(k, s.Mat(mat)), Priority(k)));
        }

        // The dilated plan of a room: its box grown by each wall's thickness.
        (double X0, double X1, double Z0, double Z1) Grown(BdRoom r) => (r.X0 - r.Wall(0).Thick, r.X1 + r.Wall(1).Thick, r.Z0 - r.Wall(2).Thick, r.Z1 + r.Wall(3).Thick);

        foreach (var r in rooms)
        {
            var rt = Math.Min(r.Top, top);
            var y0 = Floor(r.Storey);
            var y1 = Ceil(rt);
            var g = Grown(r);
            // The walls: a band outside each side, its ends run on over the corners by the side walls' thickness.
            for (var side = 0; side < 4; side++)
            {
                var w = r.Wall(side);
                var (ax, sg) = Out(side);
                if (ax == 0)
                {
                    var x = sg < 0 ? r.X0 : r.X1;
                    Box(adds, Math.Min(x, x + sg * w.Thick), Math.Max(x, x + sg * w.Thick), y0, y1, g.Z0, g.Z1, BlockKind.Wall, w.Material);
                }
                else
                {
                    var z = sg < 0 ? r.Z0 : r.Z1;
                    Box(adds, g.X0, g.X1, y0, y1, Math.Min(z, z + sg * w.Thick), Math.Max(z, z + sg * w.Thick), BlockKind.Wall, w.Material);
                }
            }
            // Its floor, and the footing under its walls where no room under it carries them.
            var slab = d.Storeys[r.Storey].Slab;
            Box(adds, g.X0, g.X1, y0 - slab, y0, g.Z0, g.Z1, BlockKind.Slab, r.Walls.Material);
            var under = r.Storey > 0 ? d.Rooms.Where(o => o.Storey <= r.Storey - 1 && o.Top >= r.Storey - 1).Select(Grown).ToList() : [];
            for (var side = 0; side < 4; side++)
            {
                var w = r.Wall(side);
                var (ax, sg) = Out(side);
                double bx0, bx1, bz0, bz1;
                if (ax == 0)
                {
                    var x = sg < 0 ? r.X0 : r.X1;
                    (bx0, bx1, bz0, bz1) = (Math.Min(x, x + sg * w.Thick), Math.Max(x, x + sg * w.Thick), g.Z0, g.Z1);
                }
                else
                {
                    var z = sg < 0 ? r.Z0 : r.Z1;
                    (bx0, bx1, bz0, bz1) = (g.X0, g.X1, Math.Min(z, z + sg * w.Thick), Math.Max(z, z + sg * w.Thick));
                }
                var carried = under.Any(u => u.X0 <= bx0 + 1e-6 && u.X1 >= bx1 - 1e-6 && u.Z0 <= bz0 + 1e-6 && u.Z1 >= bz1 - 1e-6);
                if (!carried)
                    Box(adds, bx0 - d.FootOut, bx1 + d.FootOut, y0 - slab - d.FootDepth, y0 - slab, bz0 - d.FootOut, bz1 + d.FootOut, BlockKind.Foundation, w.Material);
            }
            // The room's space, cut out of everything (a neighbour's wall that reaches into it, the slabs it runs up through).
            cuts.Add(new Cut(r.X0, r.X1, y0, y1, r.Z0, r.Z1));
        }

        // Roofs: over each room's top storey where nothing stands on it (anything over it lays its own floor slab there).
        foreach (var r in rooms)
        {
            if (r.Top > top)
                continue;
            var g = Grown(r);
            var y = Ceil(r.Top);
            var covered = rooms.Any(o => o.Storey == r.Top + 1 && Overlap(Grown(o), g));
            var mat = r.Walls.Material;
            switch (r.Roof)
            {
                case "Thrown slab":
                    Box(adds, g.X0 - r.Overhang, g.X1 + r.Overhang, y, y + r.RoofThick, g.Z0 - r.Overhang, g.Z1 + r.Overhang, BlockKind.Roof, mat);
                    break;
                case "Mono-pitch" or "Gable" when !covered:
                {
                    Box(adds, g.X0, g.X1, y, y + r.RoofThick, g.Z0, g.Z1, BlockKind.Roof, mat);
                    var yb = y + r.RoofThick;
                    var acrossX = g.X1 - g.X0 <= g.Z1 - g.Z0; // (it pitches across its narrower side)
                    var o = r.Overhang;
                    double u0 = (acrossX ? g.X0 : g.Z0) - o, u1 = (acrossX ? g.X1 : g.Z1) + o;
                    double a0 = (acrossX ? g.Z0 : g.X0) - o, a1 = (acrossX ? g.Z1 : g.X1) + o;
                    var tan = Math.Tan(r.Pitch * Math.PI / 180);
                    const double fascia = 0.2;
                    var sec = r.Roof == "Gable"
                        ? new List<(double, double)> { (u0, 0), (u1, 0), (u1, fascia), ((u0 + u1) / 2, fascia + (u1 - u0) / 2 * tan), (u0, fascia) }
                        : [(u0, 0), (u1, 0), (u1, fascia + (u1 - u0) * tan), (u0, fascia)];
                    s.Prisms.Add(BdPrism.Extrude(sec, acrossX ? 1 : 0, a0, a1, 0, yb, BlockKind.Roof, s.Mat(mat)));
                    s.Caps.Add((g.X0, g.X1, g.Z0, g.Z1, yb));
                    break;
                }
                default:
                    Box(adds, g.X0, g.X1, y, y + r.RoofThick, g.Z0, g.Z1, BlockKind.Roof, mat);
                    break;
            }
        }

        // What only an outside wall has: the parapet over a flat roof, and on the ground storey the plinth band and the batter.
        foreach (var r in rooms)
            for (var side = 0; side < 4; side++)
                foreach (var (a0, a1, endLo, endHi) in Outside(d, r, side))
                {
                    var w = r.Wall(side);
                    var (ax, sg) = Out(side);
                    var face = ax == 0 ? (sg < 0 ? r.X0 : r.X1) : (sg < 0 ? r.Z0 : r.Z1);
                    var outer = face + sg * w.Thick;
                    // (an end at the room's corner runs on over the corner by the side wall's thickness)
                    var lo = a0 - (endLo ? r.Wall(ax == 0 ? 2 : 0).Thick : 0);
                    var hi = a1 + (endHi ? r.Wall(ax == 0 ? 3 : 1).Thick : 0);
                    void Band(double inner, double outr, double y0, double y1, BlockKind k, double extra)
                    {
                        double f0 = Math.Min(inner, outr), f1 = Math.Max(inner, outr);
                        double l0 = lo - (endLo ? extra : 0), l1 = hi + (endHi ? extra : 0);
                        if (ax == 0)
                            Box(adds, f0, f1, y0, y1, l0, l1, k, w.Material);
                        else
                            Box(adds, l0, l1, y0, y1, f0, f1, k, w.Material);
                    }
                    if (r.Top <= top && r.Roof == "Flat" && w.Parapet > 0 && !rooms.Any(o => o.Storey == r.Top + 1 && Overlap(Grown(o), Grown(r))))
                    {
                        var y = Ceil(r.Top) + r.RoofThick;
                        Band(face, outer, y, y + w.Parapet, BlockKind.Parapet, 0);
                    }
                    if (r.Storey != d.Ground)
                        continue;
                    var yFoot = Floor(r.Storey) - d.Storeys[r.Storey].Slab;
                    if (w.Plinth)
                        Band(face, outer + sg * WallSpec.PlinthOut, yFoot, Floor(r.Storey) + WallSpec.PlinthHeight, BlockKind.Plinth, WallSpec.PlinthOut);
                    if (w.Batter > 0)
                    {
                        // A wedge against the wall's face, its foot Batter x height out, nothing at the storey's top; its ends at the room's
                        // corners mitred, so two meet on the diagonal.
                        var yTop = Ceil(Math.Min(r.Top, top));
                        var b = w.Batter * (yTop - yFoot);
                        var foot = (w.Plinth ? WallSpec.PlinthOut : 0) + b;
                        // (opened where an opening goes through it, over the opening's outer width and its height: the wedge under a
                        // window's sill and over its head stays; its ends there are square)
                        var holes = d.Doors.Where(x => x.Room == r.Id && x.Side == side && x.Storey >= r.Storey && x.Storey <= Math.Min(r.Top, top))
                            .Select(x => (A0: x.At - x.OuterW / 2, A1: x.At + x.OuterW / 2, Y0: Floor(x.Storey) + x.Sill - (x.IsWay ? 1 : SillDrop(x, w.Thick)), Y1: Floor(x.Storey) + x.Sill + x.H))
                            .ToList();
                        var marks = new SortedSet<double> { lo, hi };
                        foreach (var hh in holes)
                        {
                            if (hh.A0 > lo && hh.A0 < hi) marks.Add(hh.A0);
                            if (hh.A1 > lo && hh.A1 < hi) marks.Add(hh.A1);
                        }
                        var cutsAlong = marks.ToList();
                        var runs = new List<(double P0, double P1, List<(double, double)> Ys)>();
                        for (var k = 0; k + 1 < cutsAlong.Count; k++)
                        {
                            double p0 = cutsAlong[k], p1 = cutsAlong[k + 1], mid = (p0 + p1) / 2;
                            var ys = new List<(double, double)> { (yFoot, yTop) };
                            foreach (var hh in holes.Where(hh => hh.A0 < mid && hh.A1 > mid))
                                ys = [.. ys.SelectMany(yr => (IEnumerable<(double, double)>)[(yr.Item1, Math.Min(yr.Item2, hh.Y0)), (Math.Max(yr.Item1, hh.Y1), yr.Item2)]).Where(yr => yr.Item2 - yr.Item1 > 0.01)];
                            if (runs.Count > 0 && Math.Abs(runs[^1].P1 - p0) < 1e-9 && runs[^1].Ys.SequenceEqual(ys))
                                runs[^1] = (runs[^1].P0, p1, ys);
                            else
                                runs.Add((p0, p1, ys));
                        }
                        foreach (var (p0, p1, ys) in runs)
                            foreach (var (ylo, yhi) in ys)
                            {
                                double Off(double y) => foot * (yTop - y) / (yTop - yFoot);
                                var c0 = endLo && Math.Abs(p0 - lo) < 1e-9;
                                var c1 = endHi && Math.Abs(p1 - hi) < 1e-9;
                                double tl = Off(ylo), th = Off(yhi);
                                double m0l = c0 ? tl : 0, m1l = c1 ? tl : 0, m0h = c0 ? th : 0, m1h = c1 ? th : 0;
                                var p = new BdPrism { Kind = BlockKind.Wall, Mat = s.Mat(w.Material), Hide = [2] };
                                (double, double, double) Pt(double along, double off, double y) => ax == 0 ? (outer + sg * off, y, along) : (along, y, outer + sg * off);
                                p.P.AddRange([Pt(p0, 0, ylo), Pt(p1, 0, ylo), Pt(p1 + m1l, tl, ylo), Pt(p0 - m0l, tl, ylo),
                                              Pt(p0, 0, yhi), Pt(p1, 0, yhi), Pt(p1 + m1h, th, yhi), Pt(p0 - m0h, th, yhi)]);
                                p.Faces.Add([0, 1, 2, 3]); // foot
                                p.Faces.Add([4, 7, 6, 5]); // top (none at the storey's top, where it runs out)
                                p.Faces.Add([0, 4, 5, 1]); // against the wall (not drawn: on the wall's face)
                                p.Faces.Add([3, 2, 6, 7]); // the sloping face
                                p.Faces.Add([0, 3, 7, 4]); // ends
                                p.Faces.Add([1, 5, 6, 2]);
                                if (th < 1e-6)
                                    p.Hide.Add(1);
                                s.Prisms.Add(p);
                            }
                    }
                }

        // Solids (plinths, buttresses, piers, ramps), cut by the rooms like the walls.
        foreach (var o in d.Solids)
        {
            if (o.Storey > top)
                continue;
            var y0 = Floor(o.Storey) - o.Down;
            if (o.Kind == "Ramp")
            {
                var along = o.Dir is 0 or 2 ? 0 : 1; // (it rises along x or along z)
                double a0 = along == 0 ? o.X0 : o.Z0, a1 = along == 0 ? o.X1 : o.Z1;
                double u0 = along == 0 ? o.Z0 : o.X0, u1 = along == 0 ? o.Z1 : o.X1;
                var up = o.Dir < 2; // (towards +x or +z)
                var hy = Floor(o.Storey) + o.Height - y0;
                var p = new BdPrism { Kind = BlockKind.Solid, Mat = s.Mat(o.Material) };
                (double, double, double) Pt(double a, double u, double y) => along == 0 ? (a, y, u) : (u, y, a);
                double hiA = up ? a1 : a0, loA = up ? a0 : a1;
                p.P.AddRange([Pt(loA, u0, y0), Pt(hiA, u0, y0), Pt(hiA, u1, y0), Pt(loA, u1, y0), Pt(hiA, u0, y0 + hy), Pt(hiA, u1, y0 + hy)]);
                p.Faces.Add([0, 1, 2, 3]);
                p.Faces.Add([1, 4, 5, 2]);
                p.Faces.Add([0, 3, 5, 4]);
                p.Faces.Add([0, 4, 1]);
                p.Faces.Add([3, 2, 5]);
                s.Prisms.Add(p);
            }
            else
                Box(adds, o.X0, o.X1, y0, Floor(o.Storey) + o.Height, o.Z0, o.Z1, BlockKind.Solid, o.Material);
        }

        // Openings (doorways, doors, windows, slits, sockets, casemates, pass-throughs) and roof rings: BuildingOpenings.cs.
        s.Openings(d, top, adds, cuts, late);

        // Stairs and ladders: the slab over them opened over the whole flight, and a stair's steps (solid under, as a poured stair).
        foreach (var k in d.Risers)
        {
            if (k.Storey >= top || k.Storey + 1 >= d.Storeys.Count)
                continue;
            var (x0, x1, z0, z1) = k.Footprint(d);
            var yTop = Floor(k.Storey + 1);
            cuts.Add(new Cut(x0, x1, yTop - d.Storeys[k.Storey + 1].Slab - 0.01, yTop + 0.01, z0, z1));
            if (k.Kind != "Stair")
                continue;
            var yb = Floor(k.Storey);
            var (n, rise) = BdRiser.Steps(yTop - yb);
            for (var i = 0; i < n; i++)
            {
                double t0 = i * BdRiser.Tread, t1 = (i + 1) * BdRiser.Tread;
                var y1 = yb + (i + 1) * rise;
                switch (k.Dir)
                {
                    case 0: Box(late, x0 + t0, x0 + t1, yb, y1, z0, z1, BlockKind.Step, "concrete"); break;
                    case 2: Box(late, x1 - t1, x1 - t0, yb, y1, z0, z1, BlockKind.Step, "concrete"); break;
                    case 3: Box(late, x0, x1, yb, y1, z1 - t1, z1 - t0, BlockKind.Step, "concrete"); break;
                    default: Box(late, x0, x1, yb, y1, z0 + t0, z0 + t1, BlockKind.Step, "concrete"); break;
                }
            }
        }

        double? cutY = cutAbove is { } ca && top < d.Storeys.Count ? Floor(top) + ca : null;
        s.Lay(adds, cuts, late, cutY);
        if (cutY is { } cy)
        {
            s.Prisms.RemoveAll(p => p.P.Any(v => v.Y > cy + 1e-6));
            s.Caps.RemoveAll(c => c.Y > cy);
            s.Pieces.RemoveAll(p => p.P.Any(v => v.Y > cy + 1e-6));
        }
        s.Blocks = s.Split();
        return s;
    }

    private static bool Overlap((double X0, double X1, double Z0, double Z1) a, (double X0, double X1, double Z0, double Z1) b) =>
        a.X0 < b.X1 - 1e-6 && b.X0 < a.X1 - 1e-6 && a.Z0 < b.Z1 - 1e-6 && b.Z0 < a.Z1 - 1e-6;

    /// <summary>
    /// The stretches of a room's side (along its wall, from its low end) that face out of the building rather than into another room on the
    /// same storey within the wall's thickness, and whether each ends at the room's corner (low end, high end).
    /// </summary>
    public static List<(double A0, double A1, bool EndLo, bool EndHi)> Outside(BuildingDesign d, BdRoom r, int side)
    {
        var w = r.Wall(side);
        var (ax, sg) = Out(side);
        double a0 = ax == 0 ? r.Z0 : r.X0, a1 = ax == 0 ? r.Z1 : r.X1;
        var face = ax == 0 ? (sg < 0 ? r.X0 : r.X1) : (sg < 0 ? r.Z0 : r.Z1);
        var probe = face + sg * (w.Thick + 0.05);
        var others = d.Rooms.Where(o => o != r && o.Storey <= r.Top && o.Top >= r.Storey).ToList();
        var cutsAt = new List<double> { a0, a1 };
        foreach (var o in others)
            foreach (var v in ax == 0 ? (ReadOnlySpan<double>)[o.Z0, o.Z1, o.Z0 - o.Wall(2).Thick, o.Z1 + o.Wall(3).Thick]
                                      : [o.X0, o.X1, o.X0 - o.Wall(0).Thick, o.X1 + o.Wall(1).Thick])
                if (v > a0 && v < a1)
                    cutsAt.Add(v);
        cutsAt.Sort();
        var list = new List<(double, double, bool, bool)>();
        for (var i = 0; i + 1 < cutsAt.Count; i++)
        {
            double lo = cutsAt[i], hi = cutsAt[i + 1];
            if (hi - lo < 1e-4)
                continue;
            var mid = (lo + hi) / 2;
            // (shared where a neighbour's room or its own wall is just past this wall: a strip the width of a party wall between two
            // rooms over the way is no outside face, and a parapet there stood as a post on the roof)
            double px = ax == 0 ? probe : mid, pz = ax == 0 ? mid : probe;
            var shared = others.Any(o => px > o.X0 - o.Wall(0).Thick + 1e-4 && px < o.X1 + o.Wall(1).Thick - 1e-4
                                       && pz > o.Z0 - o.Wall(2).Thick + 1e-4 && pz < o.Z1 + o.Wall(3).Thick - 1e-4);
            if (shared)
                continue;
            if (list.Count > 0 && Math.Abs(list[^1].Item2 - lo) < 1e-6)
                list[^1] = (list[^1].Item1, hi, list[^1].Item3, false);
            else
                list.Add((lo, hi, false, false));
        }
        for (var i = 0; i < list.Count; i++)
            list[i] = (list[i].Item1, list[i].Item2, Math.Abs(list[i].Item1 - a0) < 1e-6, Math.Abs(list[i].Item2 - a1) < 1e-6);
        return list;
    }

    private static long Mm(double v) => (long)Math.Round(v * 1000);

    private void Lay(List<Add> adds, List<Cut> cuts, List<Add> late, double? cutY)
    {
        var xs = new SortedSet<long>();
        var ys = new SortedSet<long>();
        var zs = new SortedSet<long>();
        foreach (var a in adds.Concat(late))
        {
            xs.Add(Mm(a.X0)); xs.Add(Mm(a.X1)); ys.Add(Mm(a.Y0)); ys.Add(Mm(a.Y1)); zs.Add(Mm(a.Z0)); zs.Add(Mm(a.Z1));
        }
        foreach (var c in cuts)
        {
            xs.Add(Mm(c.X0)); xs.Add(Mm(c.X1)); ys.Add(Mm(c.Y0)); ys.Add(Mm(c.Y1)); zs.Add(Mm(c.Z0)); zs.Add(Mm(c.Z1));
        }
        if (cutY is { } cy)
            ys.Add(Mm(cy));
        foreach (var c in Caps)
            ys.Add(Mm(c.Y));
        var xk = xs.ToArray();
        var yk = ys.ToArray();
        var zk = zs.ToArray();
        Xs = [.. xk.Select(v => v / 1000.0)];
        Ys = [.. yk.Select(v => v / 1000.0)];
        Zs = [.. zk.Select(v => v / 1000.0)];
        Nx = Math.Max(0, Xs.Length - 1);
        Ny = Math.Max(0, Ys.Length - 1);
        Nz = Math.Max(0, Zs.Length - 1);
        Cells = new ushort[Nx * Ny * Nz];
        if (Cells.Length == 0)
            return;
        var pri = new byte[Cells.Length];
        static (int, int) Range(long[] k, double a, double b)
        {
            int i0 = Array.BinarySearch(k, Mm(a)), i1 = Array.BinarySearch(k, Mm(b));
            if (i0 < 0) i0 = ~i0;
            if (i1 < 0) i1 = ~i1;
            return (i0, i1);
        }
        void Fill(Add a)
        {
            var (x0, x1) = Range(xk, a.X0, a.X1);
            var (y0, y1) = Range(yk, a.Y0, a.Y1);
            var (z0, z1) = Range(zk, a.Z0, a.Z1);
            for (var ix = x0; ix < x1; ix++)
                for (var iy = y0; iy < y1; iy++)
                    for (var iz = z0; iz < z1; iz++)
                    {
                        var i = (ix * Ny + iy) * Nz + iz;
                        if (a.Pri > pri[i])
                        {
                            Cells[i] = a.Code;
                            pri[i] = (byte)a.Pri;
                        }
                    }
        }
        foreach (var a in adds)
            Fill(a);
        foreach (var c in cuts)
        {
            var (x0, x1) = Range(xk, c.X0, c.X1);
            var (y0, y1) = Range(yk, c.Y0, c.Y1);
            var (z0, z1) = Range(zk, c.Z0, c.Z1);
            for (var ix = x0; ix < x1; ix++)
                for (var iy = y0; iy < y1; iy++)
                    for (var iz = z0; iz < z1; iz++)
                    {
                        var i = (ix * Ny + iy) * Nz + iz;
                        Cells[i] = 0;
                        pri[i] = 0;
                    }
        }
        foreach (var a in late)
            Fill(a);
        if (cutY is { } cut)
        {
            var (c0, _) = Range(yk, cut, cut);
            for (var ix = 0; ix < Nx; ix++)
                for (var iy = c0; iy < Ny; iy++)
                    for (var iz = 0; iz < Nz; iz++)
                        Cells[(ix * Ny + iy) * Nz + iz] = 0;
        }
    }

    /// <summary>The mass as boxes of one kind and material each: grown along x, then z, then y from each cell not yet taken.</summary>
    private List<BdBlock> Split()
    {
        var list = new List<BdBlock>();
        var taken = new bool[Cells.Length];
        int Ix(int x, int y, int z) => (x * Ny + y) * Nz + z;
        for (var iy = 0; iy < Ny; iy++)
            for (var ix = 0; ix < Nx; ix++)
                for (var iz = 0; iz < Nz; iz++)
                {
                    var i = Ix(ix, iy, iz);
                    var c = Cells[i];
                    if (c == 0 || taken[i])
                        continue;
                    var x1 = ix + 1;
                    while (x1 < Nx && Cells[Ix(x1, iy, iz)] == c && !taken[Ix(x1, iy, iz)])
                        x1++;
                    var z1 = iz + 1;
                    while (z1 < Nz && Row(ix, x1, iy, z1))
                        z1++;
                    var y1 = iy + 1;
                    while (y1 < Ny && Layer(ix, x1, y1, iz, z1))
                        y1++;
                    for (var a = ix; a < x1; a++)
                        for (var b = iy; b < y1; b++)
                            for (var e = iz; e < z1; e++)
                                taken[Ix(a, b, e)] = true;
                    list.Add(new BdBlock(Xs[ix], Xs[x1], Ys[iy], Ys[y1], Zs[iz], Zs[z1], KindOf(c), MatOf(c)));

                    bool Row(int a0, int a1, int y, int z)
                    {
                        for (var a = a0; a < a1; a++)
                            if (Cells[Ix(a, y, z)] != c || taken[Ix(a, y, z)])
                                return false;
                        return true;
                    }
                    bool Layer(int a0, int a1, int y, int b0, int b1)
                    {
                        for (var b = b0; b < b1; b++)
                            if (!Row(a0, a1, y, b))
                                return false;
                        return true;
                    }
                }
        return list;
    }

    /// <summary>Is the point inside the mass (a cell's solid, or a prism)?</summary>
    public bool SolidAt(double x, double y, double z)
    {
        int ix = Find(Xs, x), iy = Find(Ys, y), iz = Find(Zs, z);
        if (ix >= 0 && iy >= 0 && iz >= 0 && At(ix, iy, iz) != 0)
            return true;
        return false;
    }

    /// <summary>The cell index along an axis a value is in, or -1 outside the grid.</summary>
    public static int Find(double[] edges, double v)
    {
        if (edges.Length < 2 || v < edges[0] || v >= edges[^1])
            return -1;
        var i = Array.BinarySearch(edges, v);
        return i >= 0 ? i : ~i - 1;
    }
}
