using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The mine's supports and lights (mining brief K2, Sean 2026-12-02; design page "Light"): Constructs/Parts/Mine. Sean's roof rule is depth
/// only, so a support holds nothing up: Arch Sets and Mine Props are looks and lamp carriers. Power runs along them as along any frame (the frame
/// is the circuit), so a supported tunnel lights itself as it is built: a Mine Lamp on an arch's lamp socket lights from the circuit with no
/// wire. Each is a loose part pressed at any size from an extrusion (PressParts.Mine.cs) and placeable in the Ship Designer as a catalogue
/// part piece. No rig generator.
///   Arch Set    a steel horseshoe arch for a 6 m tunnel (5.6 m wide, 5 m high; the tunnel runs along x), two legs on foot plates and a
///               crown bolted to them; a lamp socket under the crown, strut sockets on its faces to the next set. Pressed at any size on the
///               Beam die, grown alike by its width.
///   Mine Prop   a steel post with a screw head, 3 m: stands between floor and roof; a lamp socket near its head. Stretched on the Shaft die.
///   Mine Lamp   a caged lamp, lit from the circuit (a mains lamp), a wide cone down; fits an arch's or a Mine Prop's lamp socket. Housing die.
///   Cap Lamp    a lamp on a head band and its battery: carried in the backpack it is worn ("wear": caplamp), and the character's light
///               key lights it (GameSandboxFlashlight.cs). In Survival the only light a player has on foot. Housing die.
/// </summary>
public sealed class MineParts : IPartGenerator
{
    public string Name => "mine_parts";

    /// <summary>Every piece: pressed only, no Assembling rows.</summary>
    internal static readonly HashSet<string> Pieces = new(["Arch Set", "Mine Prop", "Mine Lamp", "Cap Lamp"], StringComparer.Ordinal);

    private const string Out = "Constructs/Parts/Mine";
    private const string Section = "Mining";
    private const string Group = "Production";
    private const string Body = "#3f4246"; // (black-painted steel, as mine steel is; it takes paint)
    private const string Dark = "#26282b";
    private const string Bolt = "#8a8f98";
    private const string Hazard = "#d9b23a";
    private const string Lens = "#fff3b0"; // (the glass: lit while the lamp is)

    // ---- Arch Set: 0.3 x 5 x 5.6 m, the tunnel along x, the floor's middle at the origin ------------------------------------------

    internal const double ArchR = 2.8, ArchFlange = 0.2, ArchLeg = 2.2, ArchHalfT = 0.1;

    private static PyDict? L(double[] mn, double[] mx, string color, string? finish = null, bool paintable = false, PyDict? shape = null) =>
        MachineLook.D(mn, mx, color, finish, paintable, shape);

    /// <summary>
    /// A ring sector about the x axis through (0, <paramref name="yc"/>, 0), from radius <paramref name="r0"/> to <paramref name="r1"/>, centred
    /// on <paramref name="deg"/> (0 = +y, 90 = +z), <paramref name="span"/> degrees wide, <paramref name="x0"/> to <paramref name="x1"/> across
    /// (the game's "arc" shape, as BucketWheelParts.Sector, lifted).
    /// </summary>
    private static PyDict? Arc(double r0, double r1, double deg, double span, double x0, double x1, double yc, string color, bool paintable = false)
    {
        double ylo = double.MaxValue, yhi = double.MinValue, zlo = double.MaxValue, zhi = double.MinValue;
        for (var i = 0; i <= 64; i++)
        {
            var a = (deg - span / 2 + span * i / 64) * Math.PI / 180;
            foreach (var r in new[] { r0, r1 })
            {
                double y = r * Math.Cos(a), z = r * Math.Sin(a);
                (ylo, yhi, zlo, zhi) = (Math.Min(ylo, y), Math.Max(yhi, y), Math.Min(zlo, z), Math.Max(zhi, z));
            }
        }
        var shape = Kw(("shape", "arc"), ("angle", R(span)), ("dir", R(((deg + 180) % 360 + 360) % 360)), ("inner", R(r0 / r1)), ("segments", Math.Clamp((int)Math.Ceiling(span / 10), 3, 24)));
        return L([x0, yc + ylo, zlo], [x1, yc + yhi, zhi], color, paintable: paintable, shape: shape);
    }

