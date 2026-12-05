using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Blasting (terrain brief G; docs/sandbox/TERRAIN-DIGGING.md "Blasting"), the server's side. A crater in rock leaves most of the stone it
/// broke as loose rubble in its floor (<see cref="CraterDig"/>): the crater's op, then one <see cref="DigKind.FillStone"/> op, a lens laid at
/// the crater's floor holding <see cref="DiggingTable.RubbleShare"/> of the stone the crater measured. Both go through <see cref="Dig"/>, so they
/// are logged, sent and saved like any op and nothing new is on the wire. Rubble is laid ground, so a bucket loads it at loose ground's ease
/// (GroundHardness.cs). A Blast Charge fired down a drill hole (ConstructBlastCharges.cs) blasts out at the hole's collar and digs its crater at
/// the charge, leaving <see cref="DiggingTable.HoleRubbleShare"/>: rock broken in place, ready for a shovel. Ore in the blast stays ore in the
/// deposit's count (a blast takes none of it; digging the rubble over an ore body gives ore as any dig there does).
/// </summary>
public sealed partial class Game
{
    /// <summary>Craters bigger than this (m) leave no rubble: the measures of their lens would cost a tick too much (a bomb's 60 m crater).</summary>
    public const float RubbleMaxCrater = 8f;

    /// <summary>The rubble lens is at most this many crater radii across (its ball's radius), and is sized in at most this many measures.</summary>
    private const float RubbleMaxSpread = 1.6f;
    private const int RubbleMeasures = 3;

    /// <summary>Less rubble than this (m3) isn't laid.</summary>
    public const float MinRubble = 0.05f;

    /// <summary>The rubble lens's ball sits this share of its radius under the crater's floor (its cap above the floor is the heap).</summary>
    private const float RubbleSink = 0.5f;

    /// <summary>A charge's blast is going off at a hole's collar: its crater is dug at the charge instead (SandboxBlast leaves the ground).</summary>
    private bool _blastKeepsGround;

    /// <summary>Rubble lenses laid, and their cubic metres (the perf window, a check).</summary>
    public int RubbleLaid;
    public float RubbleVolume, RubbleWorstMs;

    /// <summary>
    /// Server: a blast's crater of <paramref name="radius"/> at <paramref name="at"/>, then <paramref name="share"/> of the stone it broke laid back
    /// in its floor as loose rubble (none for a crater under <see cref="DiggingTable.RubbleMinCrater"/> or over <see cref="RubbleMaxCrater"/>).
    /// Returns the crater's columns changed.
    /// </summary>
    internal int CraterDig(Vector3 at, float radius, float share)
    {
        if (IsServer && TerrainDigLive)
        {
            if (CraterColumns(radius) > BandColumns && BandCrater(at, radius, 0))
                return 0; // (too many columns for a tick: a band a tick, as a massive blast's: GameSandboxMegaBlast.cs; too big for rubble)
            if (World.Map.Terrain == null && World.Map.Planetoid is { } pl && !pl.TilesMadeAround(at, CraterReach(radius)) && QueueCrater(at, radius, share))
                return 0; // (the planet's ground there not made yet: a worker makes it, the crater is dug once it is: CraterWaitTick)
        }
        return CraterDigNow(at, radius, share);
    }

    /// <summary>How far from its middle a crater and its rubble read the ground (m).</summary>
    private static float CraterReach(float radius) => radius * RubbleMaxSpread + 1f;

    private struct WaitingCrater
    {
        public Vector3 At;
        public float Radius, Share;
        public int Ticks;
        public object? Ground; // (the dug ground it was for: another map's, or the ground made again, drops it)
    }

    /// <summary>Craters waiting for their ground to be made, at most (more are dug at once).</summary>
    public const int MaxWaitingCraters = 16;

    /// <summary>A crater waits at most this many ticks for a worker to make its ground; then it is dug anyway (logged).</summary>
    public const int CraterWaitMax = 120;

    private readonly WaitingCrater[] _craterWait = new WaitingCrater[MaxWaitingCraters];
    private int _craterWaitCount;
    private Task? _craterWarm;

