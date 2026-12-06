namespace CallOfSlop.ShipDesigner;

// The cut model (Karl, 2026-12-06: "apply OOP principles to cutting hulls and interior panels"; wall-mounted fittings plan, phase 3).
// A surface (a wall, a floor, a ceiling; later the skin and cladding) is cut by cutters (doorways, windows, holes, bores, fittings),
// each cut an outline in the surface's own frame. The surface lays what is left round its cuts, its policy shapes the cuts first (exact,
// fit to panels, a shadow gap, merged when close), and an edge treatment frames them. Step 1 moves the box rooms' walls, floors and
// ceilings and their cladding onto it; the glazed panes' lining cuts, the q[] opening arrays and the hull bars' cuts follow, one cutter
// at a time, each proved by the meshes hashing the same (--design-hash).

/// <summary>A cut's outline: a rectangle (the cut's box), a round hole in it, or a polygon (<see cref="Cut.Outline"/>).</summary>
public enum CutShape { Rect, Round, Poly }

/// <summary>What made a cut: a doorway, a window's opening, a hole through a floor, a module's bore, a hull light bar's channel through the
/// cladding, or another opening a surface's own code adds (an extension's mouth).</summary>
public enum CutKind { Door, Window, Hole, Bore, Bar, Other }

/// <summary>
/// One cut in a surface, in the surface's frame: <see cref="S0"/>..<see cref="S1"/> along it and <see cref="H0"/>..<see cref="H1"/> up it (on
/// a wall, up from the floor; on a floor or ceiling, across). <see cref="Framed"/>: its edge takes the surface's frame (a window with no
/// inside frame, a bore: no). The box is the cut for a rectangle and bounds a round or polygonal one.
/// </summary>
public sealed record Cut(double S0, double S1, double H0, double H1, CutKind Kind = CutKind.Other, bool Framed = true,
    CutShape Shape = CutShape.Rect, IReadOnlyList<(double S, double H)>? Outline = null)
{
    /// <summary>The plane it comes in on when that isn't its surface's own (a glazed pane's, through a room's lining meshes): then
    /// <see cref="Outline"/> is on the prism's plane, and the box bounds it there.</summary>
    public CutPrism? Prism { get; init; }

    /// <summary>The clearance the plates keep round it on a clad skin (m; below 0: worked out from the plates' height).</summary>
    public double Gap { get; init; } = -1;

    /// <summary>Through the cladding only, the skin under it whole (a hull bar's channel).</summary>
    public bool CladOnly { get; init; }

    /// <summary>Does the cut's box meet the piece s0..s1 by h0..h1 (touching edges don't)?</summary>
    public bool Meets(double s0, double s1, double h0, double h1) => s1 > S0 && s0 < S1 && h1 > H0 && h0 < H1;
}

/// <summary>
/// A cut's own plane through a meshed surface: its outline (s along <see cref="X"/>, h along <see cref="Z"/> from <see cref="O"/>) carried
/// in along -<see cref="N"/> to <see cref="Deep"/> and out to <see cref="Out"/>. <see cref="Sg"/> is its outline's winding, and
/// <see cref="Lo"/>..<see cref="Hi"/> the world box round it (a little over).
/// </summary>
public sealed class CutPrism
{
    public required double[] O, X, Z, N;
    public double Out, Deep, Sg;
    public readonly double[] Lo = [double.MaxValue, double.MaxValue, double.MaxValue], Hi = [double.MinValue, double.MinValue, double.MinValue];
}

/// <summary>Something a cutter can cut: it keeps its cuts and lays what is left round them.</summary>
public interface ICuttable
{
    IReadOnlyList<Cut> Cuts { get; }
    void Add(Cut c);
    void Around(double s0, double s1, double h0, double h1, Action<double, double, double, double> emit);
}

/// <summary>Something that cuts surfaces: it adds the cuts it makes in <paramref name="s"/> (none where it doesn't pass through it).</summary>
public interface ICutter
{
    void CutInto(Surface s);
}

/// <summary>How a cut's edge is finished on a surface (a door's lining and architrave; a fitting's bezel; nothing).</summary>
public interface IEdge
{
    void Lay(Surface s, Cut c);
}

