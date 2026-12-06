using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>A casemate's geometry (m, deg, kg): its guns, the collar's inner half side, the pivot over the cradle's base, the cradle's leaf socket and the yoke's post, the ball's radius, the lip over the pivot, the swing either way, the guns' pitch (two in one ball), and the joints' numbers.</summary>
public readonly record struct CasemateGeom(int N, double CollarIn, double PivotH, double Sock, double Post, double BallR, double LipOver, int Swing, double Pitch, double CradleKg, double CradleHp, double YokeKg, double YokeHp, double Power, int Speed, int Torque, double BallH = 0); // (BallH: a ball made to its gun, so tall and its top proud of the lip, brief G1 look check; 0: the catalogue's)

/// <summary>
/// Fixed gun mounts (weapon assemblies sheet 08 and 11, the Weapon Designer's fixed mounts, 2026-12-01): the casemate's ball mount. A
/// casemate is a gun on a square Module Plug, pointing straight out of the plug's face (the socket's normal), in an armoured collar that
/// stands as high as the socket's well is deep, so on a Module Socket in Well style only the ball and the barrel show at the hull. Its
/// ball swings the gun up to <see cref="Swing"/> deg either way on two motor joints, one part each:
/// <list type="bullet">
/// <item>the <b>Casemate Cradle S/M</b>: the collar (four armoured walls on a base plate, a sloped lip round the top) and a post in its
/// middle, its leaf pitching about x through the ball's middle (the pins and their bearing caps on the collar's walls);</item>
/// <item>the <b>Casemate Yoke S/M</b>: on the cradle's leaf, its own leaf yawing about z through the same point, the armoured ball and
/// the barrel's sleeve on it; a gun goes on its "breech" by the gun's back, its barrel up through the ball and out of the collar.</item>
/// </list>
/// The two joints share one pivot, so the gun turns about the ball's middle. S goes on a 2x2 plug (an Autocannon, an AA Gun or a
/// Mounted MG), M on a 3x3 (a Cannon). Pressed from Bracket blanks at their catalogue sizes (PressParts.ToPress.cs LatePatterns). The
/// Weapon Designer writes the casemate modules from them (WeaponDesign.cs).
/// </summary>
public sealed partial class FixedMountParts : IPartGenerator
{
    public string Name => "fixed_mount";

    public const string Out = "Constructs/Parts/FixedMounts";
    private const string Section = ShipWorksParts.Section, Group = ShipWorksParts.Group;

    /// <summary>How far the ball swings the gun either way (deg), about each axis.</summary>
    public const int Swing = 15;

    private static readonly string[] SizeName = ["S", "M"];

    /// <summary>The collar's inner half side, the pivot's height over the base, the cradle's leaf socket height and the yoke's post (the breech's height over the cradle's socket).</summary>
    public static readonly double[] CollarIn = [0.45, 0.62], PivotH = [0.75, 1.0], CradleSock = [0.12, 0.15], YokePost = [0.06, 0.06];
    /// <summary>The ball's radius (the hole through it takes the gun), the lip's height over the pivot (the collar's top), the walls' thickness.</summary>
    public static readonly double[] BallR = [0.32, 0.45], LipOver = [0.25, 0.25]; // (the collar 1 and 1.25 m tall: whole steps of a socket's depth, so a Well cut to it sets the lip at the hull)
    private const double Wall = 0.06, BasePlate = 0.04, BallIn = 0.74;
    private static readonly double[] CradleMass = [180, 420], CradleHealth = [1400, 2800], YokeMass = [70, 160], YokeHealth = [700, 1400], Power = [8, 16];
    private static readonly int[] Speed = [30, 22], Torque = [4000, 9000];
    private const string BallTone = "#3d4741"; // (the ball and its sleeve: a dark armour green no fixed box of the yoke uses)
    private const string LeafSteel = "#d6dbdf"; // (the pins: as the Gun Trunnion's, a colour no fixed box of the cradle uses)

    /// <summary>How tall the collar stands over the plug's face: the Well depth a casemate's socket wants, so the lip meets the hull.</summary>
    public static double CollarH(int s) => PivotH[s] + LipOver[s];

    private static double[] P(double x, double y, double z) => [x, y, z];

