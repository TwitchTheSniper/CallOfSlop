using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The Ship Docking Station (Karl, 2026-11-26): Constructs/Parts/ShipDock/ShipDockingStation.json, a placeholder for everything a player
/// will do with a ship at a dock. For now one thing: a spawned ship design docked at it (a design body within <c>range</c> of its pad's
/// middle and slow, GameSandboxDock.cs) opens in the Ship Designer from its console, and the edit is built into that ship where it lies.
/// The look (look.md): an 8 m square pad in tread plate with hazard paint round its edge and a white square in its middle where a ship
/// sets down, four glowing corner lamps, and at its front right a console desk (a dark base, steel top, a raked screen, accent keys and
/// a red stop, a status lamp over it) where the use key works.
/// </summary>
public sealed class ShipDockParts : IPartGenerator
{
    public string Name => "ship_dock_parts";

    private const string Out = "Constructs/Parts/ShipDock";
    private const string Deck = "#5a636b", Screen = "#10161c", Lamp = "#ffd36a", ScreenGlow = "#3ea8d8", WeaponGlow = "#e0a040", ReactorGlow = "#4fd0b8";

    /// <summary>How far (m) a design ship's bounding sphere may be from the pad's middle and still be docked.</summary>
    public const double Range = 30;

    private static Part Station()
    {
        var c = Medium;
        const int n = 8; // 8 m square
        var p = new Part("Ship Docking Station", c, "Launch and landing",
            "A landing pad with a console. A ship design set down on it or held close and still is docked: use the console to open it in the Ship Designer and rebuild it as you edit. Only its owner or the host can.",
            role: "frame", tool: "welder", color: Deck);
        double x0 = c.Lo(), x1 = c.Hi(n), y0 = c.Lo(), z0 = c.Lo(), z1 = c.Hi(n);
        var top = y0 + 0.3;
        // ---- The pad: a slab in tread plate, its edge in hazard paint, a white square where a ship's keel sets down.
        p.Add(Box([x0, y0, z0], [x1, top, z1], Deck, shape: Kw(("finish", "tread plate"))));
        const double edge = 0.22, t = 0.014;
        MachineLook.Hazard(p, [x0 + 0.02, top - 0.004, z0 + 0.02], [x1 - 0.02, top + t, z0 + 0.02 + edge]);
        MachineLook.Hazard(p, [x0 + 0.02, top - 0.004, z1 - 0.02 - edge], [x1 - 0.02, top + t, z1 - 0.02]);
        MachineLook.Hazard(p, [x0 + 0.02, top - 0.006, z0 + 0.03 + edge], [x0 + 0.02 + edge, top + t - 0.003, z1 - 0.03 - edge]);
        MachineLook.Hazard(p, [x1 - 0.02 - edge, top - 0.006, z0 + 0.03 + edge], [x1 - 0.02, top + t - 0.003, z1 - 0.03 - edge]);
        double mx = (x0 + x1) / 2, mz = (z0 + z1) / 2, s = 1.6, w = 0.12;
        p.Add(MachineLook.D([mx - s, top - 0.004, mz - s], [mx + s, top + t, mz - s + w], MachineLook.In));
        p.Add(MachineLook.D([mx - s, top - 0.004, mz + s - w], [mx + s, top + t, mz + s], MachineLook.In));
        p.Add(MachineLook.D([mx - s, top - 0.006, mz - s + w + 0.01], [mx - s + w, top + t - 0.003, mz + s - w - 0.01], MachineLook.In));
        p.Add(MachineLook.D([mx + s - w, top - 0.006, mz - s + w + 0.01], [mx + s, top + t - 0.003, mz + s - w - 0.01], MachineLook.In));
        p.Add(MachineLook.D([mx - 0.3, top - 0.005, mz - 0.3], [mx + 0.3, top + t - 0.002, mz + 0.3], MachineLook.Accent)); // the middle mark
        // ---- Four corner lamps: a dark post with a glowing cap.
        foreach (var (lx, lz) in new[] { (x0 + 0.35, z0 + 0.35), (x1 - 0.35, z0 + 0.35), (x0 + 0.35, z1 - 0.35) })
        {
            p.Add(MachineLook.D([lx - 0.09, top - 0.004, lz - 0.09], [lx + 0.09, top + 0.24, lz + 0.09], MachineLook.Base));
            p.Add(Box([lx - 0.07, top + 0.236, lz - 0.07], [lx + 0.07, top + 0.34, lz + 0.07], Lamp, detail: true, shape: Kw(("glow", true), ("paintable", false))));
        }
        // ---- The console, at the front right corner: a desk facing the pad (its user stands on the pad, looking +z).
        double cx0 = x1 - 2.1, cx1 = x1 - 0.35, cz0 = z1 - 0.95, cz1 = z1 - 0.4;
        p.Add(Box([cx0, top - 0.004, cz0], [cx1, top + 0.95, cz1], MachineLook.Base));
        p.Add(MachineLook.D([cx0 - 0.02, top + 0.946, cz0 - 0.06], [cx1 + 0.02, top + 0.976, cz1 + 0.02], MachineLook.Steel, "steel")); // the desk top
        p.Add(MachineLook.D([cx0 + 0.04, top + 0.03, cz0 - 0.012], [cx1 - 0.04, top + 0.9, cz0 + 0.004], Deck, paintable: true)); // its front panel takes paint
        // The screen: a housing standing at the back of the desk, its face towards the pad, a lit panel on it and a lamp over it.
        p.Add(Box([cx0 + 0.1, top + 0.97, cz1 - 0.16], [cx1 - 0.1, top + 1.75, cz1 - 0.02], MachineLook.Base));
        p.Add(Box([cx0 + 0.16, top + 1.04, cz1 - 0.172], [cx1 - 0.16, top + 1.68, cz1 - 0.158], ScreenGlow, detail: true, shape: Kw(("glow", true), ("paintable", false))));
        p.Add(MachineLook.D([cx0 + 0.13, top + 1.01, cz1 - 0.166], [cx1 - 0.13, top + 1.71, cz1 - 0.16], Screen));
        p.Add(Box([(cx0 + cx1) / 2 - 0.08, top + 1.746, cz1 - 0.12], [(cx0 + cx1) / 2 + 0.08, top + 1.84, cz1 - 0.04], Lamp, detail: true, shape: Kw(("glow", true), ("paintable", false))));
        // Keys on the desk top: three accent keys and the red stop.
        for (var k = 0; k < 4; k++)
        {
            var kx = cx0 + 0.3 + k * 0.32;
            p.Add(MachineLook.D([kx, top + 0.972, cz0 + 0.08], [kx + 0.2, top + 1.0, cz0 + 0.22], k == 3 ? MachineLook.Stop : MachineLook.Accent));
        }
        BlockSockets(p, n, 1, n, faces: "y", skip: ["+y"], step: 2);
        p.Stats(2400, 4000, 24, seconds: 6.0);
        p.Set(("shipDock", Kw(("pad", Py.L(Py.Round(mx, 3), Py.Round(top, 3), Py.Round(mz, 3))), ("range", Range))));
        return p;
    }

