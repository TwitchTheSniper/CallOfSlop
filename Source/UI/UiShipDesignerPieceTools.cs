using System.Numerics;
using System.Text.Json.Nodes;
using Brutal.Numerics;
using CallOfSlop.ShipDesigner;
using Brutal.ImGuiApi;

namespace CallOfSlop;

/// <summary>
/// The Exterior tab's piece tools (Sean, 2026-12-02: "select drag or rotate tools so that handles appear on the part you're editing"): with a
/// piece picked, Move shows two arrows on the skin that slide it up the hull or along it, Rotate a ring about its normal that turns it, and
/// a Hull window's Corners tool a block on each corner (drag it to make a trapezoid) and a dot on each edge (drag it out to bend the edge
/// into a curve; double-click it for a new corner). Free is the old way: drag the piece anywhere on the skin. The moves go through the
/// editor's own ops (movePiece, setPiece's turn, setWindowShape), so undo, the page and the game see the same thing.
/// </summary>
public sealed partial class Ui
{
    /// <summary>The picked tool: "" free, "move", "rotate" or "corners" (a Hull window's).</summary>
    private string _ptTool = "";
    private readonly record struct PtHandle(string Kind, int I, Vector3 At, Vector3 Dir, Vector3 Col);
    private readonly List<PtHandle> _pt = [];
    private int _ptHover = -1, _ptPicked = -1; // (the corner or edge the panel's Add and Remove act on)
    private readonly List<DesignGeo> _ptGeos = [];

    // What a drag started from: the piece's frame and place, its turn, its corners and bends.
    private sealed class PtGrab
    {
        public DesignScene.Place W;
        public Piece P = null!;
        public double Turn, A0;
        public List<(double X, double Z)> Corners = [];
        public List<double> Bends = [];
    }

    private PtGrab? _ptGrab;

    private static readonly Vector3 PtUpCol = new(1f, 0.33f, 0.36f), PtAlongCol = new(0.26f, 0.6f, 1f), PtTurnCol = new(0.54f, 0.86f, 0.2f),
        PtCornerCol = new(1f, 0.85f, 0.25f), PtBendCol = new(0.3f, 0.95f, 0.95f), PtLineCol = new(0.95f, 0.95f, 0.95f);

    private bool PieceToolOn => _sdMode == "pieces" && _selKind == "piece" && !Plan && _ptTool.Length > 0 && _sd != null && _pickRoomFor == 0;

    private Piece? PtPiece => _sd?.Design.Pieces.Find(x => x.Id == _selId);

    private static bool PtWindow(Piece? p) => p != null && DesignWindowPieces.Is(p);

    private static Vector3 V3d(double[] a) => new((float)a[0], (float)a[1], (float)a[2]);

    /// <summary>The piece's frame on its skin (null for one stood on a floor in the Plan tab, or with no body).</summary>
    private DesignScene.Place? PtFrame(Piece p)
    {
        if (p.At != null || _sd!.Design.Hull(p.Hull) is not { } h)
            return null;
        return DesignScene.Where(h, p);
    }

    /// <summary>How far out its handles stand: round a window's glass, else a metre or so by its size.</summary>
    private static float PtReach(Piece p) => DesignWindowPieces.Is(p)
        ? (float)(Math.Max(p.GlassW, p.GlassH) / 2 + 0.35)
        : (float)Math.Clamp(1.1 * p.Size, 0.8, 4);

    /// <summary>A tool picked: from the panel's buttons or W, E and T.</summary>
    private void SetPieceTool(string tool)
    {
        if (tool == "corners")
        {
            var p = PtPiece;
            if (!PtWindow(p))
            {
                Toast("Only a hull window has corners to move.");
                return;
            }
            if (!DesignWindowCorners.Is(p!))
                PtStartCorners(p!);
        }
        _ptTool = _ptTool == tool ? "" : tool;
        _ptPicked = -1;
        if (!_vLinks)
            Rebuild(); // (the picked piece's link shows with Free only: DrawScene)
        _sdTip = _ptTool switch
        {
            "move" => "Drag an arrow to slide the piece. [G] or [W] again: Free.",
            "rotate" => "Drag the ring to turn the piece, in 5 deg steps. [G]: Free.",
            "corners" => "Drag a block to move a corner, a dot to bend an edge; double-click a dot for a corner.",
            _ => ModeTip,
        };
    }

