namespace CallOfSlop.ShipDesigner;

/// <summary>
/// Weapon mounts (Karl, 2026-11-26): a weapon is a socket on the skin that a gun fits into. A mount (a hull mount plate, a turret ring or a
/// gun sponson, sized from the game's parts in Constructs/Parts/ShipWorks and Hull/GunSponson) takes one weapon (<see cref="Piece.Fit"/>)
/// of its size class or smaller, chosen per mount. Each weapon reserves an internal volume behind its mount for its breech, loader or
/// handling room, drawn as a hologram box; a room or the skin clipping it is a warning. Shell magazines and ammo hoists link to a mount as
/// the ammo socket's feed does. Old designs' torpedo sponsons load as a gun sponson with that weapon fitted.
/// The railgun has sockets of its own (Karl, 2026-11-27: the placeholder pieces went), on the hull (a plate along the skin) or spinal (on
/// the bow's end face, its rails, capacitors and breech run aft through the interior: its reserved volume is that run); a weapon socket
/// comes with its weapon fitted and takes no other. The PDC socket is bare (Karl, 2026-11-29: its built-in twin-barrel gun went so the
/// players' own guns can go in later): an empty turret socket, its bearing, bolt circle and couplings open, that takes no shipped weapon.
/// </summary>
public static class PieceWeapons
{
    private const string Armour = PieceKinds.Armour, Gun = PieceKinds.Gun, Amber = PieceKinds.Amber, Glow = PieceKinds.Glow, Pale = PieceKinds.Pale, Black = PieceKinds.Black, Blue = PieceKinds.Blue;

    /// <summary>A mount: its size class (1 S, 2 M, 3 L), its half size on the skin, where a weapon sits on it and how deep its own trunk
    /// goes in (the reserved volume starts behind that). Only: a weapon socket's one weapon, fitted when it is placed; Where: the surface
    /// it goes on (PieceKind.Where); Spinal: its weapon fires out of the end face along the frame's Y, not along the skin; Bare: an empty
    /// weapon socket that no shipped weapon fits yet (the players' own guns go in later); Module: a module socket's round plug across (m: 2 or 3),
    /// which takes a turret module from the Weapon Designer (<see cref="Piece.Module"/>) in place of a weapon (0: not a module socket).</summary>
    public sealed record Mount(string Name, int Class, double Half, double Top, double Base, bool Ring, bool Sponson, string? Only = null, string Where = "skin", bool Spinal = false, bool Bare = false, double Module = 0);

    /// <summary>The game's sizes: hull mounts 1.5, 2.5 and 4 m square, 30 cm thick; turret rings 1, 1.6 and 2.4 m across with trunks
    /// 0.6, 1 and 1.5 m deep. The gun sponson is the game's tub (0.62 out, 0.8 long) at the ship's scale, three times over.</summary>
    public static readonly Mount[] Mounts =
    [
        new("Hull mount S", 1, 0.75, 0.07, -0.3, false, false), new("Hull mount M", 2, 1.25, 0.07, -0.3, false, false), new("Hull mount L", 3, 2.0, 0.07, -0.3, false, false),
        new("Turret ring S", 1, 0.5, 0.25, -0.6, true, false), new("Turret ring M", 2, 0.8, 0.32, -1.0, true, false), new("Turret ring L", 3, 1.2, 0.4, -1.5, true, false),
        new("Gun sponson", 2, 1.2, 0, -0.3, false, true),
        new("PDC socket", 1, 0.6, 0.2, -0.6, true, false, Bare: true),
        new("Railgun socket", 3, 1.1, 0.07, -0.3, false, false, "Railgun"),
        new("Spinal railgun socket", 3, 1.25, 0.1, -0.3, false, false, "Spinal railgun", "fore", Spinal: true),
        // Module sockets (Sean, 2026-11-30: "the Ship Designer names a weapon design per socket"): the game's Round Module Socket 2 m and 3 m
        // in Opening style, their plate's face on the skin, a collar ModuleLip past the plug's rim; the turret's trunk and works hang in
        // through the plate (its reserve: ModuleDepth). Appended, so older mounts keep their places.
        new("Module socket S", 1, 1.0 + ModuleLip, 0.05, -ModulePlate, true, false, Bare: true, Module: 2),
        new("Module socket M", 2, 1.5 + ModuleLip, 0.05, -ModulePlate, true, false, Bare: true, Module: 3),
    ];

    /// <summary>A module socket's collar past its plug's rim, and its plate's thickness behind the skin (the game's Round Module Socket: 0.12 m).</summary>
    public const double ModuleLip = 0.15, ModulePlate = 0.12;

    /// <summary>How deep a module socket's turret reaches in behind the skin, for its reserve: the shipped turret's of its size (Module Turret S
    /// 1.25 m, M 1.75 m: WeaponDesign.Shipped); the game works the real depth out from the design it is given.</summary>
    public static double ModuleDepth(Mount k) => k.Module >= 3 ? 1.75 : 1.25;

    /// <summary>Whether a piece is a module socket.</summary>
    public static bool IsModuleSocket(string kind) => MountOf(kind) is { Module: > 0 };

