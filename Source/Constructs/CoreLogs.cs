using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// One core hole's log (underground mining brief K6, Sean 2026-12-02; docs/sandbox/constructs/gathering-and-salvage.md "Core logs"): what a
/// drill rig with a Core Crown passed through on its way down, every <see cref="CoreLogSet.Step"/> metres from the collar: the ore body's
/// material and grade there (0: none), and the rock layer's hardness. The ground is read as it was built (<see cref="ResourceField.OreAt"/>),
/// so a log says what the hole met, not what has been dug since.
/// </summary>
public sealed class CoreLog
{
    public ushort Id;
    public Vector3 Collar, Down;
    public int Count; // samples logged (the hole's depth is Count x Step)
    public byte[] Material = []; // per sample: the ore's material id (RecyclingTable), 0 none
    public byte[] Grade = []; // per sample: the grade x 255
    public byte[] Hard = []; // per sample: the rock layer's factor x 32 (stone below the cover; 0 in the cover)
    public long Stamp; // when it last grew (the oldest is dropped first)
    public int Version; // bumped as it grows (the wire sends it again; the Section view's text is made again)

    public float Depth => Count * CoreLogSet.Step;
    public string Name => $"Core {Id}";

    /// <summary>Sample <paramref name="i"/>'s depth along the hole (its middle).</summary>
    public static float DepthOf(int i) => (i + 0.5f) * CoreLogSet.Step;

    internal void Grow(int count)
    {
        if (count <= Material.Length)
            return;
        var n = Math.Min(CoreLogSet.MaxSamples, Math.Max(count, Material.Length * 2));
        Array.Resize(ref Material, n);
        Array.Resize(ref Grade, n);
        Array.Resize(ref Hard, n);
    }

    /// <summary>Its ore runs: each stretch of one material, from and to (m), and its mean grade. Returns how many fit.</summary>
    public int Runs(Span<(byte Material, float From, float To, float Grade)> into)
    {
        var n = 0;
        for (var i = 0; i < Count && n < into.Length;)
        {
            var m = Material[i];
            if (m == 0)
            {
                i++;
                continue;
            }
            var j = i;
            var sum = 0f;
            while (j < Count && Material[j] == m)
                sum += Grade[j++] / 255f;
            into[n++] = (m, i * CoreLogSet.Step, j * CoreLogSet.Step, sum / (j - i));
            i = j;
        }
        return n;
    }

    /// <summary>The log as a line: "Core 3, 42 m: cover to 6 m, iron ore 18-27 m at 0.62, gold ore 31-32 m at 0.30".</summary>
    public string Describe()
    {
        Span<(byte, float, float, float)> runs = stackalloc (byte, float, float, float)[16];
        var n = Runs(runs);
        var cover = 0;
        while (cover < Count && Hard[cover] == 0 && Material[cover] == 0)
            cover++;
        var sb = new System.Text.StringBuilder($"{Name}, {Depth:0.#} m");
        if (cover > 0)
            sb.Append($": cover to {cover * CoreLogSet.Step:0.#} m");
        if (n == 0)
            sb.Append(cover > 0 ? ", no ore" : ": no ore");
        var tbl = RecyclingTable.Current;
        for (var k = 0; k < n; k++)
        {
            var (m, from, to, g) = runs[k];
            sb.Append(k == 0 && cover == 0 ? ": " : ", ").Append($"{tbl.NameOf(m)} {from:0.#}-{to:0.#} m at {g:0.00}");
        }
        return sb.ToString();
    }
}

/// <summary>
/// The world's core logs (brief K6): made on the server as Core Crown bores go down (<see cref="Note"/>), saved with the world (the CORE
/// section) and sent to every peer (Msg.CoreLogs: a grown log again at most once a second, all of them to a joiner), where the Planner
/// Console's Section view reads them. Logs outlive the rig: a rig that moves on starts a new one. At most <see cref="Max"/>, the one grown
/// longest ago dropped first (with a line in the log).
/// </summary>
public sealed class CoreLogSet
{
    public const int Max = 128;
    public const float Step = 0.5f; // m between samples (a gold vein can be 0.5 m thick)
    public const int MaxSamples = 512; // 256 m of hole: deeper is drilled, not logged
    public const float SameCollar = 0.5f; // m: a bore within this of a log's collar adds to it

    public readonly List<CoreLog> Logs = new(16);
    public ushort NextId = 1;
    public int Version; // bumped on any change (the client's views)
    public readonly List<ushort> Dropped = new(4); // server: ids dropped since the last send
    public int Cleared; // bumped by Clear (the server's sent list starts again)
    private long _stamp;

    public void Clear()
    {
        Logs.Clear();
        Dropped.Clear();
        NextId = 1;
        Version++;
        Cleared++;
    }

    public CoreLog? Get(ushort id)
    {
        foreach (var l in Logs)
            if (l.Id == id)
                return l;
        return null;
    }