    /// <summary>A window's shape turned into corners it can drag: a rectangle's four, a hexagon's six, a round or oval one as four bent edges.</summary>
    private void PtStartCorners(Piece p)
    {
        double hx = p.GlassH / 2, hz = p.GlassW / 2;
        List<(double X, double Z)> c;
        List<double> b = [];
        switch (p.Shape)
        {
            case "Hex":
                c = [(0, -hz), (hx, -hz / 2), (hx, hz / 2), (0, hz), (-hx, hz / 2), (-hx, -hz / 2)];
                break;
            case "Round":
            case "Oval":
            {
                // A square's corners on the ellipse's diagonals would bulge past it; its four extreme points with bent edges trace it closely.
                var (rx, rz) = p.Shape == "Round" ? (Math.Min(hx, hz), Math.Min(hx, hz)) : (hx, hz);
                c = [(-rx, 0), (0, -rz), (rx, 0), (0, rz)];
                b = [0.21, 0.21, 0.21, 0.21];
                break;
            }
            case "Arch":
            {
                // The arch's straight sides to its shoulders, then its round head as two bent edges (as a round window's quarters: Sean's
                // PC look, 2026-12-04, T on an arched window made it square at once). Laid as DesignWindowPieces.Outline lays it: its flat
                // foot at -x, its head towards +x, rising min(hz, 2 hx) (WindowShapes.Rim with the axes swapped).
                var rv = Math.Min(hz, 2 * hx);
                if (rv > 2 * hx - 0.15) // (sides under 15 cm: their corners would sit on the foot's)
                {
                    c = [(-hx, -hz), (hx, 0), (-hx, hz)]; // (all head, or nearly: no straight sides)
                    b = [0.21, 0.21, 0];
                }
                else
                {
                    c = [(-hx, -hz), (hx - rv, -hz), (hx, 0), (hx - rv, hz), (-hx, hz)];
                    b = [0, 0.21, 0.21, 0, 0];
                }
                break;
            }
            default:
                c = [(-hx, -hz), (hx, -hz), (hx, hz), (-hx, hz)];
                break;
        }
        // Counter-clockwise, as an outline runs; each bend goes with the corner its edge starts from (an arch's are not all alike).
        var order = Enumerable.Range(0, c.Count).OrderBy(i => Math.Atan2(c[i].Z, c[i].X)).ToList();
        if (b.Count == c.Count)
            b = [.. order.Select(i => b[i])];
        c = [.. order.Select(i => c[i])];
        PtSetCorners(p.Id, c, b, false);
    }

    private JsonObject PtCornersCmd(int id, List<(double X, double Z)> c, List<double> b) => new()
    {
        ["op"] = "setWindowShape", ["id"] = id, ["light"] = true,
        ["pts"] = new JsonArray([.. c.SelectMany(q => new[] { (JsonNode)q.X, (JsonNode)q.Z })]),
        ["bends"] = new JsonArray([.. b.Select(x => (JsonNode)x)]),
    };

    private void PtSetCorners(int id, List<(double X, double Z)> c, List<double> b, bool drag)
    {
        if (drag)
            DragCmd(PtCornersCmd(id, c, b));
        else
        {
            var o = PtCornersCmd(id, c, b);
            o.Remove("light");
            Cmd(o);
        }
    }

