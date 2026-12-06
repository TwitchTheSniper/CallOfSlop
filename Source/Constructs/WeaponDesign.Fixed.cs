using System.Globalization;
using CallOfSlop.PartKit.Generators;

namespace CallOfSlop;

/// <summary>
/// What a fixed mount made to its gun derives from it (Weapon Designer brief G1, 2026-12-06: "the mount is made to what the player builds"):
/// a hardpoint's plug and bed, a casemate's collar, ball and plug, a spinal mount's cradle and round plug. Metres; pure but for the
/// catalogue defs it reads (never makes), like <see cref="TurretFit"/>.
/// </summary>
public sealed class FixedFit
{
    public GunBody Gun;
    public int N; // guns
    public float K; // the gun's size against an Autocannon's
    public int W, L; // a square plug's cells across and along (a hardpoint's, a casemate's square)
    public int D; // a spinal mount's round plug (m)
    public BedSpec Bed; // a hardpoint's bed
    public CasemateSpec Case; // a casemate's cradle and yoke
    public float CollarH; // a casemate's collar over the plug's face: its well's depth
    public SpinalSpec Spinal; // a spinal mount's cradle
    public float Depth; // the socket depth it wants (m)
    public float Span, Length; // a hardpoint's row across and its guns' length (m)
    public float Clear; // a spinal gun's muzzle past the plug's face (m)
    public string? Why; // why it can't be built, null: it can
    public bool Short; // refused only as its barrel is too short (a bigger bore is no worse: the bore slider's search)
    public string Limit = ""; // what set the plug's size
}

public sealed partial class WeaponDesign
{
    /// <summary>Is this a fixed gun mount made to a gun built from pieces (brief G1)? Whole guns keep their catalogue mounts (the shipped Module Spinal S, the Ship Designer's hardpoint of Cannons).</summary>
    public bool Fitted => Kit != null && Mount is WeaponMount.Hardpoint or WeaponMount.Casemate or WeaponMount.Spinal;

    /// <summary>A casemate's collar over the plug's face (m): its well's depth, so the lip meets the hull.</summary>
    public float CollarHeight => Fitted ? FixedFit().CollarH : (float)FixedMountParts.CollarH(Size == 'M' ? 1 : 0);

    /// <summary>The most guns a casemate's ball holds.</summary>
    public const int CasemateMost = 2;

    /// <summary>The square plugs the part kit builds, smallest first (w across, l along; w &lt;= l).</summary>
    public static readonly (int W, int L)[] SquarePlugs = [(1, 1), (1, 2), (1, 3), (2, 2), (2, 3), (3, 3)];

    /// <summary>The plugs a fitted mount may be pinned to (<see cref="FitPin"/> 1 to this; 0: the smallest it fits): a hardpoint's squares, a casemate's sides, a spinal mount's round plugs (m).</summary>
    public static int FixedPins(WeaponMount m) => m switch
    {
        WeaponMount.Hardpoint => SquarePlugs.Length,
        WeaponMount.Casemate => ModuleSocketTable.BuiltSide,
        WeaponMount.Spinal => 4,
        _ => 0,
    };

    /// <summary>A pinned plug in words ("2x3", "2x2", "2 m round").</summary>
    public static string FixedPinWords(WeaponMount m, int pin) => m switch
    {
        WeaponMount.Hardpoint => $"{SquarePlugs[pin - 1].W}x{SquarePlugs[pin - 1].L}",
        WeaponMount.Casemate => $"{pin}x{pin}",
        _ => $"{pin} m round",
    };

    private FixedFit? _fixed;
    private string? _fixedKey;

    /// <summary>The fixed mount made to this design's gun (cached by its choices).</summary>
    public FixedFit FixedFit()
    {
        var k = Kit;
        var key = string.Create(CultureInfo.InvariantCulture, $"{Mount}|{(k != null ? $"{k.Pattern},{k.BoreCm},{k.BoreMm},{k.Calibres},{k.Barrel},{k.Splitter},{k.Action},{k.Feed},{k.Muzzle},{k.Optic},{k.Fitting}" : Gun)}|{TurretGuns}|{SpacingCm}|{Box}|{FitPin}");
        if (_fixed != null && key == _fixedKey)
            return _fixed;
        var f = new FixedFit { Gun = Body(), N = Math.Max(1, TurretGuns) };
        f.K = MathF.Max(0.25f, MathF.Max(f.Gun.W / 0.32f, f.Gun.H / 0.30f));
        switch (Mount)
        {
            case WeaponMount.Hardpoint:
                FitHardpoint(f);
                break;
            case WeaponMount.Casemate:
                FitCasemate(f);
                break;
            case WeaponMount.Spinal:
                FitSpinal(f);
                break;
        }
        (_fixed, _fixedKey) = (f, key);
        return f;
    }

