using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using CallOfSlop.PartKit.Generators;

namespace CallOfSlop;

/// <summary>
/// A reactor design (the Reactor Designer, Sean 2026-12-02: "its own reactor design screen and hand building"; the "Modular Ship
/// Reactors" page, https://claude.ai/artifact/5HmqLAYG6Xso8Begk8DS48): one or more stacks of the modular reactor kit's pieces
/// (ReactorKitParts.cs) of one bore, each a line from its back to its front with each piece welded to the last one's front, as an
/// engine train. An End Dome has only its front, so one closes either end and nothing goes past it. The page's layouts: steam pipes
/// from a Core Segment's Steam out to a turner's Steam in in another stack join stacks into one plant (B, twin loop; C, cluster); a
/// stack may stand upright on its End Dome's foot (D, tower); and Hull Radiators may go on a stack's first Reactor Exchanger's side
/// mounts (E, outboard pod), with a Coolant Pump in a stack for radiators further out. One lying stack is a blueprint on its own;
/// two or more, or an upright one, stand on a Steel Floor Panel (the plant's deck: a blueprint is one body, and steam pipes join
/// parts of one body). Written out as an ordinary blueprint (<see cref="Text"/>), which the player keeps in their blueprints (a held
/// spawn in Creative; the pieces welded by hand in Survival) or sends to a Building Station. A kept one is read back from its steps
/// (<see cref="FromText"/>), and a plant standing in the world from its welds and pipes (<see cref="FromBody"/>). The numbers come
/// from building it through the game's own rule (<see cref="ReactorDesignCheck"/>, ConstructReactor.Sum and Plants), never from a copy
/// of it.
/// </summary>
public sealed class ReactorDesign : IPreviewDesign
{
    /// <summary>The longest name a design may have (it names its blueprint, PlayerBlueprints.NameRefusal).</summary>
    public const int MaxName = 40;

    /// <summary>Stacks a design holds at most (a plant on one deck; the body's own cap is Construct.MaxStacks).</summary>
    public const int MaxStacks = 4;

    /// <summary>Hull Radiators a stack's first Reactor Exchanger takes on its side mounts ("right", then "left").</summary>
    public const int MaxWings = 2;

    /// <summary>The words a design's blueprint description carries, so the designer's "Start from" lists only reactor designs.</summary>
    public const string Marker = "A reactor stack from the Reactor Designer";

    /// <summary>The decks a plant stands on, smallest first: the first it fits on is used.</summary>
    public static readonly string[] Decks = ["Steel Floor Panel 8x8 m", "Steel Floor Panel 16x16 m"];

    public const string Radiator = "Hull Radiator";

    /// <summary>How far a Hull Radiator stands out from its side mount (m: its fin's height, ShipFittingParts).</summary>
    private const double WingOut = 4.2;

    /// <summary>Room left between two stacks on a deck (m).</summary>
    private const double StackGap = 0.3;

    public string Name { get; set; } = "My Reactor";
    public char Bore = 'S';
    public List<ReactorStackDesign> Stacks = [new()];
    public List<ReactorSteamPipe> Pipes = [];

    /// <summary>The page's tower (layout D): every stack stands on its End Dome's foot on the deck.</summary>
    public bool Upright;

    /// <summary>The first stack's pieces (a one-stack design's whole list).</summary>
    public List<ReactorPiece> Pieces
    {
        get => Stacks[0].Pieces;
        set => Stacks[0].Pieces = value;
    }

    public ReactorDesign Copy() => new() { Name = Name, Bore = Bore, Stacks = [.. Stacks.Select(s => s.Copy())], Pipes = [.. Pipes], Upright = Upright };

    /// <summary>Does it stand on a deck (two stacks or more, or upright)?</summary>
    public bool OnDeck => Stacks.Count > 1 || Upright;

    public int PieceCount => Stacks.Sum(s => s.Pieces.Count);

    /// <summary>The kit's bores, smallest first (ReactorKitParts.Sizes).</summary>
    public static readonly char[] Bores = [.. ReactorKitParts.Sizes.Select(s => s.Size[0])];

    /// <summary>The kit's pieces, its add-ons (Scram Valve, Control Collar), its layout add-ons (Coolant Pump), its drive add-on (Hot Tap) and its run add-ons (Governor on), as one table.</summary>
    private static readonly (string Name, string Kind, double Len, double Rating, double Mass, int Steel, int Copper, int Seconds, string Desc)[] Kit =
        [.. ReactorKitParts.Pieces, .. ReactorKitParts.AddOns, .. ReactorKitParts.LayoutAddOns, .. ReactorKitParts.DriveAddOns, .. ReactorKitParts.RunAddOns, .. ReactorKitParts.ShaftAddOns];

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

    /// <summary>Does a steam pipe end at this kind (a Steam in)?</summary>
    public static bool Turner(ReactorPiece k) => k is ReactorPiece.Turbine or ReactorPiece.Converter;

    /// <summary>The bore's width across (m).</summary>
    public static double BoreOf(char bore)
    {
        foreach (var s in ReactorKitParts.Sizes)
            if (s.Size[0] == bore)
                return s.D;
        return ReactorKitParts.Sizes[0].D;
    }

    public string PartName(ReactorPiece k) => $"{KindName(k)} {Bore}";

    /// <summary>A stack's length (m).</summary>
    public double LengthOf(int s) => Stacks[s].Pieces.Sum(k => KindLength(k) * BoreOf(Bore));

    // ---- Edits: every change to a stack's pieces goes through these, so the steam pipes follow their pieces ---------------------------

