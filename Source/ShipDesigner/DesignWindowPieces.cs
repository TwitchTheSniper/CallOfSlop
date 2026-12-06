using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The Window piece's own size and outline (Karl, 2026-11-29: "windows as pieces we can add in hull view and plan view, and remove them
/// from everywhere else"). The room-wall hull window it replaces had a width, a height and a shape; the piece takes them over, in metres,
/// so its Size stays 1. In the piece's frame its height runs along X (up, on a side wall) and its width along Z (along the ship).
/// </summary>
public static class DesignWindowPieces
{
    public const string Kind = "Hull window", Interior = "Interior window";

    /// <summary>The two window kinds. A Hull window is a skin piece; an Interior window is never a piece in the design, only the palette's
    /// way of placing a window between two rooms (a <see cref="RoomDoor"/> of kind Window, the plan views' placeInteriorWindow).</summary>
    public static readonly PieceKind[] Kinds =
    [
        new(Kind, "Windows", "skin", "window", "any room", "Armoured glass in a frame, cut through the skin: opens onto the room behind it. Set its width, height and shape. Windows whose frames touch merge into one pane in one frame. In the Interior tab's Cutaway or Top view, drag it onto a room's outside wall.", m =>
        {
            PieceKinds.WindowFrame(m);
            PieceKinds.Glazing(m, 0.55, 0.9, 0.2, true);
        }),
        new(Interior, "Windows", "room", "interior", "two rooms", "A window in the wall between two rooms. Drag it onto a shared wall in the Interior tab's Cutaway or Top view.", m =>
        {
            m.Box(-0.7, -0.06, -0.5, 0.7, 0.06, -0.42, PieceKinds.Pale);
            m.Box(-0.7, -0.06, 0.42, 0.7, 0.06, 0.5, PieceKinds.Pale);
            m.Box(-0.7, -0.06, -0.42, -0.62, 0.06, 0.42, PieceKinds.Pale);
            m.Box(0.62, -0.06, -0.42, 0.7, 0.06, 0.42, PieceKinds.Pale);
            m.Pane(() => m.Box(-0.62, -0.01, -0.42, 0.62, 0.01, 0.42, PieceKinds.Glow));
        }),
    ];
    public const double DefW = 1.8, DefH = 1.1; // (the piece's old fixed 1.8 x 1.1 m opening)
    public const double MinSide = 0.3, MaxW = 8, MaxH = 4;

    /// <summary>How far the frame stands round the glass, in metres (the old frame's 0.15 m band).</summary>
    public const double FrameBand = 0.15;
    /// <summary>The least and most a glazed window's frame strip or mullion may be wide (metres; window wrap step 3).</summary>
    public const double MinFrameW = 0.02, MaxFrameW = 0.4;

    public static bool Is(Piece p) => p.Kind == Kind;

    /// <summary>The glass's half sides in its frame's units: across (X) and along (Z).</summary>
    public static (double Hx, double Hz) Half(Piece p) => (p.GlassH / 2 / p.Size, p.GlassW / 2 / p.Size);

    /// <summary>
    /// The half sides of the box round its glass as shaped, in its frame's units: <see cref="Half"/> for a Rect, Oval, Arch or Hex, but a
    /// Round window is a circle as wide as its smaller side, so its box is that circle's (Karl, 2026-11-30: a 2.1 x 0.85 m Round window's
    /// 0.85 m circle had a 2.2 m wide opening, sill and trim in the room's wall, and the openings of windows 2 m apart overlapped).
    /// </summary>
    public static (double Hx, double Hz) Extent(Piece p)
    {
        if (DesignWindowCorners.Is(p))
        {
            // (a Custom one's box is round its outline: a bent edge bulges past its corners)
            var o = DesignWindowCorners.Outline(p, 0);
            return (o.Max(q => Math.Abs(q.U)), o.Max(q => Math.Abs(q.V)));
        }
        var (hx, hz) = Half(p);
        return p.Shape == "Round" ? (Math.Min(hx, hz), Math.Min(hx, hz)) : (hx, hz);
    }