    /// <summary>Craters dug after waiting for their ground (a check), and those that waited past <see cref="CraterWaitMax"/>.</summary>
    public int CratersWaited, CratersWaitedOut;

    /// <summary>Craters still waiting for their ground.</summary>
    public int CratersWaiting => _craterWaitCount;

    private bool QueueCrater(Vector3 at, float radius, float share)
    {
        if (_craterWaitCount >= MaxWaitingCraters)
            return false;
        _craterWait[_craterWaitCount++] = new WaitingCrater { At = at, Radius = radius, Share = share, Ground = DigGround };
        CraterWaitTick(warmOnly: true);
        return true;
    }

    /// <summary>
    /// Server, each tick (terrain brief P): the first crater waiting for its ground is dug once a worker has made the planet's
    /// tiles under it (one a tick); until then the worker is set on them. A blast where nobody stood made those tiles in the
    /// tick that dug it, a few ms each (9.6 ms for a 6 m blast on the Windows PC).
    /// </summary>
    private void CraterWaitTick(bool warmOnly = false)
    {
        if (_craterWaitCount == 0)
            return;
        if (World.Map.Planetoid is not { } pl || World.Map.Terrain != null || !TerrainDigLive)
        {
            Console.WriteLine($"[dig] {_craterWaitCount} crater(s) waiting for their ground dropped: the map changed or digging is off");
            _craterWaitCount = 0; // (another map, or digging off: the craters are dropped with the ground they were for)
            return;
        }
        ref var head = ref _craterWait[0];
        if (!ReferenceEquals(head.Ground, DigGround))
        {
            Console.WriteLine($"[dig] {_craterWaitCount} crater(s) waiting for their ground dropped: the ground they were for is gone");
            _craterWaitCount = 0; // (the ground it was for is gone: so is every crater after it)
            return;
        }
        var reach = CraterReach(head.Radius);
        if (!warmOnly && (pl.TilesMadeAround(head.At, reach) || ++head.Ticks > CraterWaitMax))
        {
            var c = head;
            for (var k = 1; k < _craterWaitCount; k++)
                _craterWait[k - 1] = _craterWait[k];
            _craterWaitCount--;
            CratersWaited++;
            if (c.Ticks > CraterWaitMax)
            {
                CratersWaitedOut++;
                Console.WriteLine($"[dig] a {c.Radius:0.0} m crater waited {CraterWaitMax} ticks for its ground to be made: dug anyway");
            }
            CraterDigNow(c.At, c.Radius, c.Share);
            return;
        }
        if (_craterWarm is { IsCompleted: false })
            return;
        _craterWarm = WarmTiles(pl, head.At, reach);
    }

    /// <summary>A worker making <paramref name="pl"/>'s tiles round <paramref name="at"/> (Planetoid.MakeTile is safe from any thread). Its own
    /// method: a lambda in <see cref="CraterWaitTick"/> would capture its locals and allocate on every tick, waiting or not.</summary>
    private static Task WarmTiles(Planetoid pl, Vector3 at, float reach) => Task.Run(() => pl.MakeTilesAround(at, reach));

    /// <summary>
    /// Every waiting crater dug now (a check that reads the ground straight after a blast): its ground made by a worker while
    /// this thread waits, so this thread's CPU time is what the tick that digs it would cost.
    /// </summary>
    internal void FinishWaitingCraters()
    {
        _craterWarm?.Wait();
        for (var k = 0; k < _craterWaitCount; k++)
        {
            var c = _craterWait[k];
            if (World.Map.Planetoid is { } pl)
                WarmTiles(pl, c.At, CraterReach(c.Radius)).Wait();
            CratersWaited++;
            CraterDigNow(c.At, c.Radius, c.Share);
        }
        _craterWaitCount = 0;
    }

