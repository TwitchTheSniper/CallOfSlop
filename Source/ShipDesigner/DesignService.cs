using System.Text;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The service network's physical pieces (docs/sandbox/SERVICE-NETWORK.md, phase B2; design: four-concepts/neon/07): the runs the routing
/// lays (DesignNetwork.Route.cs) drawn at their true size, and the placeable service pieces a player puts in rooms. One mesh for the whole
/// network, built here and drawn alike by the designer page (the scene's "network" block) and the game (DesignParts.Service.cs, one element
/// that collides with nothing: no person can enter the network, Karl's rule).
/// <list type="bullet">
/// <item>Keel crawlway: 0.9 x 0.8 m, a grating floor with two gold lane lines, side girders with lightening holes, the rail (an I-beam) to
/// port, the teal tube in the upper starboard corner on clamps, fuel to starboard and coolant to port under the cables, a valve and a
/// junction box every 2.5 m, warm strip lamps, frame stencils.</item>
/// <item>Ducts (galleries, soffits, the dorsal run, the double bottom): 0.3 x 0.3 m walls with a shelf under the lid, the tube hung from the
/// shelf, ring frames, a gold-rimmed service hatch in the lid every 4 m; a corridor's soffit has slotted grilles for its floor.</item>
/// <item>Risers: a shaft with gold rungs every 0.25 m. Flap valves: two flaps 0.6 m apart, a green lamp on each (shut), the sealed plate
/// over each with a gold gland round each cable and the tube, and the tube's gate in the bulkhead's plane.</item>
/// <item>Nooks: four Micro Shell Pods and a spares bin. Hatches: a lamp each. Ports: a skirting flap where the spur meets the room's wall.</item>
/// <item>Cables (DesignNetwork.Cables.cs): power orange, data violet, on L brackets every 0.5 m along the inboard wall (the port wall in the
/// keel), never in trays; a doubled trunk's run carries two power cables.</item>
/// </list>
/// Every part is drawn only where it is outside the rooms (a run through a room's box stands behind its lining), but a corridor's soffit,
/// which hangs under its ceiling on purpose; then the mesh is pulled inside the skin as a room's shell is. Faces that meet are kept 2 to 5 mm
/// apart (the z-fighting rule).
/// </summary>
public static class DesignService
{
    public const string Group = "Service";
    public const string NookKind = "Shell nook", FlapKind = "Skirting flap", PortKind = "Tube port", HutchKind = "Spares hutch", HatchKind = "Service hatch";

    // Colours (the concept page's).
    private const string Steel = "#5d646c", DarkSteel = "#383d43", Grate = "#4a4f55", Gold = "#d8b04a", Teal = "#2f9a9a", Fuel = "#b8322b",
        Coolant = "#2f68b0", PowerCable = "#d8742a", DataCable = "#6a5bb0", Lamp = "#ffd9a0", Green = "#1fbf4a", Pod = "#b8bdc4", Bin = "#4b5058",
        Stencil = "#e8e2c8";

    /// <summary>The bracket spacing along a run with cables (Karl, v8/v14).</summary>
    public const double BracketStep = 0.5;
    /// <summary>How far apart a flap valve's two flaps are.</summary>
    public const double FlapGap = 0.6;
    public const double HatchStep = 4.0, LampStep = 2.5, StencilStep = 2.5;

    /// <summary>The placeable service pieces: furnishings (they stand on a room's floor or back onto its wall: DesignFurnishings).</summary>
    public static readonly DesignFurnishings.Fur[] Furs =
    [
        new(NookKind, Group, 0.6, 0.4, 0.9, true, "A shell nook: four Micro Shell Pods on the ship's bus and a spares bin (cable for splices), with a skirting flap into the network behind it. The service network starts here: put one where shells should live.", DrawNook),
        new(FlapKind, Group, 0.13, 0.03, 0.27, true, "A skirting flap: a 0.22 m gold-rimmed flap at the foot of a wall that lets Service Shells into the room from the network.", DrawSkirting),
        new(PortKind, Group, 0.15, 0.05, 1.4, true, "A tube port: the round pneumatic port (3 kg carriers) where the network's tube meets the room, its lid hinged.", DrawTubePort),
        new(HutchKind, Group, 0.2, 0.15, 1.2, true, "A spares hutch: a drop box a player leaves a spare part in for a shell to take from the duct side.", DrawHutch),
        new(HatchKind, Group, 0.12, 0.03, 0.5, true, "A service hatch: a yellow-rimmed access panel onto the network. A cut cable within reach of it can be spliced by hand (F, 6 s, a Wiring Loom from your pack, your hands or the ship's stores).", DrawServiceHatch),
    ];

    /// <summary>How long the last mesh's pull inside the skin took (ms; --design-check prints it).</summary>
    public static double LastClipMs;

    public static bool Is(string kind) => Array.Exists(Furs, f => f.Name == kind);

    // ---- The placeable pieces' drawings (a furnishing's frame: X across, Y up off the floor, Z the way it faces; a wall one's back at -Hz) ----

