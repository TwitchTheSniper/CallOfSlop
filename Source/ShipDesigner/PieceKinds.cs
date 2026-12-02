namespace CallOfSlop.ShipDesigner;

/// <summary>
/// What can go on a hull: drives, guns and systems on the skin, and the sockets (dock, cargo hatch, boarding hatch) that join the
/// outside to a room inside. Each draws itself in its own frame: X across, Y out of the skin, Z towards the bow (on an end: towards the roof).
/// </summary>
public sealed record PieceKind(string Name, string Group, string Where, string? Socket, string Needs, string Desc, Action<DesignMesh> Draw)
{
    /// <summary>How far a socket may be from the room it opens into (the void between a room's wall and the skin, then a little).</summary>
    /// <summary>A drive's service socket (Karl, 2026-11-24): placed on the skin, it gets a socket on the inside, opposite it, in the
    /// room behind (its feed and access panel). It cuts no hole and is not a way aboard.</summary>
    /// RCS quads need none (Karl, 2026-11-25): they are fed by their pads, with no way in from inside.
    public bool Service => Group == "Drives" && !DesignFittings.NoService(Name);

    public double Reach => Service ? 3.0 : Socket switch { "seat" => DesignScene.MaxConnector, "dock" => 2.6, "cargo" => 2.6, "ramp" => RampReach, _ => 2.2 };

    /// <summary>How far in from the skin a boarding ramp's room floor may be (Karl, 2026-11-24): its well and stair make up the rest.</summary>
    public const double RampReach = 3.0;

    /// <summary>The hole a socket cuts through the skin, in its own frame (half sizes across and along; Round: a circle of radius Hx).</summary>
    public (double Hx, double Hz, bool Round)? Opening => Socket switch
    {
        "window" => (0.55, 0.9, false), "dock" => (1.05, 1.05, true), "cargo" => (1.5, 1.5, false), "shaft" => (0.5, 0.5, false),
        "ramp" => (DesignRamp.Hx, DesignRamp.Hz, false), "gangway" => (1.1, 0.6, false), "ladder" => (1.05, 0.55, false),
        "hangar" => (2.5, 1.5, false), "lift" => (2.5, 2.5, false), "rampdeck" => (2.5, 4.0, false), _ => PieceDocking.Opening(Socket), // hangar pieces sized per piece: DesignHangar.OpeningOf
    };

    /// <summary>What keeps hull cladding clear: the opening, or a drive's base on the skin (it cuts no hole). Pieces with one get the
    /// clearance and hole size sliders (Karl, 2026-11-25).</summary>
    public (double Hx, double Hz, bool Round)? Footprint => Opening ?? Name switch
    {
        "Main drive" => (1.35, 1.35, true), "Small drive" => (0.7, 0.7, true), "Lift drive" => (1.2, 1.2, true), "Retro drive" => (0.5, 1.0, false), "RCS quad" => (0.35, 0.35, false), _ => PieceDocking.Footprint(Name) ?? DesignEngines.Footprint(Name) ?? DesignFittings.Footprint(Name) ?? DesignMining.Footprint(Name) ?? DesignLightBars.Footprint(Name),
    };
}

public static class PieceKinds
{
    internal const string Armour = "#2f3237", Gun = "#4b5058", Blue = "#3d8bd9", Amber = "#d9a23d", Glow = "#a9dcff", Pale = "#b8bdc4", Black = "#16181b";

