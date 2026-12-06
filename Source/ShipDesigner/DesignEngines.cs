using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The game's ship engines as Ship Designer pieces (Karl, 2026-12-01: "add the thruster components to ship design, including XS variants
/// ... all the add-on parts, and they should be able to connect to the thruster as designed"). Each piece is one engine: a drive bell
/// (the Drive Nozzle XS, S, M or L) on its engine socket in the skin, with its train of add-ons behind it in the order the player lists them
/// (<see cref="Piece.Train"/>), welded one behind the other on the bell's axis as the game's engines are (docs/sandbox/design/engine-trains.md,
/// ship-works.md): the bell's front at the skin, its mount through it, then each add-on's front on the back of the one before.
/// <para>
/// The game builds every one of them as its real part (DesignParts.Engines.cs), so the game's own rules decide what the engine does: the
/// works it needs and what they serve, the train's zones (hot, feed, supply), its bores, the function pieces. The checks here say the same
/// rules ahead (<see cref="Check"/>), so the designer warns of what the game would hold back.
/// </para>
/// <para>
/// The socket (Sean, 2026-12-03: "the sockets on the ship still aren't functional sockets"): a bell through the skin stands on the game's
/// Round Module Socket of its size (1 m for the XS, 2 m S, 3 m M, 4 m L), set to take engines in the Opening style, and the engine is a
/// module on it: a Round Module Plug of that size, the bell on the plug's top, its train welded to the bell's back and passing back through
/// plug and plate into the hull. So in the game the engine ejects, locks and pulls out as any module does, and a player's own welded
/// engine on a plug of that size goes in its place. A Retro pod keeps its pod.
/// </para>
/// <para>
/// The drawing is each part's own: in the game the very shapes it draws the part with (<see cref="GameMesh"/>), on the web page its part
/// file's boxes (cylinders and tubes as prisms), read through <see cref="PartText"/> from copies built into it (tools/ship-designer). The pieces are square to the ship (the nearest of its 24 turns, <see cref="DesignCatalogue.Axes"/>), as parts on a body are, and
/// drawn at the parts' own size (the piece's Size is not used).
/// </para>
/// </summary>
public static class DesignEngines
{
    public const string Group = "Engines";

    /// <summary>The most add-ons one engine's train lists (the game's ShipWorks.json "trainPieces": past it the game leaves the rest out).</summary>
    public const int MaxTrain = 16;

    /// <summary>The most boxes drawn of one part, and the most sides a cylinder is drawn with (the designer's drawing only).</summary>
    private const int MaxBoxes = 400, MaxSides = 16;

    /// <summary>A part file by its path under Constructs/Parts ("EngineTrain/DriveNozzleXS.json"): its text, or null. Set once at start-up by the game and the page.</summary>
    public static Func<string, string?>? PartText;

    /// <summary>
    /// A head: its piece kind, its bell and the mount it stands on (the Hull Mount through the skin), and the add-ons a new one comes with (a
    /// working engine). <paramref name="Pod"/>: the mount is a pod on the skin (the Retro Pod, brief E) whose front plate holds the bell facing
    /// along the skin, towards the bow (the piece's Z), at the pod's "mount" socket; its train goes in behind it, inside the pod.
    /// </summary>
    private sealed record HeadSpec(string Kind, string Name, string File, string Mount, string MountFile, string[] Starts, bool Pod = false, string Plug = "", string PlugFile = "", bool Dyn = false);

    /// <summary>A bell's engine socket by its diameter (m): the game's Round Module Socket and Round Module Plug of that size.</summary>
    private static HeadSpec Socketed(string kind, string file, int d, string[] starts) =>
        new(kind, kind, file, SocketName(d), $"Modules/Round/RoundModuleSocket{d}m.json", starts, Plug: PlugName(d), PlugFile: $"Modules/Round/RoundModulePlug{d}m.json");

    public static string SocketName(int d) => $"Round Module Socket {d} m";
    public static string PlugName(int d) => $"Round Module Plug {d} m";

    /// <summary>The Retro pod piece (brief E, Sean 2026-12-02: the stand-in Retro drive retired for the game's Retro Pod and a Drive Nozzle XS).</summary>
    public const string RetroPod = "Retro pod";

    private static readonly HeadSpec[] Heads =
    [
        Socketed("Drive Nozzle XS", "EngineTrain/DriveNozzleXS.json", 1, ["Reaction Chamber XS", "Fuel Injector XS", "Igniter XS"]),
        Socketed("Drive Nozzle S", "ShipWorks/DriveNozzleS.json", 2, ["Drive Core S"]),
        Socketed("Drive Nozzle M", "ShipWorks/DriveNozzleM.json", 3, ["Drive Core M", "Fuel Pump M"]),
        Socketed("Drive Nozzle L", "ShipWorks/DriveNozzleL.json", 4, ["Drive Core L", "Fuel Pump L", "Coolant Exchanger L"]),
        new(RetroPod, "Drive Nozzle XS", "EngineTrain/DriveNozzleXS.json", "Retro Pod", "ShipFittings/RetroPod.json", ["Reaction Chamber XS", "Fuel Injector XS", "Igniter XS"], Pod: true),
        new(Dynamic, "Drive Nozzle XS", "EngineTrain/DriveNozzleXS.json", "Round Module Socket 1 m", "Modules/Round/RoundModuleSocket1m.json", ["Reaction Chamber", "Fuel Injector", "Igniter"],
            Plug: "Round Module Plug 1 m", PlugFile: "Modules/Round/RoundModulePlug1m.json", Dyn: true),
    ];

    // ---- the Dynamic Engine (Sean, 2026-12-06: "the user can specify the diameter of the pieces and what pieces are on the stack ... tiny
    // engines as well as huge capital engines ... all made from the same set of parts scaled to the correct sizes using the existing systems")

    /// <summary>
    /// The Dynamic Engine: one engine of any diameter, from 0.3 m to 25 m. Its bell and every piece of its stack are the engine-train kit's
    /// XS parts pressed to size (the Housing die's patterns, each a <c>Pressed Part (housing.PATTERN hollow WxHxL steel)</c> stretched from its
    /// XS part: Pressed.BuildLike), all at one scale, so every piece has the one bore and welds to the next; its socket is a Round Module
    /// Socket of its diameter (at least <see cref="SocketLeast"/>), the four files up to 4 m and a sized one pressed from plate past them
    /// (<c>Pressed Part (plate.roundsocket plate DxH10xD steel)</c>, ModuleSocketParts.SizedRoundText). The XS kit is the 1 m socket's, so
    /// the scale is the diameter in metres; a bell pushes by its mouth's area (240 kN a square metre of socket, under the socket's 750 kN
    /// rating), a chamber, injector and pump serve by their volume, so a pump is needed from 2 MN (2.9 m: ShipWorks.json "torch").
    /// </summary>
    public const string Dynamic = "Dynamic engine";

    /// <summary>A Dynamic Engine's diameter: least, most, step and a new one's (m).</summary>
    public const double DynLeast = 0.3, DynMost = 25, DynStep = 0.1, DynNew = 2;

    /// <summary>The least round socket (ModuleSocketTable.FineLeast: its side controls need the width); a smaller engine stands on it.</summary>
    public const double SocketLeast = 0.8;

    /// <summary>The Housing die's least blank side and the shortest it presses for its across (Pressing.json "across", "aspect"), cm.</summary>
    private const int BlankLeastCm = 15, BlankStepCm = 5;
    private const double BlankAspectLeast = 0.5, BlankAspectMost = 8;

    /// <summary>A bell needs a pump in its train from this push (N): ShipWorks.json drives "torch" "pump" (ConstructWorks.TrainBellNeeds).</summary>
    public const double PumpFrom = 2e6;

    /// <summary>A piece of the kit: its name on the stack, its Housing die pattern, its XS part, and the pattern's preset blank (cm: across, across, long).</summary>
    private sealed record KitPiece(string Name, string Pattern, string Xs, int W, int L);

    /// <summary>The bell (PressParts.ToPress.cs's "drivenozzle", its preset hollow 85x85x100).</summary>
    private static readonly KitPiece Bell = new("Drive Nozzle", "drivenozzle", "Drive Nozzle XS", 85, 100);

