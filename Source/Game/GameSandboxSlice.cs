using System.Numerics;
using System.Text;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>
/// "Send pieces to works" (the ship slicer, Sean 2026-11-28; contract: the project's ship-slicer/CONTRACT.md): the Ship Designer, open over a
/// match as a Planner Console's slicer (since 2026-11-30: Program.SandboxPlanner.cs), slices the design into plain hull skins and sends the sliced blueprint
/// (<c>{design} (sliced)</c>: plain <c>Hull Section</c> steps, every one after the first welded freeform on it) up as
/// <see cref="CActKind.SlicePieces"/>. The server checks it again (the player at that console or dock, the text a blueprint of plain skins
/// only), keeps it among the host's blueprints (PlayerBlueprints, so a station's job and a save find it by name) and starts the nearest
/// idle Building Station the player may use on it. The works make each skin through the usual chain (BakeKits.Skins.cs on a works whose
/// formers stand on lines). The reply is a notice to the player.
/// </summary>
public sealed partial class Game
{
    /// <summary>The largest sliced blueprint sent (bytes): a few hundred skins' keys and welds.</summary>
    public const int SliceMaxText = 1 << 20;

    /// <summary>How far (m) a player may stand from a Ship Designer Console's desk to send its pieces (the client closes the designer at 6 m).</summary>
    public const float SliceConsoleReach = 8f;

    /// <summary>The least time (ms) between two sends by one player.</summary>
    private const long SliceEveryMs = 5000;

    private readonly Dictionary<byte, long> _sliceSentAt = new(); // server: each player's last send (Environment.TickCount64)

    /// <summary>The suffix of a sliced design's blueprint name (DesignSlice.BlueprintName's).</summary>
    public const string SlicedSuffix = " (sliced)";

    /// <summary>Client (or host): send a sliced design's blueprint from the designer open at console or dock <paramref name="part"/> of body <paramref name="body"/>.</summary>
    public void SandboxSlicePiecesSend(ushort body, ushort part, string blueprintJson)
    {
        var bytes = Encoding.UTF8.GetBytes(blueprintJson);
        if (bytes.Length > SliceMaxText)
        {
            SandboxSay($"the sliced design is too big to send ({bytes.Length / 1024} KB)");
            return;
        }
        var w = new PacketWriter(bytes.Length + 32); // (a rare message, sized for its blueprint)
        w.Begin(Msg.CAct).U8((byte)CActKind.SlicePieces).U16(body).U16(part);
        w.U32((uint)bytes.Length).Bytes(bytes);
        SpawnActSend(w);
    }

    /// <summary>Server: CActKind.SlicePieces after its kind byte: the blueprint checked, kept, and started at the nearest station.</summary>
    private string? SandboxSlicePiecesAct(Player p, ref PacketReader r)
    {
        var bodyId = r.U16();
        var part = r.U16();
        var n = r.U32();
        if (n > SliceMaxText)
            return "that sliced design is too big";
        var text = Encoding.UTF8.GetString(r.Take((int)n));
        if (!p.Alive)
            return "you are dead";
        if (Constructs.Get(bodyId) is not { } at || part >= at.PartCount)
            return "the console is gone";
        // (Sean, 2026-11-30: slicing moved from the Ship Designer to the Planner Console; the pieces go to that console's works)
        if (!PlannerNet.IsPlanner(at.DefOf(part)))
            return "pieces are sent from a Planner Console";
        if (at.Parts[part].Broken)
            return "the Planner Console is wrecked";
        ref var cp = ref at.Parts[part];
        at.WorldFrame(cp.Seg, out var cq, out var ct);
        if (Vector3.Distance(p.Position, ct + Vector3.Transform(cp.Pos, cq)) > SliceConsoleReach)
            return "you walked away from the Planner Console";
        // (one send each few seconds a player: each one writes a file into the host's blueprints)
        var nowMs = Environment.TickCount64;
        if (_sliceSentAt.TryGetValue(p.Id, out var last) && nowMs - last < SliceEveryMs)
            return "the works are still taking your last pieces: send again in a few seconds";
        _sliceSentAt[p.Id] = nowMs;
        if (SliceRefusal(text, out var name, out var steps) is { } bad)
            return bad;
        if (PlayerBlueprints.Write(name, text) is { } unsaved)
            return $"the sliced blueprint couldn't be kept: {unsaved}";
        Console.WriteLine($"[slice] player {p.Id} sent \"{name}\" ({steps} pieces, {text.Length} bytes)");
        KeepSlicedDesigns(text);
        var why = "no Building Station you may use is free";
        foreach (var (c, t) in PlannerStations(at, part, p.Position))
        {
            if (ConstructGrab.Defended(c, p.Id, SandboxAliveAt, SandboxNameOf) is { } no || !ConstructRecycler.Powered(Constructs, c, t))
                continue;
            if (ConstructStation.Start(Constructs, c, t, name, 0) is { } refused)
            {
                why = $"the nearest Building Station: {refused}";
                continue;
            }
            SandboxHands.Notices.Add((p.Id, $"{steps} pieces of {name} sent to the Building Station {Vector3.Distance(p.Position, c.SegToWorld(c.Parts[t].Seg, c.Parts[t].Pos)):0} m away"));
            return null;
        }
        SandboxHands.Notices.Add((p.Id, $"{name} kept among the blueprints ({why}): start it at a Building Station"));
        return null;
    }