/// <summary>How a surface shapes its cuts before it lays round them: as they are, grown to whole panels, opened by a shadow gap, or
/// merged with a neighbour close by (fittings choose one per piece: plan phase 3, "Fit to panels").</summary>
public interface ICutPolicy
{
    IReadOnlyList<Cut> Shape(IReadOnlyList<Cut> cuts);
}

/// <summary>The cut policies.</summary>
public static class CutPolicies
{
    /// <summary>Every cut as its cutter made it (the doors', windows' and bores' cuts: what every surface does today).</summary>
    public static readonly ICutPolicy Exact = new ExactPolicy();

    /// <summary>Each cut grown out to the panel joints round it (panels <paramref name="panel"/> m along, from <paramref name="from"/>).</summary>
    public static ICutPolicy FitToPanels(double panel, double from = 0) => new PanelPolicy(panel, from);

    /// <summary>Each cut opened <see cref="Tolerances.ShadowGap"/> all round (a fitting's face stands clear of the lining's edge).</summary>
    public static readonly ICutPolicy ShadowGap = new GapPolicy(Tolerances.ShadowGap);

    /// <summary>Cuts closer than <see cref="Tolerances.CutMerge"/> taken as one (no sliver of panel between two fittings).</summary>
    public static readonly ICutPolicy Merge = new MergePolicy(Tolerances.CutMerge);

    private sealed class ExactPolicy : ICutPolicy
    {
        public IReadOnlyList<Cut> Shape(IReadOnlyList<Cut> cuts) => cuts;
    }

    private sealed class PanelPolicy(double panel, double from) : ICutPolicy
    {
        public IReadOnlyList<Cut> Shape(IReadOnlyList<Cut> cuts) =>
            [.. cuts.Select(c => c with { S0 = from + Math.Floor((c.S0 - from) / panel + 1e-9) * panel, S1 = from + Math.Ceiling((c.S1 - from) / panel - 1e-9) * panel, Shape = CutShape.Rect, Outline = null })];
    }

    private sealed class GapPolicy(double gap) : ICutPolicy
    {
        public IReadOnlyList<Cut> Shape(IReadOnlyList<Cut> cuts) =>
            [.. cuts.Select(c => c with { S0 = c.S0 - gap, S1 = c.S1 + gap, H0 = c.H0 - gap, H1 = c.H1 + gap })];
    }

    private sealed class MergePolicy(double within) : ICutPolicy
    {
        public IReadOnlyList<Cut> Shape(IReadOnlyList<Cut> cuts)
        {
            var o = cuts.ToList();
            for (var again = true; again;)
            {
                again = false;
                for (var i = 0; i < o.Count && !again; i++)
                    for (var j = i + 1; j < o.Count && !again; j++)
                        if (o[i].Meets(o[j].S0 - within, o[j].S1 + within, o[j].H0 - within, o[j].H1 + within))
                        {
                            o[i] = new(Math.Min(o[i].S0, o[j].S0), Math.Max(o[i].S1, o[j].S1), Math.Min(o[i].H0, o[j].H0), Math.Max(o[i].H1, o[j].H1), o[i].Kind, o[i].Framed && o[j].Framed);
                            o.RemoveAt(j);
                            again = true;
                        }
            }
            return o;
        }
    }
}

/// <summary>
/// A surface that cutters cut: its cuts in its own frame (s along, h up or across), shaped by its <see cref="Policy"/>, and the pieces of
/// it that are left round them (<see cref="Around"/>). Subclasses say which surface it is and where it lies; each frame is the one its
/// builder lays pieces in, so a piece left over goes straight to the builder's own box or band.
/// </summary>
public abstract class Surface : ICuttable
{
    private readonly List<Cut> _raw = [];
    private IReadOnlyList<Cut>? _shaped;

    /// <summary>How its cuts are shaped before anything is laid round them (exact unless a piece asks otherwise).</summary>
    public ICutPolicy Policy { get; init; } = CutPolicies.Exact;

    /// <summary>Its cuts, shaped by its policy, in the order the cutters made them.</summary>
    public IReadOnlyList<Cut> Cuts => _shaped ??= Policy.Shape(_raw);

    public void Add(Cut c)
    {
        _raw.Add(c);
        _shaped = null;
    }

    /// <summary>Does any cut meet the piece s0..s1 by h0..h1?</summary>
    public bool Meets(double s0, double s1, double h0, double h1) => Cuts.Any(c => c.Meets(s0, s1, h0, h1));

