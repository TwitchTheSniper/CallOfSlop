using System.Numerics;
using System.Runtime.CompilerServices;

namespace CallOfSlop;

/// <summary>
/// Smooth tops on a flat map's dug ground (<see cref="GroundTops"/>): each dug cell's corner heights, worked out when first
/// asked for and kept until something next to the cell changes (<see cref="Bump"/>), and the queries that read them.
/// <para>A floating island's column keeps a level top (its own ground, not the map's surface). Each cell also keeps where
/// its column corners (nodes) move in plan, so walls round off (<see cref="GroundSkin.Node"/>): every face and every query
/// goes through that move.</para>
/// </summary>
public sealed partial class TerrainEdits
{
    // Per column: its top's height at its four corners (0,0), (1,0), (0,1), (1,1).
    private float[] _tops = [];
    // Per dug cell (its first column / columns a cell): the ground as built at its (Sub + 1)^2 column corners.
    private float[] _cornerBase = [];
    private bool[] _topsMade = [];
    // Per column: its open top's colour (rgb, rockiness), for drawing; per dug cell: are they made?
    private Vector4[] _topColour = [];
    private bool[] _coloursMade = [];
    // Per column: the ground's own colour there as built (made with the top colours), which dug faces start from.
    private Vector3[] _ownColour = [];
    // Per column with more than one span: its lower ends' corners and middles (GroundSkin), GroundTops.Stride floats an
    // end from its second (the lowest span's bottom is bedrock, never a surface) to the one under its highest top.
    private float[]?[] _lower = [];
    // Per dug cell: where its (Sub + 1)^2 nodes move in plan (GroundSkin.Node), x and z in columns; and does any move?
    private float[] _nodes = [];
    private bool[] _cellMoves = [];

    private int CellOrdinal(int first) => first / (Sub * Sub);

    /// <summary>The tops' arrays follow the columns' (grown with them, so a query never allocates).</summary>
    private void GrowTops()
    {
        var vs = Sub + 1;
        var cells = _spans.Length / (Sub * Sub) + 1;
        Array.Resize(ref _tops, _spans.Length * GroundTops.Stride);
        Array.Resize(ref _topsMade, cells);
        Array.Resize(ref _cornerBase, cells * vs * vs);
        Array.Resize(ref _nodes, cells * vs * vs * 2);
        Array.Resize(ref _cellMoves, cells);
        Array.Resize(ref _topColour, _spans.Length);
        Array.Resize(ref _ownColour, _spans.Length);
        Array.Resize(ref _lower, _spans.Length);
        Array.Resize(ref _coloursMade, cells);
    }

    /// <summary>Every cell's tops are stale (everything was filled in again).</summary>
    private void ForgetTops()
    {
        Array.Clear(_topsMade);
        Array.Clear(_coloursMade);
    }

    /// <summary>The tops of the cells i0..i1, j0..j1 are stale.</summary>
    private void ForgetTops(int i0, int j0, int i1, int j1)
    {
        if (_slot == null)
            return;
        for (var j = Math.Max(j0, 0); j <= Math.Min(j1, _cellsZ - 1); j++)
        for (var i = Math.Max(i0, 0); i <= Math.Min(i1, _cellsX - 1); i++)
        {
            var s = SlotAt(i, j);
            if (s != 0)
                ForgetCell(s - 1);
        }
    }

    private void ForgetCell(int first)
    {
        var o = CellOrdinal(first);
        if (o < _topsMade.Length)
            _topsMade[o] = false;
        if (o < _coloursMade.Length)
            _coloursMade[o] = false;
    }

    /// <summary>Makes dug cell (i, j)'s tops if they are stale. Returns its first column.</summary>
    private int EnsureTops(int i, int j)
    {
        var first = SlotAt(i, j) - 1;
        var ord = CellOrdinal(first);
        if (ord < _topsMade.Length && _topsMade[ord])
            return first;
        MakeTops(i, j, first, ord);
        return first;
    }

