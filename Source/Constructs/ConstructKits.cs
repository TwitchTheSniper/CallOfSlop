using System.Numerics;
using System.Text;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>
/// Kit Crates (storage brief F, Sean 2026-12-05; docs/sandbox/constructs/storage-and-cargo.md "Kit Crates"): a crate that holds a
/// fixed list of parts of any kind by count, welded machine pieces and heavy ones included, as a works packs a machine to ship it.
/// <para>
/// <b>What it holds</b> is its store's part kinds (<see cref="CStore.KindDef"/>, the Storage Volume's lists: on the wire, in saves and
/// in <see cref="ConstructWorld.Holdings"/> already). <b>Which kit</b> is its one text (the configure tool's Text box; a blueprint
/// step's <c>"text": ["Smelter kit"]</c>): a kit in <c>Constructs/Kits.json</c> by name, else a blueprint by name, whose steps' parts
/// are the list. The game packs it when it builds the crate (a site, a start, a creative spawn or paste, a creative text change), never
/// for a player's own build in survival (a paste, a Building Station), which comes empty.
/// </para>
/// <para>
/// <b>Out</b>: F with empty hands unpacks it beside the crate, on the side you stand, as loose bodies (at most <see cref="MaxOpen"/> a
/// press, while the world has room; what is left stays packed); a ghost (a paste, a stamp, a line, the mirror) in reach draws a part
/// from it as it would from the network (<see cref="ConstructEdits.TakeForAid"/>); on a beacon's network it counts and serves as a
/// store. Nothing goes back in: a kit is packed, not filled.
/// </para>
/// </summary>
public static class ConstructKits
{
    public const int MaxOpen = 16; // loose bodies one F makes; the rest stay in the crate for the next
    public const float RowWidth = 10f; // metres: an unpacked row along the crate's side before the next row starts
    public const float Reach = 8f; // metres from the eye a ghost draws from a crate (ConstructMirror's stock reach)
    public const int MaxKitParts = 4000; // parts a kit may list in all (a sanity cap: a works' blueprint, not a fleet)
    /// <summary>The spot tests one F may make in all (each tests the bodies near one spot).</summary>
    public const int MaxSpotTests = 160;

    public static string FilePath => Path.Combine(AppFolders.Data, "Constructs", "Kits.json");

    private static Dictionary<string, (ushort Def, int Count)[]>? _resolved;
    private static Dictionary<string, (string? Blueprint, (string Part, int Count)[] Parts)>? _file;
    private static readonly object Gate = new();

    /// <summary>The kits in Kits.json, by name as written (the configure tool's hint; the docs).</summary>
    public static IEnumerable<string> Names => File().Keys;

