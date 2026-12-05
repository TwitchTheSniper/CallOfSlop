namespace CallOfSlop;

/// <summary>
/// Water in dug ground (terrain deformation brief H, 2026-12-02: a pit dug below a sea's or a lake's level and open to it
/// floods). Water as built is the sea's flat top (<see cref="Planetoid.WaterDepth(System.Numerics.Vector3)"/>); in dug
/// cells the columns are the ground, so which of them hold water is worked out here: a <b>flood</b> from the columns that
/// meet a wet sea (their own ground as built is its water, or the untouched ground beside them is) through every dug
/// column whose highest top lies under the sea's level. A flooded column holds water from its highest top to that level;
/// filled ground over the level is dry, and so is a pit no lower column joins to the water. Rivers keep the ground as built.
/// <para>
/// Worked out a slice at a time (<see cref="FloodStep"/>, a bounded number of columns a call) after the ground changes:
/// the answer in use stays the last finished one until the next is done, so it lags a dig by a few ticks. Every peer
/// works out its own from its own columns (nothing on the wire): the server's answers the zombies, a client's draws the
/// water (PlanetRendererFlood.cs). Caves and tunnels under a top don't fill (later: canals, dams, pumps).
/// </para>
/// </summary>
public sealed partial class PlanetEdits
{
    /// <summary>Columns a <see cref="FloodStep"/> may visit by default (scanning the shore's columns and spreading the water).</summary>
    public const int FloodBudget = 6_000;

    /// <summary>Time a <see cref="FloodStep"/> may spend sorting newly dug cells into near water and not (ms; always one cell): a cell near a sea asks the seas and the ground as built for each column.</summary>
    private const double CellBudgetMs = 0.25;

    /// <summary>How far off a sea's level a column's top may be and still be its water's (m): as <see cref="Planetoid"/>'s own tolerance.</summary>
    private const float FloodTolerance = 0.06f;

    // Per column (sized with the columns): the level of the sea its own ground as built is the water of (NaN: none), and
    // the level of one beside it, in another cell, whose ground as built is (NaN: none) with which of the four (bits).
    private float[] _wSrc = [], _wEdge = [];
    private byte[] _wEdgeDirs = [];

    // Two buffers: the published flood (read) and the one being worked out. A column is flooded in one when its stamp
    // there is that buffer's stamp; its level is then the water's top.
    private int[] _fMarkA = [], _fMarkB = [];
    private float[] _fLvlA = [], _fLvlB = [];
    private bool _pubIsA = true;
    private int _pubStamp, _workStamp;
    private List<int> _floodedPub = new(), _floodedWork = new();

    private readonly List<int> _wetCols = new(); // (columns of cells near a wet sea that meet its water: the flood's sources)
    private int _cellsSeen, _seenGeneration = -1;
    private int[] _queue = new int[256];
    private int _qHead, _qTail;
    private int _passFor = -1, _passWet, _scan;
    private int _passCols, _pubCols; // (columns sorted when the pass in work, and the one in use, started: later ones it doesn't speak for)
    private bool _passOn;

    /// <summary>Bumped each time a newly worked-out flood is put in use (the drawing remakes its water then).</summary>
    public int FloodVersion { get; private set; }

    /// <summary>Has any dug cell met a wet sea's water (the flood has anything to do; <see cref="Planetoid.WaterDepth(System.Numerics.Vector3)"/> asks the columns only then)?</summary>
    public bool Wet => _wetCols.Count > 0;

    /// <summary>The columns flooded now (indices for <see cref="FloodColumn"/>), as last worked out.</summary>
    public IReadOnlyList<int> Flooded => _floodedPub;

    /// <summary>Is the flood worked out for the ground as it is now?</summary>
    public bool FloodSettled => !_passOn && _passFor == Version && _passWet == _wetCols.Count && _cellsSeen == _touchedCells.Count;

    /// <summary>
    /// The water a column holds, by its index in <see cref="Flooded"/>'s list: its face and indices, the water's top and the
    /// column's highest top (altitudes). False when it is no longer flooded.
    /// </summary>
    public bool FloodColumn(int c, out int face, out int ci, out int cj, out float level, out float top)
    {
        ColumnOf(c, out face, out ci, out cj);
        top = c < _count.Length && _count[c] > 0 ? _spans[c][_count[c] * 2 - 1] : float.NegativeInfinity;
        return Flood(c, out level);
    }

