using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The crowd on a round world (docs/sandbox/MASS-HORDE.md, "On round worlds"): the tiers keep their flat sums, in a
/// window <see cref="CrowdWindowGround.Half"/> m either way of a point on the ground, in that point's tangent frame
/// (<see cref="Frame"/>; CrowdWindow.cs). The window's ground and walls are laid a slice a tick
/// (<see cref="StepWindow"/>: heights, then the trunks and rocks tile by tile, then the flow cells row by row) while the
/// old window, if any, carries on; then it is put in at once (<see cref="InstallWindow"/>), every particle and the mass's
/// counts carried across to the new frame (any past its edge held at the edge: nothing is lost). Walls: deep water, the
/// trunks and rocks a body meets (PlanetFlora, as the individuals' CurvedFlow), and ground too steep (the flow cells'
/// step test, as on a terrain map). Constructs are not walls, as on every map. No allocation per tick: the arrays are
/// sized once a planet (every window is the same size) and swapped.
/// </summary>
public sealed partial class HordeCrowd
{
    /// <summary>The window's frame (off: a flat map, every coordinate the world's).</summary>
    public CrowdFrame Frame;

    public bool Windowed => Frame.On;

    /// <summary>Bumped each time the frame changes (the drawing starts afresh in the new frame).</summary>
    public int WindowGen;

    /// <summary>Windows put in, particles and mass zombies held at a new window's edge, and the last build's figures (log, check).</summary>
    public long WindowMoves, WindowHeld;

    public double WindowBuildMs, WindowInstallMs, WindowWorstStepMs;

    public int WindowBuildTicks;

    /// <summary>The phase the worst slice was in (0 heights, 1 trunks and rocks, 2 cells, 3 neighbours).</summary>
    public int WindowWorstPhase;

    /// <summary>Milliseconds spent in each phase since the start (check).</summary>
    public readonly double[] WindowPhaseMs = new double[5];

    /// <summary>Height points laid a tick, and flow-cell rows a tick, while a window is built.</summary>
    public const int WindowProbesPerTick = 4000, WindowRowsPerTick = 25, WindowTilesPerTick = 8;

    /// <summary>The most a tick spends laying heights (ms): the planet makes its ground tiles on demand, so cold ground costs far more a probe.</summary>
    public const double WindowSliceMs = 2.0;

    /// <summary>Flow cells a side of a block tile.</summary>
    private const int WinTile = 32;

    private Planetoid? _wPlanet;
    private CrowdWindowGround? _wb;
    private CrowdWindowGround? _wGround;
    private int _wPhase, _wRow, _wBuildTicks;
    private double _wBuildMs;
    private bool _waitWindow;
    private float[] _wGnd = [];
    private bool[] _wWalk = [], _wBlock = [];
    private byte[] _wMask = [];
    private int[] _wMass = [], _wMassKind = [];
    private float[] _wMassVX = [], _wMassVZ = [];
    private readonly List<ContactShape> _wShapes = new(256);

    /// <summary>A window is being laid (its target: <see cref="WindowTarget"/>).</summary>
    public bool WindowBuilding => _wb != null;

    public Vector3 WindowTarget => _wb?.Frame.O ?? Frame.O;

    /// <summary>The window's ground (the client builds its own from the keyframe's origin).</summary>
    public CrowdWindowGround? WindowGround => _wGround;

    /// <summary>
    /// Sets the crowd up on a round world: sized for <paramref name="capacity"/> particles, nothing ready (<see cref="Ready"/>
    /// false) until the first window is laid by <see cref="BeginWindow"/> and <see cref="StepWindow"/>.
    /// </summary>
    public void SetupWindowed(Map map, Planetoid planet, int capacity)
    {
        Reserve(Math.Min(capacity, ParticleCap));
        if (ReferenceEquals(_setupMap, map) && ReferenceEquals(_wPlanet, planet) && (Windowed || _wb != null))
            return;
        _setupMap = map;
        _wPlanet = planet;
        Frame = default;
        _wb = null;
        _wGround = null;
        _waitWindow = true;
        _sStart = [];
        Y = 0;
        Count = 0;
        MassTotal = 0;
    }

