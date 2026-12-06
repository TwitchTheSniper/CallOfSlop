using System.Globalization;
using CallOfSlop.PartKit.Generators;

namespace CallOfSlop;

/// <summary>How a turret's guns elevate (Weapon Designer brief 1, 2026-12-05): each kind is a generated pivot piece (TurretPieces.cs).</summary>
public enum PivotKind : byte
{
    Cradle, // two arms, the pivot at the gun's mount point (its balance), -10 to 70 deg by default
    Fork, // tall arms, the pivot at the breech, up to 90 deg
    Ball, // the gun through a ball in a thick front plate, -10 to 20 deg by default
    Fixed, // no swing: the gun held at one set angle, the ring alone aims it
}

/// <summary>A turret's gunhouse style (Weapon Designer brief 1): the shell round the pivot and guns, shaped round their swept envelope.</summary>
public enum HouseStyle : byte
{
    Slab, // upright walls and a flat roof (the shipped Gunhouse's look)
    Wedge, // a sloped front glacis and cheeks
    Faceted, // chamfered edges, cheeks angled in
    Shield, // a front plate and short wings only, the back open
    Low, // a low armoured base, the gun carried above it
    None, // no gunhouse
}

/// <summary>A gun's body measured from its bottom socket (m): across, tall, its body's front and back along z (-z ahead), its muzzle, its mass and barrel radius.</summary>
public readonly record struct GunBody(float W, float H, float Front, float Back, float Muzzle, float Mass, float BarrelR, float FeedW, float Seat = 0); // (Seat: the receiver's own width, where a splitter is wider)

/// <summary>
/// Everything a turret derives from its gun (brief 1: "the turret builds itself round the gun"): the pivot, the gunhouse, the floor, the
/// ring, the trunk class and the socket. All metres in the floor's frame (y up from the floor's deck, -z ahead, the turret's axis at x 0 z 0),
/// the pivot's axis at (0, <see cref="Hp"/>, 0). Pure: the gun's own numbers (catalogue defs read, never made) and constants only, so it may
/// run off the game thread as <see cref="WeaponDesign.TurretReach"/> does.
/// </summary>
public sealed class TurretFit
{
    public GunBody Gun;
    public int N; // guns side by side
    public float K; // the gun's size against the shipped Autocannon's (0.32 m across, 0.3 m tall): the pivot's and the house's details scale by it
    public float Half; // half a gun's pitch across (its half width and half the spacing)
    public float Hs; // half the guns' span, a feed included: the arms stand outside it
    public PivotKind Kind;
    public float Hp, LeafZ, Min, Max; // the axis height, the first gun's bottom socket's z (from the axis), the limits (deg)
    public float ElevKg, Torque, Speed, PivotKg, PivotHealth, Power;
    public float MantZ0, MantZ1, MantHalf, MantUp, MantDown, BallR;
    public HouseStyle Style;
    public float Wi, Wo, Wall, Roof, Back, Front, SlotBack, Slot, LowTop, Low;
    public bool Sight, Hatch, Vents;
    public int Trunk; // 0, 1, 2: the trunk, floor neck and own ring's class (S, M, L)
    public int RingCm;
    public float FloorR, HouseZs;
    public int D; // the round socket (m)
    public float Swept, BodyR, Reach; // the swept radius with the barrels, without them; the muzzle's reach ahead of the axis
    public float RingNeed, RingRating; // (N m)
    public string? Why; // why it can't be built (the limiting piece named), null: it can
    public string Limit = ""; // what sets the socket's size, in words

    public float LeafX => -(N - 1) * Half; // (the first gun's middle: the pair or row centred on the axis)
}

public sealed partial class WeaponDesign
{
    // ---- Brief 1: no turret size; the turret derives from the gun -------------------------------------------------------------

    public const int GunsMost = 4;
    public const int SpacingMostCm = 100;
    public static readonly string[] PivotNames = ["cradle", "fork", "ball", "fixed"];
    public static readonly string[] PivotWords = ["Trunnion cradle", "High-angle fork", "Ball mantlet", "Fixed elevation"];
    public static readonly string[] HouseNames = ["slab", "wedge", "faceted", "shield", "low", "none"];
    public static readonly string[] HouseWords = ["Slab", "Wedge", "Faceted", "Shield", "Low mount", "None"];