    private static Dictionary<string, (string? Blueprint, (string Part, int Count)[] Parts)> File()
    {
        lock (Gate)
        {
            if (_file != null)
                return _file;
            _file = new(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (System.IO.File.Exists(FilePath))
                    Parse(System.IO.File.ReadAllText(FilePath), _file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                Console.Error.WriteLine($"[kits] REFUSED Kits.json: {ex.Message}");
                _file.Clear();
            }
            return _file;
        }
    }

    /// <summary>Reads Kits.json: <c>{"kits": [{"name", "blueprint"} or {"name", "parts": {"Part": n}}]}</c>. A bad entry throws with its reason.</summary>
    public static void Parse(string json, Dictionary<string, (string? Blueprint, (string Part, int Count)[] Parts)> into)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("kits", out var kits) || kits.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("\"kits\" is a list");
        var k = 0;
        foreach (var e in kits.EnumerateArray())
        {
            var where = $"kits[{k++}]";
            if (!e.TryGetProperty("name", out var n) || n.GetString() is not { Length: > 0 and <= 32 } name)
                throw new InvalidDataException($"{where}: a \"name\" of 1 to 32 characters");
            string? bp = e.TryGetProperty("blueprint", out var b) ? b.GetString() : null;
            var parts = new List<(string, int)>();
            if (e.TryGetProperty("parts", out var ps))
            {
                if (ps.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException($"{where}: \"parts\" is an object of part name to count");
                foreach (var p in ps.EnumerateObject())
                    parts.Add((p.Name, p.Value.TryGetInt32(out var c) && c is > 0 and <= CStore.MaxPerKind ? c : throw new InvalidDataException($"{where}: {p.Name}: a count of 1 to {CStore.MaxPerKind}")));
            }
            if (bp == null == (parts.Count == 0))
                throw new InvalidDataException($"{where} ({name}): either a \"blueprint\" or \"parts\"");
            if (!into.TryAdd(name, (bp, parts.ToArray())))
                throw new InvalidDataException($"{where}: {name} twice");
        }
    }

    /// <summary>
    /// The parts a kit name stands for (a Kits.json kit, else a blueprint's own steps), or null with <paramref name="why"/>. Parts
    /// that aren't catalogue parts (a run-time piece in a blueprint) are left out and named in <paramref name="why"/>, which is then
    /// a note, not a refusal. Resolved once a name.
    /// </summary>
    public static (ushort Def, int Count)[]? Resolve(string name, out string? why)
    {
        why = null;
        name = name.Trim();
        if (name.Length == 0)
            return null;
        lock (Gate)
        {
            _resolved ??= new(StringComparer.OrdinalIgnoreCase);
            if (_resolved.TryGetValue(name, out var done))
                return done;
        }
        var counts = new Dictionary<ushort, int>();
        var skipped = new SortedSet<string>(StringComparer.Ordinal);
        void Add(string part, int n)
        {
            if (ConstructParts.Find(part) is not { } d || d.RuntimeMade)
            {
                skipped.Add(part);
                return;
            }
            counts[(ushort)d.Id] = (counts.TryGetValue((ushort)d.Id, out var had) ? had : 0) + n;
        }
        if (File().TryGetValue(name, out var kit))
        {
            if (kit.Blueprint != null && !AddBlueprint(kit.Blueprint, Add))
            {
                why = $"kit {name}: no blueprint named {kit.Blueprint}";
                return null;
            }
            foreach (var (part, n) in kit.Parts)
                Add(part, n);
        }
        else if (!AddBlueprint(name, Add))
        {
            why = $"no kit or blueprint named {name}";
            return null;
        }
        if (counts.Count > CStore.MaxKinds || counts.Values.Any(v => v > CStore.MaxPerKind))
        {
            why = counts.Count > CStore.MaxKinds ? $"kit {name} has {counts.Count} kinds of part, over a crate's {CStore.MaxKinds}" : $"kit {name} has more than {CStore.MaxPerKind} of one part";
            return null;
        }
        var list = counts.Select(kv => (kv.Key, kv.Value)).ToArray();
        if (list.Length == 0 || list.Sum(x => x.Item2) > MaxKitParts)
        {
            why = list.Length == 0 ? $"kit {name} names no catalogue part" : $"kit {name} is over {MaxKitParts} parts";
            return null;
        }
        if (skipped.Count > 0)
            why = $"kit {name}: left out (not catalogue parts): {string.Join(", ", skipped.Take(6))}{(skipped.Count > 6 ? "..." : "")}";
        lock (Gate)
            _resolved![name] = list;
        return list;
    }

    private static bool AddBlueprint(string name, Action<string, int> add)
    {
        if (ConstructBuild.FindBlueprint(name) is not { } bp)
            return false;
        foreach (var s in bp.Steps)
            add(s.Part, 1);
        return true;
    }

    /// <summary>The kit's name on a crate (its text), or "".</summary>
    public static string NameOf(in CPart p) => p.Text ?? "";

    /// <summary>The look line for a Kit Crate. Built only on a change (Program.StorageLook).</summary>
    public static string Look(Construct c, int part, CStore st, bool near, bool handsFree)
    {
        var d = c.DefOf(part);
        var kit = NameOf(c.Parts[part]);
        var sb = new StringBuilder(d.Name);
        if (kit.Length > 0)
            sb.Append(" (").Append(kit).Append(')');
        sb.Append(": ");
        if (st.KindN == 0)
        {
            sb.Append("empty");
            if (near && kit.Length == 0)
                sb.Append(" - its kit is set by its Text (creative)");
            return sb.ToString();
        }
        sb.Append(st.ItemCount).Append(st.ItemCount == 1 ? " part, " : " parts, ").Append((int)MathF.Round(st.ItemKg)).Append(" kg:");
        for (var k = 0; k < st.KindN && k < 3; k++)
            sb.Append(k == 0 ? " " : ", ").Append(ConstructParts.Get(st.KindDef![k])?.Name ?? "?").Append(" x").Append(st.KindCount![k]);
        if (st.KindN > 3)
            sb.Append(" +").Append(st.KindN - 3).Append(" kinds");
        if (near)
            sb.Append(" - ").Append(handsFree ? $"{SandboxKeys.Use}: unpack" : "empty your hands to unpack").Append("; ghosts in reach build from it");
        return sb.ToString();
    }

    /// <summary>A crate's kinds and weight as one load, at the crate's middle (Construct.LoadOf).</summary>
    public static bool Load(Construct c, int part, CStore st, out float kg, out Vector3 centre, out Vector3 half)
    {
        kg = st.ItemKg;
        c.PartBounds(part, out var mn, out var mx);
        centre = (mn + mx) * 0.5f;
        half = (mx - mn) * 0.25f;
        return st.KindN > 0 && kg > 0;
    }
}

/// <summary>A Kit Crate on a beacon's network: its kinds count and serve; nothing goes in (ConstructKits.cs).</summary>
public sealed class KitStore : INetworkStore
{
    public static readonly KitStore Instance = new();