    /// <summary>
    /// Server: a Core Crown bore at <paramref name="collar"/> is <paramref name="depth"/> m down. Its log is found (or begun) and the samples
    /// it has passed are read in, a few a step as it bores (all of them at once only for a bore picked up after a load with no log).
    /// </summary>
    public void Note(ResourceField field, Vector3 collar, Vector3 down, float depth)
    {
        CoreLog? log = null;
        foreach (var l in Logs)
            if (Vector3.DistanceSquared(l.Collar, collar) < SameCollar * SameCollar)
            {
                log = l;
                break;
            }
        var want = Math.Min(MaxSamples, (int)(depth / Step));
        if (log == null)
        {
            if (want <= 0)
                return;
            if (Logs.Count >= Max)
                DropOldest();
            log = new CoreLog { Id = NextId, Collar = collar, Down = down };
            NextId = (ushort)(NextId == ushort.MaxValue ? 1 : NextId + 1);
            Logs.Add(log);
        }
        if (want <= log.Count)
            return;
        log.Grow(want);
        var table = DiggingTable.Current;
        var tbl = RecyclingTable.Current;
        for (var i = log.Count; i < want; i++)
        {
            var d = CoreLog.DepthOf(i);
            var at = log.Collar + log.Down * d;
            byte mat = 0, grade = 0;
            if (field.OreAt(at, out var g, out _) is { } ore && g > 0)
                (mat, grade) = (tbl.IdOf(ore.Material), (byte)Math.Clamp((int)MathF.Round(g * 255), 1, 255));
            log.Material[i] = mat;
            log.Grade[i] = grade;
            log.Hard[i] = d > table.StoneDepth ? (byte)Math.Clamp((int)MathF.Round(GroundHardness.Layer(at, table) * 32), 1, 255) : (byte)0;
        }
        log.Count = want;
        log.Stamp = ++_stamp;
        log.Version++;
        Version++;
    }

    private void DropOldest()
    {
        var oldest = 0;
        for (var k = 1; k < Logs.Count; k++)
            if (Logs[k].Stamp < Logs[oldest].Stamp)
                oldest = k;
        var l = Logs[oldest];
        Console.WriteLine($"[corelog] dropped {l.Name} ({l.Depth:0.#} m at {l.Collar.X:0}, {l.Collar.Y:0}, {l.Collar.Z:0}): the world keeps {Max} core logs");
        Dropped.Add(l.Id);
        Logs.RemoveAt(oldest);
        Version++;
    }

    // ---- The wire (Msg.CoreLogs): u8 dropped, u16 each; u8 n, each log as Write

    public static void Write(PacketWriter w, CoreLog l)
    {
        w.U16(l.Id).Vec(l.Collar).Vec(l.Down).U16((ushort)l.Count);
        w.Bytes(l.Material.AsSpan(0, l.Count)).Bytes(l.Grade.AsSpan(0, l.Count)).Bytes(l.Hard.AsSpan(0, l.Count));
    }

    /// <summary>Client: a log as sent (a new one, or one grown). False: it didn't read.</summary>
    public bool Read(ref PacketReader r)
    {
        if (!r.Has(2 + 24 + 2))
            return false;
        var id = r.U16();
        var collar = r.Vec();
        var down = r.Vec();
        int n = r.U16();
        if (n > MaxSamples || !r.Has(n * 3) || !float.IsFinite(collar.X + collar.Y + collar.Z + down.X + down.Y + down.Z))
            return false;
        var log = Get(id);
        if (log == null)
        {
            if (Logs.Count >= Max)
                return false;
            log = new CoreLog { Id = id };
            Logs.Add(log);
        }
        (log.Collar, log.Down) = (collar, down);
        log.Grow(n);
        r.Take(n).CopyTo(log.Material);
        r.Take(n).CopyTo(log.Grade);
        r.Take(n).CopyTo(log.Hard);
        log.Count = n;
        log.Version++;
        Version++;
        return true;
    }

    public void Remove(ushort id)
    {
        for (var k = 0; k < Logs.Count; k++)
            if (Logs[k].Id == id)
            {
                Logs.RemoveAt(k);
                Version++;
                return;
            }
    }

    // ---- The save (the CORE section): u16 next, u16 n, each log as SaveLog

    public byte[] SaveBytes()
    {
        var w = new SaveWriter(1024);
        w.U16(NextId).U16((ushort)Logs.Count);
        foreach (var l in Logs)
        {
            w.U16(l.Id).Vec(l.Collar).Vec(l.Down).U16((ushort)l.Count);
            w.Bytes(l.Material.AsSpan(0, l.Count)).Bytes(l.Grade.AsSpan(0, l.Count)).Bytes(l.Hard.AsSpan(0, l.Count));
        }
        return w.Span.ToArray();
    }

    /// <summary>Reads the CORE section; its material bytes go through the file's own names (<paramref name="names"/>; null: this build's ids).</summary>
    public void Load(byte[] bytes, WorldNamesRead? names = null)
    {
        Clear();
        var r = new SaveReader(bytes);
        if (!r.Has(4))
            return;
        var next = r.U16();
        int n = r.U16();
        for (var k = 0; k < n; k++)
        {
            if (!r.Has(2 + 24 + 2))
            {
                Console.WriteLine($"[worlds] REFUSED core log {k + 1} of {n}: it didn't read");
                break;
            }
            var log = new CoreLog { Id = r.U16(), Collar = r.Vec(), Down = r.Vec() };
            int count = r.U16();
            if (count > MaxSamples || !r.Has(count * 3))
            {
                Console.WriteLine($"[worlds] REFUSED core log {k + 1} of {n}: {count} samples (at most {MaxSamples})");
                break;
            }
            log.Grow(count);
            r.Bytes(count).CopyTo(log.Material, 0);
            if (names != null)
                for (var i = 0; i < count; i++)
                    log.Material[i] = log.Material[i] == 0 || log.Material[i] >= names.Materials.Length ? (byte)0 : names.Material(log.Material[i]); // (a material this build lacks reads 0: no ore)
            r.Bytes(count).CopyTo(log.Grade, 0);
            r.Bytes(count).CopyTo(log.Hard, 0);
            log.Count = count;
            log.Stamp = ++_stamp;
            if (Logs.Count < Max)
                Logs.Add(log);
        }
        NextId = next == 0 ? (ushort)1 : next;
        Version++;
    }
}

/// <summary>The world's core logs (CoreLogs.cs).</summary>
public sealed partial class ConstructWorld
{
    public readonly CoreLogSet CoreLogs = new();
}