    /// <summary>A pivot kind's default limits and the band each limit may be set in (deg).</summary>
    public static (int Min, int Max, int MinLo, int MinHi, int MaxLo, int MaxHi) PivotBand(PivotKind k) => k switch
    {
        PivotKind.Fork => (-5, 90, -15, 0, 45, 90),
        PivotKind.Ball => (-10, 20, -15, 0, 0, 20), // (its swing capped so the breech stays under a low roof)
        PivotKind.Fixed => (0, 0, -10, 85, -10, 85),
        _ => (ShipWorksParts.TrunnionMin, ShipWorksParts.TrunnionMax, -20, 0, 30, 80),
    };

    public int TurretGuns = 1; // a turret's guns side by side (1 to GunsMost)
    public int SpacingCm; // a turret's gap between guns (cm)
    public PivotKind Pivot = PivotKind.Cradle;
    public int ElevMin = ShipWorksParts.TrunnionMin, ElevMax = ShipWorksParts.TrunnionMax; // (a fixed mount's angle: both)
    public HouseStyle House = HouseStyle.Slab;
    public int BustleCm; // the gunhouse's rear bustle, past what the guns need (cm)
    public int ArmourMm; // the gunhouse's plate (mm; 0: 40 mm times the gun's scale)
    public bool Sight = true, Hatch = true, Vents = true;
    public int FitPin; // a round socket the turret must fit (m; 0: off): anything that would outgrow it is refused by name

    /// <summary>No cap on the guns' swing (<see cref="CapMin"/>, <see cref="CapMax"/>).</summary>
    public const int NoCap = 999;

    /// <summary>
    /// How far the gunhouse lets the guns swing (deg; Sean, 2026-12-06: "allow turrets to be built when the gun armor limits it, just limit
    /// the overall traversal of the gun to match the gun house"): the check's sweep sets them (WeaponDesignCheck.Run), the pivot is made
    /// to the asked range cut to them, and the design file keeps them, so a socket's turret is built capped without a check.
    /// </summary>
    public int CapMin = -NoCap, CapMax = NoCap;

    /// <summary>Does the gunhouse cut the guns' swing short of what was asked?</summary>
    public bool Capped => Mount == WeaponMount.Turret && Pivot != PivotKind.Fixed && (CapMin > ElevMin || CapMax < ElevMax);

    /// <summary>The swing the pivot is made to (deg): the asked range, cut to the gunhouse's cap.</summary>
    public (int Min, int Max) SwingBuilt => Pivot == PivotKind.Fixed ? (ElevMin, ElevMin) : (Math.Min(ElevMax, Math.Max(ElevMin, CapMin)), Math.Max(ElevMin, Math.Min(ElevMax, CapMax)));

    /// <summary>Is this turret the shipped Module Turret S's or M's catalogue build (the catalogue pivot, gunhouse and floor, so old data and the works' presets stay)? An Autocannon, or a kit gun the catalogue seat takes (as wide as 2 GunHalf, splitter and all: the Assembled starts), one or two, on the default cradle in a Slab house or none.</summary>
    public bool CatalogueTurret => Mount == WeaponMount.Turret && (Kit == null ? Gun == "Autocannon" : KitSeats()) && TurretGuns is 1 or 2 && SpacingCm == 0 && Pivot == PivotKind.Cradle
        && ElevMin == ShipWorksParts.TrunnionMin && ElevMax == ShipWorksParts.TrunnionMax && House is HouseStyle.Slab or HouseStyle.None && BustleCm == 0 && ArmourMm == 0 && Sight && Hatch && Vents && !Capped;

    private bool KitSeats()
    {
        var g = Body(); // (a receiver the catalogue seat takes, no side feed, and a pair's splitters no wider than their receivers)
        return g.W <= 2 * ShipWorksParts.GunHalf + 1e-3f && g.FeedW == 0 && (TurretGuns == 1 || g.Seat <= 0 || g.W <= g.Seat + 1e-3f);
    }