    /// <summary>A weapon that fits a mount: its class, its reserved volume behind the mount (half across, depth in, from and to along
    /// the hull: + towards the bow) and how it draws (on the mount's top, in a frame with Y up out of the mount, Z towards the bow).</summary>
    public sealed record Weapon(string Name, int Class, string Desc, double Hx, double Depth, double Z0, double Z1, string Reserve, Action<DesignMesh> Draw);

    public static readonly Weapon[] Weapons =
    [
        new("Flak cannon", 1, "The game's flak cannon: twin 3 m barrels on a 1 m mount.", 0.6, 1.1, -0.7, 0.7, "loader", Flak),
        new("Rocket battery", 2, "The game's rocket battery: a box of tubes on a trunnion.", 1.0, 1.7, -1.5, 1.0, "reload room", Rockets),
        new("Naval gun 20 cm", 2, "The game's 20 cm naval gun: a 4 m turret, an 8 m barrel.", 1.1, 2.3, -1.2, 1.2, "barbette and handling room", m => Naval(m, 1.0)),
        new("Torpedo sponson", 2, "Two torpedo tubes in an armoured house, 8 m long.", 1.0, 1.3, -6.0, -1.0, "torpedo loading room", m => Old(m, "Torpedo sponson")),
        new("Railgun", 3, "A hull-mounted railgun: its rails run 14 m along the skin towards the bow.", 0.8, 1.3, -14.0, -2.0, "capacitor bank and breech, along the hull", Railgun),
        new("Spinal railgun", 3, "A spinal railgun: its muzzle in the bow, its rails, capacitors and breech 18 m aft through the interior.", 1.0, 18.0, -1.0, 1.0, "rails, capacitor banks and breech, through the interior", Spinal),
        new("Naval gun 40 cm", 3, "The game's 40 cm naval gun, drawn at half its 16 m turret to sit on an L ring.", 1.8, 4.2, -2.0, 2.0, "barbette and shell room", m => Naval(m, 2.0)),
    ];

    /// <summary>The internal pieces that feed a mount (the ammo socket, the shell magazine and the ammo hoist).</summary>
    public static readonly string[] Feeders = ["Ammo socket", "Shell magazine", "Ammo hoist"];

    public static bool IsFeeder(string kind) => Array.IndexOf(Feeders, kind) >= 0;

    public static Mount? MountOf(string kind) => Array.Find(Mounts, m => m.Name == kind);

    public static Weapon? WeaponOf(string name) => Array.Find(Weapons, w => w.Name == name);

    /// <summary>The weapon socket a weapon goes in, when it has one of its own (null: any mount of its size).</summary>
    public static string? SocketOf(string weapon) => Array.Find(Mounts, m => m.Only == weapon)?.Name;

    /// <summary>Whether a weapon fits a mount: a weapon socket's own weapon, nothing on a bare socket, or on any other mount a weapon with no
    /// socket of its own and of the mount's class or smaller.</summary>
    public static bool Fits(string mount, string weapon) => MountOf(mount) is { } m && WeaponOf(weapon) is { } w && !m.Bare
        && (m.Only is { } only ? only == weapon : w.Class <= m.Class && SocketOf(weapon) is null);

    /// <summary>The old weapon pieces, kept so old designs draw, and hidden from the Pieces tab.</summary>
    public static readonly string[] Legacy = ["Torpedo sponson"];

    /// <summary>A new piece: a weapon socket gets its weapon.</summary>
    public static void Init(Piece p)
    {
        if (p.Fit.Length == 0 && MountOf(p.Kind)?.Only is { } only)
            p.Fit = only;
    }

    /// <summary>An old weapon piece as a mount of a matching size with that weapon fitted; a weapon socket with its weapon.</summary>
    public static void Migrate(Piece p)
    {
        Init(p);
        if (p.Kind != "Torpedo sponson")
            return;
        p.Fit = p.Kind;
        p.Kind = "Gun sponson";
    }

    public static void Migrate(ShipDesign d)
    {
        foreach (var p in d.Pieces)
            Migrate(p);
    }

