using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Design parts, the catalogue part piece (Sean, 2026-12-01: every extraction piece is a loose part AND placeable in the Ship Designer):
/// a piece of kind <see cref="DesignCatalogue.Kind"/> names any part the game knows by its key (<see cref="Piece.Part"/>: a part file's name,
/// a pressed part's sized key, an extrusion's...). Its element is not a design part: <see cref="BuildSteps"/> adds the real part
/// (<see cref="Element.Real"/>) at the element's place, welded to the hull band it stands on by its socket that faces the skin
/// (<see cref="Element.RealSocket"/>, a plain structure socket where it has one), so it works, saves, recycles and goes over the wire as the same part does loose. Its element's boxes
/// is the part's bounds (for its place among the elements and the welds only: the part collides as itself).
/// <para>
/// Its turn is the designer's (<see cref="DesignCatalogue.Axes"/>: the nearest of the 24 square turns) and its origin stands so its
/// footprint's middle and lowest face are on the piece's foot (<see cref="DesignCatalogue.Foot"/>), as the designer draws it. A part the
/// game doesn't know, a design's own part, or one with no socket is left out of the ship with a log line (the piece is then structure).
/// The designer's drawing comes from <see cref="InstallCatalogue"/>, which hands the library this game's parts' boxes.
/// </para>
/// </summary>
public static partial class DesignParts
{
    /// <summary>This file's kind: the catalogue part piece.</summary>
    private static void RegisterCatalogue(KindTable k)
    {
        InstallCatalogue();
        k.Piece(DesignCatalogue.Kind, CataloguePiece);
    }

    /// <summary>A catalogue part piece's element: the real part's key, turn, origin and the socket it is welded by.</summary>
    private static void CataloguePiece(in PieceAt a)
    {
        var e = a.E;
        var key = a.P.Part;
        if (key.Length == 0)
        {
            Console.WriteLine($"[design] the {a.P.Kind} {e.Id} has no part picked: it is made as structure");
            return;
        }
        if (IsName(key) || BakedParts.IsName(key) || ConstructParts.Find(key) is not { } t)
        {
            Console.WriteLine($"[design] REFUSED the {a.P.Kind} {e.Id}: the game has no part \"{key}\" to build it as (or it is a design's own); it is made as structure");
            return;
        }
        var (_, ya, za) = DesignCatalogue.Axes(a.W);
        if (!AsReal(e, t, key, V(ya), V(za), a.O, a.P.Kind))
            return;
        if (a.P.Size is < 0.99 or > 1.01)
            Console.WriteLine($"[design] the {a.P.Kind} {e.Id} is set to size {a.P.Size:0.##}: \"{key}\" is built at its own size");
    }

    /// <summary>
    /// Makes element <paramref name="e"/> the game's part <paramref name="t"/> (key <paramref name="key"/>): turned so its +Y is nearest
    /// <paramref name="up"/> and its +Z nearest <paramref name="ahead"/> (a square turn), its footprint's middle and lowest face on
    /// <paramref name="foot"/>, welded by its plain structure socket that faces down most (into the skin or the floor), its one box its
    /// bounds. False (logged; the element stays as it was) when the part has no socket to weld it by. The catalogue part piece's and every
    /// table kind's (DesignParts.Real.cs) way to a real part. A skin kind that stands another way up names the socket's way in
    /// (<paramref name="into"/>: the socket facing most along it welds; default <c>-up</c>) and its point on the skin (<paramref name="footAt"/>,
    /// part frame; default the footprint's middle and lowest face).
    /// </summary>
    private static bool AsReal(Element e, ConstructPartDef t, string key, Vector3 up, Vector3 ahead, Vector3 foot, string kind, Vector3? into = null, Vector3? footAt = null)
    {
        var inward = into ?? -up;
        e.Rot = Facing(ahead, up);
        var q = Rot24.Quat(e.Rot);
        // Welded by its plain structure socket that faces into the skin most (never a joint's leaf, a die, bay, tier or module socket,
        // whose links machines read as what is fitted there; merge review 2026-12-01), else by any socket.
        var sock = -1;
        var best = float.MaxValue;
        for (var pass = 0; pass < 2 && sock < 0; pass++)
            for (var s = 0; s < t.Sockets.Length; s++)
            {
                if (pass == 0 && (t.Sockets[s].Kind != SocketKind.Struct || s == t.LeafIndex))
                    continue;
                var d = -Vector3.Dot(Vector3.Transform(ConstructParts.DirVector(t.Sockets[s].Dir), q), inward);
                if (d < best)
                    (sock, best) = (s, d);
            }
        if (sock >= 0 && (t.Sockets[sock].Kind != SocketKind.Struct || sock == t.LeafIndex))
            Console.WriteLine($"[design] the {kind} {e.Id}: \"{key}\" has no plain socket; it is welded by its \"{t.Sockets[sock].Name}\" socket");
        if (sock < 0)
        {
            Console.WriteLine($"[design] REFUSED the {kind} {e.Id}: \"{key}\" has no socket to weld it to the hull by; it is made as structure");
            return false;
        }
        var at = foot - Vector3.Transform(footAt ?? new Vector3((t.BoundsMin.X + t.BoundsMax.X) * 0.5f, t.BoundsMin.Y, (t.BoundsMin.Z + t.BoundsMax.Z) * 0.5f), q);
        // One box, its bounds: its place among the elements and the welds only (each element box counts against MaxHulls, and the
        // real part collides as itself; merge review 2026-12-01: a big machine's hundreds of boxes would push rooms' floors past the cap).
        var bmid = at + Vector3.Transform((t.BoundsMin + t.BoundsMax) * 0.5f, q);
        var bhalf = Rot24.ApplyHalf(e.Rot, (t.BoundsMax - t.BoundsMin) * 0.5f);
        e.Boxes = [new ElementBox(bmid - bhalf, bmid + bhalf)];
        (e.BoxMin, e.BoxMax) = (bmid - bhalf, bmid + bhalf);
        e.Hulls = []; // (the real part collides as itself)
        e.Points = null;
        e.Runs = null;
        e.Mesh = null; // (and draws as itself)
        e.Kg = t.Mass;
        (e.Real, e.RealSocket, e.StoreAt) = (key, sock, at);
        return true;
    }