    /// <summary>The picked piece's handles, laid each frame from the design as it stands.</summary>
    private void LayPieceTools()
    {
        _pt.Clear();
        if (!PieceToolOn || PtPiece is not { } p || PtFrame(p) is not { } w)
            return;
        var o = V3d(w.O);
        Vector3 x = V3d(w.X), y = V3d(w.Y), z = V3d(w.Z);
        var reach = PtReach(p);
        switch (_ptTool)
        {
            case "move":
                _pt.Add(new PtHandle("mx", 0, o + y * 0.15f + x * reach, x, PtUpCol));
                _pt.Add(new PtHandle("mz", 0, o + y * 0.15f + z * reach, z, PtAlongCol));
                break;
            case "rotate":
                _pt.Add(new PtHandle("ring", 0, o + y * 0.12f, y, PtTurnCol));
                break;
            case "corners" when DesignWindowCorners.Is(p):
            {
                var c = DesignWindowCorners.Corners(p);
                var proud = y * (float)(0.14 * p.Size);
                // (a window glazed into its skin: each handle on the skin where that corner lies, round the bends, standing out along it)
                for (var i = 0; i < c.Count; i++)
                    _pt.Add(PtSkin(p, c[i].X, c[i].Z, 0.14 * p.Size) is { } sk
                        ? new PtHandle("c", i, sk.At, sk.N, PtCornerCol) : new PtHandle("c", i, o + x * (float)c[i].X + z * (float)c[i].Z + proud, y, PtCornerCol));
                for (var i = 0; i < c.Count; i++)
                {
                    var (a, b) = (c[i], c[(i + 1) % c.Count]);
                    var m = BendPoint(a, b, DesignWindowCorners.Bend(p, i));
                    _pt.Add(PtSkin(p, m.X, m.Z, 0.14 * p.Size) is { } sk
                        ? new PtHandle("b", i, sk.At, sk.N, PtBendCol) : new PtHandle("b", i, o + x * (float)m.X + z * (float)m.Z + proud, y, PtBendCol));
                }
                break;
            }
        }
    }

    /// <summary>
    /// A glazed window's place (x, z: metres in its flat outline, which are metres on the skin: DesignWindowGlaze.cs) on its skin, carried
    /// <paramref name="proud"/> out along the face there, with that face's normal (ship's frame); null for any other piece.
    /// </summary>
    private (Vector3 At, Vector3 N)? PtSkin(Piece p, double x, double z, double proud)
    {
        if (_sd!.Design.Hull(p.Hull) is not { } h || !DesignScene.Glazed(p, h) || DesignScene.GlazeChart(h, p).Skin(x, z, true) is not { } s)
            return null;
        var cx = h.CopyX(Math.Min(p.Copy, h.Copies - 1));
        var n = new Vector3((float)s.N[0], (float)s.N[1], (float)s.N[2]);
        return (new Vector3((float)(cx + s.P[0]), (float)(h.Y + s.P[1]), (float)(h.Z + s.P[2])) + n * (float)proud, n);
    }

    /// <summary>A ship's-frame point on or near a glazed window's skin as its flat outline's x, z (metres), or null.</summary>
    private (double X, double Z)? PtSkinPlace(Piece p, Vector3 q)
    {
        if (_sd!.Design.Hull(p.Hull) is not { } h || !DesignScene.Glazed(p, h))
            return null;
        var cx = h.CopyX(Math.Min(p.Copy, h.Copies - 1));
        var f = DesignScene.GlazeChart(h, p).Frame(q.X - cx, q.Y - h.Y, q.Z - h.Z);
        return f.U >= DesignScene.SkinChart.Far ? null : (f.U, f.V);
    }

    /// <summary>The middle of an edge's curve: bend x its length out from the straight edge's middle.</summary>
    private static (double X, double Z) BendPoint((double X, double Z) a, (double X, double Z) b, double bend)
    {
        double dx = b.X - a.X, dz = b.Z - a.Z, len = Math.Sqrt(dx * dx + dz * dz);
        if (len < 1e-9)
            return a;
        return ((a.X + b.X) / 2 + dz / len * bend * len, (a.Z + b.Z) / 2 - dx / len * bend * len);
    }

    private const int RingSegs = 40;