    /// <summary>The stack's pieces (PressParts.ToPress.cs: every bored preset 70 cm across, so one scale gives one bore). No Bore Adapter: a Dynamic Engine is one bore.</summary>
    private static readonly KitPiece[] Kit =
    [
        new("Reaction Chamber", "reactionchamber", "Reaction Chamber XS", 70, 110),
        new("Fuel Injector", "fuelinjector", "Fuel Injector XS", 70, 40),
        new("Turbopump Drive", "turbopump", "Turbopump Drive XS", 70, 50),
        new("Cooling Jacket", "coolingjacket", "Cooling Jacket XS", 70, 60),
        new("Reheat Ring", "reheatring", "Reheat Ring XS", 70, 40),
        new("Gimbal Ring", "gimbalring", "Gimbal Ring XS", 70, 40),
        new("Armour Collar", "armourcollar", "Armour Collar XS", 70, 35),
        new("Fuel Buffer", "fuelbuffer", "Fuel Buffer XS", 70, 50),
        new("Igniter", "igniter", "Igniter XS", 70, 35),
        new("Throttle Valve", "throttlevalve", "Throttle Valve XS", 70, 40),
        new("Mixture Controller", "mixture", "Mixture Controller XS", 70, 40),
        new("Fuel Filter", "fuelfilter", "Fuel Filter XS", 70, 35),
        new("Fuel Selector", "fuelselector", "Fuel Selector XS", 70, 40),
        new("Sensor Ring", "sensorring", "Sensor Ring XS", 70, 35),
        new("Train Spacer", "trainspacer", "Train Spacer XS", 70, 40),
    ];

    /// <summary>The names a Dynamic Engine's stack takes.</summary>
    public static IEnumerable<string> KitNames => Kit.Select(k => k.Name);

    public static bool IsKit(string name) => Array.Exists(Kit, k => k.Name == name);

    /// <summary>Whether an engine kind is the Dynamic Engine (its diameter its own, <see cref="Piece.EngineD"/>).</summary>
    public static bool IsDynamic(string kind) => HeadOf(kind) is { Dyn: true };

    /// <summary>A Dynamic Engine's diameter, held to its range and its step.</summary>
    public static double DiameterOf(Piece p) => Math.Clamp(Math.Round(p.EngineD / DynStep) * DynStep, DynLeast, DynMost);

    /// <summary>The diameter (m) of the round socket an engine stands in: a Dynamic Engine's own (at least <see cref="SocketLeast"/>), else its kind's file's; 0 for a pod.</summary>
    public static double SocketDiameter(Piece p)
    {
        if (IsDynamic(p.Kind))
            return Math.Max(SocketLeast, DiameterOf(p));
        return MountPart(p) is { } m && Socketed(p.Kind) ? Math.Round(m.Max[0] - m.Min[0], 1) : 0;
    }

    /// <summary>How far a socketed engine's bell's lip stands off the skin: the plate, the plug and the bell (the shroud thread's second number); 0 for a pod.</summary>
    public static double LipOut(Piece p)
    {
        foreach (var (part, at, role) in Layout(p))
            if (role == "head" && Socketed(p.Kind))
                return at + part.Max[2];
        return 0;
    }

    /// <summary>A blank's side on the press's 5 cm lattice, at least its least.</summary>
    private static int Lattice(double cm) => Math.Max(BlankLeastCm, (int)Math.Round(cm / BlankStepCm, MidpointRounding.AwayFromZero) * BlankStepCm);

    /// <summary>
    /// A kit piece's blank at a scale (cm): its across and its length, kept inside the Housing die's proportions. A works piece that serves
    /// the bell (a chamber, injector or pump) serves by its volume and the bell pushes by its mouth's area, so under 1 m it would starve
    /// the bell: it is pressed longer there, as long as serves the bell's push with 2% to spare (a small engine's long chamber).
    /// </summary>
    private static (int W, int L) BlankOf(KitPiece k, double scale)
    {
        var w = Lattice(k.W * scale);
        var l = Lattice(k.L * scale);
        if (k.Pattern is "reactionchamber" or "fuelinjector")
        {
            var bell = Lattice(Bell.W * scale) / (double)Bell.W; // (the bell's push over the XS's: its mouth's area; a chamber's and an injector's XS serves are the XS bell's push)
            var across = w / (double)k.W;
            l = Math.Max(l, (int)Math.Ceiling(k.L * bell * bell / (across * across) * 1.02 / BlankStepCm - 1e-9) * BlankStepCm);
        }
        var lo = (int)Math.Ceiling(w * BlankAspectLeast / BlankStepCm - 1e-9) * BlankStepCm;
        var hi = (int)Math.Floor(w * BlankAspectMost / BlankStepCm + 1e-9) * BlankStepCm;
        return (w, Math.Clamp(l, Math.Max(BlankLeastCm, lo), hi));
    }

    /// <summary>A kit piece's pressed part's key at a scale, as a press names it (Pressed.KeyOf): the XS preset's own blank at 1, so its catalogue part.</summary>
    private static string KeyOf(KitPiece k, double scale)
    {
        var (w, l) = BlankOf(k, scale);
        return $"Pressed Part (housing.{k.Pattern} hollow {w}x{w}x{l} steel)";
    }

    /// <summary>The round socket's or plug's part name for a diameter: a file's for whole metres to 4 m, else the plate die's key (10 cm steps).</summary>
    public static string RoundName(double d, bool plug)
    {
        var cm = (int)Math.Round(d * 10) * 10;
        if (cm % 100 == 0 && cm / 100 is >= 1 and <= 4)
            return plug ? PlugName(cm / 100) : SocketName(cm / 100);
        return $"Pressed Part (plate.{(plug ? "roundplug" : "roundsocket")} plate {cm}x10x{cm} steel)";
    }

    /// <summary>
    /// A kit piece pressed at a scale, as the designer reads it: its XS part stretched to its blank as the press stretches it (Pressed.BuildLike:
    /// the XS part's solid bounds to the blank, x and y across, z along), its mass by length times across, a bell's push by its mouth's area,
    /// a chamber's, injector's or pump's serves by its volume, its bore by its across. Named by its key, so the game draws and builds the very part.
    /// </summary>
    private static Part? KitPart(KitPiece k, double scale)
    {
        var key = KeyOf(k, scale);
        lock (Parts)
            if (Parts.TryGetValue(key, out var have))
                return have;
        if (PartOf(k.Xs) is not { Known: true } xs)
            return PartOf(k.Xs);
        var (w, l) = BlankOf(k, scale);
        double[] size = [xs.SolidMax[0] - xs.SolidMin[0], xs.SolidMax[1] - xs.SolidMin[1], xs.SolidMax[2] - xs.SolidMin[2]];
        double[] f = [w / 100.0 / Math.Max(1e-3, size[0]), w / 100.0 / Math.Max(1e-3, size[1]), l / 100.0 / Math.Max(1e-3, size[2])];
        var p = Stretched(xs, key, f);
        p.Label = $"{k.Name} ({scale:0.0} m)";
        var across = w / (double)k.W;
        p.Kg = xs.Kg * across * l / k.L;
        p.Force = xs.Force * across * across;
        p.Serves = xs.Serves * across * across * l / k.L;
        p.Bore = xs.Bore * across;
        p.BoreBack = xs.BoreBack * across;
        p.Needs = p.Force > PumpFrom && !p.Needs.Contains("pump") ? [.. p.Needs, "pump"] : p.Needs;
        lock (Parts)
            Parts[key] = p;
        return p;
    }

    /// <summary>A Dynamic Engine's round socket or plug at its diameter, as the designer reads it: the 1 m file's, its ring widened to the
    /// diameter round the footprint's middle (the plate's thickness and the plug's top unchanged), named by its part's name.</summary>
    private static Part? RoundPart(double d, bool plug)
    {
        var name = RoundName(d, plug);
        if (!name.StartsWith("Pressed Part (", StringComparison.Ordinal))
            return PartOf(name);
        lock (Parts)
            if (Parts.TryGetValue(name, out var have))
                return have;
        if (PartOf(plug ? PlugName(1) : SocketName(1)) is not { Known: true } one)
            return PartOf(plug ? PlugName(1) : SocketName(1));
        var p = Stretched(one, name, [d, 1, d]);
        var c = (d - 1) * 0.5; // (a sized footprint's origin is its first metre cell's middle: ModuleSocketParts)
        Shift(p, c, 0, c);
        p.Kg = one.Kg * d * d;
        if (one.Cover is { } b)
            p.Cover = b with { At = [b.At[0] + c, b.At[1], b.At[2] + c], R = b.R + (d - 1) * 0.5 };
        lock (Parts)
            Parts[name] = p;
        return p;
    }