    private static float AmmoBoxW => ConstructParts.Find("Ammo Box") is { } d ? d.BoundsMax.X - d.BoundsMin.X : 0.3f;

    /// <summary>
    /// A hardpoint: its guns side by side on a bed of recoil saddles, each gun's feed on its left and its Ammo Box (if any) on its right;
    /// the plug the smallest the part kit builds whose room takes the row across and the guns from breech to muzzle along.
    /// </summary>
    private void FitHardpoint(FixedFit f)
    {
        var g = f.Gun;
        var k = f.K;
        if (f.N > GunsMost)
        {
            f.Why = $"a hardpoint carries 1 to {GunsMost} guns side by side";
            return;
        }
        var clamp = 0.08f * MathF.Min(2, k); // (the saddle's clamp cheeks either side)
        var one = g.W + g.FeedW + (Box ? AmmoBoxW : 0) + clamp;
        var pitch = one + SpacingCm / 100f;
        f.Span = (f.N - 1) * pitch + one + 0.12f;
        // The seat: the guns' bottoms over the plate, high enough that a feed hanging below the receiver clears it.
        var hang = 0f;
        if (Kit is { Feed.Length: > 0 } kf && ConstructParts.Find(kf.Feed) is { } fd)
            hang = (fd.BoundsMax.Y - fd.BoundsMin.Y) / 2 - g.H / 2;
        if (Box && ConstructParts.Find("Ammo Box") is { } bd) // (an ammo box on the gun's side, about its middle: as a feed)
            hang = MathF.Max(hang, (bd.BoundsMax.Y - bd.BoundsMin.Y) / 2 - g.H / 2);
        var seat = MathF.Max(0.08f * MathF.Max(1, k), hang + 0.04f);
        var buffer = 0.14f * k;
        f.Length = g.Back - g.Muzzle + buffer + 0.08f;
        var side = ModuleSocketTable.Current.Side;
        foreach (var (w, l) in FitPin > 0 && FitPin <= SquarePlugs.Length ? SquarePlugs[(FitPin - 1)..FitPin] : SquarePlugs)
            if (f.Span <= w + 2 * side - 0.004f && f.Length <= l + 2 * side - 0.004f)
            {
                (f.W, f.L) = (w, l);
                break;
            }
        if (f.W == 0 && FitPin > 0)
        {
            var (pw, pl) = SquarePlugs[Math.Clamp(FitPin, 1, SquarePlugs.Length) - 1];
            f.Why = f.Span > pw + 2 * side - 0.004f ? $"the row of guns is {f.Span:0.00} m across: it outgrows the pinned {pw}x{pl} plug; fewer guns, closer, or a bigger plug"
                : $"the gun is {f.Length:0.00} m from breech to muzzle: it outgrows the pinned {pw}x{pl} plug; a shorter barrel or a bigger plug";
            return;
        }
        if (f.W == 0)
        {
            f.Why = f.Span > 3 + 2 * side ? $"the row of guns is {f.Span:0.00} m across: the biggest square plug (3x3) takes 3 m; fewer guns, closer, or a smaller receiver"
                : $"the gun is {f.Length:0.00} m from breech to muzzle: the biggest square plug (3x3) takes 3 m; a shorter barrel or a smaller receiver";
            return;
        }
        f.Limit = f.Span > f.Length - 1e-3f ? "the row of guns" : "the guns' length";
        // The guns' bottom sockets: the row centred on the plug, their length centred along it (the buffer behind), as the bed's frame is the plug's middle.
        var zSock = -(g.Back + buffer + g.Muzzle) / 2;
        var len = MathF.Max(0.1f, g.Back - g.Front); // (the saddle as long as the gun's body: its buffer stands out behind it)
        f.Bed = new BedSpec(f.N, Mm(pitch), Mm(g.Seat > 0 ? g.Seat : g.W), Mm(g.H), Mm(len), Mm(zSock), Mm(seat), Mm((g.Front + g.Back) / 2),
            (Kit is { Feed.Length: > 0 } ? 1 : 0) | (Box || Kit is { Fitting.Length: > 0 } ? 2 : 0)); // (a feed on the gun's left, a box or a fitting on its right: FittedHardpointText)
        f.Depth = 0;
    }