    /// <summary>The new kinds, appended to <see cref="PieceKinds.All"/>: the mounts, the shell magazine and the ammo hoist.</summary>
    public static PieceKind[] Kinds =>
    [
        .. Mounts.Select(k => new PieceKind(k.Name, "Weapons", k.Where, null, "",
            k.Module > 0 ? $"A round module socket {k.Module:0} m across (the game's Round Module Socket {k.Module:0} m, in Opening style): it takes a turret module designed at a Weapon Designer Console, picked per socket, its trunk and works hanging in through the plate (keep rooms out of its hologram)." :
            k.Spinal ? "A spinal railgun socket for the bow's end face: the muzzle in the bow, the gun's rails, capacitors and breech running 18 m aft through the interior (keep rooms out of its hologram)." :
            k.Bare ? $"A bare {k.Name}: an empty turret socket {2 * k.Half:0.#} m across, its bearing, bolt circle and feed couplings open for a gun to come. Nothing fits it yet." :
            k.Only == "Railgun" ? "A railgun socket on the hull: an armoured plate the railgun lies on, its rails 14 m along the skin towards the bow." :
            k.Only is { } only ? $"A {only} socket: a turret ring {2 * k.Half:0.#} m across, its magazine and feed inside." :
            k.Sponson ? "A gun sponson: an armoured tub bulged out of the side, a turntable on top. Fits an M weapon or smaller." :
            k.Ring ? $"A turret ring {2 * k.Half:0.#} m across, its trunk {-k.Base:0.#} m in. Fits {"SML"[k.Class - 1]} weapons or smaller." :
            $"An armoured hull plate {2 * k.Half:0.#} m square that a gun, launcher or turret ring goes through. Fits {"SML"[k.Class - 1]} weapons or smaller.",
            m => DrawMount(m, k, k.Base))),
        new("Shell magazine", "Weapons", "skin", null, "", "A shell magazine inside the hull (the game's large one, 4 m): it feeds the mount it links to (or the nearest).", m =>
        {
            m.Box(-1.0, -2.6, -1.0, 1.0, -0.6, 1.0, Gun);
            m.Box(-0.8, -0.6, -0.8, 0.8, -0.52, 0.8, Armour);
            m.Box(-1.02, -1.7, -1.02, 1.02, -1.62, 1.02, Amber);
            m.Box(-0.2, -0.52, -0.2, 0.2, -0.05, 0.2, Armour);
            m.Box(0.6, -1.0, 1.0, 0.85, -0.85, 1.03, Glow);
        }),
        new("Ammo hoist", "Weapons", "skin", null, "", "An ammo hoist trunk inside the hull: it carries rounds up to the mount it links to (or the nearest).", m =>
        {
            m.Box(-0.25, -3.0, -0.25, 0.25, -0.05, 0.25, Gun);
            for (var y = -2.8; y < -0.2; y += 0.6)
                m.Box(-0.28, y, -0.28, 0.28, y + 0.06, 0.28, Amber);
            m.Box(-0.4, -3.1, -0.4, 0.4, -3.0, 0.4, Armour);
        }),
    ];

    /// <summary>The cladding clearance round a mount (it cuts no hole: its plate or ring covers the skin).</summary>
    public static (double Hx, double Hz, bool Round)? Footprint(string name) => MountOf(name) is { } k ? (Reach(k) + 0.1, Reach(k) + 0.1, k.Ring) : null;

    /// <summary>How far a mount reaches across the skin: its half size, or a module socket's plate (the game part, its plug's rim).</summary>
    private static double Reach(Mount k) => k.Module > 0 && GamePartOf(k) is not null ? k.Module / 2 : k.Half;

    /// <summary>
    /// The game part a mount is (Sean, 2026-12-02: "use the real in-game sockets instead of the part it made"): the hull mounts the game's
    /// Hull Mount S, M and L, the turret rings its Turret Ring S, M and L, the module sockets its Round Module Socket 2 m and 3 m; null for a
    /// mount the game has no part for (the gun sponson, the PDC and railgun sockets), which keeps the designer's own drawing.
    /// </summary>
    public static DesignEngines.Part? GamePartOf(Mount k)
    {
        var size = k.Name[^1];
        var (name, file) = k.Module >= 3 ? ("Round Module Socket 3 m", "Modules/Round/RoundModuleSocket3m.json")
            : k.Module > 0 ? ("Round Module Socket 2 m", "Modules/Round/RoundModuleSocket2m.json")
            : k.Name.StartsWith("Hull mount ", StringComparison.Ordinal) ? ($"Hull Mount {size}", $"ShipWorks/HullMount{size}.json")
            : k.Name.StartsWith("Turret ring ", StringComparison.Ordinal) ? ($"Turret Ring {size}", $"ShipWorks/TurretRing{size}.json")
            : (null, null);
        return name is null || DesignEngines.PartFile(name, file!) is not { Known: true } part ? null : part;
    }

    /// <summary>How far a module socket's face stands over the skin as drawn: its plate is sunk in the skin (the game's face is on it), so the face
    /// shows, just proud of a flat skin, under a fitted turret's plug (15 mm over the face).</summary>
    private const double ModuleFaceProud = 0.008;

    /// <summary>Draws a mount as its game part (<see cref="GamePartOf"/>), in the mount's frame (Y out of the skin, Z towards the bow); false: it has none.</summary>
    private static bool DrawGamePart(DesignMesh m, Mount k)
    {
        if (GamePartOf(k) is not { } part)
            return false;
        if (k.Module > 0)
        {
            // The Round Module Socket: its "module" face on the skin, its plate in the hull (its own y up, out of the skin).
            var at = part.Sockets.GetValueOrDefault("module") ?? [0, 0, 0];
            m.Within(-at[0], -at[1] + ModuleFaceProud, -at[2], [1, 0, 0], [0, 1, 0], [0, 0, 1], () => DesignEngines.DrawPart(m, part, open: true)); // (in Opening style: its middle left out, as the game draws it)
        }
        else if (k.Ring)
        {
            // The Turret Ring: its base on the skin, its top where the weapon stands (k.Top); its trunk is the designer's, short of a room in the way.
            m.Within(0, 0, 0, [1, 0, 0], [0, 1, 0], [0, 0, 1], () => DesignEngines.DrawPart(m, part, (lo, hi) => hi[1] > 0));
        }
        else
        {
            // The Hull Mount: its own +z out of the skin, its +y along the ship (as an engine's: DesignEngines.PartAxes).
            m.Within(0, 0, 0, [-1, 0, 0], [0, 0, 1], [0, 1, 0], () => DesignEngines.DrawPart(m, part));
        }
        return true;
    }