    private static void DrawNook(DesignMesh m)
    {
        m.Box(-0.6, 0, -0.4, 0.6, 0.06, 0.4, DarkSteel); // plinth
        m.Box(-0.6, 0.06, -0.4, 0.6, 0.86, -0.36, Steel); // back
        m.Box(-0.6, 0.06, -0.36, -0.57, 0.86, 0.4, Steel);
        m.Box(0.57, 0.06, -0.36, 0.6, 0.86, 0.4, Steel);
        m.Box(-0.6, 0.86, -0.4, 0.6, 0.9, 0.4, DarkSteel); // lid
        for (var k = 0; k < 4; k++)
        {
            var x = -0.45 + k * 0.2;
            m.Frustum(0.064, 0.07, 0.2, 0.085, 10, Pod, cx: x, cz: 0.05);
            m.Frustum(0.2, 0.085, 0.3, 0.04, 10, Pod, cx: x, cz: 0.05);
            m.Box(x - 0.02, 0.064, -0.36 + 0.004, x + 0.02, 0.1, -0.2, Gold); // (its charge lead)
        }
        m.Box(-0.2, 0.47, -0.35, 0.5, 0.74, 0.25, Bin); // spares bin
        m.Box(-0.18, 0.744, -0.33, 0.48, 0.75, 0.23, Gold);
        // the skirting flap into the network behind, on the back panel's inner face (z -0.36): its gold rim 3 mm off it, the flap 4 mm proud of the rim
        m.Box(-0.11, 0.064, -0.357, 0.11, 0.28, -0.35, Gold);
        m.Box(-0.09, 0.08, -0.355, 0.09, 0.26, -0.346, DarkSteel);
    }

    private static void DrawSkirting(DesignMesh m)
    {
        m.Box(-0.13, 0.004, -0.03, 0.13, 0.27, 0.0, Gold);
        m.Box(-0.11, 0.024, -0.03, 0.11, 0.25, 0.004, DarkSteel);
    }

    private static void DrawTubePort(DesignMesh m)
    {
        m.Box(-0.15, 1.08, -0.05, 0.15, 1.42, -0.01, Steel);
        m.Barrel(0, 1.25, -0.01, 0.02, 0.15, 14, Gold);
        m.Barrel(0, 1.25, 0.0, 0.03, 0.12, 14, DarkSteel);
        m.Box(-0.05, 1.37, 0.0, 0.05, 1.39, 0.034, Gold); // (its hinge)
    }

    private static void DrawHutch(DesignMesh m)
    {
        m.Box(-0.2, 0.8, -0.15, 0.2, 1.2, 0.15, Steel);
        m.Box(-0.18, 0.82, 0.15, 0.18, 1.18, 0.154, DarkSteel);
        m.Box(-0.2, 1.17, 0.15, 0.2, 1.2, 0.158, Gold);
        m.Box(-0.04, 1.08, 0.154, 0.04, 1.1, 0.17, Gold);
    }

    private static void DrawServiceHatch(DesignMesh m)
    {
        m.Box(-0.12, 0.1, -0.03, 0.12, 0.4, 0.0, Gold);
        m.Box(-0.1, 0.12, -0.03, 0.1, 0.38, 0.004, DarkSteel);
        m.Glowing(() => m.Box(0.06, 0.42, -0.02, 0.1, 0.46, 0.01, Green));
    }

    // ---- The network's mesh ----------------------------------------------------------------------------------------------------------

