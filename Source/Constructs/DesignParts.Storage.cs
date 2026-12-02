using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Design parts, the storage pieces (Karl, 2026-11-29: "add the universal storage system as pieces for the ship designer"): the Ship Designer's
/// Shelf Bays, store racks, Smart Terminal and storage bin (DesignFurnishings, group Storage) are the game's own storage parts
/// (<see cref="DesignFurnishings.Fur.Store"/>), so a spawned ship's shelves hold, list, chute, save and go over the wire as any shelf does.
/// <para>
/// A piece's element starts from its part file's def (<see cref="StoreStart"/>) and keeps that part's store: its slots, ports, screen and,
/// for the bin, its box, each moved into the element's frame and scaled by the piece's size (<see cref="StoreFinish"/>). It collides as the
/// part's own solid boxes (and the bin's walls), never as one hull over its open front, so a player reaches in. The designer draws the same
/// boxes (DesignFurnishings.Bay, SmartTerminal, StorageBin), the part's footprint centred on the piece's floor point. Its part turns to the
/// piece's facing to the nearest Rot24 (a store's slots are boxes in its part's frame), so a piece turned off a right angle keeps its slots
/// square to the ship.
/// </para>
/// <para>
/// Every Smart Terminal aboard is chuted from its Network port to every other store aboard when the body is built (<see cref="StoreChutes"/>):
/// one screen lists and pulls from the whole ship, as a terminal at a hand-laid star of chutes does. The chutes are straight and run in the
/// walls (RouteRender.Concealed); a design carries no plant yet, so its terminals work unpowered, as its life support does.
/// </para>
/// </summary>
public static partial class DesignParts
{
    private const string StoreFn = "store:";

    /// <summary>This file's kinds: each storage piece, and its part's function.</summary>
    private static void RegisterStorage(KindTable k)
    {
        foreach (var f in DesignFurnishings.All)
            if (f.Store is { } part && !DesignRealParts.Is(f.Name)) // (the Shelf bays, Store racks and Smart terminal are the game's own parts: DesignParts.Real.cs)
            {
                k.Piece(f.Name, StorePiece);
                if (!k.Fns.ContainsKey(StoreFn + part))
                    k.Fn(StoreFn + part, StoreStart, StoreFinish);
            }
    }

    /// <summary>
    /// A storage piece's element: its part's function, its turn, where its part's origin stands, and its solid boxes (the part's own, then
    /// the piece's extra walls) in place of the hull its mesh gave it.
    /// </summary>
    private static void StorePiece(in PieceAt a)
    {
        if (DesignFurnishings.Of(a.P.Kind) is not { Store: { } part } f)
            return;
        if (ConstructParts.Find(part) is not { } t || t.Role != PartRole.Storage)
        {
            Console.WriteLine($"[design] the {a.P.Kind} {a.E.Id} stands for the storage part \"{part}\", which isn't one: it is made as structure");
            return;
        }
        var e = a.E;
        e.Fn = StoreFn + part;
        e.Rot = Facing(a.Z, a.Y); // (the part's +z out of its open front, +y up)
        var q = Rot24.Quat(e.Rot);
        var s = a.S;
        var (o, x, y, z) = (a.O, a.X, a.Y, a.Z);
        Vector3 Piece(double px, double py, double pz) => o + s * (x * (float)px + y * (float)py + z * (float)pz);
        Vector3 at;
        if (f.StoreAt is { } sa)
            at = Piece(sa[0], sa[1], sa[2]);
        else
        {
            // (the part's footprint's middle, at its foot, on the piece's floor point: stepped along the part's own turned axes, since a
            // mirrored or paired piece's frame is left-handed and its x is not the part's)
            var c = new Vector3((t.BoundsMin.X + t.BoundsMax.X) * 0.5f, t.BoundsMin.Y, (t.BoundsMin.Z + t.BoundsMax.Z) * 0.5f);
            at = o - s * Vector3.Transform(c, q);
        }
        (e.StoreAt, e.StoreScale) = (at, s);
        var boxes = new List<ElementBox>();
        for (var b = 0; b < t.SolidBoxes; b++)
        {
            var mid = at + s * Vector3.Transform(t.Boxes[b].Center, q);
            var half = Rot24.ApplyHalf(e.Rot, s * t.Boxes[b].Half);
            boxes.Add(new ElementBox(mid - half, mid + half));
        }
        foreach (var w in f.StoreSolids ?? [])
        {
            var mid = Piece((w[0] + w[3]) * 0.5, (w[1] + w[4]) * 0.5, (w[2] + w[5]) * 0.5);
            var half = Rot24.ApplyHalf(e.Rot, s * new Vector3((float)(w[3] - w[0]), (float)(w[4] - w[1]), (float)(w[5] - w[2])) * 0.5f);
            boxes.Add(new ElementBox(mid - half, mid + half));
        }
        e.Boxes = boxes;
        e.Hulls = []; // (its boxes collide: a hull over its mesh would close its open front)
        e.Points = null;
        e.Runs = null;
    }

