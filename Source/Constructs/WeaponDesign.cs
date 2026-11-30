using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using CallOfSlop.PartKit.Generators;

namespace CallOfSlop;

/// <summary>
/// A weapon design (weapon assemblies, the Weapon Designer; design https://claude.ai/artifact/REAYNt3ZJtZa9WxEH5uPfq sheet 11): a turret
/// module as a few choices, written out as the module blueprint a Building Station builds. v1 is the turrets the shipped parts make:
/// size S (a Turret Ring S on a 2 m Round Module Plug, one gun on a Gun Trunnion S) or M (Ring M on 3 m, a twin pair on a Gun Trunnion M),
/// the gun, how many Turret Trunk segments hang under the floor, an Autoloader of the ring's size on the last one, a ready magazine (M:
/// its offset is the trunk M's) and the gunhouse. The shipped turrets are designs too (<see cref="Shipped"/>): the part kit writes their
/// blueprints through <see cref="Text"/> (turret_module, TurretModuleParts.cs), so the designer and the kit have one source.
/// Saved as JSON (<see cref="Format"/>) in the save folder's WeaponDesigns (WeaponDesignStore.cs). Free of game state: a design check
/// builds it (WeaponDesignCheck.cs).
/// </summary>
public sealed class WeaponDesign
{
    public const string Format = "call-of-slop-weapon-design/1";

    /// <summary>The guns a turret may carry: those with the bottom socket a trunnion takes and the right socket a twin pair joins by.</summary>
    public static readonly string[] Guns = ["Autocannon", "Cannon", "AA Gun", "Mounted MG"];

    /// <summary>The longest name a design may have (it names its blueprint, PlayerBlueprints.NameRefusal).</summary>
    public const int MaxName = PlayerBlueprints.MaxName;

    public string Name = "My Turret";
    public char Size = 'S'; // 'S' or 'M'
    public string Gun = "Autocannon";
    public int Segments = 2;
    public bool Loader = true, Ready, Gunhouse = true;

    public int D => Size == 'M' ? 3 : 2;
    public bool Twin => Size == 'M';
    private int SizeIndex => Size == 'M' ? 1 : 0;

    public WeaponDesign Copy() => (WeaponDesign)MemberwiseClone();

    /// <summary>The most trunk segments ring <paramref name="size"/> takes: the stack from the floor's neck ends 2 cm over the ring's rotary coupling.</summary>
    public static int MostSegments(char size)
    {
        var s = size == 'M' ? 1 : 0;
        var n = 0;
        while (ShipWorksParts.NeckOver - (n + 1) * ShipWorksParts.TrunkSeg[s] >= -ShipWorksParts.TrunkD[s] + ShipWorksParts.Coupling + 0.02)
            n++;
        return n;
    }

    /// <summary>Why this design can't be written (null: it can), in words a player reads.</summary>
    public string? Refusal()
    {
        if (Size is not ('S' or 'M'))
            return "the size is S or M";
        if (Array.IndexOf(Guns, Gun) < 0)
            return $"{Gun} isn't a turret gun ({string.Join(", ", Guns)})";
        var most = MostSegments(Size);
        if (Segments < 1 || Segments > most)
            return $"a Turret Ring {Size} takes 1 to {most} trunk segments: more reach under the ring's base, past its Ammo in's coupling";
        if (Ready && Size != 'M')
            return "a ready magazine goes on a Turret Trunk M (size M)";
        if (PlayerBlueprints.NameRefusal(Name) is { } bad) // (the host keeps its blueprint under this name)
            return $"its name: {bad}";
        return null;
    }

    /// <summary>Why a player's design may not be kept or sent under its name (null: it may): <see cref="Refusal"/>, or a shipped blueprint's name, which a station would build instead of the design (ConstructStation.Start looks there first).</summary>
    public string? SendRefusal() =>
        Refusal() ?? (ConstructBuild.FindBlueprint(Name) != null ? $"a shipped blueprint is named {Name}: give the design a name of its own" : null);