    public bool Serves(ConstructPartDef d) => d.IsKitCrate;

    public int Parts(ConstructWorld world, Construct c, int part) => world.StoreOf(c, part)?.ItemCount ?? 0;

    public void Tally(ConstructWorld world, Construct c, int part, BeaconView into)
    {
        if (world.StoreOf(c, part) is not { } st)
            return;
        for (var k = 0; k < st.KindN; k++)
            into.Add(st.KindDef![k], st.KindCount![k]);
    }

    public int Holds(ConstructWorld world, Construct c, int part, ushort id)
    {
        if (world.StoreOf(c, part) is not { } st)
            return 0;
        var k = st.KindIndex(id);
        return k < 0 ? 0 : st.KindCount![k];
    }

    public bool TakePart(ConstructWorld world, Construct c, int part, ConstructPartDef d) => world.TakePart(c, part, d.Id) != null;

    public int TakeBulk(ConstructWorld world, Construct c, int part, byte material, int amount) => 0;

    public bool PutPart(ConstructWorld world, Construct c, int part, ConstructPartDef d, bool pile) => false;

    public int PutBulk(ConstructWorld world, Construct c, int part, byte material, int amount, bool same) => 0;
}

public sealed partial class ConstructWorld
{
    /// <summary>
    /// Server: packs a Kit Crate with the kit its text names (emptying it first). Null, or why not (an unknown name leaves it empty).
    /// A note about parts left out of the kit is logged, not returned.
    /// </summary>
    public string? PackKit(Construct c, int part)
    {
        if (!c.DefOf(part).IsKitCrate || StoreOf(c, part) is not { } st)
            return "that isn't a Kit Crate";
        while (st.KindN > 0)
            st.AddKind(st.KindDef![0], -st.KindCount![0]);
        var name = ConstructKits.NameOf(c.Parts[part]);
        if (!ConstructBuild.BlueprintsReady)
            return null; // (the blueprints' own load-time build check: a kit may name a blueprint, which isn't there to read yet; the crate stays empty)
        string? why = null;
        if (name.Length > 0 && ConstructKits.Resolve(name, out why) is { } list)
            foreach (var (def, n) in list)
                st.AddKind(def, n);
        if (why != null)
            Events.Add($"construct {c.Id}: a {c.DefOf(part).Name}: {why}");
        LoadChanged = true;
        Changed(st);
        c.Wake();
        return st.KindN == 0 && name.Length > 0 ? why ?? $"kit {name} is empty" : null;
    }

