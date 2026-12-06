using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The ship reactor piece (Sean, 2026-12-03: "One Reactor piece in the Ship Designer takes any saved or ready reactor design (any layout);
/// its size comes from the design"). It replaces the fixed Reactor S, M and L stand-ins, which are read as this piece taking the ready
/// design "Turbine Stack S", "M" or "L" (<see cref="Migrate"/>). The design it takes is named in <see cref="Piece.Module"/> (empty: the
/// first ready one, <see cref="Default"/>); a player's own Reactor Designer design also carries its blueprint's text in
/// <see cref="Piece.ModuleDesign"/>, so it travels with the ship to the host, as a module socket's weapon design does.
/// <para>
/// It is room furniture (it stands on its room's floor, as the stand-ins did), but its footprint, height, mass and drawing are the design's
/// own: the game builds the design (the Reactor Designer's blueprint, less its deck) and hands its parts' places here through
/// <see cref="Shapes"/>, set once at start-up. The web page has no reactor kit and draws the old stand-in in its place. In the game it is
/// built as the design's own parts, welded as the design welds them, its stacks welded to the floor's band, its steam pipes laid, its wing
/// radiators on (DesignParts.Reactor.cs). Its frame: the design's own, square to the ship (a lying stack runs from its back along the
/// piece's facing), turned by quarter turns only.
/// </para>
/// </summary>
public static class DesignReactors
{
    public const string Kind = "Ship reactor";

    /// <summary>The ready design a piece with none named takes (the Reactor Designer's first start).</summary>
    public const string Default = "Turbine Stack S";

    /// <summary>A reactor design as the designer draws it: its parts in the design's frame (metres), its bounds, mass and rating.</summary>
    public sealed class Shape
    {
        public readonly List<(string Part, double[] At, double[] X, double[] Y, double[] Z)> Parts = [];
        public double[] Min = [0, 0, 0], Max = [0, 0, 0];
        public double Kg, Mw;
        public int Stacks;
        /// <summary>Why it can't be built ("" when it can): the piece is then drawn as the stand-in and made as structure.</summary>
        public string Refused = "";
    }

    /// <summary>A design's shape by its name and, for a player's own, its text (null: no game, as in the web page). Set once by the game.</summary>
    public static Func<string, string, Shape?>? Shapes;

    public static bool Is(string kind) => kind == Kind;

    /// <summary>The design a piece takes, by name.</summary>
    public static string NameOf(Piece p) => p.Module.Length > 0 ? p.Module : Default;

    public static Shape? ShapeOf(Piece p) => Is(p.Kind) ? Shapes?.Invoke(NameOf(p), p.ModuleDesign) is { Refused.Length: 0 } s ? s : null : null;

    /// <summary>Its point on the floor in the design's frame: its footprint's middle, its lowest face.</summary>
    public static double[] Foot(Shape s) => [(s.Min[0] + s.Max[0]) * 0.5, s.Min[1], (s.Min[2] + s.Max[2]) * 0.5];

    /// <summary>Its half width (X), half depth (Z) and height, for placing it in its room; null when there is no game or the design isn't built.</summary>
    public static (double Hx, double Hz, double H)? Half(Piece p) =>
        ShapeOf(p) is { } s ? ((s.Max[0] - s.Min[0]) * 0.5, (s.Max[2] - s.Min[2]) * 0.5, s.Max[1] - s.Min[1]) : null;

    /// <summary>Its mass, kg: its parts' (0: unknown).</summary>
    public static double Kg(Piece p) => ShapeOf(p)?.Kg ?? 0;

    /// <summary>A retired stand-in (Reactor S, M or L) read as this piece taking the ready design of its size, at size 1.</summary>
    public static void Migrate(Piece p)
    {
        if (p.Kind is not ("Reactor S" or "Reactor M" or "Reactor L"))
            return;
        (p.Module, p.ModuleDesign) = ($"Turbine Stack {p.Kind[^1]}", "");
        (p.Kind, p.Size) = (Kind, 1);
    }

    /// <summary>The page's setPiece fields "module" and "moduleDesign" for a reactor; an error text, or empty.</summary>
    public static string Set(Piece p, JsonObject o)
    {
        if ((string?)o["module"] is not { } name || !Is(p.Kind))
            return "";
        if (name.Length > Piece.MaxModuleName)
            return "that reactor design's name is too long";
        var text = (string?)o["moduleDesign"] ?? "";
        if (text.Length > Piece.MaxModuleDesign)
            return "that reactor design is too big to carry in a ship";
        if (Shapes?.Invoke(name.Length > 0 ? name : Default, text) is { Refused.Length: > 0 } bad)
            return $"{(name.Length > 0 ? name : Default)} can't be built: {bad.Refused}";
        (p.Module, p.ModuleDesign) = (name, name.Length > 0 ? text : "");
        return "";
    }

    /// <summary>What this module does in every piece's life: saving, reading, drawing, the page's fields, keys and checks (<see cref="PieceFamily"/>).</summary>
    internal sealed class Family : PieceFamily
    {
        public override bool DrawsGameParts => true;

        /// <summary>Draws a reactor piece as its design's parts (the stand-in when there is no game); false for the other kinds.</summary>
        public override bool Draw(ShipDesign d, Piece p, DesignScene.Place w, DesignMesh m, bool shut)
        {
            if (!Is(p.Kind))
                return false;
            var (x, y, z) = DesignCatalogue.Axes(w);
            m.Frame(w.O[0] - w.Y[0] * p.Recess, w.O[1] - w.Y[1] * p.Recess, w.O[2] - w.Y[2] * p.Recess, x, y, z);
            if (ShapeOf(p) is not { } s)
            {
                DesignFurnishings.StandIn(m);
                return true;
            }
            var f = Foot(s);
            foreach (var (part, at, px, py, pz) in s.Parts)
            {
                var drawn = false;
                if (DesignEngines.GameMesh is not null)
                    m.Within(at[0] - f[0], at[1] - f[1], at[2] - f[2], px, py, pz, () => drawn = DesignEngines.DrawGame(m, part));
                if (!drawn && DesignCatalogue.Shapes?.Invoke(part) is { } ps)
                    m.Within(at[0] - f[0], at[1] - f[1], at[2] - f[2], px, py, pz, () =>
                    {
                        foreach (var b in ps.Boxes)
                            m.Box(b.X0, b.Y0, b.Z0, b.X1, b.Y1, b.Z1, b.Colour);
                    });
            }
            return true;
        }
    }
}