    /// <summary>Starts laying a window centred on the ground under <paramref name="at"/> (a world point); a build under way starts again there.</summary>
    public void BeginWindow(Vector3 at)
    {
        if (_wPlanet is not { } planet)
            return;
        _wb = new CrowdWindowGround(planet, CrowdFrame.At(planet.GroundUnder(at)));
        WindowFloodVersion = planet.EditsIfMade?.FloodVersion ?? 0;
        WindowFloodHash = FloodHash(planet, _wb.Frame.O);
        WindowDugSeq = Dug?.Seq ?? 0; // (what is dug from now on is patched in once it is put in: PatchWindow)
        _wpOn = false;
        _wPhase = 0;
        _wRow = 0;
        _wBuildTicks = 0;
        _wBuildMs = 0;
        var cell = MathF.Max(0.5f, Tuning.FlowCell);
        var side = Math.Clamp((int)MathF.Ceiling(CrowdWindowGround.Half * 2 / cell), 1, 1024);
        var n = side * side;
        if (_wWalk.Length != n)
        {
            _wWalk = new bool[n];
            _wBlock = new bool[n];
            _wMask = new byte[n];
            _wGnd = new float[n];
        }
        Array.Clear(_wBlock);
    }

    /// <summary>
    /// Server, each tick while a window is being laid: one slice of it. True on the tick it is put in (the caller sends
    /// the clients a keyframe).
    /// </summary>
    public bool StepWindow()
    {
        if (_wb is not { } b || _wPlanet is not { } planet)
            return false;
        var t0 = Stopwatch.GetTimestamp();
        var jit0 = System.Runtime.JitInfo.GetCompilationTime(true);
        _wBuildTicks++;
        var cell = MathF.Max(0.5f, Tuning.FlowCell);
        var side = Math.Clamp((int)MathF.Ceiling(CrowdWindowGround.Half * 2 / cell), 1, 1024);
        var min = -CrowdWindowGround.Half;
        var installed = false;
        var phase = _wPhase;
        switch (_wPhase)
        {
            case 0: // the heights and the deep water
                if (b.Step(WindowProbesPerTick, WindowSliceMs))
                {
                    _wPhase = 1;
                    _wRow = 0;
                }
                break;
            case 1: // the trunks and rocks, tile by tile
            {
                var tiles = (side + WinTile - 1) / WinTile;
                var stopAt = t0 + (long)(WindowSliceMs * Stopwatch.Frequency / 1000);
                for (var k = 0; k < WindowTilesPerTick && _wRow < tiles * tiles; k++, _wRow++)
                {
                    if (k > 0 && Stopwatch.GetTimestamp() > stopAt)
                        break; // (a dense forest: the rest next tick)
                    BlockTile(planet, b, side, cell, _wRow % tiles * WinTile, _wRow / tiles * WinTile);
                }
                if (_wRow >= tiles * tiles)
                {
                    _wPhase = 2;
                    _wRow = 0;
                }
                break;
            }
            case 2: // each flow cell's ground and whether it is walkable
            {
                var ground = b.Ground!;
                var dug = planet.EditsIfMade is { Any: true }; // (dug cells take their own ground, not the 4 m heights': a trench narrower than those)
                for (var r = _wRow; r < Math.Min(side, _wRow + WindowRowsPerTick); r++)
                    for (var c = 0; c < side; c++)
                    {
                        float x = min + (c + 0.5f) * cell, z = min + (r + 0.5f) * cell;
                        var k = r * side + c;
                        _wGnd[k] = ground.Sample(x, z);
                        if (dug && planet.IsDugAt(Vector3.Normalize(b.Frame.ToWorld(new Vector3(x, _wGnd[k], z)) - planet.Center)))
                            _wGnd[k] = CellGround(planet, b.Frame, x, z, _wGnd[k]);
                        _wWalk[k] = !_wBlock[k] && !b.DeepAt(x, z) && float.IsFinite(_wGnd[k]);
                    }
                _wRow += WindowRowsPerTick;
                if (_wRow >= side)
                {
                    _wPhase = 3;
                    _wRow = 0;
                }
                break;
            }
            case 3: // each cell's open neighbours (as Setup does)
            {
                for (var r = _wRow; r < Math.Min(side, _wRow + WindowRowsPerTick * 2); r++)
                    for (var c = 0; c < side; c++)
                    {
                        byte m = 0;
                        for (var k = 0; k < 8; k++)
                        {
                            int dc = NDc[k], dr = NDr[k], uc = c + dc, ur = r + dr;
                            if (uc < 0 || ur < 0 || uc >= side || ur >= side || !_wWalk[ur * side + uc])
                                continue;
                            if (dc != 0 && dr != 0 && (!_wWalk[r * side + uc] || !_wWalk[ur * side + c]))
                                continue;
                            if (MathF.Abs(_wGnd[ur * side + uc] - _wGnd[r * side + c]) > MaxSlope * cell * NCost[k])
                                continue;
                            m |= (byte)(1 << k);
                        }
                        _wMask[r * side + c] = m;
                    }
                _wRow += WindowRowsPerTick * 2;
                if (_wRow >= side)
                    _wPhase = 4;
                break;
            }
            default:
                InstallWindow(b, side, cell);
                installed = true;
                break;
        }
        var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        _wBuildMs += ms;
        ms -= (System.Runtime.JitInfo.GetCompilationTime(true) - jit0).TotalMilliseconds; // (the worst slice leaves out one-off JIT, as the tick budget does)
        WindowPhaseMs[Math.Min(phase, 4)] += ms;
        if (!installed && ms > WindowWorstStepMs)
        {
            WindowWorstStepMs = ms;
            WindowWorstPhase = phase;
        }
        return installed;
    }

