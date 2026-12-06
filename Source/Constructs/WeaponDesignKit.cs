using System.Globalization;
using System.Text.Json.Nodes;
using CallOfSlop.PartKit.Generators;

namespace CallOfSlop;

/// <summary>
/// A gun built from pieces (Sean, 2026-12-01: "a receiver with splitters, barrels, and other pieces attached on it"): the weapon builder's
/// own construct gun parts, put together on a turret's trunnion or a hardpoint's plug the way a player bolts them at a Gun Bench. A
/// receiver pressed to a bore (the Receiver die's rifle, heavy or shell pattern), a pressed barrel (the Barrel die's plain pattern) of so
/// many calibres, or a Twin Splitter with two, a muzzle device on each, a feed, an action (the fire rate), a powder charge and a scope.
/// The game scores it as it scores any receiver gun (ConstructWeapons.BuildReceiver, BuildStats, the pressed receiver's scale law): the
/// designer only writes the steps (<see cref="WeaponDesign.Kit"/>), and its numbers are read back from the built module (WeaponDesignCheck).
/// </summary>
public sealed class GunKit
{
    /// <summary>
    /// The receiver patterns a kit is pressed from: every pattern of the Receiver die whose catalogue part is a receiver gun (the rifle,
    /// heavy and shell ones first, then the Workbench's other receivers, brief 3), each pressed to any bore by the same law.
    /// </summary>
    public static string[] Patterns => WeaponDesign.ReceiverPatterns();

    /// <summary>The Receiver die's own auto patterns (rifle, heavy and shell): the ones `--weapon-design` sweeps over every bore and mount.</summary>
    public static readonly string[] CorePatterns = ["rifle", "heavy", "shell"];

    public string Pattern = "heavy";
    public int BoreCm; // the receiver's across (cm; 0: its pattern's own, the catalogue receiver)
    public int BoreMm; // the receiver's across in mm when it isn't whole centimetres (0: BoreCm says it; WeaponDesign.BoreLatticeMm, SetKitBore)
    public int Calibres = 7; // the barrel's length over its across (7: what a turret S's room takes ahead of its own heavy receiver)
    public string Barrel = ""; // the barrel's kind: a Barrel die pattern ("marksman", "bigiron"...), pressed to the bore; "" the plain Gun Barrel
    public string Splitter = ""; // a splitter on the receiver's front (a construct part: Twin Splitter, Y-Splitter...), a barrel on each output; "" one barrel
    public string Action = ""; // the action bolted on the receiver's back (a construct part); "" its own stock action
    public string Feed = ""; // the feed on its side (a construct part); "" none: fed straight (the ring's feed, the plug's Ammo A)
    public string Muzzle = ""; // the muzzle device on each barrel; "" none
    public int Charge = PowderCharge.Default; // the receiver's powder charge (%)
    public string Optic = ""; // an optic on its top (Gun Scope, any Workbench optic: spread x0.6); "" none
    public string Ammo = ""; // the rounds it is loaded with (ConstructAmmo.Types; a ready magazine and a ship designer socket's store are filled with it); "" FMJ
    public string Fitting = ""; // a utility, upgrade or multiplier part on its free side (upgrades and multipliers: Creative only); "" none

    /// <summary>How many barrels it has: its splitter's outputs, else one.</summary>
    public int Barrels => Splitter.Length > 0 ? Math.Max(1, WeaponDesign.SplitterOutputs(Splitter).Count) : 1;

    public GunKit Copy() => (GunKit)MemberwiseClone();

    public JsonObject ToJson()
    {
        var o = new JsonObject { ["pattern"] = Pattern, ["calibres"] = Calibres, ["barrels"] = Barrels }; // ("barrels": an older game's, which knows one or a Twin Splitter's two)
        if (BoreCm != 0)
            o["bore"] = BoreCm;
        if (BoreMm != 0)
            o["boreMm"] = BoreMm;
        if (Action.Length > 0)
            o["action"] = Action;
        if (Feed.Length > 0)
            o["feed"] = Feed;
        if (Muzzle.Length > 0)
            o["muzzle"] = Muzzle;
        if (Charge != PowderCharge.Default)
            o["charge"] = Charge;
        if (Barrel.Length > 0)
            o["barrel"] = Barrel;
        if (Splitter.Length > 0)
            o["splitter"] = Splitter;
        if (Optic.Length > 0)
            o["optic"] = Optic;
        if (Optic == "Gun Scope")
            o["scope"] = true; // (an older game's)
        if (Ammo.Length > 0)
            o["ammo"] = Ammo;
        if (Fitting.Length > 0)
            o["fitting"] = Fitting;
        return o;
    }

    /// <summary>A kit from its design file: an older file's six places (one barrel or a Twin Splitter's two, "scope") read as the same gun.</summary>
    public static GunKit FromJson(JsonObject o)
    {
        var k = new GunKit
        {
            Pattern = (string?)o["pattern"] ?? "heavy",
            BoreCm = (int?)o["bore"] ?? 0,
            BoreMm = (int?)o["boreMm"] ?? 0,
            Calibres = (int?)o["calibres"] ?? 7,
            Barrel = (string?)o["barrel"] ?? "",
            Splitter = (string?)o["splitter"] ?? "",
            Action = (string?)o["action"] ?? "",
            Feed = (string?)o["feed"] ?? "",
            Muzzle = (string?)o["muzzle"] ?? "",
            Charge = (int?)o["charge"] ?? PowderCharge.Default,
            Optic = (string?)o["optic"] ?? "",
            Ammo = (string?)o["ammo"] ?? "",
            Fitting = (string?)o["fitting"] ?? "",
        };
        if (k.Splitter.Length == 0 && ((int?)o["barrels"] ?? 1) == 2)
            k.Splitter = WeaponDesign.TwinSplitter;
        if (k.Optic.Length == 0 && ((bool?)o["scope"] ?? false))
            k.Optic = "Gun Scope";
        if (k.Barrel == "plain")
            k.Barrel = "";
        return k;
    }
}

public sealed partial class WeaponDesign
{
    /// <summary>The gun's name in a design file when it is built from pieces (<see cref="Kit"/>): an older game refuses it by name ("assembly isn't a ship gun").</summary>
    public const string Assembly = "assembly";

    /// <summary>The gun built from pieces (null: the whole gun <see cref="Gun"/>). Any gun mount's: a hardpoint, a casemate and a spinal mount are made to it (<see cref="FixedFit"/>, brief G1).</summary>
    public GunKit? Kit;

    /// <summary>Does this mount take a gun built from pieces? (Every gun mount: a casemate's and a spinal cradle's breech takes the gun by its action's back, else its receiver's.)</summary>
    public static bool KitMount(WeaponMount m) => m is WeaponMount.Turret or WeaponMount.Hardpoint or WeaponMount.Casemate or WeaponMount.Spinal;

    /// <summary>A ready magazine's depth off the trunk (m; 0: the shipped 0.6 m), in <see cref="ReadyStep"/>s from <see cref="ReadyLeast"/> to <see cref="ReadyMost"/>.</summary>
    public float ReadyX;
    public const float ReadyLeast = 0.2f, ReadyStep = 0.1f;
    public const float ReadyOwn = 0.6f; // (the shipped Module Turret M's: 0.6 x 0.7 x 0.8 m)