    /// <summary>The gun's body, as it stands on its bottom socket: a catalogue gun's solid boxes (its wide ones the body, the rest its barrel), or a kit's receiver scaled from its pattern's catalogue receiver and its barrel.</summary>
    public GunBody Body()
    {
        if (Mount == WeaponMount.Launcher)
            return LaunchBody(); // (a turreted launcher's box: WeaponDesign.Launch.cs)
        if (Kit is { } k)
        {
            var die = ReceiverDie;
            if (die?.Pattern(k.Pattern) is not { } p || ReceiverBody(k.Pattern, KitBoreMm) is not { } blank)
                return new GunBody(0.32f, 0.3f, -0.35f, 0.35f, -1.25f, 140, 0.06f, 0);
            var like = p.Like;
            var (sx, sy, sz) = (blank.W / (float)p.Preset.W, blank.H / (float)p.Preset.H, blank.L / (float)p.Preset.L);
            var bottom = Array.Find(like.Sockets, s => s.Name == "bottom").At;
            var lo = (like.BoundsMin - bottom) * new System.Numerics.Vector3(sx, sy, sz);
            var hi = (like.BoundsMax - bottom) * new System.Numerics.Vector3(sx, sy, sz);
            var w = hi.X - lo.X;
            var seat = w;
            var h = hi.Y;
            var back = hi.Z;
            if (k.Action.Length > 0 && ConstructParts.Find(k.Action) is { } ad)
                back += ad.BoundsMax.Z - ad.BoundsMin.Z;
            if (k.Optic.Length > 0 && ConstructParts.Find(k.Optic) is { } sd)
                h += sd.BoundsMax.Y - sd.BoundsMin.Y;
            var feed = 0f;
            if (k.Feed.Length > 0 && ConstructParts.Find(k.Feed) is { } fd)
            {
                // (a feed on the receiver's side, about its middle: a tall drum or tube stands above it and past its ends as the guns lift)
                feed = fd.BoundsMax.X - fd.BoundsMin.X;
                var (fh, fl, zc) = (fd.BoundsMax.Y - fd.BoundsMin.Y, fd.BoundsMax.Z - fd.BoundsMin.Z, (lo.Z + hi.Z) / 2);
                h = MathF.Max(h, hi.Y / 2 + fh / 2 + 0.02f);
                back = MathF.Max(back, zc + fl / 2 + 0.02f);
            }
            if (k.Fitting.Length > 0 && ConstructParts.Find(k.Fitting) is { } xd) // (on a side: as wide out as a feed, the wider of the two)
            {
                feed = MathF.Max(feed, xd.BoundsMax.X - xd.BoundsMin.X);
                h = MathF.Max(h, hi.Y / 2 + (xd.BoundsMax.Y - xd.BoundsMin.Y) / 2 + 0.02f);
            }
            var muzzle = lo.Z - KitBarrelM;
            if (k.Splitter.Length > 0 && ConstructParts.Find(k.Splitter) is { } sp)
            {
                muzzle -= sp.BoundsMax.Z - sp.BoundsMin.Z;
                w = MathF.Max(w, sp.BoundsMax.X - sp.BoundsMin.X + 0.02f); // (the splitter and its barrels pass the roof slot and the next gun)
                h = MathF.Max(h, hi.Y / 2 + (sp.BoundsMax.Y - sp.BoundsMin.Y) / 2 + 0.02f); // (an over-under or a tower stands tall)
            }
            if (k.Muzzle.Length > 0 && ConstructParts.Find(k.Muzzle) is { } md)
                muzzle -= md.BoundsMax.Z - md.BoundsMin.Z;
            var br = BarrelOf(k.Pattern, KitBoreMm, k.Barrel).Across / 200f;
            var mass = like.Mass * sx * sy * sz + k.Barrels * MathF.PI * br * br * KitBarrelM * 7850 * 0.4f;
            return new GunBody(w, h, lo.Z, back, muzzle, mass, br, feed, seat);
        }
        var d = ConstructParts.Find(Gun);
        var bi = d == null ? -1 : Array.FindIndex(d.Sockets, s => s.Name == "bottom");
        if (d == null || bi < 0)
            return new GunBody(0.32f, 0.3f, -0.35f, 0.35f, -1.25f, 140, 0.06f, 0);
        var at = d.Sockets[bi].At;
        var (mnx, mxx) = (float.MaxValue, float.MinValue);
        for (var i = 0; i < d.SolidBoxes; i++)
            (mnx, mxx) = (MathF.Min(mnx, d.Boxes[i].Center.X - d.Boxes[i].Half.X), MathF.Max(mxx, d.Boxes[i].Center.X + d.Boxes[i].Half.X));
        var wide = mxx - mnx;
        float front = 0, rear = 0, top = 0, muz = 0, bar = 0;
        for (var i = 0; i < d.SolidBoxes; i++)
        {
            var b = d.Boxes[i];
            var (lo, hi) = (b.Center - b.Half - at, b.Center + b.Half - at);
            top = MathF.Max(top, hi.Y);
            muz = MathF.Min(muz, lo.Z);
            if (2 * b.Half.X >= 0.6f * wide)
                (front, rear) = (MathF.Min(front, lo.Z), MathF.Max(rear, hi.Z));
            else
                bar = MathF.Max(bar, b.Half.X);
        }
        return new GunBody(wide, top, front, rear, muz, d.Mass, bar > 0 ? bar : 0.05f, 0);
    }

