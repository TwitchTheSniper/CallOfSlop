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

    /// <summary>
    /// Ground probes a tick for laying, all fields together: a cell on plain ground is one, a cell on or beside dug ground
    /// <see cref="DugCellProbes"/> (its face probes, <see cref="FaceSide"/>); the blocks go by tiles, below. Counted by
    /// probes, not cells (terrain brief P): laying a field over a ditch took 33 ms of a tick on the Windows PC.
    /// </summary>
    public const int CellsPerTick = 768;

    /// <summary>What a cell on or beside dug ground costs of a tick's probes: its own and the four either side of its middle.</summary>
    public const int DugCellProbes = 5;

    /// <summary>
    /// A field whose target cell is unchanged but whose ground a dig or a fill patched is solved again at most this often
    /// (ticks): a slumping ditch notes a change a tick or two for a while, and each solve is a whole Dijkstra.
    /// </summary>
    public const int DirtyResolveTicks = 30;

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

    /// <summary>
    /// The deepest drop (m) a walker steps or falls down from one cell to the next (terrain brief J: walkers stop at a 2 m
    /// drop). Past it, and up a step steeper than <see cref="MaxGrade"/>, is its way's barrier: the field still leads there
    /// (at <see cref="Barrier"/> more), so the zombie walks to the edge nearest its prey and stands there (<see cref="FlowStep.Hold"/>).
    /// </summary>
    public const float DropMax = 2f;

    /// <summary>The highest wall (m) a climber's field leads it up or down (the wall climber's type climbs 14 m: ZombiesRules.json).</summary>
    public const float ClimbReach = 14f;

    /// <summary>A pouncer's leap over a narrow trench: at most this many cells across (4.5 m), landing within <see cref="LeapRise"/> of where it leapt from, over ground at least <see cref="LeapDip"/> lower.</summary>
    public const int LeapCells = 3;

    public const float LeapRise = 1f, LeapDip = 1f;

    /// <summary>What a step its way refuses costs on top (m): a crossing exists on the field, but only a barrier's length away.</summary>
    public const float Barrier = 1000f;

    /// <summary>A ready field asks whether the ground under it was dug or filled at most this often (ticks): then it is laid again.</summary>
    public const int DugCheckTicks = 15;

    /// <summary>Tiles a side the blocks are gathered in (each N / Tiles cells square).</summary>
    private const int Tiles = 4;

    private static readonly int[] Di = [1, -1, 0, 0, 1, 1, -1, -1];
    private static readonly int[] Dj = [0, 0, 1, -1, 1, -1, 1, -1];
    private static readonly int[] Opp = [1, 0, 3, 2, 7, 6, 5, 4];

    /// <summary>The kind of step between two cells, as a way of moving takes it.</summary>
    private enum Edge : byte
    {
        Walk,
        Climb,
        Leap,
        Barrier,
    }

    private sealed class Field
    {
        public byte Owner = 255;
        public bool Ready; // solved and in use
        public Vector3 O, R, Up, North; // middle (ground at the player's feet when laid) and frame
        public readonly Vector3[] Ground = new Vector3[N * N];
        public readonly float[] Height = new float[N * N]; // ground's distance from the planet's centre
        public readonly bool[] Block = new bool[N * N];
        public readonly bool[] Solid = new bool[N * N]; // blocked by a trunk or a rock (BlockTile): a dig beside it leaves it blocked
        public readonly bool[] DugCell = new bool[N * N]; // on or beside dug ground when laid or patched (FaceSide): an edge here is an earthwork's
        public readonly bool[] WallE = new bool[N * N], WallN = new bool[N * N]; // a construct between cell k and its +R (+1) or +North (+N) neighbour at a body's height (LayConstructs)
        public bool Walls; // any wall set (cleared when laid again)
        public readonly List<Vector4> Bodies = new(16); // the constructs near it while it is laid (centre, radius)
        public readonly bool[] Under = new bool[N * N]; // under a construct's bounding sphere (LayConstructs' first pass)
        public readonly bool[] Floor = new bool[N * N]; // its ground is a construct's floor top (LayConstructs' first pass)
        public int ConsLaid; // cells looked at for constructs so far (building; -1: none near)
        public readonly float[] Wade = new float[N * N]; // the pace there (1 dry, less in shallows: WadeMult)
        public readonly float[][] Dist = [new float[N * N], new float[N * N], new float[N * N]]; // by way of moving (ZMove)
        public byte Solved; // the ways whose distances are solved from Target
        public byte Want; // the ways a zombie steering on it asked for (solved with the next, or at once)
        public long DugSeq; // the dug ground's notes (DugNotes) seen when laid or last checked
        public long DugChecked; // the tick the dug ground was last compared
        public bool DugLeft; // notes left over from the last tick's budget
        public bool Dirty; // ground patched since the distances were solved
        public byte Pending; // ways whose distances are from the last target or ground, waiting for their turn (one a tick: SolveOne)
        public int PatchJ = -1, PatchJ1, PatchI0, PatchI1; // a note being patched row by row (PatchDug): the next row, the last, its columns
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

    /// <summary>Ground probes a tick for patching digs and fills in, all fields together (a cell costs as in <see cref="CellsPerTick"/>).</summary>
    public const int PatchCellsPerTick = 384;

    /// <summary>
    /// The digs and fills under a ready field since it last looked (<see cref="DugNotes"/>), patched in place: each cell
    /// within a note's reach probed again (its ground, its water), and the field marked to be solved again. Asked at most
    /// every <see cref="DugCheckTicks"/> (at once while some are left over from the last tick's budget). A note is patched a
    /// row at a time, so a big one (a crater's) goes over several ticks within the budget. True when the field is too far
    /// behind the notes and must be laid again whole.
    /// </summary>
    private bool PatchDug(Planetoid planet, DugNotes? dug, Field f, ref int budget)
    {
        if (dug == null || f.DugSeq >= dug.Seq && f.PatchJ < 0 || budget <= 0 || (_tick - f.DugChecked < DugCheckTicks && !f.DugLeft))
            return false;
        f.DugChecked = _tick;
        if (dug.Seq - f.DugSeq > DugNotes.Size)
        {
            DugRelays++;
            f.PatchJ = -1;
            return true;
        }
        var reachF = N * Cell * 0.75f;
        var centre = planet.Center;
        var radius = planet.Radius;
        var wet = (f.WetSeas | f.WetRivers) != 0 || f.FloodHash != 0;
        while (budget > 0)
        {
            if (f.PatchJ < 0)
            {
                if (f.DugSeq >= dug.Seq)
                    break;
                if (!dug.TryGet(f.DugSeq++, out var at, out var reach) || Vector3.DistanceSquared(at, f.O) > (reachF + reach) * (reachF + reach))
                    continue;
                var v = at - f.O;
                var ci = (int)MathF.Floor(Vector3.Dot(v, f.R) / Cell + N / 2f);
                var cj = (int)MathF.Floor(Vector3.Dot(v, f.North) / Cell + N / 2f);
                var rc = (int)MathF.Ceiling(reach / Cell);
                f.PatchI0 = Math.Max(0, ci - rc);
                f.PatchI1 = Math.Min(N - 1, ci + rc);
                f.PatchJ = Math.Max(0, cj - rc);
                f.PatchJ1 = Math.Min(N - 1, cj + rc);
                DugPatches++;
                if (f.PatchJ > f.PatchJ1 || f.PatchI0 > f.PatchI1)
                {
                    f.PatchJ = -1;
                    continue;
                }
            }
            var j = f.PatchJ;
            for (var i = f.PatchI0; i <= f.PatchI1; i++)
            {
                var k = j * N + i;
                if (f.Floor[k])
                    continue; // (a construct's floor stands over the dig: its height is the floor's, kept until the field is laid again)
                var over = f.Up * (Vector3.Dot(f.Ground[k] - f.O, f.Up) + PatchOver);
                var p = f.O + f.R * ((i - N / 2 + 0.5f) * Cell) + f.North * ((j - N / 2 + 0.5f) * Cell) + over;
                var g = FaceSide(planet, f, k, p, planet.GroundUnder(p));
                budget -= f.DugCell[k] ? DugCellProbes : 1;
                var h = (g - centre).Length();
                if (!float.IsFinite(h) || MathF.Abs(h - f.Height[k]) < 0.05f)
                    continue;
                f.Ground[k] = g;
                f.Height[k] = h;
                f.Dirty = true;
                if (!wet)
                    continue;
                var u = (g - centre) / h;
                var depth = planet.WaterDepth(u.X, u.Y, u.Z, h - radius, f.WetSeas, f.WetRivers);
                f.Block[k] = f.Solid[k] || depth > DeepWater; // (deep water as the flood stands now; a trunk or a rock stays)
                f.Wade[k] = depth > DeepWater ? 1f : WadeMult(depth);
            }
            f.PatchJ = j < f.PatchJ1 ? j + 1 : -1;
        }
        f.DugLeft = f.DugSeq < dug.Seq || f.PatchJ >= 0;
        return false;
    }

    /// <summary>How far either side of a cell's middle (along the field's two axes, m) a cell on dug ground is probed for a face.</summary>
    public const float FaceProbe = Cell * 0.45f;

    /// <summary>
    /// A cell on or beside dug ground (<paramref name="g"/>: the ground under its middle <paramref name="p"/>) whose ground
    /// steps by more than <see cref="DropMax"/> within it stands on a face: a ditch's or a pit's sheer side, which the
    /// joined skin draws as a ramp less than a metre across. Its middle may fall on that ramp, half way down, and two such
    /// half-steps in a row would let a walker down (or up) a wall no single step allows; so the cell takes the top or the
    /// foot of the face, whichever its middle is nearer, and every way over the face meets the whole of it in one step.
    /// Ground nobody dug is left as it is (four more probes: only where a dig could have made a face).
    /// </summary>
    private static Vector3 FaceSide(Planetoid planet, Field f, int k, Vector3 p, Vector3 g)
    {
        f.DugCell[k] = false;
        if (planet.EditsIfMade is not { } e)
            return g;
        var u = g - planet.Center;
        var h = u.Length();
        if (!float.IsFinite(h) || h < 1f)
            return g;
        u /= h;
        if (!e.NearDug(u.X, u.Y, u.Z))
            return g;
        f.DugCell[k] = true;
        Vector3 lo = g, hi = g;
        float hLo = h, hHi = h;
        for (var s = 0; s < 4; s++)
        {
            var q = planet.GroundUnder(p + (s < 2 ? f.R : f.North) * ((s & 1) == 0 ? FaceProbe : -FaceProbe));
            var hq = (q - planet.Center).Length();
            if (!float.IsFinite(hq))
                continue;
            if (hq < hLo)
            {
                hLo = hq;
                lo = q;
            }
            if (hq > hHi)
            {
                hHi = hq;
                hi = q;
            }
        }
        if (hHi - hLo <= DropMax)
            return g;
        return h - hLo < hHi - h ? lo : hi;
    }

    /// <summary>How far over a cell's old ground a probe again starts (m): a fill to that height is found on its top, a taller one from inside it (GroundUnder answers the span a point is in).</summary>
    public const float PatchOver = 3f;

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
    public int Live, LaidCount, Solves, DugRelays, DugPatches;

    /// <summary>Milliseconds solving and laying since the start (check).</summary>
    public double SolveMs, LayMs;

    public double LastMs, WorstMs, WorstLay, WorstTile, WorstSolve, WorstCons;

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
    public void Tick(Planetoid planet, ReadOnlySpan<byte> ids, ReadOnlySpan<Vector3> feet, int count, DugNotes? dug = null)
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
        var patchBudget = PatchCellsPerTick;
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
            var relay = !_building[s] && front.Ready && PatchDug(planet, dug, front, ref patchBudget);
            if (!_building[s] && (!front.Ready || front.Owner != ids[k] || PlaneDist(front, feet[k]) > Recentre || FloodStale(planet, front) || relay))
                StartLay(back, ids[k], feet[k], s, dug);
            if (_building[s])
            {
                if (Lay(planet, back, ref budget))
                {
                    back.Target = CellOf(back, feet[k]);
                    back.SolvedAt = _tick;
                    back.Want = front.Want; // (the ways asked for on the old field)
                    Solve(back);
                    _front[s] = back;
                    _back[s] = front;
                    front.Ready = false;
                    _building[s] = false;
                    LaidCount++;
                }
            }
            else if (front.Ready && _tick - front.SolvedAt >= ResolveTicks && CellOf(front, feet[k]) is var c && c >= 0
                && (c != front.Target || front.Dirty && _tick - front.SolvedAt >= DirtyResolveTicks))
            {
                front.Target = c;
                front.Dirty = false; // (a dig or a fill patched in: the distances over the new ground)
                front.SolvedAt = _tick;
                Solve(front); // (moved to another cell: the distances again, the ground and blocks as they were)
            }
            else if (front.Ready && (front.Pending | (front.Want & ~front.Solved)) != 0)
                SolveOne(front); // (a climber or a pouncer came to it, or a way waits its turn after a solve: one way's distances a tick)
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

    private void StartLay(Field f, byte owner, Vector3 at, int slot, DugNotes? dug)
    {
        f.Owner = owner;
        f.DugSeq = dug?.Seq ?? 0; // (what is dug from now on is laid over or caught by the next check)
        f.DugChecked = _tick;
        f.DugLeft = false;
        f.Dirty = false;
        f.Solved = 0;
        f.Pending = 0;
        f.PatchJ = -1;
        f.Ready = false;
        f.O = at;
        GravityFrames.Frame(at, out f.R, out f.Up, out f.North);
        f.Laid = 0;
        f.TilesDone = 0;
        f.ConsLaid = 0;
        if (f.Walls)
        {
            Array.Clear(f.WallE);
            Array.Clear(f.WallN);
            f.Walls = false;
        }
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
            int i = k % N, j = k / N;
            var p = f.O + f.R * ((i - N / 2 + 0.5f) * Cell) + f.North * ((j - N / 2 + 0.5f) * Cell);
            f.Solid[k] = false;
            var g = FaceSide(planet, f, k, p, planet.GroundUnder(p));
            budget -= f.DugCell[k] ? DugCellProbes : 1;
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
        var lms = Stopwatch.GetElapsedTime(tl).TotalMilliseconds;
        LayMs += lms;
        WorstLay = Math.Max(WorstLay, lms);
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
        if (f.TilesDone < Tiles * Tiles)
            return false;
        return LayConstructs(f, ref budget);
    }

    /// <summary>
    /// A construct probe for the fields (set by the game): a ray against the world's constructs from a point along a direction
    /// for a length; true with the hit point and its normal. Null: constructs are left out, as before (survival brief Q2).
    /// </summary>
    public delegate bool ConstructRay(Vector3 from, Vector3 dir, float length, out Vector3 point, out Vector3 normal);

    public ConstructRay? Ray;

    /// <summary>The constructs near a field (set by the game): their bounding spheres (centre, radius in W) within the given reach of a point, into the list.</summary>
    public Action<Vector3, float, List<Vector4>>? BodiesNear;

    /// <summary>What a cell under a construct costs of a tick's probes (<see cref="CellsPerTick"/>): its floor ray, then its four wall
    /// rays. A ray through a big body's parts is far dearer than a ground probe (the Tangle Depot: about 0.03 ms a ray on the cloud
    /// box), so a slice stays near 2 ms and a field round a building takes some seconds to see it; the field before it is used meanwhile.</summary>
    public const int ConstructFloorProbes = 12, ConstructWallProbes = 48;

    /// <summary>A body's height (m over its floor) the wall rays between cells go at, and how far over the ground a floor's top is looked for.</summary>
    public const float WallHeight = 1.0f, FloorReach = 2.0f;

    /// <summary>The lower wall ray's height: just over what a body steps up (<see cref="World.StepHeight"/>), so a roller bed or a
    /// low crate a walker can't step onto walls a way too (the Tangle Depot's Roller Tiles held a woken sleeper 8 m off).</summary>
    public const float KneeHeight = World.StepHeight + 0.15f;

    /// <summary>
    /// Survival brief Q2 (P2, walkers held up inside the Tangle Depot): the constructs over the field, laid a slice at a time after
    /// the ground and the blocks. Under a construct each cell takes the floor it stands on (the top of a slab or a deck within
    /// <see cref="FloorReach"/> of the ground) as its ground, and a ray at <see cref="WallHeight"/> (and one at <see cref="KneeHeight"/>) from its middle to its +R and
    /// +North neighbours' says whether a wall, a machine or a closed door stands between them (<see cref="Field.WallE"/>,
    /// <see cref="Field.WallN"/>): the field leads round a building's walls and through its open doorways instead of straight into
    /// them. Only cells within a body's bounding sphere are probed; a field with no construct near costs nothing more. A
    /// construct that moves or changes is seen when the field is next laid (its player walks <see cref="Recentre"/> m).
    /// </summary>
    private static bool Ledge(Field f, int a, int b) =>
        (f.Floor[a] || f.Floor[b]) && MathF.Abs(f.Height[a] - f.Height[b]) > KneeHeight; // (a construct's floor top a body can't step onto from its neighbour, or off: a roller bed, a crate, a plinth; bare ground's own slopes are the field's usual rule)

    private bool LayConstructs(Field f, ref int budget)
    {
        if (f.ConsLaid < 0 || Ray == null || BodiesNear == null)
            return true;
        if (f.ConsLaid == 0)
        {
            f.Bodies.Clear();
            BodiesNear(f.O, N * Cell * 0.75f, f.Bodies);
            if (f.Bodies.Count == 0)
            {
                f.ConsLaid = -1;
                return true;
            }
        }
        var tl = Stopwatch.GetTimestamp();
        // Two passes over the cells, each within the budget: the floors (and which cells are under a body), then the walls between them.
        while (f.ConsLaid < 2 * N * N && budget > 0)
        {
            var pass = f.ConsLaid / (N * N);
            var k = f.ConsLaid++ % (N * N);
            if (pass == 0)
            {
                var g = f.Ground[k];
                var under = false;
                for (var b = 0; b < f.Bodies.Count && !under; b++)
                {
                    var bs = f.Bodies[b];
                    under = Vector3.DistanceSquared(g, new Vector3(bs.X, bs.Y, bs.Z)) < (bs.W + Cell) * (bs.W + Cell);
                }
                f.Under[k] = under;
                f.Floor[k] = false;
                budget -= 1; // (its sphere tests: a field near many bodies is laid over more ticks)
                if (!under)
                    continue;
                budget -= ConstructFloorProbes;
                // Its floor: the top of a construct's slab or deck the cell stands on (a body stands on it), else the ground.
                if (Ray(g + f.Up * FloorReach, -f.Up, FloorReach + 0.3f, out var top, out var nrm) && Vector3.Dot(nrm, f.Up) > 0.6f)
                {
                    f.Ground[k] = top;
                    f.Height[k] = (top - _planet!.Center).Length();
                    f.Floor[k] = true;
                }
                continue;
            }
            if (!f.Under[k])
                continue;
            budget -= ConstructWallProbes;
            int i = k % N, j = k / N;
            var from = f.Ground[k] + f.Up * WallHeight;
            var knee = f.Ground[k] + f.Up * KneeHeight;
            if (i + 1 < N && (Ledge(f, k, k + 1) || WallRay(from, f.Ground[k + 1] + f.Up * WallHeight) || WallRay(knee, f.Ground[k + 1] + f.Up * KneeHeight)))
                f.WallE[k] = f.Walls = true;
            if (j + 1 < N && (Ledge(f, k, k + N) || WallRay(from, f.Ground[k + N] + f.Up * WallHeight) || WallRay(knee, f.Ground[k + N] + f.Up * KneeHeight)))
                f.WallN[k] = f.Walls = true;
        }
        var ms = Stopwatch.GetElapsedTime(tl).TotalMilliseconds;
        LayMs += ms;
        WorstLay = Math.Max(WorstLay, ms);
        WorstCons = Math.Max(WorstCons, ms);
        if (f.ConsLaid < 2 * N * N)
            return false;
        f.ConsLaid = -1;
        f.Bodies.Clear();
        return true;
    }

    private bool WallRay(Vector3 a, Vector3 b)
    {
        var d = b - a;
        var len = d.Length();
        return len > 1e-3f && Ray!(a, d / len, len, out _, out _);
    }

    /// <summary>A wall between neighbouring cells a and b (direction e from a): either side of a straight step; a diagonal only past two open sides of its corner.</summary>
    private static bool Walled(Field f, int a, int e)
    {
        if (!f.Walls)
            return false;
        int i = a % N, j = a / N;
        int ni = i + Di[e], nj = j + Dj[e];
        bool Side(int i0, int j0, int i1, int j1) => i0 != i1 ? f.WallE[j0 * N + Math.Min(i0, i1)] : f.WallN[Math.Min(j0, j1) * N + i0];
        if (e < 4)
            return Side(i, j, ni, nj);
        // (a diagonal: both ways round its corner open)
        return Side(i, j, ni, j) || Side(ni, j, ni, nj) || Side(i, j, i, nj) || Side(i, nj, ni, nj);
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
                f.Block[c] = f.Solid[c] = true; // (a trunk always takes the cell it stands in: thinner than a cell, it could fall between their middles)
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
                        f.Block[k] = f.Solid[k] = true;
                }
        }
        _shapes.Clear();
    }

    /// <summary>
    /// A body going by <paramref name="way"/> from cell a to its neighbour b (<paramref name="run"/> m apart): false when it
    /// can't at all (b blocked: a trunk, a rock, deep water); otherwise its cost and the kind of step. A walker (and every
    /// way) walks up a step no steeper than <see cref="MaxGrade"/> and down one no deeper than <see cref="DropMax"/> (or
    /// that grade); a climber goes up or down a wall as high as <see cref="ClimbReach"/>; past those it is a barrier. Only
    /// on or beside dug ground: elsewhere every way takes a step as the walk did before earthworks, or not at all.
    /// </summary>
    private static bool Move(Field f, int a, int b, float run, ZMove way, out float cost, out Edge edge, bool fromOpen = false)
    {
        cost = 0;
        edge = Edge.Walk;
        if (f.Block[fromOpen ? a : b])
            return false; // (the solve asks the cell a body starts from, as the field always has: the prey may stand in a blocked cell, on a rock)
        var rise = f.Height[b] - f.Height[a];
        var walk = run * 2f / (f.Wade[a] + f.Wade[b]); // (shallows cost: the way round or a ford is taken when it is not much longer)
        if (!f.DugCell[a] && !f.DugCell[b])
        {
            // Ground nobody dug, for every way: a step steeper than the walk is refused, as before earthworks (a natural
            // ledge or face: the zombie walks straight at its prey, and the stuck watch and a climber's own climb take it on).
            if (MathF.Abs(rise) > run * MaxGrade)
                return false;
            cost = walk + MathF.Abs(rise) * 1.5f;
            return true;
        }
        if (rise > run * MaxGrade)
        {
            if (way == ZMove.Climb && rise <= ClimbReach)
            {
                cost = walk + rise * 3f; // (hand over hand: slow)
                edge = Edge.Climb;
                return true;
            }
            cost = walk + Barrier;
            edge = Edge.Barrier;
            return true;
        }
        if (-rise > MathF.Max(run * MaxGrade, DropMax) && !(way == ZMove.Climb && -rise <= ClimbReach))
        {
            cost = walk + Barrier;
            edge = Edge.Barrier;
            return true;
        }
        cost = walk + (rise > 0 ? rise * 1.5f : -rise * 0.5f); // (a climb costs, a drop a little)
        return true;
    }

    /// <summary>
    /// A pouncer's leap from cell a over a narrow trench to cell b, <paramref name="cells"/> cells along direction e: both
    /// ends open and within <see cref="LeapRise"/> of each other, nothing between higher than they are, and the ground
    /// between (or deep water on it) at least <see cref="LeapDip"/> lower than both, so it is a gap, not a walk.
    /// </summary>
    private static bool LeapOk(Field f, int a, int b, int e, int cells)
    {
        if (f.Block[a] || f.Block[b] || !f.DugCell[a] && !f.DugCell[b])
            return false; // (a trench is dug: its rims are on or beside dug ground)
        float ha = f.Height[a], hb = f.Height[b];
        if (MathF.Abs(ha - hb) > LeapRise)
            return false;
        float lo = MathF.Min(ha, hb), hi = MathF.Max(ha, hb);
        var gap = false;
        int ai = a % N, aj = a / N;
        for (var s = 1; s < cells; s++)
        {
            var m = (aj + Dj[e] * s) * N + ai + Di[e] * s;
            var h = f.Height[m];
            if (h > hi + 0.5f)
                return false; // (something in the way)
            if (h < lo - LeapDip)
                gap = true; // (a dip: a trench, or deep water in one, whose bed is lower; a trunk or a rock is no gap)
        }
        return gap;
    }

    /// <summary>Distances from the field's target cell for every way asked for (the walk always).</summary>
    /// <summary>
    /// The walk's distances now; the other ways asked for (<see cref="Field.Want"/>) follow one a tick (<see cref="SolveOne"/>),
    /// so no tick solves three Dijkstras over a dug field (terrain brief P). Until its turn a way keeps the distances it had,
    /// one solve behind (none on a field just laid: <see cref="Field.Solved"/> cleared, it walks by the walk's).
    /// </summary>
    private void Solve(Field f)
    {
        SolveWays(f, 1);
        f.Pending = (byte)(f.Want & ~1);
    }

    /// <summary>One way waiting (lowest first): its distances from the target as it stands.</summary>
    private void SolveOne(Field f)
    {
        var wait = (byte)(f.Pending | (f.Want & ~f.Solved));
        var w = (byte)(wait & -wait);
        f.Pending &= (byte)~w;
        SolveWays(f, w);
    }

    /// <summary>Distances from the field's target cell for the ways in <paramref name="ways"/> (bit per <see cref="ZMove"/>).</summary>
    private void SolveWays(Field f, byte ways)
    {
        var ts = Stopwatch.GetTimestamp();
        for (var w = 0; w < WayCount; w++)
            if ((ways & (1 << w)) != 0)
            {
                SolveInner(f, (ZMove)w);
                f.Solved |= (byte)(1 << w);
            }
        f.Ready = true;
        var ms = Stopwatch.GetElapsedTime(ts).TotalMilliseconds;
        SolveMs += ms;
        WorstSolve = Math.Max(WorstSolve, ms);
    }

    /// <summary>Ways of moving a field solves for.</summary>
    public const int WayCount = 3;

    /// <summary>A Dijkstra from the target outwards (binary heap, lazy deletion): each cell's cost to the target by <paramref name="way"/>.</summary>
    private void SolveInner(Field f, ZMove way)
    {
        Solves++;
        var dist = f.Dist[(int)way];
        Array.Fill(dist, float.PositiveInfinity);
        if (f.Target < 0)
            return;
        var n = 0;
        dist[f.Target] = 0;
        Push(ref n, f.Target, 0);
        var leap = way == ZMove.Leap;
        while (n > 0)
        {
            var (k, d) = Pop(ref n);
            if (d > dist[k])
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
                if (Walled(f, k, e))
                    continue; // (a construct's wall between them: LayConstructs)
                if (!Move(f, b, k, e < 4 ? Cell : Cell * 1.4142135f, way, out var cost, out _, fromOpen: true))
                    continue; // (b to k: the zombie walks towards the target)
                var nd = d + cost;
                if (nd < dist[b] && n < _heap.Length)
                {
                    dist[b] = nd;
                    Push(ref n, b, nd);
                }
            }
            if (!leap)
                continue;
            for (var e = 0; e < 8; e++)
                for (var c = 2; c <= LeapCells; c++)
                {
                    int ni = i + Di[e] * c, nj = j + Dj[e] * c;
                    if ((uint)ni >= N || (uint)nj >= N)
                        break;
                    var b = nj * N + ni;
                    if (!LeapOk(f, b, k, Opp[e], c)) // (from b back along the opposite direction to k)
                        continue;
                    var nd = d + c * Cell * (e < 4 ? 1.3f : 1.84f);
                    if (nd < dist[b] && n < _heap.Length)
                    {
                        dist[b] = nd;
                        Push(ref n, b, nd);
                    }
                }
        }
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
    public Vector3 Steer(Vector3 pos, Vector3 goal) => Steer(pos, goal, ZMove.Walk, out _);

    /// <summary>
    /// <see cref="Steer(Vector3, Vector3)"/> for a zombie that moves by <paramref name="way"/> (terrain brief J): the field's
    /// distances for that way, and what the next step is (<paramref name="step"/>): a walk, a climb up a wall, a leap over a
    /// trench to the point returned, or a barrier its way can't cross (<see cref="FlowStep.Hold"/>: it stands at the edge,
    /// facing the point returned). A way the field hasn't solved yet is asked for, and steers by the walk's meanwhile.
    /// </summary>
    public Vector3 Steer(Vector3 pos, Vector3 goal, ZMove way, out FlowStep step)
    {
        step = FlowStep.Walk;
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
        if ((f.Solved & (1 << (int)way)) == 0)
        {
            f.Want |= (byte)(1 << (int)way);
            way = ZMove.Walk;
        }
        var dist = f.Dist[(int)way];
        var here = dist[k];
        var k1 = Next(f, k, way, dist, out var e1);
        if (k1 < 0)
            return goal;
        var straight = PlaneDist(f, goal - pos + f.O);
        if (e1 == Edge.Walk && here < Barrier && (f.Walls && f.Under[k] ? here <= straight * 1.06f + Cell * 0.5f : here <= straight * 1.15f + Cell * 1.5f))
            return goal; // (the field's way is about the straight line: walk it, not the grid's directions; never where the next step is a climb, a leap or an edge, nor where the way meets an edge it waits at)
        switch (e1)
        {
            case Edge.Barrier:
                if (!f.DugCell[k] && !f.DugCell[k1])
                    return goal; // (a natural ledge or drop: straight at its goal as before, the stuck watch's side-steps round it)
                step = FlowStep.Hold; // (an earthwork its way can't cross here, and nowhere nearer: it waits at the edge)
                return f.Ground[k1];
            case Edge.Leap:
                step = FlowStep.Leap;
                return f.Ground[k1];
            case Edge.Climb:
                if (!f.DugCell[k] && !f.DugCell[k1])
                    return goal; // (a rock face: straight at it as before, and its own climb finds the wall when it is held up)
                step = FlowStep.Climb;
                return f.Ground[k1];
        }
        var k2 = Next(f, k1, way, dist, out var e2);
        return f.Ground[k2 >= 0 && e2 == Edge.Walk ? k2 : k1];
    }

    /// <summary>
    /// The cell a zombie in cell k goes to next by <paramref name="way"/>: the neighbour (or, leaping, the far side of a
    /// trench) whose step's cost plus its distance is least, and the kind of that step; -1 when none leads anywhere.
    /// </summary>
    private static int Next(Field f, int k, ZMove way, float[] dist, out Edge edge)
    {
        edge = Edge.Walk;
        int i = k % N, j = k / N;
        var best = -1;
        var bestD = float.PositiveInfinity;
        for (var e = 0; e < 8; e++)
        {
            int ni = i + Di[e], nj = j + Dj[e];
            if ((uint)ni >= N || (uint)nj >= N)
                continue;
            var b = nj * N + ni;
            if (e >= 4 && (f.Block[j * N + ni] || f.Block[nj * N + i]))
                continue;
            if (!float.IsFinite(dist[b]) || Walled(f, k, e))
                continue;
            float key;
            var kind = Edge.Walk;
            if (!f.DugCell[k] && !f.DugCell[b])
            {
                // Ground nobody dug: the open neighbour with the least distance, as before earthworks, whatever the step
                // (a steep one sends it at a rock face it climbs or the stuck watch takes it round).
                if (f.Block[b] || dist[b] >= dist[k])
                    continue;
                key = dist[b];
            }
            else if (Move(f, k, b, e < 4 ? Cell : Cell * 1.4142135f, way, out var cost, out kind))
                key = cost + dist[b];
            else
                continue;
            if (key < bestD)
            {
                bestD = key;
                best = b;
                edge = kind;
            }
        }
        if (way == ZMove.Leap)
            for (var e = 0; e < 8; e++)
                for (var c = 2; c <= LeapCells; c++)
                {
                    int ni = i + Di[e] * c, nj = j + Dj[e] * c;
                    if ((uint)ni >= N || (uint)nj >= N)
                        break;
                    var b = nj * N + ni;
                    if (!float.IsFinite(dist[b]) || !LeapOk(f, k, b, e, c))
                        continue;
                    var d = c * Cell * (e < 4 ? 1.3f : 1.84f) + dist[b];
                    if (d < bestD)
                    {
                        bestD = d;
                        best = b;
                        edge = Edge.Leap;
                    }
                }
        return best;
    }

    /// <summary>The check's view of a player's field under constructs: cells under a body, walls between cells, and the field's distance at a point (-1 off it or unreached).</summary>
    public (int Under, int Walls, float DistAt) ConstructStats(byte owner, Vector3 at)
    {
        for (var s = 0; s < MaxFields; s++)
            if (_front[s] is { Ready: true } f && f.Owner == owner)
            {
                int u = 0, w = 0;
                for (var k = 0; k < N * N; k++)
                {
                    if (f.Under[k])
                        u++;
                    if (f.WallE[k])
                        w++;
                    if (f.WallN[k])
                        w++;
                }
                var c = CellOf(f, at);
                return (u, w, c >= 0 && float.IsFinite(f.Dist[0][c]) ? f.Dist[0][c] : -1);
            }
        return (0, 0, -1);
    }

    /// <summary>The check's view of a player's field: cells blocked, cells reachable (by the walk), and whether it is in use.</summary>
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
                    if (float.IsFinite(f.Dist[0][k]) && f.Dist[0][k] < Barrier)
                        r++;
                }
                return (b, r, true);
            }
        return (0, 0, false);
    }
}

/// <summary>How a zombie gets over the ground, as its field takes it (terrain brief J): its type's climb or leap, else the walk.</summary>
public enum ZMove : byte
{
    Walk,
    Climb,
    Leap,
}

/// <summary>What the next step on a field is for a zombie (CurvedFlow.Steer).</summary>
public enum FlowStep : byte
{
    Walk,
    Hold,
    Leap,
    Climb,
}