    public void Insert(int s, int at, ReactorPiece k)
    {
        var list = Stacks[s].Pieces;
        at = Math.Clamp(at, 0, list.Count);
        list.Insert(at, k);
        Remap(s, i => i >= at ? i + 1 : i);
    }

    public void RemoveAt(int s, int at)
    {
        Stacks[s].Pieces.RemoveAt(at);
        Remap(s, i => i == at ? -1 : i > at ? i - 1 : i);
    }

    /// <summary>Moves stack <paramref name="s"/>'s piece <paramref name="from"/> into the gap before <paramref name="gap"/> (gaps 0..Count).</summary>
    public void Move(int s, int from, int gap)
    {
        var list = Stacks[s].Pieces;
        var k = list[from];
        var to = gap > from ? gap - 1 : gap;
        list.RemoveAt(from);
        list.Insert(to, k);
        Remap(s, i => i == from ? to : from < to && i > from && i <= to ? i - 1 : to < from && i >= to && i < from ? i + 1 : i);
    }

    public void ClearStack(int s)
    {
        Stacks[s].Pieces.Clear();
        Pipes.RemoveAll(p => p.From == s || p.To == s);
        Tidy();
    }

    public void AddStack() => Stacks.Add(new ReactorStackDesign());

    public void RemoveStack(int s)
    {
        Stacks.RemoveAt(s);
        for (var i = Pipes.Count - 1; i >= 0; i--)
        {
            var p = Pipes[i];
            if (p.From == s || p.To == s)
                Pipes.RemoveAt(i);
            else
                Pipes[i] = p with { From = p.From > s ? p.From - 1 : p.From, To = p.To > s ? p.To - 1 : p.To };
        }
        if (Stacks.Count == 0)
            Stacks.Add(new ReactorStackDesign());
    }

    /// <summary>Renumbers stack <paramref name="s"/>'s pipe ends after an edit (-1: that piece went, and its pipes with it), then drops pipes that no longer fit.</summary>
    private void Remap(int s, Func<int, int> map)
    {
        for (var i = Pipes.Count - 1; i >= 0; i--)
        {
            var p = Pipes[i];
            var f = p.From == s ? map(p.FromPiece) : p.FromPiece;
            var t = p.To == s ? map(p.ToPiece) : p.ToPiece;
            if (f < 0 || t < 0)
                Pipes.RemoveAt(i);
            else
                Pipes[i] = p with { FromPiece = f, ToPiece = t };
        }
        Tidy();
    }

    /// <summary>
    /// Drops the pipes that don't run from a core to a turner in another stack, and any twice over; a stack with no exchanger left
    /// keeps no radiators, and none keeps more than its mounts take.
    /// </summary>
    public void Tidy()
    {
        foreach (var st in Stacks)
            st.Wings = st.Pieces.Contains(ReactorPiece.Exchanger) ? Math.Clamp(st.Wings, 0, MaxWings) : 0;
        var seen = new HashSet<ReactorSteamPipe>();
        Pipes.RemoveAll(p => PipeRefusal(p) != null || !seen.Add(p));
    }

    /// <summary>Why a steam pipe can't be laid (null: it can): from a Core Segment's Steam out to a turner's Steam in in another stack.</summary>
    public string? PipeRefusal(ReactorSteamPipe p)
    {
        if (p.From < 0 || p.From >= Stacks.Count || p.To < 0 || p.To >= Stacks.Count)
            return "no such stack";
        if (p.From == p.To)
            return "a steam pipe joins two stacks: its ends are in different ones";
        var a = Stacks[p.From].Pieces;
        var b = Stacks[p.To].Pieces;
        if (p.FromPiece < 0 || p.FromPiece >= a.Count || a[p.FromPiece] != ReactorPiece.Core)
            return "a steam pipe starts at a Core Segment's Steam out";
        if (p.ToPiece < 0 || p.ToPiece >= b.Count || !Turner(b[p.ToPiece]))
            return "a steam pipe ends at a Turbine Section's or a Direct Converter's Steam in";
        return null;
    }

    // ---- Refusals --------------------------------------------------------------------------------------------------------------------

    /// <summary>Why it can't be a blueprint as it is (null: it can).</summary>
    public string? Refusal()
    {
        if (Name.Trim().Length == 0)
            return "give it a name";
        if (Name.Length > MaxName)
            return $"a name of at most {MaxName} letters";
        return PlayerBlueprints.NameRefusal(Name) ?? StackRefusal();
    }

    /// <summary>Why its stacks can't make a blueprint (null: they can), whatever its name.</summary>
    public string? StackRefusal()
    {
        if (Stacks.Count > MaxStacks)
            return $"a design takes at most {MaxStacks} stacks";
        for (var s = 0; s < Stacks.Count; s++)
        {
            var pieces = Stacks[s].Pieces;
            var which = Stacks.Count > 1 ? $"stack {s + 1}: " : "";
            if (pieces.Count == 0)
                return Stacks.Count > 1 ? $"{which}drag pieces onto it, or take it away" : "drag pieces onto the stack";
            if (pieces.Count > ConstructReactor.MaxPieces)
                return $"{which}a stack takes at most {ConstructReactor.MaxPieces} pieces";
            for (var i = 1; i < pieces.Count - 1; i++)
                if (pieces[i] == ReactorPiece.Dome)
                    return $"{which}an End Dome closes an end: it goes first or last";
            if (pieces.Count == 2 && pieces[0] == ReactorPiece.Dome && pieces[1] == ReactorPiece.Dome)
                return $"{which}two End Domes close nothing";
            if (Upright && pieces[0] != ReactorPiece.Dome)
                return $"{which}an upright stack stands on its End Dome's foot: put a dome at its back";
            if (Upright && Stacks[s].Wings > 0)
                return $"{which}an upright stack takes no radiators on its exchanger: lay it down, or put Hull Radiators on the hull";
            if (Stacks[s].Wings > 0 && !pieces.Contains(ReactorPiece.Exchanger))
                return $"{which}radiators go on a Reactor Exchanger's side mounts: it has none";
            foreach (var k in pieces)
                if (ConstructParts.Find(PartName(k)) == null)
                    return $"no part {PartName(k)} (see the log)";
        }
        foreach (var p in Pipes)
            if (PipeRefusal(p) is { } why)
                return why;
        if (Stacks.Any(s => s.Wings > 0) && ConstructParts.Find(Radiator) == null)
            return $"no part {Radiator} (see the log)";
        return OnDeck && Place(out var deckWhy) == null ? deckWhy : null;
    }

