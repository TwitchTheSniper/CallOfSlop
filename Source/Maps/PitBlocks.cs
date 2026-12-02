using System.IO.Compression;

namespace CallOfSlop;

/// <summary>
/// Pit blocks (protocol 538; docs/sandbox/TERRAIN-DIGGING.md "Pit blocks" and "A long-lived world"): dug ground kept as state by drawing block
/// (<see cref="DigBlocks"/>), so a world dug for weeks never fills a log. A pit block's blob holds one block's columns as they stand
/// (<see cref="Writer"/>). A world save writes a pit block for every dug block and no ops; a joiner is sent the same, nearest first, and then the
/// live ops (Game.WriteTerrainDigState). The log of ops is no longer what joiners or saves replay: it keeps only the recent ops
/// (<see cref="LogWindow"/>), so nothing stops when it grows.
/// <para>The server keeps each block's blob ready: <see cref="Upkeep"/> writes again, a few a tick and under <see cref="UpkeepMs"/>, the blocks whose
/// change count moved and has then stood still for <see cref="SettleTicks"/> (a block being dug now isn't written every tick), so a save or a
/// join writes only the blocks changed in the last moments.</para>
/// </summary>
public sealed class PitBlocks
{
    /// <summary>The ops the log keeps (it holds up to twice this, then drops the oldest half). Nothing replays them: a count for checks and the perf window.</summary>
    public const int LogWindow = 8192;

    /// <summary>Most of a server tick <see cref="Upkeep"/> spends writing blobs (always at least one when one is due).</summary>
    public const double UpkeepMs = 0.5;

    /// <summary>Ticks a block's change count stands still before <see cref="Upkeep"/> writes it (2 s: a block worked now waits for a save or a join).</summary>
    public const int SettleTicks = 120;

    /// <summary>Blocks <see cref="Upkeep"/> looks at a tick (round the list of blocks that have held dug ground).</summary>
    public const int ScanPerTick = 256;

    /// <summary>Most bytes a blob's columns inflate to (64 cells x 16 columns x 16 spans is about 140 KB at 1 m cells; room for bigger cells).</summary>
    public const int MaxRaw = 8 << 20;

    /// <summary>
    /// The blob's first byte (its layout): 3 keeps a column's fills as bands by kind (<see cref="FillBands"/>); 2 marked a column still as built
    /// with one byte (<see cref="Writer.AsBuilt"/>) and kept one fill a column; 1 (protocol 538) had no as-built byte. All three are read.
    /// </summary>
    public const byte Layout = 3;

    // Per block: the change count its blob was written at (Fresh), the blob (null: no dug cell there), and the count last seen and when.
    private struct Held
    {
        public bool Fresh;
        public int Version, Seen;
        public long SeenAt;
        public byte[]? Blob;
    }

    private readonly Dictionary<int, Held> _held = new();
    private int _cursor;
    private long _tick;

    /// <summary>Ops logged since the ground was last cleared (the log keeps only the recent ones: <see cref="LogWindow"/>).</summary>
    public long Applied { get; private set; }

    /// <summary>Blobs written and their bytes since the ground was last cleared (the bench's numbers).</summary>
    public int Written;

    public long BlobBytes;

    public void Clear()
    {
        _held.Clear();
        _cursor = 0;
        Applied = 0;
        Written = 0;
        BlobBytes = 0;
    }

    /// <summary>Logs an op that changed the ground: the newest at the end, the oldest half dropped past twice <see cref="LogWindow"/>.</summary>
    public void Log(List<DigOp> log, in DigOp op)
    {
        log.Add(op);
        Applied++;
        if (log.Count >= 2 * LogWindow)
            log.RemoveRange(0, log.Count - LogWindow);
    }