    private Vector3 RingPoint(PtHandle h, int i, float r)
    {
        var (u, v) = Perp(h.Dir);
        var a = MathF.Tau * i / RingSegs;
        return h.At + (u * MathF.Cos(a) + v * MathF.Sin(a)) * r;
    }

    private static (Vector3 U, Vector3 V) Perp(Vector3 n)
    {
        var u = Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        return (u, Vector3.Cross(n, u));
    }

    private float PtRingR(Piece p) => PtReach(p) * 0.9f;

    /// <summary>The tool handle under the mouse, or -1.</summary>
    private void PieceToolsHover(float2 mouse, bool free)
    {
        _ptHover = -1;
        LayPieceTools();
        if (!free || _drag != null || _pt.Count == 0 || PtPiece is not { } p)
            return;
        var best = 12 * _scale;
        for (var i = 0; i < _pt.Count; i++)
        {
            var h = _pt[i];
            float dd;
            if (h.Kind == "ring")
            {
                dd = float.MaxValue;
                var r = PtRingR(p);
                for (var k = 0; k < RingSegs; k++)
                    if (ToScreen(RingPoint(h, k, r)) is { } a && ToScreen(RingPoint(h, k + 1, r)) is { } b)
                        dd = MathF.Min(dd, SegDist(mouse, a, b));
            }
            else if (h.Kind is "mx" or "mz")
            {
                var half = h.Dir * 0.8f * HandleScale(h.At);
                if (ToScreen(h.At - half) is not { } a || ToScreen(h.At + half) is not { } b)
                    continue;
                dd = SegDist(mouse, a, b);
            }
            else
            {
                if (ToScreen(h.At) is not { } c)
                    continue;
                dd = MathF.Sqrt((mouse.X - c.X) * (mouse.X - c.X) + (mouse.Y - c.Y) * (mouse.Y - c.Y)) - 4 * _scale;
            }
            if (dd < best)
            {
                best = dd;
                _ptHover = i;
            }
        }
    }

    private static string PieceToolTip(string kind) => kind switch
    {
        "mx" => "Drag to slide the piece up or down the hull.",
        "mz" => "Drag to slide the piece along the hull.",
        "ring" => "Drag round to turn the piece on the skin.",
        "c" => "Drag to move this corner.",
        _ => "Drag out to bend this edge, in to straighten it; double-click for a corner.",
    };

    /// <summary>Where the mouse's ray meets the plane through <paramref name="o"/> square to <paramref name="n"/>.</summary>
    private Vector3? PtOnPlane(float2 m, Vector3 o, Vector3 n)
    {
        var (ro, rd) = RayAt(m);
        var den = Vector3.Dot(rd, n);
        if (MathF.Abs(den) < 1e-4f)
            return null;
        var t = Vector3.Dot(o - ro, n) / den;
        return t < 0 ? null : ro + rd * t;
    }

    /// <summary>A press on the hovered handle: a drag from the piece as it is now (a double-click on an edge's dot adds a corner there).</summary>
    private void PieceToolGrab(float2 mouse, bool twice)
    {
        var h = _pt[_ptHover];
        if (PtPiece is not { } p || PtFrame(p) is not { } w)
            return;
        _ptPicked = h.Kind is "c" or "b" ? _ptHover : -1;
        if (twice && h.Kind == "b")
        {
            PtAddCorner(h.I);
            return;
        }
        var g = new PtGrab { W = w, P = p, Turn = p.Turn };
        if (DesignWindowCorners.Is(p))
        {
            g.Corners = DesignWindowCorners.Corners(p);
            g.Bends = [.. Enumerable.Range(0, g.Corners.Count).Select(i => DesignWindowCorners.Bend(p, i))];
        }
        var (o, d) = RayAt(mouse);
        float t0 = 0;
        if (h.Kind is "mx" or "mz")
            t0 = AxisParam(h.At, h.Dir, o, d) ?? 0;
        else if (h.Kind == "ring" && PtOnPlane(mouse, h.At, h.Dir) is { } q)
            g.A0 = Math.Atan2(Vector3.Dot(q - h.At, V3d(w.Z)), Vector3.Dot(q - h.At, V3d(w.X)));
        _ptGrab = g;
        _drag = new SdDrag { What = "ptool", Id = p.Id, Kind = h.Kind, I = h.I, At = h.At, Dir = h.Dir, T0 = t0, Last = double.NaN, X0 = mouse.X, Y0 = mouse.Y };
        _dragFirst = true;
    }