    /// <summary>
    /// Its outline round the middle, in its frame's units (X, Z), counter-clockwise, <paramref name="grow"/> out all round: the shape's
    /// up (an arch's rise) along X, which is up on a side wall, and its width along Z.
    /// </summary>
    public static List<(double U, double V)> Outline(Piece p, double grow = 0)
    {
        if (p.Shape == DesignWindowCorners.Shape)
            return DesignWindowCorners.Is(p) ? DesignWindowCorners.Outline(p, grow) : Outline(new Piece { GlassW = p.GlassW, GlassH = p.GlassH, Size = p.Size }, grow);
        var (hx, hz) = Half(p);
        if (p.Shape == "Rect")
        {
            // Its corners kept (Rim spaces its points evenly and can step past one), the same count along each side grown or not, so
            // the frame's outer rim pairs point for point with the glass's.
            int nx = Math.Max(2, (int)Math.Round(2 * hx / 0.1)), nz = Math.Max(2, (int)Math.Round(2 * hz / 0.1));
            double gx = hx + grow, gz = hz + grow;
            var r = new List<(double U, double V)>(2 * (nx + nz));
            for (var i = 0; i < nx; i++) r.Add((-gx + 2 * gx * i / nx, -gz));
            for (var j = 0; j < nz; j++) r.Add((gx, -gz + 2 * gz * j / nz));
            for (var i = 0; i < nx; i++) r.Add((gx - 2 * gx * i / nx, gz));
            for (var j = 0; j < nz; j++) r.Add((-gx, gz - 2 * gz * j / nz));
            return r;
        }
        var rim = WindowShapes.Rim(p.Shape, hz + grow, hx + grow);
        var o = new List<(double U, double V)>(rim.Count);
        for (var i = rim.Count - 1; i >= 0; i--)
            o.Add((rim[i].V, rim[i].U)); // (swapping the axes turns it round: listed backwards it runs counter-clockwise again)
        return o;
    }

    /// <summary>Whether (u, v) is inside a convex counter-clockwise outline.</summary>
    public static bool Inside(List<(double U, double V)> poly, double u, double v)
    {
        for (var i = 0; i < poly.Count; i++)
        {
            var (a, b) = (poly[i], poly[(i + 1) % poly.Count]);
            if ((b.U - a.U) * (v - a.V) - (b.V - a.V) * (u - a.U) < 0)
                return false;
        }
        return true;
    }

    /// <summary>A convex outline turned counter-clockwise if it runs the other way.</summary>
    public static List<(double U, double V)> Ccw(List<(double U, double V)> poly)
    {
        double a = 0;
        for (var i = 0; i < poly.Count; i++)
        {
            var (p, q) = (poly[i], poly[(i + 1) % poly.Count]);
            a += p.U * q.V - q.U * p.V;
        }
        if (a < 0)
            poly.Reverse();
        return poly;
    }

    /// <summary>How far out from a room's wall the skin may be for a Hull window put on it in the Plan view (its glass then finds that
    /// wall again going in: <see cref="DesignScene.WindowMaxGap"/> past its depth, and a little).</summary>
    public const double PlanReach = 2.1; // (under the window piece's 2.2 m reach, so a window placed here always finds its wall again)