    /// <summary>A storage piece's part: its part file's, unpowered (a design carries no plant yet).</summary>
    private static ConstructPartDef StoreStart(Element e)
    {
        var d = ConstructParts.Need(e.Fn[StoreFn.Length..]).ShallowCopy();
        d.PowerDraw = 0;
        return d;
    }

    /// <summary>Its store moved into the element's frame: the slots, a bin's fill, the ports, the screen, and a bin's box as its settings' defaults.</summary>
    private static void StoreFinish(Element e, ConstructPartDef def)
    {
        var t = ConstructParts.Need(e.Fn[StoreFn.Length..]);
        var (o, s) = (e.StoreAt, e.StoreScale);
        if (float.IsNaN(o.X))
            return;
        Vector3 P(Vector3 v) => o + s * v;
        def.Slots = [.. t.Slots.Select(sl => sl with { Min = P(sl.Min), Max = P(sl.Max) })];
        if (t.IsBin && !t.IsVolumeStore)
            (def.FillMin, def.FillMax) = (P(t.FillMin), P(t.FillMax));
        def.NamedPorts = [.. t.NamedPorts.Select(n => new NamedPort
        {
            Name = n.Name, Type = n.Type, In = n.In, Out = n.Out, Socket = -1, At = P(n.At), Face = n.Face, Fluid = n.Fluid, NoEffect = n.NoEffect,
            Byte = n.Byte, Implicit = n.Implicit, Opening = n.Opening * s, OnBed = n.OnBed,
        })];
        def.Panels = [.. t.Panels.Select(n => new PanelDef
        {
            Source = n.Source, Slot = n.Slot, At = P(n.At), Size = n.Size * s, Face = n.Face, Up = n.Up, Rows = n.Rows, Range = n.Range, Fill = n.Fill,
            Picture = n.Picture, Touch = n.Touch, TouchTop = n.TouchTop, Board = n.Board,
        })];
        if (t.IsVolumeStore && DesignFurnishings.Of(e.Name) is { StoreBox: { } bx, StoreAt: { } sa })
        {
            // Its box, inside the walls the piece draws and collides as (ConstructSeal seals them: DesignWalled), from its part as its settings.
            var size = s * new Vector3((float)(bx[3] - bx[0]), (float)(bx[4] - bx[1]), (float)(bx[5] - bx[2]));
            var box = o + s * new Vector3((float)((bx[0] + bx[3]) * 0.5 - sa[0]), (float)((bx[1] + bx[4]) * 0.5 - sa[1]), (float)((bx[2] + bx[5]) * 0.5 - sa[2])); // (from the element's origin)
            def.Config = [.. def.Config.Select(c => c.Id switch
            {
                CfgKey.SizeX => c.Copy(dflt: Math.Clamp(size.X, c.Min, c.Max)),
                CfgKey.SizeY => c.Copy(dflt: Math.Clamp(size.Y, c.Min, c.Max)),
                CfgKey.SizeZ => c.Copy(dflt: Math.Clamp(size.Z, c.Min, c.Max)),
                CfgKey.AtX => c.Copy(dflt: Math.Clamp(box.X, c.Min, c.Max)),
                CfgKey.AtY => c.Copy(dflt: Math.Clamp(box.Y, c.Min, c.Max)),
                CfgKey.AtZ => c.Copy(dflt: Math.Clamp(box.Z, c.Min, c.Max)),
                CfgKey.Walls => c.Copy(dflt: 0f), // (its walls are the piece's own boxes)
                _ => c,
            })];
            def.DesignWalled = true;
        }
    }