    /// <summary>The drag's step, sent as one command a change.</summary>
    private void PieceToolDragMove(SdDrag d, float2 m)
    {
        if (_ptGrab is not { } g)
            return;
        var w = g.W;
        Vector3 o = V3d(w.O), x = V3d(w.X), y = V3d(w.Y), z = V3d(w.Z);
        switch (d.Kind)
        {
            case "mx":
            case "mz":
            {
                var (ro, rd) = RayAt(m);
                if (AxisParam(d.At, d.Dir, ro, rd) is not { } t)
                    return;
                var s = Math.Round((t - d.T0) * 10) / 10;
                if (s == d.Last)
                    return;
                d.Last = s;
                var to = o + d.Dir * (float)s;
                DragCmd(new JsonObject
                {
                    ["op"] = "movePiece", ["preview"] = true, ["light"] = true, ["id"] = d.Id, ["hull"] = g.P.Hull, ["copy"] = g.P.Copy,
                    ["surface"] = g.P.Surface, ["x"] = to.X, ["y"] = to.Y, ["z"] = to.Z,
                });
                DragTag($"{Signed(s)} m {AxisName(d.Dir)}"); // (by the ship's axis: a turned piece's own x can run along the ship)
                return;
            }
            case "ring":
            {
                if (PtOnPlane(m, d.At, d.Dir) is not { } q)
                    return;
                var a = Math.Atan2(Vector3.Dot(q - d.At, z), Vector3.Dot(q - d.At, x));
                var deg = Math.Round((g.Turn + (a - g.A0) * 180 / Math.PI) / 5) * 5;
                deg = (deg % 360 + 360) % 360;
                if (deg == d.Last)
                    return;
                d.Last = deg;
                DragCmd(new JsonObject { ["op"] = "setPiece", ["light"] = true, ["id"] = d.Id, ["turn"] = deg });
                DragTag($"{deg:0} deg");
                return;
            }
            case "c":
            case "b":
            {
                // (glazed: on the plane the handle stood on when grabbed, the skin's there, then back to the skin's own place)
                var glazed = DesignScene.Glazed(g.P, _sd!.Design.Hull(g.P.Hull));
                if (g.Corners.Count == 0 || (glazed ? PtOnPlane(m, d.At, d.Dir) : PtOnPlane(m, o + y * (float)(0.14 * g.P.Size), y)) is not { } q)
                    return;
                var v = q - o;
                double lx = Vector3.Dot(v, x), lz = Vector3.Dot(v, z);
                if (glazed)
                {
                    if (PtSkinPlace(g.P, q) is not { } sp)
                        return;
                    (lx, lz) = sp;
                }
                var c = new List<(double X, double Z)>(g.Corners);
                var b = new List<double>(g.Bends);
                string tip;
                if (d.Kind == "c")
                {
                    c[d.I] = (Math.Round(lx / DesignWindowCorners.Step) * DesignWindowCorners.Step, Math.Round(lz / DesignWindowCorners.Step) * DesignWindowCorners.Step);
                    tip = $"corner at {Fmt(c[d.I].Z)}, {Fmt(c[d.I].X)} m";
                }
                else
                {
                    var (p0, p1) = (c[d.I], c[(d.I + 1) % c.Count]);
                    double dx = p1.X - p0.X, dz = p1.Z - p0.Z, len = Math.Sqrt(dx * dx + dz * dz);
                    if (len < 1e-6)
                        return;
                    var off = ((lx - (p0.X + p1.X) / 2) * dz - (lz - (p0.Z + p1.Z) / 2) * dx) / len; // (out of the outline)
                    b[d.I] = Math.Round(Math.Clamp(off / len, 0, DesignWindowCorners.MaxBend) * 100) / 100;
                    tip = b[d.I] <= 0 ? "a straight edge" : $"bent {b[d.I] * 100:0}% of its length out";
                }
                var key = string.Join(',', c.Select(k => $"{k.X:0.00};{k.Z:0.00}")) + "|" + string.Join(',', b);
                var h = (double)key.GetHashCode();
                if (h == d.Last)
                    return;
                d.Last = h;
                if (DesignWindowCorners.Check(c, b) is { Length: > 0 } err)
                {
                    DragTag("Can't: " + err);
                    return;
                }
                PtSetCorners(d.Id, c, b, true);
                DragTag(tip);
                return;
            }
        }
    }

