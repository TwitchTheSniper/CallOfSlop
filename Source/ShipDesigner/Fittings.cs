using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>How a piece meets the room it stands in (the wall-mounted fittings plan): on the floor; against a wall's surface; half sunk into
/// the wall (semi-recessed); or sunk until its front is level with the wall's face (flush). A recessed one cuts its well through the room's
/// lining (<see cref="Fittings.Wells"/>). Through mounts come later.</summary>
public enum Mount
{
    Floor,
    Surface,
    Semi,
    Flush,
}

/// <summary>
/// The fittings catalogue (Karl, 2026-12-06: "parts with general purposes, each made by different manufacturers with their own modifiers and
/// look"; the plan's phase 4). A fitting is three layers, read from data at start-up:
/// <list type="bullet">
/// <item><b>Function</b> (Constructs/Fittings/Functions.json): what it does, generic and set per use (a Console runs sensors, gunnery, comms,
/// the crew or repairs; a Locker holds kit, suits or guns), with the generic consumables and wear parts any maker's unit takes. A function is a
/// piece kind: its name is <see cref="Piece.Kind"/>.</item>
/// <item><b>Maker</b> (Constructs/Fittings/Makers/*.json, one file each): a named manufacturer, its seed (origin, founding job, design age,
/// obsession, flaw and its look) and its modifiers against the functions' base stats. The modifiers are read and checked now; nothing applies
/// them until the base stats (phase 6) and wear (phase 7) exist.</item>
/// <item><b>Variant</b> (in its maker's file): how that maker builds that function: the game part it is built as, the mounts it allows, its
/// size (the face's width, its depth, its height) and its description. A placed piece names its maker and variant
/// (<see cref="Piece.Maker"/>, <see cref="Piece.Variant"/>).</item>
/// </list>
/// A file that is wrong is refused with a reason (a log line "[fittings] REFUSED ..."), a variant that is wrong is left out with one, so
/// nothing is dropped without a word. The game reads the files next to the exe; the web page reads its built-in copies
/// (tools/ship-designer, <see cref="Source"/>). Every variant is built as its game part (<see cref="DesignRealParts"/>), placed against its
/// room's nearest wall (<see cref="Mount.Surface"/>: <see cref="DesignSeats.PlaceOf"/>).
/// </summary>
public static class Fittings
{
    /// <summary>A function: its name (the piece kind), palette group, description, and the generic consumables and wear parts it takes.</summary>
    public sealed record Function(string Name, string Group, string Desc, string[] Consumables, string[] Wear);

    /// <summary>A maker's build of a function: the game part it is (its name and file under Constructs/Parts), the mounts it allows, its face's
    /// width, its depth and its height (m: the drawing's stand-in where neither the game nor the page knows the part), its description, and
    /// the game's storage part it is, if any (its slots counted as a store: DesignStats).</summary>
    public sealed record Variant(string Maker, string Function, string Name, string Part, string File, Mount[] Mounts, double W, double D, double H, string Desc, string? Store);

    /// <summary>A manufacturer: its name, its seed's facts and looks by key, its modifiers (percentages against the base stats; "size steps" in
    /// whole steps), and its variants.</summary>
    public sealed record Maker(string Name, Dictionary<string, string> Seed, Dictionary<string, double> Modifiers, Variant[] Variants);

    /// <summary>The catalogue as read.</summary>
    public sealed record Table(Function[] Functions, Maker[] Makers);

    /// <summary>The longest name a function, maker or variant may have, and the most of each a catalogue holds.</summary>
    public const int MaxName = 48, MaxFunctions = 64, MaxMakers = 16, MaxVariants = 256;

    /// <summary>A seed's keys (the page's "Manufacturers start as seeds"): its facts, then its design elements.</summary>
    public static readonly string[] SeedKeys = ["origin", "founding job", "design age", "obsession", "flaw", "materials", "colour", "forms", "fasteners", "handles", "marks", "lamps", "wear"];

    /// <summary>A maker's modifiers, each a percentage against a function's base stats, and "size steps": how many 0.25 m face and 0.15 m depth steps bigger (or smaller) its units run.</summary>
    public static readonly string[] ModifierKeys = ["reliability", "efficiency", "mass", "power", "price", "consumables", "size steps"];

