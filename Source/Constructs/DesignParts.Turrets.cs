using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Design parts, the module sockets (Sean, 2026-11-30: "the Ship Designer names a weapon design per socket"). A Module socket S or M
/// (<see cref="PieceWeapons.Mount.Module"/>) is the game's Round Module Socket 2 m or 3 m, in Opening style, set to take a turret: its element
/// starts from that part's def (<see cref="ModSockFinish"/> keeps its module socket, its pass-through ports and its settings, moved into the
/// element's frame), collides as the plate's own solid ring (its middle open), and draws as the designer draws it (that part: PieceWeapons.GamePartOf). Its plate's face is on the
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
    private const float DesignBlankProud = 0.008f; // (PieceWeapons.ModuleFaceProud: the plate's face over the skin, as the designer draws it)

    /// <summary>A module socket piece's element: the game's socket part, turned to the skin, its plate's solid frame, and the module it takes.</summary>
    private static void ModuleSocket(in PieceAt a, PieceWeapons.Mount k)
    {
        var part = PieceWeapons.SocketName(k)!;
        if (ConstructParts.Find(part) is not { ModPart: ModPart.Socket } t || t.ModSocket < 0)
        {
            Console.WriteLine($"[design] REFUSED the {a.P.Kind} {a.E.Id}: its game part \"{part}\" isn't a loaded module socket; it is made as structure");
            return;
        }
        var e = a.E;
        // The part's own axes: its mount's square frame (DesignSocketPads.MountFrame, as the designer draws it), its +y out of the skin, its +z
        // along the ship, or back along it for a hardpoint (its guns fire along the socket's -z: PieceWeapons.PartAxes).
        var (fx, fy, fz) = DesignSocketPads.MountFrame(a.W);
        var (_, py, pz) = PieceWeapons.PartAxes(k);
        Vector3 F(double[] v) => V(fx) * (float)v[0] + V(fy) * (float)v[1] + V(fz) * (float)v[2];
        var y = Vector3.Normalize(F(py));
        var z = Vector3.Normalize(F(pz));
        e.Rot = Facing(z, y);
        var q = Rot24.Quat(e.Rot);
        // (laid out square here; DesignParts.Pieces.cs TiltPlate turns it onto the skin on a freeform weld, as the designer draws it)
        if (MathF.Abs(a.S - 1) > 0.01f)
            Console.WriteLine($"[design] the {a.P.Kind} {e.Id} is drawn at size {a.S:0.##}: its socket is the game's {part}");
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
        (e.SocketPart, e.SocketTakes) = (part, k.Takes);
        (e.Turret, e.TurretJson) = (a.P.Module, a.P.ModuleDesign);
        e.SocketDepth = SocketDepthOf(a.P.Module, a.P.ModuleDesign, k);
        if (k.Takes == "launcher")
            return; // (a missile battery carries its own missiles and reloads: no rounds fed)
        // Its rounds: a hidden ammo store beside the socket's room, just in under the skin, fed into the plate's Ammo A (SocketFeeds), as
        // --weapon-check's stand feeds its socket; moved into a Shell magazine that feeds this socket when the design has one (SocketMagazines).
        // (by the skin's own normal: the store stays on the body while the plate may be turned onto the skin, TiltPlate)
        var n = Vector3.Normalize(a.Y);
        var x = a.X - n * Vector3.Dot(a.X, n);
        x = x.LengthSquared() > 1e-6f ? Vector3.Normalize(x) : Vector3.Cross(n, z);
        var sh = SockStoreHalf(k.Module);
        var sm = a.O - n * (SockStoreUnder + sh.Y) + x * ((float)k.Module * 0.5f + SockStoreAside + sh.X);
        a.Els.Add(new Element { Id = e.Id + ".ammo", Kind = "ammo", Name = "ammo store", Fn = SockStoreFn, Kg = SockStoreKg, BoxMin = sm - sh, BoxMax = sm + sh, StoreAt = sm, NoCollider = true, FeedInto = a.At, TurretJson = a.P.ModuleDesign });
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
    private static Vector3 SockStoreHalf(double module) => module >= 3 ? new Vector3(0.35f, 0.25f, 0.35f) : new Vector3(0.25f, 0.2f, 0.25f);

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
        // (the rounds its socket's gun is designed to fire, Weapon Designer brief 3: the store holds that type, so the gun loads it; read without the design's checks)
        var ammo = e.TurretJson.Length > 0 && WeaponDesign.FromJson(e.TurretJson, out _, check: false) is { Kit.Ammo.Length: > 0 } wd ? Array.IndexOf(ConstructAmmo.Types, wd.Kit.Ammo) : -1;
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
            CfgKey.AmmoType when ammo >= 0 => c.Copy(dflt: ammo),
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
            // (in the body's rest frame: a plate turned onto the skin rides a freeform segment of its own, DesignParts.Pieces.cs TiltPlate)
            var (pa, pb) = (c.ToRest(c.Parts[from].Seg, ConstructRoutes.PortPoint(c, from, fromPort, RouteType.Feed)), c.ToRest(c.Parts[to].Seg, ConstructRoutes.PortPoint(c, to, toPort, RouteType.Feed)));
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

    /// <summary>
    /// A design's feed from a module socket's hidden store (under the skin beside the socket's room) into its plate's Ammo A: in the hull, so
    /// drawn only while the linking tool is out, as the design's wires and chutes are. On the skin it showed as dark bars and a red strip
    /// through the plate's skirt (Sean's PC, 2026-12-05).
    /// </summary>
    public static bool HiddenFeed(Construct c, in CRoute r) =>
        r.Type == RouteType.Feed && r.Parent == CRoute.NoParent && c.HasDesign && r.From < c.PartCount && r.To < c.PartCount
        && c.Parts[r.To].D.ModSocket >= 0 && c.Parts[r.From].D.Name == SockStorePart;

    /// <summary>Server, once the body is rebuilt: each socket's store filled with rounds to its room, as a spawned ship's ammo boxes come full.</summary>
    private static void FillSocketStores(ConstructWorld world, Construct c, Made made, int[] partOf)
    {
        var ammo = (byte)RecyclingTable.Current.IdOf(ConstructAmmo.Material);
        for (var k = 0; k < made.Elements.Count; k++)
            if (made.Elements[k].Fn == SockStoreFn)
            {
                var put = world.Deposit(c, partOf[k], ConstructStorage.Capacity(c, partOf[k]), ammo);
                Console.WriteLine($"[design] \"{made.E.Name}\": the ammo store {made.Elements[k].Id} holds {put * ConstructAmmo.RoundsPerUnit} rounds of {ConstructAmmo.Types[ConstructAmmo.TypeOf(c, partOf[k])]}, at ({made.Elements[k].Origin.X:0.00} {made.Elements[k].Origin.Y:0.00} {made.Elements[k].Origin.Z:0.00})");
            }
    }

    /// <summary>
    /// The depth a module socket's Opening is set to. A turret: a shipped turret's own; a player's design, the shipped turret's of its size
    /// deepened by how much further its works reach (a sized ring's foot, more segments, a taller loader: <see cref="WeaponDesign.TurretReach"/>,
    /// worked out from its pieces' sizes), to the socket's depth steps and at most its deepest; else the shipped turret's of the socket's
    /// size. A spinal gun or a missile battery: the shipped one's (PieceWeapons.ModuleDepth); the fit deepens it when a design reaches
    /// further (<see cref="FitTurrets"/>). A hardpoint: none, its guns stand proud. A player's design is never built here: element making
    /// can run off the game thread (a station's blueprint parse), where a build would share the game thread's static scratch, and the design
    /// is read without its refusal (which may press parts). The fit on the host still refuses one that doesn't go (FitTurrets).
    /// </summary>
    private static float SocketDepthOf(string name, string json, PieceWeapons.Mount k)
    {
        if (k.Takes != "turret")
            return (float)(k.Takes == "spinal" && WeaponDesign.Shipped.FirstOrDefault(s => s.Design.Name == name && s.Design.Mount == WeaponMount.Spinal) is { } sp ? sp.Depth : PieceWeapons.ModuleDepth(k));
        var d = (int)k.Module;
        if (name.Length > 0 && WeaponDesign.Shipped.FirstOrDefault(s => s.Design.Name == name && s.Design.D == d && s.Design.Mount == WeaponMount.Turret) is { } sh)
            return (float)sh.Depth;
        if (json.Length > 0 && WeaponDesign.FromJson(json, out _, check: false) is { Mount: WeaponMount.Turret } wd && wd.D == d)
            return wd.TurretDepth();
        return (float)(WeaponDesign.Shipped.FirstOrDefault(s => s.Design.D == d && s.Design.Mount == WeaponMount.Turret)?.Depth ?? 1.25);
    }

    /// <summary>A module socket's kind and style for the module it takes: a missile battery's socket takes any module (a battery reads as a
    /// missile one, not a turret), every gun's a turret's; a hardpoint's guns stand Proud, the rest go back through the plate (Opening).</summary>
    private static (ModKind Kind, ModStyle Style) SocketSet(string takes) =>
        (takes switch { "launcher" => ModKind.Generic, EngineTakes => ModKind.Engine, _ => ModKind.Turret }, takes == "hardpoint" ? ModStyle.Proud : ModStyle.Through); // (an engine's: DesignParts.Engines.cs)

    /// <summary>A module socket's part: its module socket, ports and settings moved into the element's frame (its turn is the part's).</summary>
    private static void ModSockFinish(Element e, ConstructPartDef def)
    {
        var t = ConstructParts.Need(e.SocketPart);
        var o = e.StoreAt;
        if (float.IsNaN(o.X))
            return;
        def.Sockets = [def.Sockets[0], t.Sockets[t.ModSocket] with { At = o + t.Sockets[t.ModSocket].At }]; // (the welds' one, then the plate's face)
        def.ModSocket = 1;
        // Its blanking cover, moved as the face is and drawn in play while the socket is empty (ConstructRender.DrawSocketBlanks). The skin
        // isn't cut under a design's socket, so the lid stands as far over it as the designer draws the plate's face (PieceWeapons.ModuleFaceProud).
        def.Petals = e.Petals; // (an engine's Petals shroud, drawn as it runs: ConstructRender.DrawPetals)
        def.Blank = t.Blank is { } b ? b with { At = o + b.At + ConstructParts.DirVector(b.Dir) * DesignBlankProud } : null;
        def.NamedPorts = [.. t.NamedPorts.Select(n => new NamedPort
        {
            Name = n.Name, Type = n.Type, In = n.In, Out = n.Out, Socket = -1, At = o + n.At, Face = n.Face, Fluid = n.Fluid, NoEffect = n.NoEffect,
            Byte = n.Byte, Implicit = n.Implicit, Opening = n.Opening, OnBed = n.OnBed,
        })];
        def.Config = [.. def.Config.Select(c => c.Id switch
        {
            CfgKey.ModKind => c.Copy(dflt: (float)SocketSet(e.SocketTakes).Kind),
            CfgKey.ModStyle => c.Copy(dflt: (float)SocketSet(e.SocketTakes).Style), // (the Opening style: a turret's trunk goes back through the plate; Proud: a hardpoint's guns stand on it)
            CfgKey.ModDepth => c.Copy(dflt: Math.Clamp(MathF.Ceiling(e.SocketDepth / c.Step - 0.001f) * c.Step, c.Min, c.Max)),
            _ => c,
        })];
    }

    /// <summary>
    /// Server, once a design's body is built: each module socket's module (a turret, a hardpoint's guns, a missile battery, a spinal gun)
    /// built from its design and fitted onto its socket by the socket's own rules, a step a module. Creative only: in Survival the socket stays
    /// empty for a works to supply (logged). A socket in Opening style is deepened first when the module reaches further back than it is set
    /// (a player's spinal gun or launcher: PieceWeapons.ModuleDepth is the shipped one's). A module that can't be made or fitted is logged
    /// and left out; the ship is built either way.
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
            if (si < 0)
            {
                Console.WriteLine($"[design] REFUSED the {e.Turret} on {e.Id} of \"{made.E.Name}\": its plate is no module socket");
                continue;
            }
            if (ModuleBlueprintFor(e.Turret, e.TurretJson, e.SocketTakes, c.ModSockets[si], out var why) is not { } bp)
            {
                Console.WriteLine($"[design] REFUSED the {e.Turret} on {e.Id} of \"{made.E.Name}\": {why}");
                continue;
            }
            c.SocketAt(plate, c.DefOf(plate).ModSocket, out var faceAt, out var faceDir);
            ModuleSockets.FrameWorld(c, plate, out var frameRot, out var framePos); // (a plate turned onto the skin: its own frame, ModuleSockets.TiltSeg)
            var pos = framePos + Vector3.Transform(faceAt + ConstructParts.DirVector(faceDir) * 1.5f, frameRot);
            var body = ConstructBuild.Build(world, bp, pos, frameRot, out var whyNot);
            if (body == null)
            {
                Console.WriteLine($"[design] REFUSED the {e.Turret} on {e.Id} of \"{made.E.Name}\": it doesn't build ({whyNot})");
                continue;
            }
            body.Rebuild();
            var plug = ConstructEdits.RootPlug(body);
            var guns = body.GunCount;
            if (plug >= 0 && c.ModSockets[si].Style == ModStyle.Through)
                si = DeepenFor(c, si, plate, body, plug, e, made);
            var no = plug < 0 ? "it has no plug at its root" : (edits ??= new ConstructEdits()).FitBody(world, 255, c, si, body, plug);
            if (no != null)
            {
                Console.WriteLine($"[design] REFUSED the {e.Turret} on {e.Id} of \"{made.E.Name}\": it won't fit ({no})");
                world.Remove(body);
                continue;
            }
            var s = c.ModSockets[si]; // (current: the merge rebuilt the ship)
            Console.WriteLine($"[design] \"{made.E.Name}\": fitted the {e.Turret} on {e.Id} (a {e.SocketPart}, {s.Style} {s.Depth:0.00} m deep): {bp.Steps.Count} parts, {guns} gun(s), module {s.Module}");
            yield return k;
        }
    }

    /// <summary>
    /// A socket in Opening style deepened, in its depth steps up to its deepest, when the module about to go in reaches further back behind
    /// its plug than the socket is set (as --weapon-check sets its stand's: the plug's rest frame, its face at y 0). Returns the socket's
    /// index again (the rebuild may move it).
    /// </summary>
    private static int DeepenFor(Construct c, int si, int plate, Construct body, int plug, Element e, Made made)
    {
        var mi = ModuleSockets.ModuleOfPart(body, plug);
        if (mi < 0)
            return si;
        var d = c.DefOf(plate);
        var t = ModuleSocketTable.Current;
        var need = MathF.Min(t.MostDepth(d, ModStyle.Through), MathF.Ceiling((-body.Modules[mi].Min.Y + 0.1f) / t.DepthStep) * t.DepthStep);
        if (need <= c.ModSockets[si].Depth + 1e-3f || d.CfgSlot[(int)CfgKey.ModDepth] is not (var slot and >= 0))
            return si;
        ConstructConfig.Set(ref c.Parts[plate], d, slot, need);
        c.Dirty = true;
        c.Rebuild();
        Console.WriteLine($"[design] \"{made.E.Name}\": the {e.SocketPart} {e.Id} is set {need:0.00} m deep for the {e.Turret}'s works");
        return ModuleSockets.SocketOfPlate(c, plate) is var again and >= 0 ? again : si;
    }

    /// <summary>
    /// A module's blueprint for socket <paramref name="s"/> (its kind of module, <paramref name="takes"/>, a design file's mount): a player's
    /// design made again from its JSON here (its blueprint text is the host's, never a client's); else the shipped blueprint of that name (a
    /// shipped turret, spinal gun or missile battery); else a starting design of that name (WeaponDesign.Starts: the assembled turrets, the
    /// hardpoints) made from its design. Each must be of the socket's mount and fit its plate: a round one its diameter, a square one W x L.
    /// Null, with why not.
    /// </summary>
    private static ConstructBuild.Blueprint? ModuleBlueprintFor(string name, string json, string takes, in CModSocket s, out string why)
    {
        why = "";
        WeaponDesign? wd = null;
        if (json.Length > 0)
        {
            if ((wd = WeaponDesign.FromJson(json, out var bad)) is null || bad != null)
            {
                why = $"its design doesn't read: {bad}";
                return null;
            }
        }
        else if (ConstructBuild.FindBlueprint(name) is { Module: { } mb } shipped)
        {
            var mount = WeaponDesign.Shipped.FirstOrDefault(x => x.Design.Name == name)?.Design.Mount ?? WeaponDesign.Starts.FirstOrDefault(x => x.Name == name)?.Mount;
            if (mount is not { } m || WeaponDesign.MountNames[(int)m] != takes)
            {
                why = $"the {name} is no {takes} module (a {s.Wm:0.#} m socket here takes a {takes})";
                return null;
            }
            if (mb.Round != s.Round || mb.W != s.W || mb.L != s.L)
            {
                why = $"the {name} is a {(mb.Round ? $"{mb.W} m round" : $"{mb.W}x{mb.L}")} module, for a {ModuleSocketTable.SizeText(s)} socket";
                return null;
            }
            return shipped;
        }
        else if ((wd = WeaponDesign.Starts.FirstOrDefault(x => x.Name == name)?.Copy()) is null)
        {
            why = "no shipped module or starting design of that name (a player's design travels as its JSON)";
            return null;
        }
        if (wd.Refusal() is { } refused)
        {
            why = $"its design is refused: {refused}";
            return null;
        }
        if (WeaponDesign.MountNames[(int)wd.Mount] != takes)
        {
            why = $"it is a {WeaponDesign.MountNames[(int)wd.Mount]} design, and this socket takes a {takes}";
            return null;
        }
        if (wd.Round != s.Round || wd.W != s.W || wd.L != s.L)
        {
            why = $"it is made for a {wd.SocketName}, and this socket is a {ModuleSocketTable.SizeText(s)} socket";
            return null;
        }
        var depth = wd.Mount == WeaponMount.Turret ? SocketDepthOf("", json.Length > 0 ? json : wd.ToJson(), PieceWeapons.Mounts.First(k => k.Takes == "turret" && k.Module == wd.D)) : s.Depth;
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
}
