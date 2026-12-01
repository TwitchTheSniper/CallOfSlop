namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// Turret modules (weapon assemblies, phase 1; design https://claude.ai/artifact/REAYNt3ZJtZa9WxEH5uPfq): a whole turret on one Round
/// Module Plug. The Turret Ring stands on the plug's middle, a Turret Floor on its top carries the head, and the floor's Turret Trunk
/// segments hang back through the ring's bore and the plug's hole with the works bolted flush to their sides, all turning with the
/// head (phase 3, Sean 2026-11-29); the module goes on a Round Module Socket in Opening style and lifts off as one body by one cut
/// link. The plug's Ammo A feeds the ring's Ammo in, still on the axis under the trunk, so the ship's feed into the plate's Ammo A
/// reaches every gun. Sizes keep the works' swept circle inside the socket's room and under the ring: Ring S and Autoloader S on
/// 2 m, Ring M, Autoloader M and a ready magazine on 3 m; and a short spinal mount, a Cannon in a Spinal Cradle (ShipWorksParts) on a 2 m
/// plug, its breech deep behind the plug and its barrel out past the face, so the ship aims it. Blueprints only: no parts of its own.
/// The turrets and the spinal mount are weapon designs (WeaponDesign.Shipped), written by the same code as the Weapon Designer's.
/// </summary>
public sealed class TurretModuleParts : IPartGenerator
{
    public string Name => "turret_module";

    private const string BpOut = "Constructs/Blueprints";

    public void Make(PartOutput o)
    {
        foreach (var t in WeaponDesign.Shipped) // (the shipped turrets are weapon designs: the Weapon Designer writes the same text, WeaponDesign.cs)
        {
            if (t.Design.Refusal() is { } why) // (its trunk: the stack, from the floor's neck over the ring's base, ends 2 cm over the ring's rotary coupling)
                throw new InvalidOperationException($"{t.Design.Name}: {why}");
            o.File($"{BpOut}/{t.File}", t.Design.Text(t.Depth, t.About, "Written by the part kit (turret_module)."));
        }
    }
}
