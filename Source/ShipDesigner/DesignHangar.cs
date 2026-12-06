using System.Text;
using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// Hangars (Karl, 2026-11-26): a hangar bay (S, M, L, sized from the game's Hangar Bay parts in Constructs/Parts/Systems/Launch) is an
/// internal volume behind a hangar door cut through the skin, the door from 5x3 m up to 48x32 m, sliding on a piston or hinged; inside
/// it, a docking arm and a docking cradle, each data-linked to its bay and the bay's door; and the lift platform and ramp deck, sized
/// sockets that cut the skin (a lift rises through the belly, a ramp deck hinges down).
/// All the pieces' own geometry, checks, JSON and page fields are here, so the rest of the designer only calls in.
/// </summary>
public static class DesignHangar
{
    /// <summary>A bay's volume (across, tall, deep) and its door's default, from the parts: the Hangar Bay's dock side 20 m (craft to
    /// 6 t, door Medium 5x3), the Medium's 40 m (30 t, door Large 20x12), the Large's 96 m (300 t, door Capital 48x32).</summary>
    public sealed record BaySize(string Name, double W, double H, double D, double DoorW, double DoorH, string Part);

    public static readonly BaySize[] Bays =
    [
        new("Hangar bay S", 20, 8, 20, 5, 3, "Hangar Bay"),
        new("Hangar bay M", 40, 16, 40, 20, 12, "Hangar Bay Medium"),
        new("Hangar bay L", 96, 38, 96, 48, 32, "Hangar Bay Large"),
    ];

    public const double DoorMinW = 5, DoorMaxW = 48, DoorMinH = 3, DoorMaxH = 32;
    /// <summary>A bay's own volume (Karl, 2026-11-27: "hangar size doesn't change anything"): S, M and L are where a new bay starts; its
    /// width, height and depth are then its own, from a 5 m shed to the Large's 96 m.</summary>
    public const double BayMinW = 5, BayMaxW = 96, BayMinH = 3, BayMaxH = 48, BayMinD = 5, BayMaxD = 96;
    public const double DeckMin = 2, DeckMax = 48, TravelMin = 0.5, TravelMax = 30;
    /// <summary>A bay door's kinds (Karl, 2026-11-27): Rolling runs out along the outside of the hull on rails twice the opening's length
    /// (half the door's run, half where it parks); Shutter is a sectional garage door of slats in the well that run on tracks to a side
    /// and on along the bay's ceiling there, all to the side it is set to or split in the middle to both, with no drum (Karl, 2026-11-27, in
    /// place of an iris); Side shutter is a side-sliding sectional door, a chain of hinged panels that runs to the side and turns the corner
    /// down into the ship along that side of the bay, one set or two (one into each side) (Karl, 2026-11-27); Sliding runs aside
    /// inside the well on a piston; Hinged swings out on motor hinges.</summary>
    public static readonly string[] DoorTypes = ["Rolling", "Shutter", "Side shutter", "Sliding", "Hinged"];
    public const string DefDoor = "Rolling";
    /// <summary>A shutter's sides (in the bay's frame: Fore +z, Aft -z, Right +x, Left -x): the one its roller is at, or, split onto two
    /// rollers, the axis it splits across. Its slats, each roller's, 1 to <see cref="ShutterMaxSlats"/>.</summary>
    public static readonly string[] ShutterSides = ["Fore", "Aft", "Left", "Right"];
    public const int ShutterMaxSlats = 8;

    /// <summary>A bay's floor (Karl, 2026-11-27): Fixed, or Lift-out, a platform the craft stands on that is pushed out through the mouth
    /// by the bay's depth (up out of a roof bay, down out of a belly bay, sideways out of a side bay). Drawn as leaf <see cref="FloorLeaf"/>.</summary>
    public static readonly string[] Floors = ["Fixed", "Lift-out"];
    public const int FloorLeaf = 64; // (past a shutter's slats, 0 to 15)
    public static bool LiftsOut(Piece p) => IsBay(p.Kind) && p.BayFloor == "Lift-out";

    /// <summary>A door type from text, the default when it is none of them.</summary>
    public static string DoorType(string? s) => s is not null && Array.IndexOf(DoorTypes, s) >= 0 ? s : DefDoor;

    public static BaySize? Bay(string kind) => Array.Find(Bays, b => b.Name == kind);

    /// <summary>A bay piece's own size (its volume and door as set on it), or null for other pieces. Everything that draws, checks or
    /// builds a bay reads this, never the kind's starting size.
    /// With Match door on (Karl, 2026-11-27) its width and height are its door opening's, so the bay is a straight tunnel the door's size.</summary>
    public static BaySize? Of(Piece p) => Bay(p.Kind) is not { } b ? null : !p.BayMatch
        ? b with { W = p.BayW, H = p.BayH, D = p.BayD, DoorW = p.BayDoorW, DoorH = p.BayDoorH }
        : p.BayFlat // (a roof or belly bay's door height runs along its depth: that is what matches it; its height is its own)
        ? b with { W = Math.Max(BayMinW, p.BayDoorW * p.Hole), H = p.BayH, D = Math.Max(BayMinD, p.BayDoorH * p.Hole), DoorW = p.BayDoorW, DoorH = p.BayDoorH }
        : b with { W = Math.Max(BayMinW, p.BayDoorW * p.Hole), H = p.BayOnFloor && p.Room != 0 ? p.BayH : Math.Max(BayMinH, p.BayDoorH * p.Hole), D = p.BayD, DoorW = p.BayDoorW, DoorH = p.BayDoorH };

    /// <summary>The bay's side its door's height runs along: its depth in a roof or a belly, its height in a side.</summary>
    public static double DoorSide(Piece p) => p.BayFlat ? p.BayD : p.BayH;

    /// <summary>Whether a bay is in a roof or a belly (<see cref="Piece.BayFlat"/>), from where it is.</summary>
    private static bool Flat(ShipDesign d, Piece p) => d.Hull(p.Hull) is { } h && Vertical(DesignScene.Where(h, p)) == 1;
    public static bool IsBay(string kind) => Bay(kind) is not null;
    public static bool IsFitting(string kind) => kind is "Docking arm" or "Docking cradle";
    public static bool IsDeck(string kind) => kind is "Lift platform" or "Ramp deck";

    /// <summary>The kinds, appended to PieceKinds.All. Their meshes are drawn by <see cref="Draw"/> from the piece's own sizes.</summary>
    public static readonly PieceKind[] Kinds =
    [
        new("Hangar bay S", "Hangar", "skin", "hangar", "nothing (it is its own room)", "A 20 m hangar bay for craft up to 6 t (the Hangar Bay), behind a hangar door cut through the skin.", _ => { }),
        new("Hangar bay M", "Hangar", "skin", "hangar", "nothing (it is its own room)", "A 40 m hangar bay for craft up to 30 t (the Hangar Bay Medium), behind a hangar door.", _ => { }),
        new("Hangar bay L", "Hangar", "skin", "hangar", "nothing (it is its own room)", "A 96 m hangar bay for craft up to 300 t (the Hangar Bay Large), behind a hangar door.", _ => { }),
        new("Docking arm", "Hangar", "skin", null, "", "A docking arm inside a hangar bay, linked to the bay and its door: it reaches out and holds a craft.", _ => { }),
        new("Docking cradle", "Hangar", "skin", null, "", "A docking point inside a hangar bay: a cradle a craft settles in, linked to the bay and its door.", _ => { }),
        new("Lift platform", "Hangar", "skin", "lift", "any room", "A lift platform that rises through the belly: width, length and travel are set on it. It cuts the skin.", _ => { }),
        new("Ramp deck", "Hangar", "skin", "rampdeck", "any room", "A ramp deck hinged at its aft edge, shown lowered by its travel. It cuts the skin.", _ => { }),
    ];

    /// <summary>A new piece's own sizes (and a fitting's link to the nearest bay).</summary>
    public static void Init(ShipDesign d, Piece p)
    {
        if (Bay(p.Kind) is { } b)
        {
            // A bay placed at another size starts that much bigger or smaller (its Size is then 1: the bay's own sizes are what count).
            var s = p.Size;
            (p.BayW, p.BayH, p.BayD) = (Math.Clamp(b.W * s, BayMinW, BayMaxW), Math.Clamp(b.H * s, BayMinH, BayMaxH), Math.Clamp(b.D * s, BayMinD, BayMaxD));
            p.BayFlat = Flat(d, p);
            (p.BayDoorW, p.BayDoorH) = (Math.Clamp(Math.Min(b.DoorW * s, p.BayW), DoorMinW, DoorMaxW), Math.Clamp(Math.Min(b.DoorH * s, DoorSide(p)), DoorMinH, DoorMaxH));
            p.Size = 1;
        }
        else if (p.Kind == "Lift platform")
            (p.W, p.L, p.Travel) = (5, 5, 3);
        else if (p.Kind == "Ramp deck")
            (p.W, p.L, p.Travel) = (5, 8, 2.5);
        else if (IsFitting(p.Kind) && d.Hull(p.Hull) is { } h)
        {
            var at = DesignScene.Where(h, p).O;
            p.Link = d.Pieces.Where(q => IsBay(q.Kind) && d.Hull(q.Hull) is not null)
                .OrderBy(q => Dist(at, DesignScene.Where(d.Hull(q.Hull)!, q).O)).FirstOrDefault()?.Id ?? 0;
        }
    }

    // ---- JSON

    // ---- where things are

    /// <summary>Which of a place's axes is nearest the world's up (0 X, 1 Y, 2 Z).</summary>
    private static int Vertical(DesignScene.Place w)
    {
        double ax = Math.Abs(w.X[1]), ay = Math.Abs(w.Y[1]), az = Math.Abs(w.Z[1]);
        return ay >= ax && ay >= az ? 1 : ax >= az ? 0 : 2;
    }

    /// <summary>A bay's volume along its frame's X, Y (inward) and Z: its height goes up, its depth in from the door.</summary>
    public static (double X, double Y, double Z) Extent(BaySize b, DesignScene.Place w) => Vertical(w) switch
    {
        1 => (b.W, b.H, b.D),
        0 => (b.H, b.D, b.W),
        _ => (b.W, b.D, b.H),
    };