    /// <summary>Server: every Kit Crate on a body packs from its text (a creative paste, a site's spawn).</summary>
    public void PackKits(Construct c)
    {
        for (var i = 0; i < c.PartCount; i++)
            if (c.Parts[i].D.IsKitCrate)
                PackKit(c, i);
    }

    /// <summary>
    /// Server: up to <see cref="ConstructKits.MaxOpen"/> of a Kit Crate's parts out as loose bodies beside it, on the side
    /// <paramref name="eye"/> is, in rows along that side, each standing on the crate's floor level. Returns how many came out; what
    /// the world has no room for stays packed.
    /// </summary>
    public int Unpack(Construct c, int part, Vector3 eye, byte owner)
    {
        if (StoreOf(c, part) is not { } st || st.KindN == 0)
            return 0;
        ref var p = ref c.Parts[part];
        c.WorldFrame(p.Seg, out var q, out var t);
        c.PartBounds(part, out var mn, out var mx); // (the segment's frame)
        var up = Vector3.Normalize(Vector3.Transform(Rot24.Apply(p.Rot, Vector3.UnitY), q));
        var mid = t + Vector3.Transform((mn + mx) * 0.5f, q);
        // The crate's own side axes in the world, and which of the four faces the eye: rows go out from that face.
        var ax = Vector3.Transform(Vector3.UnitX, q);
        var az = Vector3.Transform(Vector3.UnitZ, q);
        if (MathF.Abs(Vector3.Dot(ax, up)) > 0.7f)
            ax = Vector3.Normalize(Vector3.Cross(up, az));
        else
            az = Vector3.Normalize(Vector3.Cross(ax, up));
        ax = Vector3.Normalize(ax - up * Vector3.Dot(ax, up));
        az = Vector3.Normalize(Vector3.Cross(ax, up));
        var toEye = eye - mid;
        var half = (mx - mn) * 0.5f;
        float hx = MathF.Abs(Vector3.Dot(Vector3.Transform(half, q), ax)), hz = MathF.Abs(Vector3.Dot(Vector3.Transform(half, q), az)), hy = MathF.Abs(Vector3.Dot(Vector3.Transform(half, q), up));
        hx = MathF.Max(hx, 0.3f);
        hz = MathF.Max(hz, 0.3f);
        Vector3 outDir, along;
        float outFrom, alongHalf;
        if (MathF.Abs(Vector3.Dot(toEye, ax)) >= MathF.Abs(Vector3.Dot(toEye, az)))
            (outDir, along, outFrom, alongHalf) = (Vector3.Dot(toEye, ax) >= 0 ? ax : -ax, az, MathF.Abs(Vector3.Dot(Vector3.Transform(half, q), ax)) + 0.4f, hz);
        else
            (outDir, along, outFrom, alongHalf) = (Vector3.Dot(toEye, az) >= 0 ? az : -az, ax, MathF.Abs(Vector3.Dot(Vector3.Transform(half, q), az)) + 0.4f, hx);
        // The bodies stand as the crate does: its rest frame turned so its x is along the row, its y up.
        var rot = Quaternion.CreateFromRotationMatrix(new Matrix4x4(along.X, along.Y, along.Z, 0, up.X, up.Y, up.Z, 0, -Vector3.Cross(along, up).X, -Vector3.Cross(along, up).Y, -Vector3.Cross(along, up).Z, 0, 0, 0, 0, 1));
        var floor = mid - up * hy;
        float x = -alongHalf, row = outFrom, rowDeep = 0;
        var made = 0;
        _kitVolSeen.Clear();
        _kitVolumes.Clear();
        var budget = ConstructKits.MaxSpotTests; // (one F's spot tests in all: a crowded floor stops early, the rest stay packed)
        while (st.KindN > 0 && made < ConstructKits.MaxOpen && budget > 0 && HasRoom())
        {
            var k = st.KindN - 1;
            if (ConstructParts.Get(st.KindDef![k]) is not { } d)
            {
                st.AddKind(st.KindDef[k], -st.KindCount![k]); // (a kind this machine can't name: dropped, logged)
                Events.Add($"construct {c.Id}: a Kit Crate held an unknown part kind; dropped");
                continue;
            }
            var size = d.BoundsMax - d.BoundsMin;
            if (x > -alongHalf && x + size.X > MathF.Max(ConstructKits.RowWidth * 0.5f, alongHalf))
            {
                x = -alongHalf; // (the next row, further out)
                row += rowDeep + 0.3f;
                rowDeep = 0;
            }
            var centreLocal = (d.BoundsMin + d.BoundsMax) * 0.5f;
            Vector3 at = default;
            var free = false;
            for (var tries = 0; tries < 48 && !free && budget-- > 0; tries++)
            {
                // A spot clear of every body near it (the crate's own, a wall, what this unpack set down already): along the row, then out a row.
                if (tries > 0)
                {
                    x += 0.5f;
                    if (x + size.X > MathF.Max(ConstructKits.RowWidth * 0.5f, alongHalf))
                    {
                        x = -alongHalf;
                        row += MathF.Max(rowDeep, 0.5f) + 0.3f;
                        rowDeep = 0;
                    }
                }
                var mid0 = floor + along * (x + size.X * 0.5f) + outDir * (row + size.Z * 0.5f) + up * (0.05f + size.Y * 0.5f);
                at = mid0 - Vector3.Transform(centreLocal, rot);
                free = KitSpotFree(mid0, size * 0.5f, rot);
            }
            if (!free)
                break; // (nowhere clear in reach of the crate: the rest stay packed)
            if (Create(at, rot) is not { } loose)
                break;
            if (AddPart(loose, d, Vector3.Zero, 0) < 0)
            {
                Remove(loose);
                break;
            }
            loose.Rebuild();
            loose.Owner = owner;
            loose.Vel = c.PointVel(at);
            st.AddKind(d.Id, -1);
            made++;
            x += size.X + 0.3f;
            rowDeep = MathF.Max(rowDeep, size.Z);
        }
        if (made > 0)
        {
            LoadChanged = true;
            Changed(st);
            c.Wake();
        }
        return made;
    }

