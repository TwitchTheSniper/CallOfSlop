using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Smooth tops on a planetoid's dug ground (<see cref="GroundTops"/>): each dug cell's corner altitudes, worked out when
/// first asked for and kept until something next to the cell changes (<see cref="Bump"/>), and the queries that read them.
/// </summary>
public sealed partial class PlanetEdits
{
    // Per column: its top's altitude at its four corners (0,0), (1,0), (0,1), (1,1) of the face's grid.
    private float[] _tops = [];
    // Per dug cell (its first column / columns a cell): the ground as built at its (Sub + 1)^2 column corners.
    private float[] _cornerBase = [];
    private bool[] _topsMade = [];
    // Per column: its open top's colour (rgb, rockiness), for drawing; per dug cell: are they made?
    private Vector4[] _topColour = [];
    private bool[] _coloursMade = [];
    // Per column: the ground's own colour there as built (made with the top colours), which dug faces start from.
    private Vector3[] _ownColour = [];
    // Per column: the biomes' dirt and rock colours there (zero until made), which dug faces shade towards.
    private Vector3[] _ownDirt = [], _ownRock = [];

    private int CellOrdinal(int first) => first / (Sub * Sub);

    /// <summary>The tops' arrays follow the columns' (grown with them, so a query never allocates).</summary>
    private void GrowTops()
    {
        var vs = Sub + 1;
        var cells = _spans.Length / (Sub * Sub) + 1;
        Array.Resize(ref _tops, _spans.Length * GroundTops.Stride);
        Array.Resize(ref _topsMade, cells);
        Array.Resize(ref _cornerBase, cells * vs * vs);
        Array.Resize(ref _topColour, _spans.Length);
        Array.Resize(ref _ownColour, _spans.Length);
        Array.Resize(ref _ownDirt, _spans.Length);
        Array.Resize(ref _ownRock, _spans.Length);
        Array.Resize(ref _coloursMade, cells);
    }

    /// <summary>Every cell's tops are stale (everything was filled in again).</summary>
    private void ForgetTops()
    {
        Array.Clear(_topsMade);
        Array.Clear(_coloursMade);
    }

    /// <summary>The tops of the cells i0..i1, j0..j1 of a face are stale.</summary>
    private void ForgetTops(int face, int i0, int j0, int i1, int j1)
    {
        if (_slot == null)
            return;
        for (var j = Math.Max(j0, 0); j <= Math.Min(j1, _n - 1); j++)
        for (var i = Math.Max(i0, 0); i <= Math.Min(i1, _n - 1); i++)
        {
            var s = SlotAt(face, i, j);
            if (s == 0)
                continue;
            var o = CellOrdinal(s - 1);
            if (o < _topsMade.Length)
                _topsMade[o] = false;
            if (o < _coloursMade.Length)
                _coloursMade[o] = false;
        }
    }