    /// <summary>A bay door's size along its frame's X and Z.</summary>
    public static (double X, double Z) DoorExtent(Piece p, DesignScene.Place w) => Vertical(w) == 0 ? (p.BayDoorH, p.BayDoorW) : (p.BayDoorW, p.BayDoorH);

    /// <summary>The hole a sized socket cuts, in the units the hole code scales by Size x Hole; null for other pieces.</summary>
    public static (double Hx, double Hz, bool Round)? OpeningOf(Piece p, DesignScene.Place w)
    {
        if (p.Kind == DesignRamp.Kind)
            return DesignRamp.OpeningOf(p);
        if (IsBay(p.Kind))
        {
            var (ex, ez) = DoorExtent(p, w);
            return (ex / 2 / p.Size, ez / 2 / p.Size, false);
        }
        if (IsDeck(p.Kind))
            return (p.W / 2 / p.Size, p.L / 2 / p.Size, false);
        if (DesignWindowPieces.Is(p))
        {
            var (hx, hz) = DesignWindowPieces.Extent(p); // (the box round its glass as shaped)
            return (hx, hz, false);
        }
        return null;
    }

    /// <summary>A fitting's place inside its linked bay: on the bay's floor (for a belly or roof bay, its back wall), Along and Across
    /// it, its Y up off the floor and its Z into the bay. Null when unlinked (it then sits on the skin where it was dropped).</summary>
    public static DesignScene.Place? PlaceOf(ShipDesign d, Piece p)
    {
        if (!IsFitting(p.Kind) || d.PieceById(p.Link) is not { } bay || Of(bay) is not { } b || d.Hull(bay.Hull) is not { } h)
            return null;
        var w = DesignScene.Where(h, bay);
        var (ex, ey, ez) = Extent(b, w);
        double[] c = Add(w.O, w.Y, -ey / 2 - bay.Recess);
        double[] up, into, side;
        double ext, extSide, extInto;
        var v = Vertical(w);
        if (v == 1)
        {
            (up, into, side) = (w.Y, w.Z, w.X);
            (ext, extInto, extSide) = (ey, ez, ex);
        }
        else
        {
            var a = v == 0 ? w.X : w.Z;
            up = a[1] >= 0 ? a : Neg(a);
            into = Neg(w.Y);
            side = v == 0 ? w.Z : w.X;
            (ext, extInto, extSide) = (v == 0 ? ex : ez, ey, v == 0 ? ez : ex);
        }
        var o = Add(Add(Add(c, up, -ext / 2), into, p.Along * extInto), side, p.Across * extSide);
        var x = Cross(up, into);
        return new DesignScene.Place(o, x, up, into);
    }

    // ---- a bay on its room's floor

    /// <summary>
    /// Sets the height of every bay linked to a room with its floor on that room's (Karl, 2026-11-27): a roof bay runs down from its door
    /// to the room's floor; a side bay, centred on its door, grows until its floor is level with the room's. A belly bay's floor is its door,
    /// so it is left as it is. Run after every edit, so it follows the room and the bay as they move.
    /// </summary>
    public static void Fit(ShipDesign d)
    {
        foreach (var p in d.Pieces)
            if (IsBay(p.Kind))
                p.BayFlat = Flat(d, p);
        LinkRooms(d);
        if (d.Stacked)
            return;
        foreach (var p in d.Pieces)
        {
            if (!p.BayOnFloor || p.Room == 0 || !IsBay(p.Kind) || d.RoomById(p.Room) is not { } r || d.Hull(p.Hull) is not { } h)
                continue;
            var w = DesignScene.Where(h, p);
            var floor = d.DeckOf(r).Floor + DesignScene.FloorTop(r);
            var mouth = w.O[1] - w.Y[1] * p.Recess;
            double? hgt = Vertical(w) == 1 ? (w.Y[1] > 0 ? mouth - floor : null) : 2 * (mouth - floor);
            if (hgt is { } v && v > 0)
                p.BayH = Math.Clamp(Math.Round(v * 20) / 20, BayMinH, BayMaxH);
        }
    }


    /// <summary>
    /// Links every bay with no room (or whose room is gone) to the room nearest its volume, within <see cref="Tolerances.HangarRoomReach"/> (Karl,
    /// 2026-11-27: "hangars should be connected to a room"); one with none in reach stays unlinked and its check says so.
    /// </summary>
    private static void LinkRooms(ShipDesign d)
    {
        foreach (var p in d.Pieces)
        {
            if (!IsBay(p.Kind) || p.Room != 0 && d.RoomById(p.Room) is not null || Of(p) is not { } b || d.Hull(p.Hull) is not { } h)
                continue;
            p.Room = 0;
            var w = DesignScene.Where(h, p);
            var (ex, ey, ez) = Extent(b, w);
            var box = Box(w.O, w.X, w.Y, w.Z, ex, ey + p.Recess, ez);
            var best = Tolerances.HangarRoomReach + 1e-6;
            foreach (var r in d.Rooms)
            {
                var o = DesignScene.Outer(d, r);
                double gap = 0;
                for (var k = 0; k < 3; k++)
                    gap = Math.Max(gap, Math.Max(o[2 * k] - box[2 * k + 1], box[2 * k] - o[2 * k + 1]));
                if (gap < best)
                    (best, p.Room) = (gap, r.Id);
            }
        }
    }

    // ---- checks

