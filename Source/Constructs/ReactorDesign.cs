using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using CallOfSlop.PartKit.Generators;

namespace CallOfSlop;

/// <summary>
/// A reactor stack design (the Reactor Designer, Sean 2026-12-02: "its own reactor design screen and hand building"; the "Modular Ship
/// Reactors" page, https://claude.ai/artifact/5HmqLAYG6Xso8Begk8DS48): the modular reactor kit's pieces (ReactorKitParts.cs) of one bore
/// in a line from the stack's back to its front, each welded to the last one's front, as an engine train. An End Dome has only its
/// front, so one closes either end and nothing goes past it. Written out as an ordinary blueprint (<see cref="Text"/>), which the player
/// keeps in their blueprints (a held spawn in Creative; the pieces welded by hand in Survival) or sends to a Building Station. A kept
/// one is read back from its steps (<see cref="FromText"/>), and a stack standing in the world from its welds (<see cref="FromBody"/>).
/// The numbers come from building it through the game's own rule (<see cref="ReactorDesignCheck"/>, ConstructReactor.Sum), never from a
/// copy of it. Straight stacks only: the branched layouts and steam pipes come with the kit's next part.
/// </summary>
public sealed class ReactorDesign : IPreviewDesign
{
    /// <summary>The longest name a design may have (it names its blueprint, PlayerBlueprints.NameRefusal).</summary>
    public const int MaxName = 40;

    /// <summary>The words a design's blueprint description carries, so the designer's "Start from" lists only stacks.</summary>
    public const string Marker = "A reactor stack from the Reactor Designer";

    public string Name { get; set; } = "My Reactor";
    public char Bore = 'S';
    public List<ReactorPiece> Pieces = [];

    public ReactorDesign Copy() => new() { Name = Name, Bore = Bore, Pieces = [.. Pieces] };

    /// <summary>The kit's bores, smallest first (ReactorKitParts.Sizes).</summary>
    public static readonly char[] Bores = [.. ReactorKitParts.Sizes.Select(s => s.Size[0])];

    /// <summary>The kit's pieces and then its add-ons (the Scram Valve, the Control Collar), as one table.</summary>
    private static readonly (string Name, string Kind, double Len, double Rating, double Mass, int Steel, int Copper, int Seconds, string Desc)[] Kit =
        [.. ReactorKitParts.Pieces, .. ReactorKitParts.AddOns];

    /// <summary>The kinds in the order the designer lists them (the kit's order, the add-ons last).</summary>
    public static readonly ReactorPiece[] Kinds = [.. Kit.Select(p => Enum.Parse<ReactorPiece>(p.Kind))];

    private static int KitRow(ReactorPiece k)
    {
        for (var i = 0; i < Kinds.Length; i++)
            if (Kinds[i] == k)
                return i;
        return -1;
    }

    /// <summary>A kind's part name less its bore ("Core Segment").</summary>
    public static string KindName(ReactorPiece k) => KitRow(k) is var i and >= 0 ? Kit[i].Name : k.ToString();

    /// <summary>A kind's length as a share of its bore (the kit's table).</summary>
    public static double KindLength(ReactorPiece k) => KitRow(k) is var i and >= 0 ? Kit[i].Len : 1;

    /// <summary>The bore's width across (m).</summary>
    public static double BoreOf(char bore)
    {
        foreach (var s in ReactorKitParts.Sizes)
            if (s.Size[0] == bore)
                return s.D;
        return ReactorKitParts.Sizes[0].D;
    }

    public string PartName(ReactorPiece k) => $"{KindName(k)} {Bore}";

    /// <summary>Why it can't be a stack's blueprint as it is (null: it can).</summary>
    public string? Refusal()
    {
        if (Name.Trim().Length == 0)
            return "give it a name";
        if (Name.Length > MaxName)
            return $"a name of at most {MaxName} letters";
        return PlayerBlueprints.NameRefusal(Name) ?? StackRefusal();
    }

    /// <summary>Why its pieces can't make a stack's blueprint (null: they can), whatever its name.</summary>
    public string? StackRefusal()
    {
        if (Pieces.Count == 0)
            return "drag pieces onto the stack";
        if (Pieces.Count > ConstructReactor.MaxPieces)
            return $"a stack takes at most {ConstructReactor.MaxPieces} pieces";
        for (var i = 1; i < Pieces.Count - 1; i++)
            if (Pieces[i] == ReactorPiece.Dome)
                return "an End Dome closes an end: it goes first or last";
        if (Pieces.Count == 2 && Pieces[0] == ReactorPiece.Dome && Pieces[1] == ReactorPiece.Dome)
            return "two End Domes close nothing";
        foreach (var k in Pieces)
            if (ConstructParts.Find(PartName(k)) == null)
                return $"no part {PartName(k)} (see the log)";
        return null;
    }

