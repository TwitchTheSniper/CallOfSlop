namespace CallOfSlop.ShipDesigner;

/// <summary>
/// Weapon mounts and module sockets (Karl, 2026-11-26; Sean 2026-12-02, Ship Designer brief F: the old fitted weapons are retired). A weapon
/// on a design is a module from the Weapon Designer in a module socket on the skin, named per socket (<see cref="Piece.Module"/>): a turret
/// in a round Module socket S or M, a hardpoint's guns on a square Hardpoint socket S or M, a missile battery in a Missile box or Missile
/// cells socket, a spinal gun in the Spinal socket on the bow's end face. Each is the game's own socket part (Round Module Socket 2 m and
/// 3 m, Module Socket 1x3, 2x3 and 3x3) set to that module's style. A module reserves an internal volume behind its socket for its works,
/// drawn as a hologram box; a room or the skin clipping it is a warning. Shell magazines and ammo hoists link to a socket as the ammo
/// socket's feed does. The Hull mount S, M and L and the Turret ring S, M and L are the game's Hull Mount and Turret Ring, built as those
/// parts (DesignParts.Systems.cs), empty for a player to fit by hand.
/// <para>
/// Retired (Sean, 2026-12-02), converted on load (<see cref="Migrate(Piece, string)"/>): a PDC socket is a Module socket S; a gun sponson,
/// hull mount or turret ring with a fitted gun is a module socket of its class with the shipped turret of that size; the hull railgun socket
/// a Hardpoint socket M with twin cannons; the spinal railgun socket the Spinal socket with the shipped spinal gun; a torpedo sponson a
/// Missile box socket with the shipped missile box (2.25 m deep: the cells' 4.5 m run through the rooms behind a side).
/// </para>
/// </summary>
public static class PieceWeapons
{
    private const string Armour = PieceKinds.Armour, Gun = PieceKinds.Gun, Amber = PieceKinds.Amber, Glow = PieceKinds.Glow, Pale = PieceKinds.Pale, Black = PieceKinds.Black;

    /// <summary>
    /// A mount: its size class (1 S, 2 M, 3 L), its half size on the skin, its top over the skin and how deep it goes in (a reserved volume
    /// starts behind that); Ring: round; Where: the surface it goes on (PieceKind.Where); Spinal: its module fires out of the end face. A module
    /// socket has <paramref name="Module"/> > 0: a round plug's diameter (ModL 0) or a square plug's cells across and <paramref name="ModL"/>
    /// along, and <paramref name="Takes"/>, the Weapon Designer mount it takes ("turret", "hardpoint", "spinal", "launcher": a design file's
    /// "mount.kind"; a launcher's kind by its size, the Box 2x3, the Cells 3x3).
    /// </summary>
    public sealed record Mount(string Name, int Class, double Half, double Top, double Base, bool Ring, string Where = "skin", bool Spinal = false, double Module = 0, int ModL = 0, string Takes = "");

    /// <summary>The game's sizes: hull mounts 1.5, 2.5 and 4 m square, 30 cm thick; turret rings 1, 1.6 and 2.4 m across. Then the module
    /// sockets: Round Module Socket 2 m and 3 m and Module Socket 1x3, 2x3 and 3x3, their plate's face on the skin, a collar ModuleLip past the
    /// plug's edge. Appended in the order they came (an order the palette shows).</summary>
    public static readonly Mount[] Mounts =
    [
        new("Hull mount S", 1, 0.75, 0.07, -0.3, false), new("Hull mount M", 2, 1.25, 0.07, -0.3, false), new("Hull mount L", 3, 2.0, 0.07, -0.3, false),
        new("Turret ring S", 1, 0.5, 0.25, -0.6, true), new("Turret ring M", 2, 0.8, 0.32, -1.0, true), new("Turret ring L", 3, 1.2, 0.4, -1.5, true),
        new("Module socket S", 1, 1.0 + ModuleLip, 0.05, -ModulePlate, true, Module: 2, Takes: "turret"),
        new("Module socket M", 2, 1.5 + ModuleLip, 0.05, -ModulePlate, true, Module: 3, Takes: "turret"),
        new("Hardpoint socket S", 1, 1.5 + ModuleLip, 0.05, -ModulePlate, false, Module: 1, ModL: 3, Takes: "hardpoint"),
        new("Hardpoint socket M", 2, 1.5 + ModuleLip, 0.05, -ModulePlate, false, Module: 2, ModL: 3, Takes: "hardpoint"),
        new("Missile box socket", 2, 1.5 + ModuleLip, 0.05, -ModulePlate, false, Module: 2, ModL: 3, Takes: "launcher"),
        new("Missile cells socket", 3, 1.5 + ModuleLip, 0.05, -ModulePlate, false, Module: 3, ModL: 3, Takes: "launcher"),
        new("Spinal socket", 3, 1.0 + ModuleLip, 0.05, -ModulePlate, true, "fore", Spinal: true, Module: 2, Takes: "spinal"),
    ];

