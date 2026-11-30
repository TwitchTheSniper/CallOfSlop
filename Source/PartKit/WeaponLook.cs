using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit;

/// <summary>
/// The look every ship weapon piece shares: guns, mounts, works under the plate, fixed mounts and missile batteries (weapon
/// assemblies, the visuals second opinion: Sean chose Neon's styling, 2026-11-30, /mnt/project-files/second-opinion/5-weapon-visuals).
/// Industrial naval ordnance in three strata: paintable armoured cladding outside (gunhouses, mantlets, shrouds, launcher shells),
/// unpaintable machined running gear (dark gunmetal barrels, steel pins and rails, brass races), and colour-coded works under the
/// deck (charcoal trunks, terracotta ammo paths, steel-blue and copper energy, small framed pips).
///
/// Everything here is a detail box (drawn only), at least <see cref="MinThick"/> thick on every side, with its finish named:
/// nothing falls to Surfaces.json's hue rules (an olive gun box with no finish is drawn as brass). Only the two armour tones take
/// paint. <c>hazard paint</c> draws no stripes (Surfaces.json: speckle), so stripes are modelled boxes (<see cref="HazardStripes"/>).
/// Faces sit <see cref="ZOff"/> apart by construction (CLAUDE.md, "No coplanar faces"); Part.Json's corrector settles the rest.
/// Axes are 0 x, 1 y, 2 z; a sign of +1 or -1 picks a face along one.
/// </summary>
public static class WeaponLook
{
    // ---- palette (Neon's table): the paintable cladding, then the locked mechanical tones ----
    public const string Armour = "#68736a"; // paintable, painted plating: gunhouses, mantlets, launcher shells, shrouds
    public const string ArmourTrim = "#505953"; // paintable, worn paint: hatches, brows, skirts, trunk panels
    public const string Frame = "#2c3136"; // dirty steel: beds, trunk webs and flanges, cradle frames, girders, plinths
    public const string Gunmetal = "#262b30"; // steel: barrels, slides, breech blocks, brakes, rail bars
    public const string Machined = "#949ca3"; // steel: bolt heads, pins, rams, rails, collars, knuckles
    public const string Bronze = "#c49a3a"; // brass: race rings, trunnion bearings, feed lips, hoist links, lock lugs
    public const string Copper = "#a66338"; // copper: bus bars, coils, hydraulic lines
    public const string Ordnance = "#b84232"; // worn paint: ammo bands, hoist chutes, warhead cones, feed collars
    public const string Energy = "#35638a"; // painted steel: capacitor cells, generator drums
    public const string HazardY = "#e0a820"; // hazard paint: the stripes' yellow
    public const string HazardK = "#222528"; // dirty steel: the stripes' dark
    public const string Soot = "#242322"; // soot: muzzles, exhaust, deflectors
    public const string Grating = "#383c40"; // grating: louvres, inspection windows
    public const string Optic = "#2888c4"; // glass: lenses
    public const string PipReady = "#38d878", PipLaser = "#ff4838", PipCharge = "#40c8ff", PipSlew = "#ffb347"; // glow pips

    /// <summary>The thinnest a look box is: the game refuses under 1 cm, and the z-fight corrector trims up to a few mm.</summary>
    public const double MinThick = 0.016;

    /// <summary>The standard stand-off between faces that would otherwise meet (inside z-fighting.md's 2-5 mm band).</summary>
    public const double ZOff = 0.004;

    /// <summary>A proportional size clamped between <see cref="MinThick"/> and <paramref name="most"/>, so a piece sized by its blank keeps sane details.</summary>
    public static double ScaleDim(double size, double ratio, double most) => Math.Clamp(size * ratio, MinThick, Math.Max(MinThick, most));

    private static string Sign(int axis, int sign) => (sign < 0 ? "-" : "+") + "xyz"[axis];