    /// <summary>Checks a hangar piece; true when it was the whole check (a bay or a fitting), false when the usual socket check follows
    /// (the lift and the ramp deck are ways aboard like any socket).</summary>
    public static bool Check(ShipDesign d, Piece p, DesignScene.Check c, List<int> entries)
    {
        var h = d.Hull(p.Hull)!;
        var w = DesignScene.Where(h, p);
        if (Of(p) is { } b)
        {
            var ok = true;
            var (ex, ey, ez) = Extent(b, w);
            // The door against the bay's side it is in (a roof or belly bay's door height runs along its depth, a side bay's up its height).
            var (dx, dz) = DoorExtent(p, w);
            if (Math.Max(dx * p.Hole - ex, dz * p.Hole - ez) > 1e-6)
            {
                // The fix: the door taken down (in the half-metre steps the door's fields keep) to the side it is in, when it can be.
                double wMax = Math.Floor((Vertical(w) == 0 ? ez : ex) / p.Hole * 2 + 1e-9) / 2, hMax = Math.Floor((Vertical(w) == 0 ? ex : ez) / p.Hole * 2 + 1e-9) / 2;
                var fits = !p.BayMatch && wMax >= DoorMinW && hMax >= DoorMinH;
                c.Issues.Add(new("warn", $"{p.Kind}'s door ({p.BayDoorW:0.#} x {p.BayDoorH:0.#} m) is bigger than the bay's side it is in ({(Vertical(w) == 0 ? ez : ex):0.#} x {(Vertical(w) == 0 ? ex : ez):0.#} m): make the door smaller or the bay bigger", $"piece:{p.Id}",
                    fits ? DesignFixes.Op("setPiece", ("id", p.Id), ("bayDoorW", Math.Min(p.BayDoorW, wMax)), ("bayDoorH", Math.Min(p.BayDoorH, hMax))) : "", fits ? "Fit the door to the bay" : "",
                    Fit: ShipDesigner.Fit.Near(Math.Max(dx * p.Hole - ex, dz * p.Hole - ez), 0, "m too wide", true, w.O, Math.Max(dx, dz) * p.Hole / 2)));
            }
            if (p.BayDoorType == "Side shutter")
            {
                var run = (p.ShutterSide is "Fore" or "Aft" ? dz : dx) * p.Hole / (p.ShutterRollers == 2 ? 2 : 1);
                if (run + 1 > ey + 1e-6)
                    c.Issues.Add(new("warn", $"{p.Kind}'s side shutter runs {run + 1:0.#} m down its side, past the bay's {ey:0.#} m: split it in two or make the bay deeper", $"piece:{p.Id}",
                        Fit: ShipDesigner.Fit.Over(run + 1, ey, "m", true, [w.O, Add(w.O, w.Y, -ey)], 0.5)));
            }
            var back = Add(w.O, w.Y, -ey - p.Recess);
            var mid = Add(w.O, w.Y, -ey / 2 - p.Recess);
            if (h.Depth(back[0], back[1], back[2]) < 0 || h.Depth(mid[0], mid[1], mid[2]) < 0)
                c.Issues.Add(new("warn", $"{p.Kind} is {ey:0} m deep and runs out through the hull here: put it in a bigger body, or use a smaller bay", $"piece:{p.Id}",
                    Fit: ShipDesigner.Fit.Near(-Math.Min(h.Depth(back[0], back[1], back[2]), h.Depth(mid[0], mid[1], mid[2])), 0, "m out through the hull", true, back, 1)));
            // Rooms the bay's volume runs into.
            var box = Box(w.O, w.X, w.Y, w.Z, ex, ey + p.Recess, ez);
            foreach (var r in d.Rooms)
            {
                if (r.Id == p.Room)
                    continue; // (the room it opens into: it is meant to meet it)
                var o = DesignScene.Outer(d, r);
                if (o[0] < box[1] && o[1] > box[0] && o[2] < box[3] && o[3] > box[2] && o[4] < box[5] && o[5] > box[4])
                {
                    c.Issues.Add(new("warn", $"{p.Kind} runs into {DesignScene.Name(r)} on deck {r.Deck + 1}", $"piece:{p.Id}",
                        Fit: ShipDesigner.Fit.In(Math.Min(Math.Min(o[1], box[1]) - Math.Max(o[0], box[0]), Math.Min(o[5], box[5]) - Math.Max(o[4], box[4])), 0, "m of overlap", true,
                            [Math.Max(o[0], box[0]), Math.Min(o[1], box[1]), Math.Max(o[2], box[2]), Math.Min(o[3], box[3]), Math.Max(o[4], box[4]), Math.Min(o[5], box[5])])));
                    break;
                }
            }
            // Linked to a room as a socket (Karl, 2026-11-27): a way aboard into it, through a wide doorway (or a hole in its ceiling or
            // floor when the bay is over or under it), with its link line drawn from the bay's middle.
            if (p.Room == 0)
            {
                ok = false;
                c.Issues.Add(new("error", $"{p.Kind} isn't connected to a room: put one within {Tolerances.HangarRoomReach:0} m of it, or pick the room it opens into", $"piece:{p.Id}", Fit: ShipDesigner.Fit.Region(w.O, 1)));
            }
            else
            {
                if (d.RoomById(p.Room) is not { } lr)
                {
                    ok = false;
                    c.Issues.Add(new("error", $"{p.Kind}'s room is gone: pick another", $"piece:{p.Id}", DesignFixes.Op("setPiece", ("id", p.Id), ("room", 0)), "Link the nearest room"));
                }
                else
                {
                    entries.Add(lr.Id);
                    var kind = PieceKinds.Find(p.Kind)!;
                    double[]? sockQ = null;
                    if (DesignScene.SocketDoor(d, p, kind, lr, mid) is { } way)
                    {
                        c.Doors.Add(way);
                        sockQ = way;
                    }
                    c.Ways.Add(new("socket", lr.Id, 0, sockQ, mid, DesignScene.SocketArea(p, kind), Piece: p.Id)); // (its bay door to outside: DesignParts.Air.cs)
                    var lb = DesignScene.Outer(d, lr);
                    double[] q = [Math.Clamp(mid[0], lb[0], lb[1]), Math.Clamp(mid[1], lb[2], lb[3]), Math.Clamp(mid[2], lb[4], lb[5])];
                    c.Links.Add((mid, q, true, 0, false, w.Y, "hangar"));
                    if (p.BayOnFloor && !d.Stacked && Vertical(w) == 1 && w.Y[1] < 0)
                        c.Issues.Add(new("warn", $"{p.Kind} is in the belly: its floor is its door, so it can't sit on its room's floor", $"piece:{p.Id}"));
                }
            }
            if (d.Pieces.Count(q => IsFitting(q.Kind) && q.Link == p.Id) == 0)
                c.Issues.Add(new("warn", $"{p.Kind} has no docking arm or cradle: add one inside it", $"piece:{p.Id}"));
            c.PieceOk[p.Id] = ok;
            return true;
        }
        if (IsFitting(p.Kind))
        {
            var ok = true;
            // The fix for no bay or a bay that is gone: the nearest bay, as a fitting dropped in is linked (Defaults).
            DesignScene.Issue Unlinked(string level, string text)
            {
                var at = DesignScene.Where(h, p).O; // (where it was dropped, as Init links one)
                // (a bay with no arm or cradle yet before one that has: the nearest of those)
                var near = d.Pieces.Where(q => IsBay(q.Kind) && d.Hull(q.Hull) is not null)
                    .OrderBy(q => d.Pieces.Any(f => f != p && IsFitting(f.Kind) && f.Link == q.Id) ? 1 : 0).ThenBy(q => Dist(at, DesignScene.Where(d.Hull(q.Hull)!, q).O)).FirstOrDefault();
                return near is null ? new(level, text, $"piece:{p.Id}") : new(level, text, $"piece:{p.Id}", DesignFixes.Op("setPiece", ("id", p.Id), ("link", near.Id)), "Link the nearest bay");
            }
            if (p.Link == 0)
                c.Issues.Add(Unlinked("warn", $"{p.Kind} isn't linked to a hangar bay: link it to the bay it serves"));
            else if (d.PieceById(p.Link) is not { } bay || !IsBay(bay.Kind) || d.Hull(bay.Hull) is not { } bh)
            {
                ok = false;
                c.Issues.Add(Unlinked("error", $"{p.Kind}'s hangar bay is gone: link it to another"));
            }
            else if (PlaceOf(d, p) is { } fw)
            {
                var bw = DesignScene.Where(bh, bay);
                var bb = Of(bay)!;
                // A link line to the bay's door and one to the bay's middle (the data links, drawn like the sockets').
                var (_, ey, _) = Extent(bb, bw);
                c.Links.Add((fw.O, bw.O, true, 0, false, bw.Y, "hangar"));
                c.Links.Add((fw.O, Add(bw.O, bw.Y, -ey / 2 - bay.Recess), true, 0, false, bw.Y, "hangar"));
                var need = 7.0 * p.Size;
                if (need > Math.Min(bb.W, bb.D))
                    c.Issues.Add(new("warn", $"{p.Kind} ({need:0.#} m) is too big for {bay.Kind}: make it smaller", $"piece:{p.Id}",
                        Fit: ShipDesigner.Fit.Near(need, Math.Min(bb.W, bb.D), "m", true, fw.O, need / 2)));
            }
            c.PieceOk[p.Id] = ok;
            return true;
        }
        if (p.Kind == "Lift platform" && p.Surface == "skin" && w.Y[1] > -0.7)
            c.Issues.Add(new("warn", "Lift platform rises through the belly: put it on the underside", $"piece:{p.Id}"));
        if (p.Kind == "Ramp deck" && p.Travel > p.L)
            c.Issues.Add(new("warn", $"Ramp deck drops {p.Travel:0.#} m but is only {p.L:0.#} m long: make it longer or its travel shorter", $"piece:{p.Id}",
                Fit: ShipDesigner.Fit.Near(p.Travel, p.L, "m of travel", true, w.O, p.L / 2)));
        return false;
    }

    // ---- meshes

    private static void Ring(DesignMesh m, double hx, double hz, double band, double y0, double y1, string col)
    {
        m.Box(-hx - band, y0, -hz - band, hx + band, y1, -hz, col);
        m.Box(-hx - band, y0, hz, hx + band, y1, hz + band, col);
        m.Box(-hx - band, y0, -hz, -hx, y1, hz, col);
        m.Box(hx, y0, -hz, hx + band, y1, hz, col);
    }

    private static void DrawBay(DesignMesh m, Piece p, BaySize b, DesignScene.Place w, bool shut)
    {
        var (dx, dz) = DoorExtent(p, w);
        double hx = dx / 2 * p.Hole, hz = dz / 2 * p.Hole;
        var band = Math.Clamp(Math.Min(hx, hz) * 0.12, 0.25, 2.5);
        Ring(m, hx, hz, band, 0, 0.25, PieceKinds.Armour);
        Ring(m, hx + band, hz + band, 0.12, 0.25, 0.3, PieceKinds.Amber);
        // The door's well, from the skin to the bay's mouth.
        Ring(m, hx, hz, 0.08, -1.2, 0.02, PieceKinds.Gun);
        // The door, open: a rolling door run out along the hull on its rails, a shutter's slats rolled up onto its roller, a sliding door run
        // aside on its piston, a hinged one swung out 70 degrees on its lower (aft) edge (shut: over its hole).
        var th = ShutterThick(hx, hz);
        if (p.BayDoorType == "Rolling")
        {
            DrawRolling(m, p, hx, hz, band, th, shut);
            goto bay;
        }
        if (p.BayDoorType == "Shutter")
        {
            DrawShutter(m, Slats(p, hx, hz, th), shut);
            goto bay;
        }
        if (p.BayDoorType == "Side shutter")
        {
            DrawShutter(m, Panels(p, b, w), shut);
            goto bay;
        }
        if (p.BayDoorType == "Sliding")
        {
            var along = hz >= hx; // it slides along its long side
            var open = shut ? 0 : 1.2;
            double sx = along ? 0 : hx * open, sz = along ? hz * open : 0;
            m.Leaf(0, () =>
            {
                m.Box(-hx + sx, -1.0 - th, -hz + sz, hx + sx, -1.0, hz + sz, PieceKinds.Gun);
                m.Box(-hx * 0.9 + sx, -1.0 - th - 0.02, -0.06 + sz, hx * 0.9 + sx, -1.0 + 0.02, 0.06 + sz, PieceKinds.Amber);
            });
            // The piston: a cylinder and its rod, along the way it slides (shut, the game's: its cylinder beside the hole, where the door
            // runs to, never across the bay's mouth).
            var r = Math.Max(0.12, th * 0.6);
            if (shut)
            {
                if (along)
                    m.Box(-r, -1.0 - th - 2 * r, hz + 0.1, r, -1.0 - th, hz + 0.1 + hz * 2.2, PieceKinds.Pale);
                else
                    m.Box(hx + 0.1, -1.0 - th - 2 * r, -r, hx + 0.1 + hx * 2.2, -1.0 - th, r, PieceKinds.Pale);
            }
            else if (along)
            {
                m.Box(-r, -1.0 - th - 2 * r, -hz, r, -1.0 - th, hz, PieceKinds.Pale);
                m.Box(-r * 0.5, -1.0 - th - 1.5 * r, hz, r * 0.5, -1.0 - th - 0.5 * r, hz + hz * 1.2, PieceKinds.Amber);
            }
            else
            {
                m.Box(-hx, -1.0 - th - 2 * r, -r, hx, -1.0 - th, r, PieceKinds.Pale);
                m.Box(hx, -1.0 - th - 1.5 * r, -r * 0.5, hx + hx * 1.2, -1.0 - th - 0.5 * r, r * 0.5, PieceKinds.Amber);
            }
        }
        else
        {
            var a = shut ? 0 : 70 * Math.PI / 180;
            if (Vertical(w) == 0)
            {
                // On a side wall: hinged along its lower edge, the leaf swung out and down like a drawbridge.
                var s = w.X[1] >= 0 ? -1 : 1;
                double ca = Math.Cos(a), sa = Math.Sin(a);
                m.Leaf(0, () => Slab(m, (s * hx - s * ca * hx, sa * hx, 0), (-s * ca * hx, sa * hx, 0), (s * sa * th / 2, ca * th / 2, 0), (0, 0, hz), PieceKinds.Gun));
                for (var k = -1; k <= 1; k += 2)
                    m.Box(s * hx - th, -th, k * hz * 0.7 - th, s * hx + th, th, k * hz * 0.7 + th, PieceKinds.Amber);
                goto bay;
            }
            var len = 2 * hz;
            // The leaf from the hinge on the -Z edge, swung out (+Y).
            var c = (0.0, Math.Sin(a) * len / 2, -hz + Math.Cos(a) * len / 2);
            m.Leaf(0, () => Slab(m, c, (hx, 0, 0), (0, Math.Cos(a) * th / 2, -Math.Sin(a) * th / 2), (0, Math.Sin(a) * len / 2, Math.Cos(a) * len / 2), PieceKinds.Gun));
            for (var s = -1; s <= 1; s += 2)
                m.Box(s * hx * 0.7 - th, -th, -hz - th, s * hx * 0.7 + th, th, -hz + th, PieceKinds.Amber); // the motor hinges
        }
        // The bay: its frame's edges, back wall, floor and lamps (Extent: across, inward, along).
        bay:;
        var (ex, ey, ez) = Extent(b, w);
        double x = ex / 2, z = ez / 2, y0 = -1.2, y1 = -ey;
        var beam = Math.Clamp(Math.Min(ex, ez) * 0.012, 0.15, 0.8);
        foreach (var sx in new[] { -1, 1 })
            foreach (var sz in new[] { -1, 1 })
                m.Box(sx * x - beam, y1, sz * z - beam, sx * x + beam, y0, sz * z + beam, PieceKinds.Gun);
        foreach (var yy in new[] { y0, y1 })
        {
            m.Box(-x, yy - beam, -z - beam, x, yy + beam, -z + beam, PieceKinds.Gun);
            m.Box(-x, yy - beam, z - beam, x, yy + beam, z + beam, PieceKinds.Gun);
            m.Box(-x - beam, yy - beam, -z, -x + beam, yy + beam, z, PieceKinds.Gun);
            m.Box(x - beam, yy - beam, -z, x + beam, yy + beam, z, PieceKinds.Gun);
        }
        m.Box(-x, y1 - beam * 0.6, -z, x, y1 + 0.02 - beam * 0.6 + 0.1, z, PieceKinds.Armour); // the back wall, behind the edge beams
        var v = Vertical(w);
        if (v != 1)
        {
            // The deck, on the bay's lower side, with a lamp strip down its middle.
            if (v == 0)
            {
                var s = w.X[1] >= 0 ? -1 : 1;
                m.Box(s * x - 0.1, y1, -z, s * x + 0.1, y0, z, PieceKinds.Armour);
                m.Box(-s * x - 0.2, y1 * 0.9, -0.15, -s * x - 0.12, y0 - 1, 0.15, PieceKinds.Glow);
            }
            else
            {
                var s = w.Z[1] >= 0 ? -1 : 1;
                m.Box(-x, y1, s * z - 0.1, x, y0, s * z + 0.1, PieceKinds.Armour);
                m.Box(-0.15, y1 * 0.9, -s * z - 0.2, 0.15, y0 - 1, -s * z - 0.12, PieceKinds.Glow);
            }
        }
        else
            for (var i = -1; i <= 1; i++)
                m.Box(i * x * 0.5 - 0.4, y1 + 0.13, -0.15, i * x * 0.5 + 0.4, y1 + 0.2, 0.15, PieceKinds.Glow);
        if (p.BayFloor == "Lift-out" && FloorBox(p, b, w) is { } fb)
        {
            var t = shut ? 0 : fb.Travel;
            var (lo, hi) = (fb.Lo, fb.Hi);
            m.Leaf(FloorLeaf, () =>
            {
                m.Box(lo[0], lo[1] + t, lo[2], hi[0], hi[1] + t, hi[2], PieceKinds.Gun);
                // Hazard strips along two edges of its top face (the face the craft stands on).
                var (k, sg) = fb.Up;
                var ax = (k + 1) % 3;
                double[] a = [lo[0], lo[1] + t, lo[2]], c = [hi[0], hi[1] + t, hi[2]];
                var top = sg > 0 ? c[k] : a[k];
                (a[k], c[k]) = (Math.Min(top, top + sg * 0.04), Math.Max(top, top + sg * 0.04));
                foreach (var end in new[] { 0, 1 })
                {
                    double[] sa = (double[])a.Clone(), sc = (double[])c.Clone();
                    if (end == 0) sc[ax] = sa[ax] + 0.25; else sa[ax] = sc[ax] - 0.25;
                    m.Box(sa[0], sa[1], sa[2], sc[0], sc[1], sc[2], PieceKinds.Amber);
                }
            });
        }
    }