    [SkipLocalsInit] // (stack scratch, written before it is read)
    private void MakeTops(int i, int j, int first, int ord)
    {
        var vs = Sub + 1;
        var moves = false;
        Span<byte> kind = stackalloc byte[4];
        Span<float> lo = stackalloc float[4];
        Span<float> top = stackalloc float[4];
        Span<float> delta = stackalloc float[4];
        Span<float> h = stackalloc float[4];
        // The four columns' span ends at a corner, and their corner heights (GroundSkin), where any has more than one span.
        Span<float> all = stackalloc float[4 * GroundSkin.MaxEnds];
        Span<float> ends = stackalloc float[4 * GroundSkin.MaxEnds];
        Span<int> off = stackalloc int[4];
        Span<int> len = stackalloc int[4];
        Span<bool> use = stackalloc bool[4];
        for (var c = first; c < first + Sub * Sub; c++)
            LowerRoom(c);
        for (var b = 0; b < vs; b++)
        for (var a = 0; a < vs; a++)
        {
            int vi = i * Sub + a, vj = j * Sub + b;
            var at = _t.BaseGroundTop(_t.OriginX + vi * Size, _t.OriginZ + vj * Size);
            _cornerBase[ord * vs * vs + b * vs + a] = at;
            for (var k = 0; k < 4; k++)
            {
                int ci = vi - 1 + (k & 1), cj = vj - 1 + (k >> 1);
                if ((uint)ci >= (uint)ColsX || (uint)cj >= (uint)ColsZ)
                {
                    kind[k] = GroundTops.None; // (the terrain's edge)
                    continue;
                }
                var c = Col(ci, cj);
                if (c < 0)
                {
                    kind[k] = GroundTops.Untouched;
                    delta[k] = 0;
                    continue;
                }
                var s = _spans[c];
                var n = _count[c] * 2;
                lo[k] = s[n - 2];
                top[k] = s[n - 1];
                delta[k] = top[k] - _orig[c];
                kind[k] = (_islands.Length > 0 && IslandColumn(c, ci, cj)) ? GroundTops.None : GroundTops.Dug;
            }
            GroundTops.Corner(kind, lo, top, delta, at, Size, h);
            // Every lower end too (GroundSkin), where any column at the corner has one.
            var multi = false;
            for (var k = 0; k < 4; k++)
            {
                int ci = vi - 1 + (k & 1), cj = vj - 1 + (k >> 1);
                var c = kind[k] == GroundTops.None && ((uint)ci >= (uint)ColsX || (uint)cj >= (uint)ColsZ) ? -1 : kind[k] == GroundTops.Untouched ? -1 : Col(ci, cj);
                off[k] = k * GroundSkin.MaxEnds;
                len[k] = c < 0 ? 0 : _count[c] * 2;
                use[k] = kind[k] == GroundTops.Dug;
                if (c < 0)
                    continue;
                multi |= len[k] > 2;
                _spans[c].AsSpan(0, len[k]).CopyTo(all.Slice(off[k]));
            }
            if (multi)
            {
                GroundSkin.Corner(all, off, len, use, h, ends);
                for (var k = 0; k < 4; k++)
                    if (len[k] > 0 && use[k])
                        h[k] = ends[off[k] + len[k] - 1];
            }
            // Where the node moves (GroundSkin.Node): only where all four columns are dug (untouched ground and the
            // terrain's edge keep their nodes, so the seam with the heightfield stays exact).
            float ndx = 0, ndz = 0;
            if (len[0] > 0 && len[1] > 0 && len[2] > 0 && len[3] > 0)
            {
                if (!multi)
                    for (var k = 0; k < 4; k++)
                    {
                        ends[off[k]] = all[off[k]];
                        ends[off[k] + 1] = use[k] ? h[k] : all[off[k] + 1];
                    }
                GroundSkin.Node(ends, off, len, out ndx, out ndz);
            }
            var nk = (ord * vs * vs + b * vs + a) * 2;
            _nodes[nk] = ndx;
            _nodes[nk + 1] = ndz;
            moves |= ndx != 0 || ndz != 0;
            // The corner is (1,1) of the column before it both ways, (0,1) of the one before it in z, and so on.
            for (var k = 0; k < 4; k++)
            {
                int ca = a - 1 + (k & 1), cb = b - 1 + (k >> 1);
                if ((uint)ca >= (uint)Sub || (uint)cb >= (uint)Sub)
                    continue;
                var c = first + cb * Sub + ca;
                _tops[c * GroundTops.Stride + 3 - k] = kind[k] == GroundTops.Dug ? h[k] : _spans[c][_count[c] * 2 - 1];
                _tops[c * GroundTops.Stride + 4] = _spans[c][_count[c] * 2 - 1];
                if (multi && len[k] > 2)
                {
                    var low = _lower[c]!;
                    for (var e = 1; e < len[k] - 1; e++)
                        low[(e - 1) * GroundTops.Stride + 3 - k] = ends[off[k] + e];
                }
            }
        }
        for (var c = first; c < first + Sub * Sub; c++)
        {
            var n = _count[c] * 2;
            if (n > 2)
            {
                var low = _lower[c]!;
                for (var e = 1; e < n - 1; e++)
                {
                    var t = new Span<float>(low, (e - 1) * GroundTops.Stride, GroundTops.Stride);
                    t[4] = GroundSkin.Middle(t, _spans[c][e]);
                }
            }
        }
        for (var c = first; c < first + Sub * Sub; c++)
        {
            var t = new Span<float>(_tops, c * GroundTops.Stride, GroundTops.Stride);
            var own = _spans[c][_count[c] * 2 - 1];
            var floor = _spans[c][_count[c] * 2 - 2];
            if (own > floor)
                t[4] = GroundTops.Middle(t, own, MathF.Min(floor + TerrainEdits.MinSpan, own));
        }
        _cellMoves[ord] = moves;
        _topsMade[ord] = true;
    }