    /// <summary>A copy of a part stretched by <paramref name="f"/> (x, y, z) about its origin: its boxes, sockets and bounds; the rest as the part's.</summary>
    private static Part Stretched(Part src, string name, double[] f)
    {
        var p = new Part
        {
            Name = name, File = src.File, Known = src.Known, Kg = src.Kg, Length = src.Length * f[2], Force = src.Force, Bore = src.Bore, BoreBack = src.BoreBack,
            Works = src.Works, Function = src.Function, Serves = src.Serves, Needs = src.Needs, MountDepth = src.MountDepth * f[2], Cover = src.Cover,
        };
        foreach (var b in src.Boxes)
        {
            double x0 = b.X0 * f[0], x1 = b.X1 * f[0], y0 = b.Y0 * f[1], y1 = b.Y1 * f[1], z0 = b.Z0 * f[2], z1 = b.Z1 * f[2];
            p.Boxes.Add(b with { X0 = Math.Min(x0, x1), X1 = Math.Max(x0, x1), Y0 = Math.Min(y0, y1), Y1 = Math.Max(y0, y1), Z0 = Math.Min(z0, z1), Z1 = Math.Max(z0, z1) });
        }
        foreach (var (k, at) in src.Sockets)
            p.Sockets[k] = [at[0] * f[0], at[1] * f[1], at[2] * f[2]];
        p.SolidMin = [src.SolidMin[0] * f[0], src.SolidMin[1] * f[1], src.SolidMin[2] * f[2]];
        p.SolidMax = [src.SolidMax[0] * f[0], src.SolidMax[1] * f[1], src.SolidMax[2] * f[2]];
        Bounds(p);
        return p;
    }

    /// <summary>Moves a part's boxes, sockets and bounds by (x, y, z).</summary>
    private static void Shift(Part p, double x, double y, double z)
    {
        for (var i = 0; i < p.Boxes.Count; i++)
        {
            var b = p.Boxes[i];
            p.Boxes[i] = b with { X0 = b.X0 + x, X1 = b.X1 + x, Y0 = b.Y0 + y, Y1 = b.Y1 + y, Z0 = b.Z0 + z, Z1 = b.Z1 + z };
        }
        foreach (var k in p.Sockets.Keys.ToList())
            p.Sockets[k] = [p.Sockets[k][0] + x, p.Sockets[k][1] + y, p.Sockets[k][2] + z];
        p.SolidMin = [p.SolidMin[0] + x, p.SolidMin[1] + y, p.SolidMin[2] + z];
        p.SolidMax = [p.SolidMax[0] + x, p.SolidMax[1] + y, p.SolidMax[2] + z];
        Bounds(p);
    }

    /// <summary>An engine's mount (its socket, or a pod), as the designer reads it.</summary>
    public static Part? MountPart(Piece p) => HeadOf(p.Kind) is not { } h ? null : h.Dyn ? RoundPart(Math.Max(SocketLeast, DiameterOf(p)), false) : PartOf(h.Mount);

    /// <summary>A socketed engine's plug (null for a pod).</summary>
    public static Part? PlugPart(Piece p) => HeadOf(p.Kind) is not { Plug.Length: > 0 } h ? null : h.Dyn ? RoundPart(Math.Max(SocketLeast, DiameterOf(p)), true) : PartOf(h.Plug);

    /// <summary>An engine's bell.</summary>
    public static Part? BellPart(Piece p) => HeadOf(p.Kind) is not { } h ? null : h.Dyn ? KitPart(Bell, DiameterOf(p)) : PartOf(h.Name);

    /// <summary>A train name's part on this engine: a kit piece at a Dynamic Engine's scale, else an add-on's file; null when it is neither.</summary>
    public static Part? TrainPart(Piece p, string name) =>
        IsDynamic(p.Kind) ? Array.Find(Kit, k => k.Name == name) is { } k ? KitPart(k, DiameterOf(p)) : null : IsAddOn(name) ? PartOf(name) : null;

    /// <summary>Whether a name goes on this engine's train: a kit piece on a Dynamic Engine, an add-on on the rest.</summary>
    public static bool TakesOn(Piece p, string name) => IsDynamic(p.Kind) ? IsKit(name) : IsAddOn(name);

    /// <summary>
    /// The stand-in drives retired by brief E (Sean, 2026-12-02), and the engine an old design's piece becomes on load: the Main drive a Drive
    /// Nozzle M with its starting train, the Small and Lift drives a Drive Nozzle S (the Lift on the belly, where it was), the Retro drive a
    /// Retro pod. The piece keeps its place; its Size is dropped (the parts have their own).
    /// </summary>
    public static string Retired(string kind) => kind switch
    {
        "Main drive" => "Drive Nozzle M",
        "Small drive" or "Lift drive" => "Drive Nozzle S",
        "Retro drive" => RetroPod,
        _ => kind,
    };

    /// <summary>The add-ons a train takes, by name and part file: the ship works pieces of every size, then the XS engine-train pieces.</summary>
    private static readonly (string Name, string File)[] AddOnFiles =
    [
        ("Drive Core XS", "ShipWorks/DriveCoreXS.json"),
        ("Drive Core S", "ShipWorks/DriveCoreS.json"),
        ("Drive Core M", "ShipWorks/DriveCoreM.json"),
        ("Drive Core L", "ShipWorks/DriveCoreL.json"),
        ("Fuel Pump M", "ShipWorks/FuelPumpM.json"),
        ("Fuel Pump L", "ShipWorks/FuelPumpL.json"),
        ("Coolant Exchanger L", "ShipWorks/CoolantExchangerL.json"),
        ("Reaction Chamber XS", "EngineTrain/ReactionChamberXS.json"),
        ("Fuel Injector XS", "EngineTrain/FuelInjectorXS.json"),
        ("Turbopump Drive XS", "EngineTrain/TurbopumpDriveXS.json"),
        ("Cooling Jacket XS", "EngineTrain/CoolingJacketXS.json"),
        ("Reheat Ring XS", "EngineTrain/ReheatRingXS.json"),
        ("Gimbal Ring XS", "EngineTrain/GimbalRingXS.json"),
        ("Armour Collar XS", "EngineTrain/ArmourCollarXS.json"),
        ("Fuel Buffer XS", "EngineTrain/FuelBufferXS.json"),
        ("Igniter XS", "EngineTrain/IgniterXS.json"),
        ("Throttle Valve XS", "EngineTrain/ThrottleValveXS.json"),
        ("Mixture Controller XS", "EngineTrain/MixtureControllerXS.json"),
        ("Fuel Filter XS", "EngineTrain/FuelFilterXS.json"),
        ("Fuel Selector XS", "EngineTrain/FuelSelectorXS.json"),
        ("Sensor Ring XS", "EngineTrain/SensorRingXS.json"),
        ("Train Spacer XS", "EngineTrain/TrainSpacerXS.json"),
        ("Bore Adapter XS", "EngineTrain/BoreAdapterXS.json"),
    ];

    public static readonly PieceKind[] Kinds = [.. Heads.Select(h => new PieceKind(h.Kind, Group, "skin", null, "", HeadDesc(h), _ => { }))];

    private static string HeadDesc(HeadSpec h) => h.Dyn
        ? "An engine of any diameter, 0.3 m to 25 m: its bell and the pieces you stack behind it (chamber, injector, pump, rings and valves) are the engine kit's parts pressed to that size, all of one bore, in a Round Module Socket of its diameter (Opening style, takes engines). It ejects and swaps like any module. Its push goes with its mouth's area; from 2 MN it needs a Turbopump Drive."
        : h.Pod
        ? $"The game's {h.Mount} on the skin with a {h.Name} on its front plate, facing the bow: a brake drive. Its add-ons go behind the bell inside the pod, in the order you list them; it comes with {string.Join(" and ", h.Starts)}."
        : $"The game's {h.Name} as an engine module in a {h.Mount} (Opening style, takes engines) through the skin, its exhaust out of the skin: in the game it ejects and swaps like any module, and your own welded engine on a {h.Plug} fits it. Its add-ons (works and engine-train pieces) go behind the bell in a line through the socket into the hull, in the order you list them; it comes with {string.Join(" and ", h.Starts)}.";

    public static bool Is(string kind) => Array.Exists(Heads, h => h.Kind == kind);
    private static HeadSpec? HeadOf(string kind) => Array.Find(Heads, h => h.Kind == kind);

    /// <summary>Whether an engine kind is a pod on the skin whose bell faces along it (the Retro pod): its push is along the piece's Z, not out of the skin.</summary>
    public static bool IsPod(string kind) => HeadOf(kind) is { Pod: true };
    public static bool IsAddOn(string name) => Array.Exists(AddOnFiles, a => a.Name == name);
    public static IEnumerable<string> AddOns => AddOnFiles.Select(a => a.Name);

    /// <summary>The mount a head stands on (the game builds it under the bell): its engine socket, or a Retro pod's pod.</summary>
    public static string MountOf(string kind) => HeadOf(kind)?.Mount ?? "";

    /// <summary>The plug a socketed head's engine module stands on ("" for a pod).</summary>
    public static string PlugOf(string kind) => HeadOf(kind)?.Plug ?? "";