    private int CraterDigNow(Vector3 at, float radius, float share)
    {
        var op = new DigOp(DigKind.Crater, at, radius).Quantised;
        var t = DiggingTable.Current;
        var stone = 0f;
        if (DigGround is { } g && share > 0 && op.Radius >= t.RubbleMinCrater && op.Radius <= RubbleMaxCrater && IsServer && TerrainDigLive)
        {
            Span<float> vol = stackalloc float[(int)GroundKind.COUNT];
            GroundHardness.Measure(g, in op, t, vol, 0, out _);
            stone = vol[(int)GroundKind.Stone] * share; // (native stone and stone rubble broken again; dirt and sand are thrown out)
        }
        var changed = Dig(op);
        if (changed > 0 && stone >= MinRubble)
            LayRubble(DigGround!, in op, stone);
        return changed;
    }

    /// <summary>
    /// A lens of loose stone of about <paramref name="volume"/> m3 in <paramref name="crater"/>'s floor: a fill ball sunk half its radius under
    /// the floor, sized from a flat floor's cap and corrected by measuring (at most <see cref="RubbleMeasures"/>, bounded by <see cref="RubbleMaxCrater"/>).
    /// </summary>
    private void LayRubble(IDigGround g, in DigOp crater, float volume)
    {
        var t0 = SelfTest.ThreadCpu.NowMs(); // (the thread's own CPU, less one-off JIT: a check on a busy box isn't the tick's cost)
        var j0 = System.Runtime.JitInfo.GetCompilationTime(true);
        var t = DiggingTable.Current;
        var down = -GravityFrames.UpAt(crater.At); // (a planetoid's: towards its centre)
        var floor = crater.At + down * (crater.Radius * TerrainEdits.CraterDepth);
        // A cap of height (1 - k) r on a ball of radius r holds pi h^2 (3r - h) / 3: with k = 0.5, 0.654 r^3 over a flat floor.
        var h = 1 - RubbleSink;
        var perCube = MathF.PI * h * h * (3 - h) / 3;
        var most = crater.Radius * RubbleMaxSpread;
        var rf = Math.Clamp(MathF.Cbrt(volume / perCube), 0.3f, most);
        Span<float> vol = stackalloc float[(int)GroundKind.COUNT];
        var op = default(DigOp);
        var got = 0f;
        for (var pass = 0; pass < RubbleMeasures; pass++)
        {
            op = new DigOp(DigKind.FillStone, floor + down * (RubbleSink * rf), rf).Quantised;
            got = g.Measure(in op, t.Ground, t.StoneDepth, vol);
            if (got <= 1e-3f || MathF.Abs(got - volume) <= volume * 0.1f || pass == RubbleMeasures - 1)
                break;
            var next = Math.Clamp(rf * MathF.Cbrt(volume / got), 0.3f, most); // (the bowl's walls rise round the floor: the cap holds less than on the flat)
            if (MathF.Abs(next - rf) < 0.05f)
                break;
            rf = next;
        }
        RubbleWorstMs = MathF.Max(RubbleWorstMs, (float)(SelfTest.ThreadCpu.NowMs() - t0 - (System.Runtime.JitInfo.GetCompilationTime(true) - j0).TotalMilliseconds));
        if (got < MinRubble)
            return;
        if (FillBuries(g, in op) is { } why)
        {
            Console.WriteLine($"[dig] rubble of {volume:0.0} m3 left out at {crater.At.X:0.0},{crater.At.Y:0.0},{crater.At.Z:0.0}: {why}");
            return;
        }
        if (Dig(op) == 0)
            return;
        RubbleLaid++;
        RubbleVolume += got;
    }

    void IConstructTargets.ChargeBlast(Vector3 at, Vector3 mouth, PropBreakable blast, float rubbleShare, Construct? by)
    {
        if (!IsServer)
            return;
        var credit = by != null && by.Owner != 255 && Players.TryGetValue(by.Owner, out var o) ? o : null;
        _blastKeepsGround = true;
        try
        {
            PropExplode(mouth, blast, credit, env: credit == null, SandboxNow); // (the players, props, parts and fireball at the hole's mouth)
        }
        finally
        {
            _blastKeepsGround = false;
        }
        if (TerrainDigLive && blast.ExplodeCrater > 0)
            CraterDig(at, Math.Clamp(blast.ExplodeCrater, CraterMin, BigCraterMax), rubbleShare);
    }
}