    private readonly List<Construct> _kitNear = new();
    private readonly HashSet<Construct> _kitVolSeen = new();
    private readonly List<(Construct Body, Vector3 Centre, Vector3 Half)> _kitVolumes = new(); // (the Storage Volume boxes of the bodies one unpack has met: found once per body)

    /// <summary>Is a box (world centre, half size, turn) clear of every body's parts? Rough: each part's bounds against the box's bounds in that body's frame.</summary>
    private bool KitSpotFree(Vector3 centre, Vector3 half, Quaternion rot)
    {
        var ext = Vector3.Abs(Vector3.Transform(new Vector3(half.X, 0, 0), rot)) + Vector3.Abs(Vector3.Transform(new Vector3(0, half.Y, 0), rot)) + Vector3.Abs(Vector3.Transform(new Vector3(0, 0, half.Z), rot));
        var reach = ext.Length();
        _kitNear.Clear();
        for (var b = 0; b < Bodies.Count; b++)
            if (Vector3.DistanceSquared(Bodies[b].Pos, centre) < (Bodies[b].Radius + reach + 1) * (Bodies[b].Radius + reach + 1))
                _kitNear.Add(Bodies[b]);
        foreach (var c in _kitNear)
        {
            var lc = c.ToLocal(centre);
            var inv = Quaternion.Conjugate(c.Rot);
            var le = Vector3.Abs(Vector3.Transform(new Vector3(ext.X, 0, 0), inv)) + Vector3.Abs(Vector3.Transform(new Vector3(0, ext.Y, 0), inv)) + Vector3.Abs(Vector3.Transform(new Vector3(0, 0, ext.Z), inv));
            le -= new Vector3(0.03f); // (touching is fine: it stands on the floor beside them)
            if (c.HasVolumeStore && _kitVolSeen.Add(c))
                for (var i = 0; i < c.PartCount; i++)
                    if (c.Parts[i].D.IsVolumeStore)
                    {
                        // A Storage Volume's box (its walls are outside its part's own bounds): kept clear whole.
                        ConstructCargo.Settings(c.Parts[i], c.Parts[i].D, out var vs, out var va);
                        ConstructCargo.BoxFrom(c.Parts[i], vs, va, out var vc, out var vh);
                        _kitVolumes.Add((c, vc, vh));
                    }
            foreach (var (vb, vc, vh) in _kitVolumes)
                if (vb == c && MathF.Abs(vc.X - lc.X) < vh.X + le.X && MathF.Abs(vc.Y - lc.Y) < vh.Y + le.Y && MathF.Abs(vc.Z - lc.Z) < vh.Z + le.Z)
                    return false;
            var n = c.PartsInBox(lc - le, lc + le, Construct.PartScratch);
            for (var k = 0; k < n; k++)
            {
                c.PartBounds(Construct.PartScratch[k], out var mn, out var mx);
                if (mn.X < lc.X + le.X && mx.X > lc.X - le.X && mn.Y < lc.Y + le.Y && mx.Y > lc.Y - le.Y && mn.Z < lc.Z + le.Z && mx.Z > lc.Z - le.Z)
                    return false;
            }
        }
        return true;
    }