    /// <summary>The trunks and rocks over one tile of flow cells: every cell a body (a metre over its ground) would be inside one of, grown by a body's clearance, and the cell under each trunk.</summary>
    private void BlockTile(Planetoid planet, CrowdWindowGround b, int side, float cell, int c0, int r0)
    {
        if (planet.Flora is not { } flora)
            return;
        var f = b.Frame;
        var ground = b.Ground!;
        var min = -CrowdWindowGround.Half;
        int c1 = Math.Min(side, c0 + WinTile), r1 = Math.Min(side, r0 + WinTile);
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        for (var r = r0; r <= r1; r += Math.Max(1, r1 - r0))
            for (var c = c0; c <= c1; c += Math.Max(1, c1 - c0))
            {
                float x = min + c * cell, z = min + r * cell;
                var y = ground.Sample(x, z);
                var p0 = f.ToWorld(new Vector3(x, y - 2, z));
                var p1 = f.ToWorld(new Vector3(x, y + 4, z));
                lo = Vector3.Min(lo, Vector3.Min(p0, p1));
                hi = Vector3.Max(hi, Vector3.Max(p0, p1));
            }
        lo -= new Vector3(cell + CurvedFlow.Clearance);
        hi += new Vector3(cell + CurvedFlow.Clearance);
        _wShapes.Clear();
        flora.GatherTrunks(lo, hi, _wShapes);
        var trunks = _wShapes.Count;
        flora.GatherRocks(lo, hi, _wShapes);
        for (var s = 0; s < _wShapes.Count; s++)
        {
            var box = _wShapes[s].Box;
            var l = f.ToLocal(box.Center);
            var reach = MathF.Sqrt(box.Half.X * box.Half.X + box.Half.Z * box.Half.Z + box.Half.Y * box.Half.Y) + CurvedFlow.Clearance;
            int ci = (int)MathF.Floor((l.X - min) / cell), cj = (int)MathF.Floor((l.Z - min) / cell);
            if (s < trunks && ci >= 0 && cj >= 0 && ci < side && cj < side)
                _wBlock[cj * side + ci] = true; // (a trunk always takes its own cell)
            var rc = (int)MathF.Ceiling(reach / cell);
            for (var j = Math.Max(0, cj - rc); j <= Math.Min(side - 1, cj + rc); j++)
                for (var i = Math.Max(0, ci - rc); i <= Math.Min(side - 1, ci + rc); i++)
                {
                    var k = j * side + i;
                    if (_wBlock[k])
                        continue;
                    float x = min + (i + 0.5f) * cell, z = min + (j + 0.5f) * cell;
                    var body = f.ToWorld(new Vector3(x, ground.Sample(x, z) + 1f, z));
                    var d = body - box.Center;
                    if (MathF.Abs(Vector3.Dot(d, box.AxisX)) < box.Half.X + CurvedFlow.Clearance && MathF.Abs(Vector3.Dot(d, box.AxisY)) < box.Half.Y + 0.9f
                        && MathF.Abs(Vector3.Dot(d, box.AxisZ)) < box.Half.Z + CurvedFlow.Clearance)
                        _wBlock[k] = true;
                }
        }
        _wShapes.Clear();
    }