    private static float Rnd(float v, float step = 0.001f) => MathF.Round(v / step) * step;

    /// <summary>Every point of a gun (corners in y, z from the axis) turned through the limits: the lowest and highest y, the furthest back z, and the furthest back z of what rises past <paramref name="over"/>.</summary>
    private static (float LoY, float HiY, float BackZ, float RiseZ, float HiYBehind) Sweep(ReadOnlySpan<(float Y, float Z)> pts, float min, float max, float over, float behind)
    {
        float loY = float.MaxValue, hiY = float.MinValue, backZ = float.MinValue, riseZ = float.MinValue, hiBehind = float.MinValue;
        var steps = Math.Max(1, (int)MathF.Ceiling((max - min) / 2));
        for (var n = 0; n <= steps; n++)
        {
            var a = (min + (max - min) * n / steps) * MathF.PI / 180;
            var (c, s) = (MathF.Cos(a), MathF.Sin(a));
            foreach (var (y, z) in pts)
            {
                var (y1, z1) = (y * c - z * s, y * s + z * c); // (up is the muzzle rising: -z ahead)
                loY = MathF.Min(loY, y1);
                hiY = MathF.Max(hiY, y1);
                backZ = MathF.Max(backZ, z1);
                if (y1 > over)
                    riseZ = MathF.Max(riseZ, z1);
                if (z1 > behind)
                    hiBehind = MathF.Max(hiBehind, y1);
            }
        }
        return (loY, hiY, backZ, riseZ, hiBehind);
    }

    private TurretFit? _fit;
    private string _fitKey = "";

    /// <summary>The turret's derived pieces (a turret design only): worked out on a change of what it is built from, else the last.</summary>
    public TurretFit Fit()
    {
        var key = string.Create(CultureInfo.InvariantCulture, $"{Gun}|{(Kit is { } kk ? $"{kk.Pattern},{kk.BoreCm},{kk.BoreMm},{kk.Calibres},{kk.Barrel},{kk.Splitter},{kk.Action},{kk.Feed},{kk.Muzzle},{kk.Optic},{kk.Fitting}" : "")}|{TurretGuns}|{SpacingCm}|{Pivot}|{ElevMin}|{ElevMax}|{House}|{BustleCm}|{ArmourMm}|{Sight}{Hatch}{Vents}|{FitPin}|{RingCm}|{Serves}|{Loader}|{Ready}|{ReadyX}|{CapMin},{CapMax}|{LaunchFitKey}");
        if (_fit != null && key == _fitKey)
            return _fit;
        var f = MakeFit();
        (_fit, _fitKey) = (f, key);
        return f;
    }