    /// <summary>Refusal, or a shipped blueprint of that name (the player's would be hidden behind it).</summary>
    public string? SendRefusal() =>
        Refusal() ?? (ConstructBuild.FindBlueprint(Name) != null ? $"a shipped blueprint is named {Name}: give the design a name of its own" : null);

    /// <summary>
    /// The stack as a blueprint: the back piece first, each next piece's back on the last one's front; an End Dome at the front goes on
    /// by its own front (it has no back). Its description carries <see cref="Marker"/>.
    /// </summary>
    public string Text()
    {
        var ci = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("{\n  \"format\": \"call-of-slop-construct-blueprint/1\",\n");
        sb.Append($"  \"name\": \"{Esc(Name)}\",\n");
        sb.Append($"  \"description\": \"{Marker}: {Esc(About())}\",\n");
        sb.Append("  \"steps\": [\n");
        for (var i = 0; i < Pieces.Count; i++)
        {
            sb.Append(i == 0
                ? $"    {{ \"part\": \"{PartName(Pieces[i])}\" }}"
                : $"    {{ \"part\": \"{PartName(Pieces[i])}\", \"on\": {(i - 1).ToString(ci)}, \"socket\": \"front\", \"by\": \"{(Pieces[i] == ReactorPiece.Dome ? "front" : "back")}\" }}");
            sb.Append(i < Pieces.Count - 1 ? ",\n" : "\n");
        }
        sb.Append("  ]\n}\n");
        return sb.ToString();
    }

    string IPreviewDesign.PreviewText() => Text();

    private static string Esc(string s) => s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    /// <summary>What it is, in words (the blueprint's description): its bore and its pieces from the back.</summary>
    public string About()
    {
        var parts = new List<string>();
        for (var i = 0; i < Pieces.Count; i++)
        {
            var n = 1;
            while (i + 1 < Pieces.Count && Pieces[i + 1] == Pieces[i])
            {
                n++;
                i++;
            }
            parts.Add(n > 1 ? $"{n} {KindName(Pieces[i])}s" : KindName(Pieces[i]));
        }
        return $"bore {Bore} ({BoreOf(Bore).ToString("0.0", CultureInfo.InvariantCulture)} m), {string.Join(", ", parts)}";
    }