    /// <summary>Puts the laid window in: the particles and the mass carried into its frame, its cells swapped in, the flow field started afresh.</summary>
    private void InstallWindow(CrowdWindowGround b, int side, float cell)
    {
        var t0 = Stopwatch.GetTimestamp();
        var old = Frame;
        var nf = b.Frame;
        var half = CrowdWindowGround.Half;
        var edge = half - cell;
        // The particles: into the new frame (velocities and headings turned with it), held inside its edge.
        if (old.On && Count > 0)
            for (var i = 0; i < Count; i++)
            {
                var w = old.ToWorld(new Vector3(X[i], GroundAt(X[i], Z[i]), Z[i]));
                var l = nf.ToLocal(w);
                var v = nf.DirToLocal(old.DirToWorld(new Vector3(VX[i], 0, VZ[i])));
                var d = nf.DirToLocal(old.DirToWorld(new Vector3(DX[i], 0, DZ[i])));
                if (MathF.Abs(l.X) > edge || MathF.Abs(l.Z) > edge)
                    WindowHeld++;
                X[i] = Math.Clamp(l.X, -edge, edge);
                Z[i] = Math.Clamp(l.Z, -edge, edge);
                (VX[i], VZ[i], DX[i], DZ[i]) = (v.X, v.Z, d.X, d.Z);
                HandLeft[i] = 0; // (a hand-over from the mass ends: the drawing starts afresh)
            }
        // The mass: each cell's count to the new cell its middle falls in (its wounded healed: the wounds are per slot).
        var mn = MassCount.Length;
        var carry = old.On && MassTotal > 0 && mn > 0;
        if (carry)
        {
            if (_wMass.Length != mn)
            {
                _wMass = new int[mn];
                _wMassVX = new float[mn];
                _wMassVZ = new float[mn];
            }
            Array.Clear(_wMass);
            if (MassKind.Length > 0)
            {
                if (_wMassKind.Length != MassKind.Length)
                    _wMassKind = new int[MassKind.Length];
                Array.Clear(_wMassKind);
            }
            Array.Clear(_wMassVX);
            Array.Clear(_wMassVZ);
            for (var c = 0; c < mn; c++)
            {
                if (MassCount[c] == 0)
                    continue;
                float x = MinX + (c % _mCols + 0.5f) * _mCell, z = MinZ + (c / _mCols + 0.5f) * _mCell;
                var l = nf.ToLocal(old.ToWorld(new Vector3(x, GroundAt(x, z), z)));
                if (MathF.Abs(l.X) > edge || MathF.Abs(l.Z) > edge)
                    WindowHeld += MassCount[c];
                l.X = Math.Clamp(l.X, -edge, edge);
                l.Z = Math.Clamp(l.Z, -edge, edge);
                var nc = Math.Clamp((int)((l.Z + half) / _mCell), 0, _mRows - 1) * _mCols + Math.Clamp((int)((l.X + half) / _mCell), 0, _mCols - 1);
                var v = nf.DirToLocal(old.DirToWorld(new Vector3(MassVX[c], 0, MassVZ[c])));
                _wMass[nc] += MassCount[c];
                if (MassKind.Length > 0)
                    for (var s = 0; s < CrowdKinds.Max; s++)
                        _wMassKind[nc * CrowdKinds.Max + s] += MassKind[c * CrowdKinds.Max + s]; // (each type with it)
                _wMassVX[nc] = v.X;
                _wMassVZ[nc] = v.Z;
            }
        }
        // The cells.
        Frame = nf;
        _wGround = b;
        _terrain = b.Ground;
        Y = 0;
        _halfX = _halfZ = half;
        _cell = cell;
        _minX = _minZ = -half;
        _cols = _rows = side;
        var n = side * side;
        (_walk, _wWalk) = (_wWalk, _walk);
        (_nmask, _wMask) = (_wMask, _nmask);
        (_gnd, _wGnd) = (_wGnd, _gnd);
        if (_wWalk.Length != n)
        {
            _wWalk = new bool[n];
            _wMask = new byte[n];
            _wGnd = new float[n];
        }
        if (_cost.Length != n)
        {
            _cost = new float[n];
            _fdx = new float[n];
            _fdz = new float[n];
            _bCost = new float[n];
            _bFdx = new float[n];
            _bFdz = new float[n];
        }
        Array.Fill(_cost, float.PositiveInfinity);
        Array.Clear(_fdx);
        Array.Clear(_fdz);
        _nOff = [-_cols - 1, -_cols, -_cols + 1, -1, 1, _cols - 1, _cols, _cols + 1];
        _flowPhase = 0;
        _flowReady = false;
        var massTotal = MassTotal;
        var hadKinds = MassKind.Length > 0;
        Span<int> kindTotal = stackalloc int[CrowdKinds.Max];
        MassKindTotal.CopyTo(kindTotal);
        SetupGrids(half, half); // (the mass's arrays are made again: same size, all empty)
        if (carry)
        {
            Array.Copy(_wMass, MassCount, Math.Min(mn, MassCount.Length));
            Array.Copy(_wMassVX, MassVX, Math.Min(mn, MassVX.Length));
            Array.Copy(_wMassVZ, MassVZ, Math.Min(mn, MassVZ.Length));
            MassTotal = massTotal;
            if (MassKind.Length > 0 && hadKinds && _wMassKind.Length == MassKind.Length)
            {
                Array.Copy(_wMassKind, MassKind, MassKind.Length);
                kindTotal.CopyTo(MassKindTotal);
            }
            else if (MassKind.Length > 0)
            {
                // (The old mass kept no counts by type: all it held were walkers.)
                for (var c = 0; c < MassCount.Length; c++)
                    MassKind[c * CrowdKinds.Max] = MassCount[c];
                MassKindTotal[0] = MassTotal;
            }
        }
        _waitWindow = false;
        _wb = null;
        WindowGen++;
        WindowMoves++;
        WindowBuildMs = _wBuildMs;
        WindowBuildTicks = _wBuildTicks;
        WindowInstallMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
    }

