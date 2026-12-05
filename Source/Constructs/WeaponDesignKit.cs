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
    /// <summary>The receiver patterns a kit is pressed from (the Receiver die's auto ones): the bore class they fire.</summary>
    public static readonly string[] Patterns = ["rifle", "heavy", "shell"];

    public string Pattern = "heavy";
    public int BoreCm; // the receiver's across (cm; 0: its pattern's own, the catalogue receiver)
    public int BoreMm; // the receiver's across in mm when it isn't whole centimetres (0: BoreCm says it; WeaponDesign.BoreLatticeMm, SetKitBore)
    public int Calibres = 7; // the barrel's length over its across (7: what a turret S's room takes ahead of its own heavy receiver)
    public int Barrels = 1; // 1, or 2 on a Twin Splitter
    public string Action = ""; // the action bolted on the receiver's back (a construct part); "" its own stock action
    public string Feed = ""; // the feed on its side (a construct part); "" none: fed straight (the ring's feed, the plug's Ammo A)
    public string Muzzle = ""; // the muzzle device on each barrel; "" none
    public int Charge = PowderCharge.Default; // the receiver's powder charge (%)
    public bool Scope; // a Gun Scope on its top (spread x0.6)

    public GunKit Copy() => (GunKit)MemberwiseClone();

    public JsonObject ToJson()
    {
        var o = new JsonObject { ["pattern"] = Pattern, ["calibres"] = Calibres, ["barrels"] = Barrels };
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
        if (Scope)
            o["scope"] = true;
        return o;
    }

    public static GunKit FromJson(JsonObject o) => new()
    {
        Pattern = (string?)o["pattern"] ?? "heavy",
        BoreCm = (int?)o["bore"] ?? 0,
        BoreMm = (int?)o["boreMm"] ?? 0,
        Calibres = (int?)o["calibres"] ?? 7,
        Barrels = (int?)o["barrels"] ?? 1,
        Action = (string?)o["action"] ?? "",
        Feed = (string?)o["feed"] ?? "",
        Muzzle = (string?)o["muzzle"] ?? "",
        Charge = (int?)o["charge"] ?? PowderCharge.Default,
        Scope = (bool?)o["scope"] ?? false,
    };
}

public sealed partial class WeaponDesign
{
    /// <summary>The gun's name in a design file when it is built from pieces (<see cref="Kit"/>): an older game refuses it by name ("assembly isn't a ship gun").</summary>
    public const string Assembly = "assembly";

    /// <summary>The gun built from pieces (null: the whole gun <see cref="Gun"/>). A turret's and a hardpoint's; a casemate and a spinal mount take whole guns.</summary>
    public GunKit? Kit;

    /// <summary>Does this mount take a gun built from pieces? (A casemate's and a spinal cradle's breech takes a gun by its back, where a kit's action goes.)</summary>
    public static bool KitMount(WeaponMount m) => m is WeaponMount.Turret or WeaponMount.Hardpoint;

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
    public static (int Across, float BoreMm) BarrelOf(string pattern, int mm)
    {
        var b = PlainBarrel;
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
        if (Mount != WeaponMount.Turret || all.Count == 0 || FromJson(ToJson(), out _, false) is not { Kit: not null } copy)
            return all;
        int lo = 0, hi = all.Count - 1, best = -1;
        while (lo <= hi) // (a bigger bore never fits where a smaller one didn't: the largest that fits, by halves)
        {
            var mid = (lo + hi) / 2;
            copy.SetKitBore(all[mid]);
            copy.KitClampBarrel();
            if (copy.Fit().Why == null)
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
        var (a, bore) = BarrelOf(k.Pattern, KitBoreMm);
        if (BarrelDie is not { } die || PlainBarrel is not { } p || Pressed.ParseBlank($"{ShapeWord(p.Preset)} {a}x{a}x{a * k.Calibres} steel") is not { } blank)
            return "Gun Barrel";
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
    public float KitBarrelM => Kit is { } k ? BarrelOf(k.Pattern, KitBoreMm).Across * k.Calibres / 100f : 0;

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
            if (mount is { } m && m != WeaponMount.Turret && (w > 0.9f || l > 1.0f)) // (a turret's pivot is made to the gun: its limit is the biggest ring and socket, TurretFit)
                continue;
            list.Add(mm);
        }
        return list;
    }

    /// <summary>The barrel lengths (calibres) the Barrel die presses at the kit's across: its aspect band and longest blank.</summary>
    public static (int Least, int Most) KitCalibres(string pattern, int bore) => KitCalibresMm(pattern, bore * 10);