    /// <summary>What it is, for its blueprint's description (the shipped ones keep their own words: <see cref="Shipped"/>).</summary>
    public string About()
    {
        var guns = Twin ? $"twin {Gun}s" : (Gun.StartsWith('A') ? "an " : "a ") + Gun;
        var house = Gunhouse ? $" in a Gunhouse {Size}" : "";
        var works = (Loader, Ready) switch
        {
            (true, true) => $", with an Autoloader {Size} and a ready magazine (an Ammo Container) bolted to its trunk, which turns with the gun{(Twin ? "s" : "")}",
            (true, false) => $", with an Autoloader {Size} bolted to its trunk, which turns with the gun{(Twin ? "s" : "")}",
            (false, true) => $", with a ready magazine (an Ammo Container) bolted to its trunk, which turns with the gun{(Twin ? "s" : "")}",
            _ => "",
        };
        return $"A {D} m round turret module designed at a Weapon Designer Console: {guns} on a Gun Trunnion {Size}{house}, on a Turret Floor and Turret Ring {Size}{works}; the plug's Data 1 fires {(Twin ? "them" : "it")}";
    }

    /// <summary>
    /// The module blueprint (call-of-slop-construct-blueprint/1): the plug, the ring on its middle, the floor, the trunnion and gun(s), the
    /// trunk's segments, the works on the last one, the gunhouse; the plug's Data 1 wired into every gun, its Ammo A fed into the ring's
    /// Ammo in. <paramref name="depth"/> is how deep its socket must be (m), for the description; <paramref name="about"/> and
    /// <paramref name="by"/> its description's first and last words.
    /// </summary>
    public string Text(double depth, string? about = null, string by = "")
    {
        var ring = Size.ToString();
        var steps = new List<string>
        {
            $"    {{ \"part\": \"Round Module Plug {D} m\" }}",
            $"    {{ \"part\": \"Turret Ring {ring}\", \"on\": 0, \"socket\": \"{Middle(D)}\", \"by\": \"base\" }}",
            $"    {{ \"part\": \"Turret Floor {ring}\", \"on\": 1, \"socket\": \"top\", \"by\": \"base\" }}",
            $"    {{ \"part\": \"Gun Trunnion {(Twin ? "M" : "S")}\", \"on\": 2, \"socket\": \"top\", \"by\": \"base\" }}", // (the elevation hinge: Gun Trunnion M centres a twin pair on the axis)
            $"    {{ \"part\": \"{Gun}\", \"on\": 3, \"socket\": \"leaf\", \"by\": \"bottom\" }}",
        };
        if (Twin)
            steps.Add($"    {{ \"part\": \"{Gun}\", \"on\": 4, \"socket\": \"right\", \"by\": \"left\" }}");
        // The trunk: segments down the ring's bore under the floor, each by socket (a bare "at" would land on the still side).
        var last = 2;
        for (var k = 0; k < Segments; k++)
        {
            steps.Add($"    {{ \"part\": \"Turret Trunk {ring}\", \"on\": {last}, \"socket\": \"{(k == 0 ? "under" : "bottom")}\", \"by\": \"top\" }}");
            last = steps.Count - 1;
        }
        if (Loader) // (across the guns, on the trunk's flat side)
            steps.Add($"    {{ \"part\": \"Autoloader {ring}\", \"on\": {last}, \"socket\": \"+x\", \"by\": \"front\" }}");
        if (Ready) // the ready magazine on the trunk's other side (ConstructWeapons.Autoload): 0.6 x 0.7 x 0.8 m, 5 mm off the trunk's face, its top under the ring's base
            steps.Add($"    {{ \"part\": \"Ammo Container\", \"on\": {last}, \"socket\": \"-x\", \"by\": \"+x\", \"config\": {{ \"sizeX\": 0.6, \"sizeY\": 0.7, \"sizeZ\": 0.8, \"atX\": -0.105, \"atY\": 0, \"atZ\": 0, \"material\": \"ammo\" }} }}");
        if (Gunhouse)
            steps.Add($"    {{ \"part\": \"Gunhouse {(Twin ? "M" : "S")}\", \"on\": 2, \"socket\": \"house\", \"by\": \"base\" }}"); // (the gunhouse last, so the steps the wires name keep their places)
        return "{\n" +
            "  \"format\": \"call-of-slop-construct-blueprint/1\",\n" +
            $"  \"name\": \"{Name}\",\n" +
            $"  \"description\": \"{about ?? About()}. The trunk{(Loader ? " and its works hang" : " hangs")} back through the plug's hole: fit it to a Round Module Socket {D} m in Opening style at least {depth.ToString("0.0#", CultureInfo.InvariantCulture)} m deep, and run the ship's ammo feed into the plate's Ammo A.{(by.Length > 0 ? " " + by : "")}\",\n" +
            $"  \"module\": {{ \"w\": {D}, \"l\": {D}, \"round\": true, \"primary\": \"turret\", \"tags\": [\"turret\"] }},\n" +
            "  \"steps\": [\n" + string.Join(",\n", steps) + "\n  ],\n" +
            // the trigger: the plug's Data 1 wired into every gun, so a ship's fire signal into the plate's Data 1 fires the turret
            // through the socket's data coupling (ModuleSockets.PassWires), with nothing on the turret to sit in
            "  \"wires\": [ " + string.Join(", ", Enumerable.Range(0, Twin ? 2 : 1).Select(k => $"[0, {4 + k}]")) + " ],\n" +
            "  \"links\": [\n" +
            "    { \"type\": \"feed\", \"from\": 0, \"to\": 1, \"fromPort\": \"Ammo A\", \"toPort\": \"Ammo in\" }\n" +
            "  ]\n" +
            "}\n";
    }

