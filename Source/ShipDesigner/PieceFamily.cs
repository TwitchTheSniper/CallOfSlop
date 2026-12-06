using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// One family of pieces (hangar pieces, seats, light bars, engines...) and what it adds to every piece's life: the fields it saves and
/// reads, how it draws, what it tells the page, what its mesh key holds and what it checks (the wall-mounted fittings plan, phase 1).
/// Each module that owns pieces has its own nested <c>Family</c> class, listed once in <see cref="PieceFamilies.All"/>: the design,
/// the scene and the checks ask the families, and a new family adds no line to ShipDesign.cs or DesignScene.cs.
/// <para>
/// Every hook is called for every piece, so each answers only for its own kinds and leaves others' alone (an empty string, false, the
/// JSON as it came). A family can also be an aspect any piece has (<see cref="DesignRecess"/>: a recess; <see cref="DesignShrouds"/>: an
/// engine's shroud).
/// </para>
/// </summary>
public abstract class PieceFamily
{
    /// <summary>
    /// Its pieces are drawn as the game's own parts (<see cref="DesignRealParts"/>, <see cref="DesignReactors"/>): its drawing comes
    /// before any other family's that also knows the kind (a floodlight is a fitting, aimed and coloured, and a real part, drawn as it).
    /// </summary>
    public virtual bool DrawsGameParts => false;

    /// <summary>Adds the family's fields to a piece's JSON (only when they are its own, so other pieces' text and hashes stay as they were).</summary>
    public virtual JsonObject Write(Piece p, JsonObject o) => o;

    /// <summary>Reads the family's fields onto a piece.</summary>
    public virtual Piece Read(JsonObject o, Piece p) => p;

    /// <summary>Where the piece stands when it isn't on the skin at its own point (a seat on its room's floor, a room's light bar on
    /// its wall, a hangar fitting in its bay); null to leave it to <see cref="DesignScene.Where"/>.</summary>
    public virtual DesignScene.Place? PlaceOf(ShipDesign d, Piece p) => null;

    /// <summary>Sets up a piece just made (its family's own defaults, worked out from where it is).</summary>
    public virtual void Init(ShipDesign d, Piece p)
    {
    }

    /// <summary>Sets the family's fields from the page's setPiece op; an error text, or "".</summary>
    public virtual string Set(ShipDesign d, Piece p, JsonObject o) => "";

    /// <summary>The family's new-piece settings for the page (its name there and its fields), or null.</summary>
    public virtual (string Name, JsonObject Fields)? Defaults => null;

    /// <summary>Draws the piece in its own frame at <paramref name="w"/> (the mesh's frame set by the caller where the family needs it); false when it isn't the family's.</summary>
    public virtual bool Draw(ShipDesign d, Piece p, DesignScene.Place w, DesignMesh m, bool shut) => false;

    /// <summary>The page's fields for the piece (a leading comma each), or "".</summary>
    public virtual string SceneJson(ShipDesign d, Piece p, DesignScene.Place w) => "";

    /// <summary>What the piece's mesh reads besides its own JSON (its neighbours, its room), for its cache key; "" for nothing.</summary>
    public virtual string Key(ShipDesign d, Piece p) => "";

    /// <summary>The family's checks over the whole design.</summary>
    public virtual void Check(ShipDesign d, DesignScene.Check c)
    {
    }

    /// <summary>The family's checks of one piece, as the piece checks run (before its sockets and rooms are checked).</summary>
    public virtual void CheckPiece(ShipDesign d, Piece p, DesignScene.Check c)
    {
    }
}

/// <summary>Every piece family, in the order their fields are saved (the order the old nested Write chain had: a design's text and hash stay as they were).</summary>
public static class PieceFamilies
{
    public static readonly PieceFamily[] All =
    [
        new DesignHangar.Family(),
        new DesignFittings.Family(),
        new DesignSeats.Family(),
        new DesignRamp.Family(),
        new DesignLightBars.Family(),
        new DesignRecess.Family(),
        new DesignArmour.Family(),
        new DesignWindowPieces.Family(),
        new DesignSwitchPieces.Family(),
        new DesignCatalogue.Family(),
        new Fittings.Family(),
        new DesignRealParts.Family(),
        new DesignEngines.Family(),
        new DesignShrouds.Family(),
        new DesignReactors.Family(),
        new PieceWeapons.Family(),
        new DesignFurnishings.Family(),
        new DesignVehicles.Family(),
    ];

    /// <summary>The families in the order they are asked to draw a piece: the game's parts first (<see cref="PieceFamily.DrawsGameParts"/>).</summary>
    private static readonly PieceFamily[] Drawers = [.. All.Where(f => f.DrawsGameParts), .. All.Where(f => !f.DrawsGameParts)];

    public static JsonObject Write(Piece p, JsonObject o)
    {
        foreach (var f in All)
            o = f.Write(p, o);
        return o;
    }

    /// <summary>Where a piece stands: its family's own place for it, or its point on the skin.</summary>
    public static DesignScene.Place PlaceOf(ShipDesign d, HullBody h, Piece p)
    {
        foreach (var f in All)
            if (f.PlaceOf(d, p) is { } w)
                return w;
        return DesignScene.Where(h, p);
    }

    /// <summary>Sets up a piece just made, by every family.</summary>
    public static void Init(ShipDesign d, Piece p)
    {
        foreach (var f in All)
            f.Init(d, p);
    }

    /// <summary>Sets each family's fields from the page's setPiece op: the first error, or "".</summary>
    public static string Set(ShipDesign d, Piece p, JsonObject o)
    {
        foreach (var f in All)
            if (f.Set(d, p, o) is { Length: > 0 } why)
                return why;
        return "";
    }

    /// <summary>Each family's new-piece settings, by its name on the page.</summary>
    public static void Defaults(JsonObject into)
    {
        foreach (var f in All)
            if (f.Defaults is { } df)
                into[df.Name] = df.Fields;
    }

    public static Piece Read(JsonObject o, Piece p)
    {
        foreach (var f in All)
            p = f.Read(o, p);
        return p;
    }

    /// <summary>Draws the piece by the family that owns it; false when none does (the kind's own drawing, <see cref="PieceKind.Draw"/>).</summary>
    public static bool Draw(ShipDesign d, Piece p, DesignScene.Place w, DesignMesh m, bool shut)
    {
        foreach (var f in Drawers)
            if (f.Draw(d, p, w, m, shut))
                return true;
        return false;
    }

    public static string SceneJson(ShipDesign d, Piece p, DesignScene.Place w) => string.Concat(All.Select(f => f.SceneJson(d, p, w)));

    public static string Key(ShipDesign d, Piece p) => string.Concat(All.Select(f => f.Key(d, p)));

    public static void Check(ShipDesign d, DesignScene.Check c)
    {
        foreach (var f in All)
            f.Check(d, c);
    }

    public static void CheckPiece(ShipDesign d, Piece p, DesignScene.Check c)
    {
        foreach (var f in All)
            f.CheckPiece(d, p, c);
    }
}