    /// <summary>
    /// A lift-out floor's platform (in the bay's drawing frame, Y out of the mouth): its box when stowed, how far it is pushed out (+Y) and
    /// which frame axis is its up (and that way's sign). Its face across Y fits through the door with 10 cm to spare. A roof bay's is on its
    /// back wall and rises its depth out of the mouth; a belly bay's lies just inside the door and lowers its depth out of the belly; a side
    /// bay's lies along the bay's floor at the door's lower edge, as deep as the bay, and runs out sideways its depth, like a drawer.
    /// Null when the door is too small for one.
    /// </summary>
    public static (double[] Lo, double[] Hi, double Travel, (int Axis, int Sign) Up)? FloorBox(Piece p, BaySize b, DesignScene.Place w)
    {
        var (ex, ey, ez) = Extent(b, w);
        var (dx, dz) = DoorExtent(p, w);
        double hx = dx / 2 * p.Hole - 0.1, hz = dz / 2 * p.Hole - 0.1;
        hx = Math.Min(hx, ex / 2 - 0.2);
        hz = Math.Min(hz, ez / 2 - 0.2);
        if (hx < 0.5 || hz < 0.5 || ey < 3)
            return null;
        const double th = 0.35;
        var inner = -1.4 - Math.Clamp(Math.Min(hx, hz) * 0.06, 0.12, 1.2); // (behind a sliding door's or a shutter's leaves in the well)
        switch (Vertical(w))
        {
            case 1 when w.Y[1] > 0: // a roof bay: on its back wall, up out of the mouth
                return ([-hx, -ey + 0.2, -hz], [hx, -ey + 0.2 + th, hz], ey - 0.2, (1, 1));
            case 1: // a belly bay: just inside the door, down out of the belly
                return ([-hx, inner - th, -hz], [hx, inner, hz], ey, (1, -1));
            case 0:
            {
                var s = w.X[1] >= 0 ? -1 : 1; // (the bay's floor side along X)
                var f = s * hx;
                return ([Math.Min(f, f - s * th), -ey + 0.3, -hz], [Math.Max(f, f - s * th), inner, hz], ey, (0, -s));
            }
            default:
            {
                var s = w.Z[1] >= 0 ? -1 : 1;
                var f = s * hz;
                return ([-hx, -ey + 0.3, Math.Min(f, f - s * th)], [hx, inner, Math.Max(f, f - s * th)], ey, (2, -s));
            }
        }
    }

    /// <summary>
    /// A rolling door (Karl, 2026-11-27): it lies on the outside of the hull over the mouth and runs out along its long side on two rails
    /// twice the opening's length, half of them the door's run and half where it parks, on rollers at its corners. Its leaf (leaf 0) is the
    /// door and its rollers; the rails and their end stops are the frame.
    /// </summary>
    private static void DrawRolling(DesignMesh m, Piece p, double hx, double hz, double band, double th, bool shut)
    {
        var along = hz >= hx; // it runs along its long side, to +z (or +x), as the game slides it
        double ha = along ? hz : hx, hc = along ? hx : hz; // half its run's length, half across
        var lift = 0.3 + p.Clad; // its underside, over the ring and any cladding round the hole
        var rail = Math.Clamp(th * 0.8, 0.12, 0.6);
        var open = shut ? 0 : 2 * ha + 0.04;
        // (u along the run, c across it, into the frame's x and z)
        void B(double u0, double y0, double c0, double u1, double y1, double c1, string col)
        {
            if (along) m.Box(c0, y0, u0, c1, y1, u1, col); else m.Box(u0, y0, c0, u1, y1, c1, col);
        }
        // The rails, either side of the mouth, from its back edge out over the parking half, and the stops at each end.
        foreach (var s in new[] { -1, 1 })
        {
            var c = s * (hc + band * 0.5);
            B(-ha - band, 0, c - rail / 2, 3 * ha + band, lift, c + rail / 2, PieceKinds.Gun);
            B(-ha - band, lift - 0.02, c - rail * 0.7, 3 * ha + band, lift + 0.04, c + rail * 0.7, PieceKinds.Pale);
            B(-ha - band - rail, 0, c - rail, -ha - band, lift + rail, c + rail, PieceKinds.Amber);
            B(3 * ha + band, 0, c - rail, 3 * ha + band + rail, lift + rail, c + rail, PieceKinds.Amber);
        }
        m.Leaf(0, () =>
        {
            // The door: a slab over the mouth and its band, ribbed across, with a roller at each corner on its rail.
            B(-ha - band * 0.5 + open, lift + 0.05, -hc - band, ha + band * 0.5 + open, lift + 0.05 + th, hc + band, PieceKinds.Gun);
            for (var k = -2; k <= 2; k++)
                B(k * ha * 0.4 - 0.1 + open, lift + 0.05 + th, -hc - band * 0.5, k * ha * 0.4 + 0.1 + open, lift + 0.1 + th, hc + band * 0.5, PieceKinds.Amber);
            foreach (var s in new[] { -1, 1 })
                foreach (var e in new[] { -1, 1 })
                {
                    var c = s * (hc + band * 0.5);
                    var u = e * (ha - rail) + open;
                    B(u - rail, lift + 0.04, c - rail * 0.6, u + rail, lift + 0.05 + th * 0.8, c + rail * 0.6, PieceKinds.Pale);
                }
        });
    }

    /// <summary>A shutter's slat: its leaf, its box in the bay's frame shut (across the mouth) and open (on the bay's ceiling, on its
    /// edge: the slat turned a quarter turn about the cross axis), the frame axis it runs to (0 X, 2 Z) and which way (+1 or -1).</summary>
    public readonly record struct Slat(int Leaf, double[] Lo, double[] Hi, double[] OpenLo, double[] OpenHi, int Axis, int Sign, bool Turns = false);

    /// <summary>The depth step between a shutter's slats (shut, each laps under the next; they keep it open, end to end on the ceiling).</summary>
    private const double SlatStep = 0.04;

    /// <summary>How far past the mouth's edge a shutter's slats run on: the gap from the edge to the first open slat.</summary>
    public const double ShutterGap = 0.1;