    /// <summary>The ground straight under the frame's (x, z), probed from a little over <paramref name="guess"/>: a flow cell's own, where it is dug.</summary>
    private static float CellGround(Planetoid planet, CrowdFrame f, float x, float z, float guess)
    {
        var g = planet.GroundUnder(f.ToWorld(new Vector3(x, guess + CrowdWindowGround.ProbeOver, z)));
        var y = Vector3.Dot(g - f.O, f.U);
        return float.IsFinite(y) ? y : guess;
    }

    /// <summary>Where the ground was dug and filled lately (the Game's; terrain brief J), and the note the window has caught up to.</summary>
    public DugNotes? Dug;

    public long WindowDugSeq;

    /// <summary>Digs patched into the window, flow cells and height points probed again (log, check).</summary>
    public long WindowDugPatches, WindowDugCells;

    /// <summary>The most flow cells and height points a tick probes again for digs (the rest next tick).</summary>
    public const int PatchCellsPerTick = 1500;

    /// <summary>A note's square is patched in strips this deep (m), so a big one (a crater's, a sliced crater's every band) goes over several ticks.</summary>
    public const float PatchStrip = 8f;

    private bool _wpOn;
    private float _wpX0, _wpX1, _wpZ, _wpZ1;

    /// <summary>
    /// Server, each tick with a window in use: the digs and fills since it last looked (<see cref="Dug"/>), patched into it
    /// in place, up to <see cref="PatchCellsPerTick"/> probes a tick, a strip of a note's square at a time: the height
    /// points (the crowd stands on them, so a fill lifts it and a pit lowers it), each flow cell's own ground, whether it is
    /// walkable and its open neighbours (a step too steep is a wall: a ditch or a bank's face holds the crowd as a hill
    /// does). The flow field takes them at its next refresh. A window further behind than the notes keep is laid again.
    /// True when one was begun again.
    /// </summary>
    public bool PatchWindow()
    {
        if (Dug is not { } dug || !Windowed || _wb != null || _wPlanet is not { } planet || _wGround is not { } wg || WindowDugSeq >= dug.Seq && !_wpOn)
            return false;
        if (dug.Seq - WindowDugSeq > DugNotes.Size)
        {
            _wpOn = false;
            BeginWindow(Frame.O);
            return true;
        }
        var budget = PatchCellsPerTick;
        var f = Frame;
        var half = CrowdWindowGround.Half;
        while (budget > 0)
        {
            if (!_wpOn)
            {
                if (WindowDugSeq >= dug.Seq)
                    break;
                if (!dug.TryGet(WindowDugSeq++, out var at, out var reach))
                    continue;
                var l = f.ToLocal(at);
                if (MathF.Abs(l.X) > half + reach || MathF.Abs(l.Z) > half + reach || MathF.Abs(l.Y) > 200f + reach)
                    continue; // (outside the window)
                WindowDugPatches++;
                (_wpX0, _wpX1, _wpZ, _wpZ1) = (l.X - reach, l.X + reach, l.Z - reach, l.Z + reach);
                _wpOn = true;
            }
            var zb = MathF.Min(_wpZ + PatchStrip, _wpZ1);
            budget -= wg.Reprobe(_wpX0, _wpZ, _wpX1, zb);
            budget -= PatchCells(planet, wg, _wpX0, _wpZ, _wpX1, zb);
            _wpZ = zb;
            _wpOn = zb < _wpZ1;
        }
        return false;
    }