    private static void Solid(Part p, double x0, double y0, double z0, double x1, double y1, double z1, string color, string finish, bool paintable = false)
    {
        var b = Box(P(Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1)), P(Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1)), color, shape: Kw(("finish", finish)))!;
        if (!paintable)
            b["paintable"] = false;
        p.Add(b);
    }

    private static List<object?> Limits(int speed, int torque, int swing = Swing) => Py.L(
        Kw(("key", "min"), ("label", "Lowest angle"), ("group", "Limits"), ("unit", "deg"), ("min", (double)-swing), ("max", (double)swing), ("step", 1), ("tooltip", "The far end a signal of -1 turns it to.")),
        Kw(("key", "max"), ("label", "Highest angle"), ("group", "Limits"), ("unit", "deg"), ("min", (double)-swing), ("max", (double)swing), ("step", 1), ("tooltip", "The far end a signal of 1 turns it to.")),
        Kw(("key", "speed"), ("label", "Speed"), ("group", "Motor"), ("unit", "deg/s"), ("min", 0.0), ("max", (double)2 * speed), ("step", 1), ("tooltip", $"How fast it turns: rated {speed} deg/s (0%), from stopped (-100%) to {2 * speed} deg/s (+100%).")),
        Kw(("key", "strength"), ("label", "Torque"), ("group", "Motor"), ("unit", "N m"), ("min", torque / 10.0), ("max", (double)torque), ("step", 50), ("tooltip", $"What it holds, up to {torque} N m.")));

    /// <summary>
    /// The Casemate Cradle: the armoured collar (Neon's styling: armour green plating on a dark plinth, a sloped lip, bolted, striped at
    /// the lip's corners, a ready pip) and the post its leaf socket stands on; its leaf pitches about x through the ball's middle and
    /// carries the trunnion pins, so the Casemate Yoke on it pitches with them.
    /// </summary>
    private static Part Cradle(int s) => Cradle($"Casemate Cradle {SizeName[s]}", Catalogue(s),
        $"stand it on a Module Plug {(s == 0 ? "2x2" : "3x3")}'s middle and put a Casemate Yoke {SizeName[s]} on its leaf");

    /// <summary>A catalogue size's numbers as a casemate's geometry.</summary>
    private static CasemateGeom Catalogue(int s) => new(1, CollarIn[s], PivotH[s], CradleSock[s], YokePost[s], BallR[s], LipOver[s], Swing, 0, CradleMass[s], CradleHealth[s], YokeMass[s], YokeHealth[s], Power[s], Speed[s], Torque[s]);

    /// <summary>A casemate's collar and pitch joint of any geometry (the catalogue sizes', or one made to its gun: the Weapon Designer, brief G1).</summary>
    public static Part Cradle(string name, in CasemateGeom g, string where)
    {
        var (ci, hp, a, h) = (g.CollarIn, g.PivotH, g.Sock, g.PivotH + g.LipOver);
        var co = ci + Wall;
        var lipIn = g.BallR + 0.035; // (the lip's inner edge clears the ball)
        var p = new Part(name, Small, Section,
            $"A casemate's armoured collar, {2 * co:0.##} m square and {h:0.##} m tall, and its ball's pitch joint: {where}. It tips the gun up to {g.Swing} deg either way, rated {g.Torque} N m. Fit the module to a socket in Well style {h:0.##} m deep, so its lip meets the hull. Signal 1: up, -1: down, 0: level. A generic ship fitting: it fits any ship.",
            role: "joint", tool: "wrench", material: "steel", color: WeaponLook.Frame, group: Group);
        // (the fixed side: the base plate, the post, the four walls and the lip)
        Solid(p, -co - 0.04, 0, -co - 0.04, co + 0.04, BasePlate, co + 0.04, WeaponLook.Frame, "dirty steel");
        Solid(p, -0.08, BasePlate, -0.08, 0.08, a, 0.08, WeaponLook.Frame, "dirty steel");
        foreach (var sx in new[] { -1, 1 })
        {
            Solid(p, sx * ci, BasePlate, -co, sx * co, h - 0.06, co, WeaponLook.Armour, "painted plating", paintable: true); // (a side wall, x)
            Solid(p, -ci + 0.003, BasePlate, sx * ci, ci - 0.003, h - 0.06, sx * co, WeaponLook.Armour, "painted plating", paintable: true); // (a front or back wall, z: 3 mm inside the side walls' faces)
        }
        // (the lip: four plates round the top, out to the walls' outer faces and in to clear the ball)
        foreach (var sx in new[] { -1, 1 })
        {
            Solid(p, sx * lipIn, h - 0.06, -co - 0.01, sx * (co + 0.01), h, co + 0.01, WeaponLook.ArmourTrim, "worn paint", paintable: true);
            Solid(p, -lipIn + 0.004, h - 0.06, sx * lipIn, lipIn - 0.004, h - 0.004, sx * (co + 0.006), WeaponLook.ArmourTrim, "worn paint", paintable: true);
        }
        foreach (var sx in new[] { -1, 1 })
            foreach (var sz in new[] { -1, 1 })
            {
                // (striped corners on the lip, bolts down its sides)
                var (xa, xb, za, zb) = (sx * (co - 0.16), sx * (co - 0.02), sz * (co - 0.16), sz * (co - 0.02));
                WeaponLook.HazardStripes(p, P(Math.Min(xa, xb), h, Math.Min(za, zb)), P(Math.Max(xa, xb), h + 0.012, Math.Max(za, zb)), 0, 0.04);
            }
        foreach (var sx in new[] { -1, 1 })
            WeaponLook.BoltRow(p, P(sx * (co + 0.01), h - 0.03, -co + 0.08), P(sx * (co + 0.01), h - 0.03, co - 0.08), 0, sx, pitch: 0.2);
        // (the plinth's bolts and a ready pip on the front wall)
        foreach (var sz in new[] { -1, 1 })
            WeaponLook.BoltRow(p, P(-co + 0.06, BasePlate, sz * (co + 0.02)), P(co - 0.06, BasePlate, sz * (co + 0.02)), 1, 1, pitch: 0.24, boltRadius: 0.014, height: 0.016);
        WeaponLook.StatusPip(p, P(co - 0.12, h - 0.2, -co), 2, -1, WeaponLook.PipReady, 0.03);
        // (the bearing caps on the side walls' outer faces, on the pitch axis)
        foreach (var sx in new[] { -1, 1 })
        {
            WeaponLook.Cyl(p, 0, P(0, hp, 0), 0.09, sx * (co - 0.004), sx * (co + 0.035), WeaponLook.Bronze, "brass", segments: 16, sign: sx);
            WeaponLook.BoltRing(p, P(sx * (co + 0.035), hp, 0), 0, sx, 0.065, boltRadius: 0.012, height: 0.016, count: 6);
        }
        // (the moving side: the trunnion pins from the ball's sides through the walls)
        foreach (var sx in new[] { -1, 1 })
            WeaponLook.Cyl(p, 0, P(0, hp, 0), 0.05, sx * (g.BallR - 0.02), sx * (ci + 0.004), LeafSteel, "steel", segments: 12, sign: sx, side: "leaf");
        foreach (var b in p.Boxes)
            if (!b.Has("side"))
                b["side"] = "base";
        p.Sock("base", P(0, 0, 0), "-y");
        p.Sock("yoke", P(0, a, 0), "+y");
        p.Set(("power", g.Power),
            ("joint", Kw(("type", "motor"), ("axis", "+x"), ("pivot", Py.L(0, hp, 0)), ("min", -g.Swing), ("max", g.Swing), ("leaf", "yoke"), ("speed", g.Speed), ("strength", g.Torque), ("give", 20), ("overloadDamage", 0))),
            ("config", Limits(g.Speed, g.Torque, g.Swing)),
            ("collider", "boxes"));
        return p.Stats(g.CradleKg, g.CradleHp, 40);
    }

    /// <summary>
    /// The Casemate Yoke: on a Casemate Cradle's leaf, its leaf yawing about z through the cradle's pivot. The leaf carries the armoured
    /// ball (a thick ring the barrel passes through) and the sleeve over it; the gun stands on the "breech" by its back.
    /// </summary>
    private static Part Yoke(int s) => Yoke($"Casemate Yoke {SizeName[s]}", Catalogue(s), $"put it on a Casemate Cradle {SizeName[s]}'s leaf");

    /// <summary>A casemate's ball and yaw joint of any geometry; two guns stand on its two breeches (<see cref="CasemateGeom.Pitch"/> apart) in one ball.</summary>
    public static Part Yoke(string name, in CasemateGeom g, string where)
    {
        var (hp, b, r) = (g.PivotH - g.Sock, g.Post, g.BallR); // (hp: the pivot over the yoke's own base)
        var p = new Part(name, Small, Section,
            $"A casemate's ball and its yaw joint: {where} and stand the gun on its breech by the gun's back{(g.N > 1 ? " and the second gun on the first's right" : "")}, {(g.N > 1 ? "their barrels" : "its barrel")} up through the ball. It swings the gun{(g.N > 1 ? "s" : "")} up to {g.Swing} deg either way, rated {g.Torque} N m. Signal 1: right, -1: left, 0: straight. A generic ship fitting: it fits any ship.",
            role: "joint", tool: "wrench", material: "steel", color: WeaponLook.Frame, group: Group);
        if (g.N > 1) // (the posts the breeches stand on, on a bar across)
        {
            Solid(p, -g.Pitch / 2 - 0.07, 0, -0.07, g.Pitch / 2 + 0.07, Math.Min(0.04, b * 0.5), 0.07, WeaponLook.Frame, "dirty steel");
            foreach (var sx in new[] { -1, 1 })
                Solid(p, sx * g.Pitch / 2 - 0.06, Math.Min(0.04, b * 0.5) - 0.003, -0.06, sx * g.Pitch / 2 + 0.06, b, 0.06, WeaponLook.Frame, "dirty steel");
        }
        else
            Solid(p, -0.07, 0, -0.07, 0.07, b, 0.07, WeaponLook.Frame, "dirty steel"); // (the post the breech stands on)
        // (the fixed side's yaw pins, fore and aft of the ball on the pitch leaf)
        foreach (var sz in new[] { -1, 1 })
            WeaponLook.Cyl(p, 2, P(0, hp, 0), 0.045, sz * (r - 0.02), sz * (r + 0.03), WeaponLook.Gunmetal, "steel", segments: 12, sign: sz); // (gunmetal: the leaf's bolts are machined steel, and a base box shares no colour with the leaf)
        // (the moving side: the ball, its sleeve over it and a bolt ring on its top)
        if (g.BallH > 0)
        {
            // (a ball made to its gun, brief G1 look check: bands following a sphere of radius r round the pivot, up to where a band
            // would be narrower than the guns' hole; its top stands proud of the collar's lip, so the ball shows at the hull's face)
            double[] at = [-0.6, -0.3, 0, 0.22, 0.4, 0.52, 0.62];
            double Rad(double y) => r * Math.Sqrt(1 - y * y);
            for (var i = 0; i + 1 < at.Length; i++)
            {
                var below = at[i + 1] <= 0; // (under the middle a band widens upward: drawn from its top down, tapering)
                var (wide, narrow) = below ? (Rad(at[i + 1]), Rad(at[i])) : (Rad(at[i]), Rad(at[i + 1]));
                WeaponLook.Cyl(p, 1, P(0, 0, 0), wide, hp + at[i] * r - (i > 0 ? 0.004 : 0), hp + at[i + 1] * r, BallTone, "painted plating",
                    inner: Math.Min(0.97, BallIn * r / wide), taper: narrow / wide, segments: 20, sign: below ? -1 : 1, side: "leaf");
            }
            WeaponLook.BoltRing(p, P(0, hp + 0.62 * r, 0), 1, 1, r * 0.77, boltRadius: 0.013, height: 0.016, count: 10, side: "leaf");
        }
        else
        {
            var (lo, mid, top) = (hp - 0.14, hp + 0.1, hp + 0.17);
            WeaponLook.Cyl(p, 1, P(0, 0, 0), r, lo, mid, BallTone, "painted plating", inner: BallIn, segments: 20, side: "leaf");
            WeaponLook.Cyl(p, 1, P(0, 0, 0), r * 0.82, mid - 0.004, top, BallTone, "painted plating", inner: BallIn / 0.82 * 0.96, taper: 0.85, segments: 20, side: "leaf");
            WeaponLook.BoltRing(p, P(0, mid, 0), 1, 1, r * 0.87, boltRadius: 0.013, height: 0.016, count: 10, side: "leaf");
        }
        WeaponLook.Cyl(p, 1, P(0, 0, 0), r * 1.02, hp - 0.02, hp + 0.02, WeaponLook.Bronze, "brass", inner: 0.92, segments: 20, side: "leaf"); // (the brass race round the ball's middle)
        foreach (var bx in p.Boxes)
            if (!bx.Has("side"))
                bx["side"] = "base";
        p.Sock("base", P(0, 0, 0), "-y");
        // (a joint has one leaf socket: a pair's first gun stands on it, the second on the first's side as a turret's row, the other post under its back)
        p.Sock("breech", P(g.N > 1 ? -g.Pitch / 2 : 0, b, 0), "+y");
        p.Set(("power", g.Power),
            ("joint", Kw(("type", "motor"), ("axis", "+z"), ("pivot", Py.L(0, Py.Round(hp, 4), 0)), ("min", -g.Swing), ("max", g.Swing), ("leaf", "breech"), ("speed", g.Speed), ("strength", g.Torque), ("give", 20), ("overloadDamage", 0))),
            ("config", Limits(g.Speed, g.Torque, g.Swing)),
            ("collider", "boxes"));
        return p.Stats(g.YokeKg, g.YokeHp, 40);
    }

    public void Make(PartOutput o)
    {
        for (var s = 0; s < 2; s++)
        {
            // (the breech's swing about the pivot, plus a Cannon's half width, stays inside the collar)
            var reach = (PivotH[s] - CradleSock[s] - YokePost[s]) * Math.Sin(Swing * Math.PI / 180) + 0.25;
            if (reach > CollarIn[s] - 0.02)
                throw new InvalidOperationException($"Casemate {SizeName[s]}: a breech swinging {reach:0.00} m off the axis meets the collar ({CollarIn[s]} m)");
        }
        WriteParts(o, Out, [("", Cradle(0)), ("", Yoke(0)), ("", Cradle(1)), ("", Yoke(1))]);
    }
}