    /// <summary>
    /// A shutter's slats (Karl, 2026-11-27: a sectional garage door, one segment or several, that runs to the side it is set to and on
    /// along the bay's ceiling there, not onto a drum; or split in the middle, each half to its own side). <paramref name="hx"/>,
    /// <paramref name="hz"/>: the mouth's half sizes in the frame. Slat 0 of a side is the one nearest it. Shut they lap across the mouth;
    /// open, the whole train has run its own length (<see cref="ShutterRun"/>) past the side's edge, end to end under the ceiling there.
    /// </summary>
    public static List<Slat> Slats(Piece p, double hx, double hz, double th)
    {
        var list = new List<Slat>();
        var side = p.ShutterSide;
        var axis = side is "Fore" or "Aft" ? 2 : 0;
        double ha = axis == 2 ? hz : hx, hc = axis == 2 ? hx : hz;
        var n = Math.Clamp(p.ShutterSlats, 1, ShutterMaxSlats);
        int[] signs = p.ShutterRollers == 2 ? [1, -1] : [side is "Fore" or "Right" ? 1 : -1];
        var run = ShutterRun(p, hx, hz);
        var w = (run - ShutterGap) / n;
        var c = 2 - axis;
        var leaf = 0;
        foreach (var sg in signs)
            for (var k = 0; k < n; k++)
            {
                // Shut: along the run's axis from the side's edge (sg * ha) inwards, [ha - (k+1)w, ha - k w], lapping 5 cm towards the side.
                double u0 = ha - (k + 1) * w, u1 = ha - k * w + (k > 0 ? 0.05 : 0);
                var y1 = -1.0 - k * SlatStep;
                var lo = new double[3]; var hi = new double[3];
                (lo[axis], hi[axis]) = (Math.Min(sg * u0, sg * u1), Math.Max(sg * u0, sg * u1));
                (lo[c], hi[c]) = (-hc - 0.1, hc + 0.1);
                (lo[1], hi[1]) = (y1 - th, y1);
                var olo = (double[])lo.Clone(); var ohi = (double[])hi.Clone();
                olo[axis] += sg * run; ohi[axis] += sg * run;
                list.Add(new Slat(leaf++, lo, hi, olo, ohi, axis, sg));
            }
        return list;
    }

    /// <summary>How far a shutter's slats run to open: one side, the mouth's length across that way; split, half of it (and the gap).</summary>
    public static double ShutterRun(Piece p, double hx, double hz) =>
        (p.ShutterSide is "Fore" or "Aft" ? hz : hx) * (p.ShutterRollers == 2 ? 1 : 2) + ShutterGap;

    /// <summary>The gap between a side shutter's panels, end to end (none share an end face's plane).</summary>
    private const double PanelJoint = 0.02;

    /// <summary>How far past the bay's side wall (or the mouth's edge, whichever is farther out) a side shutter's open panels stand.</summary>
    private const double PanelOff = 0.15;

    /// <summary>A shutter's thickness for a mouth of half sizes <paramref name="hx"/> by <paramref name="hz"/>.</summary>
    public static double ShutterThick(double hx, double hz) => Math.Clamp(Math.Min(hx, hz) * 0.06, 0.12, 1.2);

    /// <summary>
    /// A side shutter's panels (Karl, 2026-11-27: a side-sliding sectional door, like a garage's, "they go into the ship on the side of the
    /// hangar door", one set or two, one into each side), in the bay's frame. Shut, they lie end to end across the mouth in the well; open,
    /// the chain has run to its side and turned the corner, each panel standing on its end just outside the bay's side wall, going down into
    /// the ship from the mouth (panel 0, the one nearest the side, deepest), so they are never in the bay's way. The game turns each a
    /// quarter turn from the one to the other (<see cref="Slat.Turns"/>).
    /// </summary>
    public static List<Slat> Panels(Piece p, BaySize b, DesignScene.Place w)
    {
        var list = new List<Slat>();
        var (dx, dz) = DoorExtent(p, w);
        double hx = dx / 2 * p.Hole, hz = dz / 2 * p.Hole, th = ShutterThick(hx, hz);
        var (ex, _, ez) = Extent(b, w);
        var axis = p.ShutterSide is "Fore" or "Aft" ? 2 : 0;
        double ha = axis == 2 ? hz : hx, hc = axis == 2 ? hx : hz, wall = Math.Max(ha, (axis == 2 ? ez : ex) / 2) + PanelOff;
        var n = Math.Clamp(p.ShutterSlats, 1, ShutterMaxSlats);
        int[] signs = p.ShutterRollers == 2 ? [1, -1] : [p.ShutterSide is "Fore" or "Right" ? 1 : -1];
        var pw = (p.ShutterRollers == 2 ? ha : 2 * ha) / n;
        var c = 2 - axis;
        var leaf = 0;
        foreach (var sg in signs)
            for (var k = 0; k < n; k++)
            {
                // Shut: from the side's edge inwards, [ha - (k+1)pw, ha - k pw] (each end but the side's in by half a joint).
                double u0 = ha - (k + 1) * pw + PanelJoint / 2, u1 = ha - k * pw - (k > 0 ? PanelJoint / 2 : 0);
                var lo = new double[3]; var hi = new double[3];
                (lo[axis], hi[axis]) = (Math.Min(sg * u0, sg * u1), Math.Max(sg * u0, sg * u1));
                (lo[c], hi[c]) = (-hc - 0.1, hc + 0.1);
                (lo[1], hi[1]) = (-1.0 - th, -1.0);
                // Open: on its end past the wall, from the corner down; the last panel at the top.
                var olo = (double[])lo.Clone(); var ohi = (double[])hi.Clone();
                (olo[axis], ohi[axis]) = sg > 0 ? (wall, wall + th) : (-wall - th, -wall);
                (olo[1], ohi[1]) = (-1.0 - th - (n - k) * pw + PanelJoint / 2, -1.0 - th - (n - 1 - k) * pw - PanelJoint / 2);
                list.Add(new Slat(leaf++, lo, hi, olo, ohi, axis, sg, true));
            }
        return list;
    }

    /// <summary>
    /// A sectional shutter: its slats (leaves 0 up, each a door of its own in the game that slides its run to the side and on under the
    /// ceiling, welded so F on any opens them all; drawn open unless shut), each with a rib on its bay side, and a track at each end of the
    /// slats along the ceiling, from the far edge of the mouth to the end of the run.
    /// </summary>
    private static void DrawShutter(DesignMesh m, List<Slat> slats, bool shut)
    {
        foreach (var sl in slats)
        {
            double[] lo = shut ? sl.Lo : sl.OpenLo, hi = shut ? sl.Hi : sl.OpenHi;
            // (its long way: across the mouth shut, and so open on the ceiling; a side shutter's open panel stands on its end)
            var up = !shut && sl.Turns;
            m.Leaf(sl.Leaf, () =>
            {
                m.Box(lo[0], lo[1], lo[2], hi[0], hi[1], hi[2], PieceKinds.Gun);
                double[] rl = (double[])lo.Clone(), rh = (double[])hi.Clone();
                if (up)
                {
                    // (a rib across its face towards the bay)
                    var mid = (lo[1] + hi[1]) / 2;
                    (rl[1], rh[1]) = (mid - 0.06, mid + 0.06);
                    (rl[sl.Axis], rh[sl.Axis]) = sl.Sign > 0 ? (lo[sl.Axis] - 0.03, lo[sl.Axis]) : (hi[sl.Axis], hi[sl.Axis] + 0.03);
                }
                else
                {
                    var mid = (lo[sl.Axis] + hi[sl.Axis]) / 2;
                    (rl[sl.Axis], rh[sl.Axis]) = (mid - 0.06, mid + 0.06);
                    (rl[1], rh[1]) = (lo[1] - 0.03, lo[1]);
                }
                m.Box(rl[0], rl[1], rl[2], rh[0], rh[1], rh[2], PieceKinds.Pale);
            });
        }
        foreach (var g in slats.GroupBy(x => x.Sign))
        {
            var f = g.First();
            var c = 2 - f.Axis;
            var deep = g.Min(x => x.Lo[1]);
            if (f.Turns)
            {
                // A side shutter's track at each end of its panels: across the mouth to the corner, and on down the side.
                double a0 = g.Min(x => x.Lo[f.Axis]), a1 = g.Max(x => x.Hi[f.Axis]);
                double w0 = g.Min(x => x.OpenLo[f.Axis]), w1 = g.Max(x => x.OpenHi[f.Axis]), bottom = g.Min(x => x.OpenLo[1]);
                foreach (var end in new[] { f.Lo[c] - 0.14, f.Hi[c] + 0.02 })
                {
                    var lo = new double[3]; var hi = new double[3];
                    (lo[f.Axis], hi[f.Axis]) = (Math.Min(a0, w0), Math.Max(a1, w1));
                    (lo[c], hi[c]) = (end, end + 0.12);
                    (lo[1], hi[1]) = (deep - 0.05, -0.98);
                    m.Box(lo[0], lo[1], lo[2], hi[0], hi[1], hi[2], PieceKinds.Pale);
                    (lo[f.Axis], hi[f.Axis]) = (w0 - 0.05, w1 + 0.05);
                    (lo[c], hi[c]) = (end + 0.004, end + 0.116); // (4 mm in from the track across, where the two meet)
                    (lo[1], hi[1]) = (bottom - 0.05, deep - 0.02);
                    m.Box(lo[0], lo[1], lo[2], hi[0], hi[1], hi[2], PieceKinds.Pale);
                }
                continue;
            }
            var (b0, b1) = (g.Min(x => Math.Min(x.Lo[f.Axis], x.OpenLo[f.Axis])), g.Max(x => Math.Max(x.Hi[f.Axis], x.OpenHi[f.Axis])));
            foreach (var end in new[] { f.Lo[c] - 0.14, f.Hi[c] + 0.02 })
            {
                var lo = new double[3]; var hi = new double[3];
                (lo[f.Axis], hi[f.Axis]) = (b0, b1);
                (lo[c], hi[c]) = (end, end + 0.12);
                (lo[1], hi[1]) = (deep - 0.05, -0.98);
                m.Box(lo[0], lo[1], lo[2], hi[0], hi[1], hi[2], PieceKinds.Pale);
            }
        }
    }