    /// <summary><see cref="KitCalibres"/> at a bore in mm.</summary>
    public static (int Least, int Most) KitCalibresMm(string pattern, int mm)
    {
        if (BarrelDie is not { } d)
            return (2, 16);
        var a = BarrelOf(pattern, mm).Across;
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
        var (least, most) = KitCalibresMm(k.Pattern, KitBoreMm);
        if (Mount == WeaponMount.Turret)
            return (least, most); // (a turret's barrels may overhang its socket: what they sweep is checked against the ship, brief 1)
        var room = L * 0.5f + (Style == "Proud" ? ModuleSocketTable.Current.Side : ModuleCut.WellSide) - 0.002f;
        var at = Mount == WeaponMount.Hardpoint ? L * 0.5f - 0.5f : 0; // (a hardpoint's guns on the back row's middle: HardpointText)
        var free = room + at;
        if (ConstructParts.Find(KitReceiver()) is { } rd)
            free -= -rd.BoundsMin.Z; // (its front, ahead of its bottom socket's middle)
        if (k.Barrels == 2 && ConstructParts.Find("Twin Splitter") is { } sp)
            free -= sp.BoundsMax.Z - sp.BoundsMin.Z;
        if (k.Muzzle.Length > 0 && ConstructParts.Find(k.Muzzle) is { } md)
            free -= md.BoundsMax.Z - md.BoundsMin.Z;
        var fits = (int)MathF.Floor(free * 100 / Math.Max(1, BarrelOf(k.Pattern, KitBoreMm).Across) + 1e-3f);
        return (least, Math.Max(least - 1, Math.Min(most, fits)));
    }

    /// <summary>A kit piece offered: its construct part, the builder part it is, and what it does in words.</summary>
    public sealed record KitPiece(string Part, string Builder, string About);

    private static readonly Dictionary<(string, PartCategory), List<KitPiece>> _pieces = [];