    /// <summary>A look box, grown about its middle to <see cref="MinThick"/> on any thinner side, with its finish and paint named.</summary>
    public static PyDict? Detail(double[] mn, double[] mx, string color, string finish, bool paintable = false, PyDict? shape = null, string? side = null)
    {
        mn = [Math.Min(mn[0], mx[0]), Math.Min(mn[1], mx[1]), Math.Min(mn[2], mx[2])];
        mx = [Math.Max(mn[0], mx[0]), Math.Max(mn[1], mx[1]), Math.Max(mn[2], mx[2])];
        for (var k = 0; k < 3; k++)
            if (mx[k] - mn[k] < MinThick)
            {
                var mid = (mn[k] + mx[k]) / 2;
                (mn[k], mx[k]) = (mid - MinThick / 2, mid + MinThick / 2);
            }
        var b = Box(mn, mx, color, detail: true, shape: shape) ?? throw new InvalidOperationException($"WeaponLook: a box at {mn[0]:0.###},{mn[1]:0.###},{mn[2]:0.###} was refused");
        if (!b.Has("glow"))
        {
            b["finish"] = finish;
            if (!paintable)
                b["paintable"] = false;
        }
        if (side is not null)
            b["side"] = side;
        return b;
    }

    /// <summary>Adds <see cref="Detail"/> to the part.</summary>
    public static void Add(Part p, double[] mn, double[] mx, string color, string finish, bool paintable = false, PyDict? shape = null, string? side = null) =>
        p.Add(Detail(mn, mx, color, finish, paintable, shape, side));

    /// <summary>
    /// A round piece along <paramref name="axis"/> (a cylinder, or a tube with <paramref name="inner"/> its bore's share of r): its
    /// axis through <paramref name="c"/> (the other two coordinates), from <paramref name="a0"/> to <paramref name="a1"/> along it.
    /// <paramref name="taper"/>: the far end's share of r, the end <paramref name="sign"/> points to.
    /// </summary>
    public static void Cyl(Part p, int axis, double[] c, double r, double a0, double a1, string color, string finish, double inner = 0, double taper = 1, int segments = 16, int sign = 1, bool paintable = false, string? side = null, bool glow = false)
    {
        var shape = Kw(("shape", inner > 0 ? "tube" : "cylinder"), ("segments", segments), ("front", Sign(axis, sign)));
        if (inner > 0)
            shape["inner"] = Py.Round(inner, 4);
        if (taper < 1)
            shape["taper"] = Py.L(Py.Round(taper, 4), Py.Round(taper, 4));
        if (glow)
            shape["glow"] = true;
        var mn = new double[3];
        var mx = new double[3];
        for (var k = 0; k < 3; k++)
            (mn[k], mx[k]) = k == axis ? (Math.Min(a0, a1), Math.Max(a0, a1)) : (c[k] - r, c[k] + r);
        var b = Detail(mn, mx, color, finish, paintable, shape, side);
        if (glow)
            b!["paintable"] = false;
        p.Add(b);
    }

    /// <summary>
    /// Round bolt heads evenly round a circle about <paramref name="axis"/> through <paramref name="center"/>, standing
    /// <paramref name="height"/> out along <paramref name="sign"/> from the face at center[axis]. <paramref name="count"/> 0 or less:
    /// one about every 35 cm of the circle, 8 to 24.
    /// </summary>
    public static void BoltRing(Part p, double[] center, int axis, int sign, double radius, double boltRadius = 0.022, double height = 0.020, int count = 0, double phase = 0.5, string? side = null)
    {
        if (count <= 0)
            count = Math.Clamp((int)Math.Round(2 * Math.PI * radius / 0.35), 8, 24);
        var (u, v) = ((axis + 1) % 3, (axis + 2) % 3);
        for (var k = 0; k < count; k++)
        {
            var a = (k + phase) * 2 * Math.PI / count;
            var at = (double[])center.Clone();
            at[u] += radius * Math.Cos(a);
            at[v] += radius * Math.Sin(a);
            Cyl(p, axis, at, boltRadius, center[axis], center[axis] + sign * height, Machined, "steel", segments: 8, sign: sign, side: side);
        }
    }