    /// <summary>
    /// A lift platform's well through the floor of the room it rises into (Karl, 2026-11-27: the floor stayed solid over the deck, so the
    /// lift went "on to the next deck" into a ceiling): squares (a hole is square) that tile the deck's plan and a gap round it, at the
    /// room's floor, kept inside the room's plan.
    /// </summary>
    public static void LiftHoles(ShipDesign d, Piece p, Room r, List<double[]> doors)
    {
        if (p.Kind != "Lift platform" || d.Hull(p.Hull) is not { } h)
            return;
        var w = DesignScene.Where(h, p);
        var bx = d.Box(r);
        int ax = 0, al = d.Stacked ? 1 : 2, up = d.Stacked ? 2 : 1;
        double hx = p.W / 2 * p.Hole + LiftGap, hz = p.L / 2 * p.Hole + LiftGap;
        // The deck's plan (its corners on the room's floor plane), clipped to the room's.
        double a0 = double.MaxValue, a1 = double.MinValue, l0 = double.MaxValue, l1 = double.MinValue;
        foreach (var sx in new[] { -1.0, 1 })
            foreach (var sz in new[] { -1.0, 1 })
            {
                double ca = w.O[ax] + w.X[ax] * sx * hx + w.Z[ax] * sz * hz, cl = w.O[al] + w.X[al] * sx * hx + w.Z[al] * sz * hz;
                (a0, a1, l0, l1) = (Math.Min(a0, ca), Math.Max(a1, ca), Math.Min(l0, cl), Math.Max(l1, cl));
            }
        (a0, a1) = (Math.Max(a0, bx[2 * ax]), Math.Min(a1, bx[2 * ax + 1]));
        (l0, l1) = (Math.Max(l0, bx[2 * al]), Math.Min(l1, bx[2 * al + 1]));
        if (a1 - a0 < 0.2 || l1 - l0 < 0.2)
            return; // (not under the room's plan)
        var fl = d.Stacked ? bx[2 * up + 1] : bx[2 * up];
        var half = Math.Min(a1 - a0, l1 - l0) / 2;
        var alongA = a1 - a0 > l1 - l0;
        var (s0, s1) = alongA ? (a0, a1) : (l0, l1);
        var n = Math.Max(1, (int)Math.Ceiling((s1 - s0) / (2 * half) - 1e-6));
        for (var t = 0; t < n; t++)
        {
            var mid = n == 1 ? (s0 + s1) / 2 : s0 + half + (s1 - s0 - 2 * half) * t / (n - 1);
            var q = new double[3];
            q[ax] = alongA ? mid : (a0 + a1) / 2;
            q[al] = alongA ? (l0 + l1) / 2 : mid;
            q[up] = fl;
            doors.Add(DesignScene.DoorAt(q, half, DesignScene.DoorTopDefault, hole: true));
        }
    }

    /// <summary>The clearance round a lift platform's deck in its well through a floor (m).</summary>
    public const double LiftGap = 0.1;

    /// <summary>A lift platform's deck lies this far into its well when up (shut), its outer face flush with the skin.</summary>
    public const double LiftDeck = 0.2;

    /// <summary>The triangles of a lift platform's deck at the start of its leaf (one box: DrawLift draws it first); the game collides with these alone.</summary>
    public const int LiftDeckTris = 12;

    private static void DrawLift(DesignMesh m, Piece p, bool shut, (double Rise, string Colour, string Groove)? flush)
    {
        double hx = p.W / 2 * p.Hole, hz = p.L / 2 * p.Hole, t = p.Travel;
        // Flush (Karl, 2026-11-27): stowed with its deck's top at its room's floor, plated as the floor is, in a lined well from the skin
        // up to it; it lowers the farther, to the same spot under the ship, and has no rams standing up into the room.
        var e = flush is { } f ? f.Rise - LiftDeck : 0;
        Ring(m, hx, hz, 0.25, 0, 0.18, PieceKinds.Armour);
        Ring(m, hx + 0.25, hz + 0.25, 0.1, 0.18, 0.22, PieceKinds.Amber);
        Ring(m, hx, hz, 0.06, flush is null ? -1.0 : -LiftDeck - e - 0.02, 0.02, PieceKinds.Gun);
        if (flush is not null)
            // Under the floor, the well's wall reaches out past the floor's hole (LiftGap round the deck), so no slot is left between them
            // down to the skin (2026-11-29, --gaps on Karl's Zero Day: the bare skin seen past the well's corner from Engineering).
            Ring(m, hx + 0.06, hz + 0.06, LiftGap - 0.03, -LiftDeck - e + 0.05, 0.02, PieceKinds.Gun);
        // Lowered by its travel out of the belly, on four pistons (shut, the game's: up flush in its well, the rams up inside the ship; the
        // deck, its rim and the rams are one leaf, which its piston lowers by its travel).
        var y = shut ? -LiftDeck - t - e : 0;
        m.Leaf(0, () =>
        {
            m.Box(-hx + 0.05, t + y, -hz + 0.05, hx - 0.05, t + 0.2 + y, hz - 0.05, flush?.Groove ?? PieceKinds.Gun); // (first: LiftDeckTris)
            Ring(m, hx - 0.05, hz - 0.05, 0.08, t + 0.2 + y, t + 0.26 + y, PieceKinds.Amber);
            if (flush is { } fl)
            {
                // Plated as its room's floor is: plates over the deck's groove-coloured top, as proud of it as the floor's are of the floor.
                double ax = 2 * (hx - 0.05), az = 2 * (hz - 0.05);
                int nx = Math.Clamp((int)Math.Round(ax / FlushPlate), 1, 24), nz = Math.Clamp((int)Math.Round(az / FlushPlate), 1, 24);
                double sx = ax / nx, sz = az / nz;
                for (var i = 0; i < nx; i++)
                    for (var k = 0; k < nz; k++)
                    {
                        double x0 = -hx + 0.05 + i * sx, z0 = -hz + 0.05 + k * sz;
                        m.Box(x0 + 0.015, t + y - FlushProud, z0 + 0.015, x0 + sx - 0.015, t + y + 0.01, z0 + sz - 0.015, fl.Colour);
                    }
                return;
            }
            foreach (var sx in new[] { -1, 1 })
                foreach (var sz in new[] { -1, 1 })
                {
                    double px = sx * (hx - 0.5), pz = sz * (hz - 0.5);
                    m.Box(px - 0.1, shut ? -LiftDeck - 0.05 - t : t * 0.5, pz - 0.1, px + 0.1, shut ? -LiftDeck : t, pz + 0.1, PieceKinds.Amber);
                }
        });
        if (flush is not null)
        {
            // Its rams (Karl, 2026-11-28): stowed, they are in the well; shown open, from its corners at the room's floor down to the
            // deck. The game draws them from the piston as it runs (ConstructRender, DesignParts.Systems.cs), so not when shut.
            if (!shut)
                for (var r = 0; r < 4; r++)
                {
                    var (rx, rz) = RamAt(p, r);
                    m.Box(rx - 0.14, -LiftDeck - e, rz - 0.14, rx + 0.14, t * 0.5, rz + 0.14, PieceKinds.Pale);
                    m.Box(rx - 0.09, t * 0.5, rz - 0.09, rx + 0.09, t, rz + 0.09, PieceKinds.Amber);
                }
            return;
        }
        foreach (var sx in new[] { -1, 1 })
            foreach (var sz in new[] { -1, 1 })
            {
                double px = sx * (hx - 0.5), pz = sz * (hz - 0.5);
                m.Box(px - 0.18, -1.0, pz - 0.18, px + 0.18, shut ? -LiftDeck - 0.05 : t * 0.5, pz + 0.18, PieceKinds.Pale);
            }
    }

    /// <summary>A lift platform's ram <paramref name="k"/> (0..3): across (X) and along (Z) from its middle, half a metre in from its deck's corner.</summary>
    public static (double X, double Z) RamAt(Piece p, int k)
    {
        double hx = p.W / 2 * p.Hole, hz = p.L / 2 * p.Hole;
        return (((k & 1) == 0 ? -1 : 1) * Math.Max(hx * 0.5, hx - 0.5), ((k & 2) == 0 ? -1 : 1) * Math.Max(hz * 0.5, hz - 0.5));
    }

    /// <summary>The most a flush lift platform's stowed deck rises over its skin to its room's floor (m).</summary>
    public const double FlushMaxRise = 4;

    /// <summary>A flush lift platform's plates: about this size (m, at most 24 a side), and how proud of its deck (the floor's are 13 mm).</summary>
    public const double FlushPlate = 0.6, FlushProud = 0.013;

    /// <summary>
    /// A flush lift platform's room floor over it (Karl, 2026-11-27): how far in from its frame's foot (the skin, past its recess) the
    /// floor's top is, along its frame, and the colour of that floor's plates. Null when it isn't flush, or no room's floor is over it.
    /// </summary>
    public static (double Rise, string Colour, string Groove)? FlushFloor(ShipDesign d, Piece p, DesignScene.Place w)
    {
        if (p.Kind != "Lift platform" || !p.LiftFlush || d.Stacked || w.Y[1] > -0.7)
            return null;
        var o = Add(w.O, w.Y, -p.Recess);
        (double Rise, string Colour, string Groove)? best = null;
        foreach (var r in d.Rooms)
        {
            if (p.Room != 0 && r.Id != p.Room)
                continue;
            var b = d.Box(r);
            if (o[0] < b[0] || o[0] > b[1] || o[2] < b[4] || o[2] > b[5])
                continue;
            var rise = (d.DeckOf(r).Floor + DesignScene.FloorTop(r) - o[1]) / -w.Y[1];
            if (rise <= LiftDeck || rise > FlushMaxRise || best is { } bb && bb.Rise <= rise)
                continue;
            // (the floor plates' tone of its panel colour, over the 0.7 a box's underside is shaded by: its walked-on face is its -Y)
            var c = DesignMesh.Tone(DesignMesh.Hex(r.PanelColour), (r.Interior == "Industrial" ? 0.55 : 0.82) / 0.7);
            var g = DesignMesh.Tone(DesignMesh.Hex(r.Interior == "Industrial" ? "#202326" : "#3a3f45"), 1 / 0.7); // (the floor's groove base: DesignInterior)
            best = (rise, $"#{c.Item1:x2}{c.Item2:x2}{c.Item3:x2}", $"#{g.Item1:x2}{g.Item2:x2}{g.Item3:x2}");
        }
        return best;
    }