    /// <summary>
    /// A new corner in the middle of edge i (on its curve, each half bent so the two follow the curve as it was), or, when none is picked,
    /// the longest edge the outline takes one on (Sean, 2026-12-04: the second press did nothing; halving the bend kinked a curved outline in
    /// at the new corner, so it was refused, and the longest edge was tried again on each press).
    /// </summary>
    private void PtAddCorner(int edge)
    {
        if (PtPiece is not { } p || !DesignWindowCorners.Is(p))
            return;
        var c0 = DesignWindowCorners.Corners(p);
        var b0 = Enumerable.Range(0, c0.Count).Select(i => DesignWindowCorners.Bend(p, i)).ToList();
        if (c0.Count >= DesignWindowCorners.MaxCorners)
        {
            Toast($"A window has at most {DesignWindowCorners.MaxCorners} corners.");
            return;
        }
        var order = edge >= 0 ? [edge] : Enumerable.Range(0, c0.Count).OrderByDescending(i => Dist(c0[i], c0[(i + 1) % c0.Count])).ToList();
        var why = "";
        static double Snap(double v) => Math.Round(v / DesignWindowCorners.Step) * DesignWindowCorners.Step; // (as the editor keeps them)
        foreach (var e in order)
        {
            var (a1, a2) = (c0[e], c0[(e + 1) % c0.Count]);
            var mid = BendPoint(a1, a2, b0[e]);
            var c = new List<(double X, double Z)>(c0);
            c.Insert(e + 1, mid);
            c = [.. c.Select(q => (Snap(q.X), Snap(q.Z)))];
            // The halves' bend nearest the curve's own that keeps the outline convex: the edge's two halves can't follow a quadratic curve
            // exactly (each is bent evenly about its own middle), and a round window's corners have no turn to spare.
            var exact = HalfBend(a1, a2, b0[e]);
            foreach (var h in Enumerable.Range(0, (int)Math.Round(DesignWindowCorners.MaxBend * 100) + 1).Select(k => k / 100.0).OrderBy(k => Math.Abs(k - exact)))
            {
                var b = new List<double>(b0);
                b[e] = h;
                b.Insert(e + 1, h);
                if (DesignWindowCorners.Check(c, b) is { Length: > 0 } err)
                {
                    why = err;
                    continue;
                }
                PtSetCorners(p.Id, c, b, false);
                _ptPicked = -1;
                return;
            }
        }
        Toast("Can't add a corner there: " + why + ".");
    }

