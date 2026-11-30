namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// Turret modules (weapon assemblies, phase 1; design https://claude.ai/artifact/REAYNt3ZJtZa9WxEH5uPfq): a whole turret on one Round
/// Module Plug. The Turret Ring stands on the plug's middle, a Turret Floor on its top carries the head, and the floor's Turret Trunk
/// segments hang back through the ring's bore and the plug's hole with the works bolted flush to their sides, all turning with the
/// head (phase 3, Sean 2026-11-29); the module goes on a Round Module Socket in Opening style and lifts off as one body by one cut
/// link. The plug's Ammo A feeds the ring's Ammo in, still on the axis under the trunk, so the ship's feed into the plate's Ammo A
/// reaches every gun. Sizes keep the works' swept circle inside the socket's room and under the ring: Ring S and Autoloader S on
/// 2 m, Ring M, Autoloader M and a ready magazine on 3 m; and a short spinal mount, a Cannon in a Spinal Cradle (ShipWorksParts).
/// Blueprints only: no parts of its own.
/// </summary>
public sealed class TurretModuleParts : IPartGenerator
{
    public string Name => "turret_module";

    private const string BpOut = "Constructs/Blueprints";

    /// <summary>One turret module: its name, plug diameter, ring size, guns (one, or two side by side), autoloader size, how deep its socket must be, and its trunk segments (the works go on the last).</summary>
    private sealed record Turret(string Name, string File, int D, string Ring, string Gun, bool Twin, string? Loader, double Depth, string About, bool Ready = false, int Segments = 2);

    private static readonly Turret[] Turrets =
    [
        // (the works go on the second segment, their tops under the ring's base, so they turn under the race and inside the plug's hole)
        new("Module Turret S", "ModuleTurretS.json", 2, "S", "Autocannon", false, "S", 1.25,
            "A 2 m round turret module: an Autocannon on a Gun Trunnion S in a Gunhouse S, on a Turret Floor and Turret Ring S, with an Autoloader S bolted to its trunk, which turns with the gun; the plug's Data 1 fires it"),
        new("Module Turret M", "ModuleTurretM.json", 3, "M", "Autocannon", true, "M", 1.75,
            "A 3 m round turret module: twin Autocannons on a Gun Trunnion M in a Gunhouse M, on a Turret Floor and Turret Ring M, with an Autoloader M (it serves both) and a ready magazine (an Ammo Container: the guns' burst, refilled by the ring's hoist) bolted to its trunk, which turns with the guns; the plug's Data 1 fires them", Ready: true),
    ];

    private static string Text(Turret t)
    {
        var steps = new List<string>
        {
            $"    {{ \"part\": \"Round Module Plug {t.D} m\" }}",
            $"    {{ \"part\": \"Turret Ring {t.Ring}\", \"on\": 0, \"socket\": \"{Middle(t.D)}\", \"by\": \"base\" }}",
            $"    {{ \"part\": \"Turret Floor {t.Ring}\", \"on\": 1, \"socket\": \"top\", \"by\": \"base\" }}",
            $"    {{ \"part\": \"Gun Trunnion {(t.Twin ? "M" : "S")}\", \"on\": 2, \"socket\": \"top\", \"by\": \"base\" }}", // (the elevation hinge: Gun Trunnion M centres a twin pair on the axis)
            $"    {{ \"part\": \"{t.Gun}\", \"on\": 3, \"socket\": \"leaf\", \"by\": \"bottom\" }}",
        };
        if (t.Twin)
            steps.Add($"    {{ \"part\": \"{t.Gun}\", \"on\": 4, \"socket\": \"right\", \"by\": \"left\" }}");
        // The trunk: segments down the ring's bore under the floor, each by socket (a bare "at" would land on the still side).
        var last = 2;
        for (var k = 0; k < t.Segments; k++)
        {
            steps.Add($"    {{ \"part\": \"Turret Trunk {t.Ring}\", \"on\": {last}, \"socket\": \"{(k == 0 ? "under" : "bottom")}\", \"by\": \"top\" }}");
            last = steps.Count - 1;
        }
        if (t.Loader != null) // (across the guns, on the trunk's flat side)
            steps.Add($"    {{ \"part\": \"Autoloader {t.Loader}\", \"on\": {last}, \"socket\": \"+x\", \"by\": \"front\" }}");
        if (t.Ready) // the ready magazine on the trunk's other side (ConstructWeapons.Autoload): 0.6 x 0.7 x 0.8 m, 5 mm off the trunk's face, its top under the ring's base
            steps.Add($"    {{ \"part\": \"Ammo Container\", \"on\": {last}, \"socket\": \"-x\", \"by\": \"+x\", \"config\": {{ \"sizeX\": 0.6, \"sizeY\": 0.7, \"sizeZ\": 0.8, \"atX\": -0.105, \"atY\": 0, \"atZ\": 0, \"material\": \"ammo\" }} }}");
        steps.Add($"    {{ \"part\": \"Gunhouse {(t.Twin ? "M" : "S")}\", \"on\": 2, \"socket\": \"house\", \"by\": \"base\" }}"); // (the gunhouse last, so the steps the wires name keep their places)
        return "{\n" +
            "  \"format\": \"call-of-slop-construct-blueprint/1\",\n" +
            $"  \"name\": \"{t.Name}\",\n" +
            $"  \"description\": \"{t.About}. The trunk{(t.Loader != null ? " and its works hang" : " hangs")} back through the plug's hole: fit it to a Round Module Socket {t.D} m in Opening style at least {t.Depth:0.0#} m deep, and run the ship's ammo feed into the plate's Ammo A. Written by the part kit (turret_module).\",\n" +
            $"  \"module\": {{ \"w\": {t.D}, \"l\": {t.D}, \"round\": true, \"primary\": \"turret\", \"tags\": [\"turret\"] }},\n" +
            "  \"steps\": [\n" + string.Join(",\n", steps) + "\n  ],\n" +
            // the trigger: the plug's Data 1 wired into every gun, so a ship's fire signal into the plate's Data 1 fires the turret
            // through the socket's data coupling (ModuleSockets.PassWires), with nothing on the turret to sit in
            "  \"wires\": [ " + string.Join(", ", Enumerable.Range(0, t.Twin ? 2 : 1).Select(k => $"[0, {4 + k}]")) + " ],\n" +
            "  \"links\": [\n" +
            "    { \"type\": \"feed\", \"from\": 0, \"to\": 1, \"fromPort\": \"Ammo A\", \"toPort\": \"Ammo in\" }\n" +
            "  ]\n" +
            "}\n";
    }