    public static readonly PieceKind[] All =
    [
        new("Main drive", "Drives", "aft", null, "", "A drive bell for the stern, 4 m across.", m =>
        {
            m.Frustum(-0.3, 1.35, 0.5, 1.35, 16, Armour);
            m.Frustum(0.5, 1.2, 3.4, 2.0, 16, Gun, cap0: false, cap1: false);
            m.Frustum(0.6, 1.0, 3.3, 1.85, 16, Black, cap0: true, cap1: false);
            m.Frustum(3.3, 2.05, 3.45, 2.05, 16, Amber, cap0: false, cap1: false);
        }),
        new("Small drive", "Drives", "aft", null, "", "A smaller bell, 2 m across.", m =>
        {
            m.Frustum(-0.2, 0.7, 0.3, 0.7, 12, Armour);
            m.Frustum(0.3, 0.6, 1.8, 1.0, 12, Gun, cap0: false, cap1: false);
            m.Frustum(0.35, 0.5, 1.75, 0.92, 12, Black, cap1: false);
        }),
        // A lift drive (Karl, 2026-11-29): a short, wide bell for the belly, pushing the ship up. RCS is a few percent of a drive now, so a
        // ship hovers and lands on these; it has a drive's service socket, so it wants a room over it as the stern's drives want one ahead.
        new("Lift drive", "Drives", "skin", null, "", "A short drive bell for the belly, 3 m across: what a ship hovers and lands on.", m =>
        {
            m.Frustum(-0.3, 1.2, 0.3, 1.2, 16, Armour);
            m.Frustum(0.3, 1.0, 1.4, 1.5, 16, Gun, cap0: false, cap1: false);
            m.Frustum(0.35, 0.85, 1.35, 1.38, 16, Black, cap0: true, cap1: false);
            m.Frustum(1.35, 1.55, 1.45, 1.55, 16, Amber, cap0: false, cap1: false);
        }),
        // A retro drive (Karl, 2026-11-29): a pod on the skin with a bell facing ahead (its frame's +Z is the bow's way), to brake on, as the stern's
        // drives push on: with the RCS at a few percent of a drive, a ship couldn't stop without one.
        new("Retro drive", "Drives", "skin", null, "", "A pod with a drive bell facing ahead, 1 m across: what a ship brakes on.", m =>
        {
            m.Box(-0.5, 0, -1.0, 0.5, 0.8, 1.0, Armour);
            m.Barrel(0, 0.45, 1.0, 1.5, 0.38, 12, Gun);
            m.Barrel(0, 0.45, 1.5, 1.9, 0.48, 12, Gun);
            m.Barrel(0, 0.45, 1.6, 1.92, 0.4, 12, Black);
        }),
        new("RCS quad", "Drives", "skin", null, "", "Four small thrusters for turning.", m =>
        {
            m.Box(-0.35, 0, -0.35, 0.35, 0.5, 0.35, Armour);
            m.Barrel(0, 0.3, 0.35, 0.6, 0.1, 8, Gun);
            m.Barrel(0, 0.3, -0.35, -0.6, 0.1, 8, Gun);
            m.Box(0.35, 0.22, -0.08, 0.55, 0.38, 0.08, Gun);
            m.Box(-0.55, 0.22, -0.08, -0.35, 0.38, 0.08, Gun);
        }),
        new("Torpedo sponson", "Weapons", "skin", null, "", "Two torpedo tubes in an armoured sponson, 8 m long.", m =>
        {
            m.Box(-1.2, 0, -4.0, 1.2, 1.5, 3.2, Armour);
            m.Box(-1.0, 0, 3.2, 1.0, 1.2, 4.0, Gun);
            m.Box(-0.8, 0.25, 3.95, -0.1, 0.95, 4.05, Black);
            m.Box(0.1, 0.25, 3.95, 0.8, 0.95, 4.05, Black);
            m.Box(-1.25, 1.5, -3.0, 1.25, 1.56, 2.0, Blue);
        }),
        new("Sensor mast", "Systems", "skin", null, "", "A mast with a dish and a lamp.", m =>
        {
            m.Frustum(0, 0.3, 0.3, 0.2, 8, Armour);
            m.Frustum(0.3, 0.09, 3.0, 0.07, 8, Gun);
            m.Frustum(2.6, 0.1, 3.0, 0.9, 12, Pale, cap0: true, cap1: true);
            m.Box(-0.08, 3.0, -0.08, 0.08, 3.2, 0.08, Amber);
        }),
        new("Radiator", "Systems", "skin", null, "", "A heat radiator fin, 4 m out from the skin.", m =>
        {
            m.Box(-0.3, 0, -2.2, 0.3, 0.3, 2.2, Armour);
            m.Box(-0.05, 0.3, -2.0, 0.05, 4.2, 2.0, Pale);
            for (var z = -1.6; z < 2; z += 0.8)
                m.Box(-0.09, 0.3, z, 0.09, 4.2, z + 0.08, Gun);
        }),
        new("Landing leg", "Systems", "skin", null, "", "A landing leg pod for the belly, foot down.", m =>
        {
            m.Box(-0.8, 0, -1.3, 0.8, 0.9, 1.3, Armour);
            m.Leaf(0, () => // (its leg, strut and pad: landing gear in the game that draws up into the pod, DesignParts.Pieces.cs Leg)
            {
                m.Frustum(0.9, 0.22, 3.0, 0.18, 8, Gun);
                m.Frustum(3.0, 0.85, 3.25, 0.85, 12, Armour);
            });
            m.Box(-0.82, 0.3, -1.32, 0.82, 0.42, 1.32, Amber);
        }),
        new("Docking collar", "Sockets", "skin", "dock", "any room", "A docking collar for another ship or a station's clamp.", m =>
        {
            m.Frustum(0, 1.45, 0.7, 1.35, 16, Armour, cap1: false);
            m.Frustum(0.7, 1.55, 0.85, 1.55, 16, Amber);
            m.Leaf(0, () => m.Frustum(0.8, 1.05, 0.88, 1.05, 16, Gun)); // its mating hatch (leaf 0: a docking hatch in the game, DesignParts.Doors.cs)
            m.Frustum(-1.4, 1.05, 0, 1.05, 16, Gun, cap0: false, cap1: false);
        }),
        new("Cargo hatch", "Sockets", "skin", "cargo", "a cargo hold", "A 3 m cargo door. Opens into a cargo hold.", m => CargoHatch(m, 1.4)),
        new("Boarding hatch", "Sockets", "skin", "shaft", "a room on the lowest deck", "A belly hatch over the boarding shaft's ladder (the boarding shaft kit).", m => BoardingHatch(m, HatchWell)),
        // Ways aboard from the ground or a pier (Karl, 2026-11-24). Each opens into any room.
        new(DesignRamp.Kind, "Sockets", "skin", "ramp", "any room", "A 5 m long hatch with a ramp stowed in the room's floor: F lowers it out of the hatch and runs its extension out to the ground (set its length).", m =>
        {
            RampFrame(m, 1.0); // (drawn with its ramp by DesignScene.PieceMesh: DesignRamp)
        }),
        // On a side wall a piece's X is up (Where turns these two the right way up on the port side too), Z along the ship.
        new("Gangway", "Sockets", "skin", "gangway", "any room", "A side door with a gangway run out 3 m: board from a pier or a station's platform.", m =>
        {
            m.Box(-1.25, 0, -0.8, -1.1, 0.12, 0.8, Armour); m.Box(1.1, 0, -0.8, 1.25, 0.12, 0.8, Armour);
            m.Box(-1.1, 0, -0.8, 1.1, 0.12, -0.6, Armour); m.Box(-1.1, 0, 0.6, 1.1, 0.12, 0.8, Armour);
            m.Box(-1.1, 0.05, -0.6, -1.0, 3.1, 0.6, Gun);         // the walkway, level with the sill
            m.Box(-1.0, 0.1, -0.62, -0.05, 3.1, -0.56, Amber);   // its rails
            m.Box(-1.0, 0.1, 0.56, -0.05, 3.1, 0.62, Amber);
            m.Box(-1.0, 2.95, -0.62, -0.9, 3.1, 0.62, Armour);
            Well(m, 1.1, 0.6, 0.8);
        }),
        new("Boarding ladder", "Sockets", "skin", "ladder", "any room", "A side door with a ladder folded down outside it, to climb aboard from the ground.", m =>
        {
            m.Box(-1.2, 0, -0.75, -1.05, 0.12, 0.75, Armour); m.Box(1.05, 0, -0.75, 1.2, 0.12, 0.75, Armour);
            m.Box(-1.05, 0, -0.75, 1.05, 0.12, -0.55, Armour); m.Box(-1.05, 0, 0.55, 1.05, 0.12, 0.75, Armour);
            // From the sill down 3 m, standing 15 cm off the skin.
            m.Box(-4.2, 0.12, -0.3, -1.05, 0.2, -0.25, Amber);
            m.Box(-4.2, 0.12, 0.25, -1.05, 0.2, 0.3, Amber);
            for (var x = -4.0; x < -1.1; x += 0.3)
                m.Box(x, 0.14, -0.25, x + 0.04, 0.18, 0.25, Gun);
            Well(m, 1.05, 0.55, 0.8);
        }),
        // The ammo socket, docking and boarding pieces (Karl, 2026-11-26): DesignDocking.cs.
        .. PieceDocking.Kinds,
        // Hangar bays, their fittings, the lift platform and the ramp deck (Karl, 2026-11-26): DesignHangar.
        ..DesignHangar.Kinds,
        // Weapon mounts, the shell magazine and the ammo hoist (Karl, 2026-11-26): DesignWeaponMounts.cs.
        .. PieceWeapons.Kinds,
        // Floodlights, the long-range sensor, the heavy RCS and tow points (Karl, 2026-11-26): DesignFittings.
        ..DesignFittings.Kinds,
        // The crew seat with its role (Karl, 2026-11-26): DesignSeats.
        ..DesignSeats.Kinds,
        // Light bars on the hull and in rooms (Karl, 2026-11-27): DesignLightBars.
        ..DesignLightBars.Kinds,
        // The room light switch (Karl, 2026-11-30): DesignSwitchPieces.
        ..DesignSwitchPieces.Kinds,
        // Stand-off armour plates (Karl, 2026-11-27): DesignArmour.
        ..DesignArmour.Kinds,
        // Interior equipment that stands on a room's floor (Karl, 2026-11-27): DesignFurnishings.
        ..DesignFurnishings.Kinds,
        // Windows (Karl, 2026-11-29): one on the hull, one between two rooms, placed in the Hull and Plan views: DesignWindowPieces.
        .. DesignWindowPieces.Kinds,
        // Doors between rooms (Karl, 2026-12-02), placed in the Plan views as the Interior window is: DesignDoors.
        .. DesignDoors.Kinds,
        // Buckets on mounting pads (ore extraction kit, Sean 2026-12-01): DesignMining.
        .. DesignMining.Kinds,
        // Any construct part from the game, built as that part (Sean, 2026-12-01): DesignCatalogue.
        .. DesignCatalogue.Kinds,
        // The game's ship engines with their add-on trains (Karl, 2026-12-01): DesignEngines.
        .. DesignEngines.Kinds,
    ];