    private static Part ArchSet()
    {
        var c = Medium;
        var p = new Part("Arch Set", c, Section, "A steel arch for a tunnel 5.6 m wide and 5 m high (the tunnel along its x): two legs on foot plates and a crown bolted over them. It holds no roof up (the ground's own 6 m rule does); it carries a Mine Lamp on the socket under its crown, and the power circuit runs along it, so weld sets in a row and a tunnel lights itself as it goes. Pressed at any width on the Beam die.",
            role: "frame", color: Body, group: Group);
        const double r = ArchR, r0 = ArchR - ArchFlange, t = ArchHalfT;
        var top = ArchLeg + r;
        // The legs (solid): an I-section, its web and flanges, standing on foot plates.
        foreach (var s in new[] { -1, 1 })
        {
            double zo = s * r, zi = s * r0;
            double z0 = Math.Min(zo, zi), z1 = Math.Max(zo, zi);
            p.Add(Box([-t, 0.05, z0], [t, ArchLeg, z1], Body));
            p.Add(L([-t - 0.012, 0.06, z0 + 0.04], [t + 0.012, ArchLeg - 0.02, z1 - 0.04], Dark)); // (the web between its flanges, set in)
            p.Add(Box([-0.15, 0, s < 0 ? -r : r0 - 0.15], [0.15, 0.05, s < 0 ? -r0 + 0.15 : r], Dark)); // the foot plate (solid: the feet's sockets)
            foreach (var bx in new[] { -0.1, 0.1 })
                p.Add(L([bx - 0.02, 0.05, (z0 + z1) / 2 - 0.02 + s * 0.13], [bx + 0.02, 0.08, (z0 + z1) / 2 + 0.02 + s * 0.13], Bolt)); // its two anchor bolts
            // A hazard band at shoulder height (a leg in a dark tunnel is seen by a lamp), and the fishplate where the crown meets the leg.
            p.Add(L([-t - 0.006, 1.4, z0 + 0.006], [t + 0.006, 1.6, z1 - 0.006], Hazard, paintable: true));
            p.Add(L([-0.13, ArchLeg - 0.18, z0 + 0.01], [0.13, ArchLeg + 0.18, z1 - 0.01], Dark));
            foreach (var (by, bx) in new[] { (-0.1, -0.13), (0.1, -0.13), (-0.1, 0.13), (0.1, 0.13) })
                p.Add(L([bx - 0.012, ArchLeg + by - 0.02, (z0 + z1) / 2 - 0.02], [bx + 0.012, ArchLeg + by + 0.02, (z0 + z1) / 2 + 0.02], Bolt));
            // Strut stubs on both faces, where the spacers to the next set bolt on.
            foreach (var sx in new[] { -1, 1 })
                p.Add(L([sx < 0 ? -0.15 : t, 1.15, (z0 + z1) / 2 - 0.05], [sx < 0 ? -t : 0.15, 1.25, (z0 + z1) / 2 + 0.05], Dark));
        }
        // The crown: a half ring over the legs, its inner flange darker; solid blocks along it for collision and the sockets behind.
        p.Add(Arc(r0, r, 0, 180, -t, t, ArchLeg, Body, paintable: true));
        p.Add(Arc(r0 - 0.06, r0 + 0.02, 0, 176, -t + 0.03, t - 0.03, ArchLeg, Dark));
        foreach (var deg in new[] { -67.5, -22.5, 22.5, 67.5 })
        {
            var a = deg * Math.PI / 180;
            double y = ArchLeg + (r0 + r) / 2 * Math.Cos(a), z = (r0 + r) / 2 * Math.Sin(a);
            p.Add(Box([-t + 0.02, y - 0.25, z - 0.25], [t - 0.02, y + 0.25, z + 0.25], hidden: true));
        }
        p.Add(Box([-t + 0.02, top - ArchFlange, -0.3], [t - 0.02, top, 0.3], hidden: true)); // (the crown's top: its +y socket)
        // The lamp bracket under the crown's middle, and the strut stubs at the crown.
        p.Add(Box([-0.08, top - ArchFlange - 0.06, -0.08], [0.08, top - ArchFlange + 0.01, 0.08], Dark)); // (solid: the lamp socket under it)
        foreach (var sx in new[] { -1, 1 })
            p.Add(L([sx < 0 ? -0.15 : t, top - 0.15, -0.05], [sx < 0 ? -t : 0.15, top - 0.05, 0.05], Dark));
        foreach (var s in new[] { -1, 1 })
            p.Sock(s < 0 ? "-y.0" : "-y.1", [0, 0, s * (r - ArchFlange / 2)], "-y");
        foreach (var s in new[] { -1, 1 })
        {
            var z = s * (r - ArchFlange / 2);
            p.Sock((s < 0 ? "+x.0" : "+x.1"), [0.15, 1.2, z], "+x");
            p.Sock((s < 0 ? "-x.0" : "-x.1"), [-0.15, 1.2, z], "-x");
            p.Sock(s < 0 ? "-z" : "+z", [0, 1.2, s * r], s < 0 ? "-z" : "+z");
        }
        p.Sock("+x.top", [0.15, top - 0.1, 0], "+x");
        p.Sock("-x.top", [-0.15, top - 0.1, 0], "-x");
        p.Sock("+y", [0, top, 0], "+y");
        p.Sock("lamp", [0, top - ArchFlange - 0.06, 0], "-y", cls: Small);
        p.Stats(420, 1400, 10, 6.0);
        p.Set(("collider", "boxes"));
        return p;
    }