    private readonly record struct V(double X, double Y, double Z)
    {
        public static V operator +(V a, V b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V operator -(V a, V b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V operator *(V a, double s) => new(a.X * s, a.Y * s, a.Z * s);
        public double Len => Math.Sqrt(X * X + Y * Y + Z * Z);
        public V Unit => this * (1 / Math.Max(1e-9, Len));
        public static V Cross(V a, V b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public static double Dot(V a, V b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public double[] A => [X, Y, Z];
    }

    /// <summary>An edge's local frame: x across, y up, z along from A (a riser's y is the ship's bow way).</summary>
    private readonly record struct EFrame(V O, V X, V Y, V Z, double L)
    {
        public V At(double x, double y, double z) => O + X * x + Y * y + Z * z;
    }

    private static EFrame FrameOf(ShipDesign d, V a, V b)
    {
        var up = d.Stacked ? new V(0, 0, -1) : new V(0, 1, 0);
        var bow = d.Stacked ? new V(0, 1, 0) : new V(0, 0, 1);
        var z = (b - a).Unit;
        var yref = Math.Abs(V.Dot(z, up)) > 0.9 ? bow : up;
        var x = V.Cross(yref, z).Unit;
        var y = V.Cross(z, x);
        return new EFrame(a, x, y, z, (b - a).Len);
    }

    private static V P(NetNode n) => new(n.X, n.Y, n.Z);

    private static void Use(DesignMesh m, in EFrame f) => m.Frame(f.O.X, f.O.Y, f.O.Z, f.X.A, f.Y.A, f.Z.A);

    /// <summary>A key of all the network's mesh reads (the design's shapes and plans as the caller keys them, the network's own text).</summary>
    public static string Key(ShipNetwork net)
    {
        var sb = new StringBuilder(net.Edges.Count * 48 + net.Nodes.Count * 32);
        foreach (var n in net.Nodes)
            sb.Append((int)n.Kind).Append(',').Append(ShipDesign.S(n.X)).Append(',').Append(ShipDesign.S(n.Y)).Append(',').Append(ShipDesign.S(n.Z)).Append(';');
        foreach (var e in net.Edges)
            sb.Append(e.A).Append('-').Append(e.B).Append((int)e.Class).Append(e.HasRail ? 'r' : '.').Append(e.HasTube ? 't' : '.').Append(e.Power ? 'p' : '.')
              .Append(e.Data ? 'd' : '.').Append(e.Trunk ? 'k' : '.').Append(ShipDesign.S(e.Width)).Append(';');
        foreach (var b in net.Doorways) // (the mesh is kept out of them: a door slid along a wall moves what shows of a run in it)
            sb.Append('D').Append(ShipDesign.S(b[0])).Append(',').Append(ShipDesign.S(b[2])).Append(',').Append(ShipDesign.S(b[4])).Append(',').Append(ShipDesign.S(b[1] - b[0])).Append(';');
        return sb.ToString();
    }

    /// <summary>
    /// The whole network's mesh in the ship's frame (glowing runs last, in one range). Its pieces outside the rooms only (a corridor's
    /// soffit in its corridor), then pulled inside the skin.
    /// </summary>
    public static DesignMesh Mesh(ShipDesign d, ShipNetwork net)
    {
        DesignMesh? whole = null;
        foreach (var m in Pieces(d, net, int.MaxValue))
            whole = m;
        return whole ?? new DesignMesh();
    }

    /// <summary>The game's spawn, a slice a tick (DesignParts.Service.cs): the same mesh as <see cref="Mesh"/>, as one mesh for each
    /// <paramref name="edgesEach"/> runs (the nooks and the glowing parts with the last), each in the ship's frame and pulled inside the skin.
    /// <see cref="LastClipMs"/> sums the pulls.</summary>
    public static IEnumerable<DesignMesh> Pieces(ShipDesign d, ShipNetwork net, int edgesEach)
    {
        LastClipMs = 0;
        if (net.Edges.Count == 0)
            yield break;
        var m = new DesignMesh();
        var open = OpenSpace(d, net);
        var openSoffit = new List<double[]>(open.Count); // (a soffit is its corridor's own: kept out of every other room and the doorways)
        for (var i = 0; i < open.Count; i++)
            if (i >= d.Rooms.Count || d.Rooms[i].Kind != "Corridor")
                openSoffit.Add(open[i]);
        var glow = new List<(EFrame F, double[] B, string C)>();
        var flapDrawn = new HashSet<int>();
        for (var ei = 0; ei < net.Edges.Count; ei++)
        {
            if (ei > 0 && ei % edgesEach == 0)
            {
                yield return Finish(d, m);
                m = new DesignMesh();
            }
            var e = net.Edges[ei];
            var (na, nb) = (net.Nodes[e.A], net.Nodes[e.B]);
            var f = FrameOf(d, P(na), P(nb));
            if (f.L < 0.05)
                continue;
            var soffit = e.Class == NetEdgeClass.SoffitDuct;
            // The stretches of it outside every room's box (a soffit is the corridor's own; a spur stops at the wall it meets).
            // Each run is tested by its whole section, not its centreline: a run laid along the wall two small rooms share stood half its
            // width into each, and one in a wall through a doorway showed in the doorway (Karl's Grafter, 2026-12-01).
            var spans = Clear(f, soffit ? openSoffit : open, Section(e));
            foreach (var (z0, z1) in spans)
            {
                if (z1 - z0 < 0.04)
                    continue;
                if (e.Class == NetEdgeClass.PortBranch)
                    Spur(m, f, z0, z1);
                else if (e.Class == NetEdgeClass.Riser)
                    Riser(m, f, e, z0, z1);
                else if (e.Width >= 0.8f)
                    Crawlway(m, f, e, z0, z1, glow);
                else
                    Duct(m, f, e, z0, z1, soffit);
                Cables(m, d, f, e, z0, z1, na.Kind == NetNodeKind.FlapValve, nb.Kind == NetNodeKind.FlapValve);
            }
            // A flap valve at either end: this edge's flap 0.3 m in from the node (the edge on the other side draws the other), and the
            // sealed plate and the tube gate in the node's plane once.
            for (var end = 0; end < 2; end++)
            {
                var node = end == 0 ? na : nb;
                if (node.Kind != NetNodeKind.FlapValve || e.Class == NetEdgeClass.PortBranch || f.L < FlapGap / 2 + 0.05)
                    continue;
                var at = end == 0 ? FlapGap / 2 : f.L - FlapGap / 2;
                if (Clear(open, f, Section(e), at))
                    Flap(m, f, e, at, end == 0 ? 1 : -1, glow);
                if (flapDrawn.Add(node.Id) && Clear(open, f, Section(e), f.L * end))
                    Seal(m, f, e, end == 0 ? 0 : f.L);
            }
            // The fittings at a spur's far end: a hatch's lamp, a port's skirting flap where the spur meets the wall.
            if (e.Class == NetEdgeClass.PortBranch && spans.Count > 0)
            {
                var tip = spans[^1].Item2;
                var nodeB = nb.Kind is NetNodeKind.Port or NetNodeKind.Hatch ? nb : na;
                if (nodeB.Kind == NetNodeKind.Port)
                    SkirtingAt(m, f, tip);
                else if (nodeB.Kind == NetNodeKind.Hatch)
                    glow.Add((f, [-0.03, 0.1, tip - 0.02, 0.03, 0.14, tip + 0.02], Green));
            }
        }
        // The nooks: four pods and a spares bin on the run's floor, by the node.
        foreach (var n in net.Nodes)
        {
            if (n.Kind != NetNodeKind.Nook || n.UserPlaced && n.PieceId != 0)
                continue;
            var run = net.Edges.FirstOrDefault(x => (x.A == n.Id || x.B == n.Id) && x.Class != NetEdgeClass.PortBranch);
            if (run is null)
                continue;
            var f = FrameOf(d, P(net.Nodes[run.A]), P(net.Nodes[run.B]));
            var along = V.Dot(P(n) - f.O, f.Z);
            if (Clear(open, f, Section(run), along))
                Nook(m, f, run, along);
        }
        if (glow.Count > 0)
            m.Glowing(() =>
            {
                foreach (var (f, b, c) in glow)
                {
                    Use(m, f);
                    m.Box(b[0], b[1], b[2], b[3], b[4], b[5], c);
                }
            });
        yield return Finish(d, m);
    }

    /// <summary>A piece of the network's mesh into the ship's frame and pulled inside the skin.</summary>
    private static DesignMesh Finish(ShipDesign d, DesignMesh m)
    {
        m.World();
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        DesignScene.ClipToHulls(d, m, DesignScene.InteriorInset, null, 0, 0, int.MaxValue, new Dictionary<(double, double, double), (double, double, double)>(m.P.Count / 6));
        LastClipMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        return m;
    }

    /// <summary>
    /// Where a run's mesh may not be: each room's outer box less its walls' lining (a run may stand in a wall, behind the lining, but no
    /// further in; 2 cm in where the room has no lining), and each doorway's box (<see cref="ShipNetwork.Doorways"/>: the walls are cut
    /// there). Ship frame, x0, x1, y0, y1, z0, z1.
    /// </summary>
    internal static List<double[]> OpenSpace(ShipDesign d, ShipNetwork net)
    {
        var o = new List<double[]>(d.Rooms.Count + net.Doorways.Count);
        foreach (var r in d.Rooms)
        {
            var b = DesignScene.Outer(d, r);
            var t = Math.Max(0.02, Math.Min(r.WallThick, Room.WallThickMax) - 0.01);
            o.Add([b[0] + t, b[1] - t, b[2] + t, b[3] - t, b[4] + t, b[5] - t]);
        }
        o.AddRange(net.Doorways);
        return o;
    }

    /// <summary>A run's half section (across, up) as its mesh draws it: a crawlway's 0.9 x 0.8 m, a spur's 0.22 m, a duct's own.</summary>
    private static (double X, double Y) Section(NetEdge e) =>
        e.Class == NetEdgeClass.PortBranch ? (0.13, 0.13) : e.Width >= 0.8f ? (0.45, 0.4) : (e.Width / 2.0, e.Height / 2.0);

    /// <summary>Whether a run's section (half sizes <paramref name="s"/>) at <paramref name="z"/> along it is clear of every open space:
    /// its centre, corners and sides' middles.</summary>
    private static bool Clear(List<double[]> open, in EFrame f, (double X, double Y) s, double z)
    {
        for (var i = -1; i <= 1; i++)
            for (var j = -1; j <= 1; j++)
                if (InsideAny(open, f.At(i * s.X, j * s.Y, z), 0))
                    return false;
        return true;
    }

    /// <summary>The stretches (from, to along the edge) where its whole section is clear of every open space, sampled every 5 cm.</summary>
    private static List<(double, double)> Clear(in EFrame f, List<double[]> all, (double X, double Y) s)
    {
        var o = new List<(double, double)>();
        // Only the spaces the run's swept section can meet (its box over both ends' corners): most runs meet one or two of them.
        double[] lo = [double.MaxValue, double.MaxValue, double.MaxValue], hi = [double.MinValue, double.MinValue, double.MinValue];
        for (var i = -1; i <= 1; i += 2)
            for (var j = -1; j <= 1; j += 2)
                foreach (var z in new[] { 0, f.L })
                {
                    var c = f.At(i * s.X, j * s.Y, z);
                    (lo[0], lo[1], lo[2]) = (Math.Min(lo[0], c.X), Math.Min(lo[1], c.Y), Math.Min(lo[2], c.Z));
                    (hi[0], hi[1], hi[2]) = (Math.Max(hi[0], c.X), Math.Max(hi[1], c.Y), Math.Max(hi[2], c.Z));
                }
        var open = new List<double[]>();
        foreach (var b in all)
            if (b[0] < hi[0] && b[1] > lo[0] && b[2] < hi[1] && b[3] > lo[1] && b[4] < hi[2] && b[5] > lo[2])
                open.Add(b);
        if (open.Count == 0)
            return [(0.0, f.L)];
        var n = Math.Max(1, (int)Math.Ceiling(f.L / 0.05));
        double? start = null;
        for (var k = 0; k <= n; k++)
        {
            var z = f.L * k / n;
            if (Clear(open, f, s, z))
                start ??= z;
            else if (start is { } s0)
            {
                o.Add((s0, f.L * (k - 1) / n));
                start = null;
            }
        }
        if (start is { } s2)
            o.Add((s2, f.L));
        return o;
    }

    /// <summary>Whether ship-frame point <paramref name="p"/> is inside any room's box shrunk by <paramref name="margin"/>.</summary>
    private static bool InsideAny(List<double[]> boxes, V p, double margin)
    {
        foreach (var b in boxes)
            if (p.X > b[0] + margin && p.X < b[1] - margin && p.Y > b[2] + margin && p.Y < b[3] - margin && p.Z > b[4] + margin && p.Z < b[5] - margin)
                return true;
        return false;
    }

    /// <summary>Which way across is the edge's inboard (towards the ship's centreline; the keel's port wall), as a sign of its x.</summary>
    private static double Inboard(in EFrame f, NetEdge e)
    {
        if (e.Class == NetEdgeClass.KeelCrawlway || Math.Abs(f.O.X) < 0.3)
            return f.X.X >= 0 ? -1 : 1; // (port: the ship's -x)
        return f.O.X * f.X.X > 0 ? -1 : 1;
    }

    private static void Spur(DesignMesh m, in EFrame f, double z0, double z1)
    {
        Use(m, f);
        const double h = 0.11, t = 0.015;
        m.Box(-h, -h, z0, h, -h + t, z1, Steel);
        m.Box(-h, h - t, z0, h, h, z1, Steel);
        m.Box(-h, -h + t + 0.003, z0, -h + t, h - t - 0.003, z1, Steel);
        m.Box(h - t, -h + t + 0.003, z0, h, h - t - 0.003, z1, Steel);
    }

    private static void SkirtingAt(DesignMesh m, in EFrame f, double z)
    {
        Use(m, f);
        m.Box(-0.13, -0.13, z - 0.03, 0.13, 0.13, z - 0.005, Gold);
        m.Box(-0.11, -0.11, z - 0.005, 0.11, 0.11, z - 0.001, DarkSteel);
    }

    private static void Duct(DesignMesh m, in EFrame f, NetEdge e, double z0, double z1, bool soffit)
    {
        Use(m, f);
        var w = e.Width / 2.0;
        var h = e.Height / 2.0;
        const double t = 0.02;
        var top = soffit ? h - 0.08 : h; // (a soffit stands 5 cm under the corridor's ceiling panels: never in their plane)
        m.Box(-w, top - t, z0, w, top, z1, Steel); // lid
        m.Box(-w, -h + t + 0.003, z0, -w + t, top - t - 0.003, z1, Steel);
        m.Box(w - t, -h + t + 0.003, z0, w, top - t - 0.003, z1, Steel);
        if (soffit)
        {
            // Its floor is the corridor's grilles: slats every 6 cm, open between (light comes through).
            for (var z = z0 + 0.06; z < z1 - 0.02; z += 0.12)
                m.Box(-w + t + 0.003, -h, z - 0.02, w - t - 0.003, -h + t, z + 0.02, DarkSteel);
            m.Box(-w, -h, z0, -w + t, -h + t, z1, Steel);
            m.Box(w - t, -h, z0, w, -h + t, z1, Steel);
        }
        else
            m.Box(-w, -h, z0, w, -h + t, z1, Steel);
        // The shelf under the lid, and the tube hung from it on straps.
        m.Box(-w + t + 0.003, top - t - 0.05, z0, w - t - 0.003, top - t - 0.038, z1, DarkSteel);
        if (e.HasTube)
        {
            m.Barrel(0, top - t - 0.085, z0, z1, 0.028, 8, Teal);
            for (var z = z0 + 0.75; z < z1; z += 1.5)
                m.Box(-0.008, top - t - 0.06, z - 0.008, 0.008, top - t - 0.053, z + 0.008, Gold);
        }
        // Ring frames every 1.5 m, and the lid's service hatch (gold rim) every 4 m.
        for (var z = z0 + 1.5; z < z1 - 0.1; z += 3.0)
        {
            // (3 mm off the duct's faces: never in their planes)
            m.Box(-w - 0.007, -h - 0.007, z - 0.02, -w - 0.003, top + 0.007, z + 0.02, DarkSteel);
            m.Box(w + 0.003, -h - 0.007, z - 0.02, w + 0.007, top + 0.007, z + 0.02, DarkSteel);
            m.Box(-w - 0.003, top + 0.003, z - 0.02, w + 0.003, top + 0.007, z + 0.02, DarkSteel);
        }
        for (var z = z0 + HatchStep / 2; z < z1 - 0.3; z += HatchStep)
        {
            m.Box(-w + 0.02, top + 0.002, z - 0.25, w - 0.02, top + 0.006, z - 0.23, Gold);
            m.Box(-w + 0.02, top + 0.002, z + 0.23, w - 0.02, top + 0.006, z + 0.25, Gold);
            m.Box(-w + 0.02, top + 0.002, z - 0.23, -w + 0.04, top + 0.006, z + 0.23, Gold);
            m.Box(w - 0.04, top + 0.002, z - 0.23, w - 0.02, top + 0.006, z + 0.23, Gold);
        }
    }

    private static void Crawlway(DesignMesh m, in EFrame f, NetEdge e, double z0, double z1, List<(EFrame, double[], string)> glow)
    {
        Use(m, f);
        const double w = 0.45, h = 0.4, t = 0.02;
        var keel = e.Class == NetEdgeClass.KeelCrawlway;
        var port = Inboard(f, e);
        // Grating: a dark deck with cross bars every 25 cm and the two gold lane lines.
        m.Box(-0.3, -h, z0, 0.3, -h + 0.03, z1, Grate);
        for (var z = z0 + 0.25; z < z1; z += 0.5)
            m.Box(-0.3, -h + 0.033, z - 0.015, 0.3, -h + 0.04, z + 0.015, DarkSteel);
        m.Box(-port * 0.11 - 0.006, -h + 0.041, z0, -port * 0.11 + 0.006, -h + 0.044, z1, Gold);
        m.Box(-port * 0.27 - 0.006, -h + 0.041, z0, -port * 0.27 + 0.006, -h + 0.044, z1, Gold);
        // Side girders: flanges top and bottom, posts every 0.5 m between the lightening holes; the deck plate over it.
        foreach (var s in new[] { -1.0, 1.0 })
        {
            double x0 = s < 0 ? -w : w - t, x1 = s < 0 ? -w + t : w;
            m.Box(x0, -h, z0, x1, -0.2, z1, Steel);
            m.Box(x0, 0.2, z0, x1, h - 0.003, z1, Steel);
            for (var z = z0 + 0.25; z < z1; z += 0.5)
                m.Box(x0, -0.2 + 0.003, z - 0.075, x1, 0.2 - 0.003, z + 0.075, Steel);
        }
        m.Box(-w, h + 0.001, z0, w, h + 0.02, z1, DarkSteel);
        // The rail to port (an I-beam on hangers every metre).
        if (e.HasRail)
        {
            var rx = port * 0.17;
            m.Box(rx - 0.04, 0.27, z0, rx + 0.04, 0.285, z1, Steel);
            m.Box(rx - 0.006, 0.285, z0, rx + 0.006, 0.335, z1, Steel);
            m.Box(rx - 0.04, 0.335, z0, rx + 0.04, 0.35, z1, Steel);
            for (var z = z0 + 0.5; z < z1; z += 1.0)
                m.Box(rx - 0.01, 0.35, z - 0.01, rx + 0.01, h - 0.003, z + 0.01, DarkSteel);
        }
        // The tube in the upper starboard corner, clamped every metre.
        if (e.HasTube)
        {
            m.Barrel(-port * 0.30, 0.22, z0, z1, 0.075, 10, Teal);
            for (var z = z0 + 0.5; z < z1 - 0.02; z += 1.0)
                m.Barrel(-port * 0.30, 0.22, z - 0.02, z + 0.02, 0.085, 10, DarkSteel);
        }
        if (keel)
        {
            // Fuel to starboard, coolant to port under the cables; a valve with its gold wheel and a junction box every 2.5 m.
            m.Barrel(-port * 0.33, -h + 0.115, z0, z1, 0.05, 8, Fuel);
            m.Barrel(port * 0.33, -h + 0.14, z0, z1, 0.045, 8, Coolant);
            for (var z = z0 + 1.25; z < z1 - 0.1; z += LampStep)
            {
                m.Box(-port * 0.33 - 0.06, -h + 0.06, z - 0.06, -port * 0.33 + 0.06, -h + 0.18, z + 0.06, DarkSteel);
                m.Frustum(-h + 0.2, 0.07, -h + 0.215, 0.07, 10, Gold, cx: -port * 0.33, cz: z);
                m.Box(port * (w - t - 0.004) - 0.03, 0.0, z + 0.4, port * (w - t - 0.004) + 0.03, 0.1, z + 0.46, DarkSteel);
                m.Box(port * (w - t - 0.004) - 0.032, 0.1, z + 0.4, port * (w - t - 0.004) + 0.032, 0.106, z + 0.46, Gold);
            }
        }
        // Warm strip lamps under the deck plate every 2.5 m.
        for (var z = z0 + LampStep / 2; z < z1 - 0.1; z += LampStep)
            glow.Add((f, [-0.025, h - 0.023, z - 0.1, 0.025, h - 0.005, z + 0.1], Lamp));
        // Frame stencils on the starboard girder's flange, every 2.5 m, facing in.
        for (var z = z0 + 0.6; z < z1 - 0.4; z += StencilStep)
        {
            var at = f.At(0, 0, z);
            var frame = Math.Abs(f.Z.Z) > 0.5 ? at.Z : at.Y;
            Text(m, f, "FR " + Math.Round(frame).ToString(System.Globalization.CultureInfo.InvariantCulture), -port * (w - t - 0.004), 0.25, z, port);
        }
    }

    private static void Riser(DesignMesh m, in EFrame f, NetEdge e, double z0, double z1)
    {
        Use(m, f);
        var w = e.Width / 2.0;
        const double t = 0.02;
        m.Box(-w, -w, z0, -w + t, w, z1, Steel);
        m.Box(w - t, -w, z0, w, w, z1, Steel);
        m.Box(-w + t + 0.003, -w, z0, w - t - 0.003, -w + t, z1, Steel);
        m.Box(-w + t + 0.003, w - t, z0, w - t - 0.003, w, z1, Steel);
        // Gold rungs on the -y wall every 0.25 m (a Service Shell climbs 0.3 m ledges).
        for (var z = z0 + 0.125; z < z1; z += 0.25)
            m.Box(-w + t + 0.04, -w + t + 0.06, z - 0.0075, w - t - 0.04, -w + t + 0.075, z + 0.0075, Gold);
    }

    /// <summary>One flap of a flap valve at <paramref name="at"/> along the edge: its frame in the run's section with a 0.25 x 0.22 m flap at
    /// the floor, a green lamp each side (shut), and the sealed plate over it.</summary>
    private static void Flap(DesignMesh m, in EFrame f, NetEdge e, double at, int into, List<(EFrame, double[], string)> glow)
    {
        Use(m, f);
        var w = e.Class == NetEdgeClass.Riser ? e.Width / 2.0 : e.Width / 2.0;
        var h = e.Class == NetEdgeClass.Riser ? e.Width / 2.0 : e.Height / 2.0;
        const double fw = 0.125, fh = 0.22, d = 0.012;
        var y0 = -h + 0.02;
        // The bulkhead plate round the flap's opening (four boxes), dark steel.
        m.Box(-w + 0.003, y0, at - d, -fw, h - 0.003, at + d, DarkSteel);
        m.Box(fw, y0, at - d, w - 0.003, h - 0.003, at + d, DarkSteel);
        m.Box(-fw, y0 + fh, at - d, fw, h - 0.003, at + d, DarkSteel);
        // The flap itself, a hair proud of the plate, with its gold bottom bar and rim.
        m.Box(-fw + 0.01, y0 + 0.004, at - 0.004, fw - 0.01, y0 + fh - 0.004, at + 0.004, DarkSteel);
        m.Box(-fw + 0.01, y0 + 0.004, at - 0.008, fw - 0.01, y0 + 0.03, at - 0.004, Gold);
        m.Box(-fw - 0.01, y0 + fh - 0.004, at - d - 0.004, fw + 0.01, y0 + fh + 0.012, at + d + 0.004, Gold);
        foreach (var side in new[] { -1, 1 })
            glow.Add((f, [fw + 0.02, y0 + fh - 0.04, at + side * (d + 0.004) - 0.01, fw + 0.05, y0 + fh - 0.01, at + side * (d + 0.004) + 0.01], Green));
    }

    /// <summary>The sealed plate across the run at a flap valve's node, a gold gland round each cable and the tube, and the tube's gate.</summary>
    private static void Seal(DesignMesh m, in EFrame f, NetEdge e, double at)
    {
        Use(m, f);
        var w = e.Width / 2.0;
        var h = e.Class == NetEdgeClass.Riser ? e.Width / 2.0 : e.Height / 2.0;
        m.Box(-w + 0.003, 0.0, at - 0.006, w - 0.003, h - 0.003, at + 0.006, DarkSteel);
        if (e.HasTube)
        {
            var (tx, ty) = e.Width >= 0.8f ? (-Inboard(f, e) * 0.30, 0.22) : (0.0, h - 0.02 - 0.085);
            m.Box(tx - 0.0425, ty - 0.0375, at - 0.055, tx + 0.0425, ty + 0.0375, at + 0.055, DarkSteel); // (the tube gate)
            m.Barrel(tx, ty, at - 0.06, at - 0.055, 0.05, 10, Gold);
            m.Barrel(tx, ty, at + 0.055, at + 0.06, 0.05, 10, Gold);
        }
        if (e.Power || e.Data)
        {
            var (cx, cy) = CableAt(e, Inboard(f, e));
            m.Barrel(cx, cy, at - 0.012, at + 0.012, 0.022, 8, Gold);
        }
    }

    private static void Nook(DesignMesh m, in EFrame f, NetEdge run, double along)
    {
        Use(m, f);
        var h = run.Height / 2.0;
        var side = -Inboard(f, run) * (run.Width / 2.0 - 0.15);
        var floor = -h + (run.Width >= 0.8f ? 0.044 : 0.02);
        for (var k = 0; k < 4; k++)
        {
            var z = along - 0.3 + k * 0.2;
            m.Frustum(floor + 0.003, 0.06, floor + 0.12, 0.07, 10, Pod, cx: side, cz: z);
            m.Frustum(floor + 0.12, 0.07, floor + 0.18, 0.03, 10, Pod, cx: side, cz: z);
        }
        m.Box(side - 0.1, floor + 0.003, along + 0.5, side + 0.1, floor + 0.15, along + 0.75, Bin);
        m.Box(side - 0.09, floor + 0.15, along + 0.51, side + 0.09, floor + 0.156, along + 0.74, Gold);
        if (run.Width >= 0.8f)
            Text(m, f, "NOOK >", Inboard(f, run) * (0.45 - 0.02 - 0.004), 0.25, along - 0.9, -Inboard(f, run));
    }

    /// <summary>Where a run's cables lie in its section (the inboard wall: x, the first cable's y).</summary>
    private static (double X, double Y) CableAt(NetEdge e, double inboard)
    {
        if (e.Width >= 0.8f)
            return (inboard * (0.45 - 0.02 - 0.05), 0.05);
        if (e.Class == NetEdgeClass.PortBranch)
            return (inboard * 0.06, 0.0);
        return (inboard * (e.Width / 2.0 - 0.02 - 0.045), 0.0);
    }

    /// <summary>The run's cables on L brackets every 0.5 m (none within 0.15 m of a flap valve): power orange (two on a doubled trunk), data violet.</summary>
    private static void Cables(DesignMesh m, ShipDesign d, in EFrame f, NetEdge e, double z0, double z1, bool flapA, bool flapB)
    {
        if (!e.Power && !e.Data)
            return;
        Use(m, f);
        var inb = Inboard(f, e);
        var (cx, cy) = CableAt(e, inb);
        var wall = e.Class == NetEdgeClass.PortBranch ? inb * 0.095 : e.Width >= 0.8f ? inb * (0.45 - 0.02) : inb * (e.Width / 2.0 - 0.02);
        if (e.Class == NetEdgeClass.Riser)
            wall = inb * (e.Width / 2.0 - 0.02);
        var arm = Math.Abs(wall - cx) + 0.012;
        double lo = cy - 0.05, hi = cy + 0.04;
        if (e.Class != NetEdgeClass.PortBranch)
            for (var z = z0 + 0.25; z < z1 - 0.02; z += BracketStep)
            {
                if (flapA && z < FlapGap / 2 + 0.15 || flapB && z > f.L - FlapGap / 2 - 0.15)
                    continue;
                // (an L: its spine up the wall, 4 mm off it, and its arm out under the cables, as one bent strip: five faces each)
                double s = wall - inb * 0.004, a = wall - inb * arm;
                BracketL(m, s, a, lo, hi, z);
            }
        var y = lo + 0.006 + 0.003;
        if (e.Power)
        {
            m.Barrel(cx, y + 0.008, z0, z1, 0.008, 6, PowerCable);
            if (e.Trunk)
                m.Barrel(cx - inb * 0.022, y + 0.008, z0, z1, 0.008, 6, PowerCable);
            y += 0.019;
        }
        if (e.Data)
            m.Barrel(cx - inb * 0.005, y + 0.0045, z0, z1, 0.0045, 6, DataCable);
    }

    /// <summary>An L bracket: a 24 mm strip from (<paramref name="wall"/>, <paramref name="hi"/>) down the wall to <paramref name="lo"/> and
    /// out to <paramref name="tip"/>, 6 mm thick, as quads (no faces hidden against each other).</summary>
    private static void BracketL(DesignMesh m, double wall, double tip, double lo, double hi, double z)
    {
        var c = DesignMesh.Hex(DarkSteel);
        var dir = Math.Sign(tip - wall);
        double w0 = wall, w1 = wall + dir * 0.006, l1 = lo + 0.006, z0 = z - 0.012, z1 = z + 0.012;
        // The spine (its two broad faces), the arm (top and bottom), the two ends.
        m.Quad((w1, l1, z0), (w1, hi, z0), (w1, hi, z1), (w1, l1, z1), c);
        m.Quad((w0, lo, z0), (w0, lo, z1), (w0, hi, z1), (w0, hi, z0), DesignMesh.Tone(c, 0.8));
        m.Quad((w1, l1, z0), (w1, l1, z1), (tip, l1, z1), (tip, l1, z0), c);
        m.Quad((w0, lo, z0), (tip, lo, z0), (tip, lo, z1), (w0, lo, z1), DesignMesh.Tone(c, 0.7));
        m.Quad((tip, lo, z0), (tip, l1, z0), (tip, l1, z1), (tip, lo, z1), DesignMesh.Tone(c, 0.85));
    }

    // ---- Stencils: a 3 x 5 block font of the few glyphs the network writes ----------------------------------------------------------

    private static readonly Dictionary<char, string> Glyphs = new()
    {
        ['0'] = "111101101101111", ['1'] = "010110010010111", ['2'] = "111001111100111", ['3'] = "111001111001111", ['4'] = "101101111001001",
        ['5'] = "111100111001111", ['6'] = "111100111101111", ['7'] = "111001010010010", ['8'] = "111101111101111", ['9'] = "111101111001111",
        ['F'] = "111100110100100", ['R'] = "110101110101101", ['N'] = "101111111111101", ['O'] = "111101101101111", ['K'] = "101110100110101",
        ['I'] = "111010010010111", ['S'] = "111100111001111", ['E'] = "111100110100111", ['L'] = "100100100100111", ['C'] = "111100100100111",
        ['<'] = "001010100010001", ['>'] = "100010001010100", ['-'] = "000000111000000",
    };

    /// <summary>Text on a wall at x = <paramref name="wall"/> (facing <paramref name="face"/>: its sign across), its glyphs' foot at
    /// <paramref name="y"/>, reading along the edge from <paramref name="z"/>: 2 cm pixels, 5 mm off the wall (both sides drawn).</summary>
    private static void Text(DesignMesh m, in EFrame f, string text, double wall, double y, double z, double face)
    {
        Use(m, f);
        const double px = 0.02;
        var x = wall + face * 0.005;
        var c = DesignMesh.Hex(Stencil);
        var zz = z;
        foreach (var ch in text)
        {
            if (Glyphs.TryGetValue(ch, out var g))
                for (var row = 0; row < 5; row++)
                    for (var col = 0; col < 3; col++)
                    {
                        if (g[row * 3 + col] != '1')
                            continue;
                        double a = zz + col * px, b = a + px, y1 = y + (5 - row) * px, y0 = y1 - px;
                        m.Quad((x, y0, a), (x, y0, b), (x, y1, b), (x, y1, a), c);
                        m.Quad((x, y0, a), (x, y1, a), (x, y1, b), (x, y0, b), c);
                    }
            zz += 4 * px;
        }
    }
}