    /// <summary>Refusal, or a shipped blueprint of that name (the player's would be hidden behind it).</summary>
    public string? SendRefusal() =>
        Refusal() ?? (ConstructBuild.FindBlueprint(Name) != null ? $"a shipped blueprint is named {Name}: give the design a name of its own" : null);

    // ---- The deck --------------------------------------------------------------------------------------------------------------------

    /// <summary>Where the stacks go on the deck: its part and each stack's socket on its top.</summary>
    public sealed record Deck(string Part, string[] Sockets);

    /// <summary>
    /// The smallest deck that holds the stacks side by side along x, each from its back along +z (lying on its first piece's "bottom") or
    /// standing on its End Dome's "foot": each stack takes the first top socket clear of the last one by its width (and its radiators'),
    /// lying stacks start as near the deck's back as their first piece lets them. Null and why when even the biggest deck is too small.
    /// </summary>
    public Deck? Place(out string why)
    {
        var d = BoreOf(Bore);
        foreach (var name in Decks)
        {
            if (ConstructParts.Find(name) is not { } def)
                continue;
            var tops = def.Sockets.Where(k => k.Name.StartsWith('t') && k.At.Y > 0.05f).ToArray();
            if (tops.Length == 0)
                continue;
            var size = tops.Max(k => k.At.X) + 0.125; // (the deck's far edge: its last socket row is 0.125 m in)
            var socks = new string[Stacks.Count];
            var right = -0.125; // (the last stack's right side, from the deck's left edge)
            var fits = true;
            for (var s = 0; s < Stacks.Count && fits; s++)
            {
                var wings = Stacks[s].Wings;
                var side = Math.Max(d / 2, 0.43 * d + WingOut);
                double l = wings >= 2 ? side : d / 2, r = wings >= 1 ? side : d / 2;
                var first = KindLength(Stacks[s].Pieces[0]) * d;
                var len = LengthOf(s);
                var minX = right + (s == 0 ? 0 : StackGap) + l;
                bool ZFits(double z) => Upright ? z - d / 2 >= -0.125 - 1e-6 : z - first / 2 >= -0.125 - 1e-6 && z - first / 2 + len <= size + 1e-6;
                var pick = -1;
                for (var i = 0; i < tops.Length; i++)
                {
                    double x = tops[i].At.X, z = tops[i].At.Z;
                    if (x >= minX - 1e-6 && x + r <= size + 1e-6 && ZFits(z)
                        && (pick < 0 || x < tops[pick].At.X - 1e-6 || Math.Abs(x - tops[pick].At.X) < 1e-6 && z < tops[pick].At.Z))
                        pick = i;
                }
                if (pick < 0)
                {
                    fits = false;
                    break;
                }
                right = tops[pick].At.X + r;
                socks[s] = tops[pick].Name;
            }
            if (fits)
            {
                why = "";
                return new Deck(name, socks);
            }
        }
        why = $"its stacks don't fit side by side on a {Decks[^1]["Steel Floor Panel ".Length..]} deck: take a stack or some radiators away, or make them shorter";
        return null;
    }