    /// <summary>The boarding ramp's frame on the skin and its well in to the room's floor (depth metres).</summary>
    internal static void RampFrame(DesignMesh m, double depth, double hx = DesignRamp.Hx, double hz = DesignRamp.Hz)
    {
        // (Karl, 2026-11-27: each piece's own width and length, hx and hz in its own units: DesignRamp.OpeningOf)
        const double f = 0.2;
        m.Box(-hx - f, 0, -hz - f, hx + f, 0.12, -hz, Armour); m.Box(-hx - f, 0, hz, hx + f, 0.12, hz + f, Armour);
        m.Box(-hx - f, 0, -hz, -hx, 0.12, hz, Armour); m.Box(hx, 0, -hz, hx + f, 0.12, hz, Armour);
        Well(m, hx, hz, depth);
    }

    /// <summary>A socket's well: four walls from the skin inward (its frame's -Y), so the cut opening shows a frame, not the void.</summary>
    /// <summary>
    /// A cargo hatch, its well <paramref name="well"/> deep (DesignScene.CargoWell: on in to its room's wall, never standing out into the
    /// room, Karl 2026-11-27), its two leaves in the well's mouth, as deep as the well lets them (0 and 1: doors in the game, hinged at
    /// their outer edges).
    /// </summary>
    public static void CargoHatch(DesignMesh m, double well, double kx = 0, double kz = 0)
    {
        well = Math.Max(well, 0.15);
        // (its depth at x, z across: on a slant to meet a wall the skin's slope tilts it against, DesignScene.CargoWellSlant)
        double Deep(double x, double z) => Math.Max(0.15, well + kx * x + kz * z);
        var shallow = Math.Min(Math.Min(Deep(-1.5, -1.5), Deep(1.5, -1.5)), Math.Min(Deep(1.5, 1.5), Deep(-1.5, 1.5)));
        var lf = Math.Min(0.48, shallow - 0.12);
        // Its frame round the 3 m opening (Karl, 2026-11-27: this was one plate over the whole hatch, a dark panel shut across it in the game).
        const double f = 1.504; // (4 mm back from the well's faces: no coplanar faces)
        m.Box(-1.8, 0, -1.8, 1.8, 0.15, -f, Armour);
        m.Box(-1.8, 0, f, 1.8, 0.15, 1.8, Armour);
        m.Box(-1.8, 0, -f, -f, 0.15, f, Armour);
        m.Box(f, 0, -f, 1.8, 0.15, f, Armour);
        // The two leaves meet 8 mm apart, and a seal strip on the first runs under the seam (2026-11-29, --design-check --gaps: a 6 cm slit
        // between them let the sky into the hold).
        m.Leaf(0, () =>
        {
            m.Box(-1.5, -lf - 0.07, -1.5, -0.004, -lf, 1.5, Gun);
            m.Box(-0.03, -lf - 0.082, -1.5, 0.03, -lf - 0.072, 1.5, Gun);
        });
        m.Leaf(1, () => m.Box(0.004, -lf - 0.07, -1.5, 1.5, -lf, 1.5, Gun));
        m.Box(-1.8, 0.15, 1.6, 1.8, 0.2, 1.8, Amber);
        m.Box(-1.8, 0.15, -1.8, 1.8, 0.2, -1.6, Amber);
        if (kx == 0 && kz == 0)
            Well(m, 1.5, 1.5, well);
        else
        {
            const double hx = 1.5, hz = 1.5;
            SlantBox(m, -hx - 0.06, hx + 0.06, -hz - 0.06, -hz, Deep, Gun);
            SlantBox(m, -hx - 0.06, hx + 0.06, hz, hz + 0.06, Deep, Gun);
            SlantBox(m, -hx - 0.06, -hx, -hz, hz, Deep, Gun);
            SlantBox(m, hx, hx + 0.06, -hz, hz, Deep, Gun);
        }
    }

