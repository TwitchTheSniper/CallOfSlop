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
    }
}