    /// <summary>A row of round bolt heads from <paramref name="from"/> to <paramref name="to"/>, about one a <paramref name="pitch"/>, standing out along <paramref name="normalAxis"/>.</summary>
    public static void BoltRow(Part p, double[] from, double[] to, int normalAxis, int sign, double pitch = 0.28, double boltRadius = 0.018, double height = 0.018, string? side = null)
    {
        var len = Math.Sqrt((to[0] - from[0]) * (to[0] - from[0]) + (to[1] - from[1]) * (to[1] - from[1]) + (to[2] - from[2]) * (to[2] - from[2]));
        var n = Math.Max(2, (int)Math.Round(len / pitch) + 1);
        for (var k = 0; k < n; k++)
        {
            var t = n == 1 ? 0.5 : (double)k / (n - 1);
            var at = new[] { from[0] + (to[0] - from[0]) * t, from[1] + (to[1] - from[1]) * t, from[2] + (to[2] - from[2]) * t };
            Cyl(p, normalAxis, at, boltRadius, at[normalAxis], at[normalAxis] + sign * height, Machined, "steel", segments: 8, sign: sign, side: side);
        }
    }

    /// <summary>
    /// A sloped armour plate: a convex hull through <paramref name="corners"/> (4 to 32 points, the part's frame), paintable
    /// <c>painted plating</c> by default. A hull is the only shape that lies at any angle; a pressed (run-time sized) part can't carry one.
    /// </summary>
    public static void ArmourFacet(Part p, IReadOnlyList<double[]> corners, string color = Armour, string finish = "painted plating", bool paintable = true, string? side = null)
    {
        if (corners.Count is < 4 or > 32)
            throw new InvalidOperationException($"WeaponLook.ArmourFacet: {corners.Count} corners (4 to 32)");
        var mn = new[] { corners.Min(q => q[0]), corners.Min(q => q[1]), corners.Min(q => q[2]) };
        var mx = new[] { corners.Max(q => q[0]), corners.Max(q => q[1]), corners.Max(q => q[2]) };
        var pts = new List<object?>();
        foreach (var q in corners)
            pts.Add(Py.L(Py.Round(q[0], 4), Py.Round(q[1], 4), Py.Round(q[2], 4)));
        var b = Box(mn, mx, color, detail: true, shape: Kw(("shape", "hull"), ("points", pts))) ?? throw new InvalidOperationException("WeaponLook.ArmourFacet: the hull's box was refused");
        b["finish"] = finish;
        if (!paintable)
            b["paintable"] = false;
        if (side is not null)
            b["side"] = side;
        p.Add(b);
    }

    /// <summary>
    /// Modelled hazard stripes: alternating yellow and dark boxes filling <paramref name="mn"/>..<paramref name="mx"/>, cut across
    /// <paramref name="stripeAxis"/> every <paramref name="stripePitch"/> (at least two, a yellow at each end).
    /// </summary>
    public static void HazardStripes(Part p, double[] mn, double[] mx, int stripeAxis, double stripePitch = 0.09, string? side = null)
    {
        var len = mx[stripeAxis] - mn[stripeAxis];
        var n = Math.Max(3, (int)Math.Round(len / stripePitch) | 1); // (odd: yellow at both ends)
        var w = len / n;
        if (w < MinThick)
            throw new InvalidOperationException($"WeaponLook.HazardStripes: {n} stripes in {len:0.###} m are under {MinThick} m");
        for (var k = 0; k < n; k++)
        {
            var a = (double[])mn.Clone();
            var b = (double[])mx.Clone();
            a[stripeAxis] = mn[stripeAxis] + k * w;
            b[stripeAxis] = mn[stripeAxis] + (k + 1) * w;
            if (k % 2 == 1)
            {
                // (the dark stripe sits a little back, so the yellow and dark faces never share a plane)
                for (var q = 0; q < 3; q++)
                    if (q != stripeAxis)
                    {
                        a[q] += ZOff / 2;
                        b[q] -= ZOff / 2;
                    }
            }
            Add(p, a, b, k % 2 == 0 ? HazardY : HazardK, k % 2 == 0 ? "hazard paint" : "dirty steel", side: side);
        }
    }