    private TurretFit MakeFit()
    {
        var f = new TurretFit { Gun = Body(), N = Math.Clamp(TurretGuns, 1, GunsMost), Kind = Pivot, Style = House };
        var g = f.Gun;
        var k = f.K = LaunchTurret ? MathF.Max(0.5f, g.H / 0.6f) : MathF.Max(0.25f, MathF.Max(g.W / 0.32f, g.H / 0.30f)); // (a launcher's box is wide and light for its size: its pieces go by its height)
        var cat = CatalogueTurret;
        f.Half = Rnd((g.W + SpacingCm / 100f) / 2);
        f.Hs = f.N * f.Half + (f.N > 1 || g.FeedW > 0 ? g.FeedW : 0);
        (f.Min, f.Max) = Pivot == PivotKind.Fixed ? (ElevMin, ElevMin) : (ElevMin, ElevMax);
        // The pivot: where the gun's bottom socket sits from the axis, so its middle is on it, then the axis high enough for the breech to clear the floor.
        var hh = g.H / 2;
        f.LeafZ = Pivot == PivotKind.Fork ? Rnd(-g.Back - 0.02f * k) : 0;
        if (Pivot == PivotKind.Ball)
        {
            // A ball mantlet (look check, 2026-12-05): the ball round the receiver's front, the barrel out through it and the receiver
            // close behind, so one gun's house is short enough for a 2 m socket. The ball takes the receiver's front where it can (a
            // row's balls no wider than their pitch); else the receiver stands just behind the plate, clear of it through the swing.
            var ballLeast = MathF.Max(1.6f * g.BarrelR, 0.12f * k) + 0.02f * k;
            var hw = MathF.Min(g.W, g.Seat > 0 ? g.Seat : g.W) / 2;
            var want = MathF.Max(ballLeast, 0.92f * MathF.Sqrt(hw * hw + hh * hh) + 0.02f * k);
            f.BallR = Rnd(f.N > 1 ? MathF.Max(ballLeast, MathF.Min(want, f.Half - 0.005f)) : want);
            var a = MathF.Max(MathF.Abs(f.Min), MathF.Abs(f.Max)) * MathF.PI / 180;
            var plate = 0.1f * k; // (the front plate's half thickness: ShipWorksParts.TurretPivot's)
            var through = hh * MathF.Cos(a) + plate * MathF.Sin(a) <= f.BallR - 0.01f * k && hw <= f.BallR + (f.N - 1) * f.Half;
            f.LeafZ = Rnd((through ? 0.02f * k : (plate + hh * MathF.Sin(a)) / MathF.Cos(a) + 0.02f * k) - g.Front);
        }
        Span<(float, float)> body = [(-hh, f.LeafZ + g.Front), (hh, f.LeafZ + g.Front), (-hh, f.LeafZ + g.Back), (hh, f.LeafZ + g.Back)];
        var sw = Sweep(body, f.Min, f.Max, float.MaxValue, float.MaxValue);
        f.Hp = cat ? (float)ShipWorksParts.TrunnionH : Rnd(MathF.Max(0.5f * k, -sw.LoY + 0.06f * k + 0.05f));
        // Its motor: by curves through the shipped S (one Autocannon: 5000 N m, 60 deg/s) and M (two: 10000 N m, 45 deg/s) on the elevating mass.
        f.ElevKg = f.N * g.Mass;
        var m = MathF.Max(0.05f, f.ElevKg / 140f);
        f.Torque = MathF.Round(5000 * m * (Pivot == PivotKind.Fork ? 1.4f : 1) / 50) * 50;
        f.Speed = MathF.Round(Math.Clamp(60 * MathF.Pow(m, -0.415f), 5, 120));
        f.PivotKg = MathF.Round(120 * MathF.Pow(m, 1.115f) * (Pivot == PivotKind.Fork ? 1.3f : Pivot == PivotKind.Fixed ? 0.7f : 1), 1);
        f.PivotHealth = MathF.Round(900 * m);
        f.Power = MathF.Round(10 * m, 1);
        // The mantlet (a cradle's, a fork's, a fixed mount's): as wide as the guns, 0.15 m (scaled) ahead of their bodies.
        f.MantHalf = Rnd(f.N * f.Half);
        f.MantUp = Rnd(0.19f * k);
        f.MantDown = Rnd(0.17f * k);
        f.MantZ0 = Pivot == PivotKind.Ball ? -0.06f * k : Rnd(f.LeafZ + g.Front - 0.15f * k);
        f.MantZ1 = Rnd(f.MantZ0 - 0.14f * k);
        // The gunhouse round the guns' swing: its front at the mantlet's, its back past the breech's furthest reach, its roof over what stays under it.
        f.Wall = ArmourMm > 0 ? ArmourMm / 1000f : Rnd(0.04f * k);
        var pedOut = f.Hs + 0.165f * k;
        f.Wi = Rnd(pedOut + 0.035f * k);
        f.Wo = Rnd(f.Wi + f.Wall);
        f.Slot = Rnd(MathF.Max(f.MantHalf, f.Hs) + 0.03f * k); // (the roof slot over the guns and their outer feeds: a tube or drum lifts with them)
        f.Front = Pivot == PivotKind.Ball ? Rnd(0.1f * k + 0.003f) : Rnd(f.MantZ1 + 0.02f * k);
        var roofOver = (f.N == 1 ? 0.30f : 0.34f) * k;
        f.SlotBack = Pivot == PivotKind.Ball ? f.Front : Rnd(0.14f * k);
        var rise = Sweep(body, f.Min, f.Max, roofOver - f.Wall - 0.02f * k, f.SlotBack);
        if (Pivot != PivotKind.Ball && rise.RiseZ > f.SlotBack - 0.03f * k)
            f.SlotBack = Rnd(rise.RiseZ + 0.03f * k); // (what lifts through the roof lifts through its slot)
        var behind = Sweep(body, f.Min, f.Max, float.MaxValue, f.SlotBack);
        var roofRel = MathF.Max(roofOver, behind.HiYBehind + 0.05f * k + f.Wall);
        f.Roof = cat ? (float)(ShipWorksParts.TrunnionH + (f.N == 1 ? 0.30 : 0.34)) : Rnd(f.Hp + roofRel);
        f.Back = Rnd(MathF.Max((f.N == 1 ? 0.75f : 0.95f) * k, sw.BackZ + 0.1f * k + f.Wall) + BustleCm / 100f);
        if (f.Back < f.SlotBack + 0.2f * k)
            f.Back = Rnd(f.SlotBack + 0.2f * k);
        if (House == HouseStyle.Faceted)
            for (var i = 0; i < 4; i++)
            {
                // (a faceted roof's edges are cut by c down (ShipWorksParts.TurretHouse's rule): the house stands tall enough that a breech
                // swinging up behind the back cut passes under it)
                var c = MathF.Min(0.25f * f.Roof, f.Wo - f.Slot - 0.02f * k);
                if (c < 2 * f.Wall)
                    break;
                var hb = Sweep(body, f.Min, f.Max, float.MaxValue, f.Back - c - 0.02f * k).HiYBehind;
                var need = f.Hp + hb + 0.03f * k + c;
                if (hb == float.MinValue || f.Roof >= need - 1e-4f)
                    break;
                f.Roof = Rnd(need + 0.005f);
            }
        // The low front plate under the mantlet's lowest sweep (the shipped house's 0.19 m), and a low mount's base under the gun's.
        Span<(float, float)> mant = [(-f.MantDown, f.MantZ1), (-f.MantDown, f.MantZ0)];
        var ms = Sweep(mant, f.Min, f.Max, float.MaxValue, float.MaxValue);
        f.LowTop = Pivot == PivotKind.Ball ? Rnd(f.Hp + MathF.Max(f.BallR + 0.15f * k, roofOver)) // (a ball mantlet's plate top: the house's brow stands on it)
            : Rnd(MathF.Max(0.03f * k, f.Hp + ms.LoY - 0.03f * k));
        f.Low = Rnd(MathF.Max(0.1f * k, f.Hp + sw.LoY - 0.04f * k));
        if (House == HouseStyle.Low) // (a low mount's skirt: its sides up to just under the pivot's hubs; the front under the guns' swing)
            f.LowTop = Rnd(MathF.Max(f.Low, f.Hp - 0.15f * k));
        (f.Sight, f.Hatch, f.Vents) = (Sight, Hatch, Vents);
        // The trunk's class from the guns it serves, the ring the least that takes it and carries the house, widened for torque.
        f.Trunk = f.N <= 1 ? 0 : f.N == 2 ? 1 : 2;
        var least = RingPresetCm(f.Trunk);
        var carry = (int)MathF.Ceiling(1.25f * 2 * f.Wo * 100 / RingStepCm - 1e-3f) * RingStepCm;
        f.RingCm = Math.Max(cat ? least : Math.Max(least, carry), RingCm); // (the catalogue house sits on its own ring)
        // The swept radii: the house's (and the floor's) body, and the barrels' reach ahead.
        var houseFront = Pivot == PivotKind.Ball ? -f.BallR : f.MantZ1;
        var bodyR = House == HouseStyle.None ? MathF.Sqrt(f.Hs * f.Hs + MathF.Max(f.LeafZ + g.Back, -(f.LeafZ + g.Front)) * MathF.Max(f.LeafZ + g.Back, -(f.LeafZ + g.Front)))
            : MathF.Sqrt(f.Wo * f.Wo + MathF.Max(f.Back, -houseFront) * MathF.Max(f.Back, -houseFront));
        f.BodyR = Rnd(bodyR);
        f.Reach = Rnd(-(f.LeafZ + g.Muzzle));
        f.Swept = Rnd(MathF.Sqrt(f.Hs * f.Hs + MathF.Max(f.Reach, f.Back) * MathF.Max(f.Reach, f.Back)));
        f.FloorR = cat ? (float)(0.8 * ShipWorksParts.RingR[f.Trunk]) : Rnd(MathF.Max(0.8f * f.RingCm / 200f, f.Wo));
        // The ring's torque: what spins the turret up against what the shipped S asks of its Ring S (12 kN m), by mass and reach.
        var mass = f.ElevKg + f.PivotKg + HouseKg(f) + 80;
        f.RingNeed = 12000 * 0.8f * mass / 640f * MathF.Max(f.Reach, 0.5f) / 1.25f;
        while (!cat && RingRatingOf(f.RingCm) < f.RingNeed && f.RingCm + RingStepCm <= 80 * 4)
            f.RingCm += RingStepCm;
        // (a ring past the trunk class's own takes the next class's trunk, floor neck and catalogue ring: a stretched ring's taller body would meet the works)
        while (!cat && f.Trunk < 2 && f.RingCm > RingPresetCm(f.Trunk) && RingCm == 0)
        {
            f.Trunk++;
            f.RingCm = Math.Max(f.RingCm, RingPresetCm(f.Trunk));
        }
        f.RingRating = RingRatingOf(f.RingCm);
        f.HouseZs = cat ? (float)Math.Round(0.5 * ShipWorksParts.RingR[f.Trunk], 2) : Rnd(MathF.Max((float)Math.Round(0.5 * ShipWorksParts.RingR[f.Trunk], 2), 0.2f * k + 0.05f), 0.01f); // (behind the pivot's base plate)
        // The socket: the smallest round one that takes the ring, the house's swing, the loader and ready magazine in its hole.
        var side = ModuleSocketTable.Current.Side;
        var serves = LoaderServes;
        f.D = 0;
        for (var d = 1; d <= 4 && f.D == 0; d++)
        {
            var hole = ModuleSocketParts.PlugHole(d) - ShipWorksParts.TrunkT[f.Trunk] / 2;
            string? why = f.RingCm > 80 * d ? $"the {f.RingCm / 100f:0.0#} m ring (a ring takes at most 80% of its socket)" : f.BodyR > d / 2f + side ? (LaunchTurret ? "the box's swing" : House == HouseStyle.None ? "the guns' swing" : "the gunhouse's swing")
                : Loader && LoaderBlank(serves).L / 100.0 > hole + 1e-6 ? "the Autoloader" : Ready && ReadyDepth + 0.005 > hole + 1e-6 ? "the ready magazine" : null;
            if (why == null)
                f.D = d;
            else
                f.Limit = why;
        }
        if (f.D == 0)
        {
            f.D = 4;
            f.Why = $"{f.Limit} outgrows the biggest round socket (4 m): {(LaunchTurret ? "a shorter missile or fewer cells across" : "a smaller gun, fewer guns or a slimmer gunhouse")}";
        }
        else if (FitPin > 0 && f.D > FitPin)
            f.Why = $"{f.Limit} outgrows a {FitPin} m socket: it needs a Round Module Socket {f.D} m";
        else if (FitPin > f.D)
            (f.D, f.Limit) = (FitPin, "the pin");
        if (cat && TurretGuns == 2)
            f.D = Math.Max(f.D, 3); // (the shipped M stands on 3 m)
        return f;
    }