    /// <summary>
    /// A casemate: its guns stand on the yoke's breeches by their backs, up through the ball, out of the plug's face; the pivot near the
    /// receiver's front, the ball round the guns there, the collar round the breech's swing, its top a whole socket depth step over the
    /// face (the lip at the hull), the plug the smallest square that takes the collar.
    /// </summary>
    private void FitCasemate(FixedFit f)
    {
        var g = f.Gun;
        var k = f.K;
        if (f.N > CasemateMost)
        {
            f.Why = $"a casemate's ball holds 1 or {CasemateMost} guns";
            return;
        }
        if (f.N > 1 && Box)
        {
            f.Why = "two guns in one ball stand side to side, where an ammo box goes: feed them from the ship (no ammo box), or one gun";
            return;
        }
        var swing = FixedMountParts.Swing;
        var sin = MathF.Sin(swing * MathF.PI / 180);
        // (a pair: the second gun on the first's right side, a spacer between them as a turret's row; the yaw axis between them)
        var seatW = g.Seat > 0 ? g.Seat : g.W;
        var pitch = f.N > 1 ? seatW + SpacingCm / 100f : 0;
        var across = pitch + g.W + 2 * g.FeedW; // (the guns' width across x, their feeds on the outer sides)
        var body = MathF.Max(0.2f, g.Back - g.Front);
        var r = MathF.Max(0.2f, (across / 2 + 0.05f) / 0.74f);
        r = MathF.Max(r, (g.H / 2 + 0.05f) / 0.74f);
        // The ball at the hull's face (the look check): its middle a quarter of its radius under the lip, its top proud of it; the guns'
        // bodies inside the collar under it, their fronts just over the pivot inside the ball, so only ball and barrels show at the face.
        var post = 0.06f;
        var sockLeast = 0.12f * Math.Clamp(k, 1, 1.5f);
        var under = body * 0.92f;
        var lip = MathF.Max(0.05f, 0.25f * r);
        var step = ModuleSocketTable.Current.DepthStep;
        var h = MathF.Ceiling((sockLeast + post + under + lip) / step - 1e-3f) * step;
        var hp = h - lip;
        var sock = hp - under - post;
        var breech = sock + post;
        // (the guns' bodies under the pivot swing both ways at once, pitch then yaw: the farthest corner, x or z, off the axis at full swing)
        var half = MathF.Max(across / 2, g.H / 2);
        var cos = MathF.Cos(swing * MathF.PI / 180);
        var far = 0f;
        void Corner(float across1, float y) // (a point across1 off the yoke's axis, y over the pivot, swung both ways at once: yaw about z, then pitch about x)
        {
            var (x1, y1) = (across1 * cos + MathF.Abs(y) * sin, MathF.Abs(y) * cos);
            var z1 = across1 * cos + MathF.Abs(y1) * sin;
            far = MathF.Max(far, MathF.Max(x1, z1));
        }
        Corner(half, breech - hp); // (the guns' bodies, their feeds on the outer sides)
        Corner(half, -0.05f);
        Corner(pitch / 2 + 0.07f, sock - hp); // (the post's foot)
        foreach (var (off, along) in ReceiverCorners()) // (every box of the receiver, its details too: a shell receiver's breech lever stands out past its bounds)
            Corner(pitch / 2 + off, MathF.Min(0, breech + along - hp));
        var ci = MathF.Max(r + 0.1f, far + 0.06f);
        var co = ci + 0.06f + 0.04f;
        var d = 0;
        for (var s = FitPin > 0 ? FitPin : 1; s <= (FitPin > 0 ? FitPin : ModuleSocketTable.BuiltSide) && d == 0; s++)
            if (2 * co <= s - 0.19f) // (the collar stands on the plug's face between its corner lugs, each 9 cm in from the edge)
                d = s;
        if (d == 0 && FitPin > 0)
        {
            f.Why = $"its collar is {2 * co:0.00} m square: it outgrows the pinned {FitPin}x{FitPin} plug; one gun, a smaller receiver or a bigger plug";
            return;
        }
        if (d == 0)
        {
            f.Why = $"its collar is {2 * co:0.00} m square: the biggest square plug (3x3) takes 3 m; one gun, or a smaller receiver";
            return;
        }
        // (a deep collar takes a bigger square: a socket's well is at most twice its short side deep)
        while (FitPin == 0 && d < ModuleSocketTable.BuiltSide && h > ModuleSocketTable.Current.MostDepth(d) + 1e-3f)
            d++;
        if (h > ModuleSocketTable.Current.MostDepth(d) + 1e-3f)
        {
            f.Why = $"its collar stands {h:0.00} m: a {d}x{d} socket's well is at most {ModuleSocketTable.Current.MostDepth(d):0.00} m deep; a shorter receiver";
            return;
        }
        (f.W, f.L, f.CollarH, f.Depth) = (d, d, h, h);
        f.Limit = "its collar";
        var arm = hp - breech;
        var torque = (int)Math.Clamp(MathF.Round(g.Mass * f.N * MathF.Max(0.3f, arm) * 9.81f * 3 / 50) * 50, 2000, 80000);
        var speed = (int)Math.Clamp(MathF.Round(30 / MathF.Sqrt(MathF.Max(1, g.Mass * f.N / 200))), 8, 30);
        f.Case = new CasemateSpec(f.N, Mm(ci), Mm(hp), Mm(sock), Mm(post), Mm(r), Mm(lip), swing, Mm(pitch), torque, speed);
    }