    /// <summary>
    /// The bend of each half of a bent edge split at its curve's middle: the quadratic curve's own halves (control points halfway to its
    /// control point), so the outline keeps its shape and stays convex at the new corner.
    /// </summary>
    private static double HalfBend((double X, double Z) a, (double X, double Z) b, double bend)
    {
        double dx = b.X - a.X, dz = b.Z - a.Z, len = Math.Sqrt(dx * dx + dz * dz);
        if (bend <= 0 || len < 1e-9)
            return 0;
        var m = BendPoint(a, b, bend);
        double cx = (a.X + b.X) / 2 + dz / len * 2 * bend * len, cz = (a.Z + b.Z) / 2 - dx / len * 2 * bend * len; // (the curve's control point)
        double qx = (a.X + cx) / 2, qz = (a.Z + cz) / 2; // (the first half's control point)
        double hx = m.X - a.X, hz = m.Z - a.Z, hl = Math.Sqrt(hx * hx + hz * hz);
        if (hl < 1e-9)
            return 0;
        // (its middle stands half the control point's distance off its chord, out along the chord's outward normal)
        var off = (qx - (a.X + m.X) / 2) * (hz / hl) + (qz - (a.Z + m.Z) / 2) * (-hx / hl);
        return Math.Clamp(off / (2 * hl), 0, DesignWindowCorners.MaxBend);
    }