    /// <summary>The plug's middle socket the ring stands on: a cell's middle on odd diameters, the centre socket on even ones (ModuleSocketParts.Round).</summary>
    private static string Middle(int d) => d % 2 == 0 ? "tc" : $"s{d / 2}.{d / 2}";

    /// <summary>
    /// A short spinal mount (weapon assemblies, phase 2): a Cannon standing in a Spinal Cradle on a 2 m Round Module Plug, its
    /// breech deep behind the plug and its barrel out past the face, so it fires along the socket's normal: put the socket at the
    /// bow, facing forward, and the ship aims it. The plug's Ammo A feeds the gun, its Data 1 fires it.
    /// </summary>
    private static string Spinal() =>
        "{\n" +
        "  \"format\": \"call-of-slop-construct-blueprint/1\",\n" +
        "  \"name\": \"Module Spinal S\",\n" +
        $"  \"description\": \"A short spinal gun on a 2 m round plug: a Cannon in a Spinal Cradle, its breech {ShipWorksParts.CradleD + 0.15:0.0#} m back behind the plug and its barrel out past the face. Fit it to a Round Module Socket 2 m in Opening style at least 2.5 m deep at the bow, facing forward: the ship aims it. Run the ship's ammo feed into the plate's Ammo A; the plate's Data 1 fires it. Written by the part kit (turret_module).\",\n" +
        "  \"module\": { \"w\": 2, \"l\": 2, \"round\": true, \"primary\": \"turret\", \"tags\": [\"turret\"] },\n" +
        "  \"steps\": [\n" +
        "    { \"part\": \"Round Module Plug 2 m\" },\n" +
        $"    {{ \"part\": \"Spinal Cradle\", \"on\": 0, \"socket\": \"{Middle(2)}\", \"by\": \"base\" }},\n" +
        "    { \"part\": \"Cannon\", \"on\": 1, \"socket\": \"breech\", \"by\": \"back\" }\n" +
        "  ],\n" +
        "  \"wires\": [ [0, 2] ],\n" +
        "  \"links\": [\n" +
        "    { \"type\": \"feed\", \"from\": 0, \"to\": 2, \"fromPort\": \"Ammo A\" }\n" +
        "  ]\n" +
        "}\n";

    public void Make(PartOutput o)
    {
        foreach (var t in Turrets)
        {
            // (the stack, from the floor's neck over the ring's base, ends 2 cm over the ring's rotary coupling)
            var s = "SML".IndexOf(t.Ring[0]);
            var foot = ShipWorksParts.NeckOver - t.Segments * ShipWorksParts.TrunkSeg[s];
            if (foot < -ShipWorksParts.TrunkD[s] + ShipWorksParts.Coupling + 0.02)
                throw new InvalidOperationException($"{t.Name}: {t.Segments} Turret Trunk {t.Ring} segments reach {-foot:0.00} m under the ring's base, past its Ammo in's coupling");
            o.File($"{BpOut}/{t.File}", Text(t));
        }
        o.File($"{BpOut}/ModuleSpinalS.json", Spinal());
    }
}