    /// <summary>
    /// The Ship Designer Console (Sean, 2026-11-28): a desk whose use key opens the Ship Designer over the match on the player's own design
    /// (the one the main menu's designer keeps, shipdesign.json), so a design can be drawn, kept in My designs and spawned in Creative without
    /// leaving the world (Program.SandboxDock.cs). It edits no ship; a ship already built is edited at a Ship Docking Station. The look is the
    /// Line Console's desk (look.md "Machine look") with a wide raked screen glowing the designer's blue and a lamp over it.
    /// </summary>
    private static Part DesignerConsole()
    {
        var p = new Part("Ship Designer Console", Small, "Launch and landing",
            "A desk with the Ship Designer on its screen. The use key opens your own design: draw it, keep it in My designs and spawn it from the parts menu in Creative.",
            role: "frame", tool: "welder", color: "#3a6f9a", group: "Medium");
        p.Add(Box([-0.45, 0, -0.25], [0.45, 1.0, 0.25])); // the desk
        p.Add(Box([-0.43, 0.99, -0.24], [0.43, 1.62, -0.1])); // the screen's housing, standing on the desk's back
        MachineLook.Skirt(p, -0.45, 0.45, -0.25, 0.25, 0, 0.1, 0.012);
        p.Add(MachineLook.D([-0.3, 0.1, 0.25], [0.3, 0.82, 0.264], MachineLook.Base)); // the knee recess
        p.Add(MachineLook.D([-0.3, 0.1, 0.262], [0.3, 0.13, 0.36], MachineLook.Base, "tread plate")); // a foot rest
        p.Add(MachineLook.D([-0.47, 0.985, -0.04], [0.47, 1.03, 0.3], MachineLook.Steel, "steel")); // the work top, overhanging the front
        p.Add(MachineLook.D([-0.47, 0.94, 0.286], [0.47, 0.985, 0.3], MachineLook.Base)); // its front lip
        for (var k = 0; k < 3; k++)
            p.Add(MachineLook.D([-0.26 + k * 0.18, 1.03, 0.1], [-0.12 + k * 0.18, 1.05, 0.19], MachineLook.Accent)); // keys
        // The screen: a dark bezel on the housing's face and the lit panel proud of it, in the designer's blue.
        p.Add(MachineLook.D([-0.415, 1.02, -0.103], [0.415, 1.6, -0.097], Screen));
        p.Add(Box([-0.39, 1.045, -0.099], [0.39, 1.575, -0.09], ScreenGlow, detail: true, shape: Kw(("glow", true), ("paintable", false))));
        p.Add(MachineLook.D([-0.47, 1.0, -0.26], [-0.43, 1.66, -0.04], MachineLook.Base)); // the screen's cheeks and hood
        p.Add(MachineLook.D([0.43, 1.0, -0.26], [0.47, 1.66, -0.04], MachineLook.Base));
        p.Add(MachineLook.D([-0.47, 1.62, -0.26], [0.47, 1.67, 0.0], MachineLook.Base));
        p.Add(MachineLook.D([-0.43, 1.0, -0.262], [0.43, 1.62, -0.24], MachineLook.Base)); // its back
        p.Add(Box([-0.07, 1.666, -0.2], [0.07, 1.74, -0.08], Lamp, detail: true, shape: Kw(("glow", true), ("paintable", false)))); // a lamp on the hood
        p.Add(MachineLook.D([0.22, 0.1, -0.275], [0.4, 0.98, -0.25], MachineLook.Base)); // a cable trunk down the back, clear of the socket
        p.Sock("bottom", [0, 0, 0], "-y");
        p.Sock("back", [0, 0.75, -0.25], "-z");
        p.Stats(40, 120, 2, 3.0);
        p.Set(("shipDesigner", true));
        return p;
    }