    private static void DrawMount(DesignMesh m, Mount k, double trunk)
    {
        var a = k.Half;
        if (DrawGamePart(m, k))
        {
            if (k.Ring && k.Module == 0 && trunk < -0.005) // (a module socket has no trunk of its own: the turret's goes through its opening)
                m.Frustum(trunk, a * 0.62, 0, a * 0.62, 16, Gun, cap0: true, cap1: false); // the trunk through the skin (short of a room in the way)
            return;
        }
        if (k.Spinal)
        {
            // The muzzle collar in the bow's face (Y out of the bow), its trunk in through the skin.
            m.Frustum(k.Base, a * 0.8, 0, a * 0.8, 20, Gun, cap0: true, cap1: false);
            m.Frustum(0, a, k.Top, a, 20, Armour);
            m.Frustum(k.Top, a * 0.88, k.Top + 0.04, a * 0.88, 20, Amber, cap0: false);
            return;
        }
        if (k.Sponson)
        {
            // The tub: out from the skin along Y, its turntable on top (X up).
            m.Box(-0.9, 0, -a, 0.9, 1.8, a, Armour);
            m.Box(-0.75, 1.8, -a + 0.15, 0.75, 1.9, a - 0.15, Gun);
            m.Box(-0.92, 0.2, -a - 0.02, 0.92, 0.3, a + 0.02, Amber);
            return;
        }
        if (k.Module > 0)
        {
            DrawModule(m, k);
            return;
        }
        if (k.Bare)
        {
            DrawBare(m, k, trunk);
            return;
        }
        if (k.Ring)
        {
            m.Frustum(0, a, k.Top, a, 20, Armour);
            m.Frustum(k.Top, a * 0.92, k.Top + 0.04, a * 0.92, 20, Amber, cap0: false);
            if (trunk < -0.005)
                m.Frustum(trunk, a * 0.62, 0, a * 0.62, 16, Gun, cap0: true, cap1: false); // the trunk through the skin (short of a room in the way)
            return;
        }
        m.Box(-a, k.Base, -a, a, 0.04, a, Armour);                                           // the plate, through the skin
        m.Box(-a + 0.12, 0.04, -a + 0.12, a - 0.12, k.Top, a - 0.12, Gun);
        for (var i = 0; i < 4; i++)
        {
            double sx = i % 2 == 0 ? 1 : -1, sz = i < 2 ? 1 : -1;
            m.Box(sx * (a - 0.1) - 0.05, 0.04, sz * (a - 0.1) - 0.05, sx * (a - 0.1) + 0.05, 0.1, sz * (a - 0.1) + 0.05, Pale); // bolts
        }
        m.Box(-a, 0.04, a - 0.06, a, 0.075, a, Amber);
    }

    /// <summary>
    /// A bare weapon socket (the PDC's, Karl 2026-11-29): a squat armoured collar with an amber lip, a dark well inside it, the bearing plate
    /// a gun's slew ring sits on, with its bolt circle, a dark centre bore, two feed and power couplings and a small status lamp on the lip,
    /// so it reads as a socket waiting for a gun. Each layer stands 3 to 5 mm over the one under it (no coplanar faces).
    /// </summary>
    private static void DrawBare(DesignMesh m, Mount k, double trunk)
    {
        var a = k.Half;
        if (trunk < -0.005)
            m.Frustum(trunk, a * 0.62, 0, a * 0.62, 16, Gun, cap0: true, cap1: false); // the trunk through the skin (short of a room in the way)
        m.Frustum(0, a, 0.14, a * 0.94, 24, Armour);                                     // the collar, bevelled
        m.Frustum(0.14, a * 0.94, 0.145, a * 0.94, 24, Amber, cap0: false);               // its lip
        m.Frustum(0.145, a * 0.8, 0.149, a * 0.8, 24, Black, cap0: false);                // the well
        m.Frustum(0.149, a * 0.56, 0.17, a * 0.56, 24, Gun, cap0: false);                 // the bearing plate
        m.Frustum(0.17, a * 0.2, 0.174, a * 0.2, 12, Black, cap0: false);                 // the centre bore
        for (var i = 0; i < 8; i++)
        {
            double t = (i + 0.5) * Math.PI / 4, x = Math.Cos(t) * a * 0.68, z = Math.Sin(t) * a * 0.68;
            m.Box(x - 0.022, 0.149, z - 0.022, x + 0.022, 0.172, z + 0.022, Pale);        // the bolt circle, in the well
        }
        m.Box(-a * 0.4, 0.17, -0.05, -a * 0.27, 0.205, 0.05, Pale);                       // the feed coupling
        m.Box(a * 0.27, 0.17, -0.05, a * 0.4, 0.205, 0.05, Pale);                         // the power coupling
        m.Box(-0.03, 0.145, -a * 0.9, 0.03, 0.16, -a * 0.84, Glow);                       // the status lamp on the lip, aft
    }

