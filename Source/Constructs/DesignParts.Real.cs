using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Design parts, the pieces built as the game's own parts (Sean, 2026-12-02; brief A: the table is <see cref="DesignRealParts"/>). A piece of a
/// table kind is the real part, as a catalogue part piece is (<see cref="AsReal"/>, <see cref="Element.Real"/>), so it works, saves, recycles,
/// draws, collides and goes over the wire as the loose part does:
/// <list type="bullet">
/// <item>In a room: its element is the part, at the place the room gives it (DesignSeats.PlaceOf: on the floor, or backed onto the nearest wall,
/// facing in), welded to the band it stands over as every piece is. The room's shell and the band are one rigid body and one circuit.</item>
/// <item>On the skin: its element is its pad (the designer's drawing, the part's drawing being the pad's leaf, left out), welded to its band; the
/// part is an element of its own on the pad's flat top, square to the ship, welded to the pad.</item>
/// </list>
/// Power: a part that draws power is on the ship's circuit by its welds (ConstructPower: a battery's or reactor's links reach every part of the
/// body), so nothing is wired by hand. Light: a real part isn't in the design's merged mesh, so it casts no shadow in the rooms' baked light
/// (ShipLightBake reads the design's looks only); it is lit as any part aboard is.
/// </summary>
public static partial class DesignParts
{
    /// <summary>This file's kinds: every kind in the table.</summary>
    private static void RegisterReal(KindTable k)
    {
        foreach (var r in DesignRealParts.Table)
            k.Piece(r.Kind, RealPiece);
    }

    /// <summary>
    /// What a room's real part keeps of the design's own wiring (brief B): a seat stays the systems' seat (<see cref="Element.Fn"/> "seat" and its
    /// role: the flight computer and the Fire Directors hang on it, DesignParts.Pieces.cs and .Systems.cs) with its role's Station setting
    /// (<see cref="Element.RealSetting"/>); a store stays a store for the Smart Terminals' chutes (DesignParts.Storage.cs). Nothing here
    /// changes the part, which is the loose part's.
    /// </summary>
    private static void RealRoles(in PieceAt a, Element e, ConstructPartDef t)
    {
        if (a.P.Kind == DesignSeats.Kind)
        {
            (e.Fn, e.Role) = ("seat", a.P.Role);
            if (t.SettingLabels == CockpitStations.Labels)
                e.RealSetting = (byte)ShipStation(a.P.Role);
        }
        else if (t.Role == PartRole.Storage)
            e.Fn = StoreFn + t.Name;
    }

    /// <summary>A seat role's Station setting (CockpitStations): the designer's roles are its stations (DesignSeats.StationOf's order is the setting's).</summary>
    private static SeatStation ShipStation(string role) => (SeatStation)DesignSeats.StationOf(role).Station;

    private static void RealPiece(in PieceAt a)
    {
        var e = a.E;
        if (DesignRealParts.Of(a.P.Kind) is not { } r || DesignRealParts.PartOf(a.P) is not { } key)
            return;
        if (ConstructParts.Find(key) is not { } t)
        {
            Console.WriteLine($"[design] REFUSED the {a.P.Kind} {e.Id}: the game has no part \"{key}\" to build it as; it is made as structure");
            return;
        }
        var (_, ya, za) = DesignRealParts.Axes(r, a.W);
        if (r.Kit == KitKind.Quad)
        {
            QuadJets(a, t, key);
            return;
        }
        if (r.Kit == KitKind.Wheel)
        {
            WheelKit(a, key);
            return;
        }
        if (!r.Skin)
        {
            if (AsReal(e, t, key, V(ya), V(za), a.O, a.P.Kind))
                RealRoles(a, e, t);
            return;
        }
        var st = DesignRealParts.Stand(r, a.W, [t.BoundsMin.X, t.BoundsMin.Y, t.BoundsMin.Z], [t.BoundsMax.X, t.BoundsMax.Y, t.BoundsMax.Z]);
        var up = V(DesignCatalogue.Axes(a.W).Y);
        var foot = a.O + up * (float)st.Lift;
        if (r.Inside)
        {
            // Under the skin: the element is the part (as in a room), welded to its band by its socket facing out to the skin.
            if (AsReal(e, t, key, V(st.Y), V(st.Z), foot, a.P.Kind, into: up, footAt: V(st.Foot)))
                RealSystem(a, e);
            return;
        }
        // On the skin: the pad stays this element (its drawing less the part's, which is its leaf); the part stands on its top.
        if (st.Pad.Tilt > DesignRealParts.MaxTilt)
            Console.WriteLine($"[design] the {a.P.Kind} {e.Id} stands {st.Pad.Tilt:0} degrees off the skin: its pad is {st.Pad.Top - st.Pad.Bottom:0.00} m deep");
        var x = new Element { Id = $"{e.Id}.part", Kind = "piece", Name = a.P.Kind };
        if (!AsReal(x, t, key, V(st.Y), V(st.Z), foot, a.P.Kind, into: -up, footAt: V(st.Foot)))
            return;
        a.Els.Add(x);
        Weld(a.Els, a.At, a.Els.Count - 1);
        RealSystem(a, x);
        if (r.Kit == KitKind.LegPod)
            PodKit(a, a.Els.Count - 1, key);
    }