    /// <summary>The angle a ramp deck is lowered to (radians about its aft edge: its far end its travel out of the skin).</summary>
    public static double RampAngle(Piece p) => Math.Asin(Math.Min(1, p.Travel / (p.L * p.Hole)));

    private static void DrawRamp(DesignMesh m, Piece p, bool shut)
    {
        double hx = p.W / 2 * p.Hole, hz = p.L / 2 * p.Hole;
        Ring(m, hx, hz, 0.25, 0, 0.18, PieceKinds.Armour);
        Ring(m, hx, hz, 0.06, -1.0, 0.02, PieceKinds.Gun);
        // Hinged at its aft edge (+Z toward the bow is -Z aft... the frame's -Z), lowered till its far end is Travel out (shut, the game's:
        // up flush in the skin; the slab and its hazard edges are one leaf, which its hinge lowers).
        var len = 2 * hz;
        var a = shut ? 0 : RampAngle(p);
        const double th = 0.25;
        var c = (0.0, Math.Sin(a) * len / 2, -hz + Math.Cos(a) * len / 2);
        m.Leaf(0, () =>
        {
            Slab(m, c, (hx, 0, 0), (0, Math.Cos(a) * th / 2, -Math.Sin(a) * th / 2), (0, Math.Sin(a) * len / 2, Math.Cos(a) * len / 2), PieceKinds.Gun);
            // Hazard edges.
            foreach (var s in new[] { -1, 1 })
                Slab(m, (s * (hx - 0.1), c.Item2 - Math.Cos(a) * th * 0.6, c.Item3 + Math.Sin(a) * th * 0.6), (0.1, 0, 0), (0, Math.Cos(a) * 0.04, -Math.Sin(a) * 0.04), (0, Math.Sin(a) * len / 2, Math.Cos(a) * len / 2), PieceKinds.Amber);
        });
        m.Box(-hx, -0.2, -hz - 0.2, hx, 0.2, -hz + 0.2, PieceKinds.Pale); // the hinge
    }

    /// <summary>A docking arm in a fitting's frame (Y up off the bay's floor, Z into the bay): a base, a column and a boom out towards
    /// the door, with a clamp head.</summary>
    private static void DrawArm(DesignMesh m)
    {
        m.Box(-0.9, 0, -0.9, 0.9, 0.5, 0.9, PieceKinds.Armour);
        m.Frustum(0.5, 0.45, 3.2, 0.35, 12, PieceKinds.Gun);
        m.Box(-0.4, 3.0, -0.6, 0.4, 3.6, 0.6, PieceKinds.Armour);
        m.Box(-0.25, 3.1, -5.5, 0.25, 3.5, 0.2, PieceKinds.Gun);
        m.Box(-0.7, 2.8, -6.3, 0.7, 3.8, -5.5, PieceKinds.Amber);
        m.Box(-0.8, 2.6, -6.5, -0.6, 4.0, -6.3, PieceKinds.Gun);
        m.Box(0.6, 2.6, -6.5, 0.8, 4.0, -6.3, PieceKinds.Gun);
    }

    /// <summary>A docking cradle: a base plate, two rows of curved arms and pads a craft settles on, and a lamp at each end.</summary>
    private static void DrawCradle(DesignMesh m)
    {
        m.Box(-2.2, 0, -3.5, 2.2, 0.3, 3.5, PieceKinds.Armour);
        m.Box(-2.25, 0.3, -3.55, 2.25, 0.34, -3.35, PieceKinds.Amber);
        m.Box(-2.25, 0.3, 3.35, 2.25, 0.34, 3.55, PieceKinds.Amber);
        foreach (var z in new[] { -2.5, 0.0, 2.5 })
            foreach (var s in new[] { -1, 1 })
            {
                m.Box(s * 1.6 - 0.2, 0.3, z - 0.3, s * 1.6 + 0.2, 1.4, z + 0.3, PieceKinds.Gun);
                m.Box(s * 1.75 - 0.15, 1.4, z - 0.3, s * 1.75 + 0.15, 2.0, z + 0.3, PieceKinds.Gun);
                m.Box(s * 1.45 - 0.25, 1.35, z - 0.35, s * 1.45 + 0.25, 1.45, z + 0.35, PieceKinds.Black);
            }
        m.Box(-0.2, 0.3, -3.3, 0.2, 0.5, -3.0, PieceKinds.Glow);
        m.Box(-0.2, 0.3, 3.0, 0.2, 0.5, 3.3, PieceKinds.Glow);
    }

    /// <summary>A box at c with half axes a, b, e (in the frame's space): for a door or deck swung on its hinge.</summary>
    private static void Slab(DesignMesh m, (double, double, double) c, (double, double, double) a, (double, double, double) b, (double, double, double) e, string colour)
    {
        var col = DesignMesh.Hex(colour);
        var v = new (double, double, double)[8];
        for (var i = 0; i < 8; i++)
        {
            double sa = (i & 1) == 0 ? -1 : 1, sb = (i & 2) == 0 ? -1 : 1, se = (i & 4) == 0 ? -1 : 1;
            v[i] = (c.Item1 + sa * a.Item1 + sb * b.Item1 + se * e.Item1, c.Item2 + sa * a.Item2 + sb * b.Item2 + se * e.Item2, c.Item3 + sa * a.Item3 + sb * b.Item3 + se * e.Item3);
        }
        m.Quad(v[0], v[2], v[3], v[1], DesignMesh.Tone(col, 0.8));
        m.Quad(v[4], v[5], v[7], v[6], DesignMesh.Tone(col, 0.95));
        m.Quad(v[0], v[4], v[6], v[2], DesignMesh.Tone(col, 0.85));
        m.Quad(v[1], v[3], v[7], v[5], DesignMesh.Tone(col, 0.9));
        m.Quad(v[0], v[1], v[5], v[4], DesignMesh.Tone(col, 0.7));
        m.Quad(v[2], v[6], v[7], v[3], col);
    }

    // ---- vectors