    /// <summary>Whether an engine kind stands in an engine socket (every one but a pod).</summary>
    public static bool Socketed(string kind) => HeadOf(kind) is { Plug.Length: > 0 };

    // ---- the parts, read from their files

    /// <summary>One part file, what the designer needs of it: its boxes, mass, length along the train, works and thrust.</summary>
    public sealed class Part
    {
        public string Name = "", File = "";
        public string Label = ""; // (what the designer calls it in a check: a Dynamic Engine's piece by its kit name and size; else its name)
        public string Called => Label.Length > 0 ? Label : Name;
        public bool Known; // (its file was read; otherwise drawn as a plain cylinder of a guessed size)
        public double Kg, Length, Force; // its mass; how far its back socket is behind its front (0 for a bell or a mount: see MountDepth); a bell's push (N)
        public double Bore, BoreBack; // a train piece's flange bores (m; 0: none)
        public string Works = "", Function = ""; // its worksPiece kind ("core", "injector", "pump", "exchanger", "train") and a train piece's function
        public double Serves; // what a works piece serves (N)
        public string[] Needs = []; // a head's works needs
        public double MountDepth; // a mount's: how far its "in" socket is behind its "out" (the train starts there)
        public Blank? Cover; // a socket's blanking cover, its "blank" (SocketBlank): drawn on an empty one
        public readonly List<Box> Boxes = [];
        public double[] Min = [0, 0, 0], Max = [0, 0, 0];
        public double[] SolidMin = [0, 0, 0], SolidMax = [0, 0, 0]; // (the bounds of its solid boxes, hidden ones too, as the game bounds a part: ConstructParts; what a press stretches)
        public readonly Dictionary<string, double[]> Sockets = new(StringComparer.Ordinal); // (each socket's point, part frame)
    }

    /// <summary>A part box in the part's frame: corners, colour, and a cylinder's or tube's sides (0: a box), its inner share and its front taper;
    /// the axis a round box runs along (0 x, 1 y, 2 z: its file's "front", z when it has none) and whether its front is at that axis's high end;
    /// Middle: a module plate's middle, left out when it is drawn open (ModuleSockets.FrameLook).</summary>
    /// <summary>A part file's "blank" (SocketBlank): its lid's top middle, its direction (0 +x .. 5 -z), round radius or sides, depth, bolts, colour.</summary>
    public sealed record Blank(double[] At, int Dir, double R, double W, double L, double Depth, int Bolts, double BoltR, string Colour);

    public readonly record struct Box(double X0, double Y0, double Z0, double X1, double Y1, double Z1, string Colour, int Sides, double Inner, double TaperX, double TaperY, bool Open, int Axis = 2, bool FrontHigh = false, bool Middle = false);

    private static readonly Dictionary<string, Part> Parts = new(StringComparer.Ordinal);

    /// <summary>A part by name (a head, a mount or an add-on), read once from its file; null for a name that is none of them.</summary>
    public static Part? PartOf(string name)
    {
        lock (Parts)
        {
            if (Parts.TryGetValue(name, out var have))
                return have;
            var file = Array.Find(Heads, h => h.Name == name)?.File ?? Array.Find(Heads, h => h.Mount == name)?.MountFile ?? Array.Find(Heads, h => h.Plug == name)?.PlugFile
                ?? Array.Find(AddOnFiles, a => a.Name == name).File;
            if (file is null)
                return null;
            var made = Read(name, file);
            if (made.Known || PartText is not null)
                Parts[name] = made; // (a stand-in made before the part files were handed in is made again once they are)
            return made;
        }
    }

    /// <summary>
    /// Any other game part the designer draws as itself (a weapon mount's Hull Mount or Turret Ring, a module socket's Round Module Socket),
    /// by its name and its file under Constructs/Parts, read once; drawn by <see cref="DrawPart"/>.
    /// </summary>
    public static Part PartFile(string name, string file)
    {
        lock (Parts)
        {
            if (Parts.TryGetValue(name, out var have))
                return have;
            var made = Read(name, file);
            if (made.Known || PartText is not null)
                Parts[name] = made;
            return made;
        }
    }