    /// <summary>A box from y = 0.02 down to y = -deep(x, z) at each of its four corners (a well's side cut on a slant), shaded as Box is.</summary>
    private static void SlantBox(DesignMesh m, double x0, double x1, double z0, double z1, Func<double, double, double> deep, string colour)
    {
        var c = DesignMesh.Hex(colour);
        var v = new (double, double, double)[8];
        for (var i = 0; i < 8; i++)
        {
            double x = (i & 1) == 0 ? x0 : x1, z = (i & 4) == 0 ? z0 : z1;
            v[i] = (x, (i & 2) == 0 ? -deep(x, z) : 0.02, z);
        }
        m.Quad(v[0], v[2], v[3], v[1], DesignMesh.Tone(c, 0.8)); // -z
        m.Quad(v[4], v[5], v[7], v[6], DesignMesh.Tone(c, 0.95)); // +z
        m.Quad(v[0], v[4], v[6], v[2], DesignMesh.Tone(c, 0.85)); // -x
        m.Quad(v[1], v[3], v[7], v[5], DesignMesh.Tone(c, 0.9)); // +x
        m.Quad(v[0], v[1], v[5], v[4], DesignMesh.Tone(c, 0.7)); // -y
        m.Quad(v[2], v[6], v[7], v[3], c); // +y
    }