    /// <summary>
    /// A module socket (Sean, 2026-11-30): a low armoured collar round the plug's rim with an amber lip, and inside it the plate's ring and its
    /// dark opening, flush with the skin, so a fitted turret's plug (15 mm over the plate's face) stands on it. Each layer 3 to 5 mm over the
    /// one under it (no coplanar faces).
    /// </summary>
    private static void DrawModule(DesignMesh m, Mount k)
    {
        double r = k.Module / 2, a = k.Half;
        Ring(m, r + 0.01, a, 0, 0.05, Armour);                                            // the collar
        Ring(m, a - 0.06, a - 0.02, 0.05, 0.054, Amber);                                   // its lip
        Ring(m, r * 0.8, r + 0.01, 0, 0.004, Gun);                                         // the plate's ring, on the skin
        m.Frustum(0, r * 0.8, 0.002, r * 0.8, 32, Black, cap0: false);                     // the opening the turret's trunk goes in through
        for (var i = 0; i < 12; i++)
        {
            double t = (i + 0.5) * Math.PI / 6, x = Math.Cos(t) * r * 0.9, z = Math.Sin(t) * r * 0.9;
            m.Box(x - 0.025, 0.004, z - 0.025, x + 0.025, 0.012, z + 0.025, Pale);        // the plate's bolt circle
        }
        m.Box(-0.03, 0.05, -a + 0.025, 0.03, 0.058, -a + 0.075, Glow);                     // the status lamp on the lip, aft
    }

    /// <summary>A flat ring round the frame's Y from radius r0 out to r1, y0 to y1: its top, its outer and inner walls.</summary>
    private static void Ring(DesignMesh m, double r0, double r1, double y0, double y1, string colour)
    {
        const int n = 32;
        for (var i = 0; i < n; i++)
        {
            double t0 = 2 * Math.PI * i / n, t1 = 2 * Math.PI * (i + 1) / n;
            double c0 = Math.Cos(t0), s0 = Math.Sin(t0), c1 = Math.Cos(t1), s1 = Math.Sin(t1);
            var col = DesignMesh.Hex(colour);
            m.Quad((r0 * c0, y1, r0 * s0), (r0 * c1, y1, r0 * s1), (r1 * c1, y1, r1 * s1), (r1 * c0, y1, r1 * s0), col);
            m.Quad((r1 * c0, y1, r1 * s0), (r1 * c1, y1, r1 * s1), (r1 * c1, y0, r1 * s1), (r1 * c0, y0, r1 * s0), DesignMesh.Tone(col, 0.85));
            m.Quad((r0 * c0, y0, r0 * s0), (r0 * c1, y0, r0 * s1), (r0 * c1, y1, r0 * s1), (r0 * c0, y1, r0 * s0), DesignMesh.Tone(col, 0.75));
        }
    }

    /// <summary>Draws a mount and its weapon. <paramref name="frame"/> sets the mesh's frame to a local origin and axes in the mount's
    /// frame (the weapon on the sponson stands on its turntable, X up). <paramref name="trunk"/>: how far down its trunk goes (k.Base, or less
    /// where a room is in the way: DesignScene.TrunkDepth).</summary>
    public static void Draw(DesignMesh m, Piece p, Mount k, double trunk, Action<double[], double[], double[], double[]> frame)
    {
        DrawMount(m, k, trunk);
        if (WeaponOf(p.Fit) is not { } w)
            return;
        if (k.Sponson)
            frame([0.9, 1.0, 0], [0, -1, 0], [1, 0, 0], [0, 0, 1]);
        else
            frame([0, k.Top, 0], [1, 0, 0], [0, 1, 0], [0, 0, 1]);
        w.Draw(m);
    }

    /// <summary>
    /// The game part a fitted weapon fires as (DesignParts.Systems.cs: the weapon element starts from it and keeps its gun's numbers), or
    /// null when the game has no gun for it (the torpedo sponson: its element stays inert, logged). These matches are by look and class.
    /// </summary>
    public static string? GamePart(string weapon) => weapon switch
    {
        "Flak cannon" => "Flak Cannon", "Rocket battery" => "Rocket Battery", "Naval gun 20 cm" => "Naval Gun 20 cm",
        "Railgun" or "Spinal railgun" => "Zero Day Railgun", "Naval gun 40 cm" => "Naval Gun 40 cm",
        _ => null,
    };