    /// <summary>The deepest ready magazine a trunk M takes: from the trunk's face (5 mm off it) to the plug's hole, as the loader on its other side (<see cref="LoaderMostFor"/>).</summary>
    public static float ReadyMost
    {
        get
        {
            var room = ModuleSocketParts.PlugHole(3) - ShipWorksParts.TrunkT[1] / 2 - 0.005;
            return MathF.Floor((float)room / ReadyStep + 1e-3f) * ReadyStep;
        }
    }

    public float ReadyDepth => ReadyX > 0 ? ReadyX : ReadyOwn;

    // ---- The pieces' dies and sizes (Pressing.json's Receiver and Barrel dies) ------------------------------------------------------

    private static PressDie? ReceiverDie => PressTable.Current.Die("receiver");
    private static PressDie? BarrelDie => PressTable.Current.Die("barrel");
    private static PressPattern? PlainBarrel => BarrelDie?.Pattern("plain");

    /// <summary>A barrel kind's Barrel die pattern ("" the plain one).</summary>
    private static PressPattern? BarrelPat(string kind) => BarrelDie?.Pattern(kind.Length > 0 ? kind : "plain") ?? PlainBarrel;

    /// <summary>The hand-made splitter an older design's "barrels": 2 means.</summary>
    public const string TwinSplitter = "Twin Splitter";

    private static string[]? _receiverPatterns;
    private static PressDie? _receiverPatternsOf;

    /// <summary>The Receiver die's patterns whose catalogue part is a receiver gun, in the die's order (rifle, heavy, shell first).</summary>
    public static string[] ReceiverPatterns()
    {
        var die = ReceiverDie;
        if (die == null)
            return ["rifle", "heavy", "shell"];
        if (!ReferenceEquals(die, _receiverPatternsOf) || _receiverPatterns == null)
        {
            _receiverPatterns = [.. die.Patterns.Where(p => p.Like.IsReceiverGun && Parts.Find(p.Like.GunReceiver) is { Receiver: not null }).Select(p => p.Id)];
            _receiverPatternsOf = die;
        }
        return _receiverPatterns;
    }

    /// <summary>The barrel kinds a kit may have: the Barrel die's patterns ("plain" the Gun Barrel), in its order.</summary>
    public static List<string> BarrelKinds() => BarrelDie is { } d ? [.. d.Patterns.Select(p => p.Id)] : ["plain"];

    /// <summary>A barrel kind's name ("" or "plain": Gun Barrel).</summary>
    public static string BarrelKindName(string kind) => BarrelPat(kind)?.Like.Name ?? "Gun Barrel";

    private static readonly Dictionary<string, List<string>> _outputs = [];

    /// <summary>A splitter's barrel outputs (its sockets on its front: "front-1".., a Twin Splitter's "front-l" and "front-r"); none for a part that isn't one.</summary>
    public static List<string> SplitterOutputs(string part)
    {
        lock (_outputs)
        {
            if (_outputs.TryGetValue(part, out var have))
                return have;
            var list = new List<string>();
            if (ConstructParts.Find(part) is { } d && Parts.Find(d.GunPartName) is { Category: PartCategory.Splitter })
                foreach (var so in d.Sockets)
                    if (so.Name.StartsWith("front", StringComparison.Ordinal))
                        list.Add(so.Name);
            return _outputs[part] = list;
        }
    }