    /// <summary>
    /// The piece s0..s1 by h0..h1 less every cut: <paramref name="emit"/> gets each rectangle left beside, under and over them. A round or
    /// polygonal cut is left round its box here; the surface's builder fills between the box and the outline (a bore's fill).
    /// </summary>
    public void Around(double s0, double s1, double h0, double h1, Action<double, double, double, double> emit) => Around(s0, s1, h0, h1, Cuts, 0, emit);

    private static void Around(double s0, double s1, double h0, double h1, IReadOnlyList<Cut> cuts, int i, Action<double, double, double, double> emit)
    {
        if (s1 - s0 < 1e-3 || h1 - h0 < 1e-3)
            return;
        if (i >= cuts.Count)
        {
            emit(s0, s1, h0, h1);
            return;
        }
        var o = cuts[i];
        if (!o.Meets(s0, s1, h0, h1))
        {
            Around(s0, s1, h0, h1, cuts, i + 1, emit);
            return;
        }
        Around(s0, Math.Min(s1, o.S0), h0, h1, cuts, i + 1, emit);
        Around(Math.Max(s0, o.S1), s1, h0, h1, cuts, i + 1, emit);
        double m0 = Math.Max(s0, o.S0), m1 = Math.Min(s1, o.S1);
        Around(m0, m1, h0, Math.Min(h1, o.H0), cuts, i + 1, emit);
        Around(m0, m1, Math.Max(h0, o.H1), h1, cuts, i + 1, emit);
    }

    /// <summary>Each framed cut's edge finished by <paramref name="edge"/>, in the order they were cut.</summary>
    public void Edges(IEdge edge)
    {
        foreach (var c in Cuts)
            if (c.Framed)
                edge.Lay(this, c);
    }
}

/// <summary>Chains of cutters on a surface.</summary>
public static class Surfaces
{
    /// <summary>Cut by <paramref name="cutter"/> (for a chain: <c>new FloorSurface(...).By(a).By(b)</c>).</summary>
    public static T By<T>(this T s, ICutter cutter) where T : Surface
    {
        cutter.CutInto(s);
        return s;
    }
}

/// <summary>A flat wall of a room's box: its plane at <see cref="Plane"/> on axis <see cref="N"/>, s along axis <see cref="W"/>, h up from the
/// floor at <see cref="Floor"/> (<see cref="Sign"/> the way up: -1 on a stacked ship's decks, which go up -z).</summary>
public class WallSurface(ShipDesign d, int n, double plane, int w, double floor, double sign) : Surface
{
    public readonly ShipDesign D = d;
    public readonly int N = n, W = w;
    public readonly double Plane = plane, Floor = floor, Sign = sign;
    public int Up => D.Stacked ? 2 : 1;
}

/// <summary>A wall whose face is not its box's plane (a side out to the hull, clad on the skin's line): cut where its box's wall is, laid on
/// <see cref="Face"/> (s, h, off: a world point off the face into the room).</summary>
public sealed class SlopedWallSurface(ShipDesign d, int n, double plane, int w, double floor, double sign, Func<double, double, double, double[]> face)
    : WallSurface(d, n, plane, w, floor, sign)
{
    public readonly Func<double, double, double, double[]> Face = face;
}

/// <summary>A room's floor, its top at <see cref="Level"/>: s along the room, h across it.</summary>
public sealed class FloorSurface(double level = 0) : Surface
{
    public readonly double Level = level;
}

/// <summary>A room's ceiling, its face at <see cref="Level"/>: s along the room, h across it.</summary>
public sealed class CeilingSurface(double level = 0) : Surface
{
    public readonly double Level = level;
}

/// <summary>
/// A room out to the hull's lining as meshes (its shell, its interior's panels and strips), once clipped to the skin: cut by cuts that come
/// in on planes of their own (<see cref="Cut.Prism"/>), each mesh losing what lies inside them (<see cref="Lay"/>).
/// </summary>
public sealed class LiningSurface(params DesignMesh[] meshes) : Surface
{
    public readonly DesignMesh[] Meshes = meshes;

    /// <summary>Each mesh cut to its cuts.</summary>
    public void Lay()
    {
        if (Cuts.Count == 0)
            return;
        foreach (var m in Meshes)
            DesignScene.CutMesh(m, 0, Cuts);
    }
}