    /// <summary>
    /// A mount piece drawn as its two parts in the ship's frame, at <paramref name="w"/> (one copy's place, a mirrored one's too): the mount
    /// alone and the weapon fitted on it (null: none), each exactly as <see cref="DesignScene.PieceMesh"/> draws them together, so the game
    /// splits the designer's own drawing (DesignParts.Systems.cs) and makes nothing of its own. A mirrored place draws with its winding turned
    /// back, as a mirrored mesh has it.
    /// </summary>
    public static (DesignMesh Mount, DesignMesh? Weapon) Split(Piece p, DesignScene.Place w, double trunk = double.NaN)
    {
        var k = MountOf(p.Kind)!;
        var across = PieceKinds.Find(p.Kind)?.Footprint is not null ? p.Hole : 1;
        double[] ro = [w.O[0] - w.Y[0] * p.Recess, w.O[1] - w.Y[1] * p.Recess, w.O[2] - w.Y[2] * p.Recess];
        var mount = new DesignMesh();
        mount.Frame(ro[0], ro[1], ro[2], w.X, w.Y, w.Z, p.Size, across);
        DrawMount(mount, k, double.IsNaN(trunk) ? k.Base : trunk); // (its trunk as PieceMesh drew it: DesignScene.TrunkDepth)
        DesignMesh? weapon = null;
        if (WeaponOf(p.Fit) is { } wp)
        {
            weapon = new DesignMesh();
            double[] L(double[] v) => [w.X[0] * v[0] + w.Y[0] * v[1] + w.Z[0] * v[2], w.X[1] * v[0] + w.Y[1] * v[1] + w.Z[1] * v[2], w.X[2] * v[0] + w.Y[2] * v[1] + w.Z[2] * v[2]];
            var (lo, ax, ay, az) = k.Sponson ? (new double[] { 0.9, 1.0, 0 }, new double[] { 0, -1, 0 }, new double[] { 1, 0, 0 }, new double[] { 0, 0, 1 })
                : (new double[] { 0, k.Top, 0 }, new double[] { 1, 0, 0 }, new double[] { 0, 1, 0 }, new double[] { 0, 0, 1 });
            var oo = L(lo);
            weapon.Frame(ro[0] + oo[0] * p.Size, ro[1] + oo[1] * p.Size, ro[2] + oo[2] * p.Size, L(ax), L(ay), L(az), p.Size);
            wp.Draw(weapon);
        }
        var det = w.X[0] * (w.Y[1] * w.Z[2] - w.Y[2] * w.Z[1]) - w.X[1] * (w.Y[0] * w.Z[2] - w.Y[2] * w.Z[0]) + w.X[2] * (w.Y[0] * w.Z[1] - w.Y[1] * w.Z[0]);
        if (det < 0)
        {
            Unwind(mount);
            if (weapon != null)
                Unwind(weapon);
        }
        return (mount, weapon);
    }

    /// <summary>Turns every triangle's winding round (its first and last corners swapped, colours with them).</summary>
    private static void Unwind(DesignMesh m)
    {
        for (var t = 0; t < m.Tris; t++)
        {
            for (var c = 0; c < 3; c++)
                (m.P[t * 9 + c], m.P[t * 9 + 6 + c]) = (m.P[t * 9 + 6 + c], m.P[t * 9 + c]);
            if (t * 9 + 8 < m.C.Count)
                for (var c = 0; c < 3; c++)
                    (m.C[t * 9 + c], m.C[t * 9 + 6 + c]) = (m.C[t * 9 + 6 + c], m.C[t * 9 + c]);
        }
    }

    private static void Old(DesignMesh m, string kind) => Array.Find(PieceKinds.All, q => q.Name == kind)?.Draw(m);

    /// <summary>The hull railgun on its plate: a breech house, two rails 14 m towards the bow in collars, a glowing muzzle.</summary>
    private static void Railgun(DesignMesh m)
    {
        m.Box(-1.0, 0, -3.0, 1.0, 0.9, 1.5, Armour);
        m.Box(-0.55, 0.9, -2.0, -0.25, 1.4, 14.0, Gun);
        m.Box(0.25, 0.9, -2.0, 0.55, 1.4, 14.0, Gun);
        for (var z = 0.0; z < 13; z += 2.5)
            m.Box(-0.7, 0.85, z, 0.7, 1.55, z + 0.4, Armour);
        m.Box(-0.2, 1.0, 13.6, 0.2, 1.3, 14.05, Blue);
    }

    /// <summary>The spinal railgun, Y out of the bow: its rail tips 1.2 m out of the collar, the rails 18 m aft inside the hull in their
    /// collars, capacitor banks either side and the breech at the end.</summary>
    private static void Spinal(DesignMesh m)
    {
        m.Box(-0.55, -18.0, -0.3, -0.25, 1.2, 0.3, Gun);
        m.Box(0.25, -18.0, -0.3, 0.55, 1.2, 0.3, Gun);
        m.Box(-0.2, 0.9, -0.15, 0.2, 1.25, 0.15, Blue);                    // the muzzle's glow between the rails
        for (var y = -16.0; y < 0; y += 2.5)
            m.Box(-0.75, y, -0.5, 0.75, y + 0.4, 0.5, Armour);              // the rail collars
        for (var y = -15.0; y < -3; y += 4.0)
        {
            m.Box(-1.0, y, -0.9, -0.62, y + 3.0, 0.9, Pale);                // capacitor banks, port and starboard
            m.Box(0.62, y, -0.9, 1.0, y + 3.0, 0.9, Pale);
            m.Box(-1.02, y + 1.4, -0.92, 1.02, y + 1.5, 0.92, Amber);
        }
        m.Box(-0.95, -18.0, -0.95, 0.95, -16.2, 0.95, Armour);             // the breech
    }

