using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Zombie steering on a planetoid, which has no baked nav graph (Karl, 2026-11-30: zombies on Tangle's jungle). Round each
/// prey player a square field <see cref="N"/> cells of <see cref="Cell"/> m across, laid on the tangent plane at the
/// player's feet and dropped onto the ground: a cell is blocked by a tree trunk or a monolith's block (PlanetFlora, the
/// same boxes the movers meet), a step between cells is refused where the ground is steeper than a body can walk, and a
/// Dijkstra from the player's cell gives every cell its walking distance. A zombie on a field walks to the cell two steps
/// down the distances, or straight at its goal when the field says the straight line is about as short (so a crowd
/// doesn't file along the grid's eight directions); off every field it walks straight in.
/// <para>
/// The ground and the blocks are laid a slice a tick into a second field (<see cref="CellsPerTick"/>, shared by all fields)
/// and swapped in when solved, so a field is never half made; the distances are solved again (cheap) when the player
/// moves to another cell, and the whole field laid again round them when they walk <see cref="Recentre"/> m from its
/// middle. Server only, the zombies' tick; nothing allocates after the first fields. Pure function of the world and the
/// players' positions, so it needs nothing on the wire.
/// </para>
/// </summary>
public sealed class CurvedFlow
{
    /// <summary>Cells a side, and their size (m): 64 x 1.5 m, a field 96 m across.</summary>
    public const int N = 64;

    public const float Cell = 1.5f;

    /// <summary>The most fields (players hunted) at once; the rest of the players' zombies walk straight.</summary>
    public const int MaxFields = 8;

    /// <summary>Cells laid a tick, all fields together (each a ground probe; the blocks go by tiles, below).</summary>
    public const int CellsPerTick = 768;

    /// <summary>A player this far (m) from their field's middle gets a new field laid round them.</summary>
    public const float Recentre = 24f;

    /// <summary>A body's clearance round a block (m): a little over its radius.</summary>
    public const float Clearance = 0.45f;

    /// <summary>Steepest step between cells (rise over run) a body walks: about 47 degrees, the movers' slope limit and a little.</summary>
    public const float MaxGrade = 1.08f;

    /// <summary>
    /// Water deeper than this (m) is a wall (Sean, 2026-12-02: zombies wade shallows and stop at deep water): a cell on it is
    /// blocked, and a zombie that ends up on it walks out by the nearest shore (<see cref="Game"/>'s ZWater).
    /// </summary>
    public const float DeepWater = 1.2f;

    /// <summary>A body's pace in water as deep as <paramref name="depth"/> m (-1: none): full on dry ground, down to 45% at <see cref="DeepWater"/>.</summary>
    public static float WadeMult(float depth) => depth <= 0 ? 1f : 1f - 0.55f * MathF.Min(depth / DeepWater, 1f);

    /// <summary>Tiles a side the blocks are gathered in (each N / Tiles cells square).</summary>
    private const int Tiles = 4;

    private static readonly int[] Di = [1, -1, 0, 0, 1, 1, -1, -1];
    private static readonly int[] Dj = [0, 0, 1, -1, 1, -1, 1, -1];

    private sealed class Field
    {
        public byte Owner = 255;
        public bool Ready; // solved and in use
        public Vector3 O, R, Up, North; // middle (ground at the player's feet when laid) and frame
        public readonly Vector3[] Ground = new Vector3[N * N];
        public readonly float[] Height = new float[N * N]; // ground's distance from the planet's centre
        public readonly bool[] Block = new bool[N * N];
        public readonly float[] Wade = new float[N * N]; // the pace there (1 dry, less in shallows: WadeMult)
        public readonly float[] Dist = new float[N * N];
        public ulong WetSeas, WetRivers; // the waters that may lie on it (Planetoid.WaterNear when laid): its cells read only their depths
        public int Target = -1; // the cell the distances were solved from
        public int Laid; // cells laid so far (building)
        public int TilesDone; // block tiles done (building)
        public long SolvedAt; // the tick the distances were last solved
        public int FloodVersion; // the flood (PlanetEditsWater.cs) when laid, and its columns under the field as a hash
        public ulong FloodHash;
        public long FloodChecked; // the tick the flood was last compared
    }

    /// <summary>A ready field asks whether the flood under it changed at most this often (ticks): a pit that floods or drains is laid again.</summary>
    public const int FloodCheckTicks = 120;

    /// <summary>The flooded columns under a field at <paramref name="o"/> (its corners and a little), as a hash; 0 for none.</summary>
    private static ulong FloodHash(Planetoid planet, Vector3 o)
    {
        if (planet.EditsIfMade is not { Wet: true } e || e.Flooded.Count == 0)
            return 0;
        var d = Vector3.Normalize(o - planet.Center);
        return e.FloodHashWithin(d.X, d.Y, d.Z, Math.Cos(N * Cell * 0.75 / planet.Radius));
    }

    /// <summary>Has a pit under a ready field flooded or drained since it was laid? Asked at most every <see cref="FloodCheckTicks"/>.</summary>
    private bool FloodStale(Planetoid planet, Field f)
    {
        if (planet.EditsIfMade is not { } e || e.FloodVersion == f.FloodVersion || _tick - f.FloodChecked < FloodCheckTicks || _floodHashed == _tick)
            return false;
        f.FloodChecked = _tick;
        _floodHashed = _tick; // (one field a tick)
        if (FloodHash(planet, f.O) != f.FloodHash)
            return true;
        f.FloodVersion = e.FloodVersion;
        return false;
    }

    private readonly Field[] _front = new Field[MaxFields];
    private readonly Field[] _back = new Field[MaxFields];
    private readonly Vector3[] _ownerPos = new Vector3[MaxFields];
    private readonly bool[] _building = new bool[MaxFields];
    private readonly List<ContactShape> _shapes = new(256);
    private readonly int[] _heap = new int[N * N * 8 + 16];
    private readonly float[] _heapKey = new float[N * N * 8 + 16];
    private Planetoid? _planet;
    private long _tick, _floodHashed = -1;

    /// <summary>A field's distances are solved again at most this often (ticks) as its player moves from cell to cell.</summary>
    public const int ResolveTicks = 12;

    /// <summary>For the check and the F9 window: fields in use, fields laid, solves, the last tick's milliseconds.</summary>
    public int Live, LaidCount, Solves;

    public double LastMs, WorstMs, WorstLay, WorstTile, WorstSolve;

    /// <summary>Everything forgotten (a new map, the last zombie gone).</summary>
    public void Clear()
    {
        for (var i = 0; i < MaxFields; i++)
        {
            if (_front[i] is { } f)
                f.Ready = false;
            if (_back[i] is { } b)
                b.Ready = false;
            _building[i] = false;
        }
        Live = 0;
    }

    /// <summary>
    /// Server, each zombies' tick on a planetoid: a field for each of up to <see cref="MaxFields"/> players (ids and feet,
    /// <paramref name="count"/> of them), laid and solved within the tick's budget.
    /// </summary>
    public void Tick(Planetoid planet, ReadOnlySpan<byte> ids, ReadOnlySpan<Vector3> feet, int count)
    {
        var t0 = Stopwatch.GetTimestamp();
        _tick++;
        if (!ReferenceEquals(_planet, planet))
        {
            Clear();
            _planet = planet;
        }
        count = Math.Min(count, MaxFields);
        // Slots follow players: a slot whose player is gone is freed, a new player takes a free slot.
        for (var s = 0; s < MaxFields; s++)
        {
            var f = _front[s];
            var owner = f?.Owner ?? (_back[s]?.Owner ?? (byte)255);
            if (owner == 255)
                continue;
            var still = false;
            for (var k = 0; k < count && !still; k++)
                still = ids[k] == owner;
            if (!still)
            {
                if (f != null)
                {
                    f.Ready = false;
                    f.Owner = 255;
                }
                if (_back[s] is { } b)
                    b.Owner = 255;
                _building[s] = false;
            }
        }
        var budget = CellsPerTick;
        Live = 0;
        for (var k = 0; k < count; k++)
        {
            var s = SlotOf(ids[k]);
            if (s < 0)
                continue;
            _ownerPos[s] = feet[k];
            var front = _front[s] ??= new Field();
            var back = _back[s] ??= new Field();
            if (front.Ready)
                Live++;
            if (!_building[s] && (!front.Ready || front.Owner != ids[k] || PlaneDist(front, feet[k]) > Recentre || FloodStale(planet, front)))
                StartLay(back, ids[k], feet[k], s);
            if (_building[s])
            {
                if (Lay(planet, back, ref budget))
                {
                    back.Target = CellOf(back, feet[k]);
                    back.SolvedAt = _tick;
                    Solve(back);
                    _front[s] = back;
                    _back[s] = front;
                    front.Ready = false;
                    _building[s] = false;
                    LaidCount++;
                }
            }
            else if (front.Ready && _tick - front.SolvedAt >= ResolveTicks && CellOf(front, feet[k]) is var c && c >= 0 && c != front.Target)
            {
                front.Target = c;
                front.SolvedAt = _tick;
                Solve(front); // (moved to another cell: the distances again, the ground and blocks as they were)
            }
        }
        LastMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        WorstMs = Math.Max(WorstMs, LastMs);
    }

    private int SlotOf(byte id)
    {
        var free = -1;
        for (var s = 0; s < MaxFields; s++)
        {
            var owner = _front[s] is { Owner: not 255 } f ? f.Owner : _back[s] is { Owner: not 255 } b ? b.Owner : (byte)255;
            if (owner == id)
                return s;
            if (owner == 255 && free < 0)
                free = s;
        }
        return free;
    }

    private static float PlaneDist(Field f, Vector3 p)
    {
        var v = p - f.O;
        return MathF.Sqrt(Sq(Vector3.Dot(v, f.R)) + Sq(Vector3.Dot(v, f.North)));
    }

    private static float Sq(float x) => x * x;

    private void StartLay(Field f, byte owner, Vector3 at, int slot)
    {
        f.Owner = owner;
        f.Ready = false;
        f.O = at;
        GravityFrames.Frame(at, out f.R, out f.Up, out f.North);
        f.Laid = 0;
        f.TilesDone = 0;
        _building[slot] = true;
    }

    /// <summary>The cell a point is over, or -1 off the field.</summary>
    private static int CellOf(Field f, Vector3 p)
    {
        var v = p - f.O;
        var i = (int)MathF.Floor(Vector3.Dot(v, f.R) / Cell + N / 2f);
        var j = (int)MathF.Floor(Vector3.Dot(v, f.North) / Cell + N / 2f);
        return (uint)i < N && (uint)j < N ? j * N + i : -1;
    }

    /// <summary>Lays some of a field within the budget: the ground cell by cell, then the blocks tile by tile. True when it is all laid.</summary>
    private bool Lay(Planetoid planet, Field f, ref int budget)
    {
        var centre = planet.Center;
        if (f.Laid == 0 && budget > 0) // (once, as its first cell goes in: a field waiting for budget hashes nothing)
        {
            (f.WetSeas, f.WetRivers) = planet.WaterNear(f.O, N * Cell * 0.75f); // (the field's corners: half its diagonal and a little)
            f.FloodVersion = planet.EditsIfMade?.FloodVersion ?? 0;
            f.FloodHash = FloodHash(planet, f.O);
            f.FloodChecked = _tick;
        }
        var wet = (f.WetSeas | f.WetRivers) != 0 || f.FloodHash != 0; // (a flooded pit may run past a sea's reach: a canal)
        var radius = planet.Radius;
        var tl = Stopwatch.GetTimestamp();
        while (f.Laid < N * N && budget > 0)
        {
            var k = f.Laid++;
            budget--;
            int i = k % N, j = k / N;
            var p = f.O + f.R * ((i - N / 2 + 0.5f) * Cell) + f.North * ((j - N / 2 + 0.5f) * Cell);
            var g = planet.GroundUnder(p);
            f.Ground[k] = g;
            f.Height[k] = (g - centre).Length();
            f.Block[k] = !float.IsFinite(f.Height[k]);
            f.Wade[k] = 1f;
            if (wet && !f.Block[k])
            {
                var u = (g - centre) / f.Height[k];
                var depth = planet.WaterDepth(u.X, u.Y, u.Z, f.Height[k] - radius, f.WetSeas, f.WetRivers);
                if (depth > DeepWater)
                    f.Block[k] = true; // (deep water: a wall)
                else
                    f.Wade[k] = WadeMult(depth);
            }
        }
        WorstLay = Math.Max(WorstLay, Stopwatch.GetElapsedTime(tl).TotalMilliseconds);
        if (f.Laid < N * N)
            return false;
        while (f.TilesDone < Tiles * Tiles && budget > 0)
        {
            var tt = Stopwatch.GetTimestamp();
            BlockTile(planet, f, f.TilesDone % Tiles, f.TilesDone / Tiles);
            WorstTile = Math.Max(WorstTile, Stopwatch.GetElapsedTime(tt).TotalMilliseconds);
            f.TilesDone++;
            budget -= N * N / (Tiles * Tiles); // (a tile's gather and tests cost about as much as laying its cells)
        }
        return f.TilesDone >= Tiles * Tiles;
    }

    /// <summary>The trunks and monolith blocks over one tile: every cell whose body (a point a metre over its ground) is inside one, grown by <see cref="Clearance"/>, and the cell under each trunk.</summary>
    private void BlockTile(Planetoid planet, Field f, int ti, int tj)
    {
        if (planet.Flora is not { } flora)
            return;
        const int S = N / Tiles;
        int i0 = ti * S, j0 = tj * S;
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        for (var j = j0; j < j0 + S; j += S - 1)
            for (var i = i0; i < i0 + S; i += S - 1)
            {
                var g = f.Ground[j * N + i];
                lo = Vector3.Min(lo, Vector3.Min(g - f.Up * 2, g + f.Up * 3));
                hi = Vector3.Max(hi, Vector3.Max(g - f.Up * 2, g + f.Up * 3));
            }
        lo -= new Vector3(Cell + Clearance);
        hi += new Vector3(Cell + Clearance);
        _shapes.Clear();
        flora.GatherTrunks(lo, hi, _shapes);
        var trunks = _shapes.Count;
        flora.GatherRocks(lo, hi, _shapes);
        for (var s = 0; s < _shapes.Count; s++)
        {
            var box = _shapes[s].Box;
            // The cells round the block's middle within its reach (its footprint's bounding circle, grown).
            var reach = MathF.Sqrt(box.Half.X * box.Half.X + box.Half.Z * box.Half.Z + box.Half.Y * box.Half.Y) + Clearance;
            var c = CellOf(f, box.Center);
            var v = box.Center - f.O;
            var ci = Vector3.Dot(v, f.R) / Cell + N / 2f;
            var cj = Vector3.Dot(v, f.North) / Cell + N / 2f;
            var rc = (int)MathF.Ceiling(reach / Cell);
            if (s < trunks && c >= 0)
                f.Block[c] = true; // (a trunk always takes the cell it stands in: thinner than a cell, it could fall between their middles)
            for (var j = Math.Max(0, (int)cj - rc); j <= Math.Min(N - 1, (int)cj + rc); j++)
                for (var i = Math.Max(0, (int)ci - rc); i <= Math.Min(N - 1, (int)ci + rc); i++)
                {
                    var k = j * N + i;
                    if (f.Block[k])
                        continue;
                    var body = f.Ground[k] + f.Up;
                    var d = body - box.Center;
                    if (MathF.Abs(Vector3.Dot(d, box.AxisX)) < box.Half.X + Clearance && MathF.Abs(Vector3.Dot(d, box.AxisY)) < box.Half.Y + 0.9f
                        && MathF.Abs(Vector3.Dot(d, box.AxisZ)) < box.Half.Z + Clearance)
                        f.Block[k] = true;
                }
        }
        _shapes.Clear();
    }

    /// <summary>Can a body step from cell a to its neighbour b (b not blocked, the ground not too steep between them)?</summary>
    private static bool Step(Field f, int a, int b, float run, out float cost)
    {
        cost = 0;
        if (f.Block[b])
            return false;
        var rise = MathF.Abs(f.Height[b] - f.Height[a]);
        if (rise > run * MaxGrade)
            return false;
        cost = run * 2f / (f.Wade[a] + f.Wade[b]) + rise * 1.5f; // (a climb costs, and so do shallows: the way round a hill or a ford is taken when it is not much longer)
        return true;
    }

    /// <summary>Distances from the field's target cell (a Dijkstra on a binary heap, lazy deletion).</summary>
    private void Solve(Field f)
    {
        var ts = Stopwatch.GetTimestamp();
        SolveInner(f);
        WorstSolve = Math.Max(WorstSolve, Stopwatch.GetElapsedTime(ts).TotalMilliseconds);
    }

    private void SolveInner(Field f)
    {
        Solves++;
        Array.Fill(f.Dist, float.PositiveInfinity);
        if (f.Target < 0)
        {
            f.Ready = true;
            return;
        }
        var n = 0;
        f.Dist[f.Target] = 0;
        Push(ref n, f.Target, 0);
        while (n > 0)
        {
            var (k, d) = Pop(ref n);
            if (d > f.Dist[k])
                continue;
            int i = k % N, j = k / N;
            for (var e = 0; e < 8; e++)
            {
                int ni = i + Di[e], nj = j + Dj[e];
                if ((uint)ni >= N || (uint)nj >= N)
                    continue;
                var b = nj * N + ni;
                if (e >= 4 && (f.Block[j * N + ni] || f.Block[nj * N + i]))
                    continue; // (no diagonal past a blocked corner)
                if (!Step(f, k, b, e < 4 ? Cell : Cell * 1.4142135f, out var cost))
                    continue;
                var nd = d + cost;
                if (nd < f.Dist[b] && n < _heap.Length)
                {
                    f.Dist[b] = nd;
                    Push(ref n, b, nd);
                }
            }
        }
        f.Ready = true;
    }

    private void Push(ref int n, int item, float key)
    {
        var i = n++;
        while (i > 0)
        {
            var parent = (i - 1) >> 1;
            if (_heapKey[parent] <= key)
                break;
            _heap[i] = _heap[parent];
            _heapKey[i] = _heapKey[parent];
            i = parent;
        }
        _heap[i] = item;
        _heapKey[i] = key;
    }

    private (int Item, float Key) Pop(ref int n)
    {
        var top = (_heap[0], _heapKey[0]);
        var last = --n;
        if (last == 0)
            return top;
        int item = _heap[last];
        var key = _heapKey[last];
        var i = 0;
        while (true)
        {
            var c = 2 * i + 1;
            if (c >= last)
                break;
            if (c + 1 < last && _heapKey[c + 1] < _heapKey[c])
                c++;
            if (_heapKey[c] >= key)
                break;
            _heap[i] = _heap[c];
            _heapKey[i] = _heapKey[c];
            i = c;
        }
        _heap[i] = item;
        _heapKey[i] = key;
        return top;
    }

    /// <summary>
    /// Where a zombie at <paramref name="pos"/> going for <paramref name="goal"/> (at or round a hunted player) walks this
    /// tick: on the field of the player nearest the goal, two cells down its distances, or the goal itself when the straight
    /// way is about as short, when it stands off the field, or when nothing on the field leads there.
    /// </summary>
    public Vector3 Steer(Vector3 pos, Vector3 goal)
    {
        Field? f = null;
        var best = float.MaxValue;
        for (var s = 0; s < MaxFields; s++)
            if (_front[s] is { Ready: true } c && c.Target >= 0)
            {
                var d = Vector3.DistanceSquared(_ownerPos[s], goal);
                if (d < best)
                {
                    best = d;
                    f = c;
                }
            }
        if (f == null)
            return goal;
        var k = CellOf(f, pos);
        if (k < 0)
            return goal;
        var here = f.Dist[k];
        if (!float.IsFinite(here))
        {
            // In a blocked cell (pressed against a trunk) or one cut off: to the nearest neighbour that leads somewhere.
            var n = Down(f, k, float.PositiveInfinity);
            return n >= 0 ? f.Ground[n] : goal;
        }
        var straight = PlaneDist(f, goal - pos + f.O);
        if (here <= straight * 1.15f + Cell * 1.5f)
            return goal; // (the field's way is about the straight line: walk it, not the grid's directions)
        var k1 = Down(f, k, here);
        if (k1 < 0)
            return goal;
        var k2 = Down(f, k1, f.Dist[k1]);
        return f.Ground[k2 >= 0 ? k2 : k1];
    }

    /// <summary>The neighbour of cell k with the least distance below <paramref name="than"/> a body can step to, or -1.</summary>
    private static int Down(Field f, int k, float than)
    {
        int i = k % N, j = k / N;
        var best = -1;
        var bestD = than;
        for (var e = 0; e < 8; e++)
        {
            int ni = i + Di[e], nj = j + Dj[e];
            if ((uint)ni >= N || (uint)nj >= N)
                continue;
            var b = nj * N + ni;
            if (e >= 4 && (f.Block[j * N + ni] || f.Block[nj * N + i]))
                continue;
            if (f.Dist[b] < bestD && !f.Block[b])
            {
                bestD = f.Dist[b];
                best = b;
            }
        }
        return best;
    }

    /// <summary>The check's view of a player's field: cells blocked, cells reachable, and whether it is in use.</summary>
    public (int Blocked, int Reached, bool Ready) Stats(byte owner)
    {
        for (var s = 0; s < MaxFields; s++)
            if (_front[s] is { Ready: true } f && f.Owner == owner)
            {
                int b = 0, r = 0;
                for (var k = 0; k < N * N; k++)
                {
                    if (f.Block[k])
                        b++;
                    if (float.IsFinite(f.Dist[k]))
                        r++;
                }
                return (b, r, true);
            }
        return (0, 0, false);
    }
}
