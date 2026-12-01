using System.IO.Compression;

namespace CallOfSlop;

/// <summary>
/// Pit blocks (protocol 538; docs/sandbox/TERRAIN-DIGGING.md "Pit blocks"): a worked-out pit's ops folded into snapshots, so a big pit
/// doesn't fill the ground's log (<see cref="TerrainEdits.MaxOps"/>). Every logged op notes the drawing blocks it can read or change
/// (<see cref="DigBlocks"/>, its footprint padded by a cell). When the ops noted in one block since it was last folded pass <see cref="FoldAt"/>,
/// the ground puts a <see cref="DigKind.PitBlock"/> in the log for that block and for the blocks of the small ops that share it: each holds
/// the block's columns as they stand (<see cref="Writer"/>). Then <see cref="Compact"/> drops what no longer matters: walking back from
/// the end, an op is dropped when every block it reads or changes is set again by a later pit block with no kept op between them that
/// reads it, and a pit block when a later one of its block is (the same rule). What is left replays to the same ground, bit for bit.
/// <para>Every peer that applied the same ops folds at the same moment (the counts are the same), so a live client's log stays the server's.
/// A joiner replays the folded log and folds on its own counts after that: its log may differ from the server's, its ground doesn't. Only the
/// server refuses ops past <see cref="TerrainEdits.MaxOps"/> (Game.Dig); a peer applies what it is sent up to <see cref="HardCap"/>.</para>
/// </summary>
public sealed class PitBlocks
{
    /// <summary>Ops noted in one block since its last fold that fold it.</summary>
    public const int FoldAt = 256;

    /// <summary>Most blocks folded at once (the block that reached <see cref="FoldAt"/> and those of the ops that share it).</summary>
    public const int MaxFold = 25;

    /// <summary>An op that reaches more blocks than this (a big crater's band) doesn't pull its blocks into a fold.</summary>
    public const int MaxOpKeys = 9;

    /// <summary>A peer applies ops it is sent up to this log length (the server stops at <see cref="TerrainEdits.MaxOps"/>; a joiner folds on its own counts).</summary>
    public const int HardCap = TerrainEdits.MaxOps * 2;

    /// <summary>Most bytes a blob's columns inflate to (64 cells x 16 columns x 16 spans is about 140 KB at 1 m cells; room for bigger cells).</summary>
    public const int MaxRaw = 8 << 20;

    /// <summary>The blob's first byte (its layout).</summary>
    public const byte Layout = 1;

    private readonly List<int> _keys = new(); // every log entry's blocks, one after another
    private readonly List<int> _start = new(); // per log entry: where its blocks start in _keys (the next entry's start ends them)
    private readonly Dictionary<int, int> _since = new(); // per block: ops noted since its last fold
    private int _due = -1;

    /// <summary>Folds made, entries dropped and blob bytes made since the ground was last cleared (the bench's numbers).</summary>
    public int Folds, Dropped;

    public long BlobBytes;

    /// <summary>Entries logged since the ground was last cleared (a fold doesn't take any back): what a reader of the log's newest entries counts by.</summary>
    public long Appended { get; private set; }

    /// <summary>An op that reaches more blocks than this isn't counted towards a fold (a big crater's band: its blocks are counted by the small ops there).</summary>
    public const int MaxCountedKeys = 64;

    private bool[] _keep = [];
    private int[] _oldKeys = [], _oldStart = [];
    private readonly HashSet<int> _covered = new();

    public void Clear()
    {
        _keys.Clear();
        _start.Clear();
        _since.Clear();
        _due = -1;
        Folds = Dropped = 0;
        BlobBytes = 0;
        Appended = 0;
    }

    /// <summary>Notes the log's newest entry (an op: <paramref name="count"/> is true) and the blocks it reaches.</summary>
    public void Note(ReadOnlySpan<int> keys, bool count)
    {
        _start.Add(_keys.Count);
        Appended++;
        count &= keys.Length <= MaxCountedKeys;
        foreach (var k in keys)
        {
            _keys.Add(k);
            if (!count)
                continue;
            var n = _since.TryGetValue(k, out var v) ? v + 1 : 1;
            _since[k] = n;
            if (n >= FoldAt && _due < 0)
                _due = k;
        }
    }

    /// <summary>Notes a pit block entry for block <paramref name="key"/>: its count starts again.</summary>
    public void NotePit(int key)
    {
        Span<int> one = [key];
        Note(one, false);
        _since.Remove(key);
        if (_due == key)
            _due = -1;
    }