    /// <summary>
    /// The Weapon Designer Console (weapon assemblies, sheet 11; Sean 2026-11-29: the Weapon Designer is its own screen on its own console):
    /// the Ship Designer Console's desk with the screen in a gunmetal amber, whose use key opens the Weapon Designer over the match
    /// (Program.SandboxWeaponDesigner.cs): a turret drawn from a few choices, checked, kept in the player's weapon designs and sent to a
    /// Building Station to build. Same desk, same sockets, same stats; its own flag.
    /// </summary>
    private static Part WeaponConsole() => DesignDesk("Weapon Designer Console",
        "A desk with the Weapon Designer on its screen. The use key opens it: pick a turret's size, gun and works, read its numbers and checks, keep it in your weapon designs and send it to the nearest Building Station to build.",
        "#5a5248", "Weapons", WeaponGlow, "weaponDesigner");

    /// <summary>
    /// The Reactor Designer Console (Sean 2026-12-02: the Reactor Designer is its own screen; the "Modular Ship Reactors" page): the same
    /// desk with the screen in a coolant teal, whose use key opens the Reactor Designer over the match (Program.SandboxReactorDesigner.cs):
    /// a reactor stack drawn from the kit's pieces, its three sums and heat read as it grows, kept in the player's blueprints and sent to a
    /// Building Station to build.
    /// </summary>
    private static Part ReactorConsole() => DesignDesk("Reactor Designer Console",
        "A desk with the Reactor Designer on its screen. The use key opens it: drag a reactor stack together from the kit's pieces, read what it makes, turns and carries and the heat it sheds, keep it in your blueprints and send it to the nearest Building Station to build.",
        "#4a5654", "Ship", ReactorGlow, "reactorDesigner");

