using System.Text;
using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The room light switch as a piece (Karl, 2026-11-30: "light switches just hang in the room in the middle of nowhere. Add light switches as
/// a piece for rooms"). Dropped by a room (or linked to one, as a seat is, or placed in the Plan view) it goes flush on that room's wall
/// nearest where it was dropped, <see cref="Piece.BarUp"/> over the floor, following the wall as a room light bar does: a room out to the
/// hull has it on the skin's slope where it bends (<see cref="DesignLightBars.RoomLine"/>). In the game the room's first switch piece is its
/// light switch and every other one a button wired into it (DesignParts.Switches.cs); a lit room with no switch piece gets one by its first
/// door, placed by this same rule (<see cref="At"/>), so it is on the wall whatever the wall's shape.
/// </summary>
public static class DesignSwitchPieces
{
    public const string Kind = "Light switch";
    /// <summary>Its middle over the floor by default (m), and the run of wall it is laid on (its plate's height).</summary>
    public const double DefUp = 1.25, PlateH = 0.13, PlateW = 0.09, PlateD = 0.024;

    public static bool Is(string kind) => kind == Kind;

    public static readonly PieceKind[] Kinds =
    [
        new(Kind, "Lights", "skin", "seat", "any room", "A room's light switch: drop it on the skin by a room (or link it to one) and it goes flush on that room's nearest wall, sloped walls too. It works every light in its room; a second one in the same room is a button that flips it from the other end. A lit room with none gets one by its door.", Draw),
    ];

    /// <summary>A switch's plate drawn at place <paramref name="w"/> (already on its wall) and size, in the ship's frame.</summary>
    public static DesignMesh Mesh(DesignScene.Place w, double size)
    {
        var m = new DesignMesh();
        m.Frame(w.O[0], w.O[1], w.O[2], w.X, w.Y, w.Z, size);
        Draw(m);
        return m;
    }

    /// <summary>The faces a switch in room <paramref name="r"/> lands on: its shell and its interior cladding (doorways left uncut: a switch goes beside one, not in it), clipped to the hulls as the game and the page draw them (DesignParts.Rooms.cs; on a sloped skin that pulls the panels in).</summary>
    public static List<DesignMesh> Faces(ShipDesign d, Room r)
    {
        var shell = DesignScene.RoomShell(d, r, []);
        DesignScene.ClipToHulls(d, shell, DesignScene.ShellInset, r, DesignScene.ShellOver(r));
        DesignScene.GlazeCut(d, r, shell);
        var o = new List<DesignMesh> { shell };
        if (r.Interior != "Off")
        {
            var (solid, glow) = DesignScene.RoomInterior(d, r, []);
            DesignScene.ClipToHulls(d, solid, DesignScene.InteriorInset, r);
            DesignScene.ClipToHulls(d, glow, DesignScene.InteriorInset, r);
            DesignScene.GlazeCut(d, r, solid, glow);
            o.Add(solid);
            o.Add(glow);
        }
        return o;
    }

    /// <summary>
    /// A switch's place put on the wall as it is drawn: a ray from 35 cm in front of it back along its normal, against its room's
    /// <see cref="Faces"/>, lands it on the first face it meets and
    /// turns it to that face where it leans less than 30 degrees from the rough one. No face within 60 cm: the rough place
    /// (<see cref="DesignLightBars.RoomLine"/>'s, off the room's box or the skin's line), as before.
    /// </summary>
    public static DesignScene.Place Snap(DesignScene.Place w, List<DesignMesh> faces)
    {
        var n = w.Y;
        double[] o = [w.O[0] + n[0] * 0.35, w.O[1] + n[1] * 0.35, w.O[2] + n[2] * 0.35];
        double[] dir = [-n[0], -n[1], -n[2]];
        var best = 0.6;
        double[]? hitN = null;
        void Cast(DesignMesh m)
        {
            var q = m.P;
            for (var i = 0; i + 8 < q.Count; i += 9)
            {
                double[] e1 = [q[i + 3] - q[i], q[i + 4] - q[i + 1], q[i + 5] - q[i + 2]], e2 = [q[i + 6] - q[i], q[i + 7] - q[i + 1], q[i + 8] - q[i + 2]];
                var h = Cross(dir, e2);
                var det = e1[0] * h[0] + e1[1] * h[1] + e1[2] * h[2];
                if (Math.Abs(det) < 1e-12)
                    continue;
                double[] sv = [o[0] - q[i], o[1] - q[i + 1], o[2] - q[i + 2]];
                var u = (sv[0] * h[0] + sv[1] * h[1] + sv[2] * h[2]) / det;
                if (u < 0 || u > 1)
                    continue;
                var c = Cross(sv, e1);
                var v = (dir[0] * c[0] + dir[1] * c[1] + dir[2] * c[2]) / det;
                if (v < 0 || u + v > 1)
                    continue;
                var t = (e2[0] * c[0] + e2[1] * c[1] + e2[2] * c[2]) / det;
                if (t <= 0.001 || t >= best)
                    continue;
                best = t;
                hitN = Norm(Cross(e1, e2));
            }
        }
        foreach (var face in faces)
            Cast(face);
        if (hitN is null)
            return w;
        var at = new[] { o[0] + dir[0] * best, o[1] + dir[1] * best, o[2] + dir[2] * best };
        var f = hitN[0] * n[0] + hitN[1] * n[1] + hitN[2] * n[2];
        if (f < 0)
        {
            hitN = [-hitN[0], -hitN[1], -hitN[2]];
            f = -f;
        }
        if (f < Math.Cos(30 * Math.PI / 180))
            return w with { O = at }; // (a rib's or a trim's edge: on it, square to the wall)
        // Turned to the face: up the face as near the rough up as it goes, along it square to both.
        var z = w.Z;
        var zd = z[0] * hitN[0] + z[1] * hitN[1] + z[2] * hitN[2];
        var up = Norm([z[0] - hitN[0] * zd, z[1] - hitN[1] * zd, z[2] - hitN[2] * zd]);
        return new DesignScene.Place(at, Cross(hitN, up), hitN, up);
    }

    /// <summary>The plate in its place's frame: X along the wall, Y out of the wall into the room, Z up the wall; its back on the wall.</summary>
    private static void Draw(DesignMesh m)
    {
        const double hw = PlateW / 2, hh = PlateH / 2;
        m.Box(-hw, 0.002, -hh, hw, PlateD, hh, "#d9dcd6"); // the plate (2 mm off the wall's face: no shared plane)
        m.Box(-0.016, PlateD - 0.004, -0.026, 0.016, PlateD + 0.012, 0.026, "#f2f2ee"); // its rocker, 4 mm into the plate
    }

    /// <summary>A new switch: its height.</summary>
    public static void Init(Piece p)
    {
        if (Is(p.Kind))
            p.BarUp = DefUp;
    }

    /// <summary>The page's setPiece fields: its height over the floor.</summary>
    public static void Set(Piece p, JsonObject o)
    {
        if (Is(p.Kind) && o["barUp"] is not null)
            p.BarUp = Math.Clamp(Math.Round(ShipDesign.F(o["barUp"], DefUp) / 0.05) * 0.05, 0, 40);
    }

    /// <summary>A switch's place (null for any other piece, or one with no room): on its room's wall, X along it, Y out of it, Z up it.</summary>
    public static DesignScene.Place? PlaceOf(ShipDesign d, Piece p)
    {
        if (!Is(p.Kind) || d.Hull(p.Hull) is not { } h)
            return null;
        // A short upright run of a room bar at its height: on the wall nearest the drop, leaning as the wall does where it is.
        if (DesignLightBars.RoomLine(d, h, p, "Wall", 90, PlateH, p.BarUp) is not { P.Count: >= 2 } l)
            return null;
        var k = l.P.Count / 2;
        var mid = l.P.Count % 2 == 1 ? l.P[k] : Lerp(l.P[k - 1], l.P[k], 0.5);
        var up = Norm(Sub(l.P[^1], l.P[0]));
        var n = Norm(l.N[k]);
        return new DesignScene.Place(mid, Cross(n, up), n, up);
    }

    /// <summary>
    /// The switch the game puts in a lit room with none placed: a piece linked to room <paramref name="r"/>, dropped at <paramref name="at"/>
    /// (a point on or by the wall it goes on: beside a door, or the room's first wall), so it is laid as a placed one is. Not added to the design.
    /// </summary>
    public static Piece At(ShipDesign d, Room r, double[] at) =>
        new() { Id = -1, Kind = Kind, Hull = d.Hulls.Count > 0 ? d.Hulls[0].Id : 0, Room = r.Id, At = at, Pair = false, BarUp = DefUp };

    private static double[] Lerp(double[] a, double[] b, double t) => [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t];
    private static double[] Sub(double[] a, double[] b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
    private static double[] Cross(double[] a, double[] b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
    private static double[] Norm(double[] v) { var l = Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]); return l < 1e-12 ? [0, 1, 0] : [v[0] / l, v[1] / l, v[2] / l]; }

    /// <summary>What this module does in every piece's life: saving, reading, drawing, the page's fields, keys and checks (<see cref="PieceFamily"/>).</summary>
    internal sealed class Family : PieceFamily
    {
        /// <summary>
        /// Draws a switch flush on its room's wall (false for any other piece): its place (<see cref="PlaceOf"/>) put onto the first surface the room
        /// shows behind it (<see cref="Snap"/>), so it sits on the panels, the shell or the skin's lining as they are, sloped or bent.
        /// </summary>
        public override bool Draw(ShipDesign d, Piece p, DesignScene.Place w, DesignMesh m, bool shut)
        {
            if (!Is(p.Kind))
                return false;
            if (DesignSwitchPieces.PlaceOf(d, p) is not { } w0 || DesignSeats.RoomOf(d, p) is not { } r)
                return true; // (no room or no wall: nothing drawn; the checks say why)
            var at = Snap(w0, Faces(d, r));
            m.Frame(at.O[0], at.O[1], at.O[2], at.X, at.Y, at.Z, p.Size);
            DesignSwitchPieces.Draw(m);
            return true;
        }

        /// <summary>What a switch's drawing depends on beyond its own fields and the bodies' shapes: its room as it stands (its cladding, wear, wall), which <see cref="Snap"/> lands it on.</summary>
        public override string Key(ShipDesign d, Piece p) => Is(p.Kind) && DesignSeats.RoomOf(d, p) is { } r ? "|sw" + r.ToJson().ToJsonString() : "";

        public override JsonObject Write(Piece p, JsonObject o)
        {
            if (Is(p.Kind))
                o["barUp"] = ShipDesign.R(p.BarUp);
            return o;
        }

        public override Piece Read(JsonObject o, Piece p)
        {
            if (Is(p.Kind))
                p.BarUp = Math.Clamp(ShipDesign.F(o["barUp"], DefUp), 0, 40);
            return p;
        }

        /// <summary>The page's switch fields: its height, the room it is in and that room's deck height.</summary>
        public override string SceneJson(ShipDesign d, Piece p, DesignScene.Place w)
        {
            if (!Is(p.Kind))
                return "";
            var r = DesignSeats.RoomOf(d, p);
            var sb = new StringBuilder();
            sb.Append(",\"lightSwitch\":true,\"barUp\":").Append(ShipDesign.S(p.BarUp));
            sb.Append(",\"barRoom\":").Append(r is null ? "null" : DesignScene.Q(DesignScene.Name(r) + $" on deck {r.Deck + 1}"));
            sb.Append(",\"barUpMax\":").Append(ShipDesign.S(r is null ? 3 : d.DeckOf(r).Height));
            return sb.ToString();
        }

        /// <summary>The switches' checks: one with no room to go in, and one in a room with nothing it can light (no ceiling strips, no room light bar).</summary>
        public override void Check(ShipDesign d, DesignScene.Check c)
        {
            foreach (var p in d.Pieces)
            {
                if (!Is(p.Kind))
                    continue;
                if (DesignSeats.RoomOf(d, p) is not { } r)
                    c.Issues.Add(new("error", "The light switch has no room: drop it by a room, or link it to one", $"piece:{p.Id}"));
                else if (!r.Lights && !d.Pieces.Any(q => q.Kind == DesignLightBars.Room && DesignSeats.RoomOf(d, q) == r))
                    c.Issues.Add(new("warn", $"The light switch in {DesignScene.Name(r)} has no lights to work: turn on the room's Lights or add a room light bar", $"piece:{p.Id}"));
                else if (DesignSwitchPieces.PlaceOf(d, p) is null)
                    c.Issues.Add(new("warn", $"The light switch in {DesignScene.Name(r)} finds no wall to sit on: make the room taller", $"piece:{p.Id}"));
            }
        }
    }
}