    private static void Flak(DesignMesh m)
    {
        m.Box(-0.5, 0, -0.5, 0.5, 0.85, 0.5, Gun);
        m.Box(-0.4, 0.85, -0.4, 0.4, 0.95, 0.35, Armour);
        m.Barrel(-0.17, 0.45, 0.5, 3.5, 0.06, 8, Black);
        m.Barrel(0.17, 0.45, 0.5, 3.5, 0.06, 8, Black);
        m.Box(-0.3, 0.3, 3.2, 0.3, 0.6, 3.3, Armour);
    }

    private static void Rockets(DesignMesh m)
    {
        m.Frustum(0, 0.9, 0.3, 0.8, 14, Armour);
        m.Box(-0.15, 0.3, -0.2, 0.15, 0.9, 0.2, Gun);
        m.Box(-1.0, 0.8, -1.2, 1.0, 2.0, 1.0, Gun);
        for (var x = -0.75; x < 0.8; x += 0.5)
            for (var y = 1.05; y < 1.9; y += 0.4)
                m.Box(x - 0.17, y - 0.15, 1.0, x + 0.17, y + 0.15, 1.03, Black);
        m.Box(-1.02, 1.85, -1.22, 1.02, 1.92, 1.02, Amber);
    }

    /// <summary>A naval gun's turret at scale s (1: the 20 cm, a 4 m house and an 8 m barrel).</summary>
    private static void Naval(DesignMesh m, double s)
    {
        m.Frustum(0, 1.9 * s, 0.3 * s, 1.85 * s, 20, Armour);
        m.Box(-1.6 * s, 0.3 * s, -1.8 * s, 1.6 * s, 1.5 * s, 1.0 * s, Gun);
        m.Box(-1.3 * s, 0.3 * s, 1.0 * s, 1.3 * s, 1.2 * s, 1.8 * s, Gun);       // the sloped face, in two steps
        m.Box(-1.62 * s, 1.5 * s, -1.82 * s, 1.62 * s, 1.56 * s, 1.0 * s, Armour);
        m.Barrel(0, 0.85 * s, 1.8 * s, 9.0 * s, 0.24 * s, 12, Black);
        m.Barrel(0, 0.85 * s, 1.8 * s, 3.0 * s, 0.36 * s, 12, Armour);               // the mantlet and recoil sleeve
        m.Box(1.0 * s, 1.56 * s, -1.4 * s, 1.4 * s, 1.8 * s, -0.8 * s, Pale);          // the rangefinder hood
    }

    /// <summary>A weapon's reserved volume in its mount's frame: centre and half sizes (X across, Y out, Z towards the bow).</summary>
    public static (double[] C, double[] H)? Reserve(Piece p)
    {
        if (MountOf(p.Kind) is { Module: > 0 } mk)
        {
            if (p.Module.Length == 0)
                return null;
            // A module socket's turret: its trunk and works down the plate's opening, its plug's width across, from the plate's back in.
            double mt = mk.Base - 0.02, mb = mk.Base - ModuleDepth(mk), mr = mk.Module / 2 * 0.8;
            return ([0, (mt + mb) / 2, 0], [mr, (mt - mb) / 2, mr]);
        }
        if (MountOf(p.Kind) is not { } k || WeaponOf(p.Fit) is not { } w)
            return null;
        double top = k.Base - 0.02, bot = k.Base - w.Depth;
        return ([0, (top + bot) / 2, (w.Z0 + w.Z1) / 2], [w.Hx, (top - bot) / 2, (w.Z1 - w.Z0) / 2]);
    }