    /// <summary>A design read back from a blueprint's text: its steps' parts in order, all reactor pieces of one bore (null and why when not).</summary>
    public static ReactorDesign? FromText(string text, out string why)
    {
        try
        {
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = doc.RootElement;
            var d = new ReactorDesign { Name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "" };
            if (!root.TryGetProperty("steps", out var steps) || steps.ValueKind != JsonValueKind.Array)
            {
                why = "no steps";
                return null;
            }
            var bore = '\0';
            foreach (var s in steps.EnumerateArray())
            {
                var part = s.TryGetProperty("part", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
                if (!ParsePart(part, out var kind, out var b) || bore != '\0' && b != bore)
                {
                    why = $"{part} isn't a reactor piece of its bore";
                    return null;
                }
                bore = b;
                d.Pieces.Add(kind);
            }
            if (d.Pieces.Count == 0)
            {
                why = "no pieces";
                return null;
            }
            d.Bore = bore;
            why = "";
            return d;
        }
        catch (JsonException ex)
        {
            why = ex.Message;
            return null;
        }
    }

    /// <summary>"Core Segment M" as its kind and bore.</summary>
    public static bool ParsePart(string part, out ReactorPiece kind, out char bore)
    {
        kind = ReactorPiece.None;
        bore = '\0';
        var sp = part.LastIndexOf(' ');
        if (sp <= 0 || sp != part.Length - 2 || Array.IndexOf(Bores, part[^1]) < 0)
            return false;
        bore = part[^1];
        var name = part[..sp];
        foreach (var k in Kinds)
            if (KindName(k).Equals(name, StringComparison.Ordinal))
            {
                kind = k;
                return true;
            }
        return false;
    }

    /// <summary>
    /// The stack that <paramref name="part"/> is in, as a design: its pieces walked from one end along their welds. Null and why when the
    /// part is in no stack or the stack branches (a layout the designer doesn't draw yet).
    /// </summary>
    public static ReactorDesign? FromBody(Construct c, int part, out string why)
    {
        var k = ConstructReactor.StackOfPart(c, part);
        if (k < 0 || c.StackOf is not { } of)
        {
            why = "it is in no stack";
            return null;
        }
        var members = new List<int>();
        for (var i = 0; i < c.PartCount && i < of.Length; i++)
            if (of[i] == k)
                members.Add(i);
        int Next(int i, int not)
        {
            var found = -1;
            for (var e = c.FirstLink(i); e >= 0; e = c.NextLink(e))
            {
                var o = c.OtherEnd(e);
                if (o != not && o != i && o < of.Length && of[o] == k)
                {
                    if (found >= 0 && found != o)
                        return -2; // (a branch)
                    found = o;
                }
            }
            return found;
        }
        int Degree(int i)
        {
            var seen = new HashSet<int>();
            for (var e = c.FirstLink(i); e >= 0; e = c.NextLink(e))
            {
                var o = c.OtherEnd(e);
                if (o != i && o < of.Length && of[o] == k)
                    seen.Add(o);
            }
            return seen.Count;
        }
        var start = -1;
        foreach (var m in members)
        {
            var deg = Degree(m);
            if (deg > 2)
            {
                why = "the stack branches: the designer draws straight stacks only";
                return null;
            }
            if (deg <= 1 && (start < 0 || c.DefOf(m).ReactorKind == ReactorPiece.Dome))
                start = m; // (start from a dome when one closes an end: a stack is drawn from its back)
        }
        if (start < 0)
        {
            why = "the stack closes on itself";
            return null;
        }
        var d = new ReactorDesign();
        var bore = '\0';
        int at = start, from = -1;
        while (at >= 0)
        {
            var def = c.DefOf(at);
            if (!ParsePart(def.Name, out var kind, out var b))
            {
                why = $"{def.Name} isn't a kit piece";
                return null;
            }
            bore = b;
            d.Pieces.Add(kind);
            var nx = Next(at, from);
            if (nx == -2)
            {
                why = "the stack branches: the designer draws straight stacks only";
                return null;
            }
            (from, at) = (at, nx);
            if (d.Pieces.Count > ConstructReactor.MaxPieces)
                break;
        }
        d.Bore = bore;
        d.Name = $"Stack {bore} {d.Pieces.Count}";
        why = "";
        return d;
    }

    /// <summary>Ready stacks to start from (my first figures, as the page's three ships: a courier, a mining ship, a frigate).</summary>
    public static readonly ReactorDesign[] Starts =
    [
        new() { Name = "Turbine Stack S", Bore = 'S', Pieces = [ReactorPiece.Dome, ReactorPiece.Core, ReactorPiece.Injector, ReactorPiece.Turbine, ReactorPiece.Alternator, ReactorPiece.Exchanger] },
        new() { Name = "Direct Stack S", Bore = 'S', Pieces = [ReactorPiece.Dome, ReactorPiece.Core, ReactorPiece.Injector, ReactorPiece.Converter, ReactorPiece.Converter, ReactorPiece.Exchanger] },
        new() { Name = "Turbine Stack M", Bore = 'M', Pieces = [ReactorPiece.Dome, ReactorPiece.Core, ReactorPiece.Injector, ReactorPiece.Turbine, ReactorPiece.Alternator, ReactorPiece.Exchanger] },
        new() { Name = "Twin Core M", Bore = 'M', Pieces = [ReactorPiece.Dome, ReactorPiece.Core, ReactorPiece.Core, ReactorPiece.Injector, ReactorPiece.Turbine, ReactorPiece.Alternator, ReactorPiece.Turbine, ReactorPiece.Alternator, ReactorPiece.Exchanger, ReactorPiece.Exchanger] },
        new() { Name = "Turbine Stack L", Bore = 'L', Pieces = [ReactorPiece.Dome, ReactorPiece.Core, ReactorPiece.Injector, ReactorPiece.Turbine, ReactorPiece.Alternator, ReactorPiece.Exchanger] },
    ];
}

/// <summary>Something a designer shows in 3D through WeaponPreview: its name, why it can't be built, and its blueprint's text.</summary>
public interface IPreviewDesign
{
    string Name { get; }
    string? Refusal();
    string PreviewText();
}

/// <summary>
/// A reactor design's numbers: the stack built in a scratch world through the game's own rules (ConstructBuild, ConstructReactor.Build),
/// so the three sums, why it can't light and what it gives are the stack's own, then what follows from them: fuel and heat at full,
/// the Hull Radiators to shed that heat in space, length and mass, and a hint at the sum that holds it back. Run again only when the
/// design changes.
/// </summary>
public static class ReactorDesignCheck
{
    public sealed class Result
    {
        public bool Ok; // it builds as one stack and can light
        public string? Refused; // the design's refusal or the build's, when it doesn't build
        public CStack Stack; // its sums (all pieces working; "fed" is not asked: the designer has no fuel)
        public float LengthM, MassKg;
        public float FuelLps, HeatMw; // at full: fuel burnt and heat sent into the loop
        public int Radiators; // Hull Radiators to shed HeatMw in space
        public string Least = ""; // which sum holds it: "make", "turn" or "carry"
        public readonly List<string> Notes = [];
    }