    private static double Dist((double X, double Z) a, (double X, double Z) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    /// <summary>The picked corner taken out (its two edges become one, straight).</summary>
    private void PtRemoveCorner()
    {
        if (PtPiece is not { } p || !DesignWindowCorners.Is(p) || _ptPicked < 0 || _ptPicked >= _pt.Count || _pt[_ptPicked].Kind != "c")
        {
            Toast("Click a corner's yellow block first.");
            return;
        }
        var i = _pt[_ptPicked].I;
        var c = DesignWindowCorners.Corners(p);
        var b = Enumerable.Range(0, c.Count).Select(k => DesignWindowCorners.Bend(p, k)).ToList();
        if (c.Count <= DesignWindowCorners.MinCorners)
        {
            Toast($"A window needs at least {DesignWindowCorners.MinCorners} corners.");
            return;
        }
        c.RemoveAt(i);
        b.RemoveAt(i);
        b[(i - 1 + b.Count) % b.Count] = 0;
        if (DesignWindowCorners.Check(c, b) is { Length: > 0 } err)
        {
            Toast("Can't: " + err + ".");
            return;
        }
        PtSetCorners(p.Id, c, b, false);
        _ptPicked = -1;
    }

    /// <summary>The Corners tool's own buttons in a picked window's panel (the tool buttons themselves are in the yard).</summary>
    private void PieceToolsPanel(Piece? p)
    {
        if (p == null || p.At != null)
            return;
        if (_ptTool != "corners" || !PtWindow(p) || !DesignWindowCorners.Is(p))
            return;
        if (ImGui.Button("Add corner##sdptadd"u8))
            PtAddCorner(_ptPicked >= 0 && _ptPicked < _pt.Count && _pt[_ptPicked].Kind == "b" ? _pt[_ptPicked].I : -1);
        if (ImGui.IsItemHovered())
            ImGuiSafe.WrappedTooltip("A corner in the middle of the edge whose blue dot you clicked last (or the longest edge).", 360 * _scale);
        Row();
        if (ImGui.Button("Remove corner##sdptdel"u8))
            PtRemoveCorner();
        Row();
        if (ImGui.Button("Straighten##sdptstr"u8))
            PtSetCorners(p.Id, DesignWindowCorners.Corners(p), [], false);
        Row();
        if (ImGui.Button("Square##sdptsq"u8))
        {
            double hx = p.GlassH / 2, hz = p.GlassW / 2;
            PtSetCorners(p.Id, [(-hx, -hz), (hx, -hz), (hx, hz), (-hx, hz)], [], false);
        }
        ImGui.NewLine();
        Hint("Yellow blocks are corners, blue dots bend an edge. The outline has to bulge out all round; a move that would fold it in is refused.");
    }

    /// <summary>--sd-do's pick: a piece, room or other thing picked by id, as a click on it does.</summary>
    public void ShipDesignerTestPick(string kind, int id) => Select(kind, id);

    /// <summary>--sd-do's handles: the piece tool's handles and where each is on the screen, to the console.</summary>
    public void ShipDesignerTestHandles()
    {
        LayPieceTools();
        foreach (var h in _pt)
            Console.WriteLine($"Ship Designer tool run: handle {h.Kind}{h.I} at {(ToScreen(h.At) is { } s ? $"{s.X:0} {s.Y:0}" : "off screen")}");
    }

    private IEnumerable<DesignObj> PieceToolObjs()
    {
        foreach (var g in _ptGeos)
            ShipDesignerRenderer.Free(g);
        _ptGeos.Clear();
        if (_pt.Count == 0 || PtPiece is not { } p)
            yield break;
        DesignObj Obj(GB b, Vector3 col, bool lit)
        {
            var g = b.Geo();
            _ptGeos.Add(g);
            return new DesignObj { Geo = g, Tint = lit ? Lin(HandleHot) : col, Unlit = true, DepthTest = false, Transparent = true, Alpha = 0.95f, Order = 10, NoCut = true };
        }
        bool Lit(int i) => i == _ptHover || (_drag is { What: "ptool" } dd && dd.Kind == _pt[i].Kind && dd.I == _pt[i].I) || (i == _ptPicked && _drag == null);
        // The window's outline as it stands, a thin line, under the corners.
        if (_ptTool == "corners" && DesignWindowCorners.Is(p) && PtFrame(p) is { } w)
        {
            Vector3 o = V3d(w.O), x = V3d(w.X), y = V3d(w.Y), z = V3d(w.Z);
            var c = DesignWindowCorners.Corners(p);
            var rim = DesignWindowCorners.Rim(c, Enumerable.Range(0, c.Count).Select(i => DesignWindowCorners.Bend(p, i)).ToList(), 0.1);
            var b = new GB();
            var r = 0.012f * HandleScale(o);
            for (var i = 0; i < rim.Count; i++)
            {
                var (a0, a1) = (rim[i], rim[(i + 1) % rim.Count]);
                Vector3 pa = o + x * (float)a0.U + z * (float)a0.V + y * (float)(0.14 * p.Size), pb = o + x * (float)a1.U + z * (float)a1.V + y * (float)(0.14 * p.Size);
                var len = Vector3.Distance(pa, pb);
                if (len < 1e-4f)
                    continue;
                b.M = FromTo(Vector3.UnitY, Vector3.Normalize(pb - pa)) * Matrix4x4.CreateTranslation((pa + pb) / 2);
                b.Cylinder(r, len, 5);
            }
            yield return Obj(b, PtLineCol, false);
        }
        for (var i = 0; i < _pt.Count; i++)
        {
            var h = _pt[i];
            var s = HandleScale(h.At);
            var b = new GB();
            switch (h.Kind)
            {
                case "mx":
                case "mz":
                {
                    HandleArrow(b, Matrix4x4.CreateScale(s) * FromTo(Vector3.UnitY, h.Dir) * Matrix4x4.CreateTranslation(h.At), true);
                    break;
                }
                case "ring":
                {
                    var rr = PtRingR(p);
                    for (var k = 0; k < RingSegs; k++)
                    {
                        Vector3 pa = RingPoint(h, k, rr), pb = RingPoint(h, k + 1, rr);
                        b.M = FromTo(Vector3.UnitY, Vector3.Normalize(pb - pa)) * Matrix4x4.CreateTranslation((pa + pb) / 2);
                        b.Cylinder(0.035f * s, Vector3.Distance(pa, pb) * 1.02f, 6);
                    }
                    break;
                }
                case "c":
                    b.M = Matrix4x4.CreateScale(s) * FromTo(Vector3.UnitY, h.Dir) * Matrix4x4.CreateTranslation(h.At);
                    b.Box(0.22f, 0.22f, 0.22f, 0, 0, 0);
                    break;
                default:
                    b.Sphere(h.At, 0.11f * s, 10, 6);
                    break;
            }
            yield return Obj(b, h.Kind is "mx" or "mz" or "ring" ? AxisTint(h.Dir) : h.Col, Lit(i)); // (moves and turns by their axis: HandleArrow)
        }
    }
}