    /// <summary>A piece's reserved volumes in the world (one per spot: its pair and mirror twins), as a centre and three half axes.</summary>
    public static List<(double[] C, double[] A, double[] B, double[] D)> Boxes(ShipDesign d, Piece p)
    {
        var list = new List<(double[], double[], double[], double[])>();
        if (Reserve(p) is not { } r || d.Hull(p.Hull) is not { } h)
            return list;
        var w = DesignScene.Where(h, p);
        double s = p.Size;
        double[] o = [w.O[0] - w.Y[0] * p.Recess, w.O[1] - w.Y[1] * p.Recess, w.O[2] - w.Y[2] * p.Recess];
        double[] V(double[] a, double f) => [a[0] * f, a[1] * f, a[2] * f];
        double[] c = [o[0] + s * (w.X[0] * r.C[0] + w.Y[0] * r.C[1] + w.Z[0] * r.C[2]), o[1] + s * (w.X[1] * r.C[0] + w.Y[1] * r.C[1] + w.Z[1] * r.C[2]), o[2] + s * (w.X[2] * r.C[0] + w.Y[2] * r.C[1] + w.Z[2] * r.C[2])];
        var ax = V(w.X, s * r.H[0]); var ay = V(w.Y, s * r.H[1]); var az = V(w.Z, s * r.H[2]);
        list.Add((c, ax, ay, az));
        static double[] F(double[] a, double cx) => [2 * cx - a[0], a[1], a[2]];
        static double[] Fv(double[] a) => [-a[0], a[1], a[2]];
        var pair = p.Pair && h.Copies == 2;
        if (pair)
            list.Add((F(c, 0), Fv(ax), Fv(ay), Fv(az)));
        if (p.Mirror)
        {
            var cx = h.CopyX(Math.Min(p.Copy, h.Copies - 1));
            var mc = F(c, cx);
            list.Add((mc, Fv(ax), Fv(ay), Fv(az)));
            if (pair)
                list.Add((F(mc, 0), ax, ay, az));
        }
        return list;
    }

    /// <summary>What clips a reserved volume: the first room it runs into, or the skin (null: it is clear).</summary>
    public static string? Clipped(ShipDesign d, Piece p, (double[] C, double[] A, double[] B, double[] D) b)
    {
        var h = d.Hull(p.Hull)!;
        var rooms = new (Room Room, double[] Box)[d.Rooms.Count];
        for (var r = 0; r < d.Rooms.Count; r++)
            rooms[r] = (d.Rooms[r], DesignScene.Outer(d, d.Rooms[r]));
        const int n = 4;
        var skin = false;
        for (var i = 0; i <= n; i++)
            for (var j = 0; j <= n; j++)
                for (var k = 0; k <= n; k++)
                {
                    double fa = (2.0 * i / n - 1) * 0.97, fb = (2.0 * j / n - 1) * 0.97, fc = (2.0 * k / n - 1) * 0.97;
                    double x = b.C[0] + b.A[0] * fa + b.B[0] * fb + b.D[0] * fc, y = b.C[1] + b.A[1] * fa + b.B[1] * fb + b.D[1] * fc, z = b.C[2] + b.A[2] * fa + b.B[2] * fb + b.D[2] * fc;
                    foreach (var (r, bx) in rooms)
                    {
                        if (x <= bx[0] || x >= bx[1] || y <= bx[2] || y >= bx[3] || z <= bx[4] || z >= bx[5])
                            continue;
                        if (r.ToHull)
                        {
                            var dk = d.DeckOf(r);
                            var v = d.Stacked ? y : z;
                            var up = d.Stacked ? dk.Floor - z : y - dk.Floor;
                            var (el, er) = DesignScene.Edges(d, r, v, Math.Clamp(up, 0, dk.Height));
                            if (x <= el || x >= er)
                                continue;
                        }
                        return DesignScene.Name(r);
                    }
                    if (h.Depth(x, y, z) < -0.02)
                        skin = true;
                }
        return skin ? "the skin" : null;
    }

    /// <summary>The checks: a weapon's reserved volume clipped by a room or the skin, or a weapon too big for its mount.</summary>
    public static void Check(ShipDesign d, DesignScene.Check c)
    {
        foreach (var p in d.Pieces)
        {
            if (MountOf(p.Kind) is { Module: > 0 } && p.Module.Length > 0)
            {
                foreach (var b in Boxes(d, p))
                    if (Clipped(d, p, b) is { } what)
                    {
                        c.Issues.Add(new("warn", $"The {p.Module}'s trunk and works (the hologram behind its {p.Kind}) are clipped by {what}: move the socket or the room", $"piece:{p.Id}"));
                        break;
                    }
                continue;
            }
            if (MountOf(p.Kind) is not { } k || p.Fit.Length == 0)
                continue;
            if (!Fits(p.Kind, p.Fit))
            {
                c.Issues.Add(new("error", $"The {p.Fit} is too big for the {p.Kind}: pick a bigger mount", $"piece:{p.Id}"));
                continue;
            }
            foreach (var b in Boxes(d, p))
                if (Clipped(d, p, b) is { } what)
                {
                    c.Issues.Add(new("warn", $"The {p.Fit}'s {WeaponOf(p.Fit)!.Reserve} (the hologram behind its {p.Kind}) is clipped by {what}: move the mount or the room", $"piece:{p.Id}"));
                    break;
                }
        }
    }

    /// <summary>The reserved volumes as JSON for the page: [[centre, half axis A, B, D, clipped (1) or clear (0)], ...].</summary>
    public static string Json(ShipDesign d, Piece p)
    {
        var bs = Boxes(d, p);
        if (bs.Count == 0)
            return "[]";
        return "[" + string.Join(',', bs.Select(b => "[" + string.Join(',', b.C.Concat(b.A).Concat(b.B).Concat(b.D).Select(ShipDesign.S)) + "," + (Clipped(d, p, b) is null ? 0 : 1) + "]")) + "]";
    }
}