    // ---- The blueprint ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The design as a blueprint: the deck first when it has one, then each stack's back piece (on the deck, or alone as step 0), each
    /// next piece's back on the last one's front, an End Dome at the front by its own front (it has no back); then each stack's wing
    /// radiators on its first exchanger; then the steam pipes. Its description carries <see cref="Marker"/>.
    /// </summary>
    public string Text()
    {
        var ci = CultureInfo.InvariantCulture;
        var deck = OnDeck ? Place(out _) : null;
        var steps = new List<string>();
        var stepOf = Stacks.Select(s => new int[s.Pieces.Count]).ToArray();
        if (deck != null)
            steps.Add($"{{ \"part\": \"{deck.Part}\" }}");
        for (var s = 0; s < Stacks.Count; s++)
        {
            var pieces = Stacks[s].Pieces;
            for (var i = 0; i < pieces.Count; i++)
            {
                stepOf[s][i] = steps.Count;
                if (i > 0)
                    steps.Add($"{{ \"part\": \"{PartName(pieces[i])}\", \"on\": {stepOf[s][i - 1].ToString(ci)}, \"socket\": \"front\", \"by\": \"{(pieces[i] == ReactorPiece.Dome ? "front" : "back")}\" }}");
                else if (deck != null)
                    steps.Add($"{{ \"part\": \"{PartName(pieces[0])}\", \"on\": 0, \"socket\": \"{deck.Sockets[s]}\", \"by\": \"{(Upright ? "foot" : "bottom")}\" }}");
                else if (s == 0)
                    steps.Add($"{{ \"part\": \"{PartName(pieces[0])}\" }}");
            }
        }
        for (var s = 0; s < Stacks.Count; s++)
        {
            var ex = Stacks[s].Pieces.IndexOf(ReactorPiece.Exchanger);
            for (var w = 0; ex >= 0 && w < Math.Min(MaxWings, Stacks[s].Wings); w++)
                steps.Add($"{{ \"part\": \"{Radiator}\", \"on\": {stepOf[s][ex].ToString(ci)}, \"socket\": \"{(w == 0 ? "right" : "left")}\", \"by\": \"bottom\" }}");
        }
        var sb = new StringBuilder();
        sb.Append("{\n  \"format\": \"call-of-slop-construct-blueprint/1\",\n");
        sb.Append($"  \"name\": \"{Esc(Name)}\",\n");
        sb.Append($"  \"description\": \"{Marker}: {Esc(About())}\",\n");
        sb.Append("  \"steps\": [\n    ").AppendJoin(",\n    ", steps).Append("\n  ]");
        var pipes = Pipes.Where(p => PipeRefusal(p) == null).ToList();
        if (pipes.Count > 0)
        {
            sb.Append(",\n  \"links\": [\n    ");
            sb.AppendJoin(",\n    ", pipes.Select(p =>
                $"{{ \"type\": \"pipe\", \"from\": {stepOf[p.From][p.FromPiece].ToString(ci)}, \"fromPort\": \"Steam out\", \"to\": {stepOf[p.To][p.ToPiece].ToString(ci)}, \"toPort\": \"Steam in\", \"laid\": true }}"));
            sb.Append("\n  ]");
        }
        sb.Append("\n}\n");
        return sb.ToString();
    }

    string IPreviewDesign.PreviewText() => Text();

    private static string Esc(string s) => s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    /// <summary>One stack's pieces from the back in words ("Core Segment, 2 Turbine Sections, ...").</summary>
    public static string PiecesText(List<ReactorPiece> pieces)
    {
        var parts = new List<string>();
        for (var i = 0; i < pieces.Count; i++)
        {
            var n = 1;
            while (i + 1 < pieces.Count && pieces[i + 1] == pieces[i])
            {
                n++;
                i++;
            }
            parts.Add(n > 1 ? $"{n} {KindName(pieces[i])}s" : KindName(pieces[i]));
        }
        return string.Join(", ", parts);
    }

    /// <summary>What it is, in words (the blueprint's description): its bore, its stacks' pieces from the back, its radiators and pipes.</summary>
    public string About()
    {
        var head = $"bore {Bore} ({BoreOf(Bore).ToString("0.0", CultureInfo.InvariantCulture)} m)";
        string Wings(ReactorStackDesign s) => s.Wings > 0 ? $" with {s.Wings} radiator{(s.Wings == 1 ? "" : "s")} on its exchanger" : "";
        if (Stacks.Count == 1)
            return $"{head}{(Upright ? ", upright" : "")}, {PiecesText(Pieces)}{Wings(Stacks[0])}";
        var stacks = Stacks.Select((s, i) => $"stack {i + 1}: {PiecesText(s.Pieces)}{Wings(s)}");
        return $"{head}, {Stacks.Count} {(Upright ? "upright " : "")}stacks, {Pipes.Count} steam pipe{(Pipes.Count == 1 ? "" : "s")}; {string.Join("; ", stacks)}";
    }