    /// <summary>The plug's middle socket the ring stands on: a cell's middle on odd diameters, the centre socket on even ones (ModuleSocketParts.Round).</summary>
    public static string Middle(int d) => d % 2 == 0 ? "tc" : $"s{d / 2}.{d / 2}";

    /// <summary>One shipped turret: its design, its blueprint's file (Constructs/Blueprints), its description's words and how deep its socket must be.</summary>
    public sealed record ShippedTurret(WeaponDesign Design, string File, string About, double Depth);

    /// <summary>The shipped turret modules (the part kit's turret_module writes them), which the designer also offers to start from.</summary>
    public static readonly ShippedTurret[] Shipped =
    [
        // (the works go on the second segment, their tops under the ring's base, so they turn under the race and inside the plug's hole)
        new(new WeaponDesign { Name = "Module Turret S", Size = 'S', Gun = "Autocannon", Segments = 2, Loader = true }, "ModuleTurretS.json",
            "A 2 m round turret module: an Autocannon on a Gun Trunnion S in a Gunhouse S, on a Turret Floor and Turret Ring S, with an Autoloader S bolted to its trunk, which turns with the gun; the plug's Data 1 fires it", 1.25),
        new(new WeaponDesign { Name = "Module Turret M", Size = 'M', Gun = "Autocannon", Segments = 2, Loader = true, Ready = true }, "ModuleTurretM.json",
            "A 3 m round turret module: twin Autocannons on a Gun Trunnion M in a Gunhouse M, on a Turret Floor and Turret Ring M, with an Autoloader M (it serves both) and a ready magazine (an Ammo Container: the guns' burst, refilled by the ring's hoist) bolted to its trunk, which turns with the guns; the plug's Data 1 fires them", 1.75),
    ];

    public string ToJson()
    {
        var o = new JsonObject
        {
            ["format"] = Format,
            ["name"] = Name,
            ["mount"] = new JsonObject { ["kind"] = "turret", ["size"] = Size.ToString(), ["gunhouse"] = Gunhouse },
            ["gun"] = new JsonObject { ["part"] = Gun, ["count"] = Twin ? 2 : 1 },
            ["works"] = new JsonObject { ["segments"] = Segments, ["loader"] = Loader, ["ready"] = Ready },
        };
        return o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
    }

    /// <summary>A design from its JSON, or null with why not in <paramref name="why"/>; a design that reads but can't be written is returned with its refusal in <paramref name="why"/>.</summary>
    public static WeaponDesign? FromJson(string json, out string? why)
    {
        why = null;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject o || (string?)o["format"] != Format)
            {
                why = "not a weapon design";
                return null;
            }
            var mount = o["mount"] as JsonObject;
            if ((string?)mount?["kind"] != "turret")
            {
                why = "only turrets are designed here so far";
                return null;
            }
            var size = (string?)mount!["size"] ?? "S";
            var works = o["works"] as JsonObject;
            var d = new WeaponDesign
            {
                Name = (string?)o["name"] ?? "",
                Size = size.Length == 1 ? size[0] : '?',
                Gunhouse = (bool?)mount["gunhouse"] ?? true,
                Gun = (string?)(o["gun"] as JsonObject)?["part"] ?? "",
                Segments = (int?)works?["segments"] ?? 2,
                Loader = (bool?)works?["loader"] ?? true,
                Ready = (bool?)works?["ready"] ?? false,
            };
            why = d.Refusal();
            return d;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            why = e.Message;
            return null;
        }
    }
}