    /// <summary>A ring's torque rating at <paramref name="cm"/> across: the catalogue S, M and L's (12, 36, 100 kN m) through log of across.</summary>
    public static float RingRatingOf(int cm)
    {
        var lx = MathF.Log(cm);
        var i = cm > RingPresetCm(1) ? 1 : 0;
        var (x0, x1) = (MathF.Log(RingPresetCm(i)), MathF.Log(RingPresetCm(i + 1)));
        var t = (lx - x0) / (x1 - x0);
        return MathF.Exp(MathF.Log(ShipWorksParts.RingTorque[i]) + t * (MathF.Log(ShipWorksParts.RingTorque[i + 1]) - MathF.Log(ShipWorksParts.RingTorque[i])));
    }

    /// <summary>The gunhouse's plate area times its thickness, at the shipped S's 300 kg for its own.</summary>
    public static float HouseKg(TurretFit f)
    {
        if (f.Style == HouseStyle.None)
            return 0;
        var len = f.Back - f.Front;
        var tall = f.Style == HouseStyle.Low ? f.Low : f.Roof;
        var area = f.Style switch
        {
            HouseStyle.Shield => 2 * f.Wo * tall + 2 * 0.3f * f.K * tall,
            HouseStyle.Low => 2 * len * tall + 2 * 2 * f.Wo * tall + 2 * f.Wo * len * 0.3f,
            _ => 2 * len * tall + 2 * f.Wo * tall + 2 * f.Wo * len,
        };
        return MathF.Round(area * f.Wall * 7850 * 0.33f, 1);
    }


