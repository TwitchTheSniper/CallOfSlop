using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Design parts, the module sockets (Sean, 2026-11-30: "the Ship Designer names a weapon design per socket"). A Module socket S, M, L or XL
/// (<see cref="PieceWeapons.Mount.Module"/>) is the game's Round Module Socket 2, 3, 4 or 6 m, in Opening style, set to take a turret: its element
/// starts from that part's def (<see cref="ModSockFinish"/> keeps its module socket, its pass-through ports and its settings, moved into the
/// element's frame), collides as the plate's own solid ring (its middle open), and draws as the designer's collar. Its plate's face is on the
/// skin, square to the ship's nearest way (a module's turn is a Rot24). The turret named on the piece (<see cref="Piece.Module"/>: a shipped
/// "Module Turret S/M", or a player's Weapon Designer design carried as its JSON in <see cref="Piece.ModuleDesign"/>) is built on the host
/// from that design, never from a client's blueprint text, and fitted by the socket's own rules (<see cref="ConstructEdits.FitBody"/>) once
/// the body is built (<see cref="FitTurrets"/>, a step a turret). In Survival the socket stays empty for a works to supply (logged). The
/// skin is not cut under it: the design's own skin is passed in the socket's room (ModuleSockets.InRoom, ConstructPartDef.DesignBand).
/// The plate is one of the systems pass's guns (DesignParts.Systems.cs): a director's wire into its Data 1 reaches the turret's guns
/// through the plug (ModuleSockets.PassWires), so they lay and fire as a turret ring's do. Its rounds come from a hidden Ammo Container
/// beside its room (or in a Shell magazine that feeds it: <see cref="SocketMagazines"/>), linked into the plate's Ammo A
/// (<see cref="SocketFeeds"/>), as --weapon-check's stand feeds its socket. Not yet: the Planner Console ordering turrets, a shipyard's price for them.
/// </summary>
public static partial class DesignParts
{
    private const string ModSockFn = "modsock";