    /// <summary>An ordnance band round a cylinder about <paramref name="axis"/>: a terracotta band from lo to hi, thin brass lips at its ends, each a step proud of the host.</summary>
    public static void AmmoBandCyl(Part p, double[] center, int axis, double hostRadius, double lo, double hi, int segments = 16, string? side = null)
    {
        var lip = Math.Max(MinThick, (hi - lo) * 0.12);
        Cyl(p, axis, center, hostRadius + 0.005, lo + lip, hi - lip, Ordnance, "worn paint", segments: segments, side: side);
        Cyl(p, axis, center, hostRadius + 0.009, lo, lo + lip, Bronze, "brass", segments: segments, side: side);
        Cyl(p, axis, center, hostRadius + 0.009, hi - lip, hi, Bronze, "brass", segments: segments, side: side);
    }

    /// <summary>An ordnance band on a box's face: a terracotta strip over <paramref name="mn"/>..<paramref name="mx"/> on that face, standing <see cref="ZOff"/> out.</summary>
    public static void AmmoBandBox(Part p, double[] mn, double[] mx, int normalAxis, int sign, string? side = null)
    {
        var a = (double[])mn.Clone();
        var b = (double[])mx.Clone();
        var face = sign > 0 ? mx[normalAxis] : mn[normalAxis];
        (a[normalAxis], b[normalAxis]) = sign > 0 ? (face - 0.004, face + ZOff + 0.012) : (face - ZOff - 0.012, face + 0.004);
        Add(p, a, b, Ordnance, "worn paint", side: side);
    }

    /// <summary>
    /// A stepped barrel from <paramref name="breech"/> along <paramref name="axis"/> (sign the muzzle's way): a reinforced rear sleeve,
    /// the tube, a soot-dark tip and a dark bore, and on request cooling rings or a fume extractor. The length is given, never derived.
    /// </summary>
    public static void BarrelProfile(Part p, double[] breech, double boreRadius, double length, int axis = 2, int sign = -1, bool coolingRibs = false, bool fumeExtractor = false, int segments = 16, string? side = null)
    {
        var r = Math.Max(boreRadius * 1.6, boreRadius + 0.016); // (the tube's outer radius: a wall of at least 16 mm)
        double At(double t) => breech[axis] + sign * length * t;
        Cyl(p, axis, breech, r * 1.35, At(0), At(0.28), Gunmetal, "steel", segments: segments, sign: sign, side: side); // (the rear sleeve)
        Cyl(p, axis, breech, r * 1.42, At(0.27), At(0.30), Machined, "steel", segments: segments, sign: sign, side: side); // (its locking nut)
        Cyl(p, axis, breech, r, At(0.29), At(0.91), Gunmetal, "steel", inner: boreRadius / r, segments: segments, sign: sign, side: side); // (the tube)
        Cyl(p, axis, breech, r * 1.03, At(0.90), At(1), Soot, "soot", inner: boreRadius / (r * 1.03), segments: segments, sign: sign, side: side); // (the soot-dark tip, its bore open)
        if (fumeExtractor)
            Cyl(p, axis, breech, r * 1.4, At(0.50), At(0.60), Gunmetal, "steel", segments: segments, sign: sign, side: side);
        if (coolingRibs)
            for (var k = 0; k < 4; k++)
                Cyl(p, axis, breech, r * 1.18, At(0.36 + k * 0.08), At(0.36 + k * 0.08) + sign * Math.Max(MinThick, length * 0.02), Machined, "steel", segments: segments, sign: sign, side: side);
    }