    /// <summary>Makes dug cell (i, j)'s top colours if they are stale (drawing only: collision never asks).</summary>
    private void EnsureColours(int i, int j, int first)
    {
        var ord = CellOrdinal(first);
        if (ord < _coloursMade.Length && _coloursMade[ord])
            return;
        for (var b = 0; b < Sub; b++)
        for (var a = 0; a < Sub; a++)
        {
            var c = first + b * Sub + a;
            int ci = i * Sub + a, cj = j * Sub + b;
            _ownColour[c] = SurfaceColour(ci, cj, IslandColumn(c, ci, cj) ? _orig[c] : float.NaN).Item1;
            var (col, rock) = TopShade(c, ci, cj, _spans[c][_count[c] * 2 - 1], false);
            _topColour[c] = new Vector4(col, Math.Clamp(rock, 0f, 1f));
        }
        _coloursMade[ord] = true;
    }

    /// <summary>
    /// A step shorter than this (metres) at a node barely bends its walls (<see cref="GroundSkin.Node"/> moves it in
    /// proportion): the 0.5 m terraces of an island's underside and its hole's floor stay square.
    /// </summary>
    public const float MinSmoothStep = 1f;

    /// <summary>Is the column a floating island's (its own top far above the base ground)?</summary>
    private bool IslandColumn(int c, int ci, int cj) =>
        _islands.Length > 0 && _orig[c] > _t.BaseGroundTop(_t.OriginX + (ci + 0.5f) * Size, _t.OriginZ + (cj + 0.5f) * Size) + 0.5f;

    /// <summary>The four corner heights of dug column <paramref name="c"/>'s top (its cell's tops are made).</summary>
    private ReadOnlySpan<float> Tops(int c) => new(_tops, c * GroundTops.Stride, GroundTops.Stride);

    /// <summary>
    /// The solid spans of the dug column at (x, z) and its top's height right there (the highest span ends at it:
    /// <see cref="GroundTops"/>); false where the ground is untouched.
    /// </summary>
    public bool TryColumn(float x, float z, out ReadOnlySpan<float> spans, out float top)
    {
        spans = default;
        top = 0;
        if (_slot == null || !ColumnAt(x, z, out _, out _, out var u, out var v, out var c))
            return false;
        spans = new ReadOnlySpan<float>(_spans[c], 0, _count[c] * 2);
        top = GroundTops.At(Tops(c), u, v);
        return true;
    }