    /// <summary>A block whose count reached <see cref="FoldAt"/>, taken (false: none).</summary>
    public bool TakeDue(out int key)
    {
        key = _due;
        _due = -1;
        return key >= 0;
    }

    private ReadOnlySpan<int> KeysOf(int entry)
    {
        var a = _start[entry];
        var b = entry + 1 < _start.Count ? _start[entry + 1] : _keys.Count;
        return System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_keys).Slice(a, b - a);
    }

    /// <summary>The blocks to fold with <paramref name="key"/>: it, then the blocks of the small ops in the log that reach it, at most <see cref="MaxFold"/>.</summary>
    public List<int> FoldSet(List<DigOp> log, int key)
    {
        var set = new List<int> { key };
        for (var e = 0; e < log.Count && set.Count < MaxFold; e++)
        {
            if (log[e].Kind == DigKind.PitBlock)
                continue;
            var keys = KeysOf(e);
            if (keys.Length > MaxOpKeys || keys.IndexOf(key) < 0)
                continue;
            foreach (var k in keys)
                if (!set.Contains(k) && set.Count < MaxFold)
                    set.Add(k);
        }
        return set;
    }

    /// <summary>
    /// Drops the log's entries the pit blocks after them make needless (the class's rule), keeping the order of the rest. Returns the
    /// entries dropped.
    /// </summary>
    public int Compact(List<DigOp> log)
    {
        var n = log.Count;
        if (_keep.Length < n)
            _keep = new bool[Math.Max(n, _keep.Length * 2)]; // (kept: a fold on a long log makes no new big arrays)
        var keep = _keep;
        var covered = _covered;
        covered.Clear();
        for (var e = n - 1; e >= 0; e--)
        {
            keep[e] = false;
            var keys = KeysOf(e);
            if (log[e].Kind == DigKind.PitBlock)
            {
                keep[e] = covered.Add(log[e].Key);
                continue;
            }
            var all = true;
            foreach (var k in keys)
                if (!covered.Contains(k))
                {
                    all = false;
                    break;
                }
            if (all && keys.Length > 0)
                continue;
            keep[e] = true;
            foreach (var k in keys)
                covered.Remove(k); // (a kept op reads its blocks as they were: what made them stays)
        }
        var nk = _keys.Count;
        if (_oldKeys.Length < nk)
            _oldKeys = new int[Math.Max(nk, _oldKeys.Length * 2)];
        if (_oldStart.Length < n)
            _oldStart = new int[Math.Max(n, _oldStart.Length * 2)];
        _keys.CopyTo(_oldKeys);
        _start.CopyTo(_oldStart);
        _keys.Clear();
        _start.Clear();
        var w = 0;
        for (var e = 0; e < n; e++)
        {
            if (!keep[e])
                continue;
            log[w++] = log[e];
            _start.Add(_keys.Count);
            var a = _oldStart[e];
            var b = e + 1 < n ? _oldStart[e + 1] : nk;
            for (var q = a; q < b; q++)
                _keys.Add(_oldKeys[q]);
        }
        log.RemoveRange(w, n - w);
        Dropped += n - w;
        return n - w;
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

        /// <summary>One column: its spans (bottom-top pairs, lowest first), its fill's kind (0 none) and where that fill starts.</summary>
        public void Column(ReadOnlySpan<float> spans, byte fillKind, float fillLo)
        {
            _w.Write((byte)(spans.Length / 2));
            _w.Write(fillKind);
            if (fillKind != 0)
                _w.Write(fillLo);
            foreach (var f in spans)
                _w.Write(f);
        }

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

        private Reader(BinaryReader r, int sub, int cells) => (_r, Sub, Cells) = (r, sub, cells);

        public static Reader? Open(byte[]? blob)
        {
            if (blob is not { Length: > 1 } || blob[0] != Layout)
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
                return new Reader(r, r.ReadByte(), r.ReadByte());
            }
            catch (InvalidDataException)
            {
                return null;
            }
        }

        public bool Cell() => _r.ReadByte() != 0;

        /// <summary>One column into <paramref name="spans"/> (room for <see cref="TerrainEdits.MaxSpans"/> spans). Returns its span count (-1: bad).</summary>
        public int Column(Span<float> spans, out byte fillKind, out float fillLo)
        {
            fillLo = 0;
            var n = _r.ReadByte();
            fillKind = _r.ReadByte();
            if (n == 0 || n > TerrainEdits.MaxSpans || fillKind > (byte)GroundKind.COUNT)
                return -1;
            if (fillKind != 0)
                fillLo = _r.ReadSingle();
            for (var q = 0; q < n * 2; q++)
                spans[q] = _r.ReadSingle();
            return n;
        }
    }
}
