using System.Text;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// Everything the designer shows and checks, worked out from a design: the hull skins (cut where bodies meet), the pieces where they sit, the
/// rooms and their doors, each socket's link to its room, the issues and the totals. Written as one JSON object for the page.
/// </summary>
public static partial class DesignScene
{
    /// <summary>The build's modes and caches (BuildContext.cs): the session's while it builds, else this thread's own.</summary>
    private static BuildContext Ctx => BuildContext.Current;

    /// <summary><see cref="BuildContext.Holes"/>: false while a piece is being dragged.</summary>
    public static bool Holes => Ctx.Holes;

    /// <summary><see cref="BuildContext.Light"/>: true while a room or a piece is being dragged (no hull meshes).</summary>
    public static bool Light => Ctx.Light;

    /// <summary><see cref="BuildContext.RoomView"/>: the room the page's Interior tab shows, or null.</summary>
    public static (int Room, bool Connected)? RoomView => Ctx.RoomView;

    /// <summary>A problem the Checks list shows. <paramref name="Fix"/> is an editor command that repairs it safely and <paramref name="FixLabel"/>
    /// its button's words (DesignFixes.cs); both empty when it needs the player's eye. <paramref name="Alone"/>: a fix that adds to the
    /// ship (a room, a connector), made from its own button only, never by Fix all. <paramref name="Jump"/>: for a problem of the whole ship
    /// (no <paramref name="What"/>), where the editor goes to fix it by hand (usability step 7): "group:G" the Exterior gallery filtered to G,
    /// "kind:K" the gallery holding piece kind K, "room:K" the Interior tab with room kind K armed to draw. <paramref name="Fit"/>: what was
    /// measured against which limit, and where (Tolerances.cs), for a check that measures.</summary>
    public sealed record Issue(string Level, string Text, string What, string Fix = "", string FixLabel = "", bool Alone = false, string Jump = "", Fit? Fit = null);

    public sealed class Check
    {
        public readonly List<Issue> Issues = [];
        public readonly Dictionary<int, bool> RoomOk = [];
        public readonly Dictionary<int, bool> PieceOk = [];
        public readonly List<(double[] A, double[] B, bool Ok, double Shaft, bool Service, double[] N, string Sock)> Links = [];
        public readonly List<Opening> Doors = [];
        /// <summary>The ways aboard a socket piece cut (each one an entry of <see cref="Doors"/>, by reference): the piece that cut it.</summary>
        public readonly Dictionary<Opening, Piece> SocketWays = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<int, bool> RiserOk = [];
        public readonly List<(int Id, double[] At, double[] S0, double[] S1)> Placed = [];
        public readonly HashSet<int> Reached = [];
        /// <summary>Each room's neighbours through a door, a shaft or a riser (what Room view's connected rooms are).</summary>
        public Dictionary<int, List<int>> Joined = [];
        /// <summary>Each passage through an arm as laid (null where it can't be).</summary>
        public readonly List<(Passage K, PassageLay? L)> Passages = [];
        /// <summary>
        /// Every way air (and a person) can go between two rooms, or from a room out of the ship, as <see cref="Run"/> finds it (the game's
        /// pressurised rooms read it: DesignParts.Air.cs). <see cref="Way.B"/> 0 is outside.
        /// </summary>
        public readonly List<Way> Ways = [];
    }

    /// <summary>
    /// A way between rooms <see cref="A"/> and <see cref="B"/> (room ids; B 0: out of the ship): a doorway (<see cref="Door"/> the placed
    /// door's id, 0 for one the designer adds), a window between rooms (Door its id), a shaft's hole, a riser's well (<see cref="Riser"/>), a
    /// passage's end (<see cref="Passage"/>) or a socket's way aboard (<see cref="Piece"/>). <see cref="Q"/> is its entry in
    /// <see cref="Check.Doors"/> (the very array, or null), <see cref="At"/> where it is, <see cref="Area"/> its opening, m2.
    /// </summary>
    public sealed record Way(string Kind, int A, int B, Opening? Q, double[] At, double Area, int Door = 0, int Riser = 0, int Passage = 0, int Piece = 0);

    // ---- where a piece sits

    public readonly record struct Place(double[] O, double[] X, double[] Y, double[] Z);

    public static Place Where(HullBody h, Piece p)
    {
        var cx = Placement.BodyX(h, p);
        double[] o, y, z;
        switch (p.Surface)
        {
            case "aft":
                o = [cx + p.U, h.Y + p.V, h.Z + h.Back];
                y = [0, 0, 1];
                z = [0, 1, 0];
                break;
            case "fore":
                o = [cx + p.U, h.Y + p.V, h.Z + h.Front];
                y = [0, 0, -1];
                z = [0, 1, 0];
                break;
            default:
                var s = h.OnSkin(p.Z, p.T, p.Side);
                o = [cx + s.X, h.Y + s.Y, h.Z + s.Z];
                y = [s.Nx, s.Ny, 0];
                z = [0, 0, -1];
                // A window lies on its skin's slope along the hull too (Karl, 2026-12-01: on a nose sloping 55 deg a window stood level, its
                // glass stretched and its frame laid off the hull where the skin fell away past the reach of its cast): its Z runs down the
                // skin's line at its t fore and aft, its Y out of the skin square to that.
                // So does a socket plate (Sean, 2026-12-04: tilted to follow the skin, DesignSocketPads), unless it sits back in a well.
                if ((PieceKinds.Find(p.Kind) is { Socket: "window" } || p.Recess <= 0 && DesignSocketPads.Tilts(p.Kind)) && SkinRun(h, p) is { } run)
                {
                    var x0 = Cross(y, z);
                    z = run;
                    y = Cross(z, x0);
                }
                break;
        }
        var x = Cross(y, z);
        // A piece with an up and a down (a gangway, a ladder) is turned about its normal on the port side, so its X stays up.
        if (p.Side < 0 && p.Surface == "skin" && p.Kind is "Gangway" or "Boarding ladder")
        {
            x = [-x[0], -x[1], -x[2]];
            z = [-z[0], -z[1], -z[2]];
        }
        if (p.Turn != 0)
        {
            var a = p.Turn * Math.PI / 180;
            double c = Math.Cos(a), sn = Math.Sin(a);
            var x2 = new[] { x[0] * c + z[0] * sn, x[1] * c + z[1] * sn, x[2] * c + z[2] * sn };
            var z2 = new[] { z[0] * c - x[0] * sn, z[1] * c - x[1] * sn, z[2] * c - x[2] * sn };
            (x, z) = (x2, z2);
        }
        return new Place(o, x, y, z);
    }