    /// <summary>Makes dug cell (i, j)'s top colours if they are stale (drawing only: collision never asks).</summary>
    private void EnsureColours(int face, int i, int j, int first)
    {
        var ord = CellOrdinal(first);
        if (ord < _coloursMade.Length && _coloursMade[ord])
            return;
        // The ground's own colour at the cell's corners, as the planetoid draws it, and across the cell between them.
        var dusting = (float)_p.Surface.Dusting;
        Vector4 g00 = GroundColour(face, i, j, out var d00, out var r00), g10 = GroundColour(face, i + 1, j, out var d10, out var r10);
        Vector4 g01 = GroundColour(face, i, j + 1, out var d01, out var r01), g11 = GroundColour(face, i + 1, j + 1, out var d11, out var r11);
        // Made ground's rim: a side that meets untouched ground fades into it across the cell, so a yard or an apron ends in
        // drifted snow instead of a stepped edge of black cells.
        var side = _pagesPerSide << SlotShift;
        bool Open(int ci, int cj) => ci >= 0 && cj >= 0 && ci < side && cj < side && SlotAt(face, ci, cj) == 0;
        bool openL = Open(i - 1, j), openR = Open(i + 1, j), openD = Open(i, j - 1), openU = Open(i, j + 1);
        for (var b = 0; b < Sub; b++)
        for (var a = 0; a < Sub; a++)
        {
            var c = first + b * Sub + a;
            float u = (a + 0.5f) / Sub, v = (b + 0.5f) / Sub;
            var own = Vector4.Lerp(Vector4.Lerp(g00, g10, u), Vector4.Lerp(g01, g11, u), v);
            _ownColour[c] = new Vector3(own.X, own.Y, own.Z);
            _ownDirt[c] = Vector3.Lerp(Vector3.Lerp(d00, d10, u), Vector3.Lerp(d01, d11, u), v);
            _ownRock[c] = Vector3.Lerp(Vector3.Lerp(r00, r10, u), Vector3.Lerp(r01, r11, u), v);
            double ox = 0, oy = 0, oz = 0;
            if (_p.OreShade != null)
                ColDir(face, i * Sub + a, j * Sub + b, out ox, out oy, out oz); // (only the ore's tint asks where the column is)
            var (col, rock) = TopShade(c, own, _spans[c][_count[c] * 2 - 1], new Dir3(ox, oy, oz));
            if (dusting > 0 && _fillKind[c] != 0)
            {
                // The ground's own colour blown over made ground: long streaks across the face's grid, thick in places and bare in others.
                double x = i + (a + 0.5) / Sub, z = j + (b + 0.5) / Sub;
                var n = 0.5 + 0.5 * TerrainGen.ValueNoise(x / 1.3 + z * 0.11, z / 5.5, 7717 + face) + 0.25 * TerrainGen.ValueNoise(x / 0.45, z / 0.9, 3301 + face);
                var t = Math.Clamp((float)((n - 0.52) / 0.22), 0f, 1f);
                var rim = MathF.Max(MathF.Max(openL ? 1 - u : 0, openR ? u : 0), MathF.Max(openD ? 1 - v : 0, openU ? v : 0));
                var w = MathF.Max(dusting * t * t * (3 - 2 * t), rim * rim * (0.75f + 0.25f * (float)n));
                col = Vector3.Lerp(col, new Vector3(own.X, own.Y, own.Z), Math.Clamp(w, 0f, 1f));
            }
            _topColour[c] = new Vector4(col, Math.Clamp(rock, 0f, 1f));
        }
        _coloursMade[ord] = true;
    }

    /// <summary>Makes dug cell (i, j)'s tops if they are stale. Returns its first column.</summary>
    private int EnsureTops(int face, int i, int j)
    {
        var first = SlotAt(face, i, j) - 1;
        var ord = CellOrdinal(first);
        if (ord < _topsMade.Length && _topsMade[ord])
            return first;
        MakeTops(face, i, j, first, ord);
        return first;
    }

    private void MakeTops(int face, int i, int j, int first, int ord)
    {
        var vs = Sub + 1;
        Span<byte> kind = stackalloc byte[4];
        Span<float> lo = stackalloc float[4];
        Span<float> top = stackalloc float[4];
        Span<float> delta = stackalloc float[4];
        Span<float> h = stackalloc float[4];
        for (var b = 0; b < vs; b++)
        for (var a = 0; a < vs; a++)
        {
            int vi = i * Sub + a, vj = j * Sub + b;
            _p.DirOf(face, i + (double)a / Sub, j + (double)b / Sub, out var x, out var y, out var z);
            var at = BaseAlt(x, y, z);
            _cornerBase[ord * vs * vs + b * vs + a] = at;
            for (var k = 0; k < 4; k++)
            {
                int ci = vi - 1 + (k & 1), cj = vj - 1 + (k >> 1);
                bool offI = (uint)ci >= (uint)Cols, offJ = (uint)cj >= (uint)Cols;
                if (offI && offJ)
                {
                    kind[k] = GroundTops.None; // (a cube's corner: three columns meet there, not four)
                    continue;
                }
                var c = offI || offJ ? Neighbour(face, ci, cj) : Col(face, ci, cj);
                if (c < 0)
                {
                    kind[k] = GroundTops.Untouched;
                    delta[k] = 0;
                    continue;
                }
                var s = _spans[c];
                var n = _count[c] * 2;
                lo[k] = MathF.Max(s[n - 2], _inner);
                top[k] = s[n - 1];
                delta[k] = top[k] - _orig[c];
                kind[k] = top[k] > lo[k] ? GroundTops.Dug : GroundTops.None; // (dug open to a hollow planetoid's cavity: nothing there)
            }
            GroundTops.Corner(kind, lo, top, delta, at, (float)Size, h);
            // The corner is (1,1) of the column before it both ways, (0,1) of the one before it in j, and so on.
            for (var k = 0; k < 4; k++)
            {
                int ca = a - 1 + (k & 1), cb = b - 1 + (k >> 1);
                if ((uint)ca >= (uint)Sub || (uint)cb >= (uint)Sub)
                    continue;
                var c = first + cb * Sub + ca;
                _tops[c * GroundTops.Stride + 3 - k] = kind[k] == GroundTops.Dug ? h[k] : _spans[c][_count[c] * 2 - 1];
                _tops[c * GroundTops.Stride + 4] = _spans[c][_count[c] * 2 - 1];
            }
        }
        for (var c = first; c < first + Sub * Sub; c++)
        {
            var t = new Span<float>(_tops, c * GroundTops.Stride, GroundTops.Stride);
            var own = _spans[c][_count[c] * 2 - 1];
            var floor = MathF.Max(_spans[c][_count[c] * 2 - 2], _inner);
            if (own > floor)
                t[4] = GroundTops.Middle(t, own, MathF.Min(floor + TerrainEdits.MinSpan, own));
        }
        _topsMade[ord] = true;
    }

