using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The small ballistic guns, the Autocannon and the Cannon (weapon looks step 4, Neon's styling, Sean 2026-11-30). They were
/// hand-written files of four plain boxes with square barrels and no finish (the Cannon's olive fell in Surfaces.json's brass rule);
/// this generator writes them with the same solids, sockets, stats and gun block, and Neon's look: a gunmetal receiver under a
/// paintable armour dust cover, a round stepped barrel (its square solid kept, hidden, so collision and hits don't change), a muzzle
/// brake, a recoil buffer and a breech plate. Every look box stays inside the envelopes the turret parts were sized for (the Gun
/// Trunnion's tray and arms, the mantlet's sleeve, the gunhouse's roof at -10 deg: ShipWorksParts), and the Cannon keeps inside its
/// Spinal Cradle's rails. Not an owner of Constructs/Parts/Weapons: only these two files are written.
/// </summary>
public sealed class LegacyGunParts : IPartGenerator
{
    public string Name => "legacy_guns";

    private const string Out = "Constructs/Parts/Weapons";

    public void Make(PartOutput o)
    {
        Write(o, Autocannon());
        Write(o, Cannon());
    }

    private static void Write(PartOutput o, Part p)
    {
        var d = p.Json();
        d.Remove("group"); // (these two never had a group or section: Categories.json places them)
        d.Remove("section");
        o.File($"{Out}/{FileName((string)d["name"]!)}", PyJson.Dumps(d, 2) + "\n");
    }

    /// <summary>A solid box in the receiver's dark gunmetal, not paintable (the running gear), with a finish so no hue rule picks it.</summary>
    private static void Body(Part p, double[] mn, double[] mx)
    {
        var b = Box(mn, mx, WeaponLook.Gunmetal, shape: Kw(("finish", "dirty steel")))!;
        b["paintable"] = false;
        p.Add(b);
    }

    private static PyDict GunBlock(int damage, int rpm, double spread, int range, int mag, double reload, double blast, int blastDamage, int kick, int speed, double muzzleZ) =>
        Kw(("damage", damage), ("rpm", rpm), ("spread", spread), ("range", range), ("mag", mag), ("reload", reload), ("flags", Py.L("explosive")),
            ("blast", blast), ("blastDamage", blastDamage), ("kick", kick), ("fx", "cannon"), ("speed", speed), ("soundOf", "Leviathan .50"), ("muzzle", Py.L(0, 0, muzzleZ)));

    private static void GunSockets(Part p, double hx, double hy, double hz)
    {
        p.Sock("bottom", [0, -hy, 0], "-y");
        p.Sock("top", [0, hy, 0], "+y");
        p.Sock("left", [-hx, 0, 0], "-x");
        p.Sock("right", [hx, 0, 0], "+x");
        p.Sock("back", [0, 0, hz], "+z");
    }

    // The Autocannon: a 0.32 x 0.30 x 0.70 m receiver, its barrel's square solid 0.12 m to the muzzle 1.25 m ahead of the middle.
    // Its looks keep within 0.19 m over its middle behind the front (the gunhouse roof at -10 deg), within its own width (a twin pair
    // stands side by side, a trunnion arm 1 cm off) and inside the mantlet's barrel sleeve (0.086 m inside) from 0.5 to 0.69 m ahead.
    private static Part Autocannon()
    {
        var p = new Part("Autocannon", Small, "", "30 mm: slow, heavy, explosive shells.", role: "gun", tool: "wrench", material: "steel", color: "#4a5040");
        Body(p, [-0.16, -0.15, -0.35], [0.16, 0.15, 0.35]);
        p.Add(Box([-0.06, -0.06, -1.25], [0.06, 0.06, -0.35], hidden: true)); // (the barrel's solid, as before: hits and collision unchanged)
        WeaponLook.Add(p, P(-0.152, 0.146, -0.33), P(0.152, 0.172, 0.33), WeaponLook.Armour, "painted plating", paintable: true, shape: Kw(("shape", "bevel"), ("radius", 0.012))); // (the dust cover)
        WeaponLook.Add(p, P(-0.145, -0.12, -0.354), P(0.145, 0.12, -0.338), WeaponLook.Machined, "steel"); // (the front face plate the barrel leaves)
        WeaponLook.Add(p, P(-0.09, -0.08, 0.346), P(0.09, 0.08, 0.362), WeaponLook.Machined, "steel"); // (the breech plate)
        WeaponLook.Add(p, P(-0.03, -0.02, 0.358), P(0.07, 0.02, 0.374), WeaponLook.Bronze, "brass"); // (its latch)
        WeaponLook.RecoilBuffer(p, [-0.07, 0.07], 0.194, 0.02, -0.33, -0.02, 0.168); // (the recuperators on the cover's front half)
        const double brake = 0.15;
        WeaponLook.BarrelProfile(p, P(0, 0, -0.35), 0.035, 0.9 - brake, coolingRibs: true, segments: 12);
        WeaponLook.MuzzleBrake(p, 0, 0, 0.056, -1.25 + brake, -1.25, ports: 2);
        WeaponLook.StatusPip(p, P(-0.12, 0.09, 0.35), 2, 1, WeaponLook.PipReady, 0.02); // (on the back face, beside the breech plate)
        GunSockets(p, 0.16, 0.15, 0.35);
        p.Set(("collider", "boxes")); // (the round looks draw only: hits and collision stay the solid boxes)
        p.Set(("gun", GunBlock(70, 150, 1.0, 140, 20, 4.0, 1.8, 90, 120, 260, -1.25)));
        return p.Stats(140, 420, 12, 3.0);
    }

    // The Cannon: a 0.50 x 0.45 x 0.90 m receiver, its barrel's square solid 0.22 m to the muzzle 1.75 m ahead. Its looks keep inside
    // the Spinal Cradle's rails (0.27 m either side) and no higher than the old top slab (0.31 m).
    private static Part Cannon()
    {
        var p = new Part("Cannon", Small, "", "One big explosive shell, a long reload.", role: "gun", tool: "wrench", material: "steel", color: "#57503c");
        Body(p, [-0.25, -0.225, -0.45], [0.25, 0.225, 0.45]);
        p.Add(Box([-0.11, -0.11, -1.75], [0.11, 0.11, -0.45], hidden: true));
        WeaponLook.Add(p, P(-0.242, 0.221, -0.43), P(0.242, 0.29, 0.43), WeaponLook.Armour, "painted plating", paintable: true, shape: Kw(("shape", "bevel"), ("radius", 0.02))); // (the dust cover)
        foreach (var sx in new[] { -1, 1 })
        {
            WeaponLook.Cyl(p, 0, P(0, 0, 0), 0.075, sx * 0.246, sx * 0.262, WeaponLook.Machined, "steel", segments: 16, sign: sx); // (a trunnion boss, inside the Spinal Cradle's rails at 0.27 m)
            WeaponLook.Add(p, P(sx * 0.246, -0.14, 0.1), P(sx * 0.262, 0.12, 0.4), WeaponLook.ArmourTrim, "painted plating", paintable: true); // (an inspection plate)
        }
        WeaponLook.Add(p, P(-0.2, -0.18, -0.454), P(0.2, 0.18, -0.438), WeaponLook.Machined, "steel"); // (the front face plate)
        WeaponLook.RecoilBuffer(p, [-0.09, 0.09], -0.2, 0.035, -0.47, -0.85, -0.1); // (the recuperators under the barrel's sleeve)
        const double brake = 0.3;
        WeaponLook.BarrelProfile(p, P(0, 0, -0.45), 0.07, 1.3 - brake, fumeExtractor: true, segments: 16);
        WeaponLook.MuzzleBrake(p, 0, 0, 0.112, -1.75 + brake, -1.75, ports: 3);
        WeaponLook.StatusPip(p, P(-0.25, 0.16, 0.3), 0, -1, WeaponLook.PipReady, 0.026); // (on the left side, over the inspection plate: the back is the spinal breech's socket)
        GunSockets(p, 0.25, 0.225, 0.45);
        p.Set(("collider", "boxes"));
        p.Set(("gun", GunBlock(260, 15, 0.3, 260, 1, 3.5, 3.5, 340, 900, 170, -1.75)));
        return p.Stats(420, 700, 18, 3.0);
    }

    private static double[] P(double x, double y, double z) => [x, y, z];
}