    /// <summary>
    /// A design read back from a blueprint's text: an optional deck at step 0, then stacks (a piece on the deck, or alone as step 0,
    /// starts one; a piece on a stack's front piece goes on after it), Hull Radiators on a stack's exchanger, and steam pipes between
    /// stacks' pieces. Null and why when it isn't one the designer wrote, or reactor pieces of more than one bore.
    /// </summary>
    public static ReactorDesign? FromText(string text, out string why)
    {
        try
        {
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = doc.RootElement;
            var d = new ReactorDesign { Name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "", Stacks = [] };
            if (!root.TryGetProperty("steps", out var steps) || steps.ValueKind != JsonValueKind.Array)
            {
                why = "no steps";
                return null;
            }
            var bore = '\0';
            var deck = -1;
            var at = new List<(int Stack, int Piece)>(); // (each step's stack and piece; -1 for the deck and radiators)
            var j = 0;
            foreach (var s in steps.EnumerateArray())
            {
                var part = s.TryGetProperty("part", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
                var on = s.TryGetProperty("on", out var o) && o.ValueKind == JsonValueKind.Number && o.TryGetInt32(out var oi) ? oi : -1;
                var by = s.TryGetProperty("by", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() ?? "" : "";
                if (j == 0 && Array.IndexOf(Decks, part) >= 0)
                {
                    deck = 0;
                    at.Add((-1, -1));
                    j++;
                    continue;
                }
                if (part == Radiator)
                {
                    if (on < 0 || on >= at.Count || at[on].Stack < 0 || d.Stacks[at[on].Stack].Pieces[at[on].Piece] != ReactorPiece.Exchanger)
                    {
                        why = "a Hull Radiator that isn't on a stack's exchanger";
                        return null;
                    }
                    d.Stacks[at[on].Stack].Wings++;
                    at.Add((-1, -1));
                    j++;
                    continue;
                }
                if (!ParsePart(part, out var kind, out var pb) || bore != '\0' && pb != bore)
                {
                    why = $"{part} isn't a reactor piece of its bore";
                    return null;
                }
                bore = pb;
                if (on < 0 && deck < 0 && d.Stacks.Count == 0 || on >= 0 && on == deck)
                {
                    d.Stacks.Add(new ReactorStackDesign { Pieces = [kind] });
                    d.Upright |= by == "foot";
                    at.Add((d.Stacks.Count - 1, 0));
                }
                else if (on >= 0 && on < at.Count && at[on].Stack >= 0 && at[on].Piece == d.Stacks[at[on].Stack].Pieces.Count - 1)
                {
                    var st = d.Stacks[at[on].Stack];
                    st.Pieces.Add(kind);
                    at.Add((at[on].Stack, st.Pieces.Count - 1));
                }
                else
                {
                    why = $"step {j} ({part}) isn't on a stack's front piece";
                    return null;
                }
                j++;
            }
            if (d.Stacks.Count == 0)
            {
                why = "no pieces";
                return null;
            }
            if (root.TryGetProperty("links", out var links) && links.ValueKind == JsonValueKind.Array)
                foreach (var l in links.EnumerateArray())
                {
                    int Int(string key) => l.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var x) && x >= 0 && x < at.Count ? x : -1;
                    string Str(string key) => l.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                    int f = Int("from"), t = Int("to");
                    if (Str("type") != "pipe" || Str("fromPort") != "Steam out" || Str("toPort") != "Steam in" || f < 0 || t < 0 || at[f].Stack < 0 || at[t].Stack < 0)
                        continue;
                    d.Pipes.Add(new ReactorSteamPipe(at[f].Stack, at[f].Piece, at[t].Stack, at[t].Piece));
                }
            d.Bore = bore;
            d.Tidy();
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
    /// The plant that <paramref name="part"/> is in, as a design: every stack steam pipes join to its stack (ConstructReactor's plants),
    /// each walked from one end along its welds, the pipes between their pieces, the Hull Radiators welded to each stack's exchangers,
    /// and whether the stacks stand upright. Null and why when the part is in no stack or a stack branches.
    /// </summary>
    public static ReactorDesign? FromBody(Construct c, int part, out string why)
    {
        var k = ConstructReactor.StackOfPart(c, part);
        if (k < 0 || k >= c.StackCount || c.StackOf is not { } of)
        {
            why = "it is in no stack";
            return null;
        }
        // The stacks steam pipes join to it, read from the pipes themselves (not the plants' heads: a pipe from a hurt core doesn't join
        // a plant while it is out, but it is still part of the layout).
        var group = new int[c.StackCount];
        for (var i = 0; i < group.Length; i++)
            group[i] = i;
        int Root(int i)
        {
            while (group[i] != i)
                i = group[i];
            return i;
        }
        for (var r = 0; r < c.RouteCount; r++)
            if (Steam(c, of, ref c.Routes[r]) && Root(of[c.Routes[r].Source]) is var ga && Root(of[c.Routes[r].To]) is var gb && ga != gb)
                group[Math.Max(ga, gb)] = Math.Min(ga, gb);
        var stacks = new List<int>();
        for (var i = 0; i < c.StackCount; i++)
            if (Root(i) == Root(k))
                stacks.Add(i);
        if (stacks.Count > MaxStacks)
        {
            why = $"its plant has {stacks.Count} stacks: the designer draws at most {MaxStacks}";
            return null;
        }
        var d = new ReactorDesign { Stacks = [] };
        var where = new Dictionary<int, (int Stack, int Piece)>();
        var bore = '\0';
        var walks = new List<List<int>>();
        foreach (var sk in stacks)
        {
            var walk = Walk(c, of, sk, out why);
            if (walk == null)
                return null;
            var st = new ReactorStackDesign();
            foreach (var i in walk)
            {
                var def = c.DefOf(i);
                if (!ParsePart(def.Name, out var kind, out var b) || bore != '\0' && b != bore)
                {
                    why = $"{def.Name} isn't a kit piece of its plant's bore";
                    return null;
                }
                bore = b;
                where[i] = (d.Stacks.Count, st.Pieces.Count);
                st.Pieces.Add(kind);
                if (kind == ReactorPiece.Exchanger && !st.Pieces[..^1].Contains(ReactorPiece.Exchanger)) // (its first exchanger's, as Text puts them)
                    for (var e = c.FirstLink(i); e >= 0; e = c.NextLink(e))
                        if (c.DefOf(c.OtherEnd(e)).Name == Radiator)
                            st.Wings = Math.Min(MaxWings, st.Wings + 1);
            }
            walks.Add(walk);
            d.Stacks.Add(st);
        }
        for (var r = 0; r < c.RouteCount; r++)
        {
            ref var route = ref c.Routes[r];
            if (!Steam(c, of, ref route) || !where.TryGetValue(route.Source, out var a) || !where.TryGetValue(route.To, out var b))
                continue;
            d.Pipes.Add(new ReactorSteamPipe(a.Stack, a.Piece, b.Stack, b.Piece));
        }
        // Upright when its first stack (of two pieces or more) runs up and down the body's frame.
        foreach (var walk in walks)
            if (walk.Count >= 2)
            {
                var v = c.ToRest(c.Parts[walk[1]].Seg, c.Parts[walk[1]].Pos) - c.ToRest(c.Parts[walk[0]].Seg, c.Parts[walk[0]].Pos);
                d.Upright = MathF.Abs(v.Y) > MathF.Sqrt(v.X * v.X + v.Z * v.Z);
                break;
            }
        d.Bore = bore;
        d.Tidy();
        d.Name = d.Stacks.Count > 1 ? $"Plant {bore} {d.Stacks.Count} stacks" : $"Stack {bore} {d.PieceCount}";
        why = "";
        return d;
    }

    /// <summary>A pipe from a Core Segment in one stack to a Steam in in another, whole or not (ConstructReactor.SteamPipe asks more to run it).</summary>
    private static bool Steam(Construct c, short[] of, ref CRoute r) =>
        r.Type == RouteType.Pipe && r.Source < c.PartCount && r.To < c.PartCount && r.Source < of.Length && r.To < of.Length
        && of[r.Source] >= 0 && of[r.To] >= 0 && of[r.Source] != of[r.To] && c.DefOf(r.Source).ReactorKind == ReactorPiece.Core
        && ConstructRoutes.PortOf(c.DefOf(r.To), RouteType.Pipe, r.ToPort) is { Fluid: "steam", In: true };

    /// <summary>Stack <paramref name="k"/>'s pieces from one end (a dome's when one closes an end): null and why when it branches or closes on itself.</summary>
    private static List<int>? Walk(Construct c, short[] of, int k, out string why)
    {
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
                why = "a stack branches: the designer draws each stack as a straight line";
                return null;
            }
            if (deg <= 1 && (start < 0 || c.DefOf(m).ReactorKind == ReactorPiece.Dome))
                start = m; // (start from a dome when one closes an end: a stack is drawn from its back)
        }
        if (start < 0)
        {
            why = "a stack closes on itself";
            return null;
        }
        var walk = new List<int>();
        int at = start, from = -1;
        while (at >= 0 && walk.Count <= ConstructReactor.MaxPieces)
        {
            walk.Add(at);
            var nx = Next(at, from);
            if (nx == -2)
            {
                why = "a stack branches: the designer draws each stack as a straight line";
                return null;
            }
            (from, at) = (at, nx);
        }
        why = "";
        return walk;
    }

    private static ReactorDesign Make(string name, char bore, params ReactorPiece[][] stacks) =>
        new() { Name = name, Bore = bore, Stacks = [.. stacks.Select(p => new ReactorStackDesign { Pieces = [.. p] })] };

    private const ReactorPiece Dome = ReactorPiece.Dome, Core = ReactorPiece.Core, Inj = ReactorPiece.Injector, Turb = ReactorPiece.Turbine,
        Alt = ReactorPiece.Alternator, Conv = ReactorPiece.Converter, Exch = ReactorPiece.Exchanger;

    /// <summary>
    /// Ready designs to start from (my first figures): the page's three ships' stacks (a courier, a mining ship, a frigate), then its
    /// layouts B to F (twin loop, cluster, tower, outboard pod, hot tap).
    /// </summary>
    public static readonly ReactorDesign[] Starts =
    [
        Make("Turbine Stack S", 'S', [Dome, Core, Inj, Turb, Alt, Exch]),
        Make("Direct Stack S", 'S', [Dome, Core, Inj, Conv, Conv, Exch]),
        Make("Turbine Stack M", 'M', [Dome, Core, Inj, Turb, Alt, Exch]),
        Make("Twin Core M", 'M', [Dome, Core, Core, Inj, Turb, Alt, Turb, Alt, Exch, Exch]),
        Make("Turbine Stack L", 'L', [Dome, Core, Inj, Turb, Alt, Exch]),
        // B: two cores, one turbine pair; the spare core's steam piped to a second leg.
        new() { Name = "Twin Loop M", Bore = 'M', Stacks = [new() { Pieces = [Dome, Core, Inj, Core, Turb, Alt, Exch] }, new() { Pieces = [Turb, Alt, Exch] }], Pipes = [new(0, 3, 1, 0)] },
        // C: two core stacks with no turners piped into one stack of two turbine pairs.
        new() { Name = "Cluster S", Bore = 'S', Stacks = [new() { Pieces = [Dome, Core, Inj, Exch] }, new() { Pieces = [Dome, Core, Inj, Exch] }, new() { Pieces = [Turb, Alt, Turb, Alt] }], Pipes = [new(0, 1, 2, 0), new(1, 1, 2, 0)] },
        // D: a stack stood on its dome's foot.
        new() { Name = "Tower S", Bore = 'S', Upright = true, Stacks = [new() { Pieces = [Dome, Core, Inj, Turb, Alt, Exch] }] },
        // E: radiators on the exchanger's side mounts.
        new() { Name = "Outboard Pod S", Bore = 'S', Stacks = [new() { Pieces = [Dome, Core, Inj, Turb, Alt, Exch], Wings = 2 }] },
        // F: a Hot Tap behind the injector, to pipe to a drive's chamber once built (the designer has no drive: its numbers are before the tap).
        Make("Hot Tap S", 'S', [Dome, Core, Inj, ReactorPiece.Tap, Turb, Alt, Exch]),
    ];
}

/// <summary>One stack of a reactor design: its pieces from the back, and the Hull Radiators on its first exchanger's side mounts.</summary>
public sealed class ReactorStackDesign
{
    public List<ReactorPiece> Pieces = [];
    public int Wings;

