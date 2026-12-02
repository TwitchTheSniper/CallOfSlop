using System.Collections.Concurrent;

namespace CallOfSlop;

/// <summary>
/// Dug ground seen from afar: level-0 pages cut dug cells out and draw their blocks (PlanetRendererDug.cs), but past them
/// the coarser pages were made from the ground as built, so a pit or a crater vanished a few hundred metres off. Here the
/// main thread keeps each dug drawing block's cell tops (<see cref="PlanetEdits.CellTop"/>: a column's highest top, so caves
/// don't show) where the page worker can read them, and <see cref="MakePage"/> lowers (or raises) a coarse page's vertices
/// to the mean of the tops under them and shades them towards dirt. A change marks the coarse pages over it, which are made
/// again a few a frame; the old page is drawn until the new one is in. Near the camera nothing changes.
/// </summary>
public sealed unsafe partial class PlanetRenderer
{
    /// <summary>--no-far-dug: coarse pages as built over dug ground (a before picture, a cost check).</summary>
    public static bool FarDugOff;

    /// <summary>The time (ms) a frame may spend reading changed blocks' tops for the far pages; the rest wait.</summary>
    public const double FarDugMs = 1.0;

    /// <summary>Coarse pages asked to be made again a frame (and only while the worker's queue is half empty).</summary>
    private const int FarRemakesPerFrame = 2;

    /// <summary>Most cells a coarse vertex samples along each side of its footprint.</summary>
    private const int FarSamples = 4;

    private const int FarBlock = DigBlocks.Cells;

    /// <summary>The dug ground the page worker reads. Only the main thread writes it: a block's tops in place, then <see cref="Serial"/>.</summary>
    private sealed class FarDug
    {
        /// <summary>Drawing block key to its cells' tops (row by row; NaN: untouched).</summary>
        public readonly ConcurrentDictionary<int, float[]> Blocks = new();

        /// <summary>Coarse page keys (level 1 up) with dug ground under them or their apron: the rest are made as before.</summary>
        public readonly ConcurrentDictionary<long, byte> Pages = new();

        /// <summary>Bumped after every write; a page made reads it first, so one made from half-written tops is made again.</summary>
        public int Serial;

        public int BlocksPerSide;
    }

    private readonly Dictionary<int, int> _farSeen = new();
    private readonly Dictionary<long, int> _farStale = new(); // coarse page key: the serial it must be made from (or later)
    private readonly List<long> _farDrop = new();
    private int _farVersion = -1, _farGeneration = -1;
    private bool _farLeft;

    [ThreadStatic]
    private static float[]? t_farShare; // per worker: each apron vertex's share of dug samples

    /// <summary>Coarse pages waiting to be made again over changed dug ground (the self-test, the perf window).</summary>
    public int FarStale => _farStale.Count;

    private void ResetFar()
    {
        _farSeen.Clear();
        _farStale.Clear();
        _farVersion = -1;
        _farGeneration = -1;
        _farLeft = false;
    }

    /// <summary>Each frame, before the pages are picked: the tops of blocks whose ground changed, for a bounded time.</summary>
    private void UpdateFar(Source src)
    {
        if (FarDugOff || src.Planet.EditsIfMade is not { } e)
            return;
        var far = src.Far;
        far.BlocksPerSide = e.BlocksPerSide;
        if (e.Generation != _farGeneration)
        {
            // The ground went back: every page made over dug ground is made again (rare: a list is fine here).
            _farGeneration = e.Generation;
            _farVersion = -1;
            _farSeen.Clear();
            far.Blocks.Clear();
            var serial = Interlocked.Increment(ref far.Serial);
            foreach (var k in far.Pages.Keys)
                MarkFar(k, serial);
            far.Pages.Clear();
        }
        if (e.Version == _farVersion && !_farLeft)
            return;
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var done = 0;
        _farLeft = false;
        var keys = e.Blocks.Keys;
        for (var k = 0; k < keys.Count; k++)
        {
            var key = keys[k];
            var v = e.Blocks.Version(key);
            if (_farSeen.TryGetValue(key, out var seen) && seen == v)
                continue;
            if (done > 0 && System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds >= FarDugMs)
            {
                _farLeft = true;
                break;
            }
            RefreshFarBlock(src.Planet, e, far, key);
            _farSeen[key] = v;
            done++;
        }
        _farVersion = e.Version;
    }