    /// <summary>
    /// An RCS quad's jets (brief E): the piece's element is its block (the drawing less its leaf), and each of the four is the game's RCS
    /// Thruster (or Heavy) on the block's side by its base, its bell pointing out across the skin (DesignRealParts.Jets), welded to the block.
    /// The real part pushes and burns the design's fuel; the element's thrust fields are what the flight computer's checks read.
    /// </summary>
    private static void QuadJets(in PieceAt a, ConstructPartDef t, string key)
    {
        if (DesignRealParts.Quad(a.P, a.W) is not { } q)
            return;
        var (sx, sy, sz) = DesignCatalogue.Axes(a.W);
        Vector3 ax = V(sx), ay = V(sy), az = V(sz);
        var n = 0;
        foreach (var (at, dir) in DesignRealParts.Jets(q.Half, q.H, q.Pad.Top))
        {
            var foot = a.O + ax * (float)at[0] + ay * (float)at[1] + az * (float)at[2];
            var d = Vector3.Normalize(ax * (float)dir[0] + ay * (float)dir[1] + az * (float)dir[2]);
            var x = new Element { Id = $"{a.E.Id}.j{n++}", Kind = "piece", Name = a.P.Kind };
            if (!AsReal(x, t, key, -d, ay, foot, a.P.Kind, into: -d, footAt: Vector3.Zero)) // (its base socket, at its origin, on the block's side)
                continue;
            (x.RealThrust, x.Force, x.Exhaust) = (true, t.ThrustForce, d);
            x.ThrustAt = foot + Vector3.Transform(t.ThrustAt, Rot24.Quat(x.Rot));
            x.Mouth = MathF.Max(0.05f, (t.BoundsMax.X - t.BoundsMin.X) * 0.4f);
            a.Els.Add(x);
            Weld(a.Els, a.At, a.Els.Count - 1);
        }
    }

    /// <summary>
    /// A Vehicle Designer wheel (Sean, 2026-12-04; DesignRealParts.Wheels.cs): the piece's element is its pad; on it stands the game's hub motor
    /// (Small or Medium), upright whatever the skin's slope (its +x out of the side, +y up), welded to the pad by its mount; the wheel the player
    /// picked hangs on the hub's axle by its own axle socket, welded by those two. The hub is <see cref="Element.Fn"/> "hub": the helm's hidden
    /// Driving Module is wired into every one (AddSystems), so the driver's seat drives the vehicle as any built buggy's does.
    /// </summary>
    private static void WheelKit(in PieceAt a, string wheel)
    {
        if (DesignRealParts.WheelStand(a.P, a.W) is not { } st)
        {
            Console.WriteLine($"[design] REFUSED the {a.P.Kind} {a.E.Id}: its hub or its wheel \"{wheel}\" can't be read; it is made as structure");
            return;
        }
        var hubKey = DesignRealParts.HubOf(wheel).Part;
        if (ConstructParts.Find(hubKey) is not { } hub || ConstructParts.Find(wheel) is not { } wt)
        {
            Console.WriteLine($"[design] REFUSED the {a.P.Kind} {a.E.Id}: the game has no \"{hubKey}\" or \"{wheel}\"; it is made as structure");
            return;
        }
        if (!st.Side)
            Console.WriteLine($"[design] the {a.P.Kind} {a.E.Id} is on a roof or a belly: its hub stands across the vehicle as on a side");
        Vector3 x = V(st.X), y = V(st.Y), z = V(st.Z);
        var h = new Element { Id = $"{a.E.Id}.hub", Kind = "piece", Name = a.P.Kind, Fn = "hub" };
        if (!AsReal(h, hub, hubKey, y, z, V(st.Hub), a.P.Kind, into: -x, footAt: Vector3.Zero)) // (its origin at the stand's point, welded by the mount facing in)
            return;
        a.Els.Add(h);
        var hi = a.Els.Count - 1;
        Weld(a.Els, a.At, hi);
        var w = new Element { Id = $"{a.E.Id}.wheel", Kind = "piece", Name = a.P.Kind };
        if (!AsReal(w, wt, wheel, y, z, V(st.Wheel), a.P.Kind, into: -x, footAt: Vector3.Zero))
            return;
        a.Els.Add(w);
        int Sock(ConstructPartDef d, string name)
        {
            for (var s = 0; s < d.Sockets.Length; s++)
                if (d.Sockets[s].Name == name)
                    return s;
            return -1;
        }
        var (ha, wa) = (Sock(hub, "axle"), Sock(wt, "axle"));
        if (ha < 0 || wa < 0)
        {
            Console.WriteLine($"[design] the {a.P.Kind} {a.E.Id}: no \"axle\" socket on the {hubKey} or the {wheel}: the wheel is welded plain");
            Weld(a.Els, hi, a.Els.Count - 1);
            return;
        }
        w.RealSocket = wa;
        WeldBy(a.Els, hi, ha, a.Els.Count - 1, wa);
    }