    private static Part Read(string name, string file)
    {
        var p = new Part { Name = name, File = file };
        string? text = null;
        try { text = PartText?.Invoke(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Console.WriteLine($"[designer] engine part {file}: {ex.Message}"); }
        if (text is null)
        {
            // (no part files: a 1 m cylinder stands in, a metre long)
            p.Boxes.Add(new(-0.5, -0.5, name.StartsWith("Drive Nozzle", StringComparison.Ordinal) ? 0 : -1, 0.5, 0.5, name.StartsWith("Drive Nozzle", StringComparison.Ordinal) ? 1 : 0, PieceKinds.Gun, 12, 0, 1, 1, false));
            p.Length = name.StartsWith("Drive Nozzle", StringComparison.Ordinal) || name.StartsWith("Hull Mount", StringComparison.Ordinal) || name.StartsWith("Round Module", StringComparison.Ordinal) ? 0 : 1;
            p.MountDepth = 0.3;
            Bounds(p);
            return p;
        }
        try
        {
            var o = JsonNode.Parse(text, documentOptions: new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();
            p.Known = true;
            p.Kg = ShipDesign.F(o["mass"], 0);
            if (o["thruster"] is JsonObject th)
                p.Force = ShipDesign.F(th["force"], 0);
            if (o["works"] is JsonObject wk && wk["needs"] is JsonArray needs)
                p.Needs = [.. needs.Select(n => (string?)n ?? "")];
            if (o["worksPiece"] is JsonObject wp)
            {
                p.Works = (string?)wp["kind"] ?? "";
                p.Function = (string?)wp["function"] ?? "";
                p.Serves = ShipDesign.F(wp["serves"], 0);
                p.Bore = ShipDesign.F(wp["bore"], 0);
                p.BoreBack = ShipDesign.F(wp["boreBack"], p.Bore);
            }
            if (o["blank"] is JsonObject bk && bk["at"] is JsonArray { Count: 3 } bat)
            {
                var dir = Array.IndexOf(["+x", "-x", "+y", "-y", "+z", "-z"], (string?)bk["dir"] ?? "+y");
                p.Cover = new Blank([ShipDesign.F(bat[0], 0), ShipDesign.F(bat[1], 0), ShipDesign.F(bat[2], 0)], Math.Max(0, dir), ShipDesign.F(bk["r"], 0), ShipDesign.F(bk["w"], 0),
                    ShipDesign.F(bk["l"], 0), ShipDesign.F(bk["depth"], 0.01), (int)ShipDesign.F(bk["bolts"], 0), ShipDesign.F(bk["boltR"], 0), Colour((string?)bk["color"]));
            }
            if (o["sockets"] is JsonArray socks)
                foreach (var s in socks.OfType<JsonObject>())
                {
                    var at = s["at"] as JsonArray;
                    var z = at is { Count: 3 } ? ShipDesign.F(at[2], 0) : 0;
                    if ((string?)s["name"] is { } sn && at is { Count: 3 })
                        p.Sockets[sn] = [ShipDesign.F(at[0], 0), ShipDesign.F(at[1], 0), z];
                    switch ((string?)s["name"])
                    {
                        case "back": p.Length = -z; break;
                        case "in": p.MountDepth = -z; break;
                    }
                }
            var solidAny = false;
            if (o["boxes"] is JsonArray boxes)
                foreach (var b in boxes.OfType<JsonObject>())
                {
                    if (b["min"] is JsonArray smn && b["max"] is JsonArray smx && smn.Count == 3 && smx.Count == 3 && (bool?)b["detail"] != true)
                    {
                        // (a solid box, drawn or hidden: the game's bounds, which a press stretches to its blank)
                        for (var i = 0; i < 3; i++)
                        {
                            var (lo, hi) = (Math.Min(ShipDesign.F(smn[i], 0), ShipDesign.F(smx[i], 0)), Math.Max(ShipDesign.F(smn[i], 0), ShipDesign.F(smx[i], 0)));
                            p.SolidMin[i] = solidAny ? Math.Min(p.SolidMin[i], lo) : lo;
                            p.SolidMax[i] = solidAny ? Math.Max(p.SolidMax[i], hi) : hi;
                        }
                        solidAny = true;
                    }
                    if ((bool?)b["hidden"] == true)
                        continue;
                    if (b["min"] is not JsonArray mn || b["max"] is not JsonArray mx)
                    {
                        // (a box by its "size" about "at", the game's other form: a Tow Eye's)
                        if (b["size"] is not JsonArray sz || sz.Count != 3)
                            continue;
                        var at = b["at"] as JsonArray;
                        double A(int i) => at is { Count: 3 } ? ShipDesign.F(at[i], 0) : 0;
                        mn = [A(0) - ShipDesign.F(sz[0], 0) / 2, A(1) - ShipDesign.F(sz[1], 0) / 2, A(2) - ShipDesign.F(sz[2], 0) / 2];
                        mx = [A(0) + ShipDesign.F(sz[0], 0) / 2, A(1) + ShipDesign.F(sz[1], 0) / 2, A(2) + ShipDesign.F(sz[2], 0) / 2];
                    }
                    if (mn.Count != 3 || mx.Count != 3)
                        continue;
                    if (p.Boxes.Count >= MaxBoxes)
                        break;
                    var shape = (string?)b["shape"] ?? "";
                    var round = shape is "cylinder" or "tube";
                    var sides = round ? Math.Clamp((int)ShipDesign.F(b["segments"], 12), 6, MaxSides) : 0;
                    var inner = round ? ShipDesign.F(b["inner"], shape == "tube" ? 0.7 : 0) : 0;
                    double tx = 1, ty = 1;
                    if (round && b["taper"] is JsonArray tp && tp.Count == 2)
                        (tx, ty) = (ShipDesign.F(tp[0], 1), ShipDesign.F(tp[1], 1));
                    var ends = (string?)b["ends"] ?? (shape == "tube" ? "open" : "closed");
                    // (a round box's "front": the way its front faces, so its axis; none runs along z with its front at -z, as the game's shapes)
                    var (axis, high) = (string?)b["front"] switch { "+x" => (0, true), "-x" => (0, false), "+y" => (1, true), "-y" => (1, false), "+z" => (2, true), _ => (2, false) };
                    p.Boxes.Add(new(ShipDesign.F(mn[0], 0), ShipDesign.F(mn[1], 0), ShipDesign.F(mn[2], 0), ShipDesign.F(mx[0], 0), ShipDesign.F(mx[1], 0), ShipDesign.F(mx[2], 0),
                        Colour((string?)b["color"] ?? (string?)o["color"]), sides, inner, tx, ty, ends != "closed", axis, high, (bool?)b["middle"] == true));
                }
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            Console.WriteLine($"[designer] engine part {file} couldn't be read: {ex.Message}");
        }
        Bounds(p);
        return p;
    }

    private static string Colour(string? c) => c is { Length: 7 } && c[0] == '#' && int.TryParse(c.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _) ? c : PieceKinds.Gun;

    private static void Bounds(Part p)
    {
        if (p.Boxes.Count == 0)
            return;
        if (p.SolidMin.SequenceEqual(p.SolidMax))
            (p.SolidMin, p.SolidMax) = ([p.Boxes.Min(b => b.X0), p.Boxes.Min(b => b.Y0), p.Boxes.Min(b => b.Z0)], [p.Boxes.Max(b => b.X1), p.Boxes.Max(b => b.Y1), p.Boxes.Max(b => b.Z1)]);
        p.Min = [p.Boxes.Min(b => b.X0), p.Boxes.Min(b => b.Y0), p.Boxes.Min(b => b.Z0)];
        p.Max = [p.Boxes.Max(b => b.X1), p.Boxes.Max(b => b.Y1), p.Boxes.Max(b => b.Z1)];
    }

    // ---- the engine laid out: each part's origin on the axis

    /// <summary>
    /// An engine's parts in order, mount first, then the bell, then its train front to back, each with where its origin stands along the
    /// bell's axis (m, out of the skin positive; the parts' own +z is out of the skin). Unknown names in the train are left out. A pod's
    /// (<see cref="IsPod"/>) axis is along the skin, its parts' +z the piece's Z: the pod at 0, its bell and train on the pod's "mount"
    /// socket's line, <see cref="PodLift"/> over the skin.
    /// </summary>
    public static List<(Part Part, double At, string Role)> Layout(Piece p)
    {
        var l = new List<(Part, double, string)>();
        if (HeadOf(p.Kind) is not { } h || MountPart(p) is not { } mount || BellPart(p) is not { } bell)
            return l;
        var face = h.Plug.Length > 0 ? PlateThick(mount) : 0; // (a socket's plate stands on the skin, its face this far out: Sean, 2026-12-03)
        l.Add((mount, face, "mount"));
        if (h.Pod)
        {
            // (the bell on the pod's front plate, its train from the same point back into the pod: a Drive Nozzle XS's train socket is its mount socket's point)
            var front = mount.Sockets.TryGetValue("mount", out var ms) ? ms[2] : 1.0;
            l.Add((bell, front, "head"));
            var pt = front;
            foreach (var name in p.Train)
                if (TrainPart(p, name) is { } a)
                {
                    l.Add((a, pt, "train"));
                    pt -= a.Length;
                }
            return l;
        }
        if (h.Plug.Length > 0 && PlugPart(p) is { } plug)
        {
            // (the socket's plate on the skin, the plug's face on its face (stacked, as a fitted module is), the bell on the plug's top,
            // its train from the bell's back on through both and the hole through the skin; a mount's and a plug's place is its face's)
            l.Add((plug, face, "plug"));
            var top = face + PlugTop(plug);
            l.Add((bell, top, "head"));
            var tp = top;
            foreach (var name in p.Train)
                if (TrainPart(p, name) is { } a)
                {
                    l.Add((a, tp, "train"));
                    tp -= a.Length;
                }
            return l;
        }
        l.Add((bell, 0, "head"));
        var at = -mount.MountDepth;
        foreach (var name in p.Train)
            if (TrainPart(p, name) is { } a) // (a name that isn't an add-on, kept from a hand-edited file, is left out, as Check says)
            {
                l.Add((a, at, "train"));
                at -= a.Length;
            }
        return l;
    }

    /// <summary>How far over the skin a socketed engine's socket face (and its plug's face) is: its plate's thickness; 0 for a pod.</summary>
    public static double SocketFace(Piece p) => HeadOf(p.Kind) is { Plug.Length: > 0 } && MountPart(p) is { } m ? PlateThick(m) : 0;

    /// <summary>A module socket plate's thickness: its face (its "module" socket) over its back, which lies on the skin.</summary>
    public static double PlateThick(Part plate) => plate.Sockets.TryGetValue("module", out var f) ? f[1] - plate.Min[1] : 0;

    /// <summary>
    /// How far in from the skin a socketed engine reaches (its bell and train, past the plate and plug); 0 for a pod or an unknown kind. Its
    /// bore through the hull and the rooms is this deep (DesignScene.Bores).
    /// </summary>
    public static double Reach(Piece p)
    {
        if (!Socketed(p.Kind))
            return 0;
        var deep = 0.0;
        foreach (var (part, at, role) in Layout(p))
            if (role is "head" or "train")
                deep = Math.Max(deep, -(at + part.Min[2]));
        return deep;
    }

    /// <summary>How far a plug's top (the socket in its top's middle a bell stands on) is over its face.</summary>
    public static double PlugTop(Part plug)
    {
        if (!plug.Sockets.TryGetValue("module", out var f))
            return 0.1;
        var top = f[1];
        foreach (var (_, at) in plug.Sockets)
            if (Math.Abs(at[0] - f[0]) < 1e-3 && Math.Abs(at[2] - f[2]) < 1e-3)
                top = Math.Max(top, at[1]);
        return top - f[1];
    }

    /// <summary>
    /// A module socket's or plug's frame on an engine's axes (<paramref name="ax"/>, <paramref name="ay"/>, <paramref name="az"/>: the parts'
    /// x, y and z, z out of the skin): its own +y out of the skin, +x the engine's x, so +z is -<paramref name="ay"/>; and the offset of its
    /// origin from the point on the axis where its "module" face lies.
    /// </summary>
    public static (double[] X, double[] Y, double[] Z, double[] Off) PlateFrame(Part part, double[] ax, double[] ay, double[] az)
    {
        double[] z = [-ay[0], -ay[1], -ay[2]];
        var f = part.Sockets.TryGetValue("module", out var m) ? m : [0, 0, 0];
        double[] off = [-(ax[0] * f[0] + az[0] * f[1] + z[0] * f[2]), -(ax[1] * f[0] + az[1] * f[1] + z[1] * f[2]), -(ax[2] * f[0] + az[2] * f[1] + z[2] * f[2])];
        return (ax, az, z, off);
    }

    /// <summary>How far over the skin a pod's bell and train stand (its "mount" socket's height; 0 for a bell through the skin).</summary>
    public static double PodLift(Piece p) =>
        HeadOf(p.Kind) is { Pod: true } && MountPart(p) is { } m && m.Sockets.TryGetValue("mount", out var ms) ? ms[1] : 0;

    /// <summary>The axes an engine piece stands on: a pod's are its square turn's own (part y out of the skin, z the piece's Z); the rest <see cref="PartAxes(DesignScene.Place)"/>.</summary>
    public static (double[] X, double[] Y, double[] Z) PartAxes(Piece p, DesignScene.Place w) => IsPod(p.Kind) ? DesignCatalogue.Axes(w) : PartAxes(w);

    /// <summary>The axes an engine stands on: its piece's square turn (<see cref="DesignCatalogue.Axes"/>) with the parts' frame mapped in (part x, y, z).</summary>
    public static (double[] X, double[] Y, double[] Z) PartAxes(DesignScene.Place w)
    {
        var (x, y, z) = DesignCatalogue.Axes(w);
        // A part's +z (its exhaust) out of the skin, its +y along the piece's Z: its +x is then -X (a right-handed frame).
        return ([-x[0], -x[1], -x[2]], z, y);
    }

    /// <summary>
    /// The game's own drawing of a part by name, in its own frame: per drawn box, its bounds and its triangles (9 numbers each, the part's
    /// frame) with a colour a corner (3 bytes each); null when the game has no such part. Set by the game (DesignParts.Engines.cs), so the
    /// in-game designer and a built design draw each real part from the very shapes the game draws it with (Sean, 2026-12-02: "use the
    /// real in-game sockets"); the web page has none and draws the part file's boxes (<see cref="DrawBox"/>).
    /// </summary>
    public static Func<string, IReadOnlyList<(double[] Min, double[] Max, float[] P, byte[] C, bool Middle)>?>? GameMesh;

    /// <summary>Draws a part by name with the game's own shapes (<see cref="GameMesh"/>) in the mesh's current frame; false when there are none (the web page, an unknown part).</summary>
    public static bool DrawGame(DesignMesh m, string name, Func<double[], double[], bool>? keep = null, bool open = false)
    {
        if (GameMesh?.Invoke(name) is not { } g)
            return false;
        foreach (var (mn, mx, tp, tc, middle) in g)
        {
            if ((keep != null && !keep(mn, mx)) || (open && middle))
                continue;
            for (var t = 0; t + 8 < tp.Length && t + 8 < tc.Length; t += 9)
                m.Tri((tp[t], tp[t + 1], tp[t + 2]), (tp[t + 3], tp[t + 4], tp[t + 5]), (tp[t + 6], tp[t + 7], tp[t + 8]), (tc[t], tc[t + 1], tc[t + 2]));
        }
        return true;
    }

    /// <summary>
    /// Draws a game part in the mesh's current frame (the part's own): the game's shapes where <see cref="GameMesh"/> has it, else its file's
    /// boxes. <paramref name="keep"/> (a box's min and max corners) leaves out boxes it says no to; <paramref name="open"/> leaves out a module
    /// plate's middle, as a socket in Opening style is drawn. False when neither knows the part.
    /// </summary>
    public static bool DrawPart(DesignMesh m, Part part, Func<double[], double[], bool>? keep = null, bool open = false)
    {
        if (DrawGame(m, part.Name, keep, open))
            return true;
        if (!part.Known)
        {
            foreach (var b in part.Boxes) // (the stand-in)
                DrawBox(m, b);
            return false;
        }
        var n = 0;
        foreach (var b in part.Boxes)
        {
            if ((keep != null && !keep([b.X0, b.Y0, b.Z0], [b.X1, b.Y1, b.Z1])) || (open && b.Middle))
                continue;
            if (++n > MaxBoxes)
                break;
            DrawBox(m, b);
        }
        return true;
    }

    /// <summary>
    /// Draws a part's blanking cover (its file's "blank": <see cref="SocketBlank"/>) in the mesh's current frame (the part's own): the lid
    /// as a disc or a slab, and its bolt heads round its edge, 8-sided. False when the part has none. The game draws the same cover on an
    /// empty socket (ConstructRender.Sockets).
    /// </summary>
    public static bool DrawBlank(DesignMesh m, Part part)
    {
        if (part.Cover is not { } b)
            return false;
        var (iu, iv, inn, sg) = SocketBlank.Axes(b.Dir);
        double[] ax = [0, 0, 0], ay = [0, 0, 0];
        ax[iu] = 1;
        ay[inn] = sg;
        double[] az = [ax[1] * ay[2] - ax[2] * ay[1], ax[2] * ay[0] - ax[0] * ay[2], ax[0] * ay[1] - ax[1] * ay[0]]; // (right-handed: v's sign doesn't change a lid laid out evenly round its middle)
        m.Within(b.At[0], b.At[1], b.At[2], ax, ay, az, () =>
        {
            if (b.R > 0)
                m.Frustum(-b.Depth, b.R, 0, b.R, SocketBlank.Segments, b.Colour);
            else
                m.Box(-b.W * 0.5, -b.Depth, -b.L * 0.5, b.W * 0.5, 0, b.L * 0.5, b.Colour);
            for (var i = 0; i < b.Bolts; i++)
            {
                var (u, v) = SocketBlank.Bolt(i, b.Bolts, b.R, b.W, b.L, b.BoltR);
                m.Frustum(-SocketBlank.BoltSink, b.BoltR, SocketBlank.BoltRise, b.BoltR, 8, PieceKinds.Pale, cap0: false, cx: u, cz: v);
            }
        });
        return true;
    }

    /// <summary>A part box: a plain box, or a cylinder or tube along its axis (its front tapered), an ellipse of the box's width and height across it.</summary>
    private static void DrawBox(DesignMesh m, Box b)
    {
        if (b.Sides == 0)
        {
            m.Box(b.X0, b.Y0, b.Z0, b.X1, b.Y1, b.Z1, b.Colour);
            return;
        }
        var c = DesignMesh.Hex(b.Colour);
        double[] lo = [b.X0, b.Y0, b.Z0], hi = [b.X1, b.Y1, b.Z1];
        // (u and v across the axis, w along it, right-handed: the game's shape axes, its x and y across and z back from the front)
        var (iu, iv, iw) = b.Axis switch { 0 => (1, 2, 0), 1 => (2, 0, 1), _ => (0, 1, 2) };
        double cu = (lo[iu] + hi[iu]) * 0.5, cv = (lo[iv] + hi[iv]) * 0.5, ru = (hi[iu] - lo[iu]) * 0.5, rv = (hi[iv] - lo[iv]) * 0.5;
        double front = b.FrontHigh ? hi[iw] : lo[iw], back = b.FrontHigh ? lo[iw] : hi[iw];
        (double, double, double) P(int i, bool atBack, double k)
        {
            var a = 2 * Math.PI * i / b.Sides;
            double sx = atBack ? 1 : b.TaperX, sy = atBack ? 1 : b.TaperY;
            var q = new double[3];
            q[iu] = cu + Math.Cos(a) * ru * sx * k;
            q[iv] = cv + Math.Sin(a) * rv * sy * k;
            q[iw] = atBack ? back : front;
            return (q[0], q[1], q[2]);
        }
        // (the quads below face out when the back is at the axis's high end; turned round when the front is)
        var flip = b.FrontHigh;
        void Q((double, double, double) p0, (double, double, double) p1, (double, double, double) p2, (double, double, double) p3, (byte, byte, byte) col)
        {
            if (flip)
                m.Quad(p3, p2, p1, p0, col);
            else
                m.Quad(p0, p1, p2, p3, col);
        }
        void T((double, double, double) p0, (double, double, double) p1, (double, double, double) p2, (byte, byte, byte) col)
        {
            if (flip)
                m.Tri(p2, p1, p0, col);
            else
                m.Tri(p0, p1, p2, col);
        }
        double[] mid = [(lo[0] + hi[0]) * 0.5, (lo[1] + hi[1]) * 0.5, (lo[2] + hi[2]) * 0.5];
        (double, double, double) Centre(bool atBack)
        {
            var q = (double[])mid.Clone();
            q[iw] = atBack ? back : front;
            return (q[0], q[1], q[2]);
        }
        for (var i = 0; i < b.Sides; i++)
        {
            var shade = DesignMesh.Tone(c, 0.72 + 0.28 * (0.5 + 0.5 * Math.Sin(2 * Math.PI * (i + 0.5) / b.Sides + 1)));
            Q(P(i, false, 1), P(i + 1, false, 1), P(i + 1, true, 1), P(i, true, 1), shade); // (the outer wall)
            if (b.Inner > 0)
            {
                var dark = DesignMesh.Tone(c, 0.45);
                Q(P(i, true, b.Inner), P(i + 1, true, b.Inner), P(i + 1, false, b.Inner), P(i, false, b.Inner), dark); // (the bore, facing in)
                Q(P(i, true, 1), P(i + 1, true, 1), P(i + 1, true, b.Inner), P(i, true, b.Inner), c); // (the rims)
                Q(P(i, false, b.Inner), P(i + 1, false, b.Inner), P(i + 1, false, 1), P(i, false, 1), DesignMesh.Tone(c, 0.8));
            }
            else if (!b.Open)
            {
                T(Centre(true), P(i, true, 1), P(i + 1, true, 1), c);
                T(Centre(false), P(i + 1, false, 1), P(i, false, 1), DesignMesh.Tone(c, 0.8));
            }
        }
    }

    /// <summary>What keeps hull cladding clear round this engine: its own socket's plate (a Dynamic Engine's by its diameter); null for any other piece.</summary>
    public static (double Hx, double Hz, bool Round)? FootprintOf(Piece p) =>
        !IsDynamic(p.Kind) ? Footprint(p.Kind) : MountPart(p) is { } m ? ((m.Max[0] - m.Min[0]) * 0.5, (m.Max[2] - m.Min[2]) * 0.5, true) : null;

    /// <summary>What keeps hull cladding clear round a head: its mount's plate (a Dynamic Engine's kind: its 1 m socket's; FootprintOf has the piece's).</summary>
    public static (double Hx, double Hz, bool Round)? Footprint(string kind) =>
        HeadOf(kind) is { } h && PartOf(h.Mount) is { } m ? h.Pod ? (Math.Max(m.Max[0], -m.Min[0]), Math.Max(m.Max[2], -m.Min[2]), false)
            : h.Plug.Length > 0 ? ((m.Max[0] - m.Min[0]) * 0.5, (m.Max[2] - m.Min[2]) * 0.5, true) // (an engine socket: its round plate)
            : (Math.Max(m.Max[0], -m.Min[0]), Math.Max(m.Max[1], -m.Min[1]), false) : null;

    // ---- what the engine does, by the game's rules (ConstructWorks): its push, the cap its works give it, and why

    /// <summary>
    /// An engine's push at full (N) by the game's rules as far as the designer can say them: the bell's force, held to the game's bare
    /// share (a quarter) when a kind of works it needs is missing from its train, or to what the works it has serve; and each reason.
    /// </summary>
    public static (double Force, double Full, List<string> Why) Thrust(Piece p)
    {
        var why = new List<string>();
        if (BellPart(p) is not { } bell)
            return (0, 0, why);
        var train = Kept(p, why);
        var cap = 1.0;
        foreach (var need in bell.Needs)
        {
            var serves = train.Where(t => t.Works == need).Sum(t => t.Serves);
            if (serves <= 0)
            {
                why.Add($"no {KindName(need)} in its train: it runs at a quarter");
                cap = Math.Min(cap, BareShare);
            }
            else if (serves < bell.Force)
            {
                why.Add($"its {KindName(need)} serves {Force(serves)} of its {Force(bell.Force)}");
                cap = Math.Min(cap, Math.Max(BareShare, serves / bell.Force));
            }
        }
        return (bell.Force * cap, bell.Force, why);
    }

    /// <summary>The game's bare share: a drive short of its works still pushes this (ShipWorks.json "bareShare").</summary>
    public const double BareShare = 0.25;

    private static string KindName(string kind) => kind switch
    {
        "core" => "Drive Core or Reaction Chamber",
        "injector" => "Fuel Injector",
        "pump" => "Fuel Pump or Turbopump Drive",
        "exchanger" => "Coolant Exchanger",
        _ => kind,
    };

    /// <summary>The zone of an engine-train piece, counted back from the bell: 0 hot, 1 feed, 2 supply, -1 any (ConstructWorks.ZoneOf).</summary>
    private static int ZoneOf(Part a) => a.Works switch
    {
        "core" => 0,
        "injector" => 1,
        "pump" or "exchanger" or "turbopump" => 2,
        "train" => a.Function switch { "jacket" or "reheat" or "gimbal" or "collar" => 0, "filter" or "buffer" or "igniter" or "throttle" or "mixture" => 1, "sensor" or "selector" => 2, _ => -1 },
        _ => -1,
    };

    private static readonly string[] ZoneNames = ["hot", "feed", "supply"];

    /// <summary>
    /// The train's pieces the game keeps in the engine, front to back: on a bell fed through an injector (the XS), the first piece out of
    /// zone order, past <see cref="MaxTrain"/>, or whose bore doesn't meet the piece in front, and every piece behind it, are left out
    /// (ConstructWorks.Zones, Bores), each with its reason in <paramref name="why"/>.
    /// </summary>
    private static List<Part> Kept(Piece p, List<string> why)
    {
        var parts = p.Train.Select(n => TrainPart(p, n)).OfType<Part>().ToList();
        if (BellPart(p) is not { } bell || !bell.Needs.Contains("injector"))
            return parts; // (older bells' trains aren't zoned)
        var zone = 0;
        var back = 0.0;
        for (var i = 0; i < parts.Count; i++)
        {
            var a = parts[i];
            string? cut = null;
            var z = ZoneOf(a);
            if (i >= MaxTrain)
                cut = $"a train holds at most {MaxTrain} pieces";
            else if (z >= 0 && z < zone)
                cut = $"a {ZoneNames[z]} piece goes before {(z == 0 ? "the feed and supply pieces" : "the supply pieces")}";
            else if (i > 0 && back > 0 && a.Bore > 0 && Math.Abs(a.Bore - back) > 0.03 * Math.Max(a.Bore, back))
                cut = $"its {a.Bore:0.00} m bore doesn't meet the {back:0.00} m piece in front of it (a Bore Adapter joins two bores)";
            if (cut is not null)
            {
                why.Add($"the {a.Called} and what is behind it are out of the engine: {cut}");
                return parts.GetRange(0, i);
            }
            zone = Math.Max(zone, z);
            if (a.BoreBack > 0)
                back = a.BoreBack;
        }
        return parts;
    }

    private static string Force(double n) => n >= 1e6 ? $"{n / 1e6:0.##} MN" : $"{n / 1e3:0} kN";

    /// <summary>The engine's mass: its mount (or socket and plug), bell and train (kg), as the game weighs its parts.</summary>
    public static double Kg(Piece p) => Layout(p).Sum(x => x.Part.Kg);

    // ---- saving, the page's fields

    /// <summary>A new engine comes with the add-ons that make it work (its works).</summary>
    public static void Init(Piece p)
    {
        if (HeadOf(p.Kind) is not { } h)
            return;
        p.Train = [.. h.Starts];
        p.Size = 1;
        if (h.Dyn)
            p.EngineD = DynNew;
    }

    /// <summary>A socket's ratings a square metre of its footprint (Constructs/ModuleSockets.json; ModuleSocketTable.ThrustPerM2, MassPerM2).</summary>
    public const double SocketThrustPerM2 = 750_000, SocketKgPerM2 = 3000;
    /// <summary>An Opening socket's deepest (ModuleSocketTable ThroughLeast, ThroughMost, ThroughCap).</summary>
    public const double SocketDeepLeast = 8, SocketDeepPerM = 8, SocketDeepest = 200;

    /// <summary>The catalogue's list of a Dynamic Engine's kit pieces, for the panels: each one's name, zone, length a metre of diameter and what it is.</summary>
    public static JsonArray KitJson() =>
        [.. Kit.Select(k =>
        {
            var part = PartOf(k.Xs);
            var zone = part is null ? -1 : ZoneOf(part);
            return (JsonNode)new JsonObject
            {
                ["name"] = k.Name, ["zone"] = zone >= 0 ? ZoneNames[zone] : "any", ["length"] = ShipDesign.R(k.L / 100.0), ["works"] = part?.Works ?? "", ["function"] = part?.Function ?? "",
            };
        })];

    /// <summary>The catalogue's list of add-ons, for the panels: each one's name, zone, length, bore and what it is.</summary>
    public static JsonArray CatalogueJson() =>
        [.. AddOnFiles.Select(a =>
        {
            var part = PartOf(a.Name);
            var zone = part is null ? -1 : ZoneOf(part);
            return (JsonNode)new JsonObject
            {
                ["name"] = a.Name, ["zone"] = zone >= 0 ? ZoneNames[zone] : "any", ["length"] = ShipDesign.R(part?.Length ?? 0), ["bore"] = ShipDesign.R(part?.Bore ?? 0),
                ["kg"] = ShipDesign.R(part?.Kg ?? 0), ["works"] = part?.Works ?? "", ["function"] = part?.Function ?? "", ["serves"] = part?.Serves ?? 0,
            };
        })];

    /// <summary>What this module does in every piece's life: saving, reading, drawing, the page's fields, keys and checks (<see cref="PieceFamily"/>).</summary>
    internal sealed class Family : PieceFamily
    {
        public override void Init(ShipDesign d, Piece p) => DesignEngines.Init(p); // (an engine's working train)

        /// <summary>Draws an engine piece (the frame is set here, at the parts' own size); false for the other kinds.</summary>
        public override bool Draw(ShipDesign d, Piece p, DesignScene.Place w, DesignMesh m, bool shut)
        {
            if (!Is(p.Kind))
                return false;
            var (ax, ay, az) = PartAxes(p, w);
            var lift = PodLift(p);
            var socketed = Socketed(p.Kind);
            foreach (var (part, at, role) in Layout(p))
            {
                var up = role == "mount" ? 0 : lift; // (a pod's bell and train on its front plate's line)
                double ox = w.O[0] - w.Y[0] * p.Recess + az[0] * at + ay[0] * up, oy = w.O[1] - w.Y[1] * p.Recess + az[1] * at + ay[1] * up, oz = w.O[2] - w.Y[2] * p.Recess + az[2] * at + ay[2] * up;
                if (socketed && role is "mount" or "plug")
                {
                    // (the engine socket and its plug: their own +y out of the skin, their "module" faces on it, drawn open as an Opening socket is)
                    var (px, py, pz, off) = PlateFrame(part, ax, ay, az);
                    m.Frame(ox + off[0], oy + off[1], oz + off[2], px, py, pz);
                    DrawPart(m, part, open: true);
                    continue;
                }
                m.Frame(ox, oy, oz, ax, ay, az);
                DrawPart(m, part);
            }
            return true;
        }

        /// <summary>The checks: what holds each engine back in the game, and the fuel it burns.</summary>
        public override void Check(ShipDesign d, DesignScene.Check c)
        {
            var any = false;
            foreach (var p in d.Pieces)
            {
                if (!Is(p.Kind))
                    continue;
                any = true;
                var (f, full, why) = Thrust(p);
                foreach (var y in why)
                    c.Issues.Add(new("warn", $"{p.Kind}: {y}{(f < full ? $" (it pushes {Force(f)} of {Force(full)})" : "")}", $"piece:{p.Id}"));
                foreach (var n in p.Train.Where(n => !TakesOn(p, n)).Distinct())
                    c.Issues.Add(new("warn", $"{p.Kind}: \"{n}\" is no {(IsDynamic(p.Kind) ? "piece of the engine kit" : "engine add-on")}: it is left out", $"piece:{p.Id}"));
                if (IsDynamic(p.Kind))
                {
                    // (its socket's ratings, ModuleSocketTable: 750 kN and 3,000 kg a square metre of footprint)
                    var sd = SocketDiameter(p);
                    var at = DesignScene.Where(d.Hull(p.Hull)!, p).O;
                    if (full > SocketThrustPerM2 * sd * sd)
                        c.Issues.Add(new("warn", $"{p.Kind}: it pushes {Force(full)}, more than its {sd:0.0} m socket's {Force(SocketThrustPerM2 * sd * sd)}: the socket won't take it", $"piece:{p.Id}",
                            Fit: Fit.Near(full / 1000, SocketThrustPerM2 * sd * sd / 1000, "kN", true, at, sd / 2)));
                    var kg = Layout(p).Where(x => x.Role is "head" or "train" or "plug").Sum(x => x.Part.Kg);
                    if (kg > SocketKgPerM2 * sd * sd)
                        c.Issues.Add(new("warn", $"{p.Kind}: the engine weighs {kg:0} kg, more than its {sd:0.0} m socket's {SocketKgPerM2 * sd * sd:0} kg: take pieces off its stack", $"piece:{p.Id}",
                            Fit: Fit.Near(kg, SocketKgPerM2 * sd * sd, "kg", true, at, sd / 2)));
                    // (an Opening socket goes at most 8 m deep a metre of width, 8 m to 200 m: ModuleSocketTable.MostThrough; a deeper train won't refit)
                    var deep = Math.Min(SocketDeepest, Math.Max(SocketDeepLeast, SocketDeepPerM * sd));
                    if (Reach(p) + 0.1 > deep)
                        c.Issues.Add(new("warn", $"{p.Kind}: its stack reaches {Reach(p):0.0} m in, deeper than its {sd:0.0} m socket's {deep:0} m: take pieces off its stack", $"piece:{p.Id}",
                            Fit: Fit.Near(Reach(p) + 0.1, deep, "m deep", true, at, sd / 2)));
                }
            }
            if (any && !d.Pieces.Any(p => p.Kind.StartsWith("Fuel tank", StringComparison.Ordinal)))
                c.Issues.Add(new("warn", "The engines burn fuel from the ship's tanks: add a Fuel tank, or they won't push", "", Jump: "kind:Fuel tank S"));
        }

        /// <summary>An engine's train is always written (an empty one too), so a read without one is an older file's: none.</summary>
        public override JsonObject Write(Piece p, JsonObject o)
        {
            if (Is(p.Kind))
                o["train"] = new JsonArray([.. p.Train.Select(t => (JsonNode)t)]);
            if (IsDynamic(p.Kind))
                o["engineD"] = ShipDesign.R(DiameterOf(p));
            return o;
        }

        public override Piece Read(JsonObject o, Piece p)
        {
            if (Is(p.Kind) && (string?)o["kind"] != p.Kind)
                DesignEngines.Init(p); // (a retired drive come in as an engine, brief E: the train that makes it work, at the parts' own size)
            else if (Is(p.Kind) && o["train"] is JsonArray a)
                p.Train = [.. a.Select(n => (string?)n ?? "").Where(n => n.Length is > 0 and <= 64).Take(MaxTrain)];
            if (IsDynamic(p.Kind))
                p.EngineD = Math.Clamp(ShipDesign.F(o["engineD"], DynNew), DynLeast, DynMost);
            return p;
        }

        /// <summary>The page's fields of an engine: its train, its mount, its push and what holds it back.</summary>
        public override string SceneJson(ShipDesign d, Piece p, DesignScene.Place w)
        {
            if (!Is(p.Kind))
                return "";
            var (f, full, why) = Thrust(p);
            var sb = new StringBuilder();
            sb.Append(",\"train\":[").AppendJoin(',', p.Train.Select(DesignScene.Q)).Append(']');
            sb.Append(",\"engineMount\":").Append(DesignScene.Q(IsDynamic(p.Kind) ? $"Round Module Socket {SocketDiameter(p):0.0} m" : MountOf(p.Kind)));
            if (IsDynamic(p.Kind))
                sb.Append(",\"engineDyn\":true,\"engineD\":").Append(ShipDesign.S(DiameterOf(p))).Append(",\"engineSocketD\":").Append(ShipDesign.S(SocketDiameter(p)))
                  .Append(",\"engineReach\":").Append(ShipDesign.S(Reach(p))).Append(",\"engineLip\":").Append(ShipDesign.S(LipOut(p)));
            sb.Append(",\"engineForce\":").Append(ShipDesign.S(f)).Append(",\"engineFull\":").Append(ShipDesign.S(full)).Append(",\"engineKg\":").Append(ShipDesign.S(Kg(p)));
            sb.Append(",\"engineWhy\":[").AppendJoin(',', why.Select(DesignScene.Q)).Append(']');
            return sb.ToString();
        }

        /// <summary>The page's setPiece field "train": the add-ons front to back; an error text, or empty.</summary>
        public override string Set(ShipDesign d, Piece p, JsonObject o)
        {
            if (o["engineD"] is not null)
            {
                if (!IsDynamic(p.Kind))
                    return "only a Dynamic Engine takes a diameter";
                var was = Thrust(p).Full;
                p.EngineD = Math.Clamp(Math.Round(ShipDesign.F(o["engineD"], DynNew) / DynStep) * DynStep, DynLeast, DynMost);
                // (grown past the push a pump serves from: a Turbopump Drive goes on the back, so the engine still works; the player may move it)
                if (was <= PumpFrom && Thrust(p).Full > PumpFrom && !p.Train.Any(n => TrainPart(p, n) is { Works: "pump" }) && p.Train.Count < MaxTrain && o["train"] is null)
                    p.Train = [.. p.Train, "Turbopump Drive"];
            }
            if (o["train"] is not JsonArray a)
                return "";
            if (!Is(p.Kind))
                return "only an engine takes add-ons";
            var names = a.Select(n => (string?)n ?? "").ToList();
            if (names.Count > MaxTrain)
                return $"an engine's train holds at most {MaxTrain} add-ons";
            if (names.FirstOrDefault(n => !TakesOn(p, n)) is { } bad)
                return $"\"{bad}\" is no {(IsDynamic(p.Kind) ? "piece of the engine kit" : "engine add-on")}";
            p.Train = names;
            return "";
        }
    }
}