    /// <summary>The four corner altitudes of dug column <paramref name="c"/>'s top (its cell's tops are made).</summary>
    private ReadOnlySpan<float> Tops(int c) => new(_tops, c * GroundTops.Stride, GroundTops.Stride);

    /// <summary>
    /// The solid spans of the dug column in unit direction (x, y, z) and its top's altitude right there (the highest span ends
    /// at it: <see cref="GroundTops"/>); false where the ground is untouched.
    /// </summary>
    public bool TryColumn(double x, double y, double z, out ReadOnlySpan<float> spans, out float top)
    {
        spans = default;
        top = 0;
        if (_cols == 0)
            return false;
        if (!ColumnAt(x, y, z, out var f, out var ci, out var cj, out var u, out var v, out var c))
            return false;
        spans = new ReadOnlySpan<float>(_spans[c], 0, _count[c] * 2);
        top = GroundTops.At(Tops(c), u, v);
        return true;
    }

    /// <summary>The dug column a unit direction is in, where across it (0..1 each way) and its storage index, its tops made; false where the ground is untouched.</summary>
    private bool ColumnAt(double x, double y, double z, out int face, out int ci, out int cj, out float u, out float v, out int c)
    {
        _p.Locate(x, y, z, out face, out var fi, out var fj);
        double gi = fi * Sub, gj = fj * Sub;
        ci = Math.Clamp((int)Math.Floor(gi), 0, Cols - 1);
        cj = Math.Clamp((int)Math.Floor(gj), 0, Cols - 1);
        u = (float)Math.Clamp(gi - ci, 0, 1);
        v = (float)Math.Clamp(gj - cj, 0, 1);
        c = Col(face, ci, cj);
        if (c < 0)
            return false;
        // (a cell's columns are stored together, Sub x Sub of them: its ordinal and first column straight from c)
        var per = Sub * Sub;
        if (!_topsMade[c / per])
            MakeTops(face, ci / Sub, cj / Sub, c - c % per, c / per);
        return true;
    }

    /// <summary>The normal of a dug column's top at (u, v) across it: of the triangle there, facing out.</summary>
    private Vector3 TopNormal(int face, int ci, int cj, int c, float u, float v)
    {
        GroundTops.Slope(Tops(c), u, v, out var di, out var dj);
        // The column's own edges along i and along j (differences worked out in doubles: half a metre, kilometres from the centre).
        _p.DirOf(face, (double)ci / Sub, (double)cj / Sub, out var ax, out var ay, out var az);
        _p.DirOf(face, (ci + 1.0) / Sub, (double)cj / Sub, out var bx, out var by, out var bz);
        _p.DirOf(face, (double)ci / Sub, (cj + 1.0) / Sub, out var ex, out var ey, out var ez);
        var along = new Vector3((float)((bx - ax) * _r), (float)((by - ay) * _r), (float)((bz - az) * _r));
        var across = new Vector3((float)((ex - ax) * _r), (float)((ey - ay) * _r), (float)((ez - az) * _r));
        var up = Vector3.Normalize(new Vector3((float)(bx + ex), (float)(by + ey), (float)(bz + ez)));
        var n = Vector3.Cross(across + up * dj, along + up * di);
        var len = n.Length();
        if (len < 1e-12f)
            return up;
        n /= len;
        return Vector3.Dot(n, up) < 0 ? -n : n;
    }

    /// <summary>The ground's normal at a point of the dug column in a unit direction (its top's slope when the point is on or over the highest span; else "up").</summary>
    public Vector3 NormalAt(double x, double y, double z, float alt)
    {
        var up = new Vector3((float)x, (float)y, (float)z);
        if (!ColumnAt(x, y, z, out var f, out var ci, out var cj, out var u, out var v, out var c))
            return up;
        var s = _spans[c];
        return alt >= s[_count[c] * 2 - 2] ? TopNormal(f, ci, cj, c, u, v) : up;
    }
}
