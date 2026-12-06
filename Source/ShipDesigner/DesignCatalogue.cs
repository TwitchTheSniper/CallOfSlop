using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The catalogue part piece (Sean, 2026-12-01: "the extraction parts ... used either as a loose part to build with or a part in the ship or
/// vehicle designers"): one piece kind that stands for any construct part the game knows by its key (<see cref="Piece.Part"/>): a part
/// file's name, or a run-time part's key, a pressed part at any size ("Pressed Part (DIE.PATTERN ...)"), an extrusion, and so on. The game
/// builds it as that real part, welded to the hull band it stands on (DesignParts.Catalogue.cs), so it works, saves and goes over the wire as
/// the loose part does; nothing about it is drawn or weighed by the designer's own rules.
/// <para>
/// The designer draws the part's own boxes, which come from the game through <see cref="Shapes"/> (set once at start-up, never a mode flag:
/// the web page has no part table and draws a marked crate in its place). Its part stands on the skin with its footprint's middle at the
/// piece's point and its lowest face on the skin, turned to the nearest of the ship's 24 square turns (<see cref="Axes"/>), as a part on a
/// body's grid is: the designer and the game both use this turn, so they agree. It is drawn at the part's own size (the piece's Size is not
/// used). A mirrored or paired copy draws its boxes mirrored; the game turns the copy's part to the nearest square turn, so a part that is not
/// symmetric across its own x comes out turned, not mirrored.
/// </para>
/// </summary>
public static class DesignCatalogue
{
    public const string Kind = "Catalogue part";

    /// <summary>The longest part key a piece keeps (the game's run-time names, ConstructParts.MaxRuntimeName).</summary>
    public const int MaxPart = 240;

    /// <summary>The most boxes the designer draws of one part (a big machine's dressing past it is left out of the drawing only).</summary>
    public const int MaxBoxes = 600;

    /// <summary>A game part's drawing for the designer: its visible boxes (part frame, metres) with their colours, its bounds and its mass.</summary>
    public sealed class Shape
    {
        public string Name = "";
        public readonly List<(double X0, double Y0, double Z0, double X1, double Y1, double Z1, string Colour)> Boxes = [];
        public double[] Min = [0, 0, 0], Max = [0, 0, 0];
        public double Kg;
    }

    /// <summary>The game's parts by key (null: unknown, or no game, as in the web page). Set once by the game at start-up.</summary>
    public static Func<string, Shape?>? Shapes;

    public static readonly PieceKind[] Kinds =
    [
        new(Kind, "Parts", "skin", null, "",
            "Any construct part from the game, at any size the game makes it (a pressed part's sized key too): pick it in the piece's panel. It is built as that real part, welded to the hull, and works as the loose part does.",
            m => Crate(m)),
    ];

    public static bool Is(string kind) => kind == Kind;

    /// <summary>The part a piece names, as the game draws it (null: none picked, unknown, or no game).</summary>
    public static Shape? ShapeOf(Piece p) => p.Part.Length == 0 ? null : Shapes?.Invoke(p.Part);

    /// <summary>
    /// The piece's square turn: its frame's out (Y) to the nearest of the ship's six ways, its bow-ward (Z) to the nearest way square to
    /// that, and X = Y x Z (a part's frame is right-handed). The game turns its part by the same axes (DesignParts.Catalogue.cs).
    /// </summary>
    public static (double[] X, double[] Y, double[] Z) Axes(DesignScene.Place w)
    {
        var y = Snap(w.Y, null);
        var z = Snap(w.Z, y);
        return (Cross(y, z), y, z);
    }

    /// <summary>The part's point that stands on the piece's foot: its footprint's middle across and along, its lowest face (part frame).</summary>
    public static double[] Foot(Shape s) => [(s.Min[0] + s.Max[0]) * 0.5, s.Min[1], (s.Min[2] + s.Max[2]) * 0.5];

    /// <summary>What stands in for a part the designer can't draw: a 1 m crate, its amber bands saying "pick a part".</summary>
    private static void Crate(DesignMesh m)
    {
        m.Box(-0.5, 0, -0.5, 0.5, 1, 0.5, PieceKinds.Gun);
        m.Box(-0.53, 0.2, -0.53, 0.53, 0.28, 0.53, PieceKinds.Amber);
        m.Box(-0.53, 0.72, -0.53, 0.53, 0.8, 0.53, PieceKinds.Amber);
    }

    // ---- saving, the page's fields

    // ---- axes

    private static double[] Snap(double[] v, double[]? square)
    {
        double[]? best = null;
        var bestDot = double.NegativeInfinity;
        for (var a = 0; a < 6; a++)
        {
            double[] u = [a == 0 ? 1 : a == 1 ? -1 : 0, a == 2 ? 1 : a == 3 ? -1 : 0, a == 4 ? 1 : a == 5 ? -1 : 0];
            if (square is not null && Math.Abs(u[0] * square[0] + u[1] * square[1] + u[2] * square[2]) > 0.5)
                continue;
            var dot = u[0] * v[0] + u[1] * v[1] + u[2] * v[2];
            if (dot > bestDot)
                (best, bestDot) = (u, dot);
        }
        return best!;
    }

    private static double[] Cross(double[] a, double[] b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];

    /// <summary>A colour as the designer writes it, from 0..1 parts.</summary>
    public static string Hex(double r, double g, double b) =>
        "#" + ((int)Math.Round(Math.Clamp(r, 0, 1) * 255)).ToString("x2", CultureInfo.InvariantCulture) + ((int)Math.Round(Math.Clamp(g, 0, 1) * 255)).ToString("x2", CultureInfo.InvariantCulture)
            + ((int)Math.Round(Math.Clamp(b, 0, 1) * 255)).ToString("x2", CultureInfo.InvariantCulture);

    /// <summary>What this module does in every piece's life: saving, reading, drawing, the page's fields, keys and checks (<see cref="PieceFamily"/>).</summary>
    internal sealed class Family : PieceFamily
    {
        /// <summary>Draws a catalogue part piece (the frame is set here, at the part's own size); false for the other kinds.</summary>
        public override bool Draw(ShipDesign d, Piece p, DesignScene.Place w, DesignMesh m, bool shut)
        {
            if (!Is(p.Kind))
                return false;
            var (x, y, z) = Axes(w);
            m.Frame(w.O[0] - w.Y[0] * p.Recess, w.O[1] - w.Y[1] * p.Recess, w.O[2] - w.Y[2] * p.Recess, x, y, z);
            if (ShapeOf(p) is not { } s)
            {
                Crate(m);
                return true;
            }
            var f = Foot(s);
            // (in the game, the part as the game draws it: its own shapes, Sean 2026-12-02; the page draws its boxes)
            if (DesignEngines.GameMesh is not null)
            {
                var drawn = false;
                m.Within(-f[0], -f[1], -f[2], [1, 0, 0], [0, 1, 0], [0, 0, 1], () => drawn = DesignEngines.DrawGame(m, p.Part));
                if (drawn)
                    return true;
            }
            if (s.Boxes.Count == 0) // (a part drawn by hidden boxes only: its bounds, so the piece is never dropped for want of a drawing)
                m.Box(s.Min[0] - f[0], s.Min[1] - f[1], s.Min[2] - f[2], s.Max[0] - f[0], s.Max[1] - f[1], s.Max[2] - f[2], PieceKinds.Gun);
            var n = 0;
            foreach (var b in s.Boxes)
            {
                if (++n > MaxBoxes)
                    break;
                m.Box(b.X0 - f[0], b.Y0 - f[1], b.Z0 - f[2], b.X1 - f[0], b.Y1 - f[1], b.Z1 - f[2], b.Colour);
            }
            return true;
        }

        /// <summary>Written only when set, so older pieces' files and hashes are unchanged.</summary>
        public override JsonObject Write(Piece p, JsonObject o)
        {
            if (Is(p.Kind) && p.Part.Length > 0)
                o["part"] = p.Part;
            return o;
        }

        public override Piece Read(JsonObject o, Piece p)
        {
            if (Is(p.Kind) && (string?)o["part"] is { Length: > 0 and <= MaxPart } part)
                p.Part = part;
            return p;
        }

        /// <summary>The page's fields: the part named, whether the game knows it, its sizes and mass.</summary>
        public override string SceneJson(ShipDesign d, Piece p, DesignScene.Place w)
        {
            if (!Is(p.Kind))
                return "";
            var sb = new StringBuilder();
            sb.Append(",\"part\":").Append(DesignScene.Q(p.Part));
            if (ShapeOf(p) is { } s)
                sb.Append(",\"partKnown\":true,\"partSize\":[").Append(ShipDesign.S(s.Max[0] - s.Min[0])).Append(',').Append(ShipDesign.S(s.Max[1] - s.Min[1])).Append(',')
                  .Append(ShipDesign.S(s.Max[2] - s.Min[2])).Append("],\"partKg\":").Append(ShipDesign.S(s.Kg));
            else
                sb.Append(",\"partKnown\":false");
            return sb.ToString();
        }

        /// <summary>The checks: a catalogue part piece with no part, or one the game doesn't know (it would be built as nothing).</summary>
        public override void Check(ShipDesign d, DesignScene.Check c)
        {
            foreach (var p in d.Pieces)
            {
                if (!Is(p.Kind))
                    continue;
                if (p.Part.Length == 0)
                    c.Issues.Add(new("warn", "A catalogue part piece has no part picked: it is left out of the ship", $"piece:{p.Id}"));
                else if (Shapes is { } shapes && shapes(p.Part) is null)
                    c.Issues.Add(new("warn", $"The game has no part \"{p.Part}\": the piece is left out of the ship", $"piece:{p.Id}"));
            }
        }

        /// <summary>The page's setPiece field "part"; an error text, or empty.</summary>
        public override string Set(ShipDesign d, Piece p, JsonObject o)
        {
            if ((string?)o["part"] is not { } part || DesignRealParts.Is(p.Kind))
                return ""; // (a piece built as a game part picks its size by "part": DesignRealParts.Set)
            if (!Is(p.Kind))
                return "only a catalogue part piece takes a part";
            part = part.Trim();
            if (part.Length > MaxPart)
                return "that part's key is too long";
            if (part.Length > 0 && Shapes is { } shapes && shapes(part) is null)
                return $"the game has no part \"{part}\"";
            p.Part = part;
            return "";
        }
    }
}