    /// <summary>
    /// The dug column at (x, z), where across it (0..1 each way) and its storage index, its tops made; false where the
    /// ground is untouched. Walls round off (<see cref="GroundSkin.Node"/>), so the column is the one whose stretched
    /// square holds the point, and (u, v) is where in it before the stretch: queries read the ground as it is drawn.
    /// </summary>
    private bool ColumnAt(float x, float z, out int ci, out int cj, out float u, out float v, out int c)
    {
        float gx = (x - _t.OriginX) / Size, gz = (z - _t.OriginZ) / Size;
        ci = Math.Clamp((int)MathF.Floor(gx), 0, ColsX - 1);
        cj = Math.Clamp((int)MathF.Floor(gz), 0, ColsZ - 1);
        u = Math.Clamp(gx - ci, 0f, 1f);
        v = Math.Clamp(gz - cj, 0f, 1f);
        c = Col(ci, cj);
        if (c < 0)
            return false; // (an untouched column's nodes never move, so nothing dug reaches into it)
        MadeTops(c, ci, cj);
        if (!Moves(c, ci, cj, out var d00, out var d10, out var d01, out var d11))
            return true;
        GroundSkin.Unstretch(gx - ci, gz - cj, d00, d10, d01, d11, out var su, out var sv);
        if (su is < 0 or > 1 || sv is < 0 or > 1)
        {
            // Past this column's stretched square: in the one beside it (a node moves a quarter column at most).
            int ni = ci + (su < 0 ? -1 : su > 1 ? 1 : 0), nj = cj + (sv < 0 ? -1 : sv > 1 ? 1 : 0);
            var nc = Col(ni, nj);
            if (nc >= 0)
            {
                MadeTops(nc, ni, nj);
                Moves(nc, ni, nj, out d00, out d10, out d01, out d11);
                GroundSkin.Unstretch(gx - ni, gz - nj, d00, d10, d01, d11, out su, out sv);
                (ci, cj, c) = (ni, nj, nc);
            }
        }
        u = Math.Clamp(su, 0f, 1f);
        v = Math.Clamp(sv, 0f, 1f);
        return true;
    }

    /// <summary>Makes the tops of dug column c's cell if they are stale.</summary>
    private void MadeTops(int c, int ci, int cj)
    {
        // (a cell's columns are stored together, Sub x Sub of them: its ordinal and first column straight from c)
        var per = Sub * Sub;
        if (!_topsMade[c / per])
            MakeTops(ci / Sub, cj / Sub, c - c % per, c / per);
    }

    /// <summary>
    /// How dug column c's four nodes move in plan (<see cref="GroundSkin.Node"/>; columns each way), its cell's tops made:
    /// false when none does.
    /// </summary>
    private bool Moves(int c, int ci, int cj, out Vector2 d00, out Vector2 d10, out Vector2 d01, out Vector2 d11)
    {
        var ord = c / (Sub * Sub);
        if (!_cellMoves[ord])
        {
            d00 = d10 = d01 = d11 = default;
            return false;
        }
        var vs = Sub + 1;
        var k = (ord * vs * vs + cj % Sub * vs + ci % Sub) * 2;
        d00 = new Vector2(_nodes[k], _nodes[k + 1]);
        d10 = new Vector2(_nodes[k + 2], _nodes[k + 3]);
        d01 = new Vector2(_nodes[k + vs * 2], _nodes[k + vs * 2 + 1]);
        d11 = new Vector2(_nodes[k + vs * 2 + 2], _nodes[k + vs * 2 + 3]);
        return d00 != default || d10 != default || d01 != default || d11 != default;
    }

    /// <summary>
    /// Is (x, y, z) inside the ground as it is drawn (every end sloping, walls rounded)? The same answer the queries give:
    /// for the self-tests, every drawn face has it solid just behind and air in front.
    /// </summary>
    internal bool DrawnSolid(float x, float z, float y)
    {
        if (!ColumnAt(x, z, out _, out _, out var u, out var v, out var c))
            return _t.SolidAt(x, z, y);
        Span<float> skin = stackalloc float[GroundSkin.MaxEnds];
        return Solid(Skin(c, u, v, skin), y);
    }