    /// <summary>A module socket's collar past its plug's edge, and its plate's thickness behind the skin (the game's Round Module Socket: 0.12 m).</summary>
    public const double ModuleLip = 0.15, ModulePlate = 0.12;

    /// <summary>
    /// How deep a module socket's module reaches in behind the skin, for its reserve: the shipped one's of its kind (Module Turret S 1.25 m,
    /// M 1.75 m: WeaponDesign.Shipped; Module Spinal S 2.5 m; the missile box and cells as --weapon-check builds them); 0 for a hardpoint, whose
    /// guns stand proud of the plate. The game works the real depth out from the module it is given.
    /// </summary>
    public static double ModuleDepth(Mount k) => k.Takes switch
    {
        "turret" => k.Module >= 3 ? 1.75 : 1.25,
        "spinal" => SpinalDepth,
        "launcher" => k.Module >= 3 ? CellsDepth : BoxDepth,
        _ => 0,
    };

    public const double SpinalDepth = 2.5, BoxDepth = BoxDepthM, CellsDepth = CellsDepthM;
    private const double BoxDepthM = 2.25, CellsDepthM = 4.5; // (measured 2026-12-03: --weapon-check "Module Missile Box 2x3,Module Missile Cells 3x3" sets its stand 2.25 and 4.5 m deep)

    /// <summary>Whether a piece is a module socket (it takes a Weapon Designer module).</summary>
    public static bool IsModuleSocket(string kind) => MountOf(kind) is { Module: > 0 };

    /// <summary>A module socket's game part's name: "Round Module Socket 2 m" or "Module Socket 2x3" (WeaponDesign.SocketName's words).</summary>
    public static string? SocketName(Mount k) => k.Module <= 0 ? null : k.ModL == 0 ? $"Round Module Socket {k.Module:0} m" : $"Module Socket {k.Module:0}x{k.ModL}";

    /// <summary>
    /// The modules a socket offers from the game's own (the player's Weapon Designer designs are added by the game's screen): the shipped
    /// turrets and spinal gun, and the starting designs, of the socket's kind and size. By name: the game makes each from its shipped
    /// blueprint or its starting design (DesignParts.Turrets.cs).
    /// </summary>
    public static IEnumerable<string> Offers(Mount k) => k.Takes switch
    {
        "turret" => k.Module >= 3 ? ["Module Turret M", "Module Turret M Assembled"] : ["Module Turret S", "Module Turret S Assembled"],
        "hardpoint" => k.Module >= 2 ? [HardpointM] : ["Module Hardpoint S Assembled"],
        "launcher" => k.Module >= 3 ? [Cells] : [Box],
        "spinal" => [SpinalS],
        _ => [],
    };

    /// <summary>The shipped modules the retired weapons convert to.</summary>
    public const string TurretS = "Module Turret S", TurretM = "Module Turret M", SpinalS = "Module Spinal S", Box = "Module Missile Box 2x3", Cells = "Module Missile Cells 3x3", HardpointM = "Module Hardpoint M Cannons";

    /// <summary>The internal pieces that feed a mount (the ammo socket, the shell magazine and the ammo hoist).</summary>
    public static readonly string[] Feeders = ["Ammo socket", "Shell magazine", "Ammo hoist"];

    public static bool IsFeeder(string kind) => Array.IndexOf(Feeders, kind) >= 0;

    public static Mount? MountOf(string kind) => Array.Find(Mounts, m => m.Name == kind);

    /// <summary>The retired weapon pieces (Sean, 2026-12-02), each converted on load (<see cref="Migrate(Piece, string)"/>): no piece of these kinds is made.</summary>
    public static readonly string[] Legacy = ["Gun sponson", "PDC socket", "Railgun socket", "Spinal railgun socket", "Torpedo sponson"];