    public ReactorStackDesign Copy() => new() { Pieces = [.. Pieces], Wings = Wings };
}

/// <summary>A steam pipe: from stack <see cref="From"/>'s piece (a Core Segment's Steam out) to stack <see cref="To"/>'s piece (a turner's Steam in).</summary>
public readonly record struct ReactorSteamPipe(int From, int FromPiece, int To, int ToPiece);

/// <summary>Something a designer shows in 3D through WeaponPreview: its name, why it can't be built, and its blueprint's text.</summary>
public interface IPreviewDesign
{
    string Name { get; }
    string? Refusal();
    string PreviewText();
}

/// <summary>
/// A reactor design's numbers: the design built in a scratch world through the game's own rules (ConstructBuild, ConstructReactor.Build),
/// so the three sums, why it can't light and what it gives are its plant's own (steam pipes and all), then what follows from them: fuel
/// and heat at full, the Hull Radiators to shed that heat in space, length and mass, and a hint at the sum that holds it back. Stacks no
/// pipe joins to the first run as plants of their own: their sums are added up, and a note says so. Run again only when the design changes.
/// </summary>
public static class ReactorDesignCheck
{
    public sealed class Result
    {
        public bool Ok; // it builds and every plant in it can light
        public string? Refused; // the design's refusal or the build's, when it doesn't build
        public CStack Stack; // its sums (all pieces working; "fed" is not asked: the designer has no fuel); several plants: added up
        public int Plants; // plants it makes (1 when steam pipes join every stack)
        public float LengthM, MassKg; // its longest stack; every piece and radiator (not the deck)
        public string? Deck; // the deck it stands on (null: none)
        public float DeckKg;
        public float FuelLps, HeatMw; // at full: fuel burnt and heat sent into the loop
        public int Radiators; // Hull Radiators to shed HeatMw in space
        public int Wings; // Hull Radiators on its stacks' exchangers
        public string Least = ""; // which sum holds it: "make", "turn" or "carry"
        public readonly List<string> Notes = [];
    }