    // ---- Mine Prop: 0.3 x 3 x 0.3 m, a post from the floor (y 0) to the roof (y 3) --------------------------------------------------

    internal const double PropH = 3.0;

    private static Part MineProp()
    {
        var p = new Part("Mine Prop", Small, Section, "A steel post with a screw head, set between floor and roof (3 m). It holds nothing up (the ground's own 6 m rule does); a Mine Lamp fits the socket near its head, and the power circuit runs along it. Pressed at any length on the Shaft die.",
            role: "frame", color: Body, group: Group);
        const double h = PropH;
        // The post (solid) and its round tube over it.
        p.Add(Box([-0.08, 0.04, -0.08], [0.08, h - 0.04, 0.08], hidden: true));
        p.Add(L([-0.08, 0.04, -0.08], [0.08, h * 0.62, 0.08], Body, paintable: true, shape: Kw(("shape", "cylinder"), ("segments", 12), ("front", "+y"))));
        p.Add(L([-0.06, h * 0.62, -0.06], [0.06, h - 0.1, 0.06], Bolt, shape: Kw(("shape", "cylinder"), ("segments", 12), ("front", "+y")))); // (the screw: the inner tube run out)
        p.Add(L([-0.1, h * 0.62 - 0.06, -0.1], [0.1, h * 0.62 + 0.04, 0.1], Hazard, paintable: true, shape: Kw(("shape", "cylinder"), ("segments", 12), ("front", "+y")))); // the screw collar
        p.Add(L([-0.11, h * 0.62 - 0.02, -0.012], [0.11 + 0.035, h * 0.62, 0.012], Dark)); // its tommy bar
        // Foot and head plates.
        p.Add(Box([-0.15, 0, -0.15], [0.15, 0.04, 0.15], Dark)); // (solid: the end sockets)
        p.Add(Box([-0.15, h - 0.04, -0.15], [0.15, h, 0.15], Dark));
        p.Add(L([-0.08, h - 0.1, -0.08], [0.08, h - 0.04, 0.08], Dark));
        // The lamp hook near the head.
        p.Add(L([-0.04, h - 0.45, 0.06], [0.04, h - 0.35, 0.15], Dark));
        p.Sock("-y", [0, 0, 0], "-y");
        p.Sock("+y", [0, h, 0], "+y");
        p.Sock("lamp", [0, h - 0.4, 0.15], "+z");
        foreach (var (n, at, d) in new[] { ("+x", new[] { 0.08, 1.0, 0 }, "+x"), ("-x", new[] { -0.08, 1.0, 0 }, "-x"), ("-z", new[] { 0, 1.0, -0.08 }, "-z") })
            p.Sock(n, at, d);
        p.Stats(70, 400, 4, 2.0);
        return p;
    }

    // ---- Mine Lamp: 0.3 x 0.2 x 0.3 m, hung from its +y socket, a wide cone down ------------------------------------------------

