namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// Turret modules (weapon assemblies, phase 1; design https://claude.ai/artifact/REAYNt3ZJtZa9WxEH5uPfq): a whole turret on one Round
/// Module Plug. The Turret Ring stands on the plug's middle, a Turret Floor on its top carries the head, and the floor's Turret Trunk
/// segments hang back through the ring's bore and the plug's hole with the works bolted flush to their sides, all turning with the
/// head (phase 3, Sean 2026-11-29); the module goes on a Round Module Socket in Opening style and lifts off as one body by one cut
/// link. The plug's Ammo A feeds the ring's Ammo in, still on the axis under the trunk, so the ship's feed into the plate's Ammo A
/// reaches every gun. Sizes keep the works' swept circle inside the socket's room and under the ring: Ring S and Autoloader S on
/// 2 m, Ring M, Autoloader M and a ready magazine on 3 m; and a short spinal mount, a Cannon in a Spinal Cradle (ShipWorksParts).
/// Blueprints only: no parts of its own. The turrets are weapon designs (WeaponDesign.Shipped), written by the same code as the Weapon Designer's.
/// </summary>
public sealed class TurretModuleParts : IPartGenerator
{
    public string Name => "turret_module";

    private const string BpOut = "Constructs/Blueprints";

    private static string Middle(int d) => WeaponDesign.Middle(d);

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
        foreach (var t in WeaponDesign.Shipped) // (the shipped turrets are weapon designs: the Weapon Designer writes the same text, WeaponDesign.cs)
        {
            if (t.Design.Refusal() is { } why) // (its trunk: the stack, from the floor's neck over the ring's base, ends 2 cm over the ring's rotary coupling)
                throw new InvalidOperationException($"{t.Design.Name}: {why}");
            o.File($"{BpOut}/{t.File}", t.Design.Text(t.Depth, t.About, "Written by the part kit (turret_module)."));
        }
        o.File($"{BpOut}/ModuleSpinalS.json", Spinal());
    }
}