    /// <summary>
    /// A kit receiver's box corners as (how far off its axis, how far up from its "back" socket), the axis a casemate's gun stands on
    /// (GunBody's height runs from its bottom socket, and a shell receiver's breech lever poked out of the collar at full swing).
    /// </summary>
    private IEnumerable<(float Off, float Along)> ReceiverCorners()
    {
        if (Kit == null || ConstructParts.Find(KitReceiver()) is not { } d)
            yield break;
        var back = Array.FindIndex(d.Sockets, s => s.Name == "back");
        if (back < 0)
            yield break;
        var at = d.Sockets[back].At;
        foreach (var b in d.Boxes)
        {
            var (lo, hi) = (b.Center - b.Half - at, b.Center + b.Half - at);
            var off = MathF.Max(MathF.Max(-lo.X, hi.X), MathF.Max(-lo.Y, hi.Y));
            yield return (off, MathF.Max(0, -hi.Z)); // (the box's end nearest the back: the farthest from the pivot over it)
        }
    }

    /// <summary>A spacer between a casemate's two guns standing apart (null: none), as a turret's row has.</summary>
    private string? CasemateSpacer()
    {
        var f = FixedFit();
        var g = f.Gun;
        var gapMm = Mm(f.Case.PitchMm / 1000f - (g.Seat > 0 ? g.Seat : g.W));
        return f.N > 1 && gapMm >= 5 ? TurretPieces.SpacerKey(new SpacerSpec(gapMm, Math.Max(20, Mm(g.H * 0.5f)), Math.Max(20, Mm(MathF.Min(g.Back, -g.Front) * 1.2f)))) : null;
    }

    /// <summary>The least a spinal gun's muzzle clears the plug's face by (m): past its blast collar.</summary>
    public const float SpinalClear = 0.3f;