    /// <summary>
    /// Where a Hull window put on room <paramref name="r"/>'s wall nearest the floor point <paramref name="at"/> lies on the skin (the Plan
    /// view, Karl 2026-11-29): from that wall at the window's middle height (half its height over a 0.9 m sill, kept under the ceiling),
    /// straight out to where the line leaves every body. An error when the skin is too far out, or when another room stands between the
    /// wall and the skin (the room-wall hull window it replaces opened into that room).
    /// </summary>
    public static (string Err, HullBody? Hull, int Copy, double[] Skin) SkinOut(ShipDesign d, Room r, double[] at, double glassH)
    {
        int al = d.Stacked ? 1 : 2;
        var b = d.Box(r);
        var dk = d.DeckOf(r);
        double u = at[0], v = at[al];
        // Its nearest side wall (x0, x1 across; the two ends along).
        var walls = new (double Dist, double Du, double Dv)[] { (Math.Abs(u - r.X0), -1, 0), (Math.Abs(u - r.X1), 1, 0), (Math.Abs(v - r.Z0), 0, -1), (Math.Abs(v - r.Z1), 0, 1) };
        var w = walls.MinBy(q => q.Dist);
        double pu = w.Du < 0 ? r.X0 : w.Du > 0 ? r.X1 : Math.Clamp(u, r.X0 + 0.1, r.X1 - 0.1);
        double pv = w.Dv < 0 ? r.Z0 : w.Dv > 0 ? r.Z1 : Math.Clamp(v, r.Z0 + 0.1, r.Z1 - 0.1);
        var up = Math.Min(0.9 + glassH / 2, Math.Max(0.3, dk.Height - glassH / 2 - 0.1));
        if (w.Du != 0)
        {
            // A room out to the hull has that side wall on the skin (DesignScene.Edges): start from there.
            var (el, er) = DesignScene.Edges(d, r, pv, up);
            pu = w.Du < 0 ? Math.Min(pu, el) : Math.Max(pu, er);
        }
        var o = d.World(dk, pu, pv, up);
        var q1 = d.World(dk, pu + w.Du, pv + w.Dv, up);
        double nx = q1[0] - o[0], ny = q1[1] - o[1], nz = q1[2] - o[2];
        HullBody? last = null;
        for (var f = 0.02; f <= PlanReach; f += 0.02)
        {
            double x = o[0] + nx * f, y = o[1] + ny * f, z = o[2] + nz * f;
            var inside = d.Hulls.FirstOrDefault(h => h.Depth(x, y, z) > 0);
            if (inside is null)
            {
                if (last is null)
                    return ("that wall is outside the hull", null, 0, []);
                var copy = last.CopyAt(x);
                return ("", last, copy, [x, y, z]);
            }
            last = inside;
            // Another room between the wall and the skin: the window belongs on that room's wall.
            if (f > 0.1)
                foreach (var other in d.Rooms)
                {
                    if (other == r)
                        continue;
                    var ob = d.Box(other);
                    if (x > ob[0] && x < ob[1] && y > ob[2] && y < ob[3] && z > ob[4] && z < ob[5])
                        return ($"{other.Kind} is between this wall and the hull: put the window on its wall", null, 0, []);
                }
        }
        return ($"the hull is more than {PlanReach:0.0} m out from that wall", null, 0, []);
    }

