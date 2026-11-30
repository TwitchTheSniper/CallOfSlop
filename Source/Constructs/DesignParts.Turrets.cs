using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Design parts, the module sockets (Sean, 2026-11-30: "the Ship Designer names a weapon design per socket"). A Module socket S or M
/// (<see cref="PieceWeapons.Mount.Module"/>) is the game's Round Module Socket 2 m or 3 m, in Opening style, set to take a turret: its element
/// starts from that part's def (<see cref="ModSockFinish"/> keeps its module socket, its pass-through ports and its settings, moved into the
/// element's frame), collides as the plate's own solid ring (its middle open), and draws as the designer's collar. Its plate's face is on the
/// skin, square to the ship's nearest way (a module's turn is a Rot24). The turret named on the piece (<see cref="Piece.Module"/>: a shipped
/// "Module Turret S/M", or a player's Weapon Designer design carried as its JSON in <see cref="Piece.ModuleDesign"/>) is built on the host
/// from that design, never from a client's blueprint text, and fitted by the socket's own rules (<see cref="ConstructEdits.FitBody"/>) once
/// the body is built (<see cref="FitTurrets"/>, a step a turret). In Survival the socket stays empty for a works to supply (logged). The
/// skin is not cut under it: the design's own skin is passed in the socket's room (ModuleSockets.InRoom, ConstructPartDef.DesignBand).
/// Not yet: the ammo feed and fire wiring into a fitted turret, the Planner Console ordering turrets, a shipyard's price for them.
/// </summary>
public static partial class DesignParts
{
    private const string ModSockFn = "modsock";

    /// <summary>Turret designs' socket depths by their JSON (each found once by building the design loose: WeaponDesignCheck), capped.</summary>
    private static readonly Dictionary<string, float> TurretDepths = new(StringComparer.Ordinal);

    private const int MaxTurretDepths = 64;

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
    }

    /// <summary>The depth a module socket's Opening is set to: the turret design's (a shipped one's own, a player's from WeaponDesignCheck), else the shipped turret's of its size.</summary>
    private static float SocketDepthOf(string name, string json, int d)
    {
        var fallback = (float)(WeaponDesign.Shipped.FirstOrDefault(s => s.Design.D == d)?.Depth ?? 1.25);
        if (name.Length == 0)
            return fallback;
        if (json.Length == 0)
            return WeaponDesign.Shipped.FirstOrDefault(s => s.Design.Name == name) is { } sh ? (float)sh.Depth : fallback;
        lock (TurretDepths)
            if (TurretDepths.TryGetValue(json, out var have))
                return have;
        var depth = fallback;
        if (WeaponDesign.FromJson(json, out var why) is { } wd && why == null && wd.D == d)
        {
            var r = WeaponDesignCheck.Run(wd);
            if (r.Refused == null && r.Depth > 0)
                depth = (float)Math.Min(r.Depth, r.MostDepth);
        }
        lock (TurretDepths)
        {
            if (TurretDepths.Count >= MaxTurretDepths)
                TurretDepths.Clear();
            TurretDepths[json] = depth;
        }
        return depth;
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
            c.Rebuild();
            var s = c.ModSockets[si];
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
            if (wd.D != size)
            {
                why = $"it is a {wd.D} m turret, for a {size} m socket";
                return null;
            }
            var depth = SocketDepthOf(name, json, size);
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
        if (!mb.Round || mb.W != size)
        {
            why = $"the {name} is not a {size} m round module";
            return null;
        }
        return shipped;
    }
}