    private static void Well(DesignMesh m, double hx, double hz, double depth)
    {
        m.Box(-hx - 0.06, -depth, -hz - 0.06, hx + 0.06, 0.02, -hz, Gun);
        m.Box(-hx - 0.06, -depth, hz, hx + 0.06, 0.02, hz + 0.06, Gun);
        m.Box(-hx - 0.06, -depth, -hz, -hx, 0.02, hz, Gun);
        m.Box(hx, -depth, -hz, hx + 0.06, 0.02, hz, Gun);
    }

    /// <summary>The boarding hatch kit's well: at most this deep into the ship, and at least this (DesignScene.HatchWellDepth stops it under the floor over it).</summary>
    public const double HatchWell = 2.2, HatchWellMin = 0.3;

    /// <summary>
    /// A boarding hatch (the boarding shaft kit): its frame, its lid flush in it (leaf 0), its well <paramref name="depth"/> into the ship
    /// (its frame's -Y; DesignScene.HatchWellDepth, so it ends under the floor of the room over it) and its ladder's two rails and rungs up it.
    /// </summary>
    public static void BoardingHatch(DesignMesh m, double depth)
    {
        m.Box(-0.65, 0, -0.65, 0.65, 0.1, -0.5, Armour); m.Box(-0.65, 0, 0.5, 0.65, 0.1, 0.65, Armour); m.Box(-0.65, 0, -0.5, -0.5, 0.1, 0.5, Armour); m.Box(0.5, 0, -0.5, 0.65, 0.1, 0.5, Armour);
        // Its lid in the frame's opening, flush (leaf 0: a thin door in the game, slid aside, so a ladder's climb finds it: DesignParts.Doors.cs MakeLid).
        m.Leaf(0, () =>
        {
            m.Box(-0.47, 0.03, -0.47, 0.47, 0.08, 0.47, Gun);
            m.Box(-0.3, 0.083, -0.04, 0.3, 0.1, 0.04, Amber);
        });
        m.Box(-0.65, 0.1, 0.5, 0.65, 0.16, 0.65, Amber);
        Well(m, 0.5, 0.5, depth);
        // The boarding shaft's ladder: two rails and rungs up the shaft (its own frame's -Y is into the ship).
        m.Box(-0.3, -depth, 0.38, -0.25, 0, 0.43, Amber);
        m.Box(0.25, -depth, 0.38, 0.3, 0, 0.43, Amber);
        for (var y = -0.2 - 0.3 * Math.Floor((depth - 0.22) / 0.3); y < 0; y += 0.3) // (from 0.2 m above its foot, the kit's 2.2 m well's rungs)
            m.Box(-0.25, y, 0.39, 0.25, y + 0.04, 0.42, Gun);
    }