    /// <summary>
    /// A Landing leg's pod kit (brief E): the housing (element <paramref name="housing"/>) is on its pad; its six moving parts go in its frame
    /// (each part's "hang" socket meets the housing's socket of the same name at one point: LegPodParts), each welded by those two sockets, the
    /// brace on the carriage's. They are built shut and settled open once the body is made (DesignParts.cs, after its rebuild), so a design stands on its legs as it is spawned; the helm's
    /// gear key works them as any leg pod's (ConstructDoors.ToggleGear).
    /// </summary>
    private static void PodKit(in PieceAt a, int housing, string key)
    {
        var h = a.Els[housing];
        var size = DesignRealParts.PodSize(key);
        var placed = new Dictionary<string, int>(StringComparer.Ordinal) { ["housing"] = housing };
        foreach (var (kit, _, on) in DesignRealParts.PodKit(size))
        {
            if (ConstructParts.Find(kit) is not { } t)
            {
                Console.WriteLine($"[design] REFUSED the {a.P.Kind} {a.E.Id}'s \"{kit}\": the game has no such part; the pod is left without it");
                continue;
            }
            var hostAt = on == "brace" ? placed.GetValueOrDefault("carriage", -1) : housing;
            if (hostAt < 0 || ConstructParts.Find(a.Els[hostAt].Real) is not { } host)
            {
                Console.WriteLine($"[design] REFUSED the {a.P.Kind} {a.E.Id}'s \"{kit}\": nothing to hang it on");
                continue;
            }
            int Sock(ConstructPartDef d, string name)
            {
                for (var s = 0; s < d.Sockets.Length; s++)
                    if (d.Sockets[s].Name == name)
                        return s;
                return -1;
            }
            var (hs, ks) = (Sock(host, on), Sock(t, "hang"));
            if (hs < 0 || ks < 0)
            {
                Console.WriteLine($"[design] REFUSED the {a.P.Kind} {a.E.Id}'s \"{kit}\": no \"{on}\" socket on the {host.Name} or no \"hang\" on it");
                continue;
            }
            var q = Rot24.Quat(h.Rot);
            var bmid = h.StoreAt + Vector3.Transform((t.BoundsMin + t.BoundsMax) * 0.5f, q);
            var bhalf = Rot24.ApplyHalf(h.Rot, (t.BoundsMax - t.BoundsMin) * 0.5f);
            var x = new Element
            {
                Id = $"{a.E.Id}.{on}", Kind = "piece", Name = a.P.Kind, Rot = h.Rot, Kg = t.Mass, Boxes = [new ElementBox(bmid - bhalf, bmid + bhalf)],
                BoxMin = bmid - bhalf, BoxMax = bmid + bhalf, Hulls = [], Points = null, Runs = null, Mesh = null,
                Real = kit, RealSocket = ks, StoreAt = h.StoreAt, // (in the housing's frame, at its origin)
            };
            x.GearDown = t.Door is not null; // (built shut, as a blueprint builds a pod, then settled open once the body is made: its legs down, as the designer shows it standing)
            a.Els.Add(x);
            var xi = a.Els.Count - 1;
            WeldBy(a.Els, hostAt, hs, xi, ks);
            placed[on] = xi;
        }
    }

    /// <summary>
    /// What a real skin part does for the ship past being itself: a floodlight is on the helm's lights switch (its <see cref="Element.Fn"/>
    /// "lamp": DesignParts.Systems.cs, AddSystems) and takes the piece's beam colour and aim as its own settings; a grapple or cutter is
    /// on the helm's hook key ("breach").
    /// </summary>
    private static void RealSystem(in PieceAt a, Element x)
    {
        if (DesignFittings.IsLight(a.P.Kind))
        {
            x.Fn = "lamp";
            var colour = int.TryParse(a.P.Beam.AsSpan(1), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var c) ? c : 0xfff4d0;
            // (the piece's aim, its beam in the ship, put in the part's frame: the part's lamp turns its own beam by its Aim settings)
            var (_, dir, _) = DesignFittings.Beam(a.P, a.W) ?? ([0, 0, 0], [0, 1, 0], 0);
            var local = Vector3.Transform(Vector3.Normalize(V(dir)), Quaternion.Conjugate(Rot24.Quat(x.Rot)));
            var (pitch, yaw) = ConstructLamps.AimOf(ConstructParts.Find(x.Real)?.LightDir ?? -Vector3.UnitZ, local);
            x.RealCfg = [(CfgKey.Colour, colour), (CfgKey.Pitch, pitch), (CfgKey.TargetHeading, yaw)];
        }
        else if (a.P.Kind is "Hull grapple" or "Breaching cutter")
            x.Fn = "breach";
    }

    public sealed partial class Element
    {
        /// <summary>A real part's own settings past its part's defaults, set once it is added (DesignParts.Real.cs: a floodlight's colour and aim). Null: none.</summary>
        public (CfgKey Key, float Value)[]? RealCfg;

        /// <summary>A leg pod's door (DesignParts.Real.cs, PodKit): settled open once the body is built (ConstructDoors.Settle moves it to its open place).</summary>
        public bool GearDown;
    }
}