    /// <summary>
    /// A muzzle brake (Neon's sheet 3) on a barrel tip along z: a machined collar clamping the barrel, a gunmetal baffle block
    /// 2.2 r wide and 1.8 r high from <paramref name="z0"/> to the muzzle at <paramref name="z1"/> (sign the muzzle's way), soot-dark
    /// blast ports in pairs either side between steel ribs, and a dark bore ring on its face. <paramref name="r"/>: the barrel's outer radius.
    /// </summary>
    public static void MuzzleBrake(Part p, double x, double y, double r, double z0, double z1, int sign = -1, int ports = 2, string? side = null)
    {
        var len = Math.Abs(z1 - z0);
        var (hw, hh) = (Math.Max(1.1 * r, r + MinThick), Math.Max(0.9 * r, r * 0.9));
        double Z(double t) => z0 + sign * len * t;
        Cyl(p, 2, [x, y, 0], r * 1.15, Z(-0.04), Z(0.18), Machined, "steel", segments: 16, sign: sign, side: side); // (the collar, 4 % back over the barrel)
        var core = Kw(("shape", "bevel"), ("radius", Math.Round(Math.Min(hw, hh) * 0.25, 3)));
        Add(p, [x - hw * 0.8, y - hh, Math.Min(Z(0.16), Z(1))], [x + hw * 0.8, y + hh, Math.Max(Z(0.16), Z(1))], Gunmetal, "steel", shape: core); // (the core)
        for (var k = 0; k < ports; k++)
        {
            var (a, b) = (0.26 + k * 0.7 / ports, 0.26 + (k + 0.6) * 0.7 / ports);
            foreach (var sx in new[] { -1, 1 })
            {
                Add(p, [x + sx * hw * 0.8 - sx * 0.004, y - hh * 0.6, Math.Min(Z(a), Z(b))], [x + sx * hw * 0.8 + sx * 0.012, y + hh * 0.6, Math.Max(Z(a), Z(b))], Soot, "soot", side: side); // (a blast port's dark back)
                var rib = b + 0.1 / ports;
                Add(p, [x + sx * hw * 0.8 - sx * 0.004, y - hh * 0.95, Math.Min(Z(b), Z(Math.Min(rib, 0.98)))], [x + sx * hw + sx * 0.0, y + hh * 0.95, Math.Max(Z(b), Z(Math.Min(rib, 0.98)))], Machined, "steel", side: side); // (a baffle rib)
            }
        }
        Cyl(p, 2, [x, y, 0], r * 0.62, z1 - sign * 0.012, z1 + sign * 0.004, Soot, "soot", inner: 0.6, segments: 16, sign: sign, side: side); // (the bore ring on its face)
    }

    /// <summary>
    /// A recoil buffer (Neon's sheet 4): one or two recuperator tubes along z at height <paramref name="y"/>, each with brass glands at its
    /// ends, on a dark bracket under them, and a thin copper balance line between a pair. <paramref name="xs"/>: the tubes' x.
    /// </summary>
    public static void RecoilBuffer(Part p, double[] xs, double y, double r, double z0, double z1, double bracketY, string? side = null)
    {
        var (lo, hi) = (Math.Min(z0, z1), Math.Max(z0, z1));
        Add(p, [xs.Min() - r * 0.8, bracketY, lo + 0.03], [xs.Max() + r * 0.8, y, hi - 0.03], Frame, "dirty steel", side: side); // (the bracket, under the tubes' middles)
        foreach (var x in xs)
        {
            Cyl(p, 2, [x, y, 0], r, lo + 0.012, hi - 0.012, Machined, "steel", segments: 12, side: side);
            Cyl(p, 2, [x, y, 0], r * 1.25, lo, lo + Math.Max(MinThick, 0.03), Bronze, "brass", segments: 12, side: side);
            Cyl(p, 2, [x, y, 0], r * 1.25, hi - Math.Max(MinThick, 0.03), hi, Bronze, "brass", segments: 12, side: side);
        }
        if (xs.Length > 1)
            Add(p, [xs.Min(), y + r * 0.9, (lo + hi) / 2 - 0.008], [xs.Max(), y + r * 0.9 + MinThick, (lo + hi) / 2 + 0.008], Copper, "copper", side: side); // (the balance line)
    }