    /// <summary>
    /// A spinal mount: the gun on the cradle's breech by its back, up between the rails and out of the plug's face; the cradle as deep
    /// as the gun's body and a little of its barrel, its rails round the gun and its feed, its blast collar round the barrel; the round
    /// plug the smallest whose hole the rails pass.
    /// </summary>
    private void FitSpinal(FixedFit f)
    {
        var g = f.Gun;
        var k = f.K;
        if (f.N > 1)
        {
            f.Why = "a spinal mount carries one gun";
            return;
        }
        var body = MathF.Max(0.2f, g.Back - g.Front);
        var depth = body + 0.3f;
        f.Clear = (g.Back - g.Muzzle) - depth; // (the muzzle past the face)
        var gap = MathF.Max(0.12f, g.W + 2 * g.FeedW + 0.04f);
        var rail = MathF.Max(0.05f, 0.08f * MathF.Min(2, k));
        var deep = MathF.Max(0.2f, g.H + 0.08f);
        var collar = MathF.Max(0.5f, (g.BarrelR * 2.2f + 0.04f) / 0.215f);
        var o = gap / 2 + rail;
        for (var s = FitPin > 0 ? FitPin : 1; s <= (FitPin > 0 ? FitPin : 4) && f.D == 0; s++)
            if (o + 0.07f <= ModuleSocketParts.PlugHole(s) && deep / 2 + 0.06f <= ModuleSocketParts.PlugHole(s) && 0.25f * collar <= s * 0.5f - 0.05f)
                f.D = s;
        if (f.D == 0 && FitPin > 0)
        {
            f.Why = $"its cradle is {2 * (o + 0.07f):0.00} m across: it outgrows the pinned {FitPin} m round plug's hole; a smaller receiver or a bigger plug";
            return;
        }
        if (f.D == 0)
        {
            f.Why = $"its cradle is {2 * (o + 0.07f):0.00} m across: the biggest round plug's (4 m) hole is narrower; a smaller receiver";
            return;
        }
        f.Depth = MathF.Ceiling((depth + 0.37f) / ModuleSocketTable.Current.DepthStep - 1e-3f) * ModuleSocketTable.Current.DepthStep;
        var reachD = f.D;
        while (FitPin == 0 && f.D < 4 && f.Clear > ModuleSocketTable.DefaultAbove(f.D) - 0.05f)
            f.D++; // (a long barrel takes a bigger plug: its muzzle inside the socket's room above, twice its width as set)
        if (f.Clear > ModuleSocketTable.DefaultAbove(f.D) - 0.05f)
        {
            f.Why = $"its barrel reaches {f.Clear:0.00} m past the hull: a {f.D} m round socket's room above is {ModuleSocketTable.DefaultAbove(f.D):0.#} m; a shorter barrel";
            return;
        }
        while (FitPin == 0 && f.D < 4 && f.Depth > ModuleSocketTable.Current.MostDepth(f.D) + 1e-3f)
            f.D++; // (a long cradle takes a bigger plug: a socket is at most twice its width deep)
        if (f.Depth > ModuleSocketTable.Current.MostDepth(f.D) + 1e-3f)
        {
            f.Why = $"its cradle hangs {f.Depth:0.00} m back: a {f.D} m round socket is at most {ModuleSocketTable.Current.MostDepth(f.D):0.00} m deep; a shorter receiver";
            return;
        }
        if (f.Clear < SpinalClear)
        {
            f.Short = true;
            f.Why = $"its barrel ends {(f.Clear < 0 ? $"{-f.Clear:0.00} m inside the hull" : $"only {f.Clear:0.00} m past the hull")}: a spinal gun's muzzle clears the plug's face by {SpinalClear:0.0} m; a longer barrel";
            return;
        }
        f.Limit = f.D > reachD ? $"the barrel's reach: a socket's room above is twice its width, so {f.Clear:0.00} m out takes a {f.D} m plug" : "its cradle";
        var kg = (int)MathF.Round(220 * depth / (float)ShipWorksParts.CradleD * MathF.Max(0.5f, k));
        f.Spinal = new SpinalSpec(Mm(depth), Mm(gap), Mm(rail), Mm(deep), (int)MathF.Round(collar * 1000), Math.Max(20, kg));
    }

    /// <summary>
    /// The barrel lengths (calibres) a fitted mount takes, from the die's <paramref name="least"/> to <paramref name="most"/>: a hardpoint's no
    /// longer than its biggest plug's length takes (brief G1 lifts the old room cap), a spinal gun's long enough to clear the hull.
    /// </summary>
    private (int Least, int Most) FittedLengths(int least, int most)
    {
        var k = Kit!;
        var across = Math.Max(1, BarrelOf(k.Pattern, KitBoreMm, k.Barrel).Across) / 100f;
        var f = FixedFit();
        switch (Mount)
        {
            case WeaponMount.Hardpoint:
            {
                var rest = f.Length - KitBarrelM; // (the gun without its barrel, and the saddle's buffer)
                var fits = (int)MathF.Floor((3 + 2 * ModuleSocketTable.Current.Side - 0.004f - rest) / across + 1e-3f);
                return (least, Math.Max(least - 1, Math.Min(most, fits)));
            }
            case WeaponMount.Spinal:
            {
                var g = f.Gun;
                var depth = MathF.Max(0.2f, g.Back - g.Front) + 0.3f;
                var rest = g.Back - g.Muzzle - KitBarrelM;
                var need = (int)MathF.Ceiling((depth + SpinalClear - rest) / across - 1e-3f);
                var reach = (int)MathF.Floor((depth + ModuleSocketTable.DefaultAbove(4) - 0.05f - rest) / across + 1e-3f); // (inside the biggest round socket's room above)
                most = Math.Max(least - 1, Math.Min(most, reach));
                return need <= most ? (Math.Max(least, need), most) : (least, most); // (past the die's longest: FixedFit says why)
            }
        }
        return (least, most);
    }