    /// <summary>A pit block applied (a load, a join): its blob is block <paramref name="key"/>'s state at change count <paramref name="version"/>.</summary>
    public void Took(int key, int version, byte[]? blob)
    {
        ref var h = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_held, key, out _);
        (h.Fresh, h.Version, h.Seen, h.Blob) = (true, version, version, blob);
    }

    /// <summary>
    /// A pit block beside block <paramref name="key"/> was applied: its drawing count moved from <paramref name="before"/> to <paramref name="after"/>
    /// but its columns didn't (a pit block sets only its own cells), so a blob kept for it stays good.
    /// </summary>
    public void Keep(int key, int before, int after)
    {
        ref var h = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrNullRef(_held, key);
        if (!System.Runtime.CompilerServices.Unsafe.IsNullRef(ref h) && h.Fresh && h.Version == before)
            (h.Version, h.Seen) = (after, after);
    }

    private byte[]? Fresh(DigBlocks blocks, int key, Func<int, byte[]?> write)
    {
        ref var h = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_held, key, out _);
        var v = blocks.Version(key);
        if (!h.Fresh || h.Version != v)
            Write(ref h, key, v, write);
        return h.Blob;
    }

    private void Write(ref Held h, int key, int version, Func<int, byte[]?> write)
    {
        h.Blob = write(key);
        (h.Fresh, h.Version, h.Seen) = (true, version, version);
        Written++;
        BlobBytes += h.Blob?.Length ?? 0;
    }

    /// <summary>
    /// The server's tick: looks at <see cref="ScanPerTick"/> blocks round the list and writes those changed and since settled, until
    /// <see cref="UpkeepMs"/> is spent. Returns the blobs written. Allocates only the blobs it writes.
    /// </summary>
    public int Upkeep(DigBlocks blocks, Func<int, byte[]?> write)
    {
        _tick++;
        var keys = blocks.Keys;
        if (keys.Count == 0)
            return 0;
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var budget = (long)(UpkeepMs * System.Diagnostics.Stopwatch.Frequency / 1000);
        var wrote = 0;
        for (var n = Math.Min(ScanPerTick, keys.Count); n > 0; n--)
        {
            if (_cursor >= keys.Count)
                _cursor = 0;
            var key = keys[_cursor++];
            var v = blocks.Version(key);
            ref var h = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_held, key, out _);
            if (h.Fresh && h.Version == v)
                continue;
            if (h.Seen != v)
            {
                (h.Seen, h.SeenAt) = (v, _tick);
                continue;
            }
            if (_tick - h.SeenAt < SettleTicks)
                continue;
            Write(ref h, key, v, write);
            wrote++;
            if (System.Diagnostics.Stopwatch.GetTimestamp() - t0 > budget)
                break;
        }
        return wrote;
    }

    /// <summary>
    /// The ground as state: a pit block for every block that holds dug ground (written now if its blob is stale), into <paramref name="into"/>,
    /// nearest <paramref name="near"/> first by <paramref name="centre"/>. What a save writes and a joiner is sent.
    /// </summary>
    public void State(DigBlocks blocks, Func<int, byte[]?> write, Func<int, System.Numerics.Vector3> centre, System.Numerics.Vector3 near, List<DigOp> into)
    {
        into.Clear();
        foreach (var key in blocks.Keys)
            if (Fresh(blocks, key, write) is { } blob)
                into.Add(new DigOp(DigKind.PitBlock, centre(key), 1, Key: key, Blob: blob));
        into.Sort((a, b) => System.Numerics.Vector3.DistanceSquared(a.At, near).CompareTo(System.Numerics.Vector3.DistanceSquared(b.At, near)));
    }

    /// <summary>Writes a block's blob: <see cref="Layout"/>, then the deflated columns (<see cref="Writer.Done"/>).</summary>
    public sealed class Writer
    {
        private readonly MemoryStream _raw = new();
        private readonly BinaryWriter _w;

        public Writer(int sub, int cells)
        {
            _w = new BinaryWriter(_raw);
            _w.Write((byte)sub);
            _w.Write((byte)cells);
        }

        /// <summary>A cell of the block: is it dug (then its columns follow)?</summary>
        public void Cell(bool dug) => _w.Write((byte)(dug ? 1 : 0));

        /// <summary>One column: its spans (bottom-top pairs, lowest first), then its fill bands (a count, then bottom, top and a kind byte each).</summary>
        public void Column(ReadOnlySpan<float> spans, ReadOnlySpan<float> bands)
        {
            _w.Write((byte)(spans.Length / 2));
            _w.Write((byte)(bands.Length / FillBands.Stride));
            for (var k = 0; k < bands.Length; k += FillBands.Stride)
            {
                _w.Write(bands[k]);
                _w.Write(bands[k + 1]);
                _w.Write((byte)bands[k + 2]);
            }
            foreach (var f in spans)
                _w.Write(f);
        }

        /// <summary>One column still as built (the map's own ground, no fill): one byte, the reader makes it as <c>Touch</c> does (layout 2).</summary>
        public void AsBuilt() => _w.Write((byte)0);

        public byte[] Done()
        {
            _w.Flush();
            var o = new MemoryStream();
            o.WriteByte(Layout);
            using (var z = new DeflateStream(o, CompressionLevel.Fastest, true))
                z.Write(_raw.GetBuffer(), 0, (int)_raw.Length);
            return o.ToArray();
        }
    }

    /// <summary>Reads a block's blob (false: not one this build reads, or cut short).</summary>
    public sealed class Reader
    {
        private readonly BinaryReader _r;

        public readonly int Sub, Cells;

        private readonly byte _layout;

        private Reader(BinaryReader r, int sub, int cells, byte layout) => (_r, Sub, Cells, _layout) = (r, sub, cells, layout);

        public static Reader? Open(byte[]? blob)
        {
            if (blob is not { Length: > 1 } || blob[0] is not (1 or 2 or Layout))
                return null;
            try
            {
                var raw = new MemoryStream();
                using (var z = new DeflateStream(new MemoryStream(blob, 1, blob.Length - 1), CompressionMode.Decompress))
                {
                    var buf = new byte[16384];
                    int got;
                    while ((got = z.Read(buf, 0, buf.Length)) > 0)
                    {
                        raw.Write(buf, 0, got);
                        if (raw.Length > MaxRaw)
                            return null; // (no block's columns are this big: a bad blob isn't inflated without end)
                    }
                }
                raw.Position = 0;
                var r = new BinaryReader(raw);
                return new Reader(r, r.ReadByte(), r.ReadByte(), blob[0]);
            }
            catch (InvalidDataException)
            {
                return null;
            }
        }

        public bool Cell() => _r.ReadByte() != 0;

        /// <summary>
        /// One column into <paramref name="spans"/> (room for <see cref="TerrainEdits.MaxSpans"/> spans) and its fill bands into <paramref name="bands"/>
        /// (room for <see cref="FillBands.Max"/>; <paramref name="bandFloats"/> the floats read). Returns its span count (0: as built, nothing read;
        /// -1: bad). An older layout's one fill comes back as one band from where it started to the column's top.
        /// </summary>
        public int Column(Span<float> spans, Span<float> bands, out int bandFloats)
        {
            bandFloats = 0;
            var n = _r.ReadByte();
            if (n == 0 && _layout >= 2)
                return 0;
            if (_layout < 3)
            {
                var fillKind = _r.ReadByte();
                if (n == 0 || n > TerrainEdits.MaxSpans || fillKind > (byte)GroundKind.COUNT)
                    return -1;
                var fillLo = fillKind != 0 ? _r.ReadSingle() : 0;
                for (var q = 0; q < n * 2; q++)
                    spans[q] = _r.ReadSingle();
                bandFloats = FillBands.FromOldLayout(fillKind, fillLo, spans[..(n * 2)], bands);
                return n;
            }
            var nb = _r.ReadByte();
            if (n > TerrainEdits.MaxSpans || nb > FillBands.Max)
                return -1;
            for (var k = 0; k < nb; k++)
            {
                bands[k * FillBands.Stride] = _r.ReadSingle();
                bands[k * FillBands.Stride + 1] = _r.ReadSingle();
                var kind = _r.ReadByte();
                if (kind >= (byte)GroundKind.COUNT)
                    return -1;
                bands[k * FillBands.Stride + 2] = kind;
            }
            bandFloats = nb * FillBands.Stride;
            for (var q = 0; q < n * 2; q++)
                spans[q] = _r.ReadSingle();
            return n;
        }
    }
}