/// <summary>Each glazed window's panes that open a room out to the hull, cut to the glass's own outline into its lining, no deeper than
/// <paramref name="lining"/> (DesignWindowGlaze.cs, <see cref="DesignScene.PaneCuts"/>).</summary>
public sealed class GlazedPaneCutter(ShipDesign d, double lining = double.MaxValue) : ICutter
{
    public void CutInto(Surface s)
    {
        if (s is not LiningSurface)
            return;
        foreach (var c in DesignScene.PaneCuts(d, lining))
            s.Add(c);
    }
}

/// <summary>One copy of a body's skin and its cladding (DesignScene.HullMeshes): cut in the ship's frame, each cut on its own plane
/// (<see cref="Cut.Prism"/>, N out of the skin) and laid by the hull's own cutouts.</summary>
public sealed class SkinSurface(HullBody h) : Surface
{
    public readonly HullBody Hull = h;
}

/// <summary>
/// The doorways and windows a room's shell cut for (<see cref="DesignScene.Check.Doors"/>: each a point and its form, DesignClad.cs) through a
/// wall: a door from 0.3 m under its foot (or its sill, a cargo hatch high in a side) to its head, its half either side, when its foot is on
/// the wall's floor and within 0.55 m of its plane; a window from its sill to its head, on the wall it was cut for (unframed with no
/// inside frame). Holes through floors are not a wall's.
/// </summary>
public sealed class DoorwayCutter(IReadOnlyList<Opening> doors) : ICutter
{
    public void CutInto(Surface s)
    {
        if (s is not WallSurface w)
            return;
        foreach (var q in doors)
            if (DesignScene.IsWindow(q))
            {
                if (q.Wall == w.N && Math.Abs(w.Plane - q.At[w.N]) < q.Reach)
                {
                    var hs = w.Sign * (q.At[w.Up] - w.Floor);
                    s.Add(new(q.At[w.W] - DesignScene.DoorHalf(q), q.At[w.W] + DesignScene.DoorHalf(q), hs, hs + DesignScene.DoorTop(q), CutKind.Window));
                }
            }
            else if (!DesignScene.IsHole(q) && Math.Abs(w.Plane - q.At[w.N]) < 0.55 && Math.Abs(q.At[w.Up] - w.Floor) < DesignScene.DoorLevel)
            {
                var hc = w.Sign * (q.At[w.Up] - w.Floor);
                s.Add(new(q.At[w.W] - DesignScene.DoorHalf(q), q.At[w.W] + DesignScene.DoorHalf(q), hc + DesignScene.CutFrom(q), hc + DesignScene.DoorTop(q), CutKind.Door));
            }
    }
}

/// <summary>The holes through a floor at the floor's level (a shaft's, a hatch's, a ladder's well), square in (along, across) round
/// each hole's point (<see cref="DesignScene.Check.Doors"/>).</summary>
public sealed class FloorHoleCutter(IReadOnlyList<Opening> doors, int up, int along, int across, double level) : ICutter
{
    public void CutInto(Surface s)
    {
        foreach (var q in doors)
            if (DesignScene.IsHole(q) && Math.Abs(q.At[up] - level) < DesignScene.DoorLevel)
                s.Add(new(q.At[along] - DesignScene.DoorHalf(q), q.At[along] + DesignScene.DoorHalf(q), q.At[across] - DesignScene.DoorHalf(q), q.At[across] + DesignScene.DoorHalf(q), CutKind.Hole, false));
    }
}

/// <summary>Each module's bore square through a wall (DesignVoids.cs): a bore whose axis runs across the wall's plane and whose span on that
/// axis takes in the plane (within 0.1 m), cut as its box's span along the wall and up it. Not framed (its rim is the bore's own sleeve,
/// DesignScene.BoreFrames).</summary>
public sealed class BoreCutter(IReadOnlyList<DesignScene.Void> voids) : ICutter
{
    public void CutInto(Surface s)
    {
        if (s is not WallSurface w)
            return;
        foreach (var v in voids)
            if (v.Bore && Math.Abs(v.Y[w.N]) > 0.9 && DesignScene.Span(v, w.N) is var (n0, n1) && n0 < w.Plane + 0.1 && n1 > w.Plane - 0.1)
            {
                var (b0, b1) = DesignScene.Span(v, w.W);
                var (u0, u1) = DesignScene.Span(v, w.Up);
                double h0 = w.Sign * (u0 - w.Floor), h1 = w.Sign * (u1 - w.Floor);
                s.Add(new(b0, b1, Math.Min(h0, h1), Math.Max(h0, h1), CutKind.Bore, false));
            }
    }
}