    /// <summary>A module socket piece's element: the game's socket part, turned to the skin, its plate's solid ring, and the turret it takes.</summary>
    private static void ModuleSocket(in PieceAt a, PieceWeapons.Mount k)
    {
        var part = $"Round Module Socket {k.Module:0} m";
        if (ConstructParts.Find(part) is not { ModPart: ModPart.Socket } t || t.ModSocket < 0)
        {
            Console.WriteLine($"[design] REFUSED the {a.P.Kind} {a.E.Id}: its game part \"{part}\" isn't a loaded module socket; it is made as structure");
            return;
        }
        var e = a.E;
        var y = Vector3.Normalize(a.Y);
        var z = a.Z - y * Vector3.Dot(a.Z, y);
        z = z.LengthSquared() > 1e-6f ? Vector3.Normalize(z) : Vector3.Cross(Vector3.UnitX, y);
        e.Rot = Facing(z, y);
        var q = Rot24.Quat(e.Rot);
        var tilt = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Transform(Vector3.UnitY, q), y), -1, 1)) * 180 / MathF.PI;
        if (tilt > 15)
            Console.WriteLine($"[design] the {a.P.Kind} {e.Id} stands {tilt:0} degrees off the ship's axes: its socket faces the nearest way");
        if (MathF.Abs(a.S - 1) > 0.01f)
            Console.WriteLine($"[design] the {a.P.Kind} {e.Id} is drawn at size {a.S:0.##}: its socket is the game's {k.Module:0} m one");
        // The part's origin, so its module socket's face is on the skin at the piece's foot (past its recess).
        var at = a.O - Vector3.Transform(t.Sockets[t.ModSocket].At, q);
        var boxes = new List<ElementBox>();
        for (var b = 0; b < t.SolidBoxes; b++)
        {
            var mid = at + Vector3.Transform(t.Boxes[b].Center, q);
            var half = Rot24.ApplyHalf(e.Rot, t.Boxes[b].Half);
            boxes.Add(new ElementBox(mid - half, mid + half));
        }
        e.Boxes = boxes;
        e.Hulls = []; // (its plate's ring collides: a hull over the collar would close the opening the turret goes through)
        e.Points = null;
        e.Runs = null;
        e.Kg = t.Mass;
        e.Fn = ModSockFn;
        (e.StoreAt, e.StoreScale) = (at, 1f);
        e.SocketPart = part;
        (e.Turret, e.TurretJson) = (a.P.Module, a.P.ModuleDesign);
        e.SocketDepth = SocketDepthOf(a.P.Module, a.P.ModuleDesign, (int)k.Module);
        // Its rounds: a hidden ammo store beside the socket's room, just in under the skin, fed into the plate's Ammo A (SocketFeeds), as
        // --weapon-check's stand feeds its socket; moved into a Shell magazine that feeds this socket when the design has one (SocketMagazines).
        var x = a.X - y * Vector3.Dot(a.X, y);
        x = x.LengthSquared() > 1e-6f ? Vector3.Normalize(x) : Vector3.Cross(y, z);
        var sh = SockStoreHalf(k.Module);
        var sm = a.O - y * (SockStoreUnder + sh.Y) + x * ((float)k.Module * 0.5f + SockStoreAside + sh.X);
        a.Els.Add(new Element { Id = e.Id + ".ammo", Kind = "ammo", Name = "ammo store", Fn = SockStoreFn, Kg = SockStoreKg, BoxMin = sm - sh, BoxMax = sm + sh, StoreAt = sm, NoCollider = true, FeedInto = a.At });
        Weld(a.Els, a.At, a.Els.Count - 1);
    }

    // ---- The socket's ammo ----------------------------------------------------------------------------------------------------------

    private const string SockStoreFn = "sockammo";
    private const string SockStorePart = "Ammo Container"; // (the game's sized ammo store, as --weapon-check's stand has: its Ammo out feeds a plate's Ammo A)
    private const float SockStoreKg = 20f; // (the Ammo Container's own; its rounds weigh as bulk)
    private const float SockStoreUnder = 0.1f, SockStoreAside = 0.15f; // m: under the skin, and out past the socket's room
    private const float MagazineStore = 1.0f; // m: a Shell magazine's store, a cube inside its 2 m drum (4,000 rounds)

    /// <summary>
    /// A module socket's hidden store's half size by the socket's size: a 2 m socket's 0.5 x 0.4 x 0.5 m (about 400 rounds, an Ammo Box's
    /// and a third), a 3 m's 0.7 x 0.5 x 0.7 m (about 980); Recycling.json's binUnitsPerCubicMetre times ConstructAmmo.RoundsPerUnit.
    /// </summary>
    private static Vector3 SockStoreHalf(double module) => module switch
    {
        >= 6 => new Vector3(0.7f, 0.5f, 0.7f), // (an XL's: a giant gun's round is many standard rounds a shot)
        >= 4 => new Vector3(0.5f, 0.35f, 0.5f),
        >= 3 => new Vector3(0.35f, 0.25f, 0.35f),
        _ => new Vector3(0.25f, 0.2f, 0.25f),
    };

    /// <summary>
    /// A Shell magazine (PieceWeapons.Feeders) that feeds a module socket (PieceDocking.FeedOf: the one it links to, else the nearest
    /// weapon) takes that socket's store: the store moves into the magazine's drum, a <see cref="MagazineStore"/> m cube, and feeds the
    /// plate from there. The nearest copy of the magazine to the socket's copy (a mirrored or paired piece's twin feeds its own twin).
    /// </summary>
    private static void SocketMagazines(Steps st)
    {
        var els = st.Els;
        for (var i = 0; i < els.Count; i++)
        {
            if (els[i].Fn != SockStoreFn || els[i].FeedInto < 0 || PieceOfElement(st.D, els[els[i].FeedInto].Id) is not { } sock)
                continue;
            var at = Mid(els[els[i].FeedInto]);
            var best = -1;
            for (var m = 0; m < els.Count; m++)
                if (els[m].Kind == "piece" && els[m].Name == "Shell magazine" && PieceOfElement(st.D, els[m].Id) is { } mag && PieceDocking.FeedOf(st.D, mag) == sock
                    && (best < 0 || Vector3.DistanceSquared(Mid(els[m]), at) < Vector3.DistanceSquared(Mid(els[best]), at)))
                    best = m;
            if (best < 0)
                continue;
            var mid = Mid(els[best]);
            var half = new Vector3(MagazineStore * 0.5f);
            (els[i].BoxMin, els[i].BoxMax, els[i].StoreAt) = (mid - half, mid + half, mid);
            Weld(els, best, i);
            Console.WriteLine($"[design] \"{st.D.Name}\": the module socket {els[els[i].FeedInto].Id} is fed from the Shell magazine {els[best].Id}");
        }
    }

    /// <summary>The piece an element of a piece stands for (its id "p{index}" or "p{index}.{copy}"), or null.</summary>
    private static Piece? PieceOfElement(ShipDesign d, string id)
    {
        if (id.Length < 2 || id[0] != 'p')
            return null;
        var dot = id.IndexOf('.');
        return int.TryParse(dot < 0 ? id.AsSpan(1) : id.AsSpan(1, dot - 1), out var pi) && pi >= 0 && pi < d.Pieces.Count ? d.Pieces[pi] : null;
    }

    /// <summary>A socket's store's part: the Ammo Container, its box the element's (its settings' defaults), its ports moved to the box, walled as a design bin is.</summary>
    private static void SockStoreFinish(Element e, ConstructPartDef def)
    {
        var o = e.StoreAt;
        if (float.IsNaN(o.X))
            return;
        var size = e.BoxMax - e.BoxMin;
        def.NamedPorts = [.. ConstructParts.Need(SockStorePart).NamedPorts.Select(n => new NamedPort
        {
            Name = n.Name, Type = n.Type, In = n.In, Out = n.Out, Socket = -1, Face = n.Face, Fluid = n.Fluid, NoEffect = n.NoEffect,
            Byte = n.Byte, Implicit = n.Implicit, Opening = n.Opening, OnBed = n.OnBed,
            At = o + (n.Type == RouteType.Feed ? new Vector3(0, size.Y * 0.5f, 0) : new Vector3(0, 0, size.Z * 0.5f)), // (its Ammo out on its top, its Chute in on its +z)
        })];
        def.Config = [.. def.Config.Select(c => c.Id switch
        {
            CfgKey.SizeX => c.Copy(dflt: Math.Clamp(size.X, c.Min, c.Max)),
            CfgKey.SizeY => c.Copy(dflt: Math.Clamp(size.Y, c.Min, c.Max)),
            CfgKey.SizeZ => c.Copy(dflt: Math.Clamp(size.Z, c.Min, c.Max)),
            CfgKey.AtX => c.Copy(dflt: Math.Clamp(o.X, c.Min, c.Max)),
            CfgKey.AtY => c.Copy(dflt: Math.Clamp(o.Y, c.Min, c.Max)),
            CfgKey.AtZ => c.Copy(dflt: Math.Clamp(o.Z, c.Min, c.Max)),
            _ => c,
        })];
        def.DesignWalled = true; // (sealed but its top, as a design's bin: nothing pours out of it)
    }

    /// <summary>
    /// Server, as the body is built: each module socket's store's Ammo out linked into its plate's Ammo A (straight, a node every
    /// <see cref="RelayStep"/>, as the Smart Terminals' chutes go), so a fitted turret's trunk takes its rounds through plate and plug
    /// (ModuleSockets.PassThrough) as on --weapon-check's stand. Returns how many it laid.
    /// </summary>
    private static int SocketFeeds(ConstructWorld world, Construct c, Made made, int[] partOf)
    {
        var laid = 0;
        for (var k = 0; k < made.Elements.Count; k++)
        {
            var e = made.Elements[k];
            if (e.Fn != SockStoreFn || e.FeedInto < 0)
                continue;
            var (from, to) = (partOf[k], partOf[e.FeedInto]);
            if (!ConstructRoutes.TryPortByName(c.DefOf(from), RouteType.Feed, "Ammo out", input: false, out var fromPort)
                || !ConstructRoutes.TryPortByName(c.DefOf(to), RouteType.Feed, "Ammo A", input: true, out var toPort))
            {
                Console.WriteLine($"[design] REFUSED the ammo feed from {e.Id} of \"{made.E.Name}\": its store or its plate has no Ammo out or Ammo A port");
                continue;
            }
            if (ConstructRoutes.CheckEnds(world, c, RouteType.Feed, from, fromPort, CRoute.NoParent, 0, default, 0, to, toPort) is { } no)
            {
                Console.WriteLine($"[design] REFUSED the ammo feed from {e.Id} of \"{made.E.Name}\": {no}");
                continue;
            }
            var (pa, pb) = (ConstructRoutes.PortPoint(c, from, fromPort, RouteType.Feed), ConstructRoutes.PortPoint(c, to, toPort, RouteType.Feed));
            var hops = Math.Min((int)MathF.Ceiling(Vector3.Distance(pa, pb) / RelayStep), Construct.MaxNodesPerRoute + 1);
            Span<CRouteNode> nodes = stackalloc CRouteNode[Math.Max(0, hops - 1)];
            for (var h = 1; h < hops; h++)
                nodes[h - 1] = new CRouteNode { Pos = ConstructWorld.Quantise(Vector3.Lerp(pa, pb, h / (float)hops)), Host = (ushort)from };
            if (c.RouteNodeCount + nodes.Length + 1 > Construct.MaxRouteNodes || ConstructRoutes.Add(world, c, RouteType.Feed, from, fromPort, CRoute.NoParent, 0, default, nodes, to, toPort) < 0)
            {
                Console.WriteLine($"[design] REFUSED the ammo feed from {e.Id} of \"{made.E.Name}\": no room for another link");
                return laid;
            }
            laid++;
        }
        return laid;
    }

    /// <summary>Server, once the body is rebuilt: each socket's store filled with rounds to its room, as a spawned ship's ammo boxes come full.</summary>
    private static void FillSocketStores(ConstructWorld world, Construct c, Made made, int[] partOf)
    {
        var ammo = (byte)RecyclingTable.Current.IdOf(ConstructAmmo.Material);
        for (var k = 0; k < made.Elements.Count; k++)
            if (made.Elements[k].Fn == SockStoreFn)
            {
                var put = world.Deposit(c, partOf[k], ConstructStorage.Capacity(c, partOf[k]), ammo);
                Console.WriteLine($"[design] \"{made.E.Name}\": the ammo store {made.Elements[k].Id} holds {put * ConstructAmmo.RoundsPerUnit} rounds, at ({made.Elements[k].Origin.X:0.00} {made.Elements[k].Origin.Y:0.00} {made.Elements[k].Origin.Z:0.00})");
            }
    }

    /// <summary>
    /// The depth a module socket's Opening is set to: a shipped turret's own; a player's design, the shipped turret's of its size deepened by
    /// how much further its works reach (a sized ring's foot, more segments, a taller loader: <see cref="WeaponDesign.TurretReach"/>, worked
    /// out from its pieces' sizes), to the socket's depth steps and at most its deepest; else the shipped turret's of the socket's size. A
    /// player's design is never built here: element making can run off the game thread (a station's blueprint parse), where a turret build
    /// would share the game thread's static scratch, and the design is read without its refusal (which may press parts). The fit on the
    /// host still refuses one that doesn't go (FitTurrets).
    /// </summary>
    private static float SocketDepthOf(string name, string json, int d)
    {
        if (name.Length > 0 && WeaponDesign.Shipped.FirstOrDefault(s => s.Design.Name == name && s.Design.D == d && s.Design.Mount == WeaponMount.Turret) is { } sh)
            return (float)sh.Depth;
        if (json.Length > 0 && WeaponDesign.FromJson(json, out _, check: false) is { Mount: WeaponMount.Turret } wd && WeaponDesign.TurretIndex(wd.Size) >= 0 && wd.D == d)
            return wd.TurretDepth();
        return (float)(WeaponDesign.Shipped.FirstOrDefault(s => s.Design.D == d && s.Design.Mount == WeaponMount.Turret)?.Depth ?? 1.25);
    }

    /// <summary>A module socket's part: its module socket, ports and settings moved into the element's frame (its turn is the part's).</summary>
    private static void ModSockFinish(Element e, ConstructPartDef def)
    {
        var t = ConstructParts.Need(e.SocketPart);
        var o = e.StoreAt;
        if (float.IsNaN(o.X))
            return;
        def.Sockets = [def.Sockets[0], t.Sockets[t.ModSocket] with { At = o + t.Sockets[t.ModSocket].At }]; // (the welds' one, then the plate's face)
        def.ModSocket = 1;
        def.NamedPorts = [.. t.NamedPorts.Select(n => new NamedPort
        {
            Name = n.Name, Type = n.Type, In = n.In, Out = n.Out, Socket = -1, At = o + n.At, Face = n.Face, Fluid = n.Fluid, NoEffect = n.NoEffect,
            Byte = n.Byte, Implicit = n.Implicit, Opening = n.Opening, OnBed = n.OnBed,
        })];
        def.Config = [.. def.Config.Select(c => c.Id switch
        {
            CfgKey.ModKind => c.Copy(dflt: (float)ModKind.Turret),
            CfgKey.ModStyle => c.Copy(dflt: (float)ModStyle.Through), // (the Opening style: the turret's trunk goes back through the plate)
            CfgKey.ModDepth => c.Copy(dflt: Math.Clamp(MathF.Ceiling(e.SocketDepth / c.Step - 0.001f) * c.Step, c.Min, c.Max)),
            _ => c,
        })];
    }

    /// <summary>
    /// Server, once a design's body is built: each module socket's turret built from its design and fitted onto its socket, a step a turret.
    /// Creative only: in Survival the socket stays empty for a works to supply (logged). A turret that can't be made or fitted is logged and
    /// left out; the ship is built either way.
    /// </summary>
    private static IEnumerable<int> FitTurrets(ConstructWorld world, Construct c, Made made, int[] partOf)
    {
        ConstructEdits? edits = null;
        for (var k = 0; k < made.Elements.Count; k++)
        {
            var e = made.Elements[k];
            if (e.Fn != ModSockFn || e.Turret.Length == 0)
                continue;
            if (!world.Creative)
            {
                Console.WriteLine($"[design] \"{made.E.Name}\": the {e.Turret} on {e.Id} isn't fitted in Survival: its socket stays empty for a works to supply");
                continue;
            }
            if (c.Dirty)
                c.Rebuild();
            var plate = partOf[k];
            var si = ModuleSockets.SocketOfPlate(c, plate);
            var size = c.DefOf(plate).ModW;
            if (si < 0)
            {
                Console.WriteLine($"[design] REFUSED the {e.Turret} on {e.Id} of \"{made.E.Name}\": its plate is no module socket");
                continue;
            }
            if (TurretBlueprint(e.Turret, e.TurretJson, size, out var why) is not { } bp)
            {
                Console.WriteLine($"[design] REFUSED the {e.Turret} on {e.Id} of \"{made.E.Name}\": {why}");
                continue;
            }
            c.SocketAt(plate, c.DefOf(plate).ModSocket, out var faceAt, out var faceDir);
            var pos = c.ToWorld(faceAt + ConstructParts.DirVector(faceDir) * 1.5f);
            var body = ConstructBuild.Build(world, bp, pos, c.Rot, out var whyNot);
            if (body == null)
            {
                Console.WriteLine($"[design] REFUSED the {e.Turret} on {e.Id} of \"{made.E.Name}\": it doesn't build ({whyNot})");
                continue;
            }
            body.Rebuild();
            var plug = ConstructEdits.RootPlug(body);
            var guns = body.GunCount;
            var no = plug < 0 ? "it has no plug at its root" : (edits ??= new ConstructEdits()).FitBody(world, 255, c, si, body, plug);
            if (no != null)
            {
                Console.WriteLine($"[design] REFUSED the {e.Turret} on {e.Id} of \"{made.E.Name}\": it won't fit ({no})");
                world.Remove(body);
                continue;
            }
            var s = c.ModSockets[si]; // (current: the merge rebuilt the ship)
            Console.WriteLine($"[design] \"{made.E.Name}\": fitted the {e.Turret} on {e.Id} (a Round Module Socket {size} m, Opening {s.Depth:0.00} m deep): {bp.Steps.Count} parts, {guns} gun(s), module {s.Module}");
            yield return k;
        }
    }

    /// <summary>
    /// A turret module's blueprint for a socket <paramref name="size"/> m across: a player's design made again from its JSON here (its
    /// blueprint text is the host's, never a client's), else the shipped blueprint of that name. Null, with why not.
    /// </summary>
    private static ConstructBuild.Blueprint? TurretBlueprint(string name, string json, int size, out string why)
    {
        why = "";
        if (json.Length > 0)
        {
            if (WeaponDesign.FromJson(json, out var bad) is not { } wd || bad != null)
            {
                why = $"its design doesn't read: {bad}";
                return null;
            }
            if (wd.Refusal() is { } refused)
            {
                why = $"its design is refused: {refused}";
                return null;
            }
            if (wd.Mount != WeaponMount.Turret)
            {
                why = $"it is a {wd.Mount} design, and a module socket takes a turret";
                return null;
            }
            if (wd.D != size)
            {
                why = $"it is a {wd.D} m turret, for a {size} m socket";
                return null;
            }
            var depth = SocketDepthOf("", json, size);
            try
            {
                return ConstructBuild.ParseBlueprint(wd.Text(depth), $"{wd.Name}.json");
            }
            catch (ConstructPartException ex)
            {
                why = $"its blueprint doesn't read: {ex.Message}";
                return null;
            }
        }
        if (ConstructBuild.FindBlueprint(name) is not { Module: { } mb } shipped)
        {
            why = "no shipped turret module of that name (a player's design travels as its JSON)";
            return null;
        }
        if (!WeaponDesign.Shipped.Any(s => s.Design.Name == name && s.Design.Mount == WeaponMount.Turret))
        {
            why = $"the {name} is no turret module (a module socket takes a turret)";
            return null;
        }
        if (!mb.Round || mb.W != size)
        {
            why = $"the {name} is not a {size} m round module";
            return null;
        }
        return shipped;
    }
}