    /// <summary>The nearest two of a splitter's outputs (m, across its face): a barrel wider than that meets its neighbour.</summary>
    public static float SplitterGap(string part)
    {
        if (ConstructParts.Find(part) is not { } d)
            return 0;
        var outs = SplitterOutputs(part);
        var gap = float.MaxValue;
        for (var i = 0; i < outs.Count; i++)
            for (var j = i + 1; j < outs.Count; j++)
            {
                var a = Array.Find(d.Sockets, x => x.Name == outs[i])!.At;
                var b = Array.Find(d.Sockets, x => x.Name == outs[j])!.At;
                gap = MathF.Min(gap, MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)));
            }
        return gap == float.MaxValue ? 0 : gap;
    }

    /// <summary>A pattern's own receiver across (cm): its preset's.</summary>
    public static int PresetBore(string pattern) => ReceiverDie?.Pattern(pattern) is { } p ? Pressed.Across(p.Preset) : 25;

    private static int Lattice5(float cm) => Math.Max(Pressed.MinCm, (int)MathF.Round(cm / Extrusion.StepCm, MidpointRounding.AwayFromZero) * Extrusion.StepCm);

    private static string ShapeWord(in ExtrusionKey k) => Pressed.BlankText(k).Split(' ')[0];

    /// <summary>The receiver's blank at <paramref name="bore"/> cm across: its pattern's preset scaled, on the 5 cm lattice (Pressed.Proportioned).</summary>
    private static ExtrusionKey? ReceiverBlank(string pattern, int bore)
    {
        if (ReceiverDie?.Pattern(pattern) is not { } p)
            return null;
        var s = bore / (float)Math.Max(1, Pressed.Across(p.Preset));
        return Pressed.ParseBlank($"{ShapeWord(p.Preset)} {Lattice5(p.Preset.W * s)}x{Lattice5(p.Preset.H * s)}x{Lattice5(p.Preset.L * s)} steel");
    }

    // ---- Bores (Sean, 2026-12-01: "a bore down to 1 millimeter. All the way up to utterly massive meter plus size bores") ------------
    // A bore is the receiver's across. One lattice for every pattern (BoreLatticeMm), in mm: fine steps under the Receiver die's least blank
    // (15 cm), whose receivers are pressed on that least blank with the bore in their key (Pressed.FineBoreOf: "... 3mm bore"), then the 5 cm
    // steps the designer always had up to 0.5 m (their keys unchanged), then 10 cm steps to the die's widest (1.2 m). A barrel narrower
    // than the Barrel die's least (10 cm) is pressed on its least blank with its bore in its key the same way.

    /// <summary>Every bore a kit's receiver may have (mm), smallest first, before its die and seat (<see cref="KitBoresMm"/>).</summary>
    public static readonly int[] BoreLatticeMm =
    [
        1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20, 23, 25, 27, 30, 35, 40, 45, 50, 55, 60, 70, 80, 90, 100, 110, 120, 130, 140,
        150, 200, 250, 300, 350, 400, 450, 500, 600, 700, 800, 900, 1000, 1100, 1200,
    ];

    /// <summary>A bore in words: "3 mm" under a centimetre, "2.3 cm" under a metre, "1.20 m".</summary>
    public static string BoreWords(int mm) => mm < 10 ? $"{mm} mm"
        : mm < 1000 ? (mm / 10f).ToString("0.#", CultureInfo.InvariantCulture) + " cm" : (mm / 1000f).ToString("0.00", CultureInfo.InvariantCulture) + " m";

    /// <summary>Is this bore pressed on the die's least blank with its bore in its key (not on the 5 cm lattice of whole blanks)?</summary>
    private static bool FineReceiver(int mm) => ReceiverDie is not { } die || mm % (Extrusion.StepCm * 10) != 0 || mm < Pressed.FineBodyCm(die) * 10;

    /// <summary>The receiver's body blank at bore <paramref name="mm"/> (a fine bore's: the die's least blank).</summary>
    private static ExtrusionKey? ReceiverBody(string pattern, int mm) =>
        ReceiverBlank(pattern, FineReceiver(mm) ? Pressed.FineBodyCm(ReceiverDie!) : mm / 10);

    /// <summary>
    /// A barrel on a receiver of bore <paramref name="mm"/>: its body's across (cm) and its fine bore (mm, 0: none). The plain barrel's preset
    /// across times the receiver's scale on the 5 cm lattice while that sits in the die's fit band (every key the designer made before), else
    /// the die's least blank with the scaled bore to 0.1 mm.
    /// </summary>
    public static (int Across, float BoreMm) BarrelOf(string pattern, int mm, string kind = "")
    {
        var b = BarrelPat(kind);
        var a = b == null ? 10 : Pressed.Across(b.Preset);
        var s = mm / 10f / Math.Max(1, PresetBore(pattern));
        var least = BarrelDie?.AcrossMin ?? 10;
        var across = Math.Max(least, Lattice5(a * s));
        var fit = across / (float)a / s;
        if (BarrelDie is not { } bd || fit >= bd.FitLo - 1e-4f && fit <= bd.FitHi + 1e-4f || a * s * 10 >= Pressed.FineBodyCm(bd) * 10)
            return (across, 0);
        return (Pressed.FineBodyCm(bd), MathF.Max(0.1f, MathF.Round(a * s * 100) / 10f));
    }

    /// <summary>A barrel's across (cm) on a receiver of <paramref name="bore"/> cm (its body's: <see cref="BarrelOf"/>).</summary>
    public static int BarrelAcross(string pattern, int bore) => BarrelOf(pattern, bore * 10).Across;

    /// <summary>A barrel's inside over its outside across: its walls a quarter of it each side (brief 2: the designer's bore is the barrel's).</summary>
    public const float BarrelBoreShare = 0.5f;

    /// <summary>The gun's bore (mm), its barrel's inside, on a receiver of bore <paramref name="mm"/>: what the designer calls the bore.</summary>
    public static float BarrelBoreMm(string pattern, int mm)
    {
        // (the gun's calibre follows the receiver smoothly: the plain barrel's preset across times the receiver's scale, its inside share;
        // the pressed barrel's body is that rounded to the die's grid, BarrelOf)
        var a = PlainBarrel is { } b ? Pressed.Across(b.Preset) : 10;
        return MathF.Round(a * 10 * mm / 10f / Math.Max(1, PresetBore(pattern)) * BarrelBoreShare * 10) / 10;
    }

    /// <summary>A barrel's bore in words: "0.3 mm", "4 mm", "5 cm", "0.30 m".</summary>
    public static string BarrelBoreWords(float mm) => mm < 1 ? mm.ToString("0.0#", CultureInfo.InvariantCulture) + " mm"
        : mm < 10 ? mm.ToString("0.#", CultureInfo.InvariantCulture) + " mm"
        : mm < 1000 ? (mm / 10f).ToString("0.#", CultureInfo.InvariantCulture) + " cm" : (mm / 1000f).ToString("0.00", CultureInfo.InvariantCulture) + " m";

    /// <summary>
    /// The receiver bores (mm) this design's mount takes (brief 2: the slider stops there): a turret's up to what its biggest round socket,
    /// or its pinned one, holds with this gun (its fit: TurretFit), anything else's <see cref="KitBoresMm"/>. On a kit change only.
    /// </summary>
    public List<int> KitBoresTaken()
    {
        var k = Kit!;
        var all = KitBoresMm(Mount, k.Pattern);
        if (Mount is not (WeaponMount.Turret or WeaponMount.Hardpoint or WeaponMount.Casemate or WeaponMount.Spinal) || all.Count == 0 || FromJson(ToJson(), out _, false) is not { Kit: not null } copy)
            return all;
        int lo = 0, hi = all.Count - 1, best = -1;
        while (lo <= hi) // (a bigger bore never fits where a smaller one didn't: the largest that fits, by halves)
        {
            var mid = (lo + hi) / 2;
            copy.SetKitBore(all[mid]);
            copy.KitClampBarrel();
            if (Mount == WeaponMount.Turret ? copy.Fit().Why == null : copy.FixedFit() is var ff && (ff.Why == null || ff.Short))
                (best, lo) = (mid, mid + 1);
            else
                hi = mid - 1;
        }
        return best < 0 ? all.GetRange(0, 1) : all.GetRange(0, best + 1);
    }

    /// <summary>A part name for a pressed key: the catalogue part when the key is a preset's, else the key.</summary>
    private static string NameOfKey(string key) => PressTable.Current.PresetByKey.TryGetValue(key, out var preset) ? preset.Name : key;

    /// <summary>The kit's receiver part: the catalogue Rifle, Heavy or Shell Receiver at its pattern's own bore, else its pressed key.</summary>
    public string KitReceiver()
    {
        var k = Kit!;
        var die = ReceiverDie;
        if (die?.Pattern(k.Pattern) is not { } p)
            return k.Pattern;
        var mm = KitBoreMm;
        if (mm == Pressed.Across(p.Preset) * 10)
            return p.Like.Name;
        if (ReceiverBody(k.Pattern, mm) is not { } blank)
            return k.Pattern;
        return NameOfKey(Pressed.KeyOf(die, p, blank, FineReceiver(mm) ? mm : 0));
    }

    /// <summary>The kit's barrel part: the plain barrel pressed at its across and calibres (Gun Barrel at its own).</summary>
    public string KitBarrel()
    {
        var k = Kit!;
        var (a, bore) = BarrelOf(k.Pattern, KitBoreMm, k.Barrel);
        if (BarrelDie is not { } die || BarrelPat(k.Barrel) is not { } p || Pressed.ParseBlank($"{ShapeWord(p.Preset)} {a}x{a}x{a * k.Calibres} steel") is not { } blank)
            return BarrelKindName(k.Barrel);
        return NameOfKey(Pressed.KeyOf(die, p, blank, bore));
    }

    /// <summary>The kit's bore (cm, rounded; a fine bore under 1 cm reads 1): <see cref="KitBoreMm"/> is the exact one.</summary>
    public int KitBore => Kit is { } k ? k.BoreMm > 0 ? Math.Max(1, (k.BoreMm + 5) / 10) : k.BoreCm > 0 ? k.BoreCm : PresetBore(k.Pattern) : 0;

    /// <summary>The kit's bore (mm): its own, else its pattern's catalogue receiver's.</summary>
    public int KitBoreMm => Kit is { } k ? k.BoreMm > 0 ? k.BoreMm : k.BoreCm > 0 ? k.BoreCm * 10 : PresetBore(k.Pattern) * 10 : 0;

    /// <summary>Sets the kit's bore (mm), as a design file keeps it: whole centimetres as "bore", any other as "boreMm"; its pattern's own as none.</summary>
    public void SetKitBore(int mm)
    {
        var k = Kit!;
        (k.BoreCm, k.BoreMm) = mm == PresetBore(k.Pattern) * 10 ? (0, 0) : mm % 10 == 0 ? (mm / 10, 0) : (0, mm);
    }

    /// <summary>The receiver's scale (its bore over its pattern's preset's across): damage x s squared, fire rate x 1/s (ReceiverMerge.json).</summary>
    public float KitScale => Kit is { } k ? KitBoreMm / 10f / Math.Max(1, PresetBore(k.Pattern)) : 1;

    /// <summary>The barrel's length (m).</summary>
    public float KitBarrelM => Kit is { } k ? BarrelOf(k.Pattern, KitBoreMm, k.Barrel).Across * k.Calibres / 100f : 0;

    /// <summary>The bores (cm) a pattern's receiver may be pressed at on this mount, in whole centimetres (<see cref="KitBoresMm"/> has them all).</summary>
    public static List<int> KitBores(WeaponMount mount, string pattern) => KitBoresMm(mount, pattern).Where(mm => mm % 10 == 0).Select(mm => mm / 10).ToList();

    /// <summary>The bores (mm) of <see cref="BoreLatticeMm"/> the Receiver die presses for this pattern, whatever the mount.</summary>
    public static List<int> PressBoresMm(string pattern) => BoresMm(null, pattern);

    /// <summary>
    /// The bores (mm) a pattern's receiver may be pressed at on this mount: the die takes the blank, the barrel at that bore sits in its fit
    /// band, and the receiver fits its seat: on a trunnion no wider than a gun's place between its arms (2 x <see cref="ShipWorksParts.GunHalf"/>,
    /// the generator's), on a hardpoint within its plug's 1 m cell, its length too.
    /// </summary>
    public static List<int> KitBoresMm(WeaponMount mount, string pattern) => BoresMm(mount, pattern);

    private static List<int> BoresMm(WeaponMount? mount, string pattern)
    {
        var list = new List<int>();
        if (ReceiverDie is not { } die || die.Pattern(pattern) is not { } p || BarrelDie is not { } bd || PlainBarrel is not { } bp)
            return list;
        var like = p.Like.BoundsMax - p.Like.BoundsMin;
        var preset = Pressed.Across(p.Preset);
        foreach (var mm in BoreLatticeMm)
        {
            if (mm > die.AcrossMax * 10)
                break;
            var fine = FineReceiver(mm);
            if (ReceiverBody(pattern, mm) is not { } blank || Pressed.Refusal(die, p, blank) != null || Pressed.Across(blank) != (fine ? Pressed.FineBodyCm(die) : mm / 10))
                continue;
            var s = mm / 10f / preset;
            var (ba, bb) = BarrelOf(pattern, mm);
            var fit = (bb > 0 ? bb / 10f : ba) / Math.Max(1, Pressed.Across(bp.Preset)) / s;
            if (fit < bd.FitLo - 1e-4f || fit > bd.FitHi + 1e-4f)
                continue;
            var (w, l) = (like.X * blank.W / (float)p.Preset.W, like.Z * blank.L / (float)p.Preset.L);
            _ = (w, l, mount); // (every gun mount is made to its gun: a turret's limit is the biggest ring and socket, TurretFit, a fixed mount's its biggest plug, FixedFit)
            list.Add(mm);
        }
        return list;
    }

    /// <summary>The barrel lengths (calibres) the Barrel die presses at the kit's across: its aspect band and longest blank.</summary>
    public static (int Least, int Most) KitCalibres(string pattern, int bore) => KitCalibresMm(pattern, bore * 10);

    /// <summary><see cref="KitCalibres"/> at a bore in mm.</summary>
    public static (int Least, int Most) KitCalibresMm(string pattern, int mm, string kind = "")
    {
        if (BarrelDie is not { } d)
            return (2, 16);
        var a = BarrelOf(pattern, mm, kind).Across;
        var least = Math.Max(2, (int)MathF.Ceiling(d.AspectMin - 1e-4f));
        var most = Math.Min((int)MathF.Floor(d.AspectMax + 1e-4f), d.LengthMax / Math.Max(1, a));
        return (least, Math.Max(least, most));
    }

    /// <summary>
    /// The barrel lengths (calibres) this design takes: the die's (<see cref="KitCalibres"/>), and no longer than reaches the edge of the
    /// socket's room ahead of the receiver (its front, a Twin Splitter, the muzzle device): a station refuses a piece past it
    /// (ModuleSockets.PlaceRefusal). A turret's receiver sits over the plug's middle; a hardpoint's on its back cell.
    /// </summary>
    public (int Least, int Most) KitLengths()
    {
        var k = Kit!;
        var (least, most) = KitCalibresMm(k.Pattern, KitBoreMm, k.Barrel);
        if (Mount == WeaponMount.Turret)
            return (least, most); // (a turret's barrels may overhang its socket: what they sweep is checked against the ship, brief 1)
        if (Fitted)
            return FittedLengths(least, most); // (a fixed mount is made to its gun: the plug's length takes the barrel, brief G1)
        var room = L * 0.5f + (Style == "Proud" ? ModuleSocketTable.Current.Side : ModuleCut.WellSide) - 0.002f;
        var at = Mount == WeaponMount.Hardpoint ? L * 0.5f - 0.5f : 0; // (a hardpoint's guns on the back row's middle: HardpointText)
        var free = room + at;
        if (ConstructParts.Find(KitReceiver()) is { } rd)
            free -= -rd.BoundsMin.Z; // (its front, ahead of its bottom socket's middle)
        if (k.Splitter.Length > 0 && ConstructParts.Find(k.Splitter) is { } sp)
            free -= sp.BoundsMax.Z - sp.BoundsMin.Z;
        if (k.Muzzle.Length > 0 && ConstructParts.Find(k.Muzzle) is { } md)
            free -= md.BoundsMax.Z - md.BoundsMin.Z;
        var fits = (int)MathF.Floor(free * 100 / Math.Max(1, BarrelOf(k.Pattern, KitBoreMm, k.Barrel).Across) + 1e-3f);
        return (least, Math.Max(least - 1, Math.Min(most, fits)));
    }

    /// <summary>A kit piece offered: its construct part (a barrel kind: its Barrel die pattern; ammo: its type), the builder part it is, and what it does in words.</summary>
    public sealed record KitPiece(string Part, string Builder, string About, bool Creative = false);

    private static readonly Dictionary<(string, KitSlot), List<KitPiece>> _pieces = [];

    /// <summary>The builder categories a place takes (a fitting: a utility, an upgrade or a multiplier).</summary>
    private static bool SlotTakes(KitSlot s, PartCategory c) => s switch
    {
        KitSlot.Action => c == PartCategory.Action,
        KitSlot.Feed => c == PartCategory.Feed,
        KitSlot.Muzzle => c == PartCategory.Muzzle,
        KitSlot.Optic => c == PartCategory.Optic,
        KitSlot.Splitter => c == PartCategory.Splitter,
        KitSlot.Fitting => c is PartCategory.Utility or PartCategory.Upgrade or PartCategory.Multiplier,
        _ => false,
    };

    /// <summary>
    /// The pieces place <paramref name="slot"/> of a <paramref name="pattern"/> receiver takes, one per builder part in the part list's
    /// order: the Workbench's own parts that the builder's rules let on that receiver (BuildRules.SocketWhy: a feed's bores, an action's
    /// kind, a splitter's barrels), the Barrel die's kinds a barrel socket takes, the ammo types its ammo socket takes. Optics go on any
    /// receiver (a mounted gun's optic narrows its spread). Upgrades and multipliers are offered, marked Creative only.
    /// </summary>
    public static List<KitPiece> SlotPieces(string pattern, KitSlot slot)
    {
        lock (_pieces)
        {
            if (_pieces.TryGetValue((pattern, slot), out var have))
                return have;
            var list = new List<KitPiece>();
            if (ReceiverDie?.Pattern(pattern)?.Like is { } rd && Parts.Find(rd.GunReceiver) is { Receiver: not null } rec)
            {
                var root = new BuildNode(rec);
                var barrelSock = Array.Find(rec.Sockets, x => x.Type == "barrel");
                string? AnyWhy(PartDef bp)
                {
                    string? first = null;
                    foreach (var so in rec.Sockets)
                        if (BuildRules.SocketWhy(root, so, bp) is not { } w)
                            return null;
                        else
                            first ??= w;
                    return first ?? "no socket";
                }
                if (slot == KitSlot.Barrel)
                {
                    foreach (var p in BarrelDie?.Patterns ?? [])
                        if (Parts.Find(p.Like.GunPartName) is { } bp && barrelSock != null && BuildRules.SocketWhy(root, barrelSock, bp) == null)
                            list.Add(new KitPiece(p.Id, bp.Name, p.Id == "plain" ? "the plain barrel" : Flavor(bp)));
                }
                else if (slot == KitSlot.Ammo)
                {
                    var sock = Array.Find(rec.Sockets, x => x.Type == "ammo");
                    foreach (var t in ConstructAmmo.Types)
                        if (Parts.Find(t) is { } ap && (sock == null || BuildRules.SocketWhy(root, sock, ap) == null))
                            list.Add(new KitPiece(t, t, Flavor(ap)));
                }
                else if (slot is not KitSlot.Receiver)
                {
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var barrel = Parts.Find("Standard Barrel");
                    foreach (var d in ConstructParts.All)
                    {
                        if (d.Role != PartRole.GunPart || d.Retired || d.Legacy || d.Stage || Parts.Find(d.GunPartName) is not { } bp || !SlotTakes(slot, bp.Category) || !seen.Add(bp.Name))
                            continue;
                        var creative = d.CreativeOnly || ConstructWeaponParts.Current.CreativeOnly.Contains(bp.Category);
                        if (creative && slot != KitSlot.Fitting)
                            continue;
                        string? why;
                        if (slot == KitSlot.Muzzle)
                        {
                            if (barrel == null || barrelSock == null || Array.Find(barrel.Sockets, x => x.Type == "muzzle") is not { } ms)
                                continue;
                            why = BuildRules.SocketWhy(root.Attach(barrelSock.Name, barrel), ms, bp);
                            root = new BuildNode(rec);
                        }
                        else if (slot == KitSlot.Optic)
                            why = null;
                        else if (slot == KitSlot.Splitter)
                            why = barrelSock != null ? BuildRules.SocketWhy(root, barrelSock, bp) : "no barrel socket";
                        else
                            why = AnyWhy(bp);
                        if (why != null)
                            continue;
                        var about = slot switch
                        {
                            KitSlot.Action when bp.Action is { } a => $"{a.FireType}, {a.Rpm} rpm",
                            KitSlot.Splitter => $"{SplitterOutputs(d.Name).Count} barrels",
                            _ => Flavor(bp),
                        };
                        list.Add(new KitPiece(d.Name, bp.Name, creative ? "Creative only: " + about : about, creative));
                    }
                }
            }
            _pieces[(pattern, slot)] = list;
            return list;
        }
    }

    /// <summary>A builder part's flavour line, cut to its first sentence (the pieces list's second line, cut to the row there with its whole text in the tooltip).</summary>
    public static string Flavor(PartDef p)
    {
        var f = p.Flavor;
        var dot = f.IndexOf(". ", StringComparison.Ordinal);
        if (dot > 0)
            f = f[..(dot + 1)];
        return f;
    }

    /// <summary>The construct gun parts of builder category <paramref name="cat"/> (action, feed, muzzle) a pattern's receiver takes (<see cref="SlotPieces"/>).</summary>
    public static List<KitPiece> KitPieces(string pattern, PartCategory cat) => cat switch
    {
        PartCategory.Action => SlotPieces(pattern, KitSlot.Action),
        PartCategory.Feed => SlotPieces(pattern, KitSlot.Feed),
        PartCategory.Muzzle => SlotPieces(pattern, KitSlot.Muzzle),
        PartCategory.Optic => SlotPieces(pattern, KitSlot.Optic),
        PartCategory.Splitter => SlotPieces(pattern, KitSlot.Splitter),
        _ => [],
    };

    // ---- Placing pieces (the Weapon Designer's drag and drop) ----------------------------------------------------------------------

    /// <summary>
    /// The places on a kit's gun a piece goes: the receiver, its barrel's kind, a muzzle device on each barrel, the action on its back, a feed
    /// on its side, an optic on its top, a splitter between receiver and barrels, the rounds it is loaded with and a fitting on its free side.
    /// </summary>
    public enum KitSlot { Receiver, Barrel, Muzzle, Action, Feed, Optic, Splitter, Ammo, Fitting }

    public const int KitSlots = 9;

    /// <summary>The catalogue receiver of a pattern (the Receiver die's preset part), or null.</summary>
    public static ConstructPartDef? PatternReceiver(string pattern) => ReceiverDie?.Pattern(pattern)?.Like;

    /// <summary>The receiver patterns whose receiver takes <paramref name="part"/> in slot <paramref name="s"/> (every pattern for the receiver).</summary>
    public static List<string> PatternsTaking(KitSlot s, string part)
    {
        var list = new List<string>();
        foreach (var p in GunKit.Patterns)
            if (s == KitSlot.Receiver || SlotPieces(p, s).Exists(x => x.Part == part))
                list.Add(p);
        return list;
    }

    /// <summary>
    /// Puts a piece on the gun (the Weapon Designer's drop): a receiver pattern, a barrel kind (a Barrel die pattern), a splitter, action, feed,
    /// muzzle device, optic or fitting by part name, or an ammo type ("" takes the piece off). A whole gun is set aside for a kit. A new
    /// receiver drops the pieces it doesn't take. The barrel is cut back to what fits. Returns why it can't go on (null: it went on).
    /// </summary>
    public string? KitFit(KitSlot slot, string value)
    {
        if (!KitMount(Mount))
            return "a launcher takes missiles, not a gun";
        var k = Kit ??= new GunKit();
        if (slot == KitSlot.Barrel && value == "plain")
            value = "";
        if (slot == KitSlot.Receiver)
        {
            if (Array.IndexOf(GunKit.Patterns, value) < 0)
                return $"a gun's receiver is one the Receiver die presses ({string.Join(", ", GunKit.Patterns)})";
            if (k.Pattern == value)
                return null;
            k.Pattern = value;
            (k.BoreCm, k.BoreMm) = (0, 0);
            foreach (var s in new[] { KitSlot.Barrel, KitSlot.Splitter, KitSlot.Action, KitSlot.Feed, KitSlot.Muzzle, KitSlot.Ammo, KitSlot.Fitting })
                if (KitHeld(k, s) is { Length: > 0 } held && !SlotPieces(value, s).Exists(x => x.Part == held))
                    KitSet(k, s, "");
        }
        else
        {
            if (value.Length > 0 && !SlotPieces(k.Pattern, slot).Exists(x => x.Part == value))
            {
                var takes = PatternsTaking(slot, value);
                var what = slot == KitSlot.Barrel ? BarrelKindName(value) : value;
                return takes.Count == 0 ? $"the {what} fits none of these receivers" : $"the {what} fits {(takes.Count > 4 ? $"{takes.Count} other" : $"a {string.Join(" or ", takes)}")} receiver{(takes.Count > 4 ? "s" : "")}, not this {k.Pattern} one";
            }
            KitSet(k, slot, value);
        }
        KitClampBarrel();
        return null;
    }

    /// <summary>What a kit holds in a place, as <see cref="KitFit"/> takes it ("" for a receiver: it always has one).</summary>
    public static string KitHeld(GunKit k, KitSlot s) => s switch
    {
        KitSlot.Barrel => k.Barrel,
        KitSlot.Splitter => k.Splitter,
        KitSlot.Action => k.Action,
        KitSlot.Feed => k.Feed,
        KitSlot.Muzzle => k.Muzzle,
        KitSlot.Optic => k.Optic,
        KitSlot.Ammo => k.Ammo,
        KitSlot.Fitting => k.Fitting,
        _ => "",
    };

    private static void KitSet(GunKit k, KitSlot s, string v)
    {
        switch (s)
        {
            case KitSlot.Barrel: k.Barrel = v; break;
            case KitSlot.Splitter: k.Splitter = v; break;
            case KitSlot.Action: k.Action = v; break;
            case KitSlot.Feed: k.Feed = v; break;
            case KitSlot.Muzzle: k.Muzzle = v; break;
            case KitSlot.Optic: k.Optic = v; break;
            case KitSlot.Ammo: k.Ammo = v; break;
            case KitSlot.Fitting: k.Fitting = v; break;
        }
    }

    /// <summary>The kit's barrel cut back to the lengths that fit (a wider bore, a splitter or a muzzle device may leave less room).</summary>
    public void KitClampBarrel()
    {
        if (Kit is { } k && KitLengths() is var (lo, hi) && hi >= lo)
            k.Calibres = Math.Clamp(k.Calibres, lo, hi);
    }

    /// <summary>What sits in a place now (a part name, an ammo type, or "" when it is empty), for the designer's labels.</summary>
    public string KitInSlot(KitSlot s) => Kit is not { } k ? "" : s switch
    {
        KitSlot.Receiver => KitReceiver(),
        KitSlot.Barrel => KitBarrel(),
        _ => KitHeld(k, s),
    };

    /// <summary>
    /// The kit as the weapon builder's tree (its builder parts, as ConstructWeapons.BuildReceiver puts them together): the receiver, its action
    /// (<paramref name="action"/> when given, "" its stock one), feed, ammo, the barrel (or a splitter and a barrel on each output) with a
    /// muzzle device on each, and the fitting on the first free socket that takes it. Null when a piece doesn't go on (the built module says why).
    /// </summary>
    public BuildNode? KitTree(string? action = null)
    {
        if (Kit is not { } k || ReceiverDie?.Pattern(k.Pattern)?.Like is not { } rd || Parts.Find(rd.GunReceiver) is not { Receiver: not null } rec)
            return null;
        var root = new BuildNode(rec);
        PartDef? Builder(string part) => part.Length > 0 && ConstructParts.Find(part) is { } d ? Parts.Find(d.GunPartName) : null;
        bool On(BuildNode n, string type, PartDef? p)
        {
            if (p == null || Array.Find(n.Part.Sockets, x => x.Type == type) is not { } so || BuildRules.SocketWhy(n, so, p) != null)
                return false;
            n.Attach(so.Name, p);
            return true;
        }
        var act = action ?? k.Action;
        On(root, "action", act.Length > 0 ? Builder(act) : Parts.Find(rd.GunAction));
        On(root, "feed", Builder(k.Feed));
        On(root, "ammo", Parts.Find(k.Ammo.Length > 0 ? k.Ammo : "FMJ"));
        var barrel = BarrelPat(k.Barrel) is { } bpat ? Parts.Find(bpat.Like.GunPartName) : null;
        var muzzle = Builder(k.Muzzle);
        if (barrel == null || Array.Find(rec.Sockets, x => x.Type == "barrel") is not { } bs)
            return null;
        if (Builder(k.Splitter) is { } split)
        {
            if (BuildRules.SocketWhy(root, bs, split) != null)
                return null;
            var sn = root.Attach(bs.Name, split);
            foreach (var o in split.Sockets.Where(x => x.Type == "barrel"))
                if (BuildRules.SocketWhy(sn, o, barrel) == null)
                {
                    var bn = sn.Attach(o.Name, barrel);
                    On(bn, "muzzle", muzzle);
                }
        }
        else
        {
            if (BuildRules.SocketWhy(root, bs, barrel) != null)
                return null;
            On(root.Attach(bs.Name, barrel), "muzzle", muzzle);
        }
        if (Builder(k.Fitting) is { } fit)
            foreach (var so in rec.Sockets)
                if (root.Child(so.Name) == null && BuildRules.SocketWhy(root, so, fit) == null)
                {
                    root.Attach(so.Name, fit);
                    break;
                }
        return root;
    }

    /// <summary>
    /// The fire rate (rpm) this kit would have with action <paramref name="action"/> (a construct part, "" its stock one): the builder's own
    /// numbers (BuildStats.ReceiverStats on its tree, <see cref="KitTree"/>) and the pressed receiver's rate law (ReceiverMerge.json), as
    /// BuildReceiver puts them together. For the designer's action list; the numbers shown for the design itself are read off the built module.
    /// </summary>
    public int KitRpm(string action)
    {
        if (Kit is not { } k || ReceiverDie?.Pattern(k.Pattern)?.Like is not { } rd)
            return 0;
        try
        {
            if (KitTree(action) is not { } root)
                return 0;
            var res = BuildStats.ReceiverStats(rd.Name, root, null, k.Charge);
            return Math.Max(1, (int)MathF.Round(res.Def.Rpm * ReceiverMergeRules.Times(KitScale, ReceiverMergeRules.Current.FireRate)));
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NullReferenceException)
        {
            return 0;
        }
    }

    /// <summary>
    /// Fills the kit's empty places (the Workbench's auto-complete, its rule: the rarest piece that fits first): a muzzle device, an optic and,
    /// on a Survival-made gun, no fitting (a fitting is a choice, not a need). Returns what went on, by name.
    /// </summary>
    public List<string> KitAutoComplete()
    {
        var put = new List<string>();
        if (Kit is not { } k)
            return put;
        foreach (var s in new[] { KitSlot.Muzzle, KitSlot.Optic })
        {
            if (KitHeld(k, s).Length > 0)
                continue;
            var best = SlotPieces(k.Pattern, s).Where(p => !p.Creative && Parts.Find(p.Builder) is not null)
                .OrderByDescending(p => Parts.Find(p.Builder)!.Rarity).ThenBy(p => p.Part, StringComparer.Ordinal).ToList();
            foreach (var p in best)
            {
                var was = Kit.Copy();
                if (KitFit(s, p.Part) == null && KitRefusal() == null)
                {
                    put.Add(p.Part);
                    break;
                }
                Kit = was;
            }
        }
        return put;
    }

    /// <summary>The pieces the kit's gun is built of, by part name (one gun's; a turret of several guns has as many of each: they are alike).</summary>
    public List<string> KitPartNames()
    {
        var list = new List<string>();
        if (Kit is not { } k)
            return list;
        list.Add(KitReceiver());
        if (k.Splitter.Length > 0)
            list.Add(k.Splitter);
        for (var b = 0; b < k.Barrels; b++)
        {
            list.Add(KitBarrel());
            if (k.Muzzle.Length > 0)
                list.Add(k.Muzzle);
        }
        if (k.Feed.Length > 0)
            list.Add(k.Feed);
        if (k.Action.Length > 0)
            list.Add(k.Action);
        if (k.Optic.Length > 0)
            list.Add(k.Optic);
        if (k.Fitting.Length > 0)
            list.Add(k.Fitting);
        return list;
    }

    /// <summary>A part name for the player: a pressed key as "a 0.30 m heavy receiver", any other as it is.</summary>
    public static string PieceWords(string part) => Pressed.SpecOf(part) is { Preset: null } spec
        ? spec.BoreMm > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{spec.Pattern.Label} {spec.BoreMm:0.#} mm bore on a {Pressed.Across(spec.Blank) / 100f:0.00} m body{(spec.Die.Id == "barrel" ? $" {spec.Blank.L / 100f:0.00} m long" : "")} (pressed)")
        : spec.Die.Id == "barrel"
            ? string.Create(CultureInfo.InvariantCulture, $"{spec.Pattern.Label} {Pressed.Across(spec.Blank) / 100f:0.00} m across, {spec.Blank.L / 100f:0.00} m long (pressed)")
            : string.Create(CultureInfo.InvariantCulture, $"{spec.Pattern.Label} {Pressed.Across(spec.Blank) / 100f:0.00} m across (pressed)")
        : part;

    /// <summary>Why the kit can't be written (null: it can).</summary>
    private string? KitRefusal()
    {
        var k = Kit!;
        if (!KitMount(Mount))
            return "a launcher takes missiles, not a gun";
        if (Array.IndexOf(GunKit.Patterns, k.Pattern) < 0)
            return $"a gun's receiver is one the Receiver die presses, not \"{k.Pattern}\"";
        if (BoreRefusal() is { } boreWhy)
            return boreWhy;
        var (least, most) = KitLengths();
        if (most < least)
            return $"no barrel fits ahead of this receiver inside the socket's room{(k.Muzzle.Length > 0 || k.Splitter.Length > 0 ? " (without its muzzle device or splitter one might)" : "")}";
        if (k.Calibres < least || k.Calibres > most)
            return $"its barrel is {least} to {most} calibres long here: {(k.Calibres > most && most < KitCalibresMm(k.Pattern, KitBoreMm, k.Barrel).Most ? "a longer one reaches past the socket's room" : "what the Barrel die presses")}";
        if (k.Barrel.Length > 0 && !SlotPieces(k.Pattern, KitSlot.Barrel).Exists(p => p.Part == k.Barrel))
            return $"a {BarrelKindName(k.Barrel)} doesn't go on a {k.Pattern} receiver";
        if (k.Splitter.Length > 0)
        {
            if (!SlotPieces(k.Pattern, KitSlot.Splitter).Exists(p => p.Part == k.Splitter) || ConstructParts.Find(k.Splitter) is not { } split || SplitterOutputs(k.Splitter).Count == 0)
                return $"the {k.Splitter} isn't a splitter a {k.Pattern} receiver takes";
            var gap = SplitterGap(k.Splitter);
            var across = BarrelOf(k.Pattern, KitBoreMm, k.Barrel).Across / 100f;
            if (SplitterOutputs(k.Splitter).Count > 1 && across > gap - 0.005f)
                return across <= (BarrelDie?.AcrossMin ?? 10) / 100f + 1e-3f
                    ? $"its barrels are {across:0.00} m across (the Barrel die's thinnest), and a {k.Splitter}'s outputs are {gap:0.00} m apart: a splitter with its outputs further apart, or one barrel"
                    : $"a {across:0.00} m barrel is too wide for a {k.Splitter}: its outputs are {gap:0.00} m apart (a splitter isn't pressed to the bore: a smaller bore, a wider splitter, or one barrel)";
            if (Twin && Mount != WeaponMount.Turret && ConstructParts.Find(KitReceiver()) is { } rd && rd.BoundsMax.X - rd.BoundsMin.X + SpacingCm / 100f < split.BoundsMax.X - split.BoundsMin.X - 1e-3f)
                return $"twin guns side by side are {rd.BoundsMax.X - rd.BoundsMin.X:0.00} m apart: their {k.Splitter}s ({split.BoundsMax.X - split.BoundsMin.X:0.00} m across) would meet; set them further apart, or one barrel";
        }
        if (k.Charge < PowderCharge.Min || k.Charge > PowderCharge.Max || k.Charge % 5 != 0)
            return $"its powder charge is {PowderCharge.Min} to {PowderCharge.Max}%, in 5% steps";
        if (k.Action.Length > 0 && !KitPieces(k.Pattern, PartCategory.Action).Exists(p => p.Part == k.Action))
            return $"the {k.Action} isn't an action a {k.Pattern} receiver takes";
        if (k.Feed.Length > 0 && !KitPieces(k.Pattern, PartCategory.Feed).Exists(p => p.Part == k.Feed))
            return $"the {k.Feed} isn't a feed a {k.Pattern} receiver takes";
        if (k.Muzzle.Length > 0 && !KitPieces(k.Pattern, PartCategory.Muzzle).Exists(p => p.Part == k.Muzzle))
            return $"the {k.Muzzle} isn't a muzzle device for its barrel";
        if (k.Optic.Length > 0 && !SlotPieces(k.Pattern, KitSlot.Optic).Exists(p => p.Part == k.Optic))
            return $"the {k.Optic} isn't an optic";
        if (k.Ammo.Length > 0 && !SlotPieces(k.Pattern, KitSlot.Ammo).Exists(p => p.Part == k.Ammo))
            return $"a {k.Pattern} receiver doesn't fire {k.Ammo}";
        if (k.Fitting.Length > 0)
        {
            if (!SlotPieces(k.Pattern, KitSlot.Fitting).Exists(p => p.Part == k.Fitting))
                return $"the {k.Fitting} doesn't go on a {k.Pattern} receiver";
            if (Mount == WeaponMount.Turret && GunCount > 1 && k.Feed.Length > 0)
                return $"a fitting goes on a gun's free side, and on a turret of {GunCount} guns the outer sides carry the feeds: take the feed off (the ring feeds the guns), or one gun";
            if (Mount == WeaponMount.Hardpoint && Box)
                return "a fitting goes on the gun's free side, which its ammo box takes: no ammo box (feed it from the ship), or no fitting";
        }
        foreach (var part in new[] { KitReceiver(), KitBarrel() })
        {
            if (part.Length > ConstructParts.MaxRuntimeName)
                return $"{part}: the name is too long";
            if (Pressed.IsName(part) && ConstructParts.Find(part) == null)
                return $"{part} can't be pressed: {PressWhy(part)}";
        }
        return null;
    }

    /// <summary>Why the kit's bore can't be (null: it can): off the lattice, past what the Receiver die presses, or past the mount's seat.</summary>
    private string? BoreRefusal()
    {
        var k = Kit!;
        if (k.BoreCm < 0 || k.BoreMm < 0 || k.BoreCm != 0 && k.BoreMm != 0)
            return "a receiver has one bore";
        var mm = KitBoreMm;
        var bores = KitBoresMm(Mount, k.Pattern);
        if (bores.Contains(mm))
            return null;
        var pressed = PressBoresMm(k.Pattern);
        var mount = MountNames[(int)Mount];
        if (!pressed.Contains(mm))
            return pressed.Count == 0 ? $"no {k.Pattern} receiver can be pressed"
                : $"a {k.Pattern} receiver's bore is one of the designer's steps from {BoreWords(pressed[0])} to {BoreWords(pressed[^1])} (what the Receiver die presses)";
        if (bores.Count == 0)
            return $"no {k.Pattern} receiver fits a {mount}";
        if (mm > bores[^1])
        {
            // (a seat caps the bore: name the biggest any kit mount takes, so a giant bore says where it could go, or that nothing does yet)
            var most = KitMounts.Select(m => (m, KitBoresMm(m, k.Pattern) is { Count: > 0 } b ? b[^1] : 0)).MaxBy(x => x.Item2);
            return $"a {BoreWords(mm)} bore needs a larger mount: a {mount}'s seat takes a {k.Pattern} receiver up to {BoreWords(bores[^1])}"
                + (most.Item2 > bores[^1] ? $"; a {MountNames[(int)most.m]}'s up to {BoreWords(most.Item2)}" : $"; no mount the designer has seats a bigger one yet (the Receiver die presses up to {BoreWords(pressed[^1])})");
        }
        return $"a {k.Pattern} receiver on a {mount} is {BoreWords(bores[0])} to {BoreWords(bores[^1])} across, in the designer's steps";
    }

    /// <summary>The mounts that take a gun built from pieces.</summary>
    public static readonly WeaponMount[] KitMounts = [WeaponMount.Turret, WeaponMount.Hardpoint, WeaponMount.Casemate, WeaponMount.Spinal];

    /// <summary>The kit in words, for a blueprint's description.</summary>
    private string KitWords()
    {
        var k = Kit!;
        var inv = CultureInfo.InvariantCulture;
        var barrel = k.Barrel.Length > 0 ? BarrelKindName(k.Barrel).ToLowerInvariant() : "barrel";
        return string.Create(inv, $"a {k.Pattern} gun built from pieces: a {BoreWords(KitBoreMm)} {k.Pattern} receiver, {(k.Splitter.Length > 0 ? $"a {k.Splitter} and {k.Barrels} {barrel}s" : $"a {barrel}")} {KitBarrelM:0.00} m long ({k.Calibres} calibres){(k.Muzzle.Length > 0 ? $" with a {k.Muzzle}" : "")}{(k.Feed.Length > 0 ? $", a {k.Feed}" : "")}{(k.Action.Length > 0 ? $", a {k.Action}" : "")}{(k.Optic.Length > 0 ? $", a {k.Optic}" : "")}{(k.Fitting.Length > 0 ? $", a {k.Fitting}" : "")}{(k.Ammo.Length > 0 ? $", loaded with {k.Ammo}" : "")}{(k.Charge != PowderCharge.Default ? $", a {k.Charge}% charge" : "")}");
    }

    /// <summary>A receiver step's config: its powder charge when not the standard load.</summary>
    private string KitConfig() => Kit is { } k && k.Charge != PowderCharge.Default ? $", \"config\": {{ \"charge\": {k.Charge} }}" : "";

    /// <summary>
    /// A receiver's pieces (after every step whose index a wire or link names): its barrel (or a splitter and a barrel on each output) on
    /// its front, a muzzle device on each barrel, the feed on its <paramref name="side"/> (its outer side), the action on its back, the optic
    /// on its top and the fitting on <paramref name="fitSide"/> (null: none here).
    /// </summary>
    private void KitSteps(List<string> steps, int rec, string side, bool feed = true, string? fitSide = null, bool action = true)
    {
        var k = Kit!;
        var barrel = KitBarrel();
        void BarrelOn(int on, string socket)
        {
            steps.Add(Step(barrel, on, socket, "back"));
            if (k.Muzzle.Length > 0)
                steps.Add(Step(k.Muzzle, steps.Count - 1, "front", "back"));
        }
        if (k.Splitter.Length > 0)
        {
            steps.Add(Step(k.Splitter, rec, "front", "back"));
            var split = steps.Count - 1;
            foreach (var o in SplitterOutputs(k.Splitter))
                BarrelOn(split, o);
        }
        else
            BarrelOn(rec, "front");
        if (k.Feed.Length > 0 && feed)
            steps.Add(Step(k.Feed, rec, side, side == "left" ? "right" : "left"));
        if (k.Action.Length > 0 && action) // (a gun standing on its action has it already)
            steps.Add(Step(k.Action, rec, "back", "front"));
        if (k.Optic.Length > 0)
            steps.Add(Step(k.Optic, rec, "top", "bottom"));
        if (k.Fitting.Length > 0 && fitSide != null)
            steps.Add(Step(k.Fitting, rec, fitSide, fitSide == "left" ? "right" : "left"));
    }

    /// <summary>Where a turret's gun <paramref name="g"/> of <paramref name="n"/> takes its fitting: one gun's side away from its feed, else the row's outer sides when no feed has them.</summary>
    private string? TurretFitSide(int g, int n) => Kit is not { Fitting.Length: > 0 } k ? null
        : n == 1 ? "right"
        : k.Feed.Length > 0 || g != 0 && g != n - 1 ? null
        : g == 0 ? "left" : "right";
}