    /// <summary>A window socket's armoured frame round its opening (half sides hx, hz; the default 1.1 x 1.8 m), 15 cm wide.</summary>
    public static void WindowFrame(DesignMesh m, double hx = 0.55, double hz = 0.9)
    {
        double fx = hx + 0.15, fz = hz + 0.15;
        m.Box(-fx, 0, -fz, fx, 0.12, -hz, Armour);
        m.Box(-fx, 0, hz, fx, 0.12, fz, Armour);
        m.Box(-fx, 0, -hz, -hx, 0.12, hz, Armour);
        m.Box(hx, 0, -hz, fx, 0.12, hz, Armour);
    }

    /// <summary>
    /// A window's glass (Karl, 2026-11-25): double glazed, an outer pane just under the frame (1-3 cm in) and an inner one
    /// <paramref name="depth"/> in (at least 5 cm, so the panes never share a plane), with a reveal lining the tunnel from the skin to just
    /// past the inner pane; single glazed, one pane at that depth in the same reveal. Panes stop 4 mm short of the reveal's faces.
    /// </summary>
    public static void Glazing(DesignMesh m, double hx, double hz, double depth, bool dbl)
    {
        depth = Math.Max(depth, 0.05);
        Well(m, hx, hz, depth + 0.06);
        double gx = hx - 0.004, gz = hz - 0.004;
        m.Pane(() =>
        {
            if (dbl)
                m.Box(-gx, -0.03, -gz, gx, -0.012, gz, Glow);
            m.Box(-gx, -depth - 0.018, -gz, gx, -depth, gz, Glow);
        });
    }

    public static PieceKind? Find(string name) => Array.Find(All, k => k.Name == name);
}

/// <summary>What a room can be. A Hold is a cargo hold; a Shaft is a stair or ladder well that joins the decks it spans.</summary>
public sealed record RoomKind(string Name, string Colour, string Desc);

public static class RoomKinds
{
    public static readonly RoomKind[] All =
    [
        new("Bridge", "#3d8bd9", "Command: the captain and the helm."),
        new("Corridor", "#8a9097", "A passage. Joins rooms."),
        new("Cabin", "#7aa36b", "Crew bunks and lockers."),
        new("Mess", "#c4a35a", "Galley and mess table."),
        new("Med bay", "#e8f0f2", "Medical stations."),
        new("Engineering", "#d9733d", "Drive works, power and pumps."),
        new("Reactor", "#d94a3d", "The power plant."),
        new("Armoury", "#8d5a3d", "Weapons lockers and the magazines' feeds."),
        new("Workshop", "#a0805a", "Repair benches and spares."),
        new("Hydroponics", "#5f9e4a", "A garden: grow racks, the algae wall and the nutrient station; its plants freshen the ship's air."),
        new("Airlock room", "#d9a23d", "Suits and the inner door."),
        new("Hold", "#5a6f8d", "A cargo hold: crates, bulk and containers."),
        new("Shaft", "#6d6aa8", "A stair or ladder well between decks."),
    ];

    public static RoomKind? Find(string name) => Array.Find(All, k => k.Name == name);
}