    private static Part MineLamp()
    {
        var p = new Part("Mine Lamp", Small, Section, "A caged lamp for a tunnel: it lights while the power circuit reaches it and has charge (no wire needed; a wire into it switches it), a wide cone down 16 m. Fits an Arch Set's or a Mine Prop's lamp socket. Pressed on the Housing die.",
            role: "logic", tool: "wrench", color: Dark, group: Group);
        p.Add(Box([-0.08, -0.03, -0.08], [0.08, 0, 0.08], Dark)); // the mounting plate (solid)
        p.Add(L([-0.12, -0.15, -0.12], [0.12, -0.03, 0.12], Body, paintable: true, shape: Kw(("shape", "cylinder"), ("segments", 14), ("front", "-y")))); // the housing
        p.Add(L([-0.1, -0.17, -0.1], [0.1, -0.15, 0.1], Lens, shape: Kw(("shape", "cylinder"), ("segments", 14), ("front", "-y")))); // the glass
        // The guard: four bars under the glass and a ring.
        foreach (var (x0, z0, x1, z1) in new[] { (-0.15, -0.012, 0.15, 0.012), (-0.012, -0.15, 0.012, 0.15) })
            p.Add(L([x0, -0.2, z0], [x1, -0.185, z1], Bolt));
        foreach (var (sx, sz) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
        {
            double x = sx * 0.14, z = sz * 0.14;
            p.Add(L([x - 0.01, -0.2, z - 0.01], [x + 0.01, -0.06, z + 0.01], Bolt));
        }
        p.Sock("+y", [0, 0, 0], "+y");
        p.Stats(6, 40, 1, 1.0);
        p.D["light"] = new PyDict { ["range"] = 16, ["strength"] = 1.1, ["cone"] = 75, ["dir"] = Py.L(0, -1, 0), ["at"] = Py.L(0, -0.2, 0) };
        p.Set(("logic", new PyDict { ["kind"] = "lamp", ["mains"] = true }), ("power", 40), ("config", Py.L(
            new PyDict { ["key"] = "colour", ["type"] = "colour", ["label"] = "Colour", ["group"] = "Light", ["default"] = "#ffe7b0", ["tooltip"] = "The colour it glows when lit." },
            new PyDict { ["key"] = "brightness", ["label"] = "Brightness", ["group"] = "Light", ["unit"] = "%", ["min"] = 10, ["max"] = 200, ["step"] = 1, ["default"] = 100, ["tooltip"] = "How bright it glows." },
            new PyDict { ["key"] = "blink", ["label"] = "Blink", ["group"] = "Light", ["unit"] = "Hz", ["min"] = 0, ["max"] = 10, ["step"] = 0.1, ["default"] = 0, ["tooltip"] = "Flashes this many times a second while lit (0: steady)." })));
        return p;
    }

    // ---- Cap Lamp: 0.2 x 0.15 x 0.2 m, a head band, its lamp at +z and its battery at -z -----------------------------------------

    private static Part CapLamp()
    {
        var p = new Part("Cap Lamp", Small, Section, "A lamp on a head band with its battery: carry one in your backpack and the light key (L) lights it, a weak wide beam from your head that needs no hand. In Survival it is the only light you have on foot. Pressed on the Housing die.",
            role: "panel", tool: "wrench", color: Dark, group: Group);
        p.Add(Box([-0.06, 0, -0.1], [0.06, 0.08, -0.05], Dark)); // the battery (solid)
        p.Add(L([-0.1, 0.06, -0.1], [0.1, 0.085, 0.1], Body, shape: Kw(("shape", "tube"), ("segments", 16), ("front", "+y"), ("inner", 0.85)))); // the band
        p.Add(L([-0.045, 0.06, 0.04], [0.045, 0.15, 0.087], Body, paintable: true, shape: Kw(("shape", "cylinder"), ("segments", 12), ("front", "+z")))); // the lamp head
        p.Add(L([-0.035, 0.07, 0.087], [0.035, 0.14, 0.1], Lens, shape: Kw(("shape", "cylinder"), ("segments", 12), ("front", "+z")))); // its glass
        p.Add(L([-0.01, 0.04, -0.05], [0.01, 0.06, 0.05], Dark)); // the cord along the band
        p.Sock("bottom", [0, 0, -0.075], "-y");
        p.Stats(1.2, 30, 1, 1.0);
        p.Set(("wear", "caplamp"));
        return p;
    }

    public void Make(PartOutput o) => WriteParts(o, Out, [("", ArchSet()), ("", MineProp()), ("", MineLamp()), ("", CapLamp())]);
}