/// <summary>Cuts a surface's own code knows already (an extension's mouth, a hole's box found in a pass of its own), added as given.</summary>
public sealed class GivenCutter(IEnumerable<Cut> cuts) : ICutter
{
    public void CutInto(Surface s)
    {
        foreach (var c in cuts)
            s.Add(c);
    }
}

/// <summary>
/// A doorway's frame on a wall (Karl, 2026-11-25): a lining 37 mm thick on each side and the head (and a sill under a window), from
/// <see cref="Back"/> (in the wall) to just short of <see cref="Front"/>, and an architrave 12 cm wide over the cladding's cut ends, its
/// front proud of the wall face. Head and jambs differ in their faces by 3-4 mm where they overlap, so none are coplanar. The wall runs
/// <see cref="W0"/>..<see cref="W1"/> along and <see cref="Bot"/>..<see cref="Top"/> up; <see cref="Box"/> gets (s0, s1, h0, h1, d0, d1, colour).
/// </summary>
public sealed class FramedEdge(double w0, double w1, double bot, double top, double back, double front,
    Action<double, double, double, double, double, double, string> box, string lining, string trim) : IEdge
{
    public readonly double W0 = w0, W1 = w1, Bot = bot, Top = top, Back = Math.Min(back, -0.004), Front = front;
    public readonly Action<double, double, double, double, double, double, string> Box = box;

    public void Lay(Surface s, Cut o)
    {
        var head = o.H1 < Top - 0.06;
        double jt = head ? o.H1 - 0.003 : Top - 0.004, ft = head ? Math.Min(o.H1 + 0.08, Top - 0.004) : Top - 0.004;
        // A window's opening stands on a sill (DesignWindows.cs): its jambs start there, and a sill lining and trim run under it.
        var sill = o.H0 > Bot + 0.1;
        double jb = sill ? o.H0 + 0.003 : Bot + 0.004, fb = sill ? Math.Max(o.H0 - 0.08, Bot + 0.004) : Bot + 0.004;
        if (o.S0 > W0 + 0.1 && o.S0 < W1)
        {
            Box(o.S0 + 0.003, o.S0 + 0.04, jb, jt, Back, Front - 0.012, lining);
            Box(o.S0 - 0.08, o.S0 + 0.043, fb, ft, -0.005, Front, trim);
        }
        if (o.S1 < W1 - 0.1 && o.S1 > W0)
        {
            Box(o.S1 - 0.04, o.S1 - 0.003, jb, jt, Back, Front - 0.012, lining);
            Box(o.S1 - 0.043, o.S1 + 0.08, fb, ft, -0.005, Front, trim);
        }
        if (sill)
        {
            double a = Math.Max(o.S0, W0 + 0.004), b = Math.Min(o.S1, W1 - 0.004);
            if (b - a > 0.1)
            {
                Box(a + 0.041, b - 0.041, o.H0 + 0.003, o.H0 + 0.04, Back, Front - 0.012, lining);
                Box(Math.Max(o.S0 - 0.083, W0 + 0.004), Math.Min(o.S1 + 0.083, W1 - 0.004), fb, o.H0 + 0.043, -0.005, Front + 0.004, trim);
            }
        }
        if (head)
        {
            double a = Math.Max(o.S0, W0 + 0.004), b = Math.Min(o.S1, W1 - 0.004);
            if (b - a > 0.1)
            {
                Box(a + 0.041, b - 0.041, o.H1 - 0.04, o.H1 - 0.003, Back, Front - 0.012, lining);
                Box(Math.Max(o.S0 - 0.083, W0 + 0.004), Math.Min(o.S1 + 0.083, W1 - 0.004), o.H1 - 0.043, Math.Min(o.H1 + 0.083, Top - 0.004), -0.005, Front + 0.004, trim);
            }
        }
    }
}