    private static int Mm(float m) => (int)MathF.Round(m * 1000);

    /// <summary>
    /// The turret's pivot, gunhouse (null: none), floor and spacer (null: none) as part names: the catalogue Gun Trunnion, Gunhouse and Turret
    /// Floor for the shipped build (<see cref="CatalogueTurret"/>), else pieces made to the gun (TurretPieces' keys).
    /// </summary>
    public string?[] TurretParts()
    {
        var f = Fit();
        if (CatalogueTurret)
        {
            var sz = TurretGuns == 2 ? "M" : "S";
            return [$"Gun Trunnion {sz}", House == HouseStyle.None ? null : $"Gunhouse {sz}", $"Turret Floor {sz}", null];
        }
        var g = f.Gun;
        var kpm = (int)MathF.Round(f.K * 1000);
        var pivot = TurretPieces.PivotKey(new PartKit.Generators.PivotSpec((int)f.Kind, f.N, Mm(f.Half), Mm(f.Hs), kpm, Mm(f.Hp), Mm(f.LeafZ), Mm(g.H), SwingBuilt.Min, SwingBuilt.Max, // (the gunhouse's cap on the swing, if any: the house stays made to the asked range)
            Math.Max(1, (int)MathF.Round(f.ElevKg)), Mm(f.MantZ0), LaunchTurret ? -1 : Mm(f.BallR))); // (a launcher's box: no mantlet across its front)
        string? house = null;
        if (f.Style != HouseStyle.None)
            house = TurretPieces.HouseKey(new PartKit.Generators.HouseSpec((int)f.Style, (f.Sight ? 1 : 0) | (f.Hatch ? 2 : 0) | (f.Vents ? 4 : 0) | (f.Kind == PivotKind.Ball ? 8 : 0), f.N, kpm,
                Mm(f.Wi), Mm(f.Wall), Mm(f.Slot), Mm(f.Roof), Mm(f.Back), Mm(f.Front), Mm(f.SlotBack), Mm(f.LowTop), Mm(f.Low), Mm(f.HouseZs)));
        var floor = TurretPieces.FloorKey(new PartKit.Generators.FloorSpec(f.Trunk, f.RingCm * 5, Mm(f.FloorR), Mm(f.HouseZs)));
        string? spacer = null;
        var gapMm = Mm(2 * f.Half - (g.Seat > 0 ? g.Seat : g.W)); // (the receivers stand 2 Half apart, centre to centre)
        if (f.N > 1 && gapMm >= 5)
            spacer = TurretPieces.SpacerKey(new PartKit.Generators.SpacerSpec(gapMm, Math.Max(20, Mm(g.H * 0.5f)), Math.Max(20, Mm(MathF.Min(g.Back, -g.Front) * 1.2f))));
        return [pivot, house, floor, spacer];
    }

