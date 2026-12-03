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
    private sealed record HeadSpec(string Kind, string Name, string File, string Mount, string MountFile, string[] Starts, bool Pod = false, string Plug = "", string PlugFile = "");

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
    ];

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

    private static string HeadDesc(HeadSpec h) => h.Pod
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
            if (o["boxes"] is JsonArray boxes)
                foreach (var b in boxes.OfType<JsonObject>())
                {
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
        if (HeadOf(p.Kind) is not { } h || PartOf(h.Mount) is not { } mount || PartOf(h.Name) is not { } bell)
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
                if (IsAddOn(name) && PartOf(name) is { } a)
                {
                    l.Add((a, pt, "train"));
                    pt -= a.Length;
                }
            return l;
        }
        if (h.Plug.Length > 0 && PartOf(h.Plug) is { } plug)
        {
            // (the socket's plate on the skin, the plug's face on its face (stacked, as a fitted module is), the bell on the plug's top,
            // its train from the bell's back on through both and the hole through the skin; a mount's and a plug's place is its face's)
            l.Add((plug, face, "plug"));
            var top = face + PlugTop(plug);
            l.Add((bell, top, "head"));
            var tp = top;
            foreach (var name in p.Train)
                if (IsAddOn(name) && PartOf(name) is { } a)
                {
                    l.Add((a, tp, "train"));
                    tp -= a.Length;
                }
            return l;
        }
        l.Add((bell, 0, "head"));
        var at = -mount.MountDepth;
        foreach (var name in p.Train)
            if (IsAddOn(name) && PartOf(name) is { } a) // (a name that isn't an add-on, kept from a hand-edited file, is left out, as Check says)
            {
                l.Add((a, at, "train"));
                at -= a.Length;
            }
        return l;
    }

    /// <summary>How far over the skin a socketed engine's socket face (and its plug's face) is: its plate's thickness; 0 for a pod.</summary>
    public static double SocketFace(string kind) => HeadOf(kind) is { Plug.Length: > 0 } h && PartOf(h.Mount) is { } m ? PlateThick(m) : 0;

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
        HeadOf(p.Kind) is { Pod: true } h && PartOf(h.Mount) is { } m && m.Sockets.TryGetValue("mount", out var ms) ? ms[1] : 0;

    /// <summary>The axes an engine piece stands on: a pod's are its square turn's own (part y out of the skin, z the piece's Z); the rest <see cref="PartAxes(DesignScene.Place)"/>.</summary>
    public static (double[] X, double[] Y, double[] Z) PartAxes(Piece p, DesignScene.Place w) => IsPod(p.Kind) ? DesignCatalogue.Axes(w) : PartAxes(w);

    /// <summary>The axes an engine stands on: its piece's square turn (<see cref="DesignCatalogue.Axes"/>) with the parts' frame mapped in (part x, y, z).</summary>
    public static (double[] X, double[] Y, double[] Z) PartAxes(DesignScene.Place w)
    {
        var (x, y, z) = DesignCatalogue.Axes(w);
        // A part's +z (its exhaust) out of the skin, its +y along the piece's Z: its +x is then -X (a right-handed frame).
        return ([-x[0], -x[1], -x[2]], z, y);
    }

    /// <summary>Draws an engine piece (the frame is set here, at the parts' own size); false for the other kinds.</summary>
    public static bool Draw(Piece p, DesignScene.Place w, DesignMesh m)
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

    /// <summary>What keeps hull cladding clear round a head: its mount's plate.</summary>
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
        if (HeadOf(p.Kind) is not { } h || PartOf(h.Name) is not { } bell)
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
        var parts = p.Train.Select(PartOf).OfType<Part>().ToList();
        if (HeadOf(p.Kind) is not { } h || PartOf(h.Name) is not { } bell || !bell.Needs.Contains("injector"))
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
                why.Add($"the {a.Name} and what is behind it are out of the engine: {cut}");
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

    /// <summary>The checks: what holds each engine back in the game, and the fuel it burns.</summary>
    public static void Check(ShipDesign d, DesignScene.Check c)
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
            foreach (var n in p.Train.Where(n => !IsAddOn(n)).Distinct())
                c.Issues.Add(new("warn", $"{p.Kind}: \"{n}\" is no engine add-on: it is left out", $"piece:{p.Id}"));
        }
        if (any && !d.Pieces.Any(p => p.Kind.StartsWith("Fuel tank", StringComparison.Ordinal)))
            c.Issues.Add(new("warn", "The engines burn fuel from the ship's tanks: add a Fuel tank, or they won't push", "", Jump: "kind:Fuel tank S"));
    }

    // ---- saving, the page's fields

    /// <summary>A new engine comes with the add-ons that make it work (its works).</summary>
    public static void Init(Piece p)
    {
        if (HeadOf(p.Kind) is not { } h)
            return;
        p.Train = [.. h.Starts];
        p.Size = 1;
    }

    /// <summary>An engine's train is always written (an empty one too), so a read without one is an older file's: none.</summary>
    public static JsonObject Write(Piece p, JsonObject o)
    {
        if (Is(p.Kind))
            o["train"] = new JsonArray([.. p.Train.Select(t => (JsonNode)t)]);
        return o;
    }

    public static Piece Read(JsonObject o, Piece p)
    {
        if (Is(p.Kind) && (string?)o["kind"] != p.Kind)
            Init(p); // (a retired drive come in as an engine, brief E: the train that makes it work, at the parts' own size)
        else if (Is(p.Kind) && o["train"] is JsonArray a)
            p.Train = [.. a.Select(n => (string?)n ?? "").Where(n => n.Length is > 0 and <= 64).Take(MaxTrain)];
        return p;
    }

    /// <summary>The page's setPiece field "train": the add-ons front to back; an error text, or empty.</summary>
    public static string Set(Piece p, JsonObject o)
    {
        if (o["train"] is not JsonArray a)
            return "";
        if (!Is(p.Kind))
            return "only an engine takes add-ons";
        var names = a.Select(n => (string?)n ?? "").ToList();
        if (names.Count > MaxTrain)
            return $"an engine's train holds at most {MaxTrain} add-ons";
        if (names.FirstOrDefault(n => !IsAddOn(n)) is { } bad)
            return $"\"{bad}\" is no engine add-on";
        p.Train = names;
        return "";
    }

    /// <summary>The page's fields of an engine: its train, its mount, its push and what holds it back.</summary>
    public static string SceneJson(Piece p)
    {
        if (!Is(p.Kind))
            return "";
        var (f, full, why) = Thrust(p);
        var sb = new StringBuilder();
        sb.Append(",\"train\":[").AppendJoin(',', p.Train.Select(DesignScene.Q)).Append(']');
        sb.Append(",\"engineMount\":").Append(DesignScene.Q(MountOf(p.Kind)));
        sb.Append(",\"engineForce\":").Append(ShipDesign.S(f)).Append(",\"engineFull\":").Append(ShipDesign.S(full)).Append(",\"engineKg\":").Append(ShipDesign.S(Kg(p)));
        sb.Append(",\"engineWhy\":[").AppendJoin(',', why.Select(DesignScene.Q)).Append(']');
        return sb.ToString();
    }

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
}