    private void RefreshFarBlock(Planetoid pl, PlanetEdits e, FarDug far, int key)
    {
        e.BlockOf(key, out var face, out var i0, out var j0);
        var n = pl.N;
        var fresh = !far.Blocks.TryGetValue(key, out var tops);
        tops ??= new float[FarBlock * FarBlock]; // (once a block: rewritten in place after)
        var any = false;
        for (var b = 0; b < FarBlock; b++)
        for (var a = 0; a < FarBlock; a++)
        {
            int i = i0 + a, j = j0 + b;
            var t = i < n && j < n ? e.CellTop(face, i, j) : float.NaN;
            tops[b * FarBlock + a] = t;
            any |= !float.IsNaN(t);
        }
        if (fresh)
            far.Blocks[key] = tops;
        if (!any && fresh)
            return; // (nothing dug, nothing drawn from it before)
        var serial = Interlocked.Increment(ref far.Serial);
        // The coarse pages whose vertices (or apron) sample these cells: a vertex reaches half its spacing, the apron one more.
        for (var l = 1; l < _levels; l++)
        {
            var s = 1 << l;
            var w = PageCells << l;
            var per = Math.Max(1, n / w);
            int x0 = Math.Max(0, (i0 - 2 * s) / w), x1 = Math.Min(per - 1, (i0 + FarBlock + 2 * s) / w);
            int z0 = Math.Max(0, (j0 - 2 * s) / w), z1 = Math.Min(per - 1, (j0 + FarBlock + 2 * s) / w);
            for (var nz = z0; nz <= z1; nz++)
            for (var nx = x0; nx <= x1; nx++)
            {
                var pk = KeyOf(face, l, nx, nz);
                if (any)
                    far.Pages.TryAdd(pk, 0);
                MarkFar(pk, serial);
            }
        }
    }

    /// <summary>A coarse page held or on its way is made again from at least <paramref name="serial"/>.</summary>
    private void MarkFar(long key, int serial)
    {
        if (_pageOf.ContainsKey(key) || _pending.Contains(key))
            _farStale[key] = serial;
    }

    /// <summary>After the pages are picked: a few stale coarse pages asked for again (the old one is drawn meanwhile).</summary>
    private void AskFarRemakes(Source src)
    {
        if (_farStale.Count == 0)
            return;
        var asked = 0;
        foreach (var (key, _) in _farStale)
        {
            var held = _pageOf.ContainsKey(key);
            var pending = _pending.Contains(key);
            if (!held && !pending)
            {
                _farDrop.Add(key); // (dropped: when it's wanted again it is made from the tops as they are then)
                continue;
            }
            if (pending || asked >= FarRemakesPerFrame || _pending.Count >= MaxPending / 2)
                continue;
            var face = (int)(key >> 56);
            var level = (int)((key >> 48) & 0xFF);
            int nx = (int)(key & 0xFFFFFF), nz = (int)((key >> 24) & 0xFFFFFF);
            Ask(src, key, face, level, nx, nz);
            asked++;
        }
        foreach (var k in _farDrop)
            _farStale.Remove(k);
        _farDrop.Clear();
    }

    /// <summary>A page came in: no longer stale if it was made from tops at least as new as its mark.</summary>
    private void TookFar(Result r)
    {
        if (_farStale.TryGetValue(r.Key, out var want) && r.FarSerial - want >= 0)
            _farStale.Remove(r.Key);
    }

    /// <summary>
    /// On the worker, in <see cref="MakePage"/>: a coarse page's apron heights (<paramref name="wh"/>) moved to the mean of the
    /// dug tops (and the ground as built where untouched) over each vertex's footprint. Returns each vertex's share of dug
    /// samples (null: nothing dug under the page).
    /// </summary>
    private static float[]? FarHeights(Request r, double[] wh, int i0, int j0, int s)
    {
        var far = r.Src.Far;
        if (r.Level == 0 || far.Pages.IsEmpty || !far.Pages.ContainsKey(r.Key))
            return null;
        var share = t_farShare ??= new float[Apron * Apron];
        var n = r.Src.Planet.N;
        var bps = far.BlocksPerSide;
        var m = Math.Min(s, FarSamples);
        var lastKey = -1;
        float[]? last = null;
        var found = false;
        for (var jj = 0; jj < Apron; jj++)
        for (var ii = 0; ii < Apron; ii++)
        {
            var k = jj * Apron + ii;
            share[k] = 0;
            int ci0 = i0 + (ii - 1) * s - s / 2, cj0 = j0 + (jj - 1) * s - s / 2;
            double sum = 0;
            var dug = 0;
            for (var b = 0; b < m; b++)
            for (var a = 0; a < m; a++)
            {
                int ci = ci0 + (a * s + s / 2) / m, cj = cj0 + (b * s + s / 2) / m;
                if ((uint)ci >= (uint)n || (uint)cj >= (uint)n)
                    continue; // (over the face's edge: the ground as built)
                var bk = (r.Face * bps + cj / FarBlock) * bps + ci / FarBlock;
                if (bk != lastKey)
                {
                    lastKey = bk;
                    far.Blocks.TryGetValue(bk, out last);
                }
                if (last == null)
                    continue;
                var t = last[(cj % FarBlock) * FarBlock + ci % FarBlock];
                if (float.IsNaN(t))
                    continue;
                sum += t;
                dug++;
            }
            if (dug == 0)
                continue;
            var all = m * m;
            wh[k] = (sum + (all - dug) * wh[k]) / all;
            share[k] = dug / (float)all;
            found = true;
        }
        return found ? share : null;
    }
}