    /// <summary>
    /// The water in dug ground at unit direction (x, y, z): false where the column there is untouched, or touched but neither
    /// flooded nor a sea's water as built (the caller answers from the ground as built: rivers, land). True otherwise, with
    /// <paramref name="level"/> the water's top and <paramref name="top"/> the column's highest top (NaN level: dry, such as
    /// filled ground over the sea or a pit no water reaches).
    /// </summary>
    public bool DugWater(double x, double y, double z, out float level, out float top, out bool sea)
    {
        level = float.NaN;
        top = 0;
        sea = false;
        ColumnAt(x, y, z, out var f, out var ci, out var cj);
        var c = Col(f, ci, cj);
        if (c < 0 || c >= _pubCols || Generation != _seenGeneration)
            return false; // (untouched, or dug since the flood in use was worked out, or a new match's ground not yet sorted: the ground as built answers)
        top = _count[c] > 0 ? _spans[c][_count[c] * 2 - 1] : float.NegativeInfinity;
        sea = c < _wSrc.Length && !float.IsNaN(_wSrc[c]);
        if (Flood(c, out level))
            return true;
        level = float.NaN;
        return sea;
    }

    /// <summary>
    /// A hash of the flooded columns within the cap of unit direction (x, y, z) whose cosine is over <paramref name="cos"/>
    /// (with their levels and depths in half metres, up to 2 m), 0 for none: a crowd window or a zombie field laid over
    /// them is stale when it changes. Digging on in water already past 2 m deep leaves it as it was. Cells wholly outside
    /// the cap are skipped by their centres, so the cost is the touched cells' count plus the columns of those in reach.
    /// </summary>
    public ulong FloodHashWithin(double x, double y, double z, double cos)
    {
        if (_pubStamp == 0 || _floodedPub.Count == 0)
            return 0;
        ulong h = 0;
        var capAngle = Math.Acos(Math.Clamp(cos, -1, 1));
        var n = Sub * Sub;
        var cells = Math.Min(_touchedCells.Count, _pubCols / n);
        for (var t = 0; t < cells; t++)
        {
            var k = _touchedCells[t];
            var face = k / (_n * _n);
            var rest = k - face * _n * _n;
            int i = rest % _n, j = rest / _n;
            _p.DirOf(face, i + 0.5, j + 0.5, out var cx, out var cy, out var cz);
            _p.DirOf(face, i, j, out var ox, out var oy, out var oz);
            var cellAngle = Math.Acos(Math.Clamp(cx * ox + cy * oy + cz * oz, -1, 1)) * 1.5; // (a margin: corners differ a little)
            if (Math.Acos(Math.Clamp(cx * x + cy * y + cz * z, -1, 1)) > capAngle + cellAngle)
                continue;
            for (var o = 0; o < n; o++)
            {
                var c = t * n + o;
                if (!Flood(c, out var level))
                    continue;
                _p.DirOf(face, i + (o % Sub + 0.5) / Sub, j + (o / Sub + 0.5) / Sub, out var dx, out var dy, out var dz);
                if (dx * x + dy * y + dz * z <= cos)
                    continue;
                var top = _count[c] > 0 ? _spans[c][_count[c] * 2 - 1] : 0f;
                var depth = (uint)Math.Clamp((int)MathF.Floor((level - top) * 2), -1, 4) + 1; // (0 dry over the level ... 5 past 2 m)
                var v = (ulong)(uint)c * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)BitConverter.SingleToInt32Bits(level) << 17 ^ depth;
                h += v * 0xBF58476D1CE4E5B9UL | 1; // (order free)
            }
        }
        return h;
    }

    /// <summary>
    /// The water's depth in flooded column <paramref name="c"/> (for its look): over its highest top, and in a column of
    /// the sea's own (its top as built is the water's) at least the sea's depth there.
    /// </summary>
    public float FloodDepth(int c, float level, float top)
    {
        var depth = MathF.Max(level - top, 0);
        if (c >= _wSrc.Length || float.IsNaN(_wSrc[c]))
            return depth;
        ColumnOf(c, out var f, out var ci, out var cj);
        ColDir(f, ci, cj, out var x, out var y, out var z);
        return MathF.Max(depth, _p.WaterDepthBuilt(x, y, z, _orig[c], ulong.MaxValue, ulong.MaxValue));
    }

    private bool Flood(int c, out float level)
    {
        var mark = _pubIsA ? _fMarkA : _fMarkB;
        var lvl = _pubIsA ? _fLvlA : _fLvlB;
        if (_pubStamp != 0 && (uint)c < (uint)mark.Length && (uint)c < (uint)lvl.Length && mark[c] == _pubStamp)
        {
            level = lvl[c];
            return true;
        }
        level = float.NaN;
        return false;
    }

    /// <summary>A column's face and indices, from its storage index (cell k's columns are k x Sub x Sub on: <see cref="Touch"/>).</summary>
    private void ColumnOf(int c, out int face, out int ci, out int cj)
    {
        var n = Sub * Sub;
        var k = _touchedCells[c / n];
        face = k / (_n * _n);
        var rest = k - face * _n * _n;
        var o = c % n;
        ci = rest % _n * Sub + o % Sub;
        cj = rest / _n * Sub + o / Sub;
    }

    /// <summary>
    /// The flood's next slice: sort newly dug cells into near water or not, then (when the ground changed) scan the sources
    /// and spread the water, at most <paramref name="budget"/> columns. Allocation-free once its lists are grown.
    /// </summary>
    public void FloodStep(int budget = FloodBudget)
    {
        if (!_p.HasSeasCached)
            return;
        if (Generation != _seenGeneration || _cellsSeen > _touchedCells.Count)
            ForgetFlood();
        GrowFlood();
        // Newly dug cells: near a wet sea or not, and their columns' water as built.
        if (_cellsSeen < _touchedCells.Count)
        {
            var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            do
                SortCell(_cellsSeen++);
            while (_cellsSeen < _touchedCells.Count && System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds < CellBudgetMs);
        }
        if (!_passOn)
        {
            // (a pass starts once every dug cell is sorted, when the ground or the shore's columns changed since the last)
            if (_cellsSeen < _touchedCells.Count || _passFor == Version && _passWet == _wetCols.Count)
                return;
            if (_wetCols.Count == 0 && _pubStamp == 0)
            {
                _passFor = Version;
                _passWet = 0;
                return;
            }
            _passOn = true;
            _passFor = Version;
            _passWet = _wetCols.Count;
            _passCols = _cellsSeen * Sub * Sub;
            _workStamp = Math.Max(_pubStamp, _workStamp) + 1;
            _floodedWork.Clear();
            _scan = 0;
            _qHead = _qTail = 0;
        }
        var mark = _pubIsA ? _fMarkB : _fMarkA;
        var lvl = _pubIsA ? _fLvlB : _fLvlA;
        // Sources: a shore column at or under its water's level.
        while (_scan < _wetCols.Count && budget > 0)
        {
            budget--;
            var c = _wetCols[_scan++];
            if (mark[c] == _workStamp || _count[c] == 0)
                continue;
            var top = _spans[c][_count[c] * 2 - 1];
            var level = float.NaN;
            if (!float.IsNaN(_wSrc[c]) && top <= _wSrc[c] + FloodTolerance)
                level = _wSrc[c];
            else if (!float.IsNaN(_wEdge[c]) && top < _wEdge[c] && EdgeStillWater(c))
                level = _wEdge[c];
            if (float.IsNaN(level))
                continue;
            mark[c] = _workStamp;
            lvl[c] = level;
            Push(c);
        }
        // The water spreads through dug columns whose highest top is under its level (four ways, over cells and faces).
        while (_qHead < _qTail && budget > 0)
        {
            budget--;
            var c = _queue[_qHead++];
            var level = lvl[c];
            _floodedWork.Add(c);
            ColumnOf(c, out var f, out var ci, out var cj);
            for (var d = 0; d < 4; d++)
            {
                var nc = Beside(f, ci, cj, d);
                if (nc < 0 || mark[nc] == _workStamp || _count[nc] == 0)
                    continue;
                if (_spans[nc][_count[nc] * 2 - 1] > level + FloodTolerance)
                    continue;
                mark[nc] = _workStamp;
                lvl[nc] = level;
                Push(nc);
            }
        }
        if (_scan < _wetCols.Count || _qHead < _qTail)
            return;
        // Done: put it in use.
        _pubIsA = !_pubIsA;
        _pubStamp = _workStamp;
        _pubCols = _passCols;
        (_floodedPub, _floodedWork) = (_floodedWork, _floodedPub);
        _passOn = false;
        FloodVersion++;
    }

    private void Push(int c)
    {
        if (_qTail == _queue.Length) // (a column is queued once a pass, and the queue is a column long: only if the columns grew mid-pass)
            Array.Resize(ref _queue, _queue.Length * 2);
        _queue[_qTail++] = c;
    }

    /// <summary>The dug column beside (face, ci, cj) one way (0: -i, 1: +i, 2: -j, 3: +j), over a face's seam too; -1 when untouched.</summary>
    private int Beside(int f, int ci, int cj, int d)
    {
        int ni = ci + (d == 0 ? -1 : d == 1 ? 1 : 0), nj = cj + (d == 2 ? -1 : d == 3 ? 1 : 0);
        if ((uint)ni < (uint)Cols && (uint)nj < (uint)Cols)
            return Col(f, ni, nj);
        BesideDir(f, ci, cj, d, out var x, out var y, out var z);
        ColumnAt(x, y, z, out var nf, out var nci, out var ncj);
        return Col(nf, nci, ncj);
    }

    /// <summary>The middle direction of the column beside (face, ci, cj) one way (off the face: carried on over its plane, then its own face's).</summary>
    private void BesideDir(int f, int ci, int cj, int d, out double x, out double y, out double z)
    {
        double fi = (ci + 0.5 + (d == 0 ? -1 : d == 1 ? 1 : 0)) / Sub, fj = (cj + 0.5 + (d == 2 ? -1 : d == 3 ? 1 : 0)) / Sub;
        _p.DirOf(f, fi, fj, out x, out y, out z);
    }

    /// <summary>Is a ground-as-built water column beside <paramref name="c"/> (in another cell) still untouched, so still the sea's water?</summary>
    private bool EdgeStillWater(int c)
    {
        ColumnOf(c, out var f, out var ci, out var cj);
        var dirs = _wEdgeDirs[c];
        for (var d = 0; d < 4; d++)
            if ((dirs & (1 << d)) != 0 && Beside(f, ci, cj, d) < 0)
                return true;
        return false;
    }

    /// <summary>Touched cell k: near a wet sea? Then its columns' water as built (their own ground, and untouched ground beside them in other cells).</summary>
    private void SortCell(int k)
    {
        var n = Sub * Sub;
        var first = k * n;
        for (var o = 0; o < n; o++)
        {
            _wSrc[first + o] = float.NaN;
            _wEdge[first + o] = float.NaN;
            _wEdgeDirs[first + o] = 0;
        }
        var key = _touchedCells[k];
        var face = key / (_n * _n);
        var rest = key - face * _n * _n;
        int i = rest % _n, j = rest / _n;
        _p.DirOf(face, i + 0.5, j + 0.5, out var x, out var y, out var z);
        if (!_p.NearWetSea(x, y, z, _p.Cell * 2))
            return;
        for (var o = 0; o < n; o++)
        {
            var c = first + o;
            int ci = i * Sub + o % Sub, cj = j * Sub + o / Sub;
            var wet = false;
            ColDir(face, ci, cj, out x, out y, out z);
            var own = _p.SeaLevelAt(x, y, z, _orig[c]);
            if (!double.IsNaN(own))
            {
                _wSrc[c] = (float)own;
                wet = true;
            }
            // Beside it over a face's seam: the ground as built there may be the sea's and stay untouched (a dug column
            // on a cell's border touches the cells beside it, so within a face that ground is a touched column of its own;
            // TouchBeside leaves a seam's next cell as it is).
            for (var d = 0; d < 4; d++)
            {
                var off = d == 0 ? ci == 0 : d == 1 ? ci == Cols - 1 : d == 2 ? cj == 0 : cj == Cols - 1;
                if (!off)
                    continue;
                BesideDir(face, ci, cj, d, out x, out y, out z);
                var lv = _p.SeaLevelAt(x, y, z, BaseAlt(x, y, z));
                if (double.IsNaN(lv))
                    continue;
                _wEdge[c] = float.IsNaN(_wEdge[c]) ? (float)lv : MathF.Max(_wEdge[c], (float)lv);
                _wEdgeDirs[c] |= (byte)(1 << d);
                wet = true;
            }
            if (wet)
                _wetCols.Add(c);
        }
    }

    private void GrowFlood()
    {
        var size = _spans.Length;
        if (_wSrc.Length >= size)
            return;
        Array.Resize(ref _wSrc, size);
        Array.Resize(ref _wEdge, size);
        Array.Resize(ref _wEdgeDirs, size);
        Array.Resize(ref _fMarkA, size);
        Array.Resize(ref _fMarkB, size);
        Array.Resize(ref _fLvlA, size);
        Array.Resize(ref _fLvlB, size);
        // (the queue and the lists at most a column each: grown here with the rest, never while a pass runs)
        Array.Resize(ref _queue, size);
        _floodedPub.Capacity = Math.Max(_floodedPub.Capacity, size);
        _floodedWork.Capacity = Math.Max(_floodedWork.Capacity, size);
        _wetCols.Capacity = Math.Max(_wetCols.Capacity, size);
    }

    /// <summary>Everything filled in again (a new match): the flood starts over.</summary>
    private void ForgetFlood()
    {
        _seenGeneration = Generation;
        _cellsSeen = 0;
        _wetCols.Clear();
        _floodedPub.Clear();
        _floodedWork.Clear();
        Array.Clear(_fMarkA);
        Array.Clear(_fMarkB);
        _pubStamp = _workStamp = 0;
        _passOn = false;
        _passFor = -1;
        _passWet = 0;
        _passCols = _pubCols = 0;
        _qHead = _qTail = 0;
        FloodVersion++;
    }
}