    /// <summary>
    /// Where the files come from: the functions' text, and each maker file's name and text. Set once at start-up by the web page (its
    /// built-in copies); the game's default reads Constructs/Fittings next to the exe.
    /// </summary>
    public static Func<(string? Functions, IEnumerable<(string File, string Text)> Makers)> Source = FromDisk;

    private static Table? _table;
    private static Dictionary<string, Function> _byName = new(StringComparer.Ordinal);

    /// <summary>The catalogue (read on first use).</summary>
    public static Table Current
    {
        get
        {
            if (_table is null)
            {
                _table = Read(Source());
                _byName = _table.Functions.ToDictionary(f => f.Name, StringComparer.Ordinal);
            }
            return _table;
        }
    }

    private static (string?, IEnumerable<(string, string)>) FromDisk()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Constructs", "Fittings");
        var fn = Path.Combine(dir, "Functions.json");
        var makers = Path.Combine(dir, "Makers");
        return (File.Exists(fn) ? File.ReadAllText(fn) : null,
            Directory.Exists(makers) ? Directory.GetFiles(makers, "*.json").Order(StringComparer.Ordinal).Select(f => (Path.GetFileName(f), File.ReadAllText(f))).ToList() : []);
    }

    private static void Refuse(string what, string why) => Console.WriteLine($"[fittings] REFUSED {what}: {why}");

    /// <summary>Reads the catalogue from its texts: each file refused whole when it can't be read, each entry left out when it is wrong, with a line saying why.</summary>
    public static Table Read((string? Functions, IEnumerable<(string File, string Text)> Makers) src)
    {
        var functions = new List<Function>();
        if (src.Functions is null)
            Refuse("Functions.json", "no such file: the catalogue has no functions");
        else if (Parse(src.Functions, "Functions.json") is { } fo)
        {
            if ((string?)fo["format"] != "CallOfSlop fitting functions")
                Refuse("Functions.json", "its format isn't \"CallOfSlop fitting functions\"");
            else
                foreach (var n in fo["functions"]?.AsArray() ?? [])
                {
                    if (n is not JsonObject o)
                        continue;
                    var name = (string?)o["name"] ?? "";
                    if (BadName(name) is { } why)
                        Refuse($"Functions.json function \"{name}\"", why);
                    else if (functions.Any(f => f.Name == name))
                        Refuse($"Functions.json function \"{name}\"", "a second function of that name");
                    else if (functions.Count >= MaxFunctions)
                        Refuse($"Functions.json function \"{name}\"", $"at most {MaxFunctions} functions");
                    else if ((string?)o["group"] is not { Length: > 0 } group || Array.IndexOf(DesignFurnishings.Groups, group) < 0)
                        Refuse($"Functions.json function \"{name}\"", $"its group is one of {string.Join(", ", DesignFurnishings.Groups)}");
                    else
                        functions.Add(new(name, group, (string?)o["desc"] ?? "", Strings(o["consumables"]), Strings(o["wear"])));
                }
        }
        var makers = new List<Maker>();
        foreach (var (file, text) in src.Makers)
        {
            if (Parse(text, file) is not { } mo)
                continue;
            var name = (string?)mo["name"] ?? "";
            if ((string?)mo["format"] != "CallOfSlop fitting maker")
            {
                Refuse(file, "its format isn't \"CallOfSlop fitting maker\"");
                continue;
            }
            if (BadName(name) is { } bad || makers.Any(m => m.Name == name) && (bad = "a second maker of that name") is not null || makers.Count >= MaxMakers && (bad = $"at most {MaxMakers} makers") is not null)
            {
                Refuse(file, bad);
                continue;
            }
            var seed = new Dictionary<string, string>(StringComparer.Ordinal);
            if (mo["seed"] is JsonObject so)
                foreach (var (k, v) in so)
                {
                    if (Array.IndexOf(SeedKeys, k) < 0)
                        Refuse($"{file} seed \"{k}\"", $"a seed's keys are {string.Join(", ", SeedKeys)}");
                    else if (v is JsonValue sv && sv.TryGetValue<string>(out var s))
                        seed[k] = s;
                }
            var mods = new Dictionary<string, double>(StringComparer.Ordinal);
            if (mo["modifiers"] is JsonObject mods0)
                foreach (var (k, v) in mods0)
                {
                    if (Array.IndexOf(ModifierKeys, k) < 0)
                        Refuse($"{file} modifier \"{k}\"", $"a maker's modifiers are {string.Join(", ", ModifierKeys)}");
                    else if (v is not JsonValue mv || !mv.TryGetValue<double>(out var x) || !double.IsFinite(x))
                        Refuse($"{file} modifier \"{k}\"", "not a number");
                    else if (k == "size steps" ? x != Math.Round(x) || x is < -2 or > 3 : x is < -90 or > 300)
                        Refuse($"{file} modifier \"{k}\"", k == "size steps" ? "a whole number of steps from -2 to 3" : "a percentage from -90 to 300");
                    else
                        mods[k] = x;
                }
            var variants = new List<Variant>();
            foreach (var n in mo["variants"]?.AsArray() ?? [])
            {
                if (n is not JsonObject o)
                    continue;
                var vn = (string?)o["name"] ?? "";
                var fn = (string?)o["function"] ?? "";
                var what = $"{file} variant \"{vn}\"";
                if (BadName(vn) is { } why)
                    Refuse(what, why);
                else if (!functions.Any(f => f.Name == fn))
                    Refuse(what, $"no function \"{fn}\" in Functions.json");
                else if (variants.Any(v => v.Name == vn && v.Function == fn))
                    Refuse(what, $"a second {fn} of that name");
                else if (variants.Count >= MaxVariants)
                    Refuse(what, $"at most {MaxVariants} variants a maker");
                else if ((string?)o["part"] is not { Length: > 0 and <= DesignCatalogue.MaxPart } part)
                    Refuse(what, "it names no game part");
                else if ((string?)o["file"] is not { } pf || !pf.EndsWith(".json", StringComparison.Ordinal) || pf.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(pf))
                    Refuse(what, "its part's file is a .json path under Constructs/Parts");
                else if (Mounts(o["mounts"]) is not { Length: > 0 } mounts)
                    Refuse(what, $"its mounts are a list of {string.Join(", ", Enum.GetNames<Mount>().Select(m => m.ToLowerInvariant()))}");
                else if (mounts.Contains(Mount.Floor) && mounts.Length > 1)
                    Refuse(what, "a floor piece has no other mount (the wall mounts are surface, and semi, flush and through from phase 5)");
                else if (o["size"] is not JsonArray { Count: 3 } sz || sz.Any(x => x is not JsonValue xv || !xv.TryGetValue<double>(out var xd) || xd is <= 0 or > 10))
                    Refuse(what, "its size is [width, depth, height], each over 0 and at most 10 m");
                else
                    variants.Add(new(name, fn, vn, part, pf, mounts, (double)sz[0]!, (double)sz[1]!, (double)sz[2]!, (string?)o["desc"] ?? "", (string?)o["store"] is { Length: > 0 } st ? st : null));
            }
            makers.Add(new(name, seed, mods, [.. variants]));
        }
        foreach (var f in functions)
            if (!makers.Any(m => m.Variants.Any(v => v.Function == f.Name)))
                Console.WriteLine($"[fittings] the {f.Name} has no maker's variant: it is left out of the palette");
        return new([.. functions], [.. makers]);
    }

    private static JsonObject? Parse(string text, string file)
    {
        try
        {
            if (JsonNode.Parse(text) is JsonObject o)
                return o;
            Refuse(file, "not a JSON object");
        }
        catch (JsonException e)
        {
            Refuse(file, e.Message);
        }
        return null;
    }

    private static string? BadName(string s) =>
        s.Length == 0 ? "no name" : s.Length > MaxName ? $"a name is at most {MaxName} characters" : s.Any(c => c is < ' ' or > '~') ? "a name is plain ASCII" : null;

    private static string[] Strings(JsonNode? n) => [.. (n as JsonArray ?? []).Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).OfType<string>()];

    private static Mount[]? Mounts(JsonNode? n)
    {
        var o = new List<Mount>();
        foreach (var x in n as JsonArray ?? [])
        {
            if (x is not JsonValue v || !v.TryGetValue<string>(out var s) || !Enum.TryParse<Mount>(s, true, out var m) || o.Contains(m))
                return null;
            o.Add(m);
        }
        return [.. o];
    }

    // ---- what the designer asks

    /// <summary>The functions that have a variant (the palette's).</summary>
    public static IEnumerable<Function> Offered => Current.Functions.Where(f => Current.Makers.Any(m => m.Variants.Any(v => v.Function == f.Name)));

    /// <summary>Whether a piece kind is a catalogue function.</summary>
    public static bool IsFunction(string kind)
    {
        _ = Current;
        return _byName.ContainsKey(kind);
    }

    public static Function? FunctionOf(string kind)
    {
        _ = Current;
        return _byName.GetValueOrDefault(kind);
    }

    /// <summary>The makers that build a function.</summary>
    public static IEnumerable<Maker> MakersOf(string function) => Current.Makers.Where(m => m.Variants.Any(v => v.Function == function));

    /// <summary>A piece's maker: its own, else the first that builds its function (null: not a function, or nobody builds it).</summary>
    public static Maker? MakerOf(Piece p) =>
        !IsFunction(p.Kind) ? null : MakersOf(p.Kind).FirstOrDefault(m => m.Name == p.Maker) ?? MakersOf(p.Kind).FirstOrDefault();

    /// <summary>A piece's variant: its own, else its maker's first of its function (null: not a catalogue piece).</summary>
    public static Variant? VariantOf(Piece p) =>
        MakerOf(p) is not { } m ? null : Array.Find(m.Variants, v => v.Function == p.Kind && v.Name == p.Variant) ?? Array.Find(m.Variants, v => v.Function == p.Kind);

    /// <summary>Whether a piece is of the variant named <paramref name="variant"/> (a Console set to run the crew, a Control panel that is the Utilities console).</summary>
    public static bool Is(Piece p, string variant) => VariantOf(p)?.Name == variant;

    /// <summary>A piece's name as the player reads it: its variant's ("Sensor console"), else its kind.</summary>
    public static string NameOf(Piece p) => VariantOf(p)?.Name ?? p.Kind;

    /// <summary>Every variant of every maker.</summary>
    public static IEnumerable<Variant> Variants => Current.Makers.SelectMany(m => m.Variants);

    /// <summary>The palette's kinds: one a function (the variant and maker are picked in the piece's panel).</summary>
    public static PieceKind[] Kinds => [.. Offered.Select(f => new PieceKind(f.Name, f.Group, "skin", "seat", "any room",
        f.Desc + " Pick its maker and variant in its panel. Drop it by a room: it stands against the room's nearest wall.", _ => { }))];

    /// <summary>
    /// A catalogue piece as the room's furniture is placed (<see cref="DesignFurnishings.Fur"/>): its variant's footprint and height (the
    /// game part's own replace them where it is known: <see cref="DesignRealParts.Half"/>), against the room's nearest wall. Null: not a
    /// catalogue piece.
    /// </summary>
    public static DesignFurnishings.Fur? FurOf(Piece p)
    {
        if (VariantOf(p) is not { } v || FunctionOf(v.Function) is not { } f)
            return null;
        lock (_furs)
        {
            if (!_furs.TryGetValue(v, out var fur))
                _furs[v] = fur = new(v.Function, f.Group, v.W / 2, v.D / 2, v.H, v.Mounts[0], v.Desc, _ => { }) { Store = v.Store };
            return fur;
        }
    }

    private static readonly Dictionary<Variant, DesignFurnishings.Fur> _furs = [];

    /// <summary>How a piece is mounted: its own pick where its variant allows it, else its variant's first (a non-catalogue piece: its own
    /// furniture's, Floor for anything else).</summary>
    public static Mount MountOf(Piece p) =>
        VariantOf(p) is { } v ? (p.Mounted is { } m && Array.IndexOf(v.Mounts, m) >= 0 ? m : v.Mounts[0]) : DesignFurnishings.Of(p.Kind)?.Mount ?? Mount.Floor;

    /// <summary>Whether a mount sinks the piece into its wall.</summary>
    public static bool Recessed(Mount m) => m is Mount.Semi or Mount.Flush;

    /// <summary>A flush fitting's front stands this far proud of the wall's face (m), so the two never share a plane.</summary>
    public const double FlushProud = 0.004;

    /// <summary>The highest a fitting's foot is lifted off its floor (m).</summary>
    public const double MaxUp = 3;

    /// <summary>
    /// Where a recessed piece of depth <paramref name="depth"/> (m, front to back) has its middle, out from its wall's face into the room: a
    /// semi-recessed one at the face, a flush one with its front <see cref="FlushProud"/> proud of it.
    /// </summary>
    public static double MiddleOff(Mount m, double depth) => m == Mount.Flush ? FlushProud - depth / 2 : 0;

    /// <summary>How far in from its box a room's walls show their face to the room (m): its shell, and its interior's panels where it has them.</summary>
    public static double WallFace(Room r) =>
        DesignScene.ShellDepth(r) + (r.Interior == "Off" ? 0 : r.Wear is "Worn" or "Wrecked" ? DesignScene.BoreWornPanel : DesignScene.BoreWallPanel);

    /// <summary>How deep a recessed piece's body goes behind the wall's face (m): half its depth, or all of it bar the proud front.</summary>
    public static double Behind(Mount m, double depth) => m switch
    {
        Mount.Semi => depth / 2,
        Mount.Flush => depth - FlushProud,
        _ => 0,
    };

    /// <summary>The well's opening stands this far clear of a recessed piece's body all round (m): the shadow gap.</summary>
    public const double WellSide = Tolerances.ShadowGap;

    /// <summary>A recessed well's sleeve: the dark steel bezel lining the cut through the room's lining.</summary>
    public const string BezelColour = "#26292c";

    /// <summary>
    /// Each recessed fitting's well (Karl, 2026-12-06: "a square cut out of the lining"): a box through its room's wall lining (and its
    /// interior panels) round its body, <see cref="WellSide"/> clear all round, from just inside the room to its body's back. It is a bore
    /// (<see cref="DesignScene.Void"/>, <c>Well</c>): the room's shell splits its cells at its edges and leaves them out, the panels are cut
    /// round it (<see cref="BoreCutter"/>), and its sleeve through the lining is a bezel (<see cref="BezelColour"/>:
    /// <see cref="DesignScene.BoreFrames"/>). Every copy, mirrored and paired as the piece is. Only on a wall that is a plane of its room's
    /// box: on a side out on the skin the fitting stays on the surface (<see cref="DesignSeats.PlaceOf(ShipDesign, Piece, out DesignSeats.WallSpot?)"/>).
    /// </summary>
    public static List<DesignScene.Void> Wells(ShipDesign d)
    {
        var o = new List<DesignScene.Void>();
        foreach (var p in d.Pieces)
            if (Well(d, p) is { } w && d.Hull(p.Hull) is { } h)
                foreach (var c in Placement.Copies(h, p, w.At))
                {
                    var (pl, f) = (c.W, w.FaceBack);
                    double[] at = [pl.O[0] - pl.Z[0] * f, pl.O[1] - pl.Z[1] * f, pl.O[2] - pl.Z[2] * f];
                    o.Add(new DesignScene.Void(at, pl.X, pl.Z, pl.Y, w.Lo, w.Hi, Bore: true, Well: true));
                }
        return o;
    }

    /// <summary>
    /// A recessed piece's well in its own frame (its place's: X along the wall, Y up, Z out of the wall): <see cref="At"/> its place,
    /// <see cref="FaceBack"/> how far back from it the well's frame stands (<see cref="WellIn"/> inside the room's box face), and the box
    /// in that frame (X along, Y into the room, Z up). Null: not a recessed piece on a plane wall.
    /// </summary>
    public sealed record WellBox(DesignScene.Place At, double FaceBack, double[] Lo, double[] Hi, double Behind, Room Room, DesignSeats.WallSpot Spot);

    /// <summary>The well's frame stands this far inside its room's box face (m): BoreFrames lines the faces a bore meets more than 2 cm in.</summary>
    public const double WellIn = 0.04;

    public static WellBox? Well(ShipDesign d, Piece p)
    {
        var m = MountOf(p);
        if (!Recessed(m) || DesignSeats.PlaceOf(d, p, out var spot) is not { } at || spot is not { OnSkin: false } sp || DesignSeats.RoomOf(d, p) is not { } r)
            return null;
        var (hx, hz, hh) = DesignSeats.Size(p, DesignFurnishings.Of(p));
        var face = WallFace(r);
        var back = face + MiddleOff(m, 2 * hz) - WellIn; // (from the piece's middle back to the well's frame)
        var behind = Behind(m, 2 * hz); // (its body's back behind the wall's face)
        double[] lo = [-hx - WellSide, -WellIn - Math.Max(0.01, behind - face + 0.01), -WellSide], hi = [hx + WellSide, face - WellIn + 0.02, hh + WellSide];
        return new(at, back, lo, hi, behind, r, sp);
    }

    /// <summary>A new catalogue piece: its maker's and variant's names written out (the first of each), so its file says what it is.</summary>
    public static void Init(Piece p)
    {
        if (VariantOf(p) is { } v)
            (p.Maker, p.Variant) = (v.Maker, v.Name);
    }

    /// <summary>What this module does in every piece's life: saving, reading, the page's fields and checks (<see cref="PieceFamily"/>).</summary>
    internal sealed class Family : PieceFamily
    {
        public override void Init(ShipDesign d, Piece p) => Fittings.Init(p);

        public override JsonObject Write(Piece p, JsonObject o)
        {
            if (IsFunction(p.Kind))
            {
                o["maker"] = p.Maker;
                o["variant"] = p.Variant;
                // (written only when it isn't the default, so a design that never moved a fitting saves as before)
                if (p.Mounted is { } m && VariantOf(p) is { } v && m != v.Mounts[0])
                    o["mount"] = m.ToString().ToLowerInvariant();
                if (p.Up > 0)
                    o["up"] = ShipDesign.R(p.Up);
            }
            return o;
        }

        /// <summary>The names as saved, kept even when the catalogue no longer has them (the checks say so, and it is built as its function's first).</summary>
        public override Piece Read(JsonObject o, Piece p)
        {
            if (!IsFunction(p.Kind))
                return p;
            p.Maker = (string?)o["maker"] is { Length: <= MaxName } m ? m : "";
            p.Variant = (string?)o["variant"] is { Length: <= MaxName } v ? v : "";
            if (p.Maker.Length == 0 || p.Variant.Length == 0)
                Fittings.Init(p); // (a piece with no names: its function's first)
            p.Mounted = (string?)o["mount"] is { } ms && Enum.TryParse<Mount>(ms, true, out var mt) && mt != Mount.Floor ? mt : null;
            p.Up = Math.Clamp(ShipDesign.F(o["up"], 0), 0, MaxUp);
            return p;
        }

        /// <summary>The page's fields: the function's makers and their variants of it, the piece's picks, and what the variant is.</summary>
        public override string SceneJson(ShipDesign d, Piece p, DesignScene.Place w)
        {
            if (VariantOf(p) is not { } v || FunctionOf(p.Kind) is not { } f)
                return "";
            static string L(IEnumerable<string> xs) => "[" + string.Join(",", xs.Select(DesignScene.Q)) + "]";
            var sb = new StringBuilder(",\"fitMaker\":").Append(DesignScene.Q(v.Maker)).Append(",\"fitVariant\":").Append(DesignScene.Q(v.Name))
                .Append(",\"fitMakers\":").Append(L(MakersOf(p.Kind).Select(m => m.Name)))
                .Append(",\"fitVariants\":").Append(L(Array.FindAll(MakerOf(p)!.Variants, x => x.Function == p.Kind).Select(x => x.Name)))
                .Append(",\"fitMounts\":").Append(L(v.Mounts.Select(m => m.ToString().ToLowerInvariant())))
                .Append(",\"fitMount\":").Append(DesignScene.Q(MountOf(p).ToString().ToLowerInvariant())).Append(",\"fitUp\":").Append(N(p.Up))
                .Append(",\"fitDesc\":").Append(DesignScene.Q(v.Desc))
                .Append(",\"fitUses\":").Append(L(f.Consumables)).Append(",\"fitWear\":").Append(L(f.Wear));
            return sb.ToString();
        }

        /// <summary>A piece whose saved maker or variant the catalogue doesn't have: built as what it falls back to, and the fix names it.</summary>
        public override void Check(ShipDesign d, DesignScene.Check c)
        {
            foreach (var p in d.Pieces)
            {
                if (VariantOf(p) is not { } v || v.Maker == p.Maker && v.Name == p.Variant)
                    continue;
                c.Issues.Add(new("warn", $"The {p.Kind}'s {(v.Maker != p.Maker ? $"maker \"{p.Maker}\"" : $"variant \"{p.Variant}\"")} isn't in the catalogue: it is built as {v.Maker}'s {v.Name}", $"piece:{p.Id}",
                    DesignFixes.Op("setPiece", ("id", p.Id), ("maker", v.Maker), ("variant", v.Name)), $"Make it {v.Name}"));
            }
            foreach (var p in d.Pieces)
                if (IsFunction(p.Kind))
                    MountCheck(d, p, c);
        }

        /// <summary>
        /// Where a fitting's mount or height can't be (Karl, 2026-12-06: "the ghost red where a mount isn't possible"): each an error that
        /// turns the piece red, with the numbers and the spot on the ship (<see cref="Fit"/>) and a fix. A lifted fitting's top under its
        /// room's ceiling; a recessed one on a wall that is a plane of its room's box (not a side out on the skin), with room behind the wall
        /// for its body and <see cref="Tolerances.DepthMargin"/> more, inside the hull by <see cref="Tolerances.SkinClear"/> and clear of
        /// every other room.
        /// </summary>
        private static void MountCheck(ShipDesign d, Piece p, DesignScene.Check c)
        {
            var mount = MountOf(p);
            if (p.Up <= 0 && !Recessed(mount) || DesignSeats.PlaceOf(d, p, out var spot) is not { } pl || DesignSeats.RoomOf(d, p) is not { } r)
                return;
            var name = NameOf(p);
            var (hx, hz, hh) = DesignSeats.Size(p, DesignFurnishings.Of(p));
            var b = d.Box(r);
            var clearUp = Math.Max(0, (d.Stacked ? b[5] - b[4] : b[3] - b[2]) - DesignScene.FloorTop(r) - DesignScene.ShellDepth(r));
            double[] P(double a, double h, double z) => [pl.O[0] + pl.X[0] * a + pl.Y[0] * h + pl.Z[0] * z, pl.O[1] + pl.X[1] * a + pl.Y[1] * h + pl.Z[1] * z, pl.O[2] + pl.X[2] * a + pl.Y[2] * h + pl.Z[2] * z];
            var ok = true;
            if (p.Up > 0 && p.Up + hh > clearUp - Tolerances.FitGap)
            {
                ok = false;
                var lower = Math.Max(0, Math.Floor((clearUp - Tolerances.FitGap - hh) * 100) / 100);
                c.Issues.Add(new("error", $"{name}'s top is {p.Up + hh:0.00} m over the floor and {DesignScene.Name(r)} is {clearUp:0.00} m clear: lower it", $"piece:{p.Id}",
                    DesignFixes.Op("setPiece", ("id", p.Id), ("up", lower)), $"Lift it {lower:0.00} m",
                    Fit: Fit.Near(p.Up + hh, clearUp - Tolerances.FitGap, "m up to its top", true, P(0, hh, 0), Math.Max(hx, 0.3))));
            }
            if (Recessed(mount) && spot is { } sp)
            {
                var how = mount == Mount.Flush ? "flush" : "semi-recessed";
                var v = VariantOf(p)!;
                if (sp.OnSkin)
                {
                    ok = false;
                    c.Issues.Add(new("error", $"{name} can't be {how} on {DesignScene.Name(r)}'s side out on the hull's skin: only in a wall of the room's own box", $"piece:{p.Id}",
                        DesignFixes.Op("setPiece", ("id", p.Id), ("mount", "surface")), "Make it surface", Fit: Fit.Region(P(0, hh / 2, 0), Math.Max(hx, hh / 2))));
                }
                else
                {
                    // The room behind the wall: from the wall's face straight back, at nine points over the body's back, how far it goes before
                    // it meets another room or comes within SkinClear of the skin.
                    var need = Behind(mount, 2 * hz) + Tolerances.DepthMargin;
                    var midOff = MiddleOff(mount, 2 * hz);
                    var free = double.MaxValue;
                    var pts = new List<double[]>();
                    for (var i = -1; i <= 1; i++)
                        for (var k = 0; k <= 2; k++)
                        {
                            double a = i * (hx - 0.01), h = 0.01 + (hh - 0.02) * k / 2;
                            var dist = 0.0;
                            for (; dist < need + 0.005; dist += 0.01)
                                if (Blocked(d, r, P(a, h, -midOff - dist)))
                                    break;
                            if (dist < free)
                                free = dist;
                            pts.Add(P(a, h, -midOff - Math.Min(dist, need)));
                        }
                    if (free < need)
                    {
                        ok = false;
                        var semi = mount == Mount.Flush && Array.IndexOf(v.Mounts, Mount.Semi) >= 0 && Behind(Mount.Semi, 2 * hz) + Tolerances.DepthMargin <= free;
                        c.Issues.Add(new("error", $"{name} is {2 * hz:0.00} m deep and the wall behind it has {free:0.00} m before the next room or the skin: it can't be {how} there", $"piece:{p.Id}",
                            DesignFixes.Op("setPiece", ("id", p.Id), ("mount", semi ? "semi" : "surface")), semi ? "Make it semi-recessed" : "Make it surface",
                            Fit: Fit.Over(free, need, "m behind the wall", false, pts, 0.05)));
                    }
                }
            }
            if (!ok)
                c.PieceOk[p.Id] = false;
        }

        /// <summary>Whether a point behind room r's wall is taken: inside another room's box, or not <see cref="Tolerances.SkinClear"/> inside any hull.</summary>
        private static bool Blocked(ShipDesign d, Room r, double[] q)
        {
            if (!d.Hulls.Any(h => h.Depth(q[0], q[1], q[2]) >= Tolerances.SkinClear))
                return true;
            foreach (var o in d.Rooms)
            {
                if (o == r)
                    continue;
                var b = d.Box(o);
                if (q[0] > b[0] && q[0] < b[1] && q[1] > b[2] && q[1] < b[3] && q[2] > b[4] && q[2] < b[5])
                    return true;
            }
            return false;
        }

        /// <summary>The page's setPiece fields: "maker" (one that builds the function; its first variant unless "variant" names one of its) and "variant"; an error text, or empty.</summary>
        public override string Set(ShipDesign d, Piece p, JsonObject o)
        {
            if (!IsFunction(p.Kind))
                return "";
            var maker = MakerOf(p);
            if ((string?)o["maker"] is { } mn)
            {
                if (MakersOf(p.Kind).FirstOrDefault(m => m.Name == mn) is not { } m)
                    return $"a {p.Kind} is made by {string.Join(", ", MakersOf(p.Kind).Select(x => x.Name))}";
                maker = m;
                p.Maker = m.Name;
                if (!Array.Exists(m.Variants, v => v.Function == p.Kind && v.Name == p.Variant))
                    p.Variant = Array.Find(m.Variants, v => v.Function == p.Kind)!.Name;
            }
            if ((string?)o["variant"] is { } vn && maker is not null)
            {
                var names = Array.FindAll(maker.Variants, v => v.Function == p.Kind).Select(v => v.Name).ToArray();
                if (Array.IndexOf(names, vn) < 0)
                    return $"{maker.Name}'s {p.Kind} is one of {string.Join(", ", names)}";
                p.Variant = vn;
            }
            if ((string?)o["mount"] is { } mo && VariantOf(p) is { } vv)
            {
                if (!Enum.TryParse<Mount>(mo, true, out var m) || Array.IndexOf(vv.Mounts, m) < 0)
                    return $"{vv.Maker}'s {vv.Name} mounts {string.Join(", ", vv.Mounts.Select(x => x.ToString().ToLowerInvariant()))}";
                p.Mounted = m == vv.Mounts[0] ? null : m;
            }
            if (o["up"] is { } upN)
            {
                var up = ShipDesign.F(upN, -1);
                if (!(up >= 0 && up <= MaxUp))
                    return $"a fitting's foot is 0 to {MaxUp:0} m over its floor";
                p.Up = up;
            }
            return "";
        }
    }

    /// <summary>A number as the files write it.</summary>
    internal static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}