    /// <summary>
    /// A status pip: a small glow lamp (at most 3.5 cm) sunk in a dark square bezel on a face, its middle <paramref name="faceCenter"/>
    /// on the face plane, facing along <paramref name="normalAxis"/>.
    /// </summary>
    public static void StatusPip(Part p, double[] faceCenter, int normalAxis, int sign, string glowColor = PipReady, double size = 0.032, string? side = null)
    {
        size = Math.Min(size, 0.035);
        var bezel = size + 0.024;
        var a = new double[3];
        var b = new double[3];
        for (var k = 0; k < 3; k++)
            (a[k], b[k]) = k == normalAxis ? (faceCenter[k] - 0.004 * sign, faceCenter[k] + 0.014 * sign) : (faceCenter[k] - bezel / 2, faceCenter[k] + bezel / 2);
        Add(p, a, b, HazardK, "dirty steel", side: side);
        for (var k = 0; k < 3; k++)
            (a[k], b[k]) = k == normalAxis ? (faceCenter[k] + 0.004 * sign, faceCenter[k] + 0.020 * sign) : (faceCenter[k] - size / 2, faceCenter[k] + size / 2);
        var lamp = Detail(a, b, glowColor, "steel", shape: Kw(("glow", true)), side: side);
        lamp!["paintable"] = false;
        p.Add(lamp);
    }