    /// <summary>The normal of dug column <paramref name="c"/>'s top at (u, v) across it: of the triangle there.</summary>
    private Vector3 TopNormal(int c, float u, float v)
    {
        GroundTops.Slope(Tops(c), u, v, out var dx, out var dz);
        return Vector3.Normalize(new Vector3(-dx, Size, -dz));
    }

    /// <summary>The ground's normal at a point of the dug column at (x, z): of the surface <see cref="TerrainData.GroundBelow"/> picks there (a top's slope), else up.</summary>
    public Vector3 NormalAt(float x, float z, float y)
    {
        if (_slot == null || !ColumnAt(x, z, out _, out _, out var u, out var v, out var c))
            return Vector3.UnitY;
        Span<float> skin = stackalloc float[GroundSkin.MaxEnds];
        var s = Skin(c, u, v, skin);
        if (y >= s[^2])
            return TopNormal(c, u, v);
        for (var e = s.Length - 3; e > 0; e -= 2)
            if (y >= s[e - 1])
                return EndNormal(c, e, u, v);
        return Vector3.UnitY;
    }

    /// <summary>Room for column <paramref name="c"/>'s lower ends' corners (<see cref="_lower"/>), when it has more than one span.</summary>
    private void LowerRoom(int c)
    {
        var need = (_count[c] * 2 - 2) * GroundTops.Stride;
        if (need > 0 && (_lower[c] is not { } l || l.Length < need))
            _lower[c] = new float[Math.Max(need, 4 * GroundTops.Stride)];
    }

    /// <summary>End <paramref name="e"/> of column <paramref name="c"/> at its corner <paramref name="q"/> (0..3), its cell's tops made: the lowest end is level.</summary>
    private float EndCorner(int c, int e, int q)
    {
        var n = _count[c] * 2;
        if (e == n - 1)
            return _tops[c * GroundTops.Stride + q];
        return e == 0 ? _spans[c][0] : _lower[c]![(e - 1) * GroundTops.Stride + q];
    }

    /// <summary>End <paramref name="e"/> (not the lowest) of column <paramref name="c"/>: its corners and middle (<see cref="GroundTops.Stride"/> floats).</summary>
    private ReadOnlySpan<float> End(int c, int e) =>
        e == _count[c] * 2 - 1 ? Tops(c) : new ReadOnlySpan<float>(_lower[c]!, (e - 1) * GroundTops.Stride, GroundTops.Stride);

    /// <summary>
    /// Column <paramref name="c"/>'s span ends at (u, v) across it, as the joined skin has them (<see cref="GroundSkin"/>):
    /// every top and underside sloping between its corners, in order.
    /// </summary>
    private ReadOnlySpan<float> Skin(int c, float u, float v, Span<float> into)
    {
        var n = _count[c] * 2;
        var s = _spans[c];
        into[0] = s[0];
        for (var e = 1; e < n; e++)
            into[e] = MathF.Max(GroundTops.At(End(c, e), u, v), into[e - 1]);
        return into[..n];
    }

    /// <summary>
    /// The joined skin of the dug column at (x, z) (<see cref="GroundSkin"/>): its spans as they stand right there, every
    /// end sloping, written to <paramref name="into"/> (at least <see cref="GroundSkin.MaxEnds"/> floats); false where the
    /// ground is untouched. The queries (ground under, ceiling, solid) read this.
    /// </summary>
    public bool TrySkin(float x, float z, Span<float> into, out ReadOnlySpan<float> spans)
    {
        spans = default;
        if (_slot == null || !ColumnAt(x, z, out _, out _, out var u, out var v, out var c))
            return false;
        spans = Skin(c, u, v, into);
        return true;
    }

    /// <summary>The normal of end <paramref name="e"/> of column <paramref name="c"/> at (u, v): up the slope of a top, down from an underside.</summary>
    private Vector3 EndNormal(int c, int e, float u, float v)
    {
        GroundTops.Slope(End(c, e), u, v, out var dx, out var dz);
        var n = Vector3.Normalize(new Vector3(-dx, Size, -dz));
        return (e & 1) == 1 ? n : -n;
    }
}