    /// <summary>
    /// A chute from a design's Smart Terminal (<see cref="StoreChutes"/>): it runs in the walls, so it is drawn and met by a look only while the
    /// linking tool is out, as a buried link is (RouteRender.Concealed, ConstructRoutes.Ray), and a round passes it. Only the Network chutes
    /// to the ship's own stores: one a player lays from the terminal's Chute out stays in sight.
    /// </summary>
    public static bool HiddenChute(Construct c, in CRoute r) =>
        r.Type == RouteType.Chute && r.Parent == CRoute.NoParent && r.From < c.PartCount && r.To < c.PartCount
        && c.Parts[r.From].D is { IsTerminal: true } d && (IsDesign(d) && IsDesign(c.Parts[r.To].D) || IsDesignBody(c))
        && r.FromPort == ConstructRoutes.PortByName(d, RouteType.Chute, "Network", input: false);

    /// <summary>
    /// Whether a body is a spawned design (its first part is one of the design's own: a design lays its bands first). A design's Smart
    /// Terminals and stores are the game's own parts since brief B (DesignParts.Real.cs), so its chutes are known by the body they are on.
    /// </summary>
    public static bool IsDesignBody(Construct c) => c.PartCount > 0 && IsDesign(c.Parts[0].D);

    /// <summary>
    /// Server, as the body is built: a straight chute from each Smart Terminal's Network port to every other store aboard (a shelf's chute
    /// port, a bin's Chute in), while the body has links to spare. Returns how many it laid.
    /// </summary>
    private static int StoreChutes(ConstructWorld world, Construct c, Made made, int[] partOf)
    {
        var laid = 0;
        for (var k = 0; k < made.Elements.Count; k++)
        {
            var from = partOf[k];
            var td = c.DefOf(from);
            if (!td.IsTerminal)
                continue;
            var fromPort = ConstructRoutes.PortByName(td, RouteType.Chute, "Network", input: false);
            for (var n = 0; n < made.Elements.Count; n++)
            {
                var to = partOf[n];
                var d = c.DefOf(to);
                if (n == k || d.Role != PartRole.Storage || d.IsTerminal || !made.Elements[n].Fn.StartsWith(StoreFn, StringComparison.Ordinal))
                    continue;
                var toPort = ConstructRoutes.FirstChutePort(d, input: true);
                if (ConstructRoutes.CheckEnds(world, c, RouteType.Chute, from, fromPort, CRoute.NoParent, 0, default, 0, to, toPort) is { } no)
                {
                    Console.WriteLine($"[design] a chute from {made.Elements[k].Id}'s Network to {made.Elements[n].Id} of \"{made.E.Name}\" is refused: {no}");
                    if (c.RouteCount >= Construct.MaxRoutes)
                        return laid;
                    continue;
                }
                // (straight, with a node every RelayStep, as the systems' wires go through relays: a link's segment reaches at most 8 m, and a player
                // blueprint or a paste of the ship checks it again)
                var (pa, pb) = (ConstructRoutes.PortPoint(c, from, fromPort, RouteType.Chute), ConstructRoutes.PortPoint(c, to, toPort, RouteType.Chute));
                var hops = Math.Min((int)MathF.Ceiling(Vector3.Distance(pa, pb) / RelayStep), Construct.MaxNodesPerRoute + 1);
                Span<CRouteNode> nodes = stackalloc CRouteNode[Math.Max(0, hops - 1)];
                for (var h = 1; h < hops; h++)
                    nodes[h - 1] = new CRouteNode { Pos = ConstructWorld.Quantise(Vector3.Lerp(pa, pb, h / (float)hops)), Host = (ushort)from };
                if (c.RouteNodeCount + nodes.Length + 1 > Construct.MaxRouteNodes || ConstructRoutes.Add(world, c, RouteType.Chute, from, fromPort, CRoute.NoParent, 0, default, nodes, to, toPort) < 0)
                {
                    Console.WriteLine($"[design] \"{made.E.Name}\": no room for another chute, {made.Elements[k].Id} reaches {laid} stores");
                    return laid;
                }
                laid++;
            }
        }
        return laid;
    }
}

public sealed partial class ConstructPartDef
{
    /// <summary>A design's storage bin (DesignParts.Storage.cs): a Storage Volume whose walls and floor are its own solid boxes, so they seal every face but the top (ConstructSeal), as a walled one's do.</summary>
    public bool DesignWalled;

    /// <summary>A design's hull band (its skin's plates: DesignParts.PartOf). A module socket the design itself made passes it in its room
    /// (ModuleSockets.InRoom): the designer's collar stands where the skin would be cut.</summary>
    public bool DesignBand;
}
