using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>A turret pivot's numbers (Weapon Designer brief 1): millimetres and degrees, as its run-time key carries them (TurretPieces.cs).</summary>
public readonly record struct PivotSpec(int Kind, int N, int HalfMm, int HsMm, int KPm, int HpMm, int LeafZMm, int GunHMm, int Min, int Max, int ElevKg, int MantZ0Mm, int BallRMm);

/// <summary>A turret gunhouse's numbers (brief 1): its style, flags (1 sight, 2 hatch, 4 vents, 8 frontless: a ball mantlet's plate is its front), sizes in mm.</summary>
public readonly record struct HouseSpec(int Style, int Flags, int N, int KPm, int WiMm, int WallMm, int SlotMm, int RoofMm, int BackMm, int FrontMm, int SlotBackMm, int LowTopMm, int LowMm, int ZsMm);

/// <summary>A turret floor's numbers (brief 1): the trunk class its neck takes, the ring's radius, the deck's radius and the house socket's z (mm).</summary>
public readonly record struct FloorSpec(int Trunk, int RingRMm, int FloorRMm, int ZsMm);

/// <summary>A spacer between two guns side by side (brief 1): across, tall and deep (mm).</summary>
public readonly record struct SpacerSpec(int WMm, int HMm, int DMm);

public sealed partial class ShipWorksParts
{
    // ---- Brief 1: turret pieces sized from the gun (run-time parts: TurretPieces.cs makes them from their keys) -------------------

    private static double M(int mm) => mm / 1000.0;

    /// <summary>The pivot's motor numbers from its elevating mass: curves through the shipped S (one Autocannon, 140 kg: 5000 N m, 60 deg/s, 120 kg) and M.</summary>
    public static (double Torque, double Speed, double Mass, double Health, double Power) PivotMotor(in PivotSpec s)
    {
        var m = Math.Max(0.05, s.ElevKg / 140.0);
        var fork = s.Kind == 1;
        return (Math.Round(5000 * m * (fork ? 1.4 : 1) / 50) * 50, Math.Round(Math.Clamp(60 * Math.Pow(m, -0.415), 5, 120)),
            Math.Round(120 * Math.Pow(m, 1.115) * (fork ? 1.3 : s.Kind == 3 ? 0.7 : 1), 1), Math.Round(900 * m), Math.Round(10 * m, 1));
    }