    /// <summary>The retired fitted weapons by size class (1 S, 2 M, 3 L): a mount that carried one becomes a module socket of that class.</summary>
    private static int OldClass(string weapon) => weapon switch
    {
        "Flak cannon" => 1,
        "Rocket battery" or "Naval gun 20 cm" or "Torpedo sponson" => 2,
        "Railgun" or "Spinal railgun" or "Naval gun 40 cm" => 3,
        _ => 0,
    };

    /// <summary>
    /// A piece as saved before the old weapons were retired (Sean, 2026-12-02; <paramref name="fit"/>: the weapon its mount carried, the
    /// saved "fit"), as the piece it is now: a PDC socket an empty Module socket S; a gun sponson an empty Module socket M; a torpedo sponson
    /// (or a mount carrying one) a Missile box socket with the shipped box (the class of the sponson; the 3x3 cells' works reach 4.5 m in,
    /// through the rooms behind a ship's side); the railgun sockets a Hardpoint socket M with twin cannons and
    /// the Spinal socket with the shipped spinal gun; a hull mount or turret ring carrying a gun the module socket of its class (S, else M)
    /// with the shipped turret of that size. Its place, side, mirror and pair stay. Logged, once a piece.
    /// </summary>
    public static void Migrate(Piece p, string fit)
    {
        var was = p.Kind;
        (string Kind, string Module)? to = p.Kind switch
        {
            "PDC socket" => ("Module socket S", ""),
            "Railgun socket" => ("Hardpoint socket M", HardpointM),
            "Spinal railgun socket" => ("Spinal socket", SpinalS),
            "Torpedo sponson" => ("Missile box socket", Box),
            _ when fit == "Torpedo sponson" => ("Missile box socket", Box),
            "Gun sponson" => OldClass(fit) == 1 ? ("Module socket S", TurretS) : ("Module socket M", fit.Length > 0 ? TurretM : ""),
            _ when MountOf(p.Kind) is { Module: 0 } && OldClass(fit) > 0 => OldClass(fit) == 1 ? ("Module socket S", TurretS) : ("Module socket M", TurretM),
            _ => null,
        };
        if (to is not { } t)
            return;
        (p.Kind, p.Module, p.ModuleDesign) = (t.Kind, t.Module, "");
        if (p.Kind == "Spinal socket")
            p.Surface = "fore";
        Console.WriteLine($"[designer] piece {p.Id}: the retired {was}{(fit.Length > 0 && fit != was ? $" with its {fit}" : "")} is a {p.Kind}{(p.Module.Length > 0 ? $" with the {p.Module}" : "")} now (Ship Designer brief F)");
    }

    /// <summary>A new piece: the Spinal socket comes with the shipped spinal gun (the bow's one weapon), every other socket empty.</summary>
    public static void Init(Piece p)
    {
        if (p.Kind == "Spinal socket" && p.Module.Length == 0)
            p.Module = SpinalS;
    }