    /// <summary>The fixed mount's pieces made to its gun: a hardpoint's bed, a casemate's cradle and yoke, a spinal cradle (null where it has none).</summary>
    public (string? Bed, string? Cradle, string? Yoke, string? Spinal) FixedParts()
    {
        var f = FixedFit();
        return Mount switch
        {
            WeaponMount.Hardpoint => (TurretPieces.BedKey(f.Bed), null, null, null),
            WeaponMount.Casemate => (null, TurretPieces.CasemateKey(false, f.Case), TurretPieces.CasemateKey(true, f.Case), null),
            WeaponMount.Spinal => (null, null, null, TurretPieces.SpinalKey(f.Spinal)),
            _ => (null, null, null, null),
        };
    }

    /// <summary>Why a fitted fixed mount can't be built (null: it can).</summary>
    private string? FixedRefusal()
    {
        if (SpacingCm < 0 || SpacingCm > SpacingMostCm)
            return $"the guns stand 0 to {SpacingMostCm} cm apart";
        if (TurretGuns < 1)
            return "it carries at least one gun";
        if (FitPin < 0 || FitPin > FixedPins(Mount))
            return $"a {MountNames[(int)Mount]} is pinned to one of {FixedPins(Mount)} plugs, or none";
        var f = FixedFit();
        if (f.Why != null)
            return f.Why;
        var (bed, cradle, yoke, spinal) = FixedParts();
        foreach (var piece in new[] { bed, cradle, yoke, spinal })
            if (piece != null && TurretPieces.Parse(piece) == null)
                return $"a piece of its mount can't be made: {piece}";
        return null;
    }

    /// <summary>The kit's receiver (and its action) and pieces on a socket, the gun standing on it by its back (a casemate's breech, a spinal cradle's): the action first, the receiver on its front.</summary>
    private int KitByBack(List<string> steps, int on, string socket)
    {
        var k = Kit!;
        if (k.Action.Length > 0)
        {
            steps.Add(Step(k.Action, on, socket, "back"));
            steps.Add(Step(KitReceiver(), steps.Count - 1, "front", "back", KitConfig()));
        }
        else
            steps.Add(Step(KitReceiver(), on, socket, "back", KitConfig()));
        return steps.Count - 1;
    }

    /// <summary>A fitted hardpoint's blueprint: its bed on the plug's middle, the guns on its saddles by their bottoms, each gun's pieces.</summary>
    private string FittedHardpointText(string? about, string by)
    {
        var f = FixedFit();
        var steps = new List<string> { PlugStep(ModTag.Turret), Step(FixedParts().Bed!, 0, ModuleSocketParts.CentreTop(W, L), "base") };
        var guns = new List<int>();
        for (var g = 0; g < f.N; g++)
        {
            steps.Add(Step(KitReceiver(), 1, $"g{g}", "bottom", KitConfig()));
            guns.Add(steps.Count - 1);
        }
        if (Box)
            foreach (var g in guns.ToArray())
                steps.Add(Step("Ammo Box", g, "right", "left", Kit!.Ammo.Length > 0 ? $", \"config\": {{ \"ammoType\": \"{Kit.Ammo}\" }}" : ""));
        foreach (var g in guns.ToArray())
            KitSteps(steps, g, "left", fitSide: Box ? null : "right");
        return Blueprint(Name, Words(about ?? About(), $"Fit it to a {SocketName} in Proud style, its guns' line clear: they fire along the socket's -z. Run the ship's ammo feed into the plate's Ammo A.", by),
            SquareModule("turret"), steps, guns, guns);
    }