    /// <summary>
    /// The construct gun parts of builder category <paramref name="cat"/> (action, feed, muzzle) that the builder's rules let on this
    /// pattern's receiver (BuildRules.SocketWhy: a feed's bores, an action's kind); one part per builder part, in the part list's order.
    /// </summary>
    public static List<KitPiece> KitPieces(string pattern, PartCategory cat)
    {
        lock (_pieces)
        {
            if (_pieces.TryGetValue((pattern, cat), out var have))
                return have;
            var list = new List<KitPiece>();
            if (ReceiverDie?.Pattern(pattern)?.Like is { } rd && Parts.Find(rd.GunReceiver) is { Receiver: not null } rec)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var barrel = Parts.Find("Standard Barrel");
                foreach (var d in ConstructParts.All)
                {
                    if (d.Role != PartRole.GunPart || d.Retired || d.Legacy || d.Stage || d.CreativeOnly || Parts.Find(d.GunPartName) is not { } bp || bp.Category != cat || !seen.Add(bp.Name))
                        continue;
                    var root = new BuildNode(rec);
                    string? why;
                    if (cat == PartCategory.Muzzle)
                    {
                        if (barrel == null || Array.Find(rec.Sockets, x => x.Type == "barrel") is not { } bs || Array.Find(barrel.Sockets, x => x.Type == "muzzle") is not { } ms)
                            continue;
                        var bn = root.Attach(bs.Name, barrel);
                        why = BuildRules.SocketWhy(bn, ms, bp);
                    }
                    else
                        why = Array.Find(rec.Sockets, x => x.Type == bp.Mount) is { } s ? BuildRules.SocketWhy(root, s, bp) : "no socket";
                    if (why != null)
                        continue;
                    var about = cat switch
                    {
                        PartCategory.Action when bp.Action is { } a => $"{a.FireType}, {a.Rpm} rpm",
                        PartCategory.Feed => $"{bp.Name}",
                        _ => bp.Name,
                    };
                    list.Add(new KitPiece(d.Name, bp.Name, about));
                }
            }
            _pieces[(pattern, cat)] = list;
            return list;
        }
    }

    // ---- Placing pieces (the Weapon Designer's drag and drop) ----------------------------------------------------------------------

    /// <summary>The places on a kit's gun a piece goes: the receiver, its barrel (one, or a Twin Splitter and two), a muzzle device on each barrel, the action on its back, a feed on its side and a scope on its top.</summary>
    public enum KitSlot { Receiver, Barrel, Muzzle, Action, Feed, Scope }

    public const int KitSlots = 6;

    /// <summary>The catalogue receiver of a pattern (the Receiver die's preset part), or null.</summary>
    public static ConstructPartDef? PatternReceiver(string pattern) => ReceiverDie?.Pattern(pattern)?.Like;

    /// <summary>The builder category of a slot's pieces (actions, feeds and muzzle devices are listed per receiver pattern: <see cref="KitPieces"/>).</summary>
    public static PartCategory? SlotCategory(KitSlot s) => s switch
    {
        KitSlot.Action => PartCategory.Action,
        KitSlot.Feed => PartCategory.Feed,
        KitSlot.Muzzle => PartCategory.Muzzle,
        _ => null,
    };

    /// <summary>The receiver patterns whose receiver takes <paramref name="part"/> in slot <paramref name="s"/> (every pattern for the other slots).</summary>
    public static List<string> PatternsTaking(KitSlot s, string part)
    {
        var list = new List<string>();
        foreach (var p in GunKit.Patterns)
            if (SlotCategory(s) is not { } cat || KitPieces(p, cat).Exists(x => x.Part == part))
                list.Add(p);
        return list;
    }

    /// <summary>
    /// Puts a piece on the gun (the Weapon Designer's drop): a receiver pattern, "1" or "2" barrels, an action, feed or muzzle device by part
    /// name, or the scope ("" takes the piece off). A whole gun is set aside for a kit. A new receiver pattern drops the pieces its receiver
    /// doesn't take. The barrel is cut back to what fits. Returns why it can't go on (null: it went on).
    /// </summary>
    public string? KitFit(KitSlot slot, string value)
    {
        if (!KitMount(Mount))
            return "a casemate and a spinal mount take a whole gun (their breech takes the gun by its back)";
        var k = Kit ??= new GunKit();
        switch (slot)
        {
            case KitSlot.Receiver:
                if (Array.IndexOf(GunKit.Patterns, value) < 0)
                    return $"a gun's receiver is a {string.Join(", ", GunKit.Patterns)} one";
                if (k.Pattern == value)
                    return null;
                k.Pattern = value;
                (k.BoreCm, k.BoreMm) = (0, 0);
                if (!KitPieces(value, PartCategory.Action).Exists(x => x.Part == k.Action))
                    k.Action = "";
                if (!KitPieces(value, PartCategory.Feed).Exists(x => x.Part == k.Feed))
                    k.Feed = "";
                if (!KitPieces(value, PartCategory.Muzzle).Exists(x => x.Part == k.Muzzle))
                    k.Muzzle = "";
                break;
            case KitSlot.Barrel:
                k.Barrels = value == "2" ? 2 : 1;
                break;
            case KitSlot.Scope:
                k.Scope = value.Length > 0;
                break;
            default:
                var cat = SlotCategory(slot)!.Value;
                if (value.Length > 0 && !KitPieces(k.Pattern, cat).Exists(x => x.Part == value))
                {
                    var takes = PatternsTaking(slot, value);
                    return takes.Count == 0 ? $"the {value} fits none of these receivers" : $"the {value} fits a {string.Join(" or ", takes)} receiver, not this {k.Pattern} one";
                }
                if (slot == KitSlot.Action)
                    k.Action = value;
                else if (slot == KitSlot.Feed)
                    k.Feed = value;
                else
                    k.Muzzle = value;
                break;
        }
        KitClampBarrel();
        return null;
    }

    /// <summary>The kit's barrel cut back to the lengths that fit (a wider bore, a splitter or a muzzle device may leave less room).</summary>
    public void KitClampBarrel()
    {
        if (Kit is { } k && KitLengths() is var (lo, hi) && hi >= lo)
            k.Calibres = Math.Clamp(k.Calibres, lo, hi);
    }

    /// <summary>What sits in a slot now (a part name, or "" when it is empty), for the designer's slot labels.</summary>
    public string KitInSlot(KitSlot s) => Kit is not { } k ? "" : s switch
    {
        KitSlot.Receiver => KitReceiver(),
        KitSlot.Barrel => k.Barrels == 2 ? "Twin Splitter" : KitBarrel(),
        KitSlot.Muzzle => k.Muzzle,
        KitSlot.Action => k.Action,
        KitSlot.Feed => k.Feed,
        _ => k.Scope ? "Gun Scope" : "",
    };

    /// <summary>
    /// The fire rate (rpm) this kit would have with action <paramref name="action"/> (a construct part, "" its stock one): the builder's own
    /// numbers (BuildStats.ReceiverStats on its pieces) and the pressed receiver's rate law (ReceiverMerge.json), as BuildReceiver puts them
    /// together. For the designer's action list; the numbers shown for the design itself are read off the built module.
    /// </summary>
    public int KitRpm(string action)
    {
        if (Kit is not { } k || ReceiverDie?.Pattern(k.Pattern)?.Like is not { } rd || Parts.Find(rd.GunReceiver) is not { Receiver: not null } rec)
            return 0;
        try
        {
            var root = new BuildNode(rec);
            var act = action.Length > 0 ? ConstructParts.Find(action) is { } ad ? Parts.Find(ad.GunPartName) : null : Parts.Find(rd.GunAction);
            if (act != null && Array.Find(rec.Sockets, x => x.Type == "action") is { } asock)
                root.Attach(asock.Name, act);
            if (k.Feed.Length > 0 && ConstructParts.Find(k.Feed) is { } fd && Parts.Find(fd.GunPartName) is { } fp && Array.Find(rec.Sockets, x => x.Type == "feed") is { } fs)
                root.Attach(fs.Name, fp);
            if (Parts.Find("FMJ") is { } ammo && Array.Find(rec.Sockets, x => x.Type == "ammo") is { } ms)
                root.Attach(ms.Name, ammo);
            if (Parts.Find("Standard Barrel") is { } barrel && Array.Find(rec.Sockets, x => x.Type == "barrel") is { } bs)
            {
                if (k.Barrels == 2 && Parts.Find("Y-Splitter") is { } split)
                {
                    var sn = root.Attach(bs.Name, split);
                    foreach (var o in split.Sockets.Where(x => x.Type == "barrel"))
                        sn.Attach(o.Name, barrel);
                }
                else
                    root.Attach(bs.Name, barrel);
            }
            var res = BuildStats.ReceiverStats(rd.Name, root, null, k.Charge);
            return Math.Max(1, (int)MathF.Round(res.Def.Rpm * ReceiverMergeRules.Times(KitScale, ReceiverMergeRules.Current.FireRate)));
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NullReferenceException)
        {
            return 0;
        }
    }

    /// <summary>The pieces the kit's gun is built of, by part name (one gun's; a twin mount has two of each).</summary>
    public List<string> KitPartNames()
    {
        var list = new List<string>();
        if (Kit is not { } k)
            return list;
        list.Add(KitReceiver());
        if (k.Barrels == 2)
            list.Add("Twin Splitter");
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
        if (k.Scope)
            list.Add("Gun Scope");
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
            return "a casemate and a spinal mount take a whole gun (their breech takes the gun by its back)";
        if (Array.IndexOf(GunKit.Patterns, k.Pattern) < 0)
            return $"a gun's receiver is a {string.Join(", ", GunKit.Patterns)} one";
        if (BoreRefusal() is { } boreWhy)
            return boreWhy;
        var (least, most) = KitLengths();
        if (most < least)
            return $"no barrel fits ahead of this receiver inside the socket's room{(k.Muzzle.Length > 0 || k.Barrels == 2 ? " (without its muzzle device or splitter one might)" : "")}";
        if (k.Calibres < least || k.Calibres > most)
            return $"its barrel is {least} to {most} calibres long here: {(k.Calibres > most && most < KitCalibresMm(k.Pattern, KitBoreMm).Most ? "a longer one reaches past the socket's room" : "what the Barrel die presses")}";
        if (k.Barrels is not (1 or 2))
            return "a gun has one barrel, or two on a Twin Splitter";
        if (k.Barrels == 2 && ConstructParts.Find("Twin Splitter") is { } split && ConstructParts.Find(KitBarrel()) is { } bd
            && Array.Find(split.Sockets, x => x.Name == "front-l") is { Name: not null } l && Array.Find(split.Sockets, x => x.Name == "front-r") is { Name: not null } r)
        {
            var gap = MathF.Abs(l.At.X - r.At.X);
            if (bd.BoundsMax.X - bd.BoundsMin.X > gap - 0.005f)
                return $"a {BarrelOf(k.Pattern, KitBoreMm).Across / 100f:0.00} m barrel is too wide for a Twin Splitter: its outputs are {gap:0.00} m apart";
            if (Twin && Mount != WeaponMount.Turret && ConstructParts.Find(KitReceiver()) is { } rd && rd.BoundsMax.X - rd.BoundsMin.X + SpacingCm / 100f < split.BoundsMax.X - split.BoundsMin.X - 1e-3f)
                return $"twin guns side by side are {rd.BoundsMax.X - rd.BoundsMin.X:0.00} m apart: their Twin Splitters ({split.BoundsMax.X - split.BoundsMin.X:0.00} m across) would meet; set them further apart, or one barrel";
        }
        if (k.Charge < PowderCharge.Min || k.Charge > PowderCharge.Max || k.Charge % 5 != 0)
            return $"its powder charge is {PowderCharge.Min} to {PowderCharge.Max}%, in 5% steps";
        if (k.Action.Length > 0 && !KitPieces(k.Pattern, PartCategory.Action).Exists(p => p.Part == k.Action))
            return $"the {k.Action} isn't an action a {k.Pattern} receiver takes";
        if (k.Feed.Length > 0 && !KitPieces(k.Pattern, PartCategory.Feed).Exists(p => p.Part == k.Feed))
            return $"the {k.Feed} isn't a feed a {k.Pattern} receiver takes";
        if (k.Muzzle.Length > 0 && !KitPieces(k.Pattern, PartCategory.Muzzle).Exists(p => p.Part == k.Muzzle))
            return $"the {k.Muzzle} isn't a muzzle device for its barrel";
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
            return $"a {BoreWords(mm)} bore needs a larger mount: a {mount}'s seat takes a {k.Pattern} receiver up to {BoreWords(bores[^1])}{(Mount == WeaponMount.Turret ? "" : " (its plug's 1 m cell)")}"
                + (most.Item2 > bores[^1] ? $"; a {MountNames[(int)most.m]}'s up to {BoreWords(most.Item2)}" : $"; no mount the designer has seats a bigger one yet (the Receiver die presses up to {BoreWords(pressed[^1])})");
        }
        return $"a {k.Pattern} receiver on a {mount} is {BoreWords(bores[0])} to {BoreWords(bores[^1])} across, in the designer's steps";
    }

    /// <summary>The mounts that take a gun built from pieces.</summary>
    public static readonly WeaponMount[] KitMounts = [WeaponMount.Turret, WeaponMount.Hardpoint];

    /// <summary>The kit in words, for a blueprint's description.</summary>
    private string KitWords()
    {
        var k = Kit!;
        var inv = CultureInfo.InvariantCulture;
        return string.Create(inv, $"a {k.Pattern} gun built from pieces: a {BoreWords(KitBoreMm)} {k.Pattern} receiver, {(k.Barrels == 2 ? "a Twin Splitter and two barrels" : "a barrel")} {KitBarrelM:0.00} m long ({k.Calibres} calibres){(k.Muzzle.Length > 0 ? $" with a {k.Muzzle}" : "")}{(k.Feed.Length > 0 ? $", a {k.Feed}" : "")}{(k.Action.Length > 0 ? $", a {k.Action}" : "")}{(k.Scope ? ", a Gun Scope" : "")}{(k.Charge != PowderCharge.Default ? $", a {k.Charge}% charge" : "")}");
    }

    /// <summary>A receiver step's config: its powder charge when not the standard load.</summary>
    private string KitConfig() => Kit is { } k && k.Charge != PowderCharge.Default ? $", \"config\": {{ \"charge\": {k.Charge} }}" : "";

    /// <summary>
    /// A receiver's pieces (after every step whose index a wire or link names): its barrel (or Twin Splitter and two barrels) on its front,
    /// a muzzle device on each barrel, the feed on its <paramref name="side"/> (its outer side), the action on its back and the scope on its top.
    /// </summary>
    private void KitSteps(List<string> steps, int rec, string side, bool feed = true)
    {
        var k = Kit!;
        var barrel = KitBarrel();
        void BarrelOn(int on, string socket)
        {
            steps.Add(Step(barrel, on, socket, "back"));
            if (k.Muzzle.Length > 0)
                steps.Add(Step(k.Muzzle, steps.Count - 1, "front", "back"));
        }
        if (k.Barrels == 2)
        {
            steps.Add(Step("Twin Splitter", rec, "front", "back"));
            var split = steps.Count - 1;
            BarrelOn(split, "front-l");
            BarrelOn(split, "front-r");
        }
        else
            BarrelOn(rec, "front");
        if (k.Feed.Length > 0 && feed)
            steps.Add(Step(k.Feed, rec, side, side == "left" ? "right" : "left"));
        if (k.Action.Length > 0)
            steps.Add(Step(k.Action, rec, "back", "front"));
        if (k.Scope)
            steps.Add(Step("Gun Scope", rec, "top", "bottom"));
    }
}