    /// <summary>
    /// The wall two rooms on one deck share nearest a floor point (within 0.75 m on plan), for an Interior window of width
    /// <paramref name="width"/>: the rooms and where along the wall its middle goes (a window's T, 0 to 1 between the ends kept clear).
    /// Given a <paramref name="room"/> (the right-click menu's room, Karl 2026-12-06: "Add a door here" in the middle of a room did nothing),
    /// only that room's shared walls count, however far the point is from them; a pair <paramref name="skip"/> answers true for is passed over.
    /// </summary>
    public static (Room? A, Room? B, double T) WallBetween(ShipDesign d, double[] at, int deck, double width, int room = 0, Func<Room, Room, bool>? skip = null)
    {
        int al = d.Stacked ? 1 : 2;
        double u = at[0], v = at[al];
        (Room? A, Room? B, double T) best = (null, null, 0.5);
        var bestD = room != 0 ? double.MaxValue : 0.75;
        foreach (var a in d.Rooms)
            foreach (var b in d.Rooms)
            {
                if (a.Id >= b.Id || a.Deck != deck || b.Deck != deck || room != 0 && a.Id != room && b.Id != room || skip?.Invoke(a, b) == true)
                    continue;
                var oz = Math.Min(a.Z1, b.Z1) - Math.Max(a.Z0, b.Z0);
                var ox = Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0);
                bool alongZ = oz > 0.01 && (Math.Abs(a.X1 - b.X0) < 0.02 || Math.Abs(b.X1 - a.X0) < 0.02);
                bool alongX = !alongZ && ox > 0.01 && (Math.Abs(a.Z1 - b.Z0) < 0.02 || Math.Abs(b.Z1 - a.Z0) < 0.02);
                if (!alongZ && !alongX)
                    continue;
                double wall = alongZ ? (Math.Abs(a.X1 - b.X0) < 0.02 ? a.X1 : a.X0) : (Math.Abs(a.Z1 - b.Z0) < 0.02 ? a.Z1 : a.Z0);
                double w0 = alongZ ? Math.Max(a.Z0, b.Z0) : Math.Max(a.X0, b.X0), w1 = alongZ ? Math.Min(a.Z1, b.Z1) : Math.Min(a.X1, b.X1);
                if (w1 - w0 < width - 0.01)
                    continue;
                double s = alongZ ? v : u, n = alongZ ? u : v;
                var dist = Math.Abs(n - wall) + Math.Max(0, Math.Max(w0 - s, s - w1));
                if (dist >= bestD)
                    continue;
                double lo = w0 + width / 2, hi = w1 - width / 2;
                bestD = dist;
                best = (a, b, hi - lo < 1e-6 ? 0.5 : Math.Clamp((s - lo) / (hi - lo), 0, 1));
            }
        return best;
    }

    /// <summary>What this module does in every piece's life: saving, reading, drawing, the page's fields, keys and checks (<see cref="PieceFamily"/>).</summary>
    internal sealed class Family : PieceFamily
    {
        public override JsonObject Write(Piece p, JsonObject o)
        {
            if (!Is(p))
                return o;
            o["glassW"] = ShipDesign.R(p.GlassW);
            o["glassH"] = ShipDesign.R(p.GlassH);
            if (p.Shape != "Rect") o["shape"] = p.Shape;
            if (p.Wrap) o["wrap"] = true;
            if (!p.Mullions) o["mullions"] = false;
            if (p.FrameW != FrameBand) o["frameW"] = p.FrameW;
            if (p.MullionW != FrameBand / 2) o["mullionW"] = p.MullionW;
            if (!p.InnerFrame) o["innerFrame"] = false;
            DesignWindowCorners.Write(p, o);
            return o;
        }

        public override Piece Read(JsonObject o, Piece p)
        {
            if (!Is(p))
                return p;
            if (o["glassW"] is null)
            {
                // (a window saved before it had its own size: its scaled 1.8 x 1.1 m opening, at Size 1)
                (p.GlassW, p.GlassH, p.Size) = (DefW * p.Size, DefH * p.Size, 1);
            }
            else
            {
                p.GlassW = Math.Clamp(ShipDesign.F(o["glassW"], DefW), MinSide, MaxW);
                p.GlassH = Math.Clamp(ShipDesign.F(o["glassH"], DefH), MinSide, MaxH);
            }
            p.Shape = WindowShapes.All.Contains((string?)o["shape"]) ? (string)o["shape"]! : "Rect";
            p.Wrap = (bool?)o["wrap"] ?? false;
            p.Mullions = (bool?)o["mullions"] ?? true;
            p.FrameW = Math.Clamp((double?)o["frameW"] ?? FrameBand, MinFrameW, MaxFrameW);
            p.MullionW = Math.Clamp((double?)o["mullionW"] ?? FrameBand / 2, MinFrameW, MaxFrameW);
            p.InnerFrame = (bool?)o["innerFrame"] ?? true;
            DesignWindowCorners.Read(o, p);
            return p;
        }
    }
}