    public static Result Run(ReactorDesign d)
    {
        var r = new Result();
        var bore = ReactorDesign.BoreOf(d.Bore);
        for (var s = 0; s < d.Stacks.Count; s++)
        {
            r.LengthM = MathF.Max(r.LengthM, (float)d.LengthOf(s));
            foreach (var k in d.Stacks[s].Pieces)
                if (ConstructParts.Find(d.PartName(k)) is { } def)
                    r.MassKg += def.Mass;
            r.Wings += d.Stacks[s].Wings;
        }
        if (r.Wings > 0 && ConstructParts.Find(ReactorDesign.Radiator) is { } rad)
            r.MassKg += r.Wings * rad.Mass;
        if (d.StackRefusal() is { } refused)
        {
            r.Refused = refused;
            return r;
        }
        if (d.OnDeck && d.Place(out _) is { } deck)
        {
            r.Deck = deck.Part;
            r.DeckKg = ConstructParts.Find(deck.Part)?.Mass ?? 0;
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
            if (c.StackCount != d.Stacks.Count)
                r.Refused = $"it makes {c.StackCount} stack{(c.StackCount == 1 ? "" : "s")}, not {d.Stacks.Count}: stacks side by side mustn't touch";
            else
                Sum(c, r);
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
        var st = r.Stack;
        r.Ok = st.Why == 0;
        r.Least = st.Make <= st.Turn && st.Make <= st.Carry ? "make" : st.Turn <= st.Carry ? "turn" : "carry";
        r.FuelLps = ConstructReactor.FuelPerMw * st.Rated;
        r.HeatMw = st.OnLoop ? st.Rated : 0;
        r.Radiators = r.HeatMw > 0 ? (int)MathF.Ceiling(r.HeatMw / RadiatorMw - 1e-4f) : 0;
        Hints(d, r);
        return r;
    }

    /// <summary>MW one Hull Radiator sheds in space.</summary>
    public static float RadiatorMw => (float)(ShipFittingParts.RadiatorArea * ConstructShipHeat.RadiatorMwPerM2);

    /// <summary>The built body's plants: one head's sums, or several heads' added up (the first that can't light says why).</summary>
    private static void Sum(Construct c, Result r)
    {
        var sum = new CStack();
        for (var k = 0; k < c.StackCount; k++)
        {
            ref var s = ref c.Stacks[k];
            if (s.Head != k)
                continue;
            r.Plants++;
            if (r.Plants == 1)
            {
                sum = s;
                continue;
            }
            sum.Make += s.Make;
            sum.Turn += s.Turn;
            sum.Carry += s.Carry;
            sum.Rated += s.Rated;
            sum.OnLoop |= s.OnLoop;
            sum.Spool = MathF.Max(sum.Spool, s.Spool);
            sum.Pieces = (byte)Math.Min(255, sum.Pieces + s.Pieces);
            if (sum.Why == 0)
                sum.Why = s.Why;
        }
        r.Stack = sum;
    }

    private static void Hints(ReactorDesign d, Result r)
    {
        var s = r.Stack;
        if (r.Plants > 1)
            r.Notes.Add($"No steam pipe joins every stack: it runs as {r.Plants} plants, each lit and held back by its own pieces. Their sums are added up here.");
        int turbines = 0, alternators = 0, cores = 0, turners = 0;
        foreach (var st in d.Stacks)
            foreach (var k in st.Pieces)
                switch (k)
                {
                    case ReactorPiece.Turbine: turbines++; turners++; break;
                    case ReactorPiece.Alternator: alternators++; break;
                    case ReactorPiece.Converter: turners++; break;
                    case ReactorPiece.Core: cores++; break;
                }
        if (turbines != alternators)
            r.Notes.Add(turbines > alternators
                ? "A Turbine Section turns nothing without an Alternator Section: add one for each turbine."
                : "An Alternator Section needs a Turbine Section's shaft: add one for each alternator.");
        if (s.Why != 0)
            return;
        if (!s.OnLoop)
            r.Notes.Add("No Reactor Exchanger: it sheds by itself and holds at a tenth of what its cores make.");
        var core = (float)(ReactorKitParts.CoreMw * Math.Pow(ReactorDesign.BoreOf(d.Bore), 3));
        var piped = d.Pipes.Count > 0;
        var lost = MathF.Min(s.Make, MathF.Min(s.Turn, s.Carry)) - s.Rated;
        if (piped && lost > 1e-3f * s.Make)
            r.Notes.Add($"Steam piped between stacks loses a tenth on the way: {lost:0.##} MW less than its sums. Cores and turners in one stack lose nothing.");
        if (s.Turn < s.Make * 0.999f && s.OnLoop && s.Carry < s.Make * 0.999f && MathF.Abs(s.Turn - s.Carry) < 1e-3f * s.Make)
            r.Notes.Add($"The converters and the exchangers both hold it at {s.Turn:0.##} MW: add a Turbine and Alternator pair (or Direct Converters) and a Reactor Exchanger for each {core:0.##} MW more.");
        else if (r.Least == "turn" && s.Turn < s.Make * 0.999f)
            r.Notes.Add($"The converters hold it at {s.Turn:0.##} MW: a Turbine and Alternator pair turns {core:0.##} MW more, a Direct Converter {core * 0.65f:0.##}.");
        else if (r.Least == "carry" && s.OnLoop && s.Carry < s.Make * 0.999f)
            r.Notes.Add($"The exchangers hold it at {s.Carry:0.##} MW: each Reactor Exchanger carries {core:0.##} MW.");
        else if (r.Least == "make" && (s.Turn > s.Make * 1.001f || s.Carry > s.Make * 1.001f))
            r.Notes.Add($"The cores hold it at {s.Make:0.##} MW: another Core Segment makes {core:0.##} MW more (it needs both ends closed).");
        if (d.Stacks.Count > 1 && !piped && cores > 0 && turners > 0)
            r.Notes.Add("Pipe a core's Steam out to a turner's Steam in in another stack to join them into one plant.");
        if (r.Wings > 0 && r.Wings < r.Radiators)
            r.Notes.Add($"Its {r.Wings} radiator{(r.Wings == 1 ? "" : "s")} on the exchanger shed {r.Wings * RadiatorMw:0.##} of its {r.HeatMw:0.##} MW in space: put the rest on the hull.");
        var taps = d.Stacks.Sum(st => st.Pieces.Count(k => k == ReactorPiece.Tap));
        if (taps > 0)
        {
            // (the designer has no drives: its numbers are the plant's before any tap is piped; ConstructReactor.Plants takes each piped one's rating)
            var tapMw = MathF.Min(taps * (float)(ReactorKitParts.DriveAddOns[0].Rating * Math.Pow(ReactorDesign.BoreOf(d.Bore), 3)), s.Make);
            r.Notes.Add($"Pipe a Hot Tap's Steam out to a drive's Steam in (a Drive Core or Reaction Chamber): it burns {ConstructReactor.TapSaving * 100:0}% less above half thrust while this runs. Piped, {(taps == 1 ? "it takes" : $"its {taps} taps take")} up to {tapMw:0.##} MW of heat out of what it gives here.");
        }
        bool Has(ReactorPiece k) => d.Stacks.Any(st => st.Pieces.Contains(k));
        if (Has(ReactorPiece.HeatSink))
            r.Notes.Add(s.OnLoop ? $"Its Heat Sinks hold {s.Sink * ConstructReactor.HeatSinkSeconds:0} MJ more in the ship's heat loop." : "A Heat Sink holds heat only on the loop: add a Reactor Exchanger.");
        if (Has(ReactorPiece.Surge))
            r.Notes.Add($"Wire a button or a lever into the Surge Ring: on, it gives {s.Rated * (1 + ConstructReactor.SurgeBoost):0.##} MW for {ConstructReactor.SurgeSeconds:0} s.");
        if (Has(ReactorPiece.CapTap))
            r.Notes.Add($"Its Capacitor Taps fill the ship's Capacitor Banks with up to {s.CapTap:0.##} MW of what the circuit doesn't take.");
        if (Has(ReactorPiece.TakeOff))
            r.Notes.Add(s.TakeOff >= 0 ? $"Run a shaft link from the Shaft Take-off's Drive out to drills, hydraulic pumps or shaft rails (on a ship with no engine): it gives them up to {s.ShaftCap:0.##} MW at {ConstructReactor.TakeOffRpm:0} rpm, out of what the Alternator gets."
                : "A Shaft Take-off turns a Turbine Section's shaft: add a Turbine Section on an Alternator to its stack.");
        if (Has(ReactorPiece.Baffle))
            r.Notes.Add($"Its Baffles hold the plant to {ConstructReactor.BaffleOutput * 100:0}% (counted above). While every reactor plant aboard has one, other craft's radar sees the ship only at {ConstructReactor.BaffleMark * 100:0}% of its range.");
        if (!Has(ReactorPiece.ScramValve) && !Has(ReactorPiece.StartCell))
            r.Notes.Add($"With no Scram Valve a scram is a cold start: it takes {ConstructReactor.ColdStartKjPerMw * s.Make:0} kJ of the ship's charge (at most half its batteries), or a Start Cell's; with neither it lights {ConstructReactor.FlatStart:0} s later.");
        if (d.Stacks.Any(st => st.Pieces.Contains(ReactorPiece.Pump)) && r.Wings >= r.Radiators && r.Radiators > 0)
            r.Notes.Add($"Its radiators are on its exchangers: a Coolant Pump is only needed for Hull Radiators over {ConstructShipHeat.PumpReach:0} m from every exchanger.");
    }
}