    /// <summary>The flow cells over a square of the window probed again, and the open neighbours of those and the ring round them. Returns the cells probed.</summary>
    private int PatchCells(Planetoid planet, CrowdWindowGround wg, float x0, float z0, float x1, float z1)
    {
        var cell = _cell;
        int c0 = Math.Clamp((int)MathF.Floor((x0 - _minX) / cell), 0, _cols - 1), c1 = Math.Clamp((int)MathF.Floor((x1 - _minX) / cell), 0, _cols - 1);
        int r0 = Math.Clamp((int)MathF.Floor((z0 - _minZ) / cell), 0, _rows - 1), r1 = Math.Clamp((int)MathF.Floor((z1 - _minZ) / cell), 0, _rows - 1);
        var n = 0;
        for (var r = r0; r <= r1; r++)
            for (var c = c0; c <= c1; c++)
            {
                float x = _minX + (c + 0.5f) * cell, z = _minZ + (r + 0.5f) * cell;
                var k = r * _cols + c;
                var y = CellGround(planet, Frame, x, z, _gnd[k]);
                if (MathF.Abs(y - _gnd[k]) > 0.2f)
                    _walk[k] = float.IsFinite(y) && !wg.DeepAt(x, z) && !(k < _wBlock.Length && _wBlock[k]); // (a trunk's or a rock's cell stays blocked: _wBlock is the window in use's until the next is begun, and nothing is patched while one is laid)
                _gnd[k] = y;
                n++;
            }
        for (var r = Math.Max(0, r0 - 1); r <= Math.Min(_rows - 1, r1 + 1); r++)
            for (var c = Math.Max(0, c0 - 1); c <= Math.Min(_cols - 1, c1 + 1); c++)
            {
                byte m = 0;
                for (var k = 0; k < 8; k++)
                {
                    int dc = NDc[k], dr = NDr[k], uc = c + dc, ur = r + dr;
                    if (uc < 0 || ur < 0 || uc >= _cols || ur >= _rows || !_walk[ur * _cols + uc])
                        continue;
                    if (dc != 0 && dr != 0 && (!_walk[r * _cols + uc] || !_walk[ur * _cols + c]))
                        continue;
                    if (MathF.Abs(_gnd[ur * _cols + uc] - _gnd[r * _cols + c]) > MaxSlope * cell * NCost[k])
                        continue;
                    m |= (byte)(1 << k);
                }
                _nmask[r * _cols + c] = m;
            }
        WindowDugCells += n;
        return n;
    }