    /// <summary>The turret's numbers in words for the designer: the socket it needs and why, the swept radius, the ring, the pivot.</summary>
    public string FitWords()
    {
        var f = Fit();
        var inv = CultureInfo.InvariantCulture;
        return string.Create(inv, $"Needs a Round Module Socket {f.D} m ({(f.Limit.Length > 0 && f.Limit != "the pin" ? $"set by {f.Limit}" : f.Limit == "the pin" ? "pinned" : "its ring")}); sweeps {f.Swept:0.00} m round its axis ({f.BodyR:0.00} m without its barrels). Ring {f.RingCm / 100f:0.0#} m, rated {f.RingRating / 1000f:0.#} kN m (needs {f.RingNeed / 1000f:0.#}). Pivot axis {f.Hp:0.00} m up, {SwingBuilt.Min:0} to {SwingBuilt.Max:0} deg{(Capped ? $" (the gunhouse stops it short of {f.Min:0} to {f.Max:0})" : "")}, {f.Torque:0} N m at {f.Speed:0} deg/s.");
    }

    /// <summary>The turret's trunk class (0 S, 1 M, 2 L): from the guns it serves.</summary>
    public int Trunk => Mount == WeaponMount.Turret || LaunchTurret ? Fit().Trunk : Size == 'M' ? 1 : 0;
}