    /// <summary>
    /// The skin's line fore (towards -z) through a skin piece's point, at its t, square to the ring's run there (a unit vector); null where
    /// the skin runs straight along z (within half a degree), so a piece on a straight hull keeps its place exactly.
    /// </summary>
    private static double[]? SkinRun(HullBody h, Piece p)
    {
        const double e = 0.05;
        double z0 = Math.Max(h.Front, p.Z - e), z1 = Math.Min(h.Back, p.Z + e);
        if (z1 - z0 < 1e-6)
            return null;
        var (a, b) = (h.OnSkin(z0, p.T, p.Side), h.OnSkin(z1, p.T, p.Side));
        var s = h.OnSkin(p.Z, p.T, p.Side);
        // (along the ring's run, x0, nothing: the run fore is kept square to it, so the piece's X stays on the ring)
        double rx = -s.Ny, ry = s.Nx;
        double[] v = [a.X - b.X, a.Y - b.Y, a.Z - b.Z];
        var along = v[0] * rx + v[1] * ry;
        v[0] -= along * rx;
        v[1] -= along * ry;
        var l = Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);
        if (l < 1e-9 || -v[2] / l > Math.Cos(0.5 * Math.PI / 180))
            return null;
        return [v[0] / l, v[1] / l, v[2] / l];
    }

    private static double[] Cross(double[] a, double[] b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];

    /// <summary>The world points of a piece and its copies (<see cref="Placement"/>), each with its way out of the skin.</summary>
    public static IEnumerable<(double[] At, double[] N)> Spots(ShipDesign d, Piece p)
    {
        var h = d.Hull(p.Hull);
        if (h is null)
            yield break;
        if (p.At is { } fa)
        {
            // Placed on its room's floor in the Plan tab: that point alone (no skin spot, no twin).
            yield return (fa, d.Stacked ? [0, 0, -1] : [0, 1, 0]);
            yield break;
        }
        foreach (var c in Placement.Copies(h, p))
            yield return (c.W.O, c.W.Y);
    }

    // ---- hull meshes

    /// <summary>The skin of one copy of a body: the side facets, the keel and the spine, each band a little toned so the stations show; cut where it meets a body set to cut.</summary>
    public static (DesignMesh Skin, DesignMesh Fore, DesignMesh Aft) HullMesh(ShipDesign d, HullBody h, int copy)
    {
        var (s, f, a, sc, fc, ac) = HullMeshes(d, h, copy);
        s.P.AddRange(sc.P); s.C.AddRange(sc.C);
        f.P.AddRange(fc.P); f.C.AddRange(fc.C);
        a.P.AddRange(ac.P); a.C.AddRange(ac.C);
        return (s, f, a);
    }

    /// <summary>One copy's skin and end caps, and their cladding apart (the page draws cladding in its own material).</summary>
    public static (DesignMesh Skin, DesignMesh Fore, DesignMesh Aft, DesignMesh SkinClad, DesignMesh ForeClad, DesignMesh AftClad) HullMeshes(ShipDesign d, HullBody h, int copy)
    {
        var skin = new DesignMesh();
        var skinClad = new DesignMesh();
        var foreClad = new DesignMesh();
        var aftClad = new DesignMesh();
        var fore = new DesignMesh();
        var aft = new DesignMesh();
        var cx = h.CopyX(copy);
        var (bx0, bx1, by0, by1, bz0, bz1) = h.Bounds();
        // The bodies that cut this one, each with its box, so a facet only tests (and is only cut finely by) those its own box meets.
        var cutters = d.Hulls.Where(o => o != h && (o.Cut || h.Cut)).SelectMany(o => Enumerable.Range(0, o.Copies).Select(c => (B: o, Box: CopyBox(o, c)))).Where(o => Overlap(o.Box, (bx0, bx1, by0, by1, bz0, bz1))).ToList();
        var near = new List<HullBody>();
        // The openings the sockets on this copy cut through the skin (each a frame and its half sizes).
        var holes = new List<(Place W, double Hx, double Hz, bool Round, List<(double U, double V)>? Poly)>(); // (Poly: a shaped window's outline, in X and Z)
        var holeCut = new List<(double Gap, double Band, bool CladOnly)>();
        var holeBand = new Dictionary<int, (double Lo, double Hi)?>(); // (a merged window's slice along its cut, when it curves past the plain cut's reach)
        var glazed = new List<(Cutout K, (double Gap, double Band, bool CladOnly) How)>(); // (glazed windows' cuts on this copy, in their skins' frames)
        var trims = new List<int>(); // (the holes a round mount's cladding clearance makes: a trim ring goes over the plates' cut edge, PieceWeapons.TrimRing)
        foreach (var p in Holes ? d.Pieces : [])
        {
            if (p.Id == Ctx.HoleSkip || p.Hull != h.Id || PieceKinds.Find(p.Kind) is not { } pk || PieceDocking.FootprintOf(p, pk) is not { } op)
                continue;
            var fo = pk.Opening is null;
            var hs = p.Size * p.Hole;
            // (a hull window's cladding stops at its own frame, FrameW (Sean, 2026-12-04: the bezel's width is the player's): a glazed one's
            // frame is FrameW x its hole; a flat one's keeps the old 0.15 x its size and hole at the default width)
            var cut = (p.Gap, fo ? 0 : (Glazed(p, h) ? p.FrameW * hs / Math.Max(0.05, p.Size) : 0.15 * hs * (DesignWindowPieces.Is(p) ? p.FrameW / DesignWindowPieces.FrameBand : 1)) + p.Clad, fo);
            // Its copies on this body (Placement): its own and its mirror twin's, or on the other body of a pair, their twins across the ship.
            var here = Enumerable.Range(0, Placement.Count(h, p)).Where(k => Placement.BodyOf(h, p, k) == copy).ToArray();
            if (here.Length == 0)
                continue;
            void AddCut(Place pw, double hx, double hz, bool round, (double, double, bool) how, List<(double U, double V)>? poly = null, (double Lo, double Hi)? band = null)
            {
                var all = Placement.Of(h, p, pw, Placement.Mirror);
                foreach (var k in here)
                {
                    if (band is not null)
                        holeBand[holes.Count] = band;
                    holes.Add((all[k], hx, hz, round, poly));
                    holeCut.Add(how);
                }
            }
            // A hull light bar cuts the cladding along its whole line, run by run, or not at all (sat over it): DesignLightBars.HullBarCutter.
            if (p.Kind == DesignLightBars.Hull)
            {
                foreach (var bc in new SkinSurface(h).By(new DesignLightBars.HullBarCutter(d, p)).Cuts)
                    AddCut(new Place(bc.Prism!.O, bc.Prism.X, bc.Prism.N, bc.Prism.Z), bc.S1, bc.H1, false, (bc.Gap, 0, bc.CladOnly));
                continue;
            }
            var w = Where(h, p);
            if (DesignHangar.OpeningOf(p, w) is { } sized)
                op = sized;
            if (pk.Socket == "window")
            {
                // Through the skin along the way its glass is laid (straight out of its room's wall: DesignWindows.PieceRay), in its shape.
                // Merged with the windows it touches (DesignWindowGroups.cs): the group's first window cuts the whole panel, the rest nothing.
                if (GroupCut(d, p, out var gc))
                {
                    if (gc is { } gcut)
                        AddCut(gcut.W, gcut.Hx, gcut.Hz, false, cut, gcut.Poly, gcut.Band);
                    continue;
                }
                if (Glazed(p, h))
                {
                    // Glazed into its skin (DesignWindowGlaze.cs, Sean 2026-12-04): its outline in the skin's own frame, so each face is
                    // cut once along it, as its panes are laid. Mirrored or a pair's twin: the same chart across the body's middle.
                    var chart = GlazeChart(h, p);
                    var gp = DesignWindowPieces.Ccw(DesignWindowPieces.Outline(p).Select(q => (q.U * hs, q.V * hs)).ToList());
                    foreach (var k in here)
                        glazed.Add((GlazeCut(chart, gp, cx, h, Placement.Flipped(p, k)), cut));
                    continue;
                }
                var (cw, chx, chz, cpoly) = PieceCut(d, h, p, pk, w, hs);
                AddCut(cw, chx, chz, false, cut, cpoly);
            }
            else
            {
                var was = holes.Count;
                AddCut(w, op.Hx * hs, op.Hz * hs, op.Round, cut);
                if (fo && op.Round && PieceWeapons.MountOf(p.Kind) is not null)
                    for (var t = was; t < holes.Count; t++)
                        trims.Add(t);
            }
        }
        // The mouths of the connections that reach this body: its skin opens into them (Karl, 2026-11-24: one mesh, seen through).
        var mouths = d.Joins.SelectMany(j => j.Mouths(d)).Where(m => m.Hull == h.Id).ToList();
        var feet = d.Joins.SelectMany(j => j.Feet(d)).Where(f => f.Hull == h.Id).ToList();
        // Every opening as an outline in its own plane (Karl, 2026-11-24: holes cut clean along their edge, not cell by cell).
        var cutouts = new List<Cutout>();
        for (var i = 0; i < holes.Count; i++)
        {
            var (w, hx, hz, round, poly) = holes[i];
            cutouts.Add(new Cutout(w.O, w.X, w.Y, w.Z, poly ?? (round ? Ellipse(hx, hx, trims.Contains(i) ? RoundFoot(hx) : 16) : Rect(hx, hz)), band: holeBand.GetValueOrDefault(i)) { GapSet = holeCut[i].Gap, Band = holeCut[i].Band, CladOnly = holeCut[i].CladOnly });
        }
        var mouthCuts = new List<Cutout>();
        foreach (var m in mouths)
            mouthCuts.Add(new Cutout(m.C, m.S, m.T, m.U, m.Square ? Rect(m.W / 2, m.H / 2) : Ellipse(m.W / 2, m.H / 2)) { GapSet = 0.12, In = m.In, Deep = m.Deep });
        cutouts.AddRange(mouthCuts);
        // The rooms' glass walls and canopies lying on it (DesignRoomGlass.cs, DesignRoomCanopy.cs): cuts close together, so the facets they
        // reach are cut fine first (GlassFacetStep).
        var glassCuts = GlassCuts(d, h).Concat(CanopyCuts(d, h)).ToList();
        cutouts.AddRange(glassCuts);
        foreach (var (gk, how) in glazed)
        {
            (gk.GapSet, gk.Band, gk.CladOnly) = how;
            cutouts.Add(gk);
        }
        void Emit(DesignMesh m, (double, double, double) a, (double, double, double) b, (double, double, double) c, (double, double, double) e, (byte, byte, byte) col)
        {
            List<List<(double, double, double)>> polys = [[a, b, c, e]];
            foreach (var k in cutouts)
            {
                if (k.CladOnly || !k.Near(a, c))
                    continue;
                var next = new List<List<(double, double, double)>>();
                foreach (var poly in polys)
                    next.AddRange(k.Subtract(poly));
                polys = next;
                if (polys.Count == 0)
                    return;
            }
            foreach (var poly in polys)
                for (var i = 1; i < poly.Count - 1; i++)
                    m.Tri(poly[0], poly[i], poly[i + 1], col, false);
        }
        bool InHole(double x, double y, double z)
        {
            foreach (var m in mouths)
                if (m.Holds(x, y, z))
                    return true;
            return InSocket(x, y, z);
        }
        bool InSocket(double x, double y, double z)
        {
            for (var hi = 0; hi < holes.Count; hi++)
            {
                if (holeCut[hi].CladOnly)
                    continue;
                var (w, hx, hz, round, poly) = holes[hi];
                double dx = x - w.O[0], dy = y - w.O[1], dz = z - w.O[2];
                var ly = dx * w.Y[0] + dy * w.Y[1] + dz * w.Y[2];
                if (Math.Abs(ly) > 0.8)
                    continue;
                var lx = dx * w.X[0] + dy * w.X[1] + dz * w.X[2];
                var lz = dx * w.Z[0] + dy * w.Z[1] + dz * w.Z[2];
                if (poly is not null ? DesignWindowPieces.Inside(poly, lx, lz) : round ? lx * lx + lz * lz < hx * hx : Math.Abs(lx) < hx && Math.Abs(lz) < hz)
                    return true;
            }
            return false;
        }
        bool CutBody(double x, double y, double z)
        {
            foreach (var o in near)
                if (o.Depth(x, y, z) > 0.02)
                    return true;
            return false;
        }
        // Picks the cutters a facet's box (grown 5 cm) meets; true when there is one.
        bool Near((double X, double Y, double Z) p0, (double X, double Y, double Z) p1, (double X, double Y, double Z) p2, (double X, double Y, double Z) p3)
        {
            near.Clear();
            double x0 = cx + Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X)) - 0.05, x1 = cx + Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X)) + 0.05;
            double y0 = h.Y + Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y)) - 0.05, y1 = h.Y + Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y)) + 0.05;
            double z0 = h.Z + Math.Min(p0.Z, p2.Z) - 0.05, z1 = h.Z + Math.Max(p0.Z, p2.Z) + 0.05;
            foreach (var o in cutters)
                if (Overlap(o.Box, (x0, x1, y0, y1, z0, z1)))
                    if (!near.Contains(o.B))
                        near.Add(o.B);
            return near.Count > 0;
        }
        void Facet(DesignMesh m, (double X, double Y, double Z) p0, (double X, double Y, double Z) p1, (double X, double Y, double Z) p2, (double X, double Y, double Z) p3,
            (byte, byte, byte) c, bool holed, double step, bool flip)
        {
            if (h.Damage > 0)
            {
                var mid = (cx + (p0.X + p3.X) / 2, h.Y + (p0.Y + p3.Y) / 2, h.Z + (p0.Z + p3.Z) / 2);
                c = DesignMesh.Tone(c, Scorch(h.Damage, h.DamageSeed, mid));
                (p0, p1, p2, p3) = (Dent(p0), Dent(p1), Dent(p2), Dent(p3));
            }
            var cutting = Near(p0, p1, p2, p3);
            // A facet a room's glass reaches is cut in small quads first (Karl, 2026-11-30, the old wraparound window: "very very slow"): a
            // row of cuts close together took one big facet past each in turn and split it into thousands of slivers (Cutout.Subtract).
            if (glassCuts.Count > 0)
            {
                (double, double, double) Wp((double X, double Y, double Z) q) => (cx + q.X, h.Y + q.Y, h.Z + q.Z);
                foreach (var k in glassCuts)
                    if (k.Near(Wp(p0), Wp(p3)))
                    {
                        (cutting, step) = (true, Math.Min(step, GlassFacetStep));
                        break;
                    }
            }
            var nz = !cutting ? 1 : Math.Clamp((int)Math.Ceiling((p2.Z - p0.Z) / step), 1, 80);
            Strip(m, cx, h, p0, p1, p2, p3, c, nz, cutting, CutBody, flip, step, cutouts.Count > 0 ? Emit : null);
        }

        // Dents (damage past 60%): a few skin points moved 1.5-2.5 cm in towards the body's middle, in the drawn mesh only (OnSkin and
        // placement read the stations), by the point itself so every facet sharing it agrees; never at the end stations (the caps meet them).
        var yc = (h.Stations.Min(t => t.P.Min(q => q.Y)) + h.Stations.Max(t => t.P.Max(q => q.Y))) / 2;
        double zEnd0 = h.Ring[0].Z, zEnd1 = h.Ring[^1].Z;
        (double X, double Y, double Z) Dent((double X, double Y, double Z) p)
        {
            if (h.Damage <= 0.6 || Math.Abs(p.Z - zEnd0) < 1e-6 || Math.Abs(p.Z - zEnd1) < 1e-6)
                return p;
            var w = (Math.Abs(p.X), p.Y, p.Z);
            if (DHash(h.DamageSeed, w, 21) >= (h.Damage - 0.6) * 0.6)
                return p;
            var r = Math.Sqrt(p.X * p.X + (p.Y - yc) * (p.Y - yc));
            if (r < 0.3)
                return p;
            var k = 1 - (0.015 + 0.01 * DHash(h.DamageSeed, w, 22)) / r;
            return (p.X * k, yc + (p.Y - yc) * k, p.Z);
        }
        var col = DesignMesh.Hex(h.Skin);
        var dark = DesignMesh.Hex("#3a3e44");
        var ah = new double[HullBody.MaxLoft];
        var ay = new double[HullBody.MaxLoft];
        var bh = new double[HullBody.MaxLoft];
        var by = new double[HullBody.MaxLoft];
        var rings = h.Ring;
        // Under cladding the skin is left unpainted (Karl, 2026-11-28: its accent facets, cut another way than the plates, showed as
        // orange seams between dark plates and orange slivers where the skin poked through).
        var bare = CladView(d, h).Clad != "Off";
        for (var i = 0; i < rings.Count - 1; i++)
        {
            var a = rings[i];
            var b = rings[i + 1];
            // Two stations may hold different point counts: both are sampled at the same places along their outlines.
            var n = h.Pair(i, ah, ay, bh, by);
            var arcM = 0.0;
            for (var k = 0; k < n - 1; k++)
                arcM += Math.Sqrt(Math.Pow(ah[k + 1] - ah[k], 2) + Math.Pow(ay[k + 1] - ay[k], 2));
            var band = i % 2 == 0 ? 1.0 : 0.94;
            // A band with a socket's opening in it is cut finely (20 cm), one another body cuts at 50 cm, the rest whole.
            var holed = holes.Any(q => q.W.O[2] > h.Z + a.Z - 2 && q.W.O[2] < h.Z + b.Z + 2)
                || mouths.Any(q => q.C[2] > h.Z + a.Z - Math.Max(q.W, q.H) && q.C[2] < h.Z + b.Z + Math.Max(q.W, q.H));
            var step = 0.5;
            foreach (var s in new[] { -1, 1 })
                for (var k = 0; k < n - 1; k++)
                {
                    var shade = DesignMesh.Tone(h.Paint((a.Z + b.Z) / 2, (k + 0.5) / Math.Max(1, n - 1), h.PaintArc, i * 64 + k, bare), band * (k % 2 == 0 ? 1.0 : 0.9));
                    Facet(skin, (s * ah[k], ay[k], a.Z), (s * ah[k + 1], ay[k + 1], a.Z), (s * bh[k], by[k], b.Z), (s * bh[k + 1], by[k + 1], b.Z), shade, holed, step, s < 0);
                }
            // The keel (across the bottom) and the spine (across the top).
            Facet(skin, (-ah[0], ay[0], a.Z), (ah[0], ay[0], a.Z), (-bh[0], by[0], b.Z), (bh[0], by[0], b.Z), DesignMesh.Tone(h.Paint((a.Z + b.Z) / 2, 0, h.PaintArc, i * 64 + 60, bare), band * 0.8), holed, step, false);
            Facet(skin, (ah[n - 1], ay[n - 1], a.Z), (-ah[n - 1], ay[n - 1], a.Z), (bh[n - 1], by[n - 1], b.Z), (-bh[n - 1], by[n - 1], b.Z), DesignMesh.Tone(h.Paint((a.Z + b.Z) / 2, 1, h.PaintArc, i * 64 + 61, bare), band * 1.05), holed, step, false);
        }
        near.Clear();
        near.AddRange(cutters.Select(o => o.B).Distinct());
        // Cladding stays off every opening: a cell any socket, mouth or window may reach, or another body cuts, is left bare.
        var cladSize = 0.0;
        Ctx.CladFitSize = 0;
        var hc = CladView(d, h);
        // Each opening's clearance from the plates' height (Karl, 2026-11-25: a default that keeps plates off the frame).
        foreach (var k in cutouts)
            k.Resolve(HullBody.CladRise(hc.Clad) * hc.CladDepth);
        if (hc.Clad != "Off")
            cladSize = CladBody(skinClad, hc, cx, (p, q) =>
            {
                var mid = ((p.Item1 + q.Item1) / 2, (p.Item2 + q.Item2) / 2, (p.Item3 + q.Item3) / 2);
                foreach (var (x, y, z) in new[] { p, q, mid })
                    if (CutBody(x, y, z) || feet.Any(f => f.Holds(x, y, z)))
                        return true;
                return false;
            }, (p, q) =>
            {
                foreach (var k in cutouts)
                    if (k.Touches(p, q, k.Margin))
                        return true;
                var mid = ((p.Item1 + q.Item1) / 2, (p.Item2 + q.Item2) / 2, (p.Item3 + q.Item3) / 2);
                foreach (var (x, y, z) in new[] { p, q, mid })
                    if (InHole(x, y, z))
                        return true;
                return false;
            }, pt =>
            {
                foreach (var k in cutouts)
                    if (k.Within(pt))
                        return true;
                return InHole(pt.Item1, pt.Item2, pt.Item3) || CutBody(pt.Item1, pt.Item2, pt.Item3) || feet.Any(f => f.Holds(pt.Item1, pt.Item2, pt.Item3));
            });
        // A trim ring of the flange metal over the plates' cut edge round each round mount (socket visuals brief S2), on the skin's curve.
        if (hc.Clad != "Off")
            foreach (var t in trims)
                PieceWeapons.TrimRing(skinClad, h, cutouts[t].Point, holes[t].Hx + cutouts[t].Margin, HullBody.CladRise(hc.Clad) * hc.CladDepth);
        // The caps: other bodies drop whole fan triangles; the sockets' openings and the connections' mouths are cut along their outlines,
        // as on the skin (the user, 2026-11-25: connections on the fore and aft ends). Karl, 2026-11-30: a boarding ladder on the Courier
        // skiff's stern dropped only the fan triangles whose middles fell in its opening, so one stood across the doorway as a dark wedge
        // and others were cut away round the frame.
        bool CapCut(double x, double y, double z) => CutBody(x, y, z);
        var capCuts = cutouts.Take(holes.Count).Where(k => !k.CladOnly).Concat(mouthCuts).ToList();
        void CapTri(DesignMesh m, (double, double, double) a, (double, double, double) b, (double, double, double) c, (byte, byte, byte) col)
        {
            List<List<(double, double, double)>> polys = [[a, b, c]];
            foreach (var k in capCuts)
            {
                var next = new List<List<(double, double, double)>>();
                foreach (var poly in polys)
                    next.AddRange(k.Subtract(poly));
                polys = next;
                if (polys.Count == 0)
                    return;
            }
            foreach (var poly in polys)
                for (var i = 1; i < poly.Count - 1; i++)
                    m.Tri(poly[0], poly[i], poly[i + 1], col, false);
        }
        Cap(fore, cx, h, rings[0], DesignMesh.Tone(h.Paint(h.Front, 0.5, 1, 9001, bare), 0.85), CapCut, CapTri);
        Cap(aft, cx, h, rings[^1], DesignMesh.Tone(dark, 1.2), CapCut, CapTri);
        // The end caps are plated too, in rings round the middle, clear of the drive bells and every other opening (the user, 2026-11-24).
        if (hc.Clad != "Off")
        {
            bool Open(double x, double y, double z)
            {
                foreach (var k in cutouts)
                    if (k.Covers((x, y, z), k.Margin))
                        return true;
                return InHole(x, y, z) || CutBody(x, y, z) || feet.Any(f => f.Holds(x, y, z));
            }
            if (h.CladFore)
                CladCap(foreClad, cx, hc, rings[0], false, Open, cladSize);
            if (h.CladAft)
                CladCap(aftClad, cx, hc, rings[^1], true, Open, cladSize);
        }
        return (skin, fore, aft, skinClad, foreClad, aftClad);
    }

    /// <summary>The clearance cladding keeps from a cutout by default: its frame band, half the body's plates' rise, and 3 cm.</summary>
    private static double AutoGap(ShipDesign d, HullBody h, double band)
    {
        var c = CladView(d, h);
        return c.Clad == "Off" ? band + 0.03 : band + 0.5 * HullBody.CladRise(c.Clad) * c.CladDepth + 0.03;
    }

    /// <summary>The body as its cladding is laid: itself, or (matched) a copy with the other body's cladding and damage, its own paint and shape.</summary>
    private static HullBody CladView(ShipDesign d, HullBody h)
    {
        var s = d.CladSource(h);
        if (s == h)
            return h;
        var v = h.Clone(h.Id);
        (v.Clad, v.CladSeed, v.CladSize, v.CladDepth, v.Damage, v.DamageSeed) = (s.Clad, s.CladSeed, s.CladSize, s.CladDepth, s.Damage, s.DamageSeed);
        return v;
    }

    /// <summary>The material a body's cladding is drawn in, the page's way: "Hull" for the body's own; matched, the source's as it draws it.</summary>
    private static string CladMat(ShipDesign d, HullBody h)
    {
        var s = d.CladSource(h);
        return s == h ? h.CladMaterial : s.CladMaterial == "Hull" ? s.Material : s.CladMaterial;
    }

    /// <summary>A matched body's or connection's cladding inputs, for a cache key.</summary>
    private static string CladKeyOf(HullBody s) => (s.ToJson()["clad"]?.ToJsonString() ?? "off") + "/" + ShipDesign.R(s.Damage) + "/" + s.DamageSeed;

    /// <summary>An opening's outline: a convex polygon (u along X, v along Z) in the plane through O facing Y.</summary>
    private sealed class Cutout(double[] o, double[] x, double[] y, double[] z, List<(double U, double V)> poly, double edgeMin = 0.35, (double Lo, double Hi)? band = null)
    {
        private readonly double _reach = poly.Max(q => Math.Sqrt(q.U * q.U + q.V * q.V));

        /// <summary>The clearance the piece asks for (below 0: auto), the width of its frame or ring round the hole, and the clearance
        /// worked out for the cladding being laid (Karl, 2026-11-25: plates are trimmed round the hole, not dropped whole).</summary>
        public double GapSet = -1, Band, Margin = 0.12;

        /// <summary>Cuts only the cladding (a drive's footprint), not the skin.</summary>
        public bool CladOnly;

        /// <summary>A connection's mouth: which way along the normal is into the body (+1, -1; 0 for any other opening) and how far in
        /// the wall it opens can lie (<see cref="HullJoin.Mouth"/>): nothing past that is cut, so a slim body's far wall stays whole.</summary>
        public int In;
        public double Deep = double.MaxValue;

        private bool Past(double n) => n * In > Deep;

        /// <summary>A point in the opening's frame (u along its X, v along its Z, n out along its Y), in the world.</summary>
        public (double, double, double) Point(double u, double v, double n) =>
            (o[0] + x[0] * u + z[0] * v + y[0] * n, o[1] + x[1] * u + z[1] * v + y[1] * n, o[2] + x[2] * u + z[2] * v + y[2] * n);

        /// <summary>The clearance for plates rising up to <paramref name="rise"/> metres: the frame, half the plate rise, and 3 cm.</summary>
        public void Resolve(double rise) => Margin = GapSet >= 0 ? GapSet : Band + 0.5 * rise + 0.03;

        /// <summary>Whether a world point is within <see cref="Margin"/> of the outline (in its plane, inside its band).</summary>
        public bool Within((double, double, double) p)
        {
            var l = Local(p);
            var (lo, hi) = band ?? (-0.3, 0.3);
            if (l.N < lo - 0.1 || l.N > hi + 0.1 || Past(l.N))
                return false;
            if (Math.Sqrt(l.U * l.U + l.V * l.V) > _reach + Margin)
                return false;
            double area = 0;
            for (var i = 0; i < poly.Count; i++)
                area += poly[i].U * poly[(i + 1) % poly.Count].V - poly[(i + 1) % poly.Count].U * poly[i].V;
            var sg = area >= 0 ? 1 : -1;
            // Convex: the farthest outside any edge is (near enough) the distance to the outline.
            var dmax = double.MinValue;
            for (var i = 0; i < poly.Count; i++)
            {
                var (p0, p1) = (poly[i], poly[(i + 1) % poly.Count]);
                double ex = p1.U - p0.U, ey = p1.V - p0.V, el = Math.Max(1e-9, Math.Sqrt(ex * ex + ey * ey));
                dmax = Math.Max(dmax, -sg * (ex * (l.V - p0.V) - ey * (l.U - p0.U)) / el);
            }
            return dmax < Margin;
        }

        /// <summary>A glazed window's (DesignWindowGlaze.cs): a world point to its outline's frame on the skin (U, V, N), instead of the
        /// plane through O. Its outline then lies on the skin round every crease, and the caps are never cut by it.</summary>
        public Func<(double, double, double), (double U, double V, double N)>? Map;

        /// <summary>A point a glazed window's chart puts on its body's far side (<see cref="SkinChart.Far"/>): a polygon or cell with one is left whole.</summary>
        private bool Far((double U, double V, double N) l) => Map is not null && l.U >= SkinChart.Far / 2;

        private (double U, double V, double N) Local((double X, double Y, double Z) p)
        {
            if (Map is not null)
                return Map(p);
            double dx = p.X - o[0], dy = p.Y - o[1], dz = p.Z - o[2];
            return (dx * x[0] + dy * x[1] + dz * x[2], dx * z[0] + dy * z[1] + dz * z[2], dx * y[0] + dy * y[1] + dz * y[2]);
        }

        /// <summary>Whether a facet (by two opposite corners) may reach the opening.</summary>
        public bool Near((double, double, double) a, (double, double, double) c)
        {
            var la = Local(a);
            var lc = Local(c);
            if (Far(la) || Far(lc))
                return false; // (a glazed window's far side: left whole)
            double mu = (la.U + lc.U) / 2, mv = (la.V + lc.V) / 2, mn = (la.N + lc.N) / 2;
            var half = Math.Sqrt(Math.Pow(la.U - lc.U, 2) + Math.Pow(la.V - lc.V, 2) + Math.Pow(la.N - lc.N, 2)) / 2;
            if (band is { } bd)
                return mn > bd.Lo - half && mn < bd.Hi + half && Math.Sqrt(mu * mu + mv * mv) < _reach + half;
                        return Math.Abs(mn) < 0.8 + half && Math.Sqrt(mu * mu + mv * mv) < _reach + half;
        }

        /// <summary>
        /// Whether a cladding cell (by two opposite corners) actually overlaps the opening: its box in the opening's frame meets the outline's
        /// box (grown by a margin) and crosses the opening's plane (or band). Tighter than <see cref="Near"/>, which only picks the facets worth
        /// cutting (the user, 2026-11-24: the drives' generous reach left the whole last band bare).
        /// </summary>
        public bool Touches((double, double, double) a, (double, double, double) c, double margin = 0.12)
        {
            var la = Local(a);
            var lc = Local(c);
            if (Far(la) || Far(lc))
                return false;
            double u0 = Math.Min(la.U, lc.U), u1 = Math.Max(la.U, lc.U), v0 = Math.Min(la.V, lc.V), v1 = Math.Max(la.V, lc.V);
            double n0 = Math.Min(la.N, lc.N), n1 = Math.Max(la.N, lc.N);
            var (lo, hi) = band ?? (-0.3, 0.3);
            if (n1 < lo - margin || n0 > hi + margin || Past(la.N) && Past(lc.N))
                return false;
            return u1 > _u0 - margin && u0 < _u1 + margin && v1 > _v0 - margin && v0 < _v1 + margin;
        }

        private readonly double _u0 = poly.Min(q => q.U), _u1 = poly.Max(q => q.U), _v0 = poly.Min(q => q.V), _v1 = poly.Max(q => q.V);

        /// <summary>Whether a world point lies inside the outline (on its plane's side within the band or 0.3 m), for an end cap's cells.</summary>
        public bool Covers((double, double, double) p, double margin = 0.1)
        {
            if (Map is not null)
                return false; // (a glazed window lies on the skin, not on a cap)
            var l = Local(p);
            var (lo, hi) = band ?? (-0.3, 0.3);
            if (l.N < lo - margin || l.N > hi + margin || Past(l.N))
                return false;
            if (l.U < _u0 - margin || l.U > _u1 + margin || l.V < _v0 - margin || l.V > _v1 + margin)
                return false;
            // Convex: inside every edge (grown by the margin), whichever way round the outline runs.
            double area = 0;
            for (var i = 0; i < poly.Count; i++)
                area += poly[i].U * poly[(i + 1) % poly.Count].V - poly[(i + 1) % poly.Count].U * poly[i].V;
            var sg = area >= 0 ? 1 : -1;
            for (var i = 0; i < poly.Count; i++)
            {
                var (p0, p1) = (poly[i], poly[(i + 1) % poly.Count]);
                double ex = p1.U - p0.U, ey = p1.V - p0.V, el = Math.Max(1e-9, Math.Sqrt(ex * ex + ey * ey));
                if (sg * (ex * (l.V - p0.V) - ey * (l.U - p0.U)) / el < -margin)
                    return false;
            }
            return true;
        }

        /// <summary>A convex polygon less the opening: the parts outside each of its edges in turn (each convex).</summary>
        public List<List<(double, double, double)>> Subtract(List<(double, double, double)> poly0)
        {
            var outv = new List<List<(double, double, double)>>();
            // Points far off the opening's plane (the skin's far side) are left whole.
            // Facets turned edge-on to the opening (running along its axis, as at a pointed nose) are left whole too: a cut
            // through them would take the whole end off (Karl, 2026-11-24: an old window at the bow broke the hull).
            double fx = 0, fy = 0, fz = 0;
            for (var i = 0; i < poly0.Count; i++)
            {
                var (p, q) = (poly0[i], poly0[(i + 1) % poly0.Count]);
                fx += (p.Item2 - q.Item2) * (p.Item3 + q.Item3);
                fy += (p.Item3 - q.Item3) * (p.Item1 + q.Item1);
                fz += (p.Item1 - q.Item1) * (p.Item2 + q.Item2);
            }
            var fl = Math.Sqrt(fx * fx + fy * fy + fz * fz);
            var edgeOn = Map is null && fl > 1e-9 && Math.Abs((fx * y[0] + fy * y[1] + fz * y[2]) / fl) < edgeMin;
            if (In != 0 && Deep < double.MaxValue)
            {
                // Past the wall the mouth opens (the body's far side) stays whole; only the near part is cut.
                var beyond = Clip(poly0, q => Local(q).N * In - Deep);
                if (beyond.Count >= 3) outv.Add(beyond);
                poly0 = Clip(poly0, q => Deep - Local(q).N * In);
                if (poly0.Count < 3)
                    return outv;
            }
            if (band is { } bd)
            {
                // Outside the band stays whole; only the slice inside it is cut.
                var below = Clip(poly0, q => bd.Lo - Local(q).N);
                var above = Clip(poly0, q => Local(q).N - bd.Hi);
                if (below.Count >= 3) outv.Add(below);
                if (above.Count >= 3) outv.Add(above);
                poly0 = Clip(Clip(poly0, q => Local(q).N - bd.Lo), q => bd.Hi - Local(q).N);
                if (poly0.Count < 3)
                    return outv;
            }
            else if (edgeOn || poly0.All(q => Math.Abs(Local(q).N) > 0.8))
            {
                outv.Add(poly0);
                return outv;
            }
            // A polygon wholly beside the outline's box is left whole: cut by each edge's line it would be split for nothing, and the
            // pieces split again by the next opening (a wraparound window's row of strips made thousands of slivers of one facet).
            double pu0 = double.MaxValue, pu1 = double.MinValue, pv0 = double.MaxValue, pv1 = double.MinValue;
            foreach (var q in poly0)
            {
                var l = Local(q);
                if (Far(l))
                {
                    outv.Add(poly0);
                    return outv;
                }
                (pu0, pu1, pv0, pv1) = (Math.Min(pu0, l.U), Math.Max(pu1, l.U), Math.Min(pv0, l.V), Math.Max(pv1, l.V));
            }
            if (pu1 < _u0 || pu0 > _u1 || pv1 < _v0 || pv0 > _v1)
            {
                outv.Add(poly0);
                return outv;
            }
            var rest = poly0;
            for (var i = 0; i < poly.Count && rest.Count >= 3; i++)
            {
                var (a, b) = (poly[i], poly[(i + 1) % poly.Count]);
                // Signed side of the line a->b (the polygon runs counter-clockwise: inside is to the left).
                double Side((double, double, double) q) { var l = Local(q); return (b.U - a.U) * (l.V - a.V) - (b.V - a.V) * (l.U - a.U); }
                var outside = Clip(rest, q => -Side(q));
                if (outside.Count >= 3)
                    outv.Add(outside);
                rest = Clip(rest, Side);
            }
            return outv;
        }

        /// <summary>The part of a polygon where f is at least 0.</summary>
        private static List<(double, double, double)> Clip(List<(double, double, double)> p, Func<(double, double, double), double> f)
        {
            var r = new List<(double, double, double)>();
            for (var i = 0; i < p.Count; i++)
            {
                var a = p[i];
                var b = p[(i + 1) % p.Count];
                double fa = f(a), fb = f(b);
                if (fa >= 0)
                    r.Add(a);
                if ((fa >= 0) != (fb >= 0))
                {
                    var t = fa / (fa - fb);
                    r.Add((a.Item1 + (b.Item1 - a.Item1) * t, a.Item2 + (b.Item2 - a.Item2) * t, a.Item3 + (b.Item3 - a.Item3) * t));
                }
            }
            return r;
        }
    }

    private static List<(double U, double V)> Rect(double hu, double hv) => [(-hu, -hv), (hu, -hv), (hu, hv), (-hu, hv)];

    private static List<(double U, double V)> Ellipse(double hu, double hv, int n = 16)
    {
        var l = new List<(double, double)>(n);
        for (var i = 0; i < n; i++)
        {
            var t = n == 16 ? i * Math.PI / 8 : i * 2 * Math.PI / n; // (16 as it always was, to the bit)
            l.Add((hu * Math.Cos(t), hv * Math.Sin(t)));
        }
        return l;
    }

    /// <summary>The sides of a round mount's cladding clearance (socket visuals brief S2): about 15 cm a side, so a 3 m socket's cut keeps
    /// within 6 mm of its circle (16 sides left 2 cm and showed as a polygon round the flange), 16 to 64.</summary>
    private static int RoundFoot(double r) => Math.Clamp((int)Math.Ceiling(2 * Math.PI * r / 0.15), 16, 64);

    /// <summary>One copy's box (a mirrored pair's whole box spans the gap between its copies).</summary>
    private static (double, double, double, double, double, double) CopyBox(HullBody o, int c)
    {
        var b = o.Bounds();
        var w = o.Copies == 1 ? 0 : (b.X1 - b.X0 - Math.Abs(o.CopyX(1) - o.CopyX(0))) / 2;
        return o.Copies == 1 ? b : (o.CopyX(c) - w, o.CopyX(c) + w, b.Y0, b.Y1, b.Z0, b.Z1);
    }

    private static bool Overlap((double, double, double, double, double, double) a, (double, double, double, double, double, double) b) =>
        a.Item1 < b.Item2 && b.Item1 < a.Item2 && a.Item3 < b.Item4 && b.Item3 < a.Item4 && a.Item5 < b.Item6 && b.Item5 < a.Item6;

    /// <summary>One facet between two stations as a grid of quads (nz along, more across where cutting), leaving out those inside a cutter.</summary>
    private static void Strip(DesignMesh m, double cx, HullBody h, (double X, double Y, double Z) a0, (double X, double Y, double Z) a1, (double X, double Y, double Z) b0,
        (double X, double Y, double Z) b1, (byte, byte, byte) col, int nz, bool cutting, Func<double, double, double, bool> cut, bool flip, double step = 0.5,
        Action<DesignMesh, (double, double, double), (double, double, double), (double, double, double), (double, double, double), (byte, byte, byte)>? emit = null)
    {
        var across = Math.Sqrt(Math.Pow(a1.X - a0.X, 2) + Math.Pow(a1.Y - a0.Y, 2));
        var nk = cutting ? Math.Clamp((int)Math.Ceiling(across / step), 1, 40) : 1;
        (double, double, double) Pt(double u, double v)
        {
            var px = a0.X + (a1.X - a0.X) * u + ((b0.X + (b1.X - b0.X) * u) - (a0.X + (a1.X - a0.X) * u)) * v;
            var py = a0.Y + (a1.Y - a0.Y) * u + ((b0.Y + (b1.Y - b0.Y) * u) - (a0.Y + (a1.Y - a0.Y) * u)) * v;
            var pz = a0.Z + (b0.Z - a0.Z) * v;
            return (cx + px, h.Y + py, h.Z + pz);
        }
        for (var j = 0; j < nz; j++)
            for (var i = 0; i < nk; i++)
            {
                double u0 = (double)i / nk, u1 = (double)(i + 1) / nk, v0 = (double)j / nz, v1 = (double)(j + 1) / nz;
                if (cutting)
                {
                    var (mx, my, mz) = Pt((u0 + u1) / 2, (v0 + v1) / 2);
                    if (cut(mx, my, mz))
                        continue;
                }
                var (q0, q1, q2, q3) = flip ? (Pt(u0, v0), Pt(u0, v1), Pt(u1, v1), Pt(u1, v0)) : (Pt(u0, v0), Pt(u1, v0), Pt(u1, v1), Pt(u0, v1));
                if (emit is not null)
                    emit(m, q0, q1, q2, q3, col);
                else
                    m.Quad(q0, q1, q2, q3, col, false);
            }
    }

    /// <summary>An end closed flat: a fan from the middle of the profile round both sides.</summary>
    private static void Cap(DesignMesh m, double cx, HullBody h, Station s, (byte, byte, byte) col, Func<double, double, double, bool> cut,
        Action<DesignMesh, (double, double, double), (double, double, double), (double, double, double), (byte, byte, byte)> tri)
    {
        var ring = new List<(double, double, double)>();
        foreach (var (hh, y) in s.P)
            ring.Add((cx + hh, h.Y + y, h.Z + s.Z));
        for (var k = s.P.Count - 1; k >= 0; k--)
            ring.Add((cx - s.P[k].H, h.Y + s.P[k].Y, h.Z + s.Z));
        var mid = (cx, h.Y + (s.P[0].Y + s.P[^1].Y) / 2, h.Z + s.Z);
        for (var i = 0; i < ring.Count; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Count];
            if (cut((a.Item1 + b.Item1 + mid.Item1) / 3, (a.Item2 + b.Item2 + mid.Item2) / 3, (a.Item3 + b.Item3 + mid.Item3) / 3))
                continue;
            tri(m, mid, a, b, col);
        }
    }

    // ---- checks

    /// <summary>How many of a room's edge samples are outside the skin (the room check's own samples).</summary>
    public static int Outside(ShipDesign d, Room r) => Outside(d, r, null);

    public static int Outside(ShipDesign d, Room r, List<(double X, double Z)>? where,
        List<(HullJoin J, List<(double[] C, double[] S, double[] U, double W, double H)> S)>? spines = null)
    {
        spines ??= d.Joins.Select(j => (J: j, S: j.Spine(d))).ToList();
        var dk = d.DeckOf(r);
        var n = 0;
        foreach (var up in new[] { 0.05 }) // (every room at its floor: over it the shell follows the skin, as Run's check)
        {
            var nx = Math.Max(1, (int)Math.Ceiling(r.X1 - r.X0));
            var nz = Math.Max(1, (int)Math.Ceiling(r.Z1 - r.Z0));
            for (var i = 0; i <= nx; i++)
                for (var j = 0; j <= nz; j++)
                {
                    if (i != 0 && i != nx && j != 0 && j != nz)
                        continue;
                    var v = r.Z0 + (r.Z1 - r.Z0) * j / nz;
                    var (el, er) = Edges(d, r, v, up);
                    var w = d.World(dk, i == 0 ? el : i == nx ? er : r.X0 + (r.X1 - r.X0) * i / nx, v, up);
                    if (!d.Hulls.Any(h => h.Depth(w[0], w[1], w[2]) >= Tolerances.RoomInSkin) && !spines.Any(q => q.J.Inside(q.S, w[0], w[1], w[2], Tolerances.RoomInSkin)))
                    {
                        n++;
                        where?.Add((r.X0 + (r.X1 - r.X0) * i / nx, v));
                    }
                }
        }
        return n;
    }

    /// <summary>After a deck moves (Karl, 2026-11-24): each room on it goes back to the plan it was drawn at, then shrinks a
    /// quarter metre at a time from whichever side frees most of the samples outside the skin. A room out to the hull follows
    /// the skin by itself (its open sides), so it only shrinks where its closed sides or its ends poke out.</summary>
    public static void FitDeck(ShipDesign d, int deck)
    {
        foreach (var r in d.Rooms)
        {
            if (r.Deck != deck)
                continue;
            r.Want ??= [r.X0, r.X1, r.Z0, r.Z1];
            (r.X0, r.X1, r.Z0, r.Z1) = (r.Want[0], r.Want[1], r.Want[2], r.Want[3]);
            if (!FitRoom(d, r))
                (r.X0, r.X1, r.Z0, r.Z1) = (r.Want[0], r.Want[1], r.Want[2], r.Want[3]); // it can't fit at this height: keep its plan, the check says so
        }
    }

    /// <summary>
    /// A room shrunk a quarter metre at a time from whichever side frees most of its samples outside the skin, until it is inside
    /// (FitDeck, and the Checks list's fix for a room that pokes through: DesignFixes.cs), its walls moving at most <paramref name="maxMove"/>
    /// in all. False when it can't be (it is left part-shrunk: the caller puts it back).
    /// </summary>
    public static bool FitRoom(ShipDesign d, Room r, double maxMove = double.MaxValue)
    {
        var spines = d.Joins.Select(j => (J: j, S: j.Spine(d))).ToList();
        if (Outside(d, r, null, spines) == 0)
            return true;
        // Twice from the same plan: every side voting, then a room out to the hull's open sides left out (a side out to the hull
        // follows the skin whatever its X, Edges, so moving it can free nothing: found 2026-11-29 on Karl's Zero Day copies, whose
        // Armoury and Airlock room shrank across their width while an end still poked out). The one whose walls moved least is kept;
        // the second pass stops where the first fitted.
        var plan = (r.X0, r.X1, r.Z0, r.Z1);
        double Moved() => Math.Abs(r.X0 - plan.X0) + Math.Abs(r.X1 - plan.X1) + Math.Abs(r.Z0 - plan.Z0) + Math.Abs(r.Z1 - plan.Z1);
        (double, double, double, double)? best = null;
        var cap = maxMove;
        if (Shrink(d, r, false, cap, plan, spines))
            (best, cap) = ((r.X0, r.X1, r.Z0, r.Z1), Moved() - 0.25);
        (r.X0, r.X1, r.Z0, r.Z1) = plan;
        var (el, er) = Expands(d, r);
        if ((el || er) && cap >= 0.25 - 1e-6 && Shrink(d, r, true, cap, plan, spines))
            best = (r.X0, r.X1, r.Z0, r.Z1);
        if (best is not { } b)
            return false;
        (r.X0, r.X1, r.Z0, r.Z1) = b;
        return true;
    }

    private static bool Shrink(ShipDesign d, Room r, bool skipOpen, double maxMove, (double X0, double X1, double Z0, double Z1) plan,
        List<(HullJoin J, List<(double[] C, double[] S, double[] U, double W, double H)> S)> spines)
    {
        var outs = new List<(double X, double Z)>();
        var bad = Outside(d, r, outs, spines);
        for (var k = 0; k < 160 && bad > 0; k++)
        {
            if (Math.Abs(r.X0 - plan.X0) + Math.Abs(r.X1 - plan.X1) + Math.Abs(r.Z0 - plan.Z0) + Math.Abs(r.Z1 - plan.Z1) + 0.25 > maxMove + 1e-6)
                return false; // (the next step would pass the cap)
            var (openL, openR) = skipOpen ? Expands(d, r) : (false, false); // (asked again each step: an end brought in can change it)
            // Each sample outside votes for the side nearest it; the side with most votes comes in a quarter metre.
            var votes = new double[4];
            foreach (var (x, z) in outs)
            {
                double[] dist = [openL ? double.MaxValue : x - r.X0, openR ? double.MaxValue : r.X1 - x, z - r.Z0, r.Z1 - z];
                var m = 0;
                for (var q = 1; q < 4; q++)
                    if (dist[q] < dist[m])
                        m = q;
                votes[m]++;
            }
            var side = -1;
            for (var q = 0; q < 4; q++)
            {
                var room = q < 2 ? r.X1 - r.X0 : r.Z1 - r.Z0;
                if (votes[q] > 0 && room >= 1.25 && (side < 0 || votes[q] > votes[side]))
                    side = q;
            }
            if (side < 0)
                break;
            switch (side)
            {
                case 0: r.X0 += 0.25; break;
                case 1: r.X1 -= 0.25; break;
                case 2: r.Z0 += 0.25; break;
                default: r.Z1 -= 0.25; break;
            }
            outs.Clear();
            bad = Outside(d, r, outs, spines);
        }
        return bad == 0;
    }

    /// <summary>
    /// A socket's fix when it reaches no room (DesignFixes.cs): linked to the nearest room when a connector reaches it (what the message
    /// asks), back to the nearest room when its own room is gone, or an airlock room behind a socket any room serves (autoRoom, the
    /// inspector's "Add a room behind it"). None when it is linked already and still too far: that is the player's to move.
    /// </summary>
    private static (string Fix, string Label, bool Alone) SocketFix(Piece p, PieceKind kind, Room? best, double bestD)
    {
        if (best is not null) // (a link past its reach lays a lined connector to the room: its own button only)
            return p.Room == 0 && bestD <= Tolerances.MaxConnector ? (DesignFixes.Op("setPiece", ("id", p.Id), ("room", best.Id)), $"Link it to {Name(best)}", true) : ("", "", false);
        if (p.Room != 0)
            return (DesignFixes.Op("setPiece", ("id", p.Id), ("room", 0)), "Use the nearest room", false);
        // An airlock room behind a way aboard only (not a window, a seat, a light bar or a lift): a new room, its own button only.
        return kind.Needs == "any room" && !kind.Service && kind.Socket is "dock" or "hatch" or "ramp" or "gangway" or "ladder" or DesignVehicles.CabDoorSocket
            ? (DesignFixes.Op("autoRoom", ("id", p.Id)), "Add a room behind it", true) : ("", "", false);
    }

    /// <summary>A socket's half opening in its frame's units: its kind's, or a ramp's or a window's own size.</summary>
    public static (double Hx, double Hz, bool Round)? SizedOpening(Piece p, PieceKind kind)
    {
        if (p.Kind == DesignRamp.Kind)
            return DesignRamp.OpeningOf(p);
        if (DesignWindowPieces.Is(p))
        {
            var (hx, hz) = DesignWindowPieces.Extent(p);
            return (hx, hz, p.Shape == "Round");
        }
        return kind.Opening;
    }

    /// <summary>A socket's opening through the skin, m2 (its kind's <see cref="PieceKind.Opening"/> at its size; 1.5 m2 when it has none).</summary>
    public static double SocketArea(Piece p, PieceKind kind)
    {
        if (SizedOpening(p, kind) is not { } o)
            return 1.5;
        var s = p.Size * p.Size;
        return (o.Round ? Math.PI * o.Hx * o.Hx : 4 * o.Hx * o.Hz) * s;
    }

    public static Check Run(ShipDesign d)
    {
        var c = new Check();
        var spines = d.Joins.Select(j => (J: j, S: j.Spine(d))).ToList();
        // Rooms inside the skin (with 6 cm for the plates, as the Zero Day's MustFit), and apart.
        foreach (var r in d.Rooms)
        {
            var ok = true;
            var dk = d.DeckOf(r);
            // (every room at its floor only: over it, its walls and ceiling follow the skin where the hull closes in, Karl 2026-11-30, so a
            // narrowing hull's sloped upper sides shape its ceiling's edges rather than fail it: RoomShell's UnderSkin. A room out to the hull
            // too: on a small hull, as the Courier skiff's, the skin over its ends is lower than the deck's ceiling, and it failed there)
            foreach (var up in new[] { 0.05 })
            {
                var nx = Math.Max(1, (int)Math.Ceiling(r.X1 - r.X0));
                var nz = Math.Max(1, (int)Math.Ceiling(r.Z1 - r.Z0));
                for (var i = 0; i <= nx && ok; i++)
                    for (var j = 0; j <= nz && ok; j++)
                    {
                        if (i != 0 && i != nx && j != 0 && j != nz)
                            continue; // the edges only
                        var v = r.Z0 + (r.Z1 - r.Z0) * j / nz;
                        var (el, er) = Edges(d, r, v, up);
                        var w = d.World(dk, i == 0 ? el : i == nx ? er : r.X0 + (r.X1 - r.X0) * i / nx, v, up);
                        if (!d.Hulls.Any(h => h.Depth(w[0], w[1], w[2]) >= Tolerances.RoomInSkin) && !spines.Any(q => q.J.Inside(q.S, w[0], w[1], w[2], Tolerances.RoomInSkin)))
                        {
                            ok = false;
                            // The fix: its sides brought in to the skin as a deck move fits its rooms (fitRoom, FitRoom), when a smaller room fits.
                            c.Issues.Add(new("error", $"{Name(r)} on deck {r.Deck + 1} pokes through the skin near x {w[0]:0.0}, y {w[1]:0.0}, z {w[2]:0.0}", $"room:{r.Id}",
                                r.Group == 0 ? DesignFixes.Op("fitRoom", ("id", r.Id)) : "", r.Group == 0 ? "Bring its walls in to the skin" : "",
                                Fit: Fit.Near(Math.Max(-5, d.Hulls.Max(h => h.Depth(w[0], w[1], w[2]))), Tolerances.RoomInSkin, "m in from the skin", false, w, 0.3)));
                        }
                    }
            }
            foreach (var o in d.Rooms)
                if (o.Id < r.Id && o.Deck == r.Deck && Math.Min(r.X1, o.X1) - Math.Max(r.X0, o.X0) > 0.01 && Math.Min(r.Z1, o.Z1) - Math.Max(r.Z0, o.Z0) > 0.01)
                {
                    ok = false;
                    c.RoomOk[o.Id] = false;
                    var (ob, rb2) = (d.Box(o), d.Box(r));
                    var over = new[] { Math.Max(ob[0], rb2[0]), Math.Min(ob[1], rb2[1]), Math.Max(ob[2], rb2[2]), Math.Min(ob[3], rb2[3]), Math.Max(ob[4], rb2[4]), Math.Min(ob[5], rb2[5]) };
                    c.Issues.Add(new("error", $"{Name(r)} and {Name(o)} overlap on deck {r.Deck + 1}", $"room:{r.Id}",
                        Fit: Fit.In(Math.Min(Math.Min(r.X1, o.X1) - Math.Max(r.X0, o.X0), Math.Min(r.Z1, o.Z1) - Math.Max(r.Z0, o.Z0)), 0, "m of overlap", true, over)));
                }
            if (!c.RoomOk.ContainsKey(r.Id))
                c.RoomOk[r.Id] = ok;
        }

        // Doors: rooms on one deck that share at least 0.9 m of wall; shafts join the decks they overlap.
        var joins = d.Rooms.ToDictionary(r => r.Id, _ => new List<int>());
        c.Joined = joins;
        foreach (var a in d.Rooms)
            foreach (var b in d.Rooms)
            {
                if (a.Id >= b.Id)
                    continue;
                if (a.Deck == b.Deck)
                {
                    var dk = d.Decks[a.Deck];
                    var oz = Math.Min(a.Z1, b.Z1) - Math.Max(a.Z0, b.Z0);
                    var ox = Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0);
                    Opening? door = null;
                    // The wall they share (plan ends), and where along it the door is: a placed door's T, else the middle.
                    // The wall they share (on plan: along x at zw, or along z at xw, from w0 to w1), if any.
                    bool alongZ = oz > 0.01 && (Math.Abs(a.X1 - b.X0) < 0.02 || Math.Abs(b.X1 - a.X0) < 0.02);
                    bool alongX = !alongZ && ox > 0.01 && (Math.Abs(a.Z1 - b.Z0) < 0.02 || Math.Abs(b.Z1 - a.Z0) < 0.02);
                    double wall = alongZ ? (Math.Abs(a.X1 - b.X0) < 0.02 ? a.X1 : a.X0) : (Math.Abs(a.Z1 - b.Z0) < 0.02 ? a.Z1 : a.Z0);
                    double w0 = alongZ ? Math.Max(a.Z0, b.Z0) : Math.Max(a.X0, b.X0), w1 = alongZ ? Math.Min(a.Z1, b.Z1) : Math.Min(a.X1, b.X1);
                    double[] At(double s, double up) => alongZ ? d.World(dk, wall, s, up) : d.World(dk, s, wall, up);
                    // A door (0.9 m) or a placed window (its width) slides between the wall's ends kept clear by half its width.
                    foreach (var k in d.Doors)
                    {
                        if (k.Kind == "Wall" || !k.Joins(a, b) || !(alongZ || alongX)) // (a Wall marker: the automatic door taken out)
                            continue;
                        var half = k.W / 2; // a door or a window: its own width (Karl, 2026-11-24: more door sizes)
                        if (w1 - w0 < 2 * half - 0.01)
                            continue; // too short a wall: the check says so below
                        double lo = w0 + half, hi = w1 - half, mid = lo + (hi - lo) * k.T;
                        if (k.Kind == "Door" && Untouched(d, k))
                            mid = OffRisers(d, a.Deck, alongZ, wall, lo, hi, mid, half);
                        c.Placed.Add((k.Id, At(mid, 0), At(lo, 0), At(hi, 0)));
                        if (k.Kind == "Window")
                            c.Ways.Add(new("window", a.Id, b.Id, null, At(mid, k.Sill + k.H / 2), k.W * k.H, Door: k.Id));
                    }
                    var placed = d.Doors.Find(k => k.Kind == "Door" && k.Joins(a, b));
                    var t = placed?.T ?? 0.5;
                    double[]? s0 = null, s1 = null;
                    var dw = placed?.W ?? 0.9;
                    if ((alongZ || alongX) && w1 - w0 >= dw - 0.01 && (placed is not null || !d.ManualDoors && !d.Doors.Any(q => q.Kind == "Wall" && q.Joins(a, b)))) // (manual placement: only placed doors; a Wall marker: the automatic door taken out)
                    {
                        double lo = w0 + dw / 2, hi = w1 - dw / 2;
                        var sAt = lo + (hi - lo) * t;
                        if (placed is null || Untouched(d, placed)) // (where the designer put it: off a riser's well, which a person can't step past to the doorway)
                            sAt = OffRisers(d, a.Deck, alongZ, wall, lo, hi, sAt, dw / 2);
                        if (!Clears(d, a.Deck, alongZ, wall, sAt, dw / 2)) // (slid there by the player, or no clear place on its wall)
                        {
                            // The fix for a door the player slid there: the nearest clear place along its wall, as the designer's own doors take.
                            var clear = placed is null ? sAt : OffRisers(d, a.Deck, alongZ, wall, lo, hi, sAt, dw / 2);
                            var fix = placed is not null && Clears(d, a.Deck, alongZ, wall, clear, dw / 2) ? DesignFixes.Op("setDoor", ("id", placed.Id), ("t", hi > lo ? (clear - lo) / (hi - lo) : 0.5)) : "";
                            c.Issues.Add(new("warn", $"The door between {Name(a)} and {Name(b)} opens beside a {(d.Risers.FirstOrDefault(k => OnDeck(d, k, a.Deck))?.Kind ?? "riser").ToLowerInvariant()}'s well: slide it along its wall", $"room:{a.Id}",
                                fix, fix.Length > 0 ? "Slide it clear" : "", Fit: Fit.Region(At(sAt, 0), Tolerances.DoorReach)));
                        }
                        door = new Opening(At(sAt, 0));
                        if (placed is not null) // (its own width and height: the clearance is 10 cm either side of the leaf)
                            door = DoorAt(door.At, placed.W / 2 + 0.1, placed.H);
                        (s0, s1) = (At(lo, 0), At(hi, 0));
                    }
                    var segments = a.Group != 0 && a.Group == b.Group && (ox >= -0.02 && oz > 0.01 || oz >= -0.02 && ox > 0.01);
                    if (door is not null || segments)
                    {
                        joins[a.Id].Add(b.Id);
                        joins[b.Id].Add(a.Id);
                        if (!segments)
                        {
                            c.Doors.Add(door!);
                            c.Ways.Add(new("door", a.Id, b.Id, door, door!.At, dw * (placed?.H ?? DoorTopDefault), Door: placed?.Id ?? 0));
                        }
                    }
                }
                else if (d.Neighbours(a.Deck, b.Deck) && (a.Kind == "Shaft" || b.Kind == "Shaft") &&
                         Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0) >= 0.8 && Math.Min(a.Z1, b.Z1) - Math.Max(a.Z0, b.Z0) >= 0.8)
                {
                    joins[a.Id].Add(b.Id);
                    joins[b.Id].Add(a.Id);
                    var s = a.Kind == "Shaft" ? a : b;
                    var hi = d.Decks[a.Deck].Floor > d.Decks[b.Deck].Floor != d.Stacked ? d.Decks[a.Deck] : d.Decks[b.Deck];
                    var hole = DoorAt(d.World(hi, (s.X0 + s.X1) / 2, (s.Z0 + s.Z1) / 2, 0), hole: true);
                    c.Doors.Add(hole); // (through the upper floor and the ceiling under it)
                    c.Ways.Add(new("shaft", a.Id, b.Id, hole, hole.At, Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0) is var ox2 && Math.Min(a.Z1, b.Z1) - Math.Max(a.Z0, b.Z0) is var oz2 ? Math.Min(ox2 * oz2, 4.0) : 1.0));
                }
            }

        foreach (var k in d.Doors)
            if (k.Kind != "Wall" && !c.Placed.Any(q => q.Id == k.Id))
            {
                var (ra, rb) = (d.RoomById(k.A), d.RoomById(k.B));
                if (ra is not null && rb is not null)
                    c.Issues.Add(new("warn", $"The {k.Kind.ToLowerInvariant()} between {Name(ra)} and {Name(rb)} has no wall to sit in: they need {k.W:0.0} m of shared wall on one deck", $"room:{ra.Id}",
                        DesignFixes.Op("delDoor", ("id", k.Id)), $"Remove the {k.Kind.ToLowerInvariant()}", // (it opens nowhere; the rooms are the player's to move)
                        Fit: Fit.Over(SharedWall(ra, rb), k.W, "m of shared wall", false, [Centre(d.Box(ra)), Centre(d.Box(rb))], 0.5)));
            }
        DesignDoors.SlideRoom(d, c); // (room in the wall beside each sliding door for its leaves)

        GlassChecks(d, c); // (DesignRoomGlass.cs)

        // Ladders and lifts: each joins the rooms it stands in on every deck it stops at (Karl, 2026-11-24).
        foreach (var k in d.Risers)
        {
            var (lo, hi) = d.Decks[k.From].Floor < d.Decks[k.To].Floor ? (d.Decks[k.From], d.Decks[k.To]) : (d.Decks[k.To], d.Decks[k.From]);
            Room? last = null;
            var stops = new List<string>();
            foreach (var dk in d.Decks.Where(q => q.Floor >= lo.Floor && q.Floor <= hi.Floor).OrderBy(q => q.Floor))
            {
                var di = d.Decks.IndexOf(dk);
                var (hx, hz) = k.Half;
                var r = d.Rooms.FirstOrDefault(q => q.Deck == di && k.X - hx >= q.X0 - 0.01 && k.X + hx <= q.X1 + 0.01 && k.Z - hz >= q.Z0 - 0.01 && k.Z + hz <= q.Z1 + 0.01);
                if (r is null)
                {
                    stops.Add($"{di + 1}");
                    continue;
                }
                if (last is not null)
                {
                    joins[last.Id].Add(r.Id);
                    joins[r.Id].Add(last.Id);
                    c.Ways.Add(new("riser", last.Id, r.Id, null, d.World(dk, k.X, k.Z, 0), 4 * k.Half.Hx * k.Half.Hz, Riser: k.Id));
                }
                last = r;
            }
            c.RiserOk[k.Id] = stops.Count == 0;
            if (stops.Count > 0)
                c.Issues.Add(new("warn", $"{k.Kind} has no room round it on deck {string.Join(", ", stops)} (it needs a room its whole {2 * k.Half.Hx:0.0} x {2 * k.Half.Hz:0.0} m fits in)", $"riser:{k.Id}",
                    Fit: Fit.Region(d.World(d.Decks[k.From], k.X, k.Z, 0), Math.Max(k.Half.Hx, k.Half.Hz))));
            if (DesignRisers.Of(d, k) is { } lay)
                DesignRisers.Holes(d, lay, c.Doors); // (its well through each floor over its foot: DesignRisers.cs)
            SplitBy(d, k, c);
        }

        // Passages through the arms between bodies (Karl, 2026-11-26): each joins its two rooms through a door in each one's wall.
        foreach (var k in d.Passages)
        {
            var (why, lay) = LayPassage(d, k);
            c.Passages.Add((k, lay));
            var ra = d.RoomById(k.A);
            if (lay is null)
            {
                c.Issues.Add(new("warn", $"The {k.Kind.ToLowerInvariant()} from {(ra is null ? "a room" : Name(ra))} can't be laid: {why}", $"passage:{k.Id}"));
                continue;
            }
            joins[k.A].Add(k.B);
            joins[k.B].Add(k.A);
            c.Doors.Add(lay.DoorA);
            c.Doors.Add(lay.DoorB);
            c.Ways.Add(new("passage", k.A, k.B, lay.DoorA, lay.DoorA.At, 2 * DoorHalf(lay.DoorA) * DoorTop(lay.DoorA), Passage: k.Id));
            if (lay.Clear < Tolerances.PassageClear)
                c.Issues.Add(new("warn", $"The arm is too thin for the {k.Kind.ToLowerInvariant()} from {Name(ra!)}: {Math.Max(0, lay.Clear):0.00} m clear inside, a person needs {Tolerances.PassageClear:0.0} m. Make the arm wider and taller", $"passage:{k.Id}",
                    Fit: Fit.Over(Math.Max(0, lay.Clear), Tolerances.PassageClear, "m clear", false, [lay.DoorA.At, lay.DoorB.At], 0.6)));
        }

        // Pieces: on their hull, not where the skin is cut away; sockets reach a room of the kind they need.
        var lowest = d.Decks.Count == 0 ? -1 : d.Decks.IndexOf(d.Decks.MinBy(k => k.Floor)!);
        var entries = new List<int>();
        var anySocket = false;
        foreach (var p in d.Pieces)
        {
            var h = d.Hull(p.Hull)!;
            var kind = PieceKinds.Find(p.Kind)!;
            if (DesignHangar.Check(d, p, c, entries))
                continue;
            PieceFamilies.CheckPiece(d, p, c);
            var ok = true;
            if (p.Surface != "skin")
            {
                var st = p.Surface == "aft" ? h.Ring[^1] : h.Ring[0];
                var half = Half(st, p.V);
                if (half < 0 || Math.Abs(p.U) > half)
                {
                    ok = false;
                    c.Issues.Add(new("error", $"{p.Kind} is off the {(p.Surface == "aft" ? "stern" : "bow")}'s end", $"piece:{p.Id}",
                        Fit: Fit.Near(Math.Abs(p.U), Math.Max(half, 0), "m from the middle", true, Where(h, p).O, 0.5)));
                }
            }
            foreach (var (at, n) in Spots(d, p))
            {
                if (p.At is null && d.Hulls.Any(o => o != h && (o.Cut || h.Cut) && o.Depth(at[0], at[1], at[2]) > Tolerances.SkinCutDepth)) // (a piece on a room's floor is inside, not on the skin)
                {
                    ok = false;
                    c.Issues.Add(new("warn", $"{p.Kind} sits where the skin is cut away (inside {OtherName(d, h, at)})", $"piece:{p.Id}",
                        Fit: Fit.Near(d.Hulls.Where(o => o != h).Max(o => o.Depth(at[0], at[1], at[2])), Tolerances.SkinCutDepth, "m inside the next body", true, at, 0.4)));
                }
                if (kind.Socket is null && !kind.Service)
                    continue;
                if (kind.Socket is not null)
                    anySocket = true;
                Room? best = null;
                var bestD = double.MaxValue;
                double[] bestPt = at;
                foreach (var r in d.Rooms)
                {
                    if (p.Room != 0 && r.Id != p.Room)
                        continue; // the room the player picked for it
                    if (p.Room == 0 && !InBody(d, h, r))
                        continue; // a socket on one body opens into that body's rooms, not a neighbour's (Karl, 2026-11-24)
                    if (kind.Socket == "cargo" && r.Kind != "Hold")
                        continue;
                    var dk = d.DeckOf(r);
                    if (kind.Socket == "shaft" && !d.Stacked && (r.Deck != lowest || at[1] > dk.Floor || at[0] < r.X0 - 0.3 || at[0] > r.X1 + 0.3 || at[2] < r.Z0 - 0.3 || at[2] > r.Z1 + 0.3))
                        continue;
                    var bx = Outer(d, r);
                    double[] q = [Math.Clamp(at[0], bx[0], bx[1]), Math.Clamp(at[1], bx[2], bx[3]), Math.Clamp(at[2], bx[4], bx[5])];
                    var dist = Math.Sqrt(Math.Pow(q[0] - at[0], 2) + Math.Pow(q[1] - at[1], 2) + Math.Pow(q[2] - at[2], 2));
                    if (dist < bestD)
                        (best, bestD, bestPt) = (r, dist, q);
                }
                // A socket linked to a room the player picked may be farther than its reach: a lined connector runs to it, like the
                // Limpet's shaft from the Zero Day's keel to its lower deck (Karl, 2026-11-24), up to Tolerances.MaxConnector long.
                // A drive's service socket goes on the inside of the wall the drive is on: straight in from it along the skin's
                // normal to the first room wall (Karl, 2026-11-24), not on whichever room wall is nearest.
                var straight = false;
                if (kind.Service)
                    for (var t = 0.1; t <= kind.Reach; t += 0.05)
                    {
                        double[] q = [at[0] - n[0] * t, at[1] - n[1] * t, at[2] - n[2] * t];
                        var hit = d.Rooms.FirstOrDefault(r => (p.Room == 0 ? InBody(d, h, r) : r.Id == p.Room) && Outer(d, r) is var bx && q[0] >= bx[0] && q[0] <= bx[1] && q[1] >= bx[2] && q[1] <= bx[3] && q[2] >= bx[4] && q[2] <= bx[5]);
                        if (hit is not null)
                        {
                            (best, bestD, bestPt, straight) = (hit, t, q, true);
                            break;
                        }
                    }
                // No room straight in (an RCS quad on a sloping side, a drive above its room's ceiling): the socket still goes on the
                // inside of the wall the thruster is on, like every other (Karl, 2026-11-24); it needs a room within reach of it.
                if (kind.Service && !straight)
                    bestPt = [at[0] - n[0] * 0.15, at[1] - n[1] * 0.15, at[2] - n[2] * 0.15];
                var shaft = best is not null && p.Room != 0 && bestD > kind.Reach && bestD <= Tolerances.MaxConnector ? (SizedOpening(p, kind) is { } op ? Math.Max(0.8, 2 * Math.Min(op.Hx, op.Hz)) : 1.1) * p.Size : 0;
                var linked = best is not null && (bestD <= kind.Reach || shaft > 0);
                if (linked)
                {
                    if (kind.Socket == "window")
                        c.Ways.Add(new("glass", best!.Id, 0, null, at, SocketArea(p, kind), Piece: p.Id)); // (its glass: shut while it holds)
                    if (kind.Socket is not null && kind.Socket is not ("window" or "seat"))
                    {
                        entries.Add(best!.Id); // a window looks out and a seat sits inside: neither is a way aboard
                        Opening? sockQ = null;
                        if (SocketDoor(d, p, kind, best, at) is { } way)
                        {
                            c.Doors.Add(way);
                            c.SocketWays[way] = p;
                            sockQ = way;
                        } // (its way into the room, cut in the room's shell as a door between rooms is)
                        c.Ways.Add(new("socket", best.Id, 0, sockQ, at, SocketArea(p, kind), Piece: p.Id));
                        DesignHangar.LiftHoles(d, p, best!, c.Doors); // (a lift platform's well through the room's floor)
                    }
                }
                else if (kind.Service)
                {
                    // A drive still works without one; it only has no way in from inside to feed and mend it.
                    var (fix, label, alone) = SocketFix(p, kind, best, bestD);
                    c.Issues.Add(new("warn", best is null ? $"{p.Kind} has no room behind it for its service socket" :
                        $"{p.Kind}'s service socket is {bestD:0.0} m from {Name(best)} (at most {kind.Reach:0.0} m, or link it to the room): it has no way in from inside", $"piece:{p.Id}", fix, label, alone,
                        Fit: best is null ? Fit.Region(at, 0.5) : Fit.Over(bestD, kind.Reach, "m", true, [at, bestPt], 0.3)));
                }
                else
                {
                    ok = false;
                    var (fix, label, alone) = SocketFix(p, kind, best, bestD);
                    c.Issues.Add(new("error", best is null ? (p.Room != 0 ? $"{p.Kind}'s room is gone or isn't {kind.Needs}: pick another" : $"{p.Kind} needs {kind.Needs} behind it") :
                        $"{p.Kind} is {bestD:0.0} m from {Name(best)} (at most {kind.Reach:0.0} m, or {Tolerances.MaxConnector:0} m through a connector when you link it to the room): move it or the room closer", $"piece:{p.Id}", fix, label, alone,
                        Fit: best is null ? Fit.Region(at, 0.5) : Fit.Over(bestD, kind.Reach, "m", true, [at, bestPt], 0.3)));
                }
                c.Links.Add((at, bestPt, linked, shaft, kind.Service, n, kind.Socket ?? ""));
            }
            c.PieceOk[p.Id] = ok;
        }
        GlazeChecks(d, c);
        // Each family's own: weapons' reserved volumes, engines' trains and fuel, catalogue and game parts, a helm to fly it, interior
        // pieces that fit their rooms, light switches with lights to work, a ground vehicle's wheels and drive (PieceFamily.Check).
        PieceFamilies.Check(d, c);

        // Every room reachable from a way aboard.
        var queue = new Queue<int>(entries.Distinct());
        foreach (var e in queue)
            c.Reached.Add(e);
        while (queue.Count > 0)
            foreach (var nb in joins[queue.Dequeue()])
                if (c.Reached.Add(nb))
                    queue.Enqueue(nb);
        if (d.Rooms.Count > 0 && entries.Count == 0)
            c.Issues.Add(new("error", anySocket ? "No dock or boarding hatch opens into a room: nobody can get aboard" : "No way aboard: add a docking collar or a boarding hatch", "", Jump: "group:Sockets"));
        else
            foreach (var r in d.Rooms)
                if (!c.Reached.Contains(r.Id))
                    c.Issues.Add(new("warn", $"{Name(r)} on deck {r.Deck + 1} has no door to the rest ({(d.ManualDoors ? "place a door on a wall it shares with another room" : "rooms need 0.9 m of shared wall")}; a Shaft joins decks)", $"room:{r.Id}"));
        if (!d.Rooms.Any(r => r.Kind == "Bridge"))
            c.Issues.Add(new("warn", "No bridge", "", Jump: "room:Bridge"));
        return c;
    }

    /// <summary>
    /// Where a socket's way aboard opens into its room (walkable rooms, step 4), as a doorway (<see cref="DoorAt"/>): from the skin point at,
    /// through the room's wall nearest it as a door at its floor, or (the socket under or over the room's plan) as a hole through its floor or
    /// ceiling; as wide as the socket's opening (a cargo hatch: its whole opening), at least a person's door. Null for a hangar's, which is
    /// laid apart (DesignHangar), or a room with no box.
    /// </summary>
    public static Opening? SocketDoor(ShipDesign d, Piece p, PieceKind kind, Room r, double[] at)
    {
        if (kind.Socket is null or "window" or "seat" or "lift" or "rampdeck" || kind.Socket == "hangar" && p.Room == 0)
            return null; // (a hangar bay opens into a room only when linked to one: DesignHangar.Check)
        var bx = d.Box(r);
        int ax = 0, al = d.Stacked ? 1 : 2, up = d.Stacked ? 2 : 1;
        double[] lo = [bx[0], bx[2], bx[4]], hi = [bx[1], bx[3], bx[5]];
        if (hi[ax] - lo[ax] < 0.2 || hi[al] - lo[al] < 0.2)
            return null;
        var op = SizedOpening(p, kind); // (a ramp: its own width and length)
        var size = Math.Max(0.2, p.Size);
        var q = new double[3];
        for (var k = 0; k < 3; k++)
            q[k] = Math.Clamp(at[k], lo[k], hi[k]);
        var inPlan = at[ax] > lo[ax] + 0.05 && at[ax] < hi[ax] - 0.05 && at[al] > lo[al] + 0.05 && at[al] < hi[al] - 0.05;
        double fl = d.Stacked ? hi[up] : lo[up], ce = d.Stacked ? lo[up] : hi[up];
        if (inPlan || kind.Socket == "shaft") // (a boarding hatch is always under its room: DesignScene.Run)
        {
            // A hatch through the floor (or the ceiling), kept a little in from the walls so the hole is in the room.
            var half = op is { } o ? Math.Max(DoorHalfDefault, Math.Max(o.Hx, o.Hz) * size * p.Hole) : DoorHalfDefault; // (Hole and all, as its skin hole)
            var below = d.Stacked ? at[up] > fl : at[up] < fl;
            q[ax] = Math.Clamp(at[ax], Math.Min(lo[ax] + half, (lo[ax] + hi[ax]) / 2), Math.Max(hi[ax] - half, (lo[ax] + hi[ax]) / 2));
            q[al] = Math.Clamp(at[al], Math.Min(lo[al] + half, (lo[al] + hi[al]) / 2), Math.Max(hi[al] - half, (lo[al] + hi[al]) / 2));
            q[up] = below || kind.Socket == "shaft" ? fl : ce;
            return DoorAt(q, half, DoorTopDefault, hole: true);
        }
        // A door in the wall: on the face nearest the socket, at the floor.
        // A cargo hatch has a well (PieceKinds.CargoHatch) from the skin in to the room's wall (not on a stacked plan, whose rooms' walls
        // are not made so): its cut takes in the well's inner end, and ends inside the well's 6 cm sides (2026-11-29, --gaps).
        var well = kind.Socket == "cargo" && !d.Stacked && op is not null && d.Hull(p.Hull) is not null;
        var side = well ? WellSide / 2 : 0;
        var w = op is { } o2 ? Math.Max(DoorHalfDefault, (o2.Hx * p.Hole + side) * size) : DoorHalfDefault; // (its opening wide, Hole and all)
        // (the face the socket lies farthest out past: one at a corner of the box, as a cargo hatch on the aft face over a hold's side wall,
        // once took the side wall and left the aft wall's collider whole across the hatch; Karl 2026-12-01, the Grafter's hold)
        double outX = Math.Max(lo[ax] - at[ax], at[ax] - hi[ax]), outL = Math.Max(lo[al] - at[al], at[al] - hi[al]);
        var onSide = outX > 1e-6 || outL > 1e-6 ? outX >= outL : Math.Abs(q[ax] - lo[ax]) < 1e-6 || Math.Abs(q[ax] - hi[ax]) < 1e-6;
        if (onSide)
            q[ax] = Math.Abs(at[ax] - lo[ax]) < Math.Abs(at[ax] - hi[ax]) ? lo[ax] : hi[ax];
        else
            q[al] = Math.Abs(at[al] - lo[al]) < Math.Abs(at[al] - hi[al]) ? lo[al] : hi[al];
        var wallLen = onSide ? hi[al] - lo[al] : hi[ax] - lo[ax];
        w = Math.Min(w, Math.Max(0.3, wallLen / 2 - 0.05));
        var along = onSide ? al : ax;
        // (a room out to the hull reaches past its box across to the skin: an end wall's door stays where its socket is, out to Outer)
        var (la, ha) = r.ToHull && along == ax ? (Outer(d, r)[0], Outer(d, r)[1]) : (lo[along], hi[along]);
        q[along] = Math.Clamp(r.ToHull && along == ax ? at[ax] : q[along], la + w, ha - w);
        q[up] = fl;
        var top = DoorTopDefault;
        var sill = double.MaxValue;
        if (op is { } o4 && d.Hull(p.Hull) is { } sh)
        {
            // Every way aboard's cut takes in its whole opening, however the piece is turned and its skin tilts it (Karl, 2026-11-27: a
            // cargo hatch's 3 m opening cut a door's 2.1 m, its upper part a dark panel; 2026-12-06: a boarding ramp in a stern 2.25 m tall
            // kept a door's cut and the wall over it showed through the hatch as a dark band; a gangway turned up its side was cut its length
            // wide and a door tall): its corners where it meets the room, each a little inside the cut. Its hole is its opening times
            // Size x Hole. It meets the room at the skin, or for a well at the well's inner end (on a slant: CargoWellSlant); into a room out
            // to the hull a well's mouth at the skin too (into a box room only the inner end, where the well meets the wall: cut to the
            // skin's corners, the wall stood open over the tilted well and the void behind it showed; 2026-11-29, --gaps on New Horizon).
            var w0 = Where(sh, p);
            double ex = o4.Hx * size * p.Hole, ez = o4.Hz * size * p.Hole, sg = d.Stacked ? -1 : 1, wide = 0;
            var lip = well ? WellLip : WayLip;
            var (cw, ckx, ckz) = well ? CargoWellSlant(d, p, kind) : (0, 0, 0);
            foreach (var inner in !well ? [false] : r.ToHull ? new[] { false, true } : [true])
                foreach (var sx in new[] { -1.0, 1 })
                    foreach (var sz in new[] { -1.0, 1 })
                    {
                        var de = inner ? Math.Max(0.15, cw + ckx * sx * o4.Hx * p.Hole + ckz * sz * o4.Hz * p.Hole) * size + p.Recess : p.Recess;
                        double Pt(int k) => w0.O[k] - w0.Y[k] * de + w0.X[k] * sx * ex + w0.Z[k] * sz * ez;
                        var h = sg * (Pt(up) - fl);
                        top = Math.Max(top, h + lip);
                        sill = Math.Min(sill, h - lip);
                        wide = Math.Max(wide, Math.Abs(Pt(along) - q[along]) + side * size);
                    }
            w = Math.Max(w, Math.Min(wide, Math.Max(0.3, wallLen / 2 - 0.05)));
            // (one reached through a connector keeps a door's cut: the connector comes in at the floor; DesignPassage)
            var n = along == al ? ax : al;
            if (Math.Abs(w0.O[n] - q[n]) > kind.Reach * size + 0.05)
                sill = double.MaxValue;
        }
        top = Math.Min(top, hi[up] - lo[up] - 0.05);
        // A hatch high in a sloping side is cut from its opening's bottom up (2026-11-29, --gaps on Karl's Zero Day: cut from the floor, the
        // bare skin showed under it from the hold). One at the floor keeps a door's cut.
        // A cargo hatch's door carries a 7th number, its sill (0: none), which also marks it as a hatch's: in a room out to the hull it cuts
        // its wall out on the skin (DesignClad.Keep), as other sockets' doors don't.
        if (well)
            return new(q) { Half = w, Top = top, Kind = OpeningKind.Door, Cargo = true, Sill = sill > 0.3 && sill < top - 0.5 ? sill : 0 };
        return DoorAt(q, w, top);
    }

    /// <summary>How far in from the skin the floor of the room a ramp opens into is, straight in from it (null: no room there).</summary>
    public static double? RampDepth(ShipDesign d, Piece p, Place w)
    {
        for (var t = 0.0; t <= PieceKind.RampReach; t += 0.02)
        {
            double x = w.O[0] - w.Y[0] * t, y = w.O[1] - w.Y[1] * t, z = w.O[2] - w.Y[2] * t;
            foreach (var r in d.Rooms)
            {
                if (p.Room != 0 && r.Id != p.Room)
                    continue;
                var b = Outer(d, r);
                if (x >= b[0] && x <= b[1] && y >= b[2] - 0.01 && y <= b[3] && z >= b[4] && z <= b[5])
                    return t;
            }
        }
        return null;
    }

    /// <summary>
    /// How far a boarding hatch's well runs in from the skin, in the piece's units (Karl's Gleaner, 2026-11-29: the kit's 2.2 m well stood
    /// 1.5 m up out of an airlock whose floor is 0.75 m over the belly, a tall box in the room). The well, its ladder's rails and the drop's
    /// stowed sections stop a few mm under the floor of the room over the hatch (the lowest one whose plan covers it); <see cref="PieceKinds.HatchWell"/>
    /// with no room over it or a room further up (then it stops short of that floor, as the kit always drew it).
    /// </summary>
    public static double HatchWellDepth(ShipDesign d, Piece p, Place w)
    {
        if (w.Y[1] > -0.9 || d.Stacked)
            return PieceKinds.HatchWell; // (not on a belly facing down: no room over it to stop at)
        // Its mirrored and paired copies are the same mesh moved (PieceMesh's MirrorFrom, the game's copies): the shallowest of their wells.
        var depth = HatchWellAt(d, p, w, w.O[0]);
        if (d.Hull(p.Hull) is { } h)
            foreach (var x in Placement.Of(h, p, w.O[0], static (x, mx) => 2 * mx - x))
                depth = Math.Min(depth, HatchWellAt(d, p, w, x));
        return depth;
    }

    private static double HatchWellAt(ShipDesign d, Piece p, Place w, double x)
    {
        var foot = w.O[1] - w.Y[1] * p.Recess;
        double? top = null;
        foreach (var r in d.Rooms)
        {
            if (x < r.X0 - 0.3 || x > r.X1 + 0.3 || w.O[2] < r.Z0 - 0.3 || w.O[2] > r.Z1 + 0.3 || d.DeckOf(r).Floor < foot - 0.5)
                continue;
            var f = d.DeckOf(r).Floor + ShellDepth(r);
            top = top is { } t ? Math.Min(t, f) : f;
        }
        if (top is not { } y)
            return PieceKinds.HatchWell;
        return Math.Clamp((y - foot - HatchWellUnder) / (-w.Y[1] * p.Size), PieceKinds.HatchWellMin, PieceKinds.HatchWell);
    }

    private const double HatchWellUnder = 0.004;

    /// <summary>Whether a point is in a room: its box, or for a room out to the hull on a deck along the length its floor to its ceiling,
    /// its run and between its <see cref="Edges"/> there (its outer box takes in the skin's widest, wider than the skin low down); never one out to the hull on a stacked design.</summary>
    private static bool InRoom(ShipDesign d, Room r, double[] b, double x, double y, double z)
    {
        if (x < b[0] || x > b[1] || y < b[2] || y > b[3] || z < b[4] || z > b[5])
            return false;
        if (!r.ToHull)
            return true;
        if (d.Stacked)
            return false; // (a stacked room out to the hull: its outer box is wrong across its up axis (Outer), so no stop is taken from it and the trunk runs its full depth, as before)
        var (l, rr) = Edges(d, r, z, y - d.Decks[r.Deck].Floor); // (Edges measures up from its deck's own floor, not DeckOf's, which a room merged down lowers)
        return x > l && x < rr;
    }
 // (the well's top under the floor it opens into: no face shared with it)

    /// <summary>Whether a room is in a hull body: the middle of its floor, or of the room, inside that body's skin.</summary>
    private static bool InBody(ShipDesign d, HullBody h, Room r)
    {
        var b = d.Box(r);
        double cx = (b[0] + b[1]) / 2, cz = (b[4] + b[5]) / 2;
        return h.Depth(cx, b[2] + 0.3, cz) > 0 || h.Depth(cx, (b[2] + b[3]) / 2, cz) > 0;
    }

    // ---- rooms out to the hull

    /// <summary>Which sides of a room go out to the skin: those with no room of its deck beyond them. A room in the other copy of a
    /// mirrored body (2026-11-28: both copies' rooms share the body's deck) is not beyond it: the gap between the copies is outside.</summary>
    public static (bool L, bool R) Expands(ShipDesign d, Room r)
    {
        if (!r.ToHull)
            return (false, false);
        var home = HomeBody(d, r);
        var twin = home is { Copies: 2 } ? Math.Sign(r.X0 + r.X1) : 0; // the side of the ship its copy is on
        bool Beyond(Func<Room, bool> side) => d.Rooms.Any(o => o != r && o.Deck == r.Deck && Math.Min(r.Z1, o.Z1) - Math.Max(r.Z0, o.Z0) > 0.01
            && (twin == 0 || Math.Sign(o.X0 + o.X1) == twin) && side(o));
        return (!Beyond(o => o.X1 <= r.X0 + 0.01), !Beyond(o => o.X0 >= r.X1 - 0.01));
    }

    /// <summary>How far the skin's inside lies over a room's edges (Edges' 7 cm), and the narrowest spine a ceiling follows across (m).</summary>
    public const double TopInset = 0.07, TopMinHalf = 0.25, TopSnap = 0.15;

    /// <summary>
    /// A room out to the hull's ceiling at v, up from its deck's floor (Karl, 2026-12-06: rooms follow the hull's segments): its deck's
    /// height, or where the skin's top comes lower (a nose that slopes down, Grafter2's bridge run on into it), the skin's spine 7 cm in,
    /// the very face of the hull's segment there, so the ceiling is the spine's own plane and the walls stop under it (Edges), rather than
    /// a flat ceiling bent onto the skin in a funnel. On a pointed top, the highest place the skin is still <see cref="TopMinHalf"/> wide.
    /// A stacked design, a box room or a place off the body: its height.
    /// </summary>
    public static double RoomTop(ShipDesign d, Room r, double v) => RoomTop(d, r, d.DeckOf(r), v);

    public static double RoomTop(ShipDesign d, Room r, Deck dk, double v)
    {
        var hgt = dk.Height;
        if (!r.ToHull || d.Stacked || HomeBody(d, r) is not { } h)
            return hgt;
        Span<double> hs = stackalloc double[HullBody.MaxLoft];
        Span<double> ys = stackalloc double[HullBody.MaxLoft];
        var n = h.At(v - h.Z, hs, ys);
        if (n < 2)
            return hgt;
        var top = ys[n - 1];
        // (a corner just under the spine, a shallow upper chamfer's: the ceiling stands at it, flat across, so the spine's few cm over it
        // don't come in as a sliver of wall between the chamfer and the ceiling; Karl's Grafter2, 2026-12-06)
        if (n >= 3 && hs[n - 2] >= TopMinHalf && ys[n - 1] - ys[n - 2] < TopSnap && ys[n - 1] - ys[n - 2] > 1e-6)
            top = ys[n - 2];
        else if (hs[n - 1] < TopMinHalf)
        {
            top = ys[0];
            for (var k = n - 1; k > 0; k--)
                if (hs[k - 1] >= TopMinHalf)
                {
                    top = Math.Abs(hs[k - 1] - hs[k]) < 1e-9 ? ys[k] : ys[k - 1] + (ys[k] - ys[k - 1]) * (hs[k - 1] - TopMinHalf) / (hs[k - 1] - hs[k]);
                    break;
                }
        }
        return Math.Clamp(top + h.Y - TopInset - dk.Floor, 0.3, hgt);
    }

    /// <summary>
    /// Where a room out to the hull is cut into slices along (v), s0 to s1: at every station of its home body's skin (with its rounded ends'
    /// rings) and where its ceiling meets the skin's spine (<see cref="RoomTop"/>), so every slice lies inside one of the hull's segments and
    /// its faces are that segment's own flat faces, never bent across a station's crease; each stretch between those split evenly, at most
    /// <paramref name="step"/> apart. The shell (DesignClad.HullShell) and the interior cladding (DesignInterior) slice it the same.
    /// </summary>
    public static List<double> RoomSlices(ShipDesign d, Room r, double s0, double s1, double step = 0.5)
    {
        var keys = new List<double> { s0, s1 };
        if (r.ToHull && !d.Stacked && HomeBody(d, r) is { } h)
        {
            var ring = h.Ring;
            foreach (var st in ring)
                keys.Add(st.Z + h.Z);
            var dk = d.DeckOf(r);
            for (var i = 0; i + 1 < ring.Count; i++)
            {
                double a = ring[i].Z + h.Z, b = ring[i + 1].Z + h.Z;
                if (b <= s0 || a >= s1 || b - a < 1e-6)
                    continue;
                // (the ceiling's crease, where the spine passes the deck's height: the top is straight between stations either side of it)
                double ta = RoomTop(d, r, dk, a + 1e-6), tb = RoomTop(d, r, dk, b - 1e-6);
                for (var q = 1; q < 16; q++)
                {
                    double va = a + (b - a) * (q - 1) / 16, vb = a + (b - a) * q / 16;
                    double fa = RoomTop(d, r, dk, va) - dk.Height + 1e-6, fb = RoomTop(d, r, dk, vb) - dk.Height + 1e-6;
                    if (fa < 0 != fb < 0 && (ta < dk.Height - 1e-6 || tb < dk.Height - 1e-6))
                    {
                        // (bisect: the top is straight in v there, but clamped at the deck's height)
                        for (var it = 0; it < 30; it++)
                        {
                            var vm = (va + vb) / 2;
                            if (RoomTop(d, r, dk, vm) - dk.Height + 1e-6 < 0 == fa < 0) va = vm; else vb = vm;
                        }
                        keys.Add((va + vb) / 2);
                    }
                }
            }
        }
        keys = [.. keys.Where(k => k >= s0 - 1e-9 && k <= s1 + 1e-9).OrderBy(k => k)];
        var vs = new List<double> { keys[0] };
        for (var i = 0; i + 1 < keys.Count; i++)
        {
            double a = keys[i], b = keys[i + 1];
            if (b - a < 0.02)
                continue; // (a station a hair from another break: the slice would be a sliver)
            var n = Math.Max(1, (int)Math.Ceiling((b - a) / step - 1e-9));
            for (var q = 1; q <= n; q++)
                vs.Add(a + (b - a) * q / n);
        }
        vs[^1] = s1;
        return vs;
    }

    /// <summary>The bend a profile corner must turn through to be a corner a room's wall is split at (radians, about 2 degrees).</summary>
    public const double CornerBend = 0.035;

    /// <summary>
    /// The skin's profile corners at v (its home body's stations' points between the keel and the spine), as heights up from the room's
    /// deck floor, and whether each bends there (<see cref="CornerBend"/>): a room out to the hull splits its walls at these (Karl,
    /// 2026-12-06: the Grafter2's top chamfer came into its nose room, and rows at fixed heights cut across its corners, so the bevel
    /// ran wide at one end and narrow at the other). The spans hold <see cref="HullBody.MaxLoft"/>; 0 off the body, or for a box room.
    /// </summary>
    public static int RoomCorners(ShipDesign d, Room r, Deck dk, double v, Span<double> hts, Span<bool> bent)
    {
        if (!r.ToHull || d.Stacked || HomeBody(d, r) is not { } h)
            return 0;
        Span<double> hs = stackalloc double[HullBody.MaxLoft];
        Span<double> ys = stackalloc double[HullBody.MaxLoft];
        var n = h.At(v - h.Z, hs, ys);
        for (var k = 0; k < n; k++)
        {
            hts[k] = ys[k] + h.Y - dk.Floor;
            bent[k] = false;
            if (k == 0 || k == n - 1)
                continue;
            double ax_ = hs[k] - hs[k - 1], ay = ys[k] - ys[k - 1], bx = hs[k + 1] - hs[k], by = ys[k + 1] - ys[k];
            bent[k] = Math.Abs(Math.Atan2(ax_ * by - ay * bx, ax_ * bx + ay * by)) > CornerBend;
        }
        return n;
    }

    /// <summary>
    /// The heights (up from the floor) a room out to the hull's wall is split at, at one slice v: each of rows clamped under its ceiling
    /// there (<see cref="RoomTop"/>), and every profile corner between the floor and the ceiling (<see cref="RoomCorners"/>), so each
    /// wall strip is one flat face of the hull's segment. Sorted, near-repeats dropped. The interior's panels read the skin's line from these.
    /// </summary>
    public static List<double> RoomRows(ShipDesign d, Room r, Deck dk, double v, IReadOnlyList<double> rows)
    {
        var top = RoomTop(d, r, dk, v);
        var o = new List<double>(rows.Count + 8);
        foreach (var u in rows)
            o.Add(Math.Min(u, top));
        o.Add(top);
        Span<double> hts = stackalloc double[HullBody.MaxLoft];
        Span<bool> bent = stackalloc bool[HullBody.MaxLoft];
        var n = RoomCorners(d, r, dk, v, hts, bent);
        for (var k = 0; k < n; k++)
            if (bent[k] && hts[k] > 0.002 && hts[k] < top - 0.002)
                o.Add(hts[k]);
        o.Sort();
        for (var q = o.Count - 1; q > 0; q--)
            if (o[q] - o[q - 1] < 0.002)
                o.RemoveAt(q);
        return o;
    }

    /// <summary>
    /// Adds to a room out to the hull's slices vs (sorted) each place along where a profile corner passes one of its rows (each clamped
    /// under the ceiling) or the ceiling itself, so within each slice every row and corner keeps its order and runs straight (HullShell's
    /// wall strips, the interior's panels).
    /// </summary>
    public static void RoomRowCrossings(ShipDesign d, Room r, Deck dk, List<double> vs, IReadOnlyList<double> rows)
    {
        if (!r.ToHull || d.Stacked || vs.Count < 2)
            return;
        Span<double> ha = stackalloc double[HullBody.MaxLoft];
        Span<double> hb = stackalloc double[HullBody.MaxLoft];
        Span<bool> ba = stackalloc bool[HullBody.MaxLoft];
        Span<bool> bb = stackalloc bool[HullBody.MaxLoft];
        var extra = new List<double>();
        for (var i = 0; i + 1 < vs.Count; i++)
        {
            double va = vs[i], vb = vs[i + 1];
            if (vb - va < 0.004)
                continue;
            double ta = RoomTop(d, r, dk, va), tb = RoomTop(d, r, dk, vb);
            void Cross(double fa, double fb)
            {
                if (fa * fb < 0)
                    extra.Add(va + (vb - va) * fa / (fa - fb));
            }
            foreach (var u in rows)
                if (u > 0.002)
                    Cross(ta - u, tb - u); // (the ceiling passing a row)
            var na = RoomCorners(d, r, dk, va + 1e-6, ha, ba);
            var nb = RoomCorners(d, r, dk, vb - 1e-6, hb, bb);
            if (na != nb)
                continue;
            for (var k = 1; k < na - 1; k++)
            {
                Cross(ha[k] - ta, hb[k] - tb);
                foreach (var u in rows)
                    if (u > 0.002)
                        Cross(ha[k] - Math.Min(u, ta), hb[k] - Math.Min(u, tb));
            }
        }
        if (extra.Count == 0)
            return;
        vs.AddRange(extra);
        vs.Sort();
        for (var q = vs.Count - 2; q > 0; q--)
            if (vs[q] - vs[q - 1] < 0.002 || vs[q + 1] - vs[q] < 0.002)
                vs.RemoveAt(q);
    }

    /// <summary>A room's two side edges (its X) at a place v on the floor and a height up: its box's, or out to the skin (6 cm in) on a side that expands.
    /// Over a room's ceiling where the skin's spine comes under its deck's height (<see cref="RoomTop"/>), the edges there (the walls stop under the spine).</summary>
    public static (double L, double R) Edges(ShipDesign d, Room r, double v, double up)
    {
        var (el, er) = Expands(d, r);
        if (!el && !er)
            return (r.X0, r.X1);
        if (!d.Stacked && up > 0.3)
            up = Math.Min(up, RoomTop(d, r, d.Decks[r.Deck], v));
        var w = d.World(d.Decks[r.Deck], 0, v, up);
        double lo = r.X0, hi = r.X1, slo = double.MaxValue, shi = double.MinValue;
        var home = HomeBody(d, r);
        foreach (var h in d.Hulls)
            if (h != home) continue; else
            for (var c = 0; c < h.Copies; c++)
            {
                var half = h.SkinHalf(w[2] - h.Z, w[1] - h.Y); // the skin as it is (Karl, 2026-11-27: eased walls made frumpy, rounded nose rooms)
                if (half < 0.1)
                    continue;
                var cx = h.CopyX(c);
                if (cx + half < r.X0 || cx - half > r.X1)
                    continue; // a body the room isn't in
                lo = Math.Min(lo, cx - half + 0.07);
                hi = Math.Max(hi, cx + half - 0.07);
                (slo, shi) = (Math.Min(slo, cx - half + 0.07), Math.Max(shi, cx + half - 0.07));
            }
        // Past its drawn ends (a room carried on into the nose or the stern): inside the skin, which may be narrower than the room.
        if (v < r.Z0 - 1e-6 || v > r.Z1 + 1e-6)
        {
            if (slo > shi)
                // (over the skin there, which slopes down into a nose lower than the deck: the floor's width, as a room's box keeps its
                // own over a low skin, and the clip bends it down onto the skin; Karl's Grafter, 2026-12-02: falling back to the middle
                // folded the shell, so the run on stopped where the skin dropped under the deck's full height, short of the nose)
                return up > 0.31 ? Edges(d, r, v, 0.3) : ((r.X0 + r.X1) / 2, (r.X0 + r.X1) / 2);
            double l2 = el ? slo : Math.Max(r.X0, slo), r2 = er ? shi : Math.Min(r.X1, shi);
            return l2 < r2 ? (l2, r2) : ((l2 + r2) / 2, (l2 + r2) / 2);
        }
        return (el ? Math.Min(r.X0, lo) : r.X0, er ? Math.Max(r.X1, hi) : r.X1);
    }

    /// <summary>How far along a room runs (Karl, 2026-11-24: a bridge carried on into the nose): a room out to the hull with no room
    /// of its deck beyond an end runs on past that end while the skin still has room for a person at the floor (40 cm each side
    /// of its middle) and 60 cm over it, so it follows the hull's shape there too, out to the nose's edge (Karl, 2026-12-02: not only
    /// as far as the skin is the deck's full height; over a lower skin its ceiling bends down onto it, Edges). Its drawn box stays as it is.</summary>
    public static (double V0, double V1) Span(ShipDesign d, Room r)
    {
        if (!r.ToHull || !(r.RunOn || r.RunAft) || d.Stacked)
            return (r.Z0, r.Z1);
        var dk = d.DeckOf(r);
        var mid = (r.X0 + r.X1) / 2;
        var home = HomeBody(d, r);
        bool Fits(double v)
        {
            // A person's room at the floor, and skin over it for a crouch: the floor runs on under a nose too low to stand in (drawn
            // grey, RoomMesh), and heights over the skin take the floor's width (Edges), so the shell doesn't fold.
            foreach (var (up, need) in new[] { (0.0, 0.1), (0.3, 0.45), (Math.Min(0.6, dk.Height - 0.1), 0.1) })
            {
                var w = d.World(dk, mid, v, up);
                var any = false;
                foreach (var h in d.Hulls)
                    if (h != home) continue; else
                    for (var c = 0; c < h.Copies && !any; c++)
                    {
                        var half = h.SkinHalf(w[2] - h.Z, w[1] - h.Y);
                        any = half > need + 0.05 && Math.Abs(h.CopyX(c) - mid) < half - need;
                    }
                if (!any)
                    return false;
            }
            return true;
        }
        bool Beyond(bool fore) => d.Rooms.Any(o => o != r && o.Deck == r.Deck && Math.Min(r.X1, o.X1) - Math.Max(r.X0, o.X0) > 0.01 && (fore ? o.Z1 <= r.Z0 + 0.01 : o.Z0 >= r.Z1 - 0.01));
        double v0 = r.Z0, v1 = r.Z1;
        if (r.RunOn && !Beyond(true))
            while (v0 - 0.1 > r.Z0 - 30 && Fits(v0 - 0.1))
                v0 -= 0.1;
        if (r.RunAft && !Beyond(false))
            while (v1 + 0.1 < r.Z1 + 30 && Fits(v1 + 0.1))
                v1 += 0.1;
        return (v0, v1);
    }

    /// <summary>
    /// Where along a wall (plan: at <paramref name="wall"/>, along z when <paramref name="alongZ"/>) a door the designer places goes, kept off
    /// every riser on its deck: the nearest place to <paramref name="at"/>, between lo and hi, where a person (60 cm, and a step either side of
    /// the leaf) can come up to the doorway and turn into it on both sides with no ladder's or lift's well in the way, else where it was.
    /// Found 2026-11-29 on Karl's cockpit-window Zero Day: a cabin door put in the middle of its wall opened beside a 2 m lift's well with
    /// 35 cm to pass it.
    /// </summary>
    public static double OffRisers(ShipDesign d, int deck, bool alongZ, double wall, double lo, double hi, double at, double half)
    {
        bool Clear(double sv) => Clears(d, deck, alongZ, wall, sv, half);
        if (hi < lo || Clear(at))
            return at;
        for (var step = 0.05; step <= hi - lo + 1e-6; step += 0.05)
            foreach (var sv in new[] { at + step, at - step })
                if (sv >= lo - 1e-6 && sv <= hi + 1e-6 && Clear(sv))
                    return sv;
        return at;
    }

    /// <summary>A door the designer placed and the player never slid (automatic placement, at the middle of its wall).</summary>
    private static bool Untouched(ShipDesign d, RoomDoor k) => !d.ManualDoors && Math.Abs(k.T - 0.5) < 1e-9;

    /// <summary>Can a person come up to a doorway at sv along the wall, on both sides, with no riser's well in the way (<see cref="OffRisers"/>)?</summary>
    public static bool Clears(ShipDesign d, int deck, bool alongZ, double wall, double sv, double half)
    {
        const double reach = Tolerances.DoorReach, side = Tolerances.DoorSide;
        foreach (var k in d.Risers)
        {
            if (!OnDeck(d, k, deck))
                continue;
            var (hx, hz) = k.Half;
            double gx = hx + DesignRisers.LiftGap, gz = hz + DesignRisers.LiftGap;
            // The way up to the door in plan: along the wall sv +- (half + side), across it wall +- reach.
            var (a0, a1, c0, c1) = alongZ ? (k.Z - gz, k.Z + gz, k.X - gx, k.X + gx) : (k.X - gx, k.X + gx, k.Z - gz, k.Z + gz);
            if (a0 < sv + half + side && a1 > sv - half - side && c0 < wall + reach && c1 > wall - reach)
                return false;
        }
        return true;
    }

    /// <summary>
    /// A warning when a riser's well, open in a floor over its foot, leaves less than a person's width (<see cref="Tolerances.PersonWidth"/>) beside it on
    /// both sides with floor beyond both its ends, so the room it stands in is cut in two (Karl's cockpit-window Zero Day, 2026-11-29: a 2 m
    /// lift in a 2.5 m cabin left 35 cm, and its fore door could be reached only over the well).
    /// </summary>
    private static void SplitBy(ShipDesign d, Riser k, Check c)
    {
        var (hx, hz) = k.Half;
        double gx = hx + DesignRisers.LiftGap, gz = hz + DesignRisers.LiftGap;
        int foot = -1;
        for (var di = 0; di < d.Decks.Count; di++)
            if (OnDeck(d, k, di) && (foot < 0 || d.Under(di, foot)))
                foot = di;
        foreach (var r in d.Rooms)
        {
            if (r.Deck == foot || r.Kind == "Shaft" || !OnDeck(d, k, r.Deck) || k.X - hx < r.X0 - 0.01 || k.X + hx > r.X1 + 0.01 || k.Z - hz < r.Z0 - 0.01 || k.Z + hz > r.Z1 + 0.01)
                continue;
            var (x0, x1) = r.ToHull ? Edges(d, r, k.Z, 1.0) : (r.X0, r.X1);
            double t = r.WallThick, left = k.X - gx - x0 - t, right = x1 - t - (k.X + gx), fore = k.Z - gz - r.Z0 - t, aft = r.Z1 - t - (k.Z + gz);
            var acrossX = left < Tolerances.PersonWidth && right < Tolerances.PersonWidth && fore > 0.1 && aft > 0.1; // (the well spans the room side to side)
            var acrossZ = fore < Tolerances.PersonWidth && aft < Tolerances.PersonWidth && left > 0.1 && right > 0.1;
            if (acrossX || acrossZ)
                c.Issues.Add(new("warn", $"The {k.Kind.ToLowerInvariant()} cuts {Name(r)} on deck {r.Deck + 1} in two: {Math.Max(0, acrossX ? Math.Max(left, right) : Math.Max(fore, aft)):0.00} m beside its well, a person needs {Tolerances.PersonWidth:0.0} m (make it smaller, move it, or widen the room)", $"riser:{k.Id}",
                    Fit: Fit.In(Math.Max(0, acrossX ? Math.Max(left, right) : Math.Max(fore, aft)), Tolerances.PersonWidth, "m beside the well", false, d.Box(r))));
        }
    }

    /// <summary>The middle of a box as <see cref="ShipDesign.Box"/> gives one.</summary>
    internal static double[] Centre(double[] b) => [(b[0] + b[1]) / 2, (b[2] + b[3]) / 2, (b[4] + b[5]) / 2];

    /// <summary>The longest wall two rooms on one deck share in plan (0 when they don't touch, or stand on different decks).</summary>
    internal static double SharedWall(Room a, Room b)
    {
        if (a.Deck != b.Deck)
            return 0;
        double ox = Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0), oz = Math.Min(a.Z1, b.Z1) - Math.Max(a.Z0, b.Z0);
        const double touch = 0.05; // (walls back to back)
        return Math.Max(0, Math.Max(Math.Abs(oz) <= touch ? ox : 0, Math.Abs(ox) <= touch ? oz : 0));
    }

    /// <summary>Does a riser stand on this deck (it stops there, or passes up through it)?</summary>
    public static bool OnDeck(ShipDesign d, Riser k, int deck)
    {
        if (deck < 0 || deck >= d.Decks.Count || k.From < 0 || k.To < 0 || k.From >= d.Decks.Count || k.To >= d.Decks.Count)
            return false;
        double f0 = d.Decks[k.From].Floor, f1 = d.Decks[k.To].Floor, f = d.Decks[deck].Floor;
        return f >= Math.Min(f0, f1) - 1e-6 && f <= Math.Max(f0, f1) + 1e-6 && (d.Decks[deck].Hull == d.Decks[k.From].Hull);
    }

    /// <summary>A room's world box, out to the skin where it expands.</summary>
    public static double[] Outer(ShipDesign d, Room r)
    {
        var b = d.Box(r);
        if (!r.ToHull)
            return b;
        double lo = r.X0, hi = r.X1;
        var dk = d.DeckOf(r);
        var (s0, s1) = Span(d, r);
        // The along axis is world z on decks along the length, world y on stacked decks (Box and World agree).
        var (iv0, iv1) = d.Stacked ? (2, 3) : (4, 5);
        b[iv0] = Math.Min(b[iv0], s0); b[iv1] = Math.Max(b[iv1], s1);
        for (var v = s0; v <= s1 + 1e-6; v += Math.Max(0.25, (s1 - s0) / 8))
            foreach (var up in new[] { 0.05, dk.Height / 2, dk.Height - 0.02 })
            {
                var (l, rr) = Edges(d, r, v, up);
                (lo, hi) = (Math.Min(lo, l), Math.Max(hi, rr));
            }
        b[0] = lo; b[1] = hi;
        return b;
    }

    /// <summary>A room's floor area (out to the skin where it expands).</summary>
    public static double Area(ShipDesign d, Room r)
    {
        if (!r.ToHull)
            return r.Area;
        var (s0, s1) = Span(d, r);
        var n = Math.Max(2, (int)Math.Ceiling((s1 - s0) / 0.25));
        var a = 0.0;
        for (var i = 0; i < n; i++)
        {
            var (l, rr) = Edges(d, r, s0 + (s1 - s0) * (i + 0.5) / n, 0.05);
            a += (rr - l) * (s1 - s0) / n;
        }
        return a;
    }

    /// <summary>Whether the skin of a room's body is there at a height over its floor at v, Tolerances.PersonWidth wide (Edges falls back to the floor's
    /// width over a nose lower than the deck, so its width there says nothing of head room).</summary>
    private static bool SkinOver(ShipDesign d, Room r, double v, double up)
    {
        var w = d.World(d.Decks[r.Deck], 0, v, up);
        var home = HomeBody(d, r);
        foreach (var h in d.Hulls)
            if (h == home && h.SkinHalf(w[2] - h.Z, w[1] - h.Y) > Tolerances.PersonWidth / 2 + 0.07)
                return true;
        return false;
    }


    /// <summary>A room that follows the hull, as triangles: its floor, ceiling, sides and ends, sampled every 50 cm along and four heights up.</summary>
    public static DesignMesh RoomMesh(ShipDesign d, Room r)
    {
        var m = new DesignMesh();
        var dk = d.DeckOf(r);
        var col = DesignMesh.Hex(RoomKinds.Find(r.Kind)!.Colour);
        var (s0, s1) = Span(d, r);
        var nv = Math.Max(1, (int)Math.Ceiling((s1 - s0) / 0.5));
        const int nu = 4;
        (double, double, double) P(double u, double v, double up) { var w = d.World(dk, u, v, up); return (w[0], w[1], w[2]); }
        double V(int i) => s0 + (s1 - s0) * i / nv;
        double Up(int k) => dk.Height * k / nu;
        for (var i = 0; i < nv; i++)
        {
            for (var k = 0; k < nu; k++)
            {
                var (a0, b0) = Edges(d, r, V(i), Up(k));
                var (a1, b1) = Edges(d, r, V(i + 1), Up(k));
                var (a2, b2) = Edges(d, r, V(i), Up(k + 1));
                var (a3, b3) = Edges(d, r, V(i + 1), Up(k + 1));
                m.Quad(P(a0, V(i), Up(k)), P(a1, V(i + 1), Up(k)), P(a3, V(i + 1), Up(k + 1)), P(a2, V(i), Up(k + 1)), DesignMesh.Tone(col, 0.8), false);
                m.Quad(P(b0, V(i), Up(k)), P(b1, V(i + 1), Up(k)), P(b3, V(i + 1), Up(k + 1)), P(b2, V(i), Up(k + 1)), DesignMesh.Tone(col, 0.8), false);
            }
            var (f0, g0) = Edges(d, r, V(i), 0);
            var (f1, g1) = Edges(d, r, V(i + 1), 0);
            // Floor a person can stand on (Karl, 2026-11-24): where the room is still Tolerances.PersonWidth wide at head height. The rest of the
            // floor, under a skin that slopes in too low to stand, is drawn grey.
            var hh = Math.Min(Tolerances.PersonHead, dk.Height - 0.02);
            var (h0, k0) = Edges(d, r, V(i), hh);
            var (h1, k1) = Edges(d, r, V(i + 1), hh);
            (h0, k0) = (Math.Clamp(h0, f0, g0), Math.Clamp(k0, f0, g0));
            (h1, k1) = (Math.Clamp(h1, f1, g1), Math.Clamp(k1, f1, g1));
            var stand = k0 - h0 >= Tolerances.PersonWidth && k1 - h1 >= Tolerances.PersonWidth && SkinOver(d, r, V(i), hh) && SkinOver(d, r, V(i + 1), hh);
            var grey = ((byte)96, (byte)100, (byte)106);
            if (stand)
            {
                m.Quad(P(h0, V(i), 0.02), P(k0, V(i), 0.02), P(k1, V(i + 1), 0.02), P(h1, V(i + 1), 0.02), col, false);
                if (h0 - f0 > 0.01 || h1 - f1 > 0.01)
                    m.Quad(P(f0, V(i), 0.02), P(h0, V(i), 0.02), P(h1, V(i + 1), 0.02), P(f1, V(i + 1), 0.02), grey, false);
                if (g0 - k0 > 0.01 || g1 - k1 > 0.01)
                    m.Quad(P(k0, V(i), 0.02), P(g0, V(i), 0.02), P(g1, V(i + 1), 0.02), P(k1, V(i + 1), 0.02), grey, false);
            }
            else
                m.Quad(P(f0, V(i), 0.02), P(g0, V(i), 0.02), P(g1, V(i + 1), 0.02), P(f1, V(i + 1), 0.02), grey, false);
            var (c0, e0) = Edges(d, r, V(i), dk.Height);
            var (c1, e1) = Edges(d, r, V(i + 1), dk.Height);
            m.Quad(P(c0, V(i), dk.Height), P(e0, V(i), dk.Height), P(e1, V(i + 1), dk.Height), P(c1, V(i + 1), dk.Height), DesignMesh.Tone(col, 0.9), false);
        }
        // Its ends where it stops, the run-on ones too (closed across the skin there).
        foreach (var v in new[] { s0, s1 })
            for (var k = 0; k < nu; k++)
            {
                var (a0, b0) = Edges(d, r, v, Up(k));
                var (a1, b1) = Edges(d, r, v, Up(k + 1));
                m.Quad(P(a0, v, Up(k)), P(b0, v, Up(k)), P(b1, v, Up(k + 1)), P(a1, v, Up(k + 1)), DesignMesh.Tone(col, 0.7), false);
            }
        return m;
    }

    private static double Half(Station s, double y)
    {
        if (y < s.P[0].Y || y > s.P[^1].Y)
            return -1;
        for (var k = 0; k < s.P.Count - 1; k++)
            if (y <= s.P[k + 1].Y)
                return s.P[k].H + (s.P[k + 1].H - s.P[k].H) * (y - s.P[k].Y) / (s.P[k + 1].Y - s.P[k].Y);
        return s.P[^1].H;
    }

    private static string OtherName(ShipDesign d, HullBody h, double[] at) =>
        d.Hulls.FirstOrDefault(o => o != h && o.Depth(at[0], at[1], at[2]) > 0.05)?.Name ?? "another body";

    public static string Name(Room r) => r.Label.Length > 0 ? r.Label : r.Kind;

    // ---- the page's JSON

    // Each hull copy's mesh as last written, under the key of all it was made from: an edit that leaves a body, the bodies that cut it and
    // its openings alone (a room, a deck, another body far off) sends the same text without lofting and cutting it again.

    /// <summary>The hangar and airlock voids as text, for the keys of the room shells and interiors built round them.</summary>
    private static string VoidsKey(List<Void>? voids)
    {
        if (voids is null || voids.Count == 0)
            return "";
        var k = new StringBuilder("|v");
        foreach (var v in voids)
            foreach (var a in (double[][])[v.O, v.X, v.Y, v.Z, v.Lo, v.Hi])
                foreach (var x in a)
                    k.Append(',').Append(x.ToString("R"));
        return k.ToString();
    }

    private static string MeshKey(ShipDesign d, HullBody h)
    {
        var k = new StringBuilder(MeshJson(h)).Append(Holes ? 'H' : 'h');
        if (d.CladSource(h) is var cs && cs != h)
            k.Append('@').Append(CladKeyOf(cs));
        var box = h.Bounds();
        foreach (var o in d.Hulls)
            if (o != h && Overlap(o.Bounds(), box))
                k.Append('|').Append(MeshJson(o));
        if (Holes)
            foreach (var p in d.Pieces)
                if (p.Id != Ctx.HoleSkip && p.Hull == h.Id && PieceKinds.Find(p.Kind) is { } fk && (fk.Opening is not null || PieceDocking.FootprintOf(p, fk) is not null || p.Kind == DesignLightBars.Hull))
                {
                    // (an opening cuts the skin; a drive's footprint only the cladding (HullMeshes' CladOnly cuts); a hull bar cuts the
                    // cladding: DesignLightBars.HullBarCutter. All three move the mesh, so all three are in its key.)
                    k.Append('#').Append(p.ToJson().ToJsonString());
                    if (PieceKinds.Find(p.Kind) is { Socket: "window" } wk) // (its cut runs out of its room's wall: a room moved moves it)
                        k.Append('>').Append(string.Join(',', PieceRay(d, h, p, wk).Out.Select(v => v.ToString("R"))));
                }
        // The connections' mouths (their shapes, not their cladding).
        foreach (var j in d.Joins)
            if (j.A.Hull == h.Id || j.B.Hull == h.Id)
                k.Append('&').Append(j.GeomKey(d));
        k.Append(GlassCutKey(d, h));
        return k.ToString();
    }

    /// <summary>A piece's mesh in the ship's frame (what the scene sends for it); <paramref name="copies"/> false leaves out its mirrored and paired copies (DesignParts' colliders mirror one piece's hull themselves); <paramref name="shut"/> draws every door leaf shut (the game's doors start so); <paramref name="blanks"/> false leaves out an empty module socket's blanking cover (the game draws it while the socket is empty: ConstructRender.DrawSocketBlanks).</summary>
    public static DesignMesh PieceMesh(ShipDesign d, Piece p, bool copies = true, bool shut = false, bool blanks = true, bool square = false)
    {
        var h = d.Hull(p.Hull)!;
        var kind = PieceKinds.Find(p.Kind)!;
        var w = PieceFamilies.PlaceOf(d, h, p);
        var m = new DesignMesh();
        var across = kind.Footprint is not null ? p.Hole : 1;
        // A socket plate is laid out square and turned onto the skin's slope, lifted clear of it, its skirt down to it (DesignSocketPads);
        // the game turns its parts by the same tilt (DesignParts.Pieces.cs). <paramref name="square"/>: the square layout alone (the game's).
        var tilt = square ? null : DesignSocketPads.Of(h, p, w);
        var tiltFrom = m.P.Count / 3;
        m.Frame(w.O[0] - w.Y[0] * p.Recess, w.O[1] - w.Y[1] * p.Recess, w.O[2] - w.Y[2] * p.Recess, w.X, w.Y, w.Z, p.Size, across);
        if (kind.Socket == "ramp")
        {
            // A boarding ramp starts flush with the floor of the room it opens into (Karl, 2026-11-24): its well runs in from the
            // skin to that floor, and its ramp lies in that floor, lowered out of the hatch and run out (Karl, 2026-11-27: DesignRamp).
            var t = RampDepth(d, p, w);
            var rop = DesignRamp.OpeningOf(p);
            PieceKinds.RampFrame(m, (t ?? 1.0) / p.Size, rop.Hx, rop.Hz);
            DesignRamp.Draw(m, p, w, t ?? 0, shut);
            m.Frame(w.O[0] - w.Y[0] * p.Recess, w.O[1] - w.Y[1] * p.Recess, w.O[2] - w.Y[2] * p.Recess, w.X, w.Y, w.Z, p.Size, across); // (its cladding on the skin)
        }
        else if (kind.Socket == "window")
        {
            // Glazed as the piece asks (Karl, 2026-11-25): double or single, the inner pane its depth in; laid on the skin, following its
            // slope and curve (Karl, 2026-11-27), and lined on in to the wall of the room it looks out of (DesignWindows.cs). Flat where no
            // skin is under it.
            if (!PieceWindowLaid(d, h, p, kind, m))
            {
                var (ghx, ghz) = DesignWindowPieces.Half(p);
                PieceKinds.WindowFrame(m, ghx, ghz, p.FrameW / Math.Max(0.05, p.Size));
                PieceKinds.Glazing(m, ghx, ghz, p.Depth / p.Size, p.Double);
                WindowSleeve(d, h, p, kind, m);
            }
        }
        else if (kind.Socket == "cargo")
        {
            var (cw, ckx, ckz) = CargoWellSlant(d, p, kind);
            PieceKinds.CargoHatch(m, cw, ckx * p.Hole, ckz * p.Hole); // (per unit of the mesh's X and Z, which the frame scales across by Hole) // (its well runs in to its room's wall and no further, on a slant where the wall meets it so: DesignWindows.cs)
        }
        else if (PieceWeapons.MountOf(p.Kind) is { } mk)
        {
            if (DesignSocketPads.Tilts(p.Kind) && p.Recess <= 0 && p.Surface == "skin")
            {
                // (a module socket stands square, as the game's part does: on its mount's square frame, not the skin's slope)
                var (fx, fy, fz) = DesignSocketPads.MountFrame(w);
                m.Frame(w.O[0], w.O[1], w.O[2], fx, fy, fz, p.Size, across);
            }
            PieceWeapons.Draw(m, mk, p, blanks); // a weapon mount or module socket: the game's part (brief F, 2026-12-02)
        }
        else if (kind.Socket == "shaft")
            PieceKinds.BoardingHatch(m, HatchWellDepth(d, p, w)); // (its well in to the floor over it and no further)
        else if (!PieceFamilies.Draw(d, p, w, m, shut))
            kind.Draw(m);
        if (p.RecessClad && p.Recess > 0)
        {
            // Its recess's walls clad (DesignRecess): round its opening, or round a piece with none at its own reach.
            m.Frame(w.O[0] - w.Y[0] * p.Recess, w.O[1] - w.Y[1] * p.Recess, w.O[2] - w.Y[2] * p.Recess, w.X, w.Y, w.Z, p.Size, across);
            var ro = DesignHangar.OpeningOf(p, w) ?? kind.Opening;
            DesignRecess.Draw(d, p, m, ro is { } rq ? rq.Hx + 0.15 : 0.6, ro is { } rq2 ? rq2.Hz + 0.15 : 0.6);
        }
        if (p.Clad > 0 && (DesignHangar.OpeningOf(p, w) is { } so ? so : kind.Opening) is { } op)
        {
            // Cladding: a plate band round the opening's frame, flush on the skin (its width in metres, whatever the size).
            double cl = p.Clad / p.Size, hx = op.Hx + 0.15, hz = op.Hz + 0.15;
            m.Box(-hx - cl, 0.005, -hz - cl, hx + cl, 0.07, -hz, PieceKinds.Armour);
            m.Box(-hx - cl, 0.005, hz, hx + cl, 0.07, hz + cl, PieceKinds.Armour);
            m.Box(-hx - cl, 0.005, -hz, -hx, 0.07, hz, PieceKinds.Armour);
            m.Box(hx, 0.005, -hz, hx + cl, 0.07, hz, PieceKinds.Armour);
        }
        if (tilt is { } tl)
        {
            if (tl.Moves)
                DesignSocketPads.Apply(tl, m, tiltFrom);
            DesignSocketPads.Skirt(h, tl.Pad, m, h.Paint(tl.Foot[2] - h.Z, 0.5, 1, 0, plain: true), !DesignEngines.Socketed(p.Kind)); // (in the skin's own colour, drawn in the ship's frame)
        }
        if (!square)
            DesignShrouds.Draw(d, h, p, w, m); // (an engine's shroud, in the ship's frame, on its plate as tilted: the game makes it an element of its own, DesignParts.Shrouds.cs)
        if (copies && p.Mirror)
            m.MirrorFrom(0, Placement.BodyX(h, p));
        if (copies && Placement.Paired(h, p))
            m.MirrorFrom(0, 0);
        return m;
    }

    public static string Json(ShipDesign d)
    {
        var ctx = Ctx;
        if (ctx.Meshes.Count > 4 * ShipDesign.MaxHulls)
            ctx.Meshes.Clear();
        if (ctx.Parts.Count > 4096)
            ctx.Parts.Clear();
        var (shapes, plans) = (ShipDesign.Whole(() => Shapes(d)), ShipDesign.Whole(() => Plans(d)));
        var was = ShipDesign.Exact;
        ShipDesign.Exact = true; // every key below from whole numbers (the scene's own text is written by S, which rounds anyway)
        try { return Json(d, shapes, plans); }
        finally { ShipDesign.Exact = was; }
    }

    /// <summary>
    /// Plan view's deck (Karl, 2026-11-28: the Plan tab looks straight down on a deck with what is above it cut away): the rooms drawn whole
    /// (those on the deck and those running through its floor), the deck's floor along the up axis and the cut's height over it, a little
    /// under the lowest ceiling of the deck's own rooms so their ceilings and strips go but their walls stay. Null when Plan view is off.
    /// </summary>
    public static (int Deck, double Floor, double Cut, HashSet<int> Rooms)? PlanOf(ShipDesign d)
    {
        if (Ctx.Plan is not { } pd || pd < 0 || pd >= d.Decks.Count)
            return null;
        var fl = d.Decks[pd].Floor;
        var rooms = new HashSet<int>();
        var low = double.MaxValue;
        foreach (var r in d.Rooms)
        {
            var b = d.Box(r);
            var through = d.Stacked ? b[4] < fl - 0.1 && b[5] >= fl - 0.01 : b[2] <= fl + 0.01 && b[3] > fl + 0.1;
            if (r.Deck != pd && !through)
                continue;
            rooms.Add(r.Id);
            if (r.Deck == pd)
                low = Math.Min(low, d.Stacked ? b[5] - b[4] : b[3] - b[2]);
        }
        var h = low < double.MaxValue ? low : d.Decks[pd].Height;
        return (pd, fl, Math.Max(1.2, h - 0.3), rooms);
    }

    /// <summary>The room a floor point is in (the Plan tab's drop): its plan box holds the point and the point is between its floor (less
    /// 30 cm) and its top; the smallest such room, else null.</summary>
    public static Room? RoomAt(ShipDesign d, double[] at)
    {
        int al = d.Stacked ? 1 : 2, up = d.Stacked ? 2 : 1;
        Room? best = null;
        var area = double.MaxValue;
        foreach (var r in d.Rooms)
        {
            var b = d.Box(r);
            // (box: [x0, x1, a0, a1, b0, b1] by axis x, y, z; the floor is the low end of up, or the high end on a stacked design)
            double l0 = b[2 * al], l1 = b[2 * al + 1], u0 = b[2 * up], u1 = b[2 * up + 1];
            var floor = d.Stacked ? u1 : u0;
            var inUp = d.Stacked ? at[up] <= floor + 0.3 && at[up] >= u0 : at[up] >= floor - 0.3 && at[up] <= u1;
            if (!inUp || at[0] < b[0] || at[0] > b[1] || at[al] < l0 || at[al] > l1)
                continue;
            var a = (b[1] - b[0]) * (l1 - l0);
            if (a < area)
                (best, area) = (r, a);
        }
        return best;
    }

    private static string Json(ShipDesign d, string shapes, string plans)
    {
        var c = Checks(d);
        var windowWays = WindowWays(d);
        var doorKey = Doors(c.Doors) + "~" + Doors(windowWays) + "~" + CutsKey(new LiningSurface().By(new GlazedPaneCutter(d)).Cuts); // (a room's walls open behind its windows too, a glazed one's cut to its panes)
        HashSet<int>? shown = null;
        if (RoomView is { } rv && d.RoomById(rv.Room) is not null)
        {
            shown = [rv.Room];
            if (rv.Connected && c.Joined.TryGetValue(rv.Room, out var nb))
                shown.UnionWith(nb);
        }
        var roomOnly = shown is not null; // Room view: nothing of the ship but its rooms
        var plan = roomOnly ? null : PlanOf(d);
        if (plan is { } pl)
            shown = pl.Rooms;
        var pieceVoids = shown is not null ? PieceVoids(d) : null;
        var voidKey = VoidsKey(pieceVoids);
        var bare = roomOnly || Light; // no hull meshes
        var empty = "{\"p\":[],\"c\":[]}";
        var sb = new StringBuilder(1 << 16);
        sb.Append("{\"name\":").Append(Q(d.Name)).Append(",\"roomView\":").Append(!roomOnly ? "null" : "[" + string.Join(',', shown!) + "]")
          .Append(",\"plan\":").Append(plan is { } pj ? "{\"deck\":" + pj.Deck + ",\"floor\":" + ShipDesign.S(pj.Floor) + ",\"cut\":" + ShipDesign.S(pj.Cut) + ",\"rooms\":[" + string.Join(',', pj.Rooms) + "]}" : "null");
        sb.Append(",\"stacked\":").Append(d.Stacked ? "true" : "false").Append(",\"manualDoors\":").Append(d.ManualDoors ? "true" : "false").Append(",\"hulls\":[");
        for (var i = 0; i < d.Hulls.Count; i++)
        {
            var h = d.Hulls[i];
            if (i > 0) sb.Append(',');
            sb.Append("{\"id\":").Append(h.Id).Append(",\"name\":").Append(Q(h.Name))
              .Append(",\"x\":").Append(ShipDesign.S(h.X)).Append(",\"y\":").Append(ShipDesign.S(h.Y)).Append(",\"z\":").Append(ShipDesign.S(h.Z))
              .Append(",\"mirror\":").Append(h.Mirror ? "true" : "false").Append(",\"cut\":").Append(h.Cut ? "true" : "false").Append(",\"skin\":").Append(Q(h.Skin))
              .Append(",\"clad\":{\"kind\":").Append(Q(h.Clad)).Append(",\"seed\":").Append(h.CladSeed).Append(",\"size\":").Append(ShipDesign.S(h.CladSize)).Append(",\"depth\":").Append(ShipDesign.S(h.CladDepth)).Append(",\"material\":").Append(Q(CladMat(d, h))).Append(",\"damage\":").Append(ShipDesign.S(d.CladSource(h).Damage)).Append('}')
              .Append(",\"cladFrom\":").Append(h.CladFrom != 0 && d.Hull(h.CladFrom) is not null ? h.CladFrom.ToString() : "null")
              .Append(",\"cladOwn\":{\"kind\":").Append(Q(h.Clad)).Append(",\"seed\":").Append(h.CladSeed).Append(",\"size\":").Append(ShipDesign.S(h.CladSize)).Append(",\"depth\":").Append(ShipDesign.S(h.CladDepth)).Append(",\"material\":").Append(Q(h.CladMaterial)).Append('}')
              .Append(",\"material\":").Append(Q(h.Material)).Append(",\"damage\":").Append(ShipDesign.S(h.Damage)).Append(",\"damageSeed\":").Append(h.DamageSeed)
              .Append(",\"cladFore\":").Append(h.CladFore ? "true" : "false").Append(",\"cladAft\":").Append(h.CladAft ? "true" : "false").Append(",\"cladSmooth\":").Append(h.CladSmooth ? "true" : "false")
              .Append(",\"roundFore\":").Append(ShipDesign.S(h.RoundFore)).Append(",\"roundAft\":").Append(ShipDesign.S(h.RoundAft))
              .Append(",\"roundMaxFore\":").Append(ShipDesign.S(h.RoundLimit(false))).Append(",\"roundMaxAft\":").Append(ShipDesign.S(h.RoundLimit(true)))
              .Append(",\"paint\":{\"accent\":").Append(Q(h.Accent)).Append(",\"amount\":").Append(ShipDesign.S(h.AccentAmount)).Append(",\"pattern\":").Append(Q(h.Pattern))
              .Append(",\"stripe\":").Append(ShipDesign.S(h.Stripe)).Append(",\"wear\":").Append(ShipDesign.S(h.Wear)).Append(",\"seed\":").Append(h.PaintSeed).Append('}')
              .Append(",\"stations\":[");
            for (var s = 0; s < h.Stations.Count; s++)
            {
                if (s > 0) sb.Append(',');
                sb.Append("{\"z\":").Append(ShipDesign.S(h.Stations[s].Z)).Append(",\"p\":[");
                for (var k = 0; k < h.Stations[s].P.Count; k++)
                    sb.Append(k > 0 ? "," : "").Append('[').Append(ShipDesign.S(h.Stations[s].P[k].H)).Append(',').Append(ShipDesign.S(h.Stations[s].P[k].Y)).Append(']');
                sb.Append("]}");
            }
            sb.Append("],\"copies\":").Append(bare ? "null" : "[");
            var key = bare ? "" : MeshKey(d, h);
            for (var copy = 0; copy < (bare ? 0 : h.Copies); copy++)
            {
                if (copy > 0) sb.Append(',');
                if (!Ctx.Meshes.TryGetValue((h.Id, copy), out var hit) || hit.Key != key)
                {
                    var (skin, fore, aft, sc, fc, ac) = HullMeshes(d, h, copy);
                    var one = new StringBuilder(1 << 14);
                    one.Append("{\"copy\":").Append(copy).Append(",\"cladFit\":").Append(Ctx.CladFitSize > 0 ? ShipDesign.S(Ctx.CladFitSize) : "null").Append(",\"skinClad\":");
                    sc.Write(one, Made($"h{h.Id}.{copy}.skinClad"));
                    one.Append(",\"foreClad\":");
                    fc.Write(one, Made($"h{h.Id}.{copy}.foreClad"));
                    one.Append(",\"aftClad\":");
                    ac.Write(one, Made($"h{h.Id}.{copy}.aftClad"));
                    one.Append(",\"skin\":");
                    skin.Write(one, Made($"h{h.Id}.{copy}.skin"));
                    one.Append(",\"fore\":");
                    fore.Write(one, Made($"h{h.Id}.{copy}.fore"));
                    one.Append(",\"aft\":");
                    aft.Write(one, Made($"h{h.Id}.{copy}.aft"));
                    one.Append('}');
                    Ctx.Meshes[(h.Id, copy)] = hit = (key, one.ToString());
                }
                sb.Append(hit.Json);
            }
            sb.Append(bare ? "}" : "]}");
        }
        sb.Append("],\"joins\":[");
        for (var i = 0; i < d.Joins.Count; i++)
        {
            var j = d.Joins[i];
            if (i > 0) sb.Append(',');
            sb.Append("{\"id\":").Append(j.Id).Append(",\"section\":").Append(Q(j.Section)).Append(",\"w\":").Append(ShipDesign.S(j.WA))
              .Append(",\"h\":").Append(ShipDesign.S(j.HA)).Append(",\"wb\":").Append(ShipDesign.S(j.WB)).Append(",\"hb\":").Append(ShipDesign.S(j.HB))
              .Append(",\"twist\":").Append(ShipDesign.S(j.Twist)).Append(",\"rotA\":").Append(ShipDesign.S(j.RotA)).Append(",\"rotB\":").Append(ShipDesign.S(j.RotB)).Append(",\"sweepUp\":").Append(ShipDesign.S(j.SweepUp)).Append(",\"sweepFore\":").Append(ShipDesign.S(j.SweepFore)).Append(",\"bias\":").Append(ShipDesign.S(j.Bias)).Append(",\"segments\":").Append(j.Segments).Append(",\"mirror\":").Append(j.Mirror ? "true" : "false")
              .Append(",\"squareHole\":").Append(j.SquareHole ? "true" : "false").Append(",\"flare\":").Append(ShipDesign.S(j.Flare)).Append(",\"buttress\":").Append(ShipDesign.S(j.Buttress)).Append(",\"follow\":").Append(j.Follow ? "true" : "false").Append(",\"openA\":").Append(ShipDesign.S(j.OpenA)).Append(",\"openB\":").Append(ShipDesign.S(j.OpenB))
              .Append(",\"leaveA\":").Append(ShipDesign.S(j.LeaveA)).Append(",\"leaveB\":").Append(ShipDesign.S(j.LeaveB)).Append(",\"leaveForeA\":").Append(ShipDesign.S(j.LeaveForeA)).Append(",\"leaveForeB\":").Append(ShipDesign.S(j.LeaveForeB))
              .Append(",\"tanA\":").Append(ShipDesign.S(j.TanA)).Append(",\"tanB\":").Append(ShipDesign.S(j.TanB))
              .Append(",\"collar\":").Append(j.Collar ? "true" : "false").Append(",\"collarHeight\":").Append(ShipDesign.S(j.CollarHeight)).Append(",\"collarMargin\":").Append(ShipDesign.S(j.CollarMargin)).Append(",\"collarBevel\":").Append(ShipDesign.S(j.CollarBevel))
              .Append(",\"faceA\":").Append(Q(HullJoin.Faces[j.A.Face])).Append(",\"faceB\":").Append(Q(HullJoin.Faces[j.B.Face]))
              .Append(",\"clad\":{\"kind\":").Append(Q(j.Clad)).Append(",\"seed\":").Append(j.CladSeed).Append(",\"size\":").Append(ShipDesign.S(j.CladSize)).Append(",\"depth\":").Append(ShipDesign.S(j.CladDepth)).Append('}')
              .Append(",\"buttressClad\":{\"kind\":").Append(Q(j.ButtressClad)).Append(",\"seed\":").Append(j.ButtressSeed).Append(",\"size\":").Append(ShipDesign.S(j.ButtressSize)).Append(",\"depth\":").Append(ShipDesign.S(j.ButtressDepth)).Append('}')
              .Append(",\"matchClad\":").Append(j.MatchClad ? "true" : "false").Append(",\"matchButtress\":").Append(j.MatchButtress ? "true" : "false")
              .Append(",\"matchColour\":").Append(j.MatchColour ? "true" : "false")
              .Append(",\"paint\":{\"skin\":").Append(Q(j.Own.Skin)).Append(",\"accent\":").Append(Q(j.Own.Accent)).Append(",\"amount\":").Append(ShipDesign.S(j.Own.AccentAmount)).Append(",\"pattern\":").Append(Q(j.Own.Pattern)).Append(",\"wear\":").Append(ShipDesign.S(j.Own.Wear)).Append(",\"seed\":").Append(j.Own.PaintSeed).Append(",\"material\":").Append(Q(j.Own.Material)).Append('}')
              .Append(",\"material\":").Append(Q(j.PaintOf(d).Material)).Append(",\"cladMaterial\":").Append(Q(j.MatchColour ? d.Hull(j.A.Hull)?.CladMaterial ?? "Hull" : "Hull"))
              .Append(",\"mesh\":");
            var jKg = JoinKgKey(d, j, shapes);
            if (roomOnly)
                sb.Append(empty);
            else
            sb.Append(Part("j" + j.Id, j.Id + ":" + j.ToJson(d).ToJsonString() + "|" + Paint(d.Hull(j.A.Hull)) + (j.MatchClad || j.MatchButtress ? "@" + (d.Hull(j.A.Hull) is { } jha ? CladKeyOf(d.CladSource(jha)) : "") : "") + "|" + d.Hull(j.B.Hull)?.ShapeKey() + "|" + shapes,
                () => { var t = new StringBuilder(); var jm = j.Mesh(d); KeepKg("j" + j.Id, jKg, DesignStats.SkinKg(jm)); jm.Write(t, Made("j" + j.Id)); return t.ToString(); }));
            sb.Append('}');
        }
        sb.Append("],\"pieces\":[");
        var pieceKeys = new Dictionary<int, string>(d.Pieces.Count); // (each piece's mesh key, which its mass for the stats is kept under)
        for (var i = 0; i < d.Pieces.Count; i++)
        {
            var p = d.Pieces[i];
            var h = d.Hull(p.Hull)!;
            var kind = PieceKinds.Find(p.Kind)!;
            var w = PieceFamilies.PlaceOf(d, h, p);
            // Its mesh follows its body's shape and (a ramp, a mount's trunk: TrunkDepth) the rooms' plans.
            var pKey = PieceKgKey(d, p, kind, shapes, plans);
            pieceKeys[p.Id] = pKey;
            var mesh = roomOnly ? empty : Part("p" + p.Id, pKey, () =>
            {
                var text = new StringBuilder();
                var pm = PieceMesh(d, p);
                KeepKg("p" + p.Id, pKey, DesignStats.PieceKg(p, pm)); // (its mass for the stats, from the mesh just made)
                List<(int Kind, DesignMesh Mesh)>? moving = null;
                if (pm.Anims is not null)
                    (pm, moving) = pm.SplitAnim(); // (its moving runs, each kind a mesh of its own: "anim":[{"kind":K,"mesh":{...}}], DesignAnim)
                if (pm.Glows is null)
                    pm.Write(text, Made("p" + p.Id));
                else
                {
                    // Its lit runs (a light bar's strip) as a mesh of their own, which the page draws unlit: "mesh":{...},"glow":{...}.
                    var (solid, lit) = pm.SplitGlow();
                    solid.Write(text, Made("p" + p.Id));
                    text.Append(",\"glow\":");
                    lit.Write(text, Made("pg" + p.Id));
                }
                if (moving is not null)
                {
                    text.Append(",\"anim\":[");
                    for (var k = 0; k < moving.Count; k++)
                    {
                        text.Append(k > 0 ? "," : "").Append("{\"kind\":").Append(moving[k].Kind).Append(",\"mesh\":");
                        moving[k].Mesh.Write(text, Made("pa" + moving[k].Kind + "." + p.Id));
                        text.Append('}');
                    }
                    text.Append(']');
                }
                return text.ToString();
            });
            if (i > 0) sb.Append(',');
            sb.Append("{\"id\":").Append(p.Id).Append(",\"kind\":").Append(Q(p.Kind)).Append(",\"hull\":").Append(p.Hull).Append(",\"surface\":").Append(Q(p.Surface))
              .Append(",\"mirror\":").Append(p.Mirror ? "true" : "false").Append(",\"pair\":").Append(p.Pair ? "true" : "false").Append(",\"size\":").Append(ShipDesign.S(p.Size)).Append(",\"recess\":").Append(ShipDesign.S(p.Recess)).Append(",\"clad\":").Append(ShipDesign.S(p.Clad))
              .Append(",\"recessClad\":").Append(p.RecessClad ? "true" : "false").Append(",\"cladHull\":").Append(p.CladHull ? "true" : "false").Append(",\"revealClad\":").Append(p.RevealClad ? "true" : "false")
              .Append(",\"gap\":").Append(ShipDesign.S(p.Gap)).Append(",\"hole\":").Append(ShipDesign.S(p.Hole)).Append(",\"depth\":").Append(ShipDesign.S(p.Depth)).Append(",\"double\":").Append(p.Double ? "true" : "false")
              .Append(",\"feed\":").Append(p.Feed).Append(",\"feeds\":").Append(PieceWeapons.IsFeeder(p.Kind) && PieceDocking.FeedOf(d, p) is { } fg ? fg.Id : 0)
              .Append(",\"mountClass\":").Append(PieceWeapons.MountOf(p.Kind)?.Class ?? 0).Append(",\"module\":").Append(Q(p.Module)).Append(",\"moduleDesign\":").Append(DesignReactors.Is(p.Kind) ? Q(p.ModuleDesign) : "\"\"")
              .Append(",\"moduleSocket\":").Append(PieceWeapons.MountOf(p.Kind) is { } mm && PieceWeapons.SocketName(mm) is { } msn ? Q(msn) : "null")
              .Append(",\"moduleTakes\":").Append(Q(PieceWeapons.MountOf(p.Kind)?.Takes ?? ""))
              .Append(",\"moduleOffers\":[").Append(PieceWeapons.MountOf(p.Kind) is { } mo ? string.Join(',', PieceWeapons.Offers(mo).Select(Q)) : "").Append(']')
              .Append(",\"reserve\":").Append(PieceWeapons.Json(d, p))
              .Append(",\"cut\":").Append(kind.Footprint is not null ? "true" : "false")
              .Append(",\"gapAuto\":").Append(ShipDesign.S(AutoGap(d, h, kind.Opening is null ? 0 : 0.15 * p.Size * p.Hole + p.Clad)))
              .Append(",\"onPair\":").Append(h.Copies == 2 ? "true" : "false").Append(",\"turn\":").Append(ShipDesign.S(p.Turn))
              .Append(",\"glassW\":").Append(ShipDesign.S(p.GlassW)).Append(",\"glassH\":").Append(ShipDesign.S(p.GlassH)).Append(",\"shape\":").Append(Q(p.Shape)).Append(",\"wrap\":").Append(p.Wrap ? "true" : "false").Append(",\"mullions\":").Append(p.Mullions ? "true" : "false")
              .Append(PieceFamilies.SceneJson(d, p, w))
              .Append(",\"room\":").Append(p.Room).Append(",\"socket\":").Append(kind.Socket is null ? "null" : Q(kind.Socket)).Append(",\"ok\":").Append(c.PieceOk.GetValueOrDefault(p.Id, true) ? "true" : "false")
              .Append(",\"at\":[").Append(ShipDesign.S(w.O[0])).Append(',').Append(ShipDesign.S(w.O[1])).Append(',').Append(ShipDesign.S(w.O[2])).Append("],\"mesh\":");
            sb.Append(mesh);
            sb.Append('}');
        }
        sb.Append("],\"decks\":[");
        for (var i = 0; i < d.Decks.Count; i++)
            sb.Append(i > 0 ? "," : "").Append("{\"floor\":").Append(ShipDesign.S(d.Decks[i].Floor)).Append(",\"height\":").Append(ShipDesign.S(d.Decks[i].Height))
              .Append(",\"hull\":").Append(d.Decks[i].Hull != 0 && d.Hull(d.Decks[i].Hull) is not null ? d.Decks[i].Hull : 0).Append('}');
        sb.Append("],\"rooms\":[");
        for (var i = 0; i < d.Rooms.Count; i++)
        {
            var r = d.Rooms[i];
            sb.Append(i > 0 ? "," : "").Append("{\"id\":").Append(r.Id).Append(",\"deck\":").Append(r.Deck)
              .Append(",\"x0\":").Append(ShipDesign.S(r.X0)).Append(",\"x1\":").Append(ShipDesign.S(r.X1)).Append(",\"z0\":").Append(ShipDesign.S(r.Z0)).Append(",\"z1\":").Append(ShipDesign.S(r.Z1))
              .Append(",\"kind\":").Append(Q(r.Kind)).Append(",\"label\":").Append(Q(r.Label)).Append(",\"colour\":").Append(Q(RoomKinds.Find(r.Kind)!.Colour))
              .Append(",\"height\":").Append(ShipDesign.S(d.DeckOf(r).Height)).Append(",\"group\":").Append(r.Group).Append(",\"box\":[").Append(string.Join(',', d.Box(r).Select(ShipDesign.S))).Append(']')
              .Append(",\"toHull\":").Append(r.ToHull ? "true" : "false").Append(",\"runOn\":").Append(r.RunOn ? "true" : "false").Append(",\"runAft\":").Append(r.RunAft ? "true" : "false").Append(",\"area\":").Append(ShipDesign.S(Area(d, r))).Append(",\"body\":").Append(HomeBody(d, r)?.Id ?? 0);
            // A room's meshes follow the skin, its own plan and others' (edges, shared walls) and the doors.
            var rk = r.Id + ":" + shapes + "|" + plans + "|" + doorKey; // its own plan is in plans
            var ik = rk + "|" + r.ToJson().ToJsonString() + voidKey; // its interior's look too, and the hangars' voids its shell and interior leave open
            var full = shown?.Contains(r.Id) ?? false; // Room view and Plan view: its shell and interior; the normal scene has neither
            if (shown is not null && !full) { }
            else if (r.ToHull)
            {
                sb.Append(",\"mesh\":");
                sb.Append(MeshPart("rm" + r.Id, rk, () => { var hm = RoomMesh(d, r); ClipToHulls(d, hm, HoloInset, r); return hm; }));
            }
            else
            {
                // Its box as a mesh, bent inside the skin where the hull curves over it.
                sb.Append(",\"boxMesh\":");
                sb.Append(MeshPart("rb" + r.Id, rk, () => RoomBoxMesh(d, r)));
            }
            sb.Append(",\"wallThick\":").Append(ShipDesign.S(r.WallThick));
            sb.Append(",\"glassSet\":").Append(r.Glass.ToJson().ToJsonString()); // (its glass walls and canopy: DesignRoomGlass.cs)
            if (full && (r.WallThick > 0.005 || r.Floor is not ("Plates" or "Hex")))
            {
                sb.Append(",\"wallMesh\":");
                sb.Append(MeshPart("rs" + r.Id, ik, () => { var sm = RoomShell(d, r, c.Doors, windowWays: windowWays, pieceVoids: pieceVoids); ClipToHulls(d, sm, ShellInset, r, ShellOver(r)); GlazeCut(d, r, sm); return sm; }));
            }
            sb.Append(",\"interior\":").Append(Q(r.Interior)).Append(",\"ribSpacing\":").Append(ShipDesign.S(r.RibSpacing))
              .Append(",\"panelColour\":").Append(Q(r.PanelColour)).Append(",\"trimColour\":").Append(Q(r.TrimColour)).Append(",\"lights\":").Append(r.Lights ? "true" : "false").Append(",\"floor\":").Append(Q(r.Floor))
              .Append(",\"wallStyle\":").Append(Q(r.WallStyle)).Append(",\"wallColour\":").Append(Q(r.WallColour)).Append(",\"seed\":").Append(r.Seed).Append(",\"wear\":").Append(Q(r.Wear));
            if (full && r.Interior != "Off")
            {
                sb.Append(Part("ri" + r.Id, ik, () =>
                {
                    var (solid, glow) = RoomInterior(d, r, c.Doors, windowWays, pieceVoids);
                    ClipToHulls(d, solid, InteriorInset, r);
                    ClipToHulls(d, glow, InteriorInset, r);
                    GlazeCut(d, r, solid, glow);
                    var t = new StringBuilder(",\"intMesh\":");
                    solid.Write(t, Made("ri" + r.Id));
                    t.Append(",\"intGlow\":");
                    glow.Write(t, Made("rg" + r.Id));
                    return t.ToString();
                }));
            }
            sb
              .Append(",\"ok\":").Append(c.RoomOk.GetValueOrDefault(r.Id, true) ? "true" : "false").Append(",\"reached\":").Append(c.Reached.Contains(r.Id) ? "true" : "false").Append('}');
        }
        sb.Append("],\"doors\":[");
        for (var i = 0; i < c.Doors.Count; i++)
            sb.Append(i > 0 ? "," : "").Append('[').Append(ShipDesign.S(c.Doors[i].At[0])).Append(',').Append(ShipDesign.S(c.Doors[i].At[1])).Append(',').Append(ShipDesign.S(c.Doors[i].At[2])).Append(']');
        sb.Append("],\"placedDoors\":[");
        for (var i = 0; i < c.Placed.Count; i++)
        {
            var (id, at, s0, s1) = c.Placed[i];
            var k = d.Doors.Find(q => q.Id == id)!;
            sb.Append(i > 0 ? "," : "").Append("{\"id\":").Append(id).Append(",\"a\":").Append(k.A).Append(",\"b\":").Append(k.B).Append(",\"t\":").Append(ShipDesign.S(k.T))
              .Append(",\"kind\":").Append(Q(k.Kind)).Append(",\"shape\":").Append(Q(k.Shape)).Append(",\"w\":").Append(ShipDesign.S(k.W)).Append(",\"h\":").Append(ShipDesign.S(k.H)).Append(",\"sill\":").Append(ShipDesign.S(k.Sill));
            if (k.Kind == "Door" && d.RoomById(k.A) is { } ra && d.RoomById(k.B) is { } rb)
            {
                // How it opens (DesignDoors): its own settings, and what they come to on the ship's frame for the plan's drawing.
                sb.Append(",\"style\":").Append(Q(k.Style)).Append(",\"leaves\":").Append(k.Leaves).Append(",\"into\":").Append(k.Into).Append(",\"hinge\":").Append(k.Hinge);
                if (!d.Stacked) // (a stacked plan's rooms get no door leaves in the game)
                {
                    var (hw, iw) = DesignDoors.Ways(d, k, ra, rb, at, s0, s1, DesignDoors.Across(ra, rb));
                    sb.Append(",\"hingeW\":").Append(hw).Append(",\"intoW\":").Append(iw);
                }
            }
            sb.Append(",\"at\":[").Append(string.Join(',', at.Select(ShipDesign.S))).Append("],\"s0\":[").Append(string.Join(',', s0.Select(ShipDesign.S)))
              .Append("],\"s1\":[").Append(string.Join(',', s1.Select(ShipDesign.S))).Append("]}");
        }
        // The rooms' glass walls and canopies (DesignRoomGlass.cs): picked as their room.
        sb.Append("],\"glass\":[");
        var gFirst = true;
        foreach (var r in d.Rooms)
            if (!roomOnly && r.Glass.Any)
            {
                sb.Append(gFirst ? "" : ",").Append(Part("gl" + r.Id, GlassKey(d, r) + "|" + Shapes(d) + "|" + string.Join(',', d.Hulls.Select(h => h.Skin)) + "|" + DesignRecess.RevealColour(r), () => GlassJson(d, r)));
                gFirst = false;
            }
        sb.Append("],\"risers\":[");
        for (var i = 0; i < d.Risers.Count; i++)
        {
            var k = d.Risers[i];
            var (lo, hi) = d.Decks[k.From].Floor < d.Decks[k.To].Floor ? (d.Decks[k.From], d.Decks[k.To]) : (d.Decks[k.To], d.Decks[k.From]);
            var a = d.World(lo, k.X, k.Z, 0);
            var b = d.World(hi, k.X, k.Z, hi.Height);
            sb.Append(i > 0 ? "," : "").Append("{\"id\":").Append(k.Id).Append(",\"kind\":").Append(Q(k.Kind)).Append(",\"x\":").Append(ShipDesign.S(k.X)).Append(",\"z\":").Append(ShipDesign.S(k.Z))
              .Append(",\"from\":").Append(k.From).Append(",\"to\":").Append(k.To).Append(",\"w\":").Append(k.W).Append(",\"l\":").Append(k.L).Append(",\"hx\":").Append(ShipDesign.S(k.Half.Hx)).Append(",\"hz\":").Append(ShipDesign.S(k.Half.Hz))
              .Append(",\"ok\":").Append(c.RiserOk.GetValueOrDefault(k.Id) ? "true" : "false")
              .Append(",\"stops\":[").Append(string.Join(',', d.Decks.Where(q => q.Floor >= lo.Floor && q.Floor <= hi.Floor).Select(q => ShipDesign.S(q.Floor)))).Append(']')
              .Append(",\"a\":[").Append(string.Join(',', a.Select(ShipDesign.S))).Append("],\"b\":[").Append(string.Join(',', b.Select(ShipDesign.S))).Append(']');
            // Its rails and rungs, or its shaft and its car at the lowest stop, as the game's parts have them (DesignRisers.cs).
            if (DesignRisers.Of(d, k) is { } lay)
            {
                var rkey = k.ToJson().ToJsonString() + "|" + shapes + "|" + plans + "|" + (c.RiserOk.GetValueOrDefault(k.Id) ? 1 : 0); // (shapes: the decks' floors and heights it climbs)
                sb.Append(",\"mesh\":").Append(MeshPart("k" + k.Id, rkey, () => DesignRisers.Mesh(lay, DesignRisers.Fixed(d, lay))));
                if (lay.Lift)
                    sb.Append(",\"car\":").Append(MeshPart("kc" + k.Id, rkey, () => DesignRisers.Mesh(lay, DesignRisers.Car(lay))));
            }
            sb.Append('}');
        }
        sb.Append(']');
        sb.Append(",\"shaftLadders\":[");
        {
            // The ladder in each Shaft room's well (on up from a boarding hatch under it), drawn as the game's part is.
            var shafts = DesignRisers.ShaftLadders(d);
            for (var i = 0; i < shafts.Count; i++)
            {
                var lay = shafts[i];
                sb.Append(i > 0 ? "," : "").Append(MeshPart("ks" + lay.Id, lay.Id + "|" + plans + "|" + shapes, () => DesignRisers.Mesh(lay, DesignRisers.Fixed(d, lay))));
            }
        }
        sb.Append(']');
        sb.Append(",\"passages\":[");
        for (var i = 0; i < c.Passages.Count; i++)
        {
            var (k, l) = c.Passages[i];
            sb.Append(i > 0 ? "," : "").Append("{\"id\":").Append(k.Id).Append(",\"a\":").Append(k.A).Append(",\"b\":").Append(k.B).Append(",\"kind\":").Append(Q(k.Kind))
              .Append(",\"join\":").Append(l?.Join.Id ?? 0).Append(",\"ok\":").Append(l is not null && l.Clear >= Tolerances.PassageClear ? "true" : "false").Append(",\"clear\":").Append(ShipDesign.S(l?.Clear ?? 0))
              .Append(",\"pts\":[").Append(l is null ? "" : string.Join(',', l.Pts.SelectMany(p => p).Select(ShipDesign.S)))
              .Append("],\"ups\":[").Append(l is null ? "" : string.Join(',', l.Ups.SelectMany(p => p).Select(ShipDesign.S))).Append(']');
            // Its walls, floor and roof as the game builds them (DesignPassage.cs PassageShell).
            if (l is not null)
                sb.Append(",\"mesh\":").Append(MeshPart("ps" + k.Id, k.Id + ":" + k.Kind + "|" + l.Join.Id + "|" + shapes + "|" + plans + "|" + string.Join(',', l.Pts.SelectMany(p => p).Select(ShipDesign.S)), () => PassageShell(d, k, l)));
            sb.Append('}');
        }
        sb.Append("],\"links\":[");
        for (var i = 0; i < c.Links.Count; i++)
        {
            var (a, b, ok, sh, sv, nn, sk) = c.Links[i];
            sb.Append(i > 0 ? "," : "").Append("{\"a\":[").Append(string.Join(',', a.Select(ShipDesign.S))).Append("],\"b\":[").Append(string.Join(',', b.Select(ShipDesign.S)))
              .Append("],\"ok\":").Append(ok ? "true" : "false").Append(",\"shaft\":").Append(ShipDesign.S(sh)).Append(",\"service\":").Append(sv ? "true" : "false").Append(",\"n\":[").Append(string.Join(',', nn.Select(ShipDesign.S))).Append("],\"sock\":").Append(Q(sk));
            // A connector shaft's walls and ladder as the game builds them (DesignPassage.cs ConnectorOf).
            if (ok && sh > 0 && !sv && ConnectorOf(d, c, i) is { } cn)
                sb.Append(",\"mesh\":").Append(MeshPart("cn" + i, string.Join(',', a.Concat(b).Select(ShipDesign.S)) + "|" + ShipDesign.S(sh) + "|" + sk + "|" + plans + "|" + doorKey, () => cn.Mesh));
            sb.Append('}');
        }
        sb.Append("],\"issues\":[");
        for (var i = 0; i < c.Issues.Count; i++)
        {
            sb.Append(i > 0 ? "," : "").Append("{\"level\":").Append(Q(c.Issues[i].Level)).Append(",\"text\":").Append(Q(c.Issues[i].Text)).Append(",\"what\":").Append(Q(c.Issues[i].What))
                .Append(c.Issues[i].Fix.Length > 0 ? ",\"fix\":" + Q(c.Issues[i].FixLabel) : "").Append(c.Issues[i].Fix.Length > 0 && c.Issues[i].Alone ? ",\"fixOne\":true" : "").Append(c.Issues[i].Jump.Length > 0 ? ",\"jump\":" + Q(c.Issues[i].Jump) : "");
            if (c.Issues[i].Fit is { } f)
            {
                // (the numbers and the region the page and the game shade: Tolerances.cs)
                sb.Append(",\"fit\":{\"words\":").Append(Q(f.Words));
                if (f.Measures)
                    sb.Append(",\"measured\":").Append(ShipDesign.S(f.Measured)).Append(",\"limit\":").Append(ShipDesign.S(f.Limit)).Append(",\"unit\":").Append(Q(f.Unit)).Append(",\"most\":").Append(f.Most ? "true" : "false");
                if (f.Lo is { } lo && f.Hi is { } hi)
                    sb.Append(",\"lo\":[").Append(string.Join(',', lo.Select(ShipDesign.S))).Append("],\"hi\":[").Append(string.Join(',', hi.Select(ShipDesign.S))).Append(']');
                sb.Append('}');
            }
            sb.Append('}');
        }
        sb.Append("],\"firstRun\":");
        DesignHelp.FirstRunJson(d, c, sb); // (the first-run steps the Checks dock ticks off: usability step 8)
        sb.Append(",\"stats\":");
        Stats(d, sb);
        sb.Append(",\"flight\":");
        DesignStats.Json(Flight(d, shapes, plans, pieceKeys), Hold(d), Bunks(d), sb); // (mass, thrust, lift-off: the stats view in the 3D view)
        sb.Append(",\"slices\":");
        DesignSlice.Json(d, sb); // (the Slice tab's pieces and cuts: DesignSlice.cs)
        return sb.Append('}').ToString();
    }

    /// <summary>
    /// The design's flight figures (DesignStats.cs), each piece and connection weighed from its mesh as the game weighs its parts: kept under
    /// the mesh's key (<see cref="BuildContext.Kg"/>), so an edit weighs again only what it changed.
    /// </summary>
    public static DesignStats.Figures Flight(ShipDesign d)
    {
        var (shapes, plans) = (ShipDesign.Whole(() => Shapes(d)), ShipDesign.Whole(() => Plans(d)));
        var was = ShipDesign.Exact;
        ShipDesign.Exact = true; // (as Json's keys are made)
        try { return Flight(d, shapes, plans, null); }
        finally { ShipDesign.Exact = was; }
    }

    private static DesignStats.Figures Flight(ShipDesign d, string shapes, string plans, Dictionary<int, string>? pieceKeys) => DesignStats.Of(d,
        p => KgOf("p" + p.Id, pieceKeys is not null && pieceKeys.TryGetValue(p.Id, out var k) ? k : PieceKgKey(d, p, PieceKinds.Find(p.Kind)!, shapes, plans), () => DesignStats.PieceKg(p, PieceMesh(d, p))),
        j => KgOf("j" + j.Id, JoinKgKey(d, j, shapes) + (d.Ground ? "|ground" : ""), () => DesignStats.SkinKg(j.Mesh(d), DesignStats.SkinKgOf(d)))); // (a ground vehicle's body panels: DesignStats.GroundSkinKgPerM2)

    /// <summary>A piece's mesh key: everything its drawing is made from (its own settings, its body's shape, the rooms' plans where it reaches in).</summary>
    private static string PieceKgKey(ShipDesign d, Piece p, PieceKind kind, string shapes, string plans) =>
        p.Id + ":" + p.Hull + ":" + p.ToJson().ToJsonString() + "|" + shapes + "|" + (kind.Socket is "ramp" or "seat" or "window" or "cargo" or "shaft" ? plans : "") + PieceFamilies.Key(d, p) + WindowGroupKey(d, p) + PlateKey(d, p) + EmbrasureKey(d, p) + (DesignShrouds.Has(p) && d.Hull(p.Hull) is { } sh ? "|shroud " + Paint(sh) + DesignShrouds.JoinKey(d, p) : ""); // (a shroud takes its body's paint, and a joined one its neighbours': DesignShrouds.Join.cs)

    /// <summary>A connection's key for its mass: its settings, its matched cladding's source and the bodies' shapes (not its paint, which its mass doesn't follow).</summary>
    private static string JoinKgKey(ShipDesign d, HullJoin j, string shapes) => j.Id + ":" + j.ToJson(d).ToJsonString() + "|" + (j.MatchClad || j.MatchButtress ? "@" + (d.Hull(j.A.Hull) is { } jha ? CladKeyOf(d.CladSource(jha)) : "") : "") + "|" + d.Hull(j.B.Hull)?.ShapeKey() + "|" + shapes;

    private static void KeepKg(string slot, string key, double kg)
    {
        var kept = Ctx.Kg;
        if (kept.Count >= MaxKgKept && !kept.ContainsKey(slot))
            kept.Clear(); // (its cap: a slot a piece or connection, so only a design with thousands passes it)
        kept[slot] = (key, kg);
    }

    private const int MaxKgKept = 4096;

    private static double KgOf(string slot, string key, Func<double> make)
    {
        // A drag (no hull meshes) and Room view (no piece meshes) weigh nothing again: a piece or connection already weighed keeps its last
        // mass until the next whole build (a room dragged in Solo changed every window's and seat's key, and each was built just to weigh it).
        if (Ctx.Kg.TryGetValue(slot, out var hit) && (hit.Key == key || Ctx.Light || Ctx.RoomView is not null))
            return hit.Kg;
        var kg = make();
        KeepKg(slot, key, kg);
        return kg;
    }

    /// <summary>The hold rooms' volume (m3), and the bunks: one per 6 m2 of cabin floor.</summary>
    public static double Hold(ShipDesign d) => d.Rooms.Where(r => r.Kind == "Hold").Sum(r => Area(d, r) * d.DeckOf(r).Height);

    public static double Bunks(ShipDesign d) => d.Rooms.Where(r => r.Kind == "Cabin").Sum(r => Math.Floor(Area(d, r) / 6));

    private static void Stats(ShipDesign d, StringBuilder sb)
    {
        double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue, z0 = double.MaxValue, z1 = double.MinValue;
        foreach (var h in d.Hulls)
        {
            var b = h.Bounds();
            (x0, x1, y0, y1, z0, z1) = (Math.Min(x0, b.X0), Math.Max(x1, b.X1), Math.Min(y0, b.Y0), Math.Max(y1, b.Y1), Math.Min(z0, b.Z0), Math.Max(z1, b.Z1));
        }
        var floor = d.Rooms.Sum(r => Area(d, r));
        var hold = Hold(d);
        var bunks = Bunks(d);
        // Rooms in bodies other than the first (side pods, nacelles: Karl, 2026-11-26) count in all of the above; their share apart.
        var main = d.Hulls.Count > 0 ? d.Hulls[0] : null;
        var away = d.Rooms.Where(r => HomeBody(d, r) is { } hb && hb != main).ToList();
        sb.Append("{\"length\":").Append(ShipDesign.S(z1 - z0)).Append(",\"beam\":").Append(ShipDesign.S(x1 - x0)).Append(",\"height\":").Append(ShipDesign.S(y1 - y0))
          .Append(",\"floor\":").Append(ShipDesign.S(floor)).Append(",\"hold\":").Append(ShipDesign.S(hold)).Append(",\"bunks\":").Append(bunks)
          .Append(",\"rooms\":").Append(d.Rooms.Count).Append(",\"podRooms\":").Append(away.Count).Append(",\"podFloor\":").Append(ShipDesign.S(away.Sum(r => Area(d, r)))).Append(",\"passages\":").Append(d.Passages.Count).Append(",\"pieces\":").Append(d.Pieces.Sum(p => Placement.Count(d, p))).Append(",\"hulls\":").Append(d.Hulls.Count).Append('}');
    }

    public static string Q(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (var ch in s)
            sb.Append(ch switch { '"' => "\\\"", '\\' => "\\\\", '\n' => "\\n", '\r' => "", '\t' => " ", _ => ch < ' ' ? "" : ch.ToString() });
        return sb.Append('"').ToString();
    }
}