    /// <summary>
    /// Hands the Ship Designer library this game's parts by key (<see cref="DesignCatalogue.Shapes"/>): each part's visible boxes, colours,
    /// bounds and mass, kept by key (at most <see cref="MaxCatalogueShapes"/>; the oldest half dropped past it). Once a process; idempotent.
    /// </summary>
    public static void InstallCatalogue()
    {
        DesignEngines.GameMesh ??= GameMeshOf;
        DesignReactors.Shapes ??= ReactorShape; // (a Ship reactor's design, built: DesignParts.Reactor.cs) // (the game's own shapes for every real part the designer draws: DesignParts.Engines.cs)
        if (DesignCatalogue.Shapes != null)
            return;
        DesignCatalogue.Shapes = CatalogueShape;
    }

    private const int MaxCatalogueShapes = 512;
    private static readonly Dictionary<string, DesignCatalogue.Shape?> CatalogueShapes = new(StringComparer.Ordinal);

    private static DesignCatalogue.Shape? CatalogueShape(string key)
    {
        lock (CatalogueShapes)
            if (CatalogueShapes.TryGetValue(key, out var have))
                return have;
        DesignCatalogue.Shape? made = null;
        if (key.Length is > 0 and <= DesignCatalogue.MaxPart && !IsName(key) && !BakedParts.IsName(key) && ConstructParts.Find(key) is { } t)
        {
            made = new DesignCatalogue.Shape { Name = t.Name, Kg = t.Mass };
            made.Min = [t.BoundsMin.X, t.BoundsMin.Y, t.BoundsMin.Z];
            made.Max = [t.BoundsMax.X, t.BoundsMax.Y, t.BoundsMax.Z];
            foreach (var b in t.Boxes)
            {
                if (b.Hidden)
                    continue;
                var (lo, hi) = (b.Center - b.Half, b.Center + b.Half);
                var c = b.Color;
                made.Boxes.Add((lo.X, lo.Y, lo.Z, hi.X, hi.Y, hi.Z, DesignCatalogue.Hex(c.X, c.Y, c.Z)));
                if (made.Boxes.Count >= DesignCatalogue.MaxBoxes)
                    break;
            }
        }
        lock (CatalogueShapes)
        {
            if (CatalogueShapes.Count >= MaxCatalogueShapes)
                CatalogueShapes.Clear();
            CatalogueShapes[key] = made;
        }
        return made;
    }

    public sealed partial class Element
    {
        /// <summary>A catalogue part piece's (DesignParts.Catalogue.cs): the game part's key it is built as, in place of a design part ("": a design part). Its origin is <see cref="StoreAt"/>.</summary>
        public string Real = "";

        /// <summary>The real part's socket its welds name.</summary>
        public int RealSocket;

        /// <summary>The real part's setting as built (a seat's Station: DesignParts.Real.cs), or -1 for its part's default.</summary>
        public int RealSetting = -1;
    }
}