    public static Result Run(ReactorDesign d)
    {
        var r = new Result();
        var bore = ReactorDesign.BoreOf(d.Bore);
        foreach (var k in d.Pieces)
        {
            r.LengthM += (float)(ReactorDesign.KindLength(k) * bore);
            if (ConstructParts.Find(d.PartName(k)) is { } def)
                r.MassKg += def.Mass;
        }
        if (d.StackRefusal() is { } refused)
        {
            r.Refused = refused;
            return r;
        }
        // (a design with a bad name still builds for its numbers: the name only matters to Keep and Send)
        var probe = d.Copy();
        probe.Name = "Reactor design";
        try
        {
            var bp = ConstructBuild.ParseBlueprint(probe.Text(), "reactor design");
            if (bp == null)
            {
                r.Refused = "its blueprint doesn't read (see the log)";
                return r;
            }
            var world = new ConstructWorld { CreativeRecycling = true };
            var c = ConstructBuild.Build(world, bp, Vector3.Zero, Quaternion.Identity, out var whyNot);
            if (c == null)
            {
                r.Refused = $"it doesn't build: {whyNot}";
                return r;
            }
            if (c.StackCount != 1)
                r.Refused = $"it makes {c.StackCount} stacks, not one";
            else
                r.Stack = c.Stacks[0];
            world.Remove(c);
        }
        catch (Exception ex)
        {
            r.Refused = $"it doesn't build: {ex.Message}";
            Console.WriteLine($"[reactor designer] {d.Name}: {ex.GetType().Name}: {ex.Message}");
            return r;
        }
        if (r.Refused != null)
            return r;
        var s = r.Stack;
        r.Ok = s.Why == 0;
        r.Least = s.Make <= s.Turn && s.Make <= s.Carry ? "make" : s.Turn <= s.Carry ? "turn" : "carry";
        r.FuelLps = ConstructReactor.FuelPerMw * s.Rated;
        r.HeatMw = s.OnLoop ? s.Rated : 0;
        r.Radiators = r.HeatMw > 0 ? (int)MathF.Ceiling(r.HeatMw / (float)(ShipFittingParts.RadiatorArea * ConstructShipHeat.RadiatorMwPerM2) - 1e-4f) : 0;
        Hints(d, r);
        return r;
    }

    private static void Hints(ReactorDesign d, Result r)
    {
        var s = r.Stack;
        int turbines = 0, alternators = 0;
        foreach (var k in d.Pieces)
            if (k == ReactorPiece.Turbine)
                turbines++;
            else if (k == ReactorPiece.Alternator)
                alternators++;
        if (turbines != alternators)
            r.Notes.Add(turbines > alternators
                ? "A Turbine Section turns nothing without an Alternator Section: add one for each turbine."
                : "An Alternator Section needs a Turbine Section's shaft: add one for each alternator.");
        if (s.Why != 0)
            return;
        if (!s.OnLoop)
            r.Notes.Add("No Reactor Exchanger: it sheds by itself and holds at a tenth of what its cores make.");
        var core = (float)(ReactorKitParts.CoreMw * Math.Pow(ReactorDesign.BoreOf(d.Bore), 3));
        if (s.Turn < s.Make * 0.999f && s.OnLoop && s.Carry < s.Make * 0.999f && MathF.Abs(s.Turn - s.Carry) < 1e-3f * s.Make)
            r.Notes.Add($"The converters and the exchangers both hold it at {s.Turn:0.##} MW: add a Turbine and Alternator pair (or Direct Converters) and a Reactor Exchanger for each {core:0.##} MW more.");
        else if (r.Least == "turn" && s.Turn < s.Make * 0.999f)
            r.Notes.Add($"The converters hold it at {s.Turn:0.##} MW: a Turbine and Alternator pair turns {core:0.##} MW more, a Direct Converter {core * 0.65f:0.##}.");
        else if (r.Least == "carry" && s.OnLoop && s.Carry < s.Make * 0.999f)
            r.Notes.Add($"The exchangers hold it at {s.Carry:0.##} MW: each Reactor Exchanger carries {core:0.##} MW.");
        else if (r.Least == "make" && (s.Turn > s.Make * 1.001f || s.Carry > s.Make * 1.001f))
            r.Notes.Add($"The cores hold it at {s.Make:0.##} MW: another Core Segment makes {core:0.##} MW more (it needs both ends closed).");
    }
}