    // ---- A ghost's parts from crates in reach (ConstructEdits.TakeForAid) ----

    private readonly List<(ushort Body, int Part)> _kitCrates = new();
    private long _kitCratesAt = long.MinValue;

    /// <summary>Kit Crates holding anything, as last listed (at most once a second, only when a ghost asks: no per-tick cost).</summary>
    internal List<(ushort Body, int Part)> KitCrates()
    {
        var now = Environment.TickCount64;
        if (now - _kitCratesAt < 1000)
            return _kitCrates;
        _kitCratesAt = now;
        _kitCrates.Clear();
        for (var b = 0; b < Bodies.Count; b++)
        {
            var c = Bodies[b];
            for (var i = 0; i < c.PartCount; i++)
                if (c.Parts[i].Store != 0 && c.Parts[i].D.IsKitCrate)
                    _kitCrates.Add((c.Id, i));
        }
        return _kitCrates;
    }
}

public sealed partial class ConstructEdits
{
    /// <summary>
    /// Server: one <paramref name="def"/> for a ghost out of a Kit Crate within <see cref="ConstructKits.Reach"/> of the eye that the
    /// player may take from (not on <paramref name="notBody"/>, what is being built). False: none in reach holds one.
    /// </summary>
    internal bool TakeFromKit(ConstructWorld world, byte player, ConstructPartDef def, Vector3 eye, ushort notBody)
    {
        var list = world.KitCrates();
        for (var k = 0; k < list.Count; k++)
        {
            var (body, part) = list[k];
            if (body == notBody || world.Get(body) is not { } c || part >= c.PartCount || !c.Parts[part].D.IsKitCrate)
                continue;
            if (world.StoreOf(c, part) is not { } st || st.KindIndex((ushort)def.Id) < 0)
                continue;
            if (Vector3.DistanceSquared(ReachPoint(c, part, eye), eye) > ConstructKits.Reach * ConstructKits.Reach || Contested(c, player) != null)
                continue;
            return world.TakePart(c, part, (ushort)def.Id) != null;
        }
        return false;
    }

    /// <summary>Server: F at a Kit Crate with empty hands: unpack it beside the crate (<see cref="ConstructWorld.Unpack"/>).</summary>
    private string? OpenKit(ConstructWorld world, byte player, Vector3 eye, Construct c, int part)
    {
        var st = world.StoreOf(c, part)!;
        if (st.KindN == 0)
            return $"the {c.DefOf(part).Name} is empty";
        if (Hands[player].Held != ConstructParts.None)
            return "your hands are full (put down what you hold first)";
        var before = st.ItemCount;
        var made = world.Unpack(c, part, eye, player);
        if (made == 0)
            return "no room to unpack: the world is full";
        Done.Add($"player {player}: unpacked {made} of {before} part(s) from the {c.DefOf(part).Name} \"{ConstructKits.NameOf(c.Parts[part])}\" (construct {c.Id})");
        if (st.ItemCount > 0)
            Notices.Add((player, $"{made} unpacked, {st.ItemCount} still in the crate: {SandboxKeys.Use} again"));
        return null;
    }
}