    private static double[] Add(double[] a, double[] b, double s) => [a[0] + b[0] * s, a[1] + b[1] * s, a[2] + b[2] * s];
    private static double[] Neg(double[] a) => [-a[0], -a[1], -a[2]];
    private static double[] Cross(double[] a, double[] b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
    private static double Dist(double[] a, double[] b) => Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]) + (a[2] - b[2]) * (a[2] - b[2]));

    /// <summary>The world box of a frame's volume: ex across X, ey in along -Y, ez along Z (x0, x1, y0, y1, z0, z1).</summary>
    private static double[] Box(double[] o, double[] X, double[] Y, double[] Z, double ex, double ey, double ez)
    {
        double[] lo = [double.MaxValue, double.MaxValue, double.MaxValue], hi = [double.MinValue, double.MinValue, double.MinValue];
        foreach (var sx in new[] { -0.5, 0.5 })
            foreach (var sy in new[] { 0.0, -1.0 })
                foreach (var sz in new[] { -0.5, 0.5 })
                    for (var k = 0; k < 3; k++)
                    {
                        var v = o[k] + X[k] * sx * ex + Y[k] * sy * ey + Z[k] * sz * ez;
                        lo[k] = Math.Min(lo[k], v); hi[k] = Math.Max(hi[k], v);
                    }
        return [lo[0], hi[0], lo[1], hi[1], lo[2], hi[2]];
    }

    /// <summary>What this module does in every piece's life: saving, reading, drawing, the page's fields, keys and checks (<see cref="PieceFamily"/>).</summary>
    internal sealed class Family : PieceFamily
    {
        public override DesignScene.Place? PlaceOf(ShipDesign d, Piece p) => DesignHangar.PlaceOf(d, p);

        public override void Init(ShipDesign d, Piece p) => DesignHangar.Init(d, p);

        /// <summary>The defaults the page's reset buttons use, per kind.</summary>
        public override (string Name, JsonObject Fields)? Defaults
        {
            get
            {
                var o = new JsonObject();
                foreach (var k in Kinds)
                {
                    var p = new Piece { Kind = k.Name };
                    DesignHangar.Init(new ShipDesign(), p);
                    o[k.Name] = new JsonObject { ["bayW"] = p.BayW, ["bayH"] = p.BayH, ["bayD"] = p.BayD, ["bayDoorW"] = p.BayDoorW, ["bayDoorH"] = p.BayDoorH, ["bayDoor"] = p.BayDoorType, ["bayFloor"] = p.BayFloor, ["bayMatch"] = p.BayMatch, ["bayOnFloor"] = p.BayOnFloor, ["shutterRollers"] = p.ShutterRollers, ["shutterSide"] = p.ShutterSide, ["shutterSlats"] = p.ShutterSlats, ["w"] = p.W, ["l"] = p.L, ["travel"] = p.Travel, ["flush"] = p.LiftFlush, ["along"] = p.Along, ["across"] = p.Across };
                }
                return ("hangar", o);
            }
        }

        public override JsonObject Write(Piece p, JsonObject o)
        {
            if (IsBay(p.Kind))
            {
                o["bayW"] = ShipDesign.R(p.BayW); o["bayH"] = ShipDesign.R(p.BayH); o["bayD"] = ShipDesign.R(p.BayD);
                o["bayDoorW"] = ShipDesign.R(p.BayDoorW); o["bayDoorH"] = ShipDesign.R(p.BayDoorH); o["bayDoor"] = p.BayDoorType; o["bayFloor"] = p.BayFloor; o["bayMatch"] = p.BayMatch; o["bayOnFloor"] = p.BayOnFloor;
                o["shutterRollers"] = p.ShutterRollers; o["shutterSide"] = p.ShutterSide; o["shutterSlats"] = p.ShutterSlats;
            }
            else if (IsDeck(p.Kind))
            {
                o["w"] = ShipDesign.R(p.W); o["l"] = ShipDesign.R(p.L); o["travel"] = ShipDesign.R(p.Travel);
                if (p.Kind == "Lift platform")
                    o["flush"] = p.LiftFlush;
            }
            else if (IsFitting(p.Kind))
            {
                o["link"] = p.Link; o["along"] = ShipDesign.R(p.Along); o["across"] = ShipDesign.R(p.Across);
            }
            return o;
        }

        public override Piece Read(JsonObject o, Piece p)
        {
            DesignHangar.Init(new ShipDesign(), p);
            p.BayW = Math.Clamp(ShipDesign.F(o["bayW"], p.BayW), BayMinW, BayMaxW);
            p.BayH = Math.Clamp(ShipDesign.F(o["bayH"], p.BayH), BayMinH, BayMaxH);
            p.BayD = Math.Clamp(ShipDesign.F(o["bayD"], p.BayD), BayMinD, BayMaxD);
            p.BayDoorW = Math.Clamp(ShipDesign.F(o["bayDoorW"], p.BayDoorW), DoorMinW, DoorMaxW);
            p.BayDoorH = Math.Clamp(ShipDesign.F(o["bayDoorH"], p.BayDoorH), DoorMinH, DoorMaxH);
            p.BayDoorType = DoorType((string?)o["bayDoor"]);
            p.BayFloor = (string?)o["bayFloor"] == "Lift-out" ? "Lift-out" : "Fixed";
            p.BayMatch = (bool?)o["bayMatch"] ?? false;
            p.BayOnFloor = (bool?)o["bayOnFloor"] ?? false;
            p.ShutterRollers = Math.Clamp((int?)o["shutterRollers"] ?? 1, 1, 2);
            p.ShutterSide = Array.IndexOf(ShutterSides, (string?)o["shutterSide"]) >= 0 ? (string)o["shutterSide"]! : "Fore";
            p.ShutterSlats = Math.Clamp((int?)o["shutterSlats"] ?? 4, 1, ShutterMaxSlats);
            p.W = Math.Clamp(ShipDesign.F(o["w"], p.W), DeckMin, DeckMax);
            p.L = Math.Clamp(ShipDesign.F(o["l"], p.L), DeckMin, DeckMax);
            p.Travel = Math.Clamp(ShipDesign.F(o["travel"], p.Travel), TravelMin, TravelMax);
            p.LiftFlush = (bool?)o["flush"] ?? true;
            p.Link = (int?)o["link"] ?? 0;
            p.Along = Math.Clamp(ShipDesign.F(o["along"], 0), -0.5, 0.5);
            p.Across = Math.Clamp(ShipDesign.F(o["across"], 0), -0.5, 0.5);
            return p;
        }

        /// <summary>The page's extra fields for a piece (after its others in the scene).</summary>
        public override string SceneJson(ShipDesign d, Piece p, DesignScene.Place w)
        {
            var sb = new StringBuilder();
            if (Of(p) is { } b)
                sb.Append(",\"bayDoorW\":").Append(ShipDesign.S(p.BayDoorW)).Append(",\"bayDoorH\":").Append(ShipDesign.S(p.BayDoorH)).Append(",\"bayDoor\":").Append(DesignScene.Q(p.BayDoorType)).Append(",\"bayFloor\":").Append(DesignScene.Q(p.BayFloor)).Append(",\"bayMatch\":").Append(p.BayMatch ? "true" : "false").Append(",\"bayOnFloor\":").Append(p.BayOnFloor ? "true" : "false").Append(",\"bayFlat\":").Append(p.BayFlat ? "true" : "false")
                  .Append(",\"shutterRollers\":").Append(p.ShutterRollers).Append(",\"shutterSide\":").Append(DesignScene.Q(p.ShutterSide)).Append(",\"shutterSlats\":").Append(p.ShutterSlats)
                  .Append(",\"bay\":[").Append(ShipDesign.S(b.W)).Append(',').Append(ShipDesign.S(b.H)).Append(',').Append(ShipDesign.S(b.D)).Append(']')
                  .Append(",\"fittings\":").Append(d.Pieces.Count(q => IsFitting(q.Kind) && q.Link == p.Id));
            else if (IsDeck(p.Kind))
                sb.Append(",\"w\":").Append(ShipDesign.S(p.W)).Append(",\"l\":").Append(ShipDesign.S(p.L)).Append(",\"travel\":").Append(ShipDesign.S(p.Travel));
            if (p.Kind == "Lift platform")
                sb.Append(",\"flush\":").Append(p.LiftFlush ? "true" : "false");
            else if (IsFitting(p.Kind))
                sb.Append(",\"link\":").Append(p.Link).Append(",\"along\":").Append(ShipDesign.S(p.Along)).Append(",\"across\":").Append(ShipDesign.S(p.Across));
            return sb.ToString();
        }

        /// <summary>What else a piece's mesh follows: a fitting's bay (its place and size).</summary>
        public override string Key(ShipDesign d, Piece p) =>
            IsFitting(p.Kind) && d.PieceById(p.Link) is { } b ? "@" + b.Hull + ":" + b.ToJson().ToJsonString() : "";

        /// <summary>Draws a hangar piece in metres (resetting the mesh's frame: a bay's volume doesn't grow with its size or hole sliders).
        /// False for other pieces. What moves in the game is drawn as a leaf (<see cref="DesignMesh.Leaf"/>, leaf 0: DesignParts.Systems.cs makes
        /// it an element of its own): a bay's door, a lift platform's deck with its rams, a ramp deck's slab. <paramref name="shut"/> draws them as
        /// the game starts them (the door shut over its hole, the platform up flush in its well, the ramp up flush in the skin); otherwise they
        /// are shown open, as the page has them.</summary>
        public override bool Draw(ShipDesign d, Piece p, DesignScene.Place w, DesignMesh m, bool shut)
        {
            var o = Add(w.O, w.Y, -p.Recess);
            if (Of(p) is { } b)
            {
                m.Frame(o[0], o[1], o[2], w.X, w.Y, w.Z, 1, 1);
                DrawBay(m, p, b, w, shut);
                return true;
            }
            if (IsDeck(p.Kind))
            {
                m.Frame(o[0], o[1], o[2], w.X, w.Y, w.Z, 1, 1);
                if (p.Kind == "Lift platform") DrawLift(m, p, shut, FlushFloor(d, p, w)); else DrawRamp(m, p, shut);
                return true;
            }
            if (IsFitting(p.Kind))
            {
                if (p.Kind == "Docking arm") DrawArm(m); else DrawCradle(m);
                return true;
            }
            return false;
        }

        /// <summary>The editor's setPiece fields for these pieces; an error, or "".</summary>
        public override string Set(ShipDesign d, Piece p, JsonObject o)
        {
            static double Sn(double v, double s) => Math.Round(v / s) * s;
            if (o["bayW"] is not null) p.BayW = Math.Clamp(Sn((double)o["bayW"]!, 0.5), BayMinW, BayMaxW);
            if (o["bayH"] is not null) p.BayH = Math.Clamp(Sn((double)o["bayH"]!, 0.5), BayMinH, BayMaxH);
            if (o["bayD"] is not null) p.BayD = Math.Clamp(Sn((double)o["bayD"]!, 0.5), BayMinD, BayMaxD);
            if (o["bayDoorW"] is not null) p.BayDoorW = Math.Clamp(Sn((double)o["bayDoorW"]!, 0.5), DoorMinW, DoorMaxW);
            if (o["bayDoorH"] is not null) p.BayDoorH = Math.Clamp(Sn((double)o["bayDoorH"]!, 0.5), DoorMinH, DoorMaxH);
            if (IsBay(p.Kind) && (o["bayW"] ?? o["bayH"] ?? o["bayD"]) is not null && !p.BayMatch)
            {
                // A bay made smaller takes its door down with it (the door never outgrows its bay's mouth).
                p.BayDoorW = Math.Clamp(Math.Min(p.BayDoorW, p.BayW), DoorMinW, DoorMaxW);
                p.BayDoorH = Math.Clamp(Math.Min(p.BayDoorH, DoorSide(p)), DoorMinH, DoorMaxH);
            }
            if (o["bayDoor"] is not null) p.BayDoorType = DoorType((string?)o["bayDoor"]);
            if (o["bayMatch"] is not null)
            {
                var match = (bool)o["bayMatch"]!;
                if (p.BayMatch && !match && Of(p) is { } was)
                    (p.BayW, p.BayH, p.BayD) = (Math.Clamp(was.W, BayMinW, BayMaxW), Math.Clamp(was.H, BayMinH, BayMaxH), Math.Clamp(was.D, BayMinD, BayMaxD)); // (unticked, it keeps the door's size)
                p.BayMatch = match;
            }
            if (o["bayOnFloor"] is not null) p.BayOnFloor = (bool)o["bayOnFloor"]!;
            if (o["shutterRollers"] is not null) p.ShutterRollers = Math.Clamp((int)o["shutterRollers"]!, 1, 2);
            if ((string?)o["shutterSide"] is { } side && Array.IndexOf(ShutterSides, side) >= 0) p.ShutterSide = side;
            if (o["shutterSlats"] is not null) p.ShutterSlats = Math.Clamp((int)o["shutterSlats"]!, 1, ShutterMaxSlats);
            if (o["bayFloor"] is not null) p.BayFloor = (string?)o["bayFloor"] == "Lift-out" ? "Lift-out" : "Fixed";
            if (o["w"] is not null) p.W = Math.Clamp(Sn((double)o["w"]!, 0.5), DeckMin, DeckMax);
            if (o["l"] is not null) p.L = Math.Clamp(Sn((double)o["l"]!, 0.5), DeckMin, DeckMax);
            if (o["travel"] is not null) p.Travel = Math.Clamp(Sn((double)o["travel"]!, 0.1), TravelMin, TravelMax);
            if (o["flush"] is not null) p.LiftFlush = (bool)o["flush"]!;
            if (o["along"] is not null) p.Along = Math.Clamp(Sn((double)o["along"]!, 0.01), -0.5, 0.5);
            if (o["across"] is not null) p.Across = Math.Clamp(Sn((double)o["across"]!, 0.01), -0.5, 0.5);
            if (o["link"] is not null)
            {
                var id = (int)o["link"]!;
                if (id != 0 && (d.PieceById(id) is not { } b || !IsBay(b.Kind)))
                    return "no such hangar bay";
                p.Link = id;
            }
            return "";
        }
    }
}