    /// <summary>The flood (PlanetEditsWater.cs) as it was when the window in use, or the one being laid, was begun: its version and the hash of the flooded columns under the window.</summary>
    public int WindowFloodVersion;

    public ulong WindowFloodHash;

    /// <summary>The flooded columns within a window's reach of <paramref name="o"/> (its corners and a little), as a hash; 0 for none.</summary>
    public static ulong FloodHash(Planetoid planet, Vector3 o)
    {
        if (planet.EditsIfMade is not { Wet: true } e || e.Flooded.Count == 0)
            return 0;
        var d = Vector3.Normalize(o - planet.Center);
        return e.FloodHashWithin(d.X, d.Y, d.Z, Math.Cos(Math.Min(CrowdWindowGround.Half * 1.5 / planet.Radius, Math.PI)));
    }

    /// <summary>
    /// Server, now and then: has a pit under the window flooded or drained since it was begun (its deep-water walls are
    /// laid once)? Then a new one is laid at the same spot while this one carries on. True when one was begun.
    /// </summary>
    public bool WindowFloodStale()
    {
        if (!Windowed || _wb != null || _wPlanet is not { } planet || planet.EditsIfMade is not { } e || e.FloodVersion == WindowFloodVersion)
            return false;
        var hash = FloodHash(planet, Frame.O);
        if (hash == WindowFloodHash)
        {
            WindowFloodVersion = e.FloodVersion;
            return false;
        }
        BeginWindow(Frame.O);
        return true;
    }

    /// <summary>Does the window (built, or being built) hold the world point <paramref name="w"/>, at least <paramref name="margin"/> m inside its edge?</summary>
    public bool WindowHolds(Vector3 w, float margin)
    {
        var f = Windowed ? Frame : _wb?.Frame ?? default;
        if (!f.On)
            return false;
        var l = f.ToLocal(w);
        var e = CrowdWindowGround.Half - margin;
        return MathF.Abs(l.X) < e && MathF.Abs(l.Z) < e;
    }
}