    /// <summary>
    /// A bolted mounting flange on a face: a dark frame round a recessed middle (open, or a plate set back), with a bolt at each corner
    /// and along the long sides. It breaks a blank works face (a generator's, an autoloader's, a hoist's).
    /// </summary>
    public static void MountingFlange(Part p, double[] faceCenter, int normalAxis, int sign, double width, double height, double depth = 0.06, bool openCenter = false, string? side = null)
    {
        var (u, v) = ((normalAxis + 1) % 3, (normalAxis + 2) % 3);
        var rim = Math.Max(MinThick * 2, Math.Min(width, height) * 0.12);
        var face = faceCenter[normalAxis];
        void Bar(double u0, double u1, double v0, double v1, double out0, double out1, string col, string fin)
        {
            var a = new double[3];
            var b = new double[3];
            (a[u], b[u]) = (faceCenter[u] + u0, faceCenter[u] + u1);
            (a[v], b[v]) = (faceCenter[v] + v0, faceCenter[v] + v1);
            (a[normalAxis], b[normalAxis]) = (face + sign * out0, face + sign * out1);
            Add(p, a, b, col, fin, side: side);
        }
        var (hw, hh) = (width / 2, height / 2);
        Bar(-hw, hw, hh - rim, hh, -0.004, depth, Frame, "dirty steel");
        Bar(-hw, hw, -hh, -hh + rim, -0.004, depth, Frame, "dirty steel");
        Bar(-hw, -hw + rim, -hh + rim + 0.003, hh - rim - 0.003, -0.004, depth - 0.004, Frame, "dirty steel");
        Bar(hw - rim, hw, -hh + rim + 0.003, hh - rim - 0.003, -0.004, depth - 0.004, Frame, "dirty steel");
        if (!openCenter)
            Bar(-hw + rim + 0.003, hw - rim - 0.003, -hh + rim + 0.003, hh - rim - 0.003, -0.004, Math.Max(MinThick - 0.004, depth * 0.4), ArmourTrim, "worn paint");
        foreach (var (bu, bv) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
        {
            var at = (double[])faceCenter.Clone();
            at[u] += bu * (hw - rim / 2);
            at[v] += bv * (hh - rim / 2);
            Cyl(p, normalAxis, at, Math.Min(0.022, rim * 0.35), face + sign * depth, face + sign * (depth + 0.016), Machined, "steel", segments: 8, sign: sign, side: side);
        }
    }

    /// <summary>
    /// A louvre bank on a face: a dark bolted surround, a soot backing set back and <paramref name="slats"/> stepped slats across it,
    /// each thinner than the surround so no face meets another.
    /// </summary>
    public static void LouverBank(Part p, double[] faceCenter, int normalAxis, int sign, double width, double height, double depth = 0.08, int slats = 6, string? side = null)
    {
        var (u, v) = ((normalAxis + 1) % 3, (normalAxis + 2) % 3);
        var face = faceCenter[normalAxis];
        var rim = Math.Max(MinThick * 1.5, Math.Min(width, height) * 0.08);
        double[] Lo(double du, double dv, double o) { var a = (double[])faceCenter.Clone(); a[u] += du; a[v] += dv; a[normalAxis] = face + sign * o; return a; }
        var (hw, hh) = (width / 2, height / 2);
        Add(p, Lo(-hw + rim, -hh + rim, -0.004), Lo(hw - rim, hh - rim, 0.012), Soot, "soot", side: side); // (the backing)
        Add(p, Lo(-hw, hh - rim, -0.004), Lo(hw, hh, depth), Frame, "dirty steel", side: side);
        Add(p, Lo(-hw, -hh, -0.004), Lo(hw, -hh + rim, depth), Frame, "dirty steel", side: side);
        Add(p, Lo(-hw, -hh + rim + 0.003, -0.004), Lo(-hw + rim, hh - rim - 0.003, depth - 0.004), Frame, "dirty steel", side: side);
        Add(p, Lo(hw - rim, -hh + rim + 0.003, -0.004), Lo(hw, hh - rim - 0.003, depth - 0.004), Frame, "dirty steel", side: side);
        slats = Math.Max(2, slats);
        var pitch = (height - 2 * rim) / slats;
        for (var k = 0; k < slats; k++)
        {
            var v0 = -hh + rim + k * pitch + pitch * 0.2;
            Add(p, Lo(-hw + rim + 0.003, v0, 0.016), Lo(hw - rim - 0.003, v0 + Math.Max(MinThick, pitch * 0.55), depth - 0.015), Frame, "dirty steel", side: side);
        }
    }

    /// <summary>A round optic on a face: a steel sun-hood tube standing out <paramref name="hoodDepth"/>, a dark inside, a blue glass lens set back in it.</summary>
    public static void OpticLens(Part p, double[] faceCenter, int normalAxis, int sign, double radius, double hoodDepth = 0.06, int segments = 12, string? side = null)
    {
        var face = faceCenter[normalAxis];
        Cyl(p, normalAxis, faceCenter, radius, face - sign * 0.004, face + sign * hoodDepth, Machined, "steel", inner: 0.82, segments: segments, sign: sign, side: side);
        Cyl(p, normalAxis, faceCenter, radius * 0.8, face - sign * 0.004, face + sign * 0.012, Soot, "soot", segments: segments, sign: sign, side: side);
        var shape = Kw(("shape", "cylinder"), ("segments", segments), ("front", Sign(normalAxis, sign)));
        var a = new double[3];
        var b = new double[3];
        for (var k = 0; k < 3; k++)
            (a[k], b[k]) = k == normalAxis ? (Math.Min(face + sign * 0.012, face + sign * (hoodDepth - 0.012)), Math.Max(face + sign * 0.012, face + sign * (hoodDepth - 0.012))) : (faceCenter[k] - radius * 0.72, faceCenter[k] + radius * 0.72);
        var lens = Box(a, b, Optic, detail: true, glass: true, shape: shape)!;
        lens["finish"] = "glass";
        lens["paintable"] = false;
        if (side is not null)
            lens["side"] = side;
        p.Add(lens);
    }
}