    /// <summary>Server: a sliced blueprint's deck piece designs kept in the world (every peer and the save get them, ahead of its bodies).</summary>
    private void KeepSlicedDesigns(string text)
    {
        using var doc = JsonDocument.Parse(text);
        if (!doc.RootElement.TryGetProperty("bakedDesigns", out var bd))
            return;
        foreach (var t in bd.EnumerateArray())
            if (BakedParts.Register(t.GetString() ?? "") is { } hash)
                Constructs.KeepBaked(hash);
    }

    /// <summary>
    /// The Building Stations a Planner Console's pieces may go to: its network's, the biggest bay first (its final assembly: the design's
    /// sheet 1c), then the rest of the world's, nearest <paramref name="from"/> first.
    /// </summary>
    private List<(Construct C, int Part)> PlannerStations(Construct at, int console, Vector3 from)
    {
        Span<int> m = stackalloc int[PlannerNet.MaxMembers];
        var n = PlannerNet.Members(at, console, m);
        var mine = new List<(Construct, int, float)>();
        for (var k = 0; k < n; k++)
            if (at.DefOf(m[k]).IsBuildStation && !at.Parts[m[k]].Broken)
            {
                var size = ConstructStation.BaySize(at, m[k]);
                mine.Add((at, m[k], size.X * size.Y * size.Z));
            }
        mine.Sort((a, b) => b.Item3.CompareTo(a.Item3));
        var list = mine.ConvertAll(x => (x.Item1, x.Item2));
        foreach (var s in StationsNear(from))
            if (!list.Contains(s))
                list.Add(s);
        return list;
    }

    /// <summary>The Building Stations of the world, nearest <paramref name="from"/> first.</summary>
    private List<(Construct C, int Part)> StationsNear(Vector3 from)
    {
        var list = new List<(Construct, int, float)>();
        foreach (var c in Constructs.Bodies)
            for (var i = 0; i < c.PartCount; i++)
                if (c.DefOf(i).IsBuildStation && !c.Parts[i].Broken)
                    list.Add((c, i, Vector3.DistanceSquared(from, c.SegToWorld(c.Parts[i].Seg, c.Parts[i].Pos))));
        list.Sort((a, b) => a.Item3.CompareTo(b.Item3));
        return list.ConvertAll(x => (x.Item1, x.Item2));
    }

    /// <summary>
    /// Why a sent text isn't a sliced design's blueprint (null: it is): its format, a name ending "(sliced)" that a blueprint may have, and
    /// only plain hull skins as its steps (read by name: no part is made here, the station's job reads it off the game thread).
    /// </summary>
    /// <summary>Is this key a deck strip's: a Laser Cutter's cut plate or a plain extruded plate (read by name)?</summary>
    private static bool IsDeckStrip(string key) =>
        key.StartsWith(HullLoft.CutPlatePrefix, StringComparison.Ordinal) && HullLoft.IsCutName(key)
        || key.StartsWith(BakeKits.PlatePrefix, StringComparison.Ordinal) && Extrusion.ParseKey(key) is not null;

    public static string? SliceRefusal(string text, out string name, out int steps)
    {
        name = "";
        steps = 0;
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("format", out var f) || f.GetString() != ConstructBuild.BlueprintFormat)
                return "that isn't a blueprint";
            name = root.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String ? nm.GetString() ?? "" : "";
            if (!name.EndsWith(SlicedSuffix, StringComparison.Ordinal))
                return $"a sliced design's blueprint is named \"...{SlicedSuffix}\"";
            if (PlayerBlueprints.NameRefusal(name) is { } badName)
                return $"the name \"{name}\": {badName}";
            if (!root.TryGetProperty("steps", out var st) || st.ValueKind != JsonValueKind.Array || st.GetArrayLength() == 0)
                return "the sliced design has no pieces";
            // (its deck pieces' designs, GameSandboxSliceDecks.cs: only groups of deck strips)
            var known = new HashSet<string>(StringComparer.Ordinal);
            if (root.TryGetProperty("bakedDesigns", out var bd))
            {
                if (bd.ValueKind != JsonValueKind.Array || bd.GetArrayLength() > ConstructBuild.MaxBakedDesigns)
                    return "the sliced design's deck pieces can't be read";
                foreach (var t in bd.EnumerateArray())
                {
                    if (t.ValueKind != JsonValueKind.String || BakedParts.Read(t.GetString() ?? "") is not { } design)
                        return $"a deck piece's design can't be read ({BakedParts.LastRefusal})";
                    if (!BakeKits.IsSlicedDesign(design))
                        return "a sliced design's deck pieces are deck strips only";
                    known.Add(BakedParts.KeyOf(design.Hash));
                }
            }
            foreach (var s in st.EnumerateArray())
            {
                if (s.ValueKind != JsonValueKind.Object || !s.TryGetProperty("part", out var pt) || pt.ValueKind != JsonValueKind.String
                    || pt.GetString() is not { } key || key.Length > ConstructParts.MaxRuntimeName
                    || !HullLoft.IsPlainSectionName(key) && !known.Contains(key) && !IsDeckStrip(key))
                    return "a sliced design's pieces are plain hull skins and deck strips only";
                steps++;
            }
            if (steps >= ushort.MaxValue)
                return $"{steps} pieces: a Building Station builds fewer than {ushort.MaxValue}";
            return null;
        }
        catch (JsonException e)
        {
            return $"that isn't a blueprint: {e.Message}";
        }
    }
}