    /// <summary>A fitted casemate's blueprint: the cradle on the plug's middle, the yoke on its leaf, the guns on its breeches by their backs, each gun's pieces.</summary>
    private string FittedCasemateText(double depth, string? about, string by)
    {
        var f = FixedFit();
        var (_, cradle, yoke, _) = FixedParts();
        var steps = new List<string> { PlugStep(ModTag.Turret), Step(cradle!, 0, ModuleSocketParts.CentreTop(W, W), "base"), Step(yoke!, 1, "yoke", "base") };
        var guns = new List<int>();
        guns.Add(KitByBack(steps, 2, "breech"));
        if (f.N > 1) // (the second gun on the first's right side, as a turret's row: one leaf carries both, so both yaw with the ball)
        {
            var on = guns[0];
            if (CasemateSpacer() is { } spacer)
            {
                steps.Add(Step(spacer, on, "right", "left"));
                on = steps.Count - 1;
            }
            steps.Add(Step(KitReceiver(), on, "right", "left", KitConfig() + ", \"spin\": 2")); // (spin 2: its front up beside the first's; a side socket leaves the roll free)
            guns.Add(steps.Count - 1);
        }
        if (Box)
            foreach (var g in guns.ToArray())
                steps.Add(Step("Ammo Box", g, "right", "left", Kit!.Ammo.Length > 0 ? $", \"config\": {{ \"ammoType\": \"{Kit.Ammo}\" }}" : ""));
        for (var g = 0; g < guns.Count; g++)
            KitSteps(steps, guns[g], g == 0 ? "left" : "right", action: g > 0, fitSide: Box || f.N > 1 ? null : "right"); // (the second gun's action on its back, over the other post)
        return Blueprint(Name, Words(about ?? About(), $"Fit it to a {SocketName} in Well style {Num(depth)} m deep, so the collar's lip meets the hull and the gun{(f.N > 1 ? "s point" : " points")} out along the socket's normal: the ship aims {(f.N > 1 ? "them" : "it")}, the ball trims {(f.N > 1 ? "them" : "it")}. Run the ship's ammo feed into the plate's Ammo A.", by),
            SquareModule("turret"), steps, guns, guns);
    }

    /// <summary>A fitted spinal mount's blueprint: its cradle on the round plug's middle, the gun on its breech by its back.</summary>
    private string FittedSpinalText(double depth, string? about, string by)
    {
        var steps = new List<string> { $"    {{ \"part\": \"Round Module Plug {D} m\", \"config\": {{ \"modPrimary\": {1 + (int)ModTag.Turret} }} }}", Step(FixedParts().Spinal!, 0, Middle(D), "base") };
        var gun = KitByBack(steps, 1, "breech");
        KitSteps(steps, gun, "left", action: false, fitSide: "right");
        return Blueprint(Name, Words(about ?? About(), $"Fit it to a Round Module Socket {D} m in Opening style at least {Num(depth)} m deep at the bow, facing forward: the ship aims it. Run the ship's ammo feed into the plate's Ammo A; the plate's Data 1 fires it.", by),
            $"{{ \"w\": {D}, \"l\": {D}, \"round\": true, \"primary\": \"turret\", \"tags\": [\"turret\"] }}", steps, [gun], [gun]);
    }

    /// <summary>A fitted fixed mount in words, for its blueprint's description.</summary>
    private string FittedAbout()
    {
        var f = FixedFit();
        var guns = f.N == 1 ? KitWords() : $"{(f.N == 2 ? "two" : f.N == 3 ? "three" : "four")} guns side by side, each {KitWords()}";
        return Mount switch
        {
            WeaponMount.Hardpoint => $"A {W}x{L} hardpoint designed at a Weapon Designer Console: {guns}, on recoil saddles made to {(f.N > 1 ? "them" : "it")} on the plug's face{(Box ? ", an Ammo Box on each gun's side" : "")}; the ship aims {(f.N > 1 ? "them" : "it")}, and the plug's Data 1 fires {(f.N > 1 ? "them" : "it")}",
            WeaponMount.Casemate => $"A {W}x{W} casemate designed at a Weapon Designer Console: {guns} in one ball, swinging {f.Case.Swing} deg either way inside an armoured collar {f.CollarH:0.0#} m tall made to {(f.N > 1 ? "them" : "it")}{(Box ? ", an Ammo Box on each gun" : "")}; the plug's Data 1 fires {(f.N > 1 ? "them" : "it")}",
            _ => $"A spinal gun designed at a Weapon Designer Console: {guns} in a spinal cradle made to it on a {D} m round plug, its breech {f.Spinal.DMm / 1000f:0.0#} m back behind the plug and its barrel {f.Clear:0.0#} m out past the face",
        };
    }
}