    /// <summary>
    /// A turret pivot of any size and kind (brief 1), from the Gun Trunnion's styling: a base plate and two dark pedestals carrying the axis
    /// across the guns at its height, the moving side (a tray, arms, pins) on the joint's leaf. A cradle is the Gun Trunnion grown to the
    /// gun; a fork's pedestals stand tall at the breech; a ball mantlet's fixed side is a thick front plate the gun's ball turns in; a fixed
    /// mount is a cradle with no arc, its limits one angle (the step's config holds it there). The first gun goes on "leaf" by its bottom.
    /// </summary>
    public static Part TurretPivot(string name, in PivotSpec s)
    {
        var k = s.KPm / 1000.0;
        var kd = Math.Max(k, 0.7); // (bolts and pips: never smaller than this)
        var (n, half, hs, hp, lz, gh) = (s.N, M(s.HalfMm), M(s.HsMm), M(s.HpMm), M(s.LeafZMm), M(s.GunHMm));
        var seat = hp - gh / 2;
        var lx = -(n - 1) * half;
        var (armIn, armOut, pedIn, pedOut) = (hs + 0.01 * k, hs + 0.05 * k, hs + 0.085 * k, hs + 0.165 * k);
        var kind = s.Kind;
        var words = kind switch { 1 => "high-angle fork", 2 => "ball mantlet", 3 => "fixed elevation mount", _ => "trunnion cradle" };
        var (torque, speed, mass, health, power) = PivotMotor(s);
        var p = new Part(name, Small, Section, Desc($"A turret's {words} for {(n == 1 ? "one gun" : $"{n} guns side by side")}, made to its gun: stand it on the turret floor's top and put the first gun on its leaf by the gun's bottom{(n > 1 ? ", the rest on each other's right side" : "")}. {(kind == 3 ? $"It holds them at {s.Min} deg" : $"It lifts them from {s.Min} to {s.Max} deg, rated {torque:0} N m")}. Signal 1: up, -1: down, 0: level."),
            role: "joint", tool: "wrench", material: "steel", color: WeaponLook.Frame, group: Group);
        var pd = 0.16 * k; // (a pedestal's half depth fore and aft)
        if (kind == 2)
        {
            // A ball mantlet: the base plate under the gun, then a thick front plate round the ball, its hole the ball's (four solid slabs round it).
            var (r, t) = (M(s.BallRMm), 0.1 * k); // (a thick plate, 2.5 walls, its sides flush with the house's)
            var hx = (n - 1) * half + r; // (the hole's half width: a ball for each gun in a row)
            var (x1, y1) = (hs + 0.24 * k, hp + Math.Max(r + 0.15 * k, (n == 1 ? 0.30 : 0.34) * k));
            Solid(p, -(hs + 0.19 * k), 0, -t, hs + 0.19 * k, 0.04 * k, t + 0.1 * k, WeaponLook.Frame, "dirty steel"); // (its foot inside the house's walls)
            Solid(p, -x1, 0.04 * k, -t, x1, hp - r, t, WeaponLook.Armour, "painted plating");
            Solid(p, -x1, hp + r, -t, x1, y1, t, WeaponLook.Armour, "painted plating");
            Solid(p, -x1, hp - r, -t, -hx, hp + r, t, WeaponLook.Armour, "painted plating");
            Solid(p, hx, hp - r, -t, x1, hp + r, t, WeaponLook.Armour, "painted plating");
            for (var i = 0; i < n; i++)
            {
                var gx = lx + i * 2 * half;
                WeaponLook.BoltRing(p, P(gx, hp, -t), 2, -1, r + 0.03 * k, boltRadius: 0.012 * kd, height: 0.016 * kd, count: 8);
                // (the moving side: a ball round the axis for each gun)
                var ball = Box(P(gx - r + 0.004, hp - r + 0.004, -r + 0.004), P(gx + r - 0.004, hp + r - 0.004, r - 0.004), CradleTone, detail: true, shape: Kw(("shape", "sphere"), ("segments", 16)))!;
                ball["finish"] = "dirty steel";
                ball["side"] = "leaf";
                p.Add(ball);
            }
            Hidden(p, lx - 0.05 * k, t + 0.1 * k, lz - 0.05 * k, lx + 0.05 * k, seat, lz + 0.05 * k); // (the seat post the leaf socket stands on)
            WeaponLook.Add(p, P(-(n * half) + 0.004, seat - 0.034 * k, t + 0.01), P(n * half - 0.004, seat - 0.004, lz + 0.25 * k), CradleTone, "dirty steel", side: "leaf");
        }
        else
        {
            var tall = kind == 1 ? hp + 0.12 * k : hp + 0.08 * k;
            Solid(p, -pedOut, 0, -0.2 * k, pedOut, 0.04 * k, 0.2 * k, WeaponLook.Frame, "dirty steel");
            foreach (var sx in new[] { -1, 1 })
                Solid(p, sx * pedIn, 0.04 * k, -pd, sx * pedOut, tall, pd, WeaponLook.Frame, "dirty steel");
            Hidden(p, lx - 0.05 * k, 0.04 * k, lz - 0.05 * k, lx + 0.05 * k, seat, lz + 0.05 * k);
            foreach (var sx in new[] { -1, 1 })
            {
                WeaponLook.Cyl(p, 0, P(0, hp, 0), 0.07 * k, sx * (pedOut - 0.004), sx * (pedOut + 0.03 * k), WeaponLook.Bronze, "brass", segments: 16, sign: sx);
                WeaponLook.BoltRing(p, P(sx * (pedOut + 0.03 * k), hp, 0), 0, sx, 0.05 * k, boltRadius: 0.012 * kd, height: 0.016 * kd, count: 4);
                if (0.054 * k >= 0.05) // (too small a pedestal for three stripes: none)
                    WeaponLook.HazardStripes(p, P(sx * pedIn, hp + 0.02 * k, -pd - 0.016 * k), P(sx * pedOut, hp + 0.074 * k, -pd), 1, 0.018 * k);
            }
            WeaponLook.Add(p, P(hs - 0.13 * k, 0.036 * k, 0.12 * k), P(hs - 0.004, 0.1 * k, 0.2 * k), WeaponLook.Frame, "dirty steel"); // (the motor's box)
            WeaponLook.StatusPip(p, P(-(pedIn + pedOut) / 2, hp - 0.12 * k, pd), 2, 1, WeaponLook.PipReady, 0.026 * kd);
            // (the moving side: the tray under the guns, an arm each side, the pins)
            var trayFront = kind == 3 ? lz - 0.4 * k : M(s.MantZ0Mm) - 0.004;
            WeaponLook.Add(p, P(-armIn, seat - 0.034 * k, Math.Min(trayFront, lz - 0.2 * k)), P(armIn, seat - 0.004, Math.Max(0.3 * k, lz + 0.3 * k)), CradleTone, "dirty steel", side: "leaf");
            foreach (var sx in new[] { -1, 1 })
            {
                WeaponLook.Add(p, P(sx * armIn, Math.Min(seat - 0.034 * k, hp - 0.12 * k), -0.12 * k), P(sx * armOut, hp + 0.12 * k, 0.12 * k), CradleTone, "dirty steel", side: "leaf");
                WeaponLook.Cyl(p, 0, P(0, hp, 0), 0.04 * k, sx * armOut - sx * 0.004, sx * (pedOut + 0.044 * k), LeafSteel, "steel", segments: 12, sign: sx, side: "leaf");
            }
            if (kind is 0 or 1)
            {
                // (the toothed elevation arc behind and under the axis, between the right arm and its pedestal)
                var arcR = 0.3 * k * (kind == 1 ? 0.8 : 1);
                const double ArcIn = 0.75;
                var (lo, hi) = ((y: double.MaxValue, z: double.MaxValue), (y: double.MinValue, z: double.MinValue));
                for (var i = 0; i <= 100; i++)
                {
                    var a = (265 + i) * Math.PI / 180;
                    foreach (var f in new[] { 1.0, ArcIn })
                    {
                        var (y, z) = (-Math.Cos(a) * arcR * f, -Math.Sin(a) * arcR * f);
                        lo = (Math.Min(lo.y, y), Math.Min(lo.z, z));
                        hi = (Math.Max(hi.y, y), Math.Max(hi.z, z));
                    }
                }
                WeaponLook.Add(p, P(armOut + 0.006, hp + lo.y, lo.z), P(pedIn - 0.007, hp + hi.y, hi.z), LeafSteel, "steel", shape: Kw(("shape", "arc"), ("segments", 10), ("inner", ArcIn), ("angle", 100), ("dir", 315)), side: "leaf");
            }
            if (s.BallRMm >= 0) // (-1: a turreted launcher's box, whose open front no mantlet crosses)
                PivotMantlet(p, n, half, hp, k, M(s.MantZ0Mm));
        }
        foreach (var b in p.Boxes)
            if (!b.Has("side"))
                b["side"] = "base";
        p.Sock("base", P(0, 0, 0), "-y");
        p.Sock("leaf", P(lx, seat, lz), "+y");
        var (mn, mx) = kind == 3 ? (Math.Min(0, s.Min) - 3, Math.Max(0, s.Max) + 3) : (s.Min, s.Max); // (a fixed mount: its step's config holds it at its angle)
        p.Set(("power", power),
            ("joint", Kw(("type", "motor"), ("axis", "+x"), ("pivot", Py.L(0, hp, 0)), ("min", mn), ("max", mx), ("leaf", "leaf"), ("speed", speed), ("strength", torque), ("give", 20), ("overloadDamage", 0))),
            ("config", Py.L(
                Kw(("key", "min"), ("label", "Lowest angle"), ("group", "Limits"), ("unit", "deg"), ("min", (double)mn), ("max", (double)mx), ("step", 1), ("tooltip", "The far end a signal of -1 turns it to.")),
                Kw(("key", "max"), ("label", "Highest angle"), ("group", "Limits"), ("unit", "deg"), ("min", (double)mn), ("max", (double)mx), ("step", 1), ("tooltip", "The far end a signal of 1 turns it to.")),
                Kw(("key", "speed"), ("label", "Speed"), ("group", "Motor"), ("unit", "deg/s"), ("min", 0.0), ("max", 2 * speed), ("step", 1), ("tooltip", $"How fast it turns: rated {speed:0} deg/s (0%), from stopped (-100%) to {2 * speed:0} deg/s (+100%).")),
                Kw(("key", "strength"), ("label", "Torque"), ("group", "Motor"), ("unit", "N m"), ("min", torque / 10.0), ("max", torque), ("step", 50), ("tooltip", $"What it holds, up to {torque:0} N m.")))),
            ("collider", "boxes"));
        return p.Stats(mass, health, 25);
    }

    /// <summary>A pivot's mantlet on its leaf: the Gun Trunnion's slab and brow, a sleeve round each barrel, an optic slit between a pair's.</summary>
    private static void PivotMantlet(Part p, int n, double half, double hp, double k, double z0)
    {
        var w = n * half;
        var z1 = z0 - 0.14 * k;
        var (y0, y1) = (hp - 0.17 * k, hp + 0.19 * k);
        WeaponLook.Add(p, P(-w, y0, z1), P(w, y1 - 0.05 * k, z0), CradleTone, "painted plating", side: "leaf");
        WeaponLook.Add(p, P(-w + 0.004, y1 - 0.05 * k, z1 + 0.02 * k), P(w - 0.004, y1, z0), CradleTone, "painted plating",
            shape: Kw(("shape", "wedge"), ("taper", Py.L(1, 0.3)), ("shift", Py.L(0, -0.35)), ("front", "-z")), side: "leaf");
        for (var i = 0; i < n; i++)
        {
            var gx = -(n - 1) * half + i * 2 * half;
            WeaponLook.Cyl(p, 2, P(gx, hp, 0), Math.Min(0.13 * k, half * 0.95), z0 + 0.015 * k, z1 - 0.05 * k, WeaponLook.Gunmetal, "dirty steel", inner: 0.66, segments: 16, sign: -1, side: "leaf");
        }
        if (n < 2)
            return;
        var sy = hp + 0.1 * k;
        WeaponLook.Add(p, P(-0.05 * k, sy - 0.02 * k, z1 - 0.004), P(0.05 * k, sy + 0.02 * k, z1 + 0.01 * k), WeaponLook.Soot, "soot", side: "leaf");
        var lens = Box(P(-0.042 * k, sy - 0.013 * k, z1 - 0.016 * k), P(0.042 * k, sy + 0.013 * k, z1 - 0.002), WeaponLook.Optic, detail: true, glass: true)!;
        lens["finish"] = "glass";
        lens["paintable"] = false;
        lens["side"] = "leaf";
        p.Add(lens);
    }

    /// <summary>The gunhouse's mass: its plate area times its thickness (the shipped S's 300 kg at its own size), and its health.</summary>
    public static (double Mass, double Health) TurretHouseMass(in HouseSpec s)
    {
        var (wo, front, back, roof, low, k) = (M(s.WiMm + s.WallMm), M(s.FrontMm), M(s.BackMm), M(s.RoofMm), M(s.LowMm), s.KPm / 1000.0);
        var len = back - front;
        var area = s.Style switch
        {
            3 => 2 * wo * roof + 2 * 0.3 * k * roof,
            4 => 2 * len * M(s.LowTopMm) * 1.15 + 2 * wo * M(s.LowTopMm) + 2 * wo * low,
            _ => 2 * len * roof + 2 * wo * roof + 2 * wo * len,
        };
        var mass = Math.Max(1, Math.Round(area * M(s.WallMm) * 7850 * 0.33, 1));
        return (mass, Math.Round(5 * mass));
    }

    /// <summary>
    /// A gunhouse of any size and style (brief 1), from the Gunhouse's styling: side walls, a roof either side of the guns' slot, a back with
    /// a vent grating, cheeks either side of the mantlet, a low front plate, a sight head and a roof hatch. Its frame is the floor's (its
    /// "base" socket on the floor's house socket). Slab is the shipped look; Wedge slopes its front deep; Faceted bevels every plate and turns
    /// the cheeks in; Shield is the front only; Low mount a low armoured base under the gun's swing. Plating takes paint.
    /// </summary>
    public static Part TurretHouse(string name, in HouseSpec s)
    {
        var k = s.KPm / 1000.0;
        var kd = Math.Max(k, 0.7); // (fittings a hand works: never smaller than this)
        var (wi, wall, slot, roof, back, front, slotBack, zs) = (M(s.WiMm), M(s.WallMm), M(s.SlotMm), M(s.RoofMm), M(s.BackMm), M(s.FrontMm), M(s.SlotBackMm), M(s.ZsMm));
        var wo = wi + wall;
        var style = s.Style;
        var frontless = (s.Flags & 8) != 0;
        var words = style switch { 1 => "wedge-fronted", 2 => "faceted", 3 => "shield", 4 => "low", _ => "slab-sided" };
        var p = new Part(name, Small, Section, Desc($"A turret's {words} gunhouse made round its guns' swing: put it on the turret floor's house socket and it turns with the turret. Its plating takes paint."),
            role: "panel", tool: "welder", material: "steel", color: WeaponLook.Armour, group: Group);
        PyDict? bevel = style == 2 ? Kw(("shape", "bevel"), ("radius", Math.Round(Math.Min(0.05 * k, wall * 0.45), 4))) : null;
        void Wall(double x0, double y0, double z0, double x1, double y1, double z1, double drawFrom = double.MinValue)
        {
            var (lo, hi) = (P(Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1)), P(Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1)));
            if (bevel == null && drawFrom <= lo[2])
            {
                var b = Box(lo, hi, WeaponLook.Armour, shape: Kw())!;
                b["finish"] = "painted plating";
                p.Add(b);
                return;
            }
            // (a shaped or partly drawn plate: its armour a hidden solid, its look a detail over it)
            Hidden(p, lo[0], lo[1], lo[2], hi[0], hi[1], hi[2]);
            var d = Box(P(lo[0] - 0.002, lo[1] - 0.002, Math.Max(lo[2], drawFrom) - 0.002), P(hi[0] + 0.002, hi[1] + 0.002, hi[2] + 0.002), WeaponLook.Armour, detail: true, shape: bevel != null ? new PyDict(bevel) : Kw())!;
            d["finish"] = "painted plating";
            p.Add(d);
        }
        void Glacis(double x0, double z0, double x1, double z1, double top, double taperX, double slope, double shiftX = 0)
        {
            var b = Box(P(Math.Min(x0, x1), 0.004, z0), P(Math.Max(x0, x1), top, z1), WeaponLook.Armour, detail: true,
                shape: Kw(("shape", "wedge"), ("taper", Py.L(taperX, slope)), ("shift", Py.L(shiftX, -(1 - slope) / 2)), ("front", "-z")))!;
            b["finish"] = "painted plating";
            p.Add(b);
        }
        void Chamfer(double x0, double y0, double z0, double x1, double y1, double z1, string toward, double[] taper, double[] shift)
        {
            // (a bevel piece: a wedge whose thin end points toward the outside, the corner it cuts; its armour a hidden box in its thick half)
            var (lo, hi) = (P(Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1)), P(Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1)));
            var b = Box(lo, hi, WeaponLook.Armour, detail: true, shape: Kw(("shape", "wedge"), ("taper", Py.L(taper[0], taper[1])), ("shift", Py.L(shift[0], shift[1])), ("front", toward)))!;
            b["finish"] = "painted plating";
            p.Add(b);
        }
        var floorBack = style == 3 ? Math.Max(front + 0.45 * k, zs + 0.1 * k) : back - wall;
        Hidden(p, -wi, 0, zs - 0.035, wi, 0.03, floorBack); // (the floor plate behind the pivot's base, hidden, the "base" socket on its underside)
        WeaponLook.Add(p, P(-wi + 0.004, 0.004, zs - 0.031), P(wi - 0.004, 0.026, floorBack - 0.004), WeaponLook.Frame, "tread plate");
        var deep = style == 1 ? 0.45 * k : 0.13 * k; // (how far back the cheeks' glacis runs)
        var slope = style == 1 ? 0.12 : 0.3;
        if (style == 4)
        {
            // A low mount (look check, 2026-12-05): a closed armoured skirt. Its sides slope up from the house's edge to just under the
            // pivot's hubs, closed round the pedestals; between them a well the guns and their arms swing in, its front a glacis under the
            // guns' lowest swing and its back a plate; the guns and mantlet stand in the open above.
            var (h, top) = (M(s.LowMm), Math.Max(M(s.LowMm), M(s.LowTopMm)));
            var inner = frontless ? slot : Math.Max(slot, wi - 0.115 * k); // (a cradle's arms and arc swing inside its pedestals: TurretFit.Wi is their outside + 0.035 k)
            inner = Math.Min(inner, wo - 2 * wall);
            const double OuterShare = 0.35; // (the skirt's outer edge, as a share of its top)
            foreach (var sx in new[] { -1, 1 })
            {
                // (its armour hidden in the skirt clear of the pivot's pedestals and foot: TurretPivot's, out to pedOut = wi - 0.035 k, z within
                // 0.2 k, a ball's foot out to wi - 0.01 k and its plate and foot within 0.3 k; the skirt's look runs through them)
                var (clear, zIn) = ((frontless ? wi - 0.01 * k : wi - 0.035 * k) + 0.006, (frontless ? 0.3 : 0.2) * k + 0.006);
                var (z0, z1, yTop) = (front + wall + 0.003, back - wall - 0.003, top * (1 + OuterShare) / 2);
                if (z0 < -zIn)
                    Hidden(p, sx * inner, 0.004, z0, sx * (wo - 0.003), yTop, -zIn);
                if (zIn < z1)
                    Hidden(p, sx * inner, 0.004, Math.Max(z0, zIn), sx * (wo - 0.003), yTop, z1);
                if (clear < wo - 0.01)
                    Hidden(p, sx * clear, 0.004, Math.Max(z0, -zIn), sx * (wo - 0.003), yTop, Math.Min(z1, zIn));
                var b = Box(P(Math.Min(sx * inner, sx * wo), 0.004, front + wall + 0.003), P(Math.Max(sx * inner, sx * wo), top, back), WeaponLook.Armour, detail: true,
                    shape: Kw(("shape", "wedge"), ("taper", Py.L(1, OuterShare)), ("shift", Py.L(0, -(1 - OuterShare) / 2)), ("front", sx > 0 ? "+x" : "-x")))!;
                b["finish"] = "painted plating";
                p.Add(b);
                WeaponLook.Add(p, P(sx * inner, top - 0.02 * k, front + wall + 0.02 * k), P(sx * (inner + 0.006), top + 0.006, back - wall - 0.004), WeaponLook.ArmourTrim, "worn paint");
            }
            Wall(-inner + 0.003, 0.004, back - wall, inner - 0.003, top - 0.003, back);
            if (!frontless) // (a ball mantlet's plate is the low mount's front)
            {
                Glacis(-wo, front - 0.1 * k, wo, front + wall, h, 1, 0.4);
                Hidden(p, -wi, 0.004, front + wall + 0.003, wi, h, front + wall + 0.02);
            }
            WeaponLook.BoltRow(p, P(-inner + 0.03, top - 0.003, back - 0.02), P(inner - 0.03, top - 0.003, back - 0.02), 1, 1, pitch: 0.2 * k, boltRadius: 0.014 * k, height: 0.016 * k);
            if ((s.Flags & 4) != 0)
                WeaponLook.LouverBank(p, P(0, top * 0.5, back), 2, 1, Math.Min(0.5 * k, inner - 0.02), top * 0.5, depth: 0.04 * k, slats: 4);
            WeaponLook.StatusPip(p, P(0.5 * (inner + wo), top * 0.25, back), 2, 1, WeaponLook.PipReady, 0.026 * kd);
            p.Sock("base", P(0, 0, zs), "-y");
            p.Set(("collider", "boxes"));
            var (lm, lh) = TurretHouseMass(s);
            return p.Stats(lm, lh, 40);
        }
        var wallBack = style == 3 ? front + 0.4 * k : back;
        // A faceted house (look check, 2026-12-05): the roof's side and back edges and the front corners cut by about a quarter of its
        // height, the cheeks angled in toward the mantlet, so the side and plan both change; c is the cut (0: square edges).
        var c = style == 2 ? Math.Min(0.25 * roof, wo - slot - 0.02 * k) : 0;
        if (c < 2 * wall)
            c = 0;
        var (wallTop, roofOut, roofEnd) = c > 0 ? (roof - c - 0.003, wo - c, back - c - 0.003) : (roof, wi - 0.003, back - wall);
        var cheekOut = c > 0 ? wo - c - 0.003 : style == 1 ? wo + 0.003 : wi - 0.003;
        foreach (var sx in new[] { -1, 1 })
        {
            // (a wedge's sides run forward under its glacis: their armour hidden there, drawn from the glacis' back)
            Wall(sx * wi, 0.004, front + (frontless ? 0 : c > 0 ? c : 0.1 * k), sx * wo, wallTop, wallBack, style == 1 ? front + deep : double.MinValue);
            if (style != 3)
                Wall(sx * slot, roof - wall, front + (frontless ? 0 : deep - 0.03 * k), sx * roofOut, roof, roofEnd);
            if (c > 0)
            {
                var zc = front + (frontless ? 0 : c);
                // (the side cut stops where the back cut begins: the corner between them is left cut away, so both silhouettes change)
                Hidden(p, sx * (wo - c), roof - c, zc, sx * (wo - 0.5 * c), roof - 0.5 * c, back - c - 0.003);
                Chamfer(sx * (wo - c), roof - c, zc, sx * wo, roof, back - c - 0.003, sx > 0 ? "+x" : "-x", [1, 0.02], [0, -0.49]);
                if (!frontless) // (the front corner: a vertical cut from the cheek's outer edge back to the side wall)
                {
                    Hidden(p, sx * (wo - c), 0.004, front + 0.5 * c, sx * (wo - 0.5 * c), wallTop, front + c);
                    Chamfer(sx * (wo - c), 0.004, front, sx * wo, wallTop, front + c, "-z", [0.02, 1], [-sx * 0.49, 0]);
                }
            }
            if (frontless)
                continue;
            // (a cheek: a sloped glacis down to the front edge, with a hidden box behind its slope for its armour; a wedge's over the side walls too)
            Hidden(p, sx * slot, 0.004, front + 0.06 * k, sx * Math.Min(wi - 0.003, cheekOut), roof - wall - 0.003, front + 0.13 * k);
            Glacis(sx * slot, front, sx * cheekOut, front + deep, roof - wall - 0.003 + (style == 1 ? wall + 0.006 : 0), c > 0 ? 0.6 : 1, slope, c > 0 ? -sx * 0.2 : 0);
        }
        if (style == 3)
        {
            // A shield: the cheeks alone, open over the slot (the guns lift through it), their wings' back edges trimmed.
            foreach (var sx in new[] { -1, 1 })
                WeaponLook.Add(p, P(sx * (wo - 0.012), roof - 0.03 * k, front + deep), P(sx * (wo + 0.006), roof + 0.006, wallBack - 0.004), WeaponLook.ArmourTrim, "worn paint");
        }
        else
        {
            Wall(-wo, 0.004, back - wall, wo, wallTop, back);
            Wall(-slot + 0.003, roof - wall, slotBack, slot - 0.003, roof, c > 0 ? roofEnd : back - wall - 0.003);
            if (c > 0)
            {
                // (the roof's back edge cut, between the side cuts)
                Hidden(p, -(wo - c), roof - c, back - c, wo - c, roof - 0.5 * c, back - 0.5 * c);
                Chamfer(-(wo - c), roof - c, back - c, wo - c, roof - 0.003, back, "+z", [1, 0.02], [0, -0.49]);
            }
            foreach (var sx in new[] { -1, 1 })
            {
                var edge = wo - c; // (a faceted roof's flat ends where its cut begins)
                if (c == 0)
                    WeaponLook.Add(p, P(sx * (wo - 0.012), roof - 0.03 * k, front + deep - 0.026 * k), P(sx * (wo + 0.006), roof + 0.006, back - 0.004), WeaponLook.ArmourTrim, "worn paint");
                foreach (var z in new[] { front + deep + 0.03 * k, (c > 0 ? roofEnd : back) - 0.08 * k })
                    WeaponLook.Add(p, P(sx * (edge - 0.035 * k), roof - 0.004, z - 0.02 * k), P(sx * (edge - 0.005), roof + 0.04 * k, z + 0.02 * k), WeaponLook.Frame, "dirty steel");
            }
        }
        if (!frontless)
            Wall(-slot + 0.003, 0.004, front + 0.02 * k, slot - 0.003, M(s.LowTopMm), front + 0.06 * k);
        else if (style != 3 && M(s.LowTopMm) < (c > 0 ? roof - c : roof - wall) - 0.01)
            Wall(-wo, M(s.LowTopMm) + 0.003, front, wo, wallTop, front + wall); // (a ball mantlet's brow: from its plate's top to the roof, so the house is closed in front) // (the low front plate under the mantlet's lowest sweep; a ball mantlet's plate is its own front)
        if (style != 3)
        {
            var roofBack = frontless ? front + wall : slotBack;
            if ((s.Flags & 2) != 0)
            {
                var (hx, hz, hr) = (0.5 * wi, (roofBack + (c > 0 ? roofEnd : back)) / 2 + 0.03 * k, 0.12 * kd + 0.04 * kd * Math.Min(1, s.N - 1));
                if (c > 0)
                    hx = Math.Max(0, Math.Min(hx, wo - c - hr - 0.02));
                Up(p, hx, hz, hr, roof - 0.004, roof + 0.03 * kd, WeaponLook.Frame, "dirty steel", segments: 16);
                WeaponLook.Add(p, P(hx - 0.06 * kd, roof + 0.026 * kd, hz - 0.01 * kd), P(hx + 0.06 * kd, roof + 0.05 * kd, hz + 0.01 * kd), WeaponLook.Machined, "steel");
            }
            if ((s.Flags & 4) != 0)
                WeaponLook.LouverBank(p, P(0, roof * 0.55, back), 2, 1, Math.Min(0.5 * k, wo), roof * 0.4, depth: 0.05 * k, slats: 5);
            WeaponLook.StatusPip(p, P(wo, Math.Min(roof - 0.1 * k, wallTop - 0.05 * k), back - 0.12 * k - c), 0, 1, WeaponLook.PipReady, 0.026 * kd);
            if ((s.Flags & 1) != 0)
            {
                var big = Math.Min(1, s.N - 1);
                var (bw, bh, bd) = ((0.11 + 0.03 * big) * kd, (0.09 + 0.02 * big) * kd, (0.14 + 0.03 * big) * kd);
                var (hx, hz) = (-0.5 * slot, roofBack + bd + 0.04 * kd);
                Up(p, hx, hz, bw * 0.8, roof - 0.004, roof + 0.04 * kd, WeaponLook.Frame, "dirty steel", segments: 12);
                WeaponLook.Add(p, P(hx - bw, roof + 0.036 * kd, hz - bd), P(hx + bw, roof + 0.036 * kd + 2 * bh, hz + bd), WeaponLook.Armour, "painted plating", shape: Kw(("shape", "bevel"), ("radius", 0.02 * kd)));
                WeaponLook.OpticLens(p, P(hx, roof + 0.036 * kd + bh, hz - bd), 2, -1, bh * 0.55, hoodDepth: Math.Max(0.05, 0.05 * kd));
                WeaponLook.Add(p, P(hx - bw - 0.004, roof + 0.036 * kd + 2 * bh - 0.02 * kd, hz - bd - 0.06 * kd), P(hx + bw + 0.004, roof + 0.036 * kd + 2 * bh + 0.004, hz - bd + 0.02 * kd), WeaponLook.Armour, "painted plating");
            }
        }
        p.Sock("base", P(0, 0, zs), "-y");
        p.Set(("collider", "boxes"));
        var (mass, health) = TurretHouseMass(s);
        return p.Stats(mass, health, 40);
    }

    /// <summary>A turret floor of any deck size (brief 1): the Turret Floor's deck, rim, bolts and lugs at its radius, its neck the trunk class's.</summary>
    public static Part TurretFloor(string name, in FloorSpec s)
    {
        var (t, h, l) = (TrunkT[s.Trunk], RingH[s.Trunk], TrunkL[s.Trunk]);
        var (r, rf) = (M(s.RingRMm), M(s.FloorRMm));
        const double plate = 0.05;
        var neck = h - NeckOver;
        var p = new Part(name, Small, Section, Desc($"A turret's turning floor {rf * 2:0.0#} m across, made to its gunhouse: it goes on the turret's ring and turns with it. Put the pivot on its top, the gunhouse on its house socket, and hang Turret Trunk {SizeName[s.Trunk]} segments under it, down the ring's bore."),
            role: "frame", tool: "welder", material: "steel", color: Trim, group: Group);
        var sq = 0.55 * Math.Max(r, rf / 0.8);
        Hidden(p, -sq, 0, -sq, sq, plate, sq);
        Solid(p, -t / 2, -neck, -l / 2, t / 2, 0, l / 2, WeaponLook.Frame, "dirty steel");
        var seg = Math.Clamp((int)Math.Round(rf * 40), 24, 48);
        Up(p, 0, 0, rf, 0.003, plate, WeaponLook.Armour, "tread plate", segments: seg);
        Up(p, 0, 0, rf + 0.004, 0.006, plate - 0.012, WeaponLook.Frame, "dirty steel", inner: Math.Round((rf - 0.03) / (rf + 0.004), 4), segments: seg);
        var bolts = Math.Clamp((int)Math.Round(2 * Math.PI * 0.875 * rf / 0.35), 8, 32);
        for (var i = 0; i < bolts; i++)
        {
            var a = (i + 0.5) * 2 * Math.PI / bolts;
            Up(p, 0.875 * rf * Math.Cos(a), 0.875 * rf * Math.Sin(a), 0.018, plate - 0.004, plate + 0.014, WeaponLook.Machined, "steel", segments: 8);
        }
        WeaponLook.Add(p, P(-0.025, plate - 0.004, -0.975 * rf), P(0.025, plate + 0.02, -0.625 * rf), WeaponLook.Machined, "steel");
        p.Sock("base", P(0, 0, 0), "-y");
        p.Sock("top", P(0, plate, 0), "+y");
        p.Sock("under", P(0, Py.Round(-neck, 4), 0), "-y");
        p.Sock("house", P(0, plate, M(s.ZsMm)), "+y");
        p.Set(("worksPiece", Kw(("kind", "trunk"))), ("collider", "boxes"));
        var mass = Math.Round(80 * Math.Pow(rf / 0.4, 2), 1);
        return p.Stats(mass, Math.Round(1500 * Math.Max(1, rf / 0.4)), 20);
    }

    /// <summary>A spacer between two guns side by side (brief 1): a steel block, a gun on each side by its left and right sockets.</summary>
    public static Part TurretSpacer(string name, in SpacerSpec s)
    {
        var (w, h, d) = (M(s.WMm), M(s.HMm), M(s.DMm));
        var p = new Part(name, Small, Section, Desc($"A {w:0.00} m spacer between two guns side by side on a turret's pivot: a gun on its left, the next on its right."),
            role: "frame", tool: "welder", material: "steel", color: WeaponLook.Gunmetal, group: Group);
        Solid(p, -w / 2, -h / 2, -d / 2, w / 2, h / 2, d / 2, WeaponLook.Gunmetal, "dirty steel");
        p.Sock("left", P(-w / 2, 0, 0), "-x");
        p.Sock("right", P(w / 2, 0, 0), "+x");
        return p.Stats(Math.Max(0.5, Math.Round(w * h * d * 7850 * 0.3, 1)), 400, 20);
    }
}