    /// <summary>A designer's desk (the Ship Designer Console's): its own name, colour, screen glow and the flag its use key reads.</summary>
    private static Part DesignDesk(string name, string desc, string color, string group, string glow, string flag)
    {
        var p = new Part(name, Small, "Workbenches", desc, role: "frame", tool: "welder", color: color, group: group);
        p.Add(Box([-0.45, 0, -0.25], [0.45, 1.0, 0.25])); // the desk
        p.Add(Box([-0.43, 0.99, -0.24], [0.43, 1.62, -0.1])); // the screen's housing, standing on the desk's back
        MachineLook.Skirt(p, -0.45, 0.45, -0.25, 0.25, 0, 0.1, 0.012);
        p.Add(MachineLook.D([-0.3, 0.1, 0.25], [0.3, 0.82, 0.264], MachineLook.Base)); // the knee recess
        p.Add(MachineLook.D([-0.3, 0.1, 0.262], [0.3, 0.13, 0.36], MachineLook.Base, "tread plate")); // a foot rest
        p.Add(MachineLook.D([-0.47, 0.985, -0.04], [0.47, 1.03, 0.3], MachineLook.Steel, "steel")); // the work top, overhanging the front
        p.Add(MachineLook.D([-0.47, 0.94, 0.286], [0.47, 0.985, 0.3], MachineLook.Base)); // its front lip
        for (var k = 0; k < 3; k++)
            p.Add(MachineLook.D([-0.26 + k * 0.18, 1.03, 0.1], [-0.12 + k * 0.18, 1.05, 0.19], k == 2 ? MachineLook.Stop : MachineLook.Accent)); // keys, the last the red fire test
        // The screen: a dark bezel on the housing's face and the lit panel proud of it, in a gun sight's amber.
        p.Add(MachineLook.D([-0.415, 1.02, -0.103], [0.415, 1.6, -0.097], Screen));
        p.Add(Box([-0.39, 1.045, -0.099], [0.39, 1.575, -0.09], glow, detail: true, shape: Kw(("glow", true), ("paintable", false))));
        p.Add(MachineLook.D([-0.47, 1.0, -0.26], [-0.43, 1.66, -0.04], MachineLook.Base)); // the screen's cheeks and hood
        p.Add(MachineLook.D([0.43, 1.0, -0.26], [0.47, 1.66, -0.04], MachineLook.Base));
        p.Add(MachineLook.D([-0.47, 1.62, -0.26], [0.47, 1.67, 0.0], MachineLook.Base));
        p.Add(MachineLook.D([-0.43, 1.0, -0.262], [0.43, 1.62, -0.24], MachineLook.Base)); // its back
        p.Add(Box([-0.07, 1.666, -0.2], [0.07, 1.74, -0.08], Lamp, detail: true, shape: Kw(("glow", true), ("paintable", false)))); // a lamp on the hood
        p.Add(MachineLook.D([0.22, 0.1, -0.275], [0.4, 0.98, -0.25], MachineLook.Base)); // a cable trunk down the back, clear of the socket
        p.Sock("bottom", [0, 0, 0], "-y");
        p.Sock("back", [0, 0.75, -0.25], "-z");
        p.Stats(40, 120, 2, 3.0);
        p.Set((flag, true));
        return p;
    }

    public void Make(PartOutput o) => WriteParts(o, Out, [("", Station()), ("", DesignerConsole()), ("", WeaponConsole()), ("", ReactorConsole())]);
}