    /// <summary>The kinds, appended to <see cref="PieceKinds.All"/>: the mounts and sockets, the shell magazine and the ammo hoist.</summary>
    public static PieceKind[] Kinds =>
    [
        .. Mounts.Select(k => new PieceKind(k.Name, "Weapons", k.Where, null, "",
            k.Module > 0 ? $"{(k.Spinal ? "A spinal socket for the bow's end face: the" : "The")} game's {SocketName(k)}, set for {Takes(k)} designed at a Weapon Designer Console, picked per socket{(ModuleDepth(k) > 0 ? ": its works hang in through the plate (keep rooms out of its hologram)" : ": its guns stand proud of the plate and fire towards the bow")}." :
            k.Ring ? $"The game's Turret Ring {k.Name[^1]}, {2 * k.Half:0.#} m across: an empty ring for a turret built on it by hand." :
            $"The game's Hull Mount {k.Name[^1]}, an armoured hull plate {2 * k.Half:0.#} m square: an empty mount a gun, launcher or turret ring goes through, fitted by hand.",
            m => DrawMount(m, k))),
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

    private static string Takes(Mount k) => k.Takes switch
    {
        "turret" => $"a {(k.Module >= 3 ? "3 m (size M)" : "2 m (size S)")} turret",
        "hardpoint" => $"a size {(k.Module >= 2 ? "M" : "S")} hardpoint's guns",
        "launcher" => k.Module >= 3 ? "a missile cells battery" : "a missile box",
        _ => "a spinal gun",
    };

    /// <summary>
    /// The cladding clearance round a mount (it cuts no hole: its plate or ring covers the skin): across (X) and along (Z). A round one is a
    /// circle just outside its flange (socket visuals brief S2: the cut followed a 16-sided outline 10 cm out, and the cladding's own
    /// clearance for its plates' rise came on top of that), cut on a finer outline (DesignScene's RoundFoot) and finished with a trim ring
    /// over the plates' cut edge (<see cref="TrimRing"/>).
    /// </summary>
    public static (double Hx, double Hz, bool Round)? Footprint(string name) => MountOf(name) is { } k
        ? k.Module > 0 && k.ModL > 0 ? (k.Module / 2 + 0.1, k.ModL / 2.0 + 0.1, false) : k.Ring ? (Reach(k) + RoundClear, Reach(k) + RoundClear, true) : (Reach(k) + 0.1, Reach(k) + 0.1, false)
        : null;

    /// <summary>A round mount's clearance past its flange before the cladding's own (its plates' rise: DesignScene's Cutout.Resolve).</summary>
    public const double RoundClear = 0.02;

    /// <summary>The trim ring's metal: the socket kit's flange (PartKit SocketLook.Flange, WeaponLook.Frame).</summary>
    public const string TrimColour = "#2c3136";

    /// <summary>
    /// The trim ring over the cladding's cut edge round a round mount (socket visuals brief S2), into the body's cladding mesh: a flat band
    /// from 2 cm inside the cut's edge (radius <paramref name="r"/>) to 2.5 cm past it, 4 mm over the plates' top (<paramref name="rise"/>
    /// over the skin), with a lip down to just under the skin on its inside, so the plates' trimmed edge and their skirts are hidden under
    /// it. Laid on the skin's curve: each of its points is found on the skin along the opening's normal (<paramref name="at"/>: u, v, n in
    /// the opening's frame to the world), as the plates are. World points, as the cladding is laid.
    /// </summary>
    public static void TrimRing(DesignMesh m, HullBody h, Func<double, double, double, (double X, double Y, double Z)> at, double r, double rise)
    {
        var n = Math.Clamp((int)Math.Ceiling(2 * Math.PI * r / 0.08), 24, 128);
        double ri = Math.Max(0.05, r - 0.02), ro = r + 0.025, top = rise + 0.004;
        var col = DesignMesh.Hex(TrimColour);
        // The skin's height along the normal at (u, v): where the body's depth crosses nought, by halving (0 if no crossing: a flat piece).
        double Skin(double u, double v)
        {
            double lo = -0.6, hi = 0.6;
            var (lx, ly, lz) = at(u, v, lo);
            if (!(h.Depth(lx, ly, lz) > 0))
                return 0;
            var (hx, hy, hz) = at(u, v, hi);
            if (h.Depth(hx, hy, hz) > 0)
                return 0;
            for (var k = 0; k < 24; k++)
            {
                var mid = (lo + hi) * 0.5;
                var (mx, my, mz) = at(u, v, mid);
                if (h.Depth(mx, my, mz) > 0)
                    lo = mid;
                else
                    hi = mid;
            }
            return (lo + hi) * 0.5;
        }
        var inner = new (double, double, double)[n + 1];
        var innerLow = new (double, double, double)[n + 1];
        var outer = new (double, double, double)[n + 1];
        var outerLow = new (double, double, double)[n + 1];
        for (var i = 0; i <= n; i++)
        {
            var a = 2 * Math.PI * (i % n) / n;
            double c = Math.Cos(a), s = Math.Sin(a);
            double si = Skin(ri * c, ri * s), so = Skin(ro * c, ro * s);
            inner[i] = at(ri * c, ri * s, si + top);
            innerLow[i] = at(ri * c, ri * s, si - 0.005);
            outer[i] = at(ro * c, ro * s, so + top);
            outerLow[i] = at(ro * c, ro * s, so + top - 0.012);
        }
        // (each quad wound to face out of the skin, whichever way round the opening's frame turns)
        var (o0, o1) = (at(0, 0, 0), at(0, 0, 1));
        var (e0, e1, e2) = (at(1, 0, 0), at(0, 1, 0), o0);
        double ax = e0.X - e2.X, ay = e0.Y - e2.Y, az = e0.Z - e2.Z, bx = e1.X - e2.X, by = e1.Y - e2.Y, bz = e1.Z - e2.Z;
        var flip = (ay * bz - az * by) * (o1.X - o0.X) + (az * bx - ax * bz) * (o1.Y - o0.Y) + (ax * by - ay * bx) * (o1.Z - o0.Z) < 0;
        void Q((double, double, double) p0, (double, double, double) p1, (double, double, double) p2, (double, double, double) p3, (byte, byte, byte) c)
        {
            if (flip)
                m.Quad(p0, p3, p2, p1, c, false);
            else
                m.Quad(p0, p1, p2, p3, c, false);
        }
        for (var i = 0; i < n; i++)
        {
            Q(inner[i], outer[i], outer[i + 1], inner[i + 1], col);                                 // (its top)
            Q(innerLow[i], inner[i], inner[i + 1], innerLow[i + 1], DesignMesh.Tone(col, 0.8));     // (its inner lip, down past the plates' edge)
            Q(outer[i], outerLow[i], outerLow[i + 1], outer[i + 1], DesignMesh.Tone(col, 0.9));     // (its outer edge over the plates)
        }
    }

    /// <summary>How far a mount reaches across the skin: its half size, or a round module socket's plate (the game part, its plug's rim).</summary>
    private static double Reach(Mount k) => k.Module > 0 && GamePartOf(k) is not null ? k.Module / 2 : k.Half;

    /// <summary>
    /// The game part a mount is (Sean, 2026-12-02: "use the real in-game sockets instead of the part it made"): the hull mounts the game's
    /// Hull Mount S, M and L, the turret rings its Turret Ring S, M and L, the module sockets its Round Module Socket 2 m and 3 m and Module
    /// Socket 1x3, 2x3 and 3x3. Null where the part file isn't to hand (the designer draws its own stand-in).
    /// </summary>
    public static DesignEngines.Part? GamePartOf(Mount k)
    {
        var size = k.Name[^1];
        var (name, file) = k.Module > 0 && k.ModL == 0 ? (SocketName(k), $"Modules/Round/RoundModuleSocket{k.Module:0}m.json")
            : k.Module > 0 ? (SocketName(k), $"Modules/ModuleSocket{k.Module:0}x{k.ModL}.json")
            : k.Name.StartsWith("Hull mount ", StringComparison.Ordinal) ? ($"Hull Mount {size}", $"ShipWorks/HullMount{size}.json")
            : k.Name.StartsWith("Turret ring ", StringComparison.Ordinal) ? ($"Turret Ring {size}", $"ShipWorks/TurretRing{size}.json")
            : (null, null);
        return name is null || DesignEngines.PartFile(name, file!) is not { Known: true } part ? null : part;
    }

    /// <summary>
    /// A mount's game part's axes in the mount's frame (X across, Y out of the skin, Z towards the bow), as (x, y, z) of the part: the Hull
    /// Mount's own +z is out of the skin and its +y along the ship (as an engine's: DesignEngines.PartAxes); a ring's and a socket's +y is
    /// out; a hardpoint socket is turned half round, so its guns (which fire along the socket's -z: WeaponDesign.HardpointText) face the bow.
    /// The game builds the part on these same axes (DesignParts.Systems.cs, .Turrets.cs).
    /// </summary>
    public static (double[] X, double[] Y, double[] Z) PartAxes(Mount k) =>
        k.Module > 0 ? k.Takes == "hardpoint" ? ([-1, 0, 0], [0, 1, 0], [0, 0, -1]) : ([1, 0, 0], [0, 1, 0], [0, 0, 1])
        : k.Ring ? ([1, 0, 0], [0, 1, 0], [0, 0, 1])
        : ([-1, 0, 0], [0, 0, 1], [0, 1, 0]);

    /// <summary>How far a module socket's face stands over the skin as drawn: its plate is sunk in the skin (the game's face is on it), so the face
    /// shows, just proud of a flat skin, under a fitted module's plug (15 mm over the face).</summary>
    private const double ModuleFaceProud = 0.008;

    /// <summary>Whether a module socket is in the Opening style on a design (the game's <c>Through</c>: its middle left out, a turret's
    /// works or a missile battery passing back through it), as DesignParts.Turrets.cs sets it; a hardpoint's is Proud (its guns stand on its face).</summary>
    public static bool Opening(Mount k) => k.Module > 0 && k.Takes != "hardpoint";

    /// <summary>
    /// Whether a mount shows its blanking cover (socket visuals brief S2, Sean's choice 2: a bolted cover on an empty socket): a module socket
    /// in the Opening style with no module named, and a Hull mount or Turret ring always (a design builds them empty, for a player to fit
    /// by hand; in game the cover is drawn on the real part while nothing is fitted, ConstructRender.Sockets). <paramref name="p"/> null: a
    /// palette picture, empty.
    /// </summary>
    public static bool Covered(Mount k, Piece? p) => k.Module > 0 ? Opening(k) && (p is null || p.Module.Length == 0) : true;

    /// <summary>Draws a mount as its game part (<see cref="GamePartOf"/>), in the mount's frame (Y out of the skin, Z towards the bow), with
    /// its blanking cover when empty (<see cref="Covered"/>); false: it has none.</summary>
    private static bool DrawGamePart(DesignMesh m, Mount k, Piece? p, bool blanks = true)
    {
        if (GamePartOf(k) is not { } part)
            return false;
        var (x, y, z) = PartAxes(k);
        var cover = blanks && Covered(k, p);
        if (k.Module > 0)
        {
            // The module socket: its "module" face on the skin, its plate in the hull (its own y up, out of the skin), drawn as the game draws
            // its style: in Opening style its middle left out (the cover across it while empty), a hardpoint's Proud plate whole.
            var at = part.Sockets.GetValueOrDefault("module") ?? [0, 0, 0];
            double[] o = [-(x[0] * at[0] + y[0] * at[1] + z[0] * at[2]), -(x[1] * at[0] + y[1] * at[1] + z[1] * at[2]) + ModuleFaceProud, -(x[2] * at[0] + y[2] * at[1] + z[2] * at[2])];
            m.Within(o[0], o[1], o[2], x, y, z, () =>
            {
                DesignEngines.DrawPart(m, part, open: Opening(k));
                if (cover)
                    DesignEngines.DrawBlank(m, part);
            });
        }
        else
            m.Within(0, 0, 0, x, y, z, () =>
            {
                DesignEngines.DrawPart(m, part); // (a Hull Mount or Turret Ring: its origin on the skin, the game's part whole)
                if (cover)
                    DesignEngines.DrawBlank(m, part);
            });
        return true;
    }

    /// <summary>Draws a mount: its game part, else a stand-in of the right size (no part files to hand).</summary>
    private static void DrawMount(DesignMesh m, Mount k, Piece? p = null, bool blanks = true)
    {
        if (DrawGamePart(m, k, p, blanks))
            return;
        var a = k.Half;
        if (k.Module > 0 && k.ModL == 0)
        {
            DrawModule(m, k);
            return;
        }
        if (k.Module > 0)
        {
            double hx = k.Module / 2, hz = k.ModL / 2.0;
            m.Box(-hx, k.Base, -hz, hx, 0.004, hz, Gun);                                      // the plate
            m.Box(-hx * 0.8, 0.004, -hz * 0.85, hx * 0.8, 0.008, hz * 0.85, Black);           // its face
            m.Box(-hx, 0.004, -hz, hx, 0.024, -hz + 0.02, Amber);                              // the hazard line across its back
            return;
        }
        if (k.Ring)
        {
            m.Frustum(0, a, k.Top, a, 20, Armour);
            m.Frustum(k.Top, a * 0.92, k.Top + 0.04, a * 0.92, 20, Amber, cap0: false);
            return;
        }
        m.Box(-a, k.Base, -a, a, 0.04, a, Armour);                                           // the plate, through the skin
        m.Box(-a + 0.12, 0.04, -a + 0.12, a - 0.12, k.Top, a - 0.12, Gun);
        m.Box(-a, 0.04, a - 0.06, a, 0.075, a, Amber);
    }

    /// <summary>
    /// A round module socket's stand-in (no part files): a low armoured collar round the plug's rim with an amber lip, and inside it the
    /// plate's ring and its dark opening, flush with the skin. Each layer 3 to 5 mm over the one under it (no coplanar faces).
    /// </summary>
    private static void DrawModule(DesignMesh m, Mount k)
    {
        double r = k.Module / 2, a = k.Half;
        Ring(m, r + 0.01, a, 0, 0.05, Armour);                                            // the collar
        Ring(m, a - 0.06, a - 0.02, 0.05, 0.054, Amber);                                   // its lip
        Ring(m, r * 0.8, r + 0.01, 0, 0.004, Gun);                                         // the plate's ring, on the skin
        m.Frustum(0, r * 0.8, 0.002, r * 0.8, 32, Black, cap0: false);                     // the opening the module's works go in through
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

    /// <summary>Draws a mount in the piece's frame (Y out of the skin, Z towards the bow): <paramref name="p"/>, the piece (its module), or null for a palette picture.</summary>
    public static void Draw(DesignMesh m, Mount k, Piece? p = null, bool blanks = true) => DrawMount(m, k, p, blanks);

    /// <summary>A module's reserved volume in its socket's frame: centre and half sizes (X across, Y out, Z towards the bow); a hull mount's
    /// or a turret ring's own part under the skin (its base, a ring's trunk, coupling and feed stub: the game builds the whole part, which
    /// a room under it would have hanging from its ceiling; brief F's review, 2026-12-03). Null: none (an empty socket, a hardpoint's proud
    /// guns).</summary>
    public static (double[] C, double[] H)? Reserve(Piece p)
    {
        if (MountOf(p.Kind) is { Module: 0 } part)
        {
            // (a ring reaches its trunk's depth and about 30 cm more for the coupling and the feed stub; a hull mount its base plate)
            double pt = -0.02, pb = part.Base - (part.Ring ? 0.3 : 0.02), pr = part.Ring ? part.Half * 0.6 : part.Half * 0.9;
            return ([0, (pt + pb) / 2, 0], [pr, (pt - pb) / 2, pr]);
        }
        if (MountOf(p.Kind) is not { Module: > 0 } mk || p.Module.Length == 0 || ModuleDepth(mk) <= 0)
            return null;
        // Its works down the plate's opening, its plug's width across (a round one's 0.8 of it), from the plate's back in.
        double mt = mk.Base - 0.02, mb = mk.Base - ModuleDepth(mk);
        double mx = mk.ModL == 0 ? mk.Module / 2 * 0.8 : mk.Module / 2 - 0.05, mz = mk.ModL == 0 ? mx : mk.ModL / 2.0 - 0.05;
        return ([0, (mt + mb) / 2, 0], [mx, (mt - mb) / 2, mz]);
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
        var bored = MountOf(p.Kind) is { Module: > 0 } bk && Opening(bk);
        for (var i = 0; i <= n; i++)
            for (var j = 0; j <= n; j++)
                for (var k = 0; k <= n; k++)
                {
                    double fa = (2.0 * i / n - 1) * 0.97, fb = (2.0 * j / n - 1) * 0.97, fc = (2.0 * k / n - 1) * 0.97;
                    double x = b.C[0] + b.A[0] * fa + b.B[0] * fb + b.D[0] * fc, y = b.C[1] + b.A[1] * fa + b.B[1] * fb + b.D[1] * fc, z = b.C[2] + b.A[2] * fa + b.B[2] * fb + b.D[2] * fc;
                    foreach (var (r, bx) in rooms)
                    {
                        if (bored)
                            break; // (a module's bore cuts the rooms it goes through, framed: DesignScene.Bores)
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
        // (a mount's or a ring's own part sits under a curved skin by design: only a room clips it)
        return skin && MountOf(p.Kind) is not { Module: 0 } ? "the skin" : null;
    }

    /// <summary>The checks: a module's reserved volume clipped by a room or the skin, a mount's or a ring's part under the skin by a room.</summary>
    public static void Check(ShipDesign d, DesignScene.Check c)
    {
        foreach (var p in d.Pieces)
        {
            if (MountOf(p.Kind) is not { } mk || mk.Module > 0 && p.Module.Length == 0)
                continue;
            foreach (var b in Boxes(d, p))
                if (Clipped(d, p, b) is { } what)
                {
                    c.Issues.Add(new("warn", mk.Module > 0 ? $"The {p.Module}'s works (the hologram behind its {p.Kind}) are clipped by {what}: move the socket or the room"
                        : $"The {p.Kind}'s part under the skin (its {(mk.Ring ? "trunk" : "base")}, the hologram) is clipped by {what}: the game builds it whole, into the room; move it or the room", $"piece:{p.Id}"));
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
