using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Loose ground slumps (docs/sandbox/TERRAIN-DIGGING.md "Slumping"; numbers under "slump" in Constructs/Digging.json). The server keeps a
/// small queue of spots round recent ops and looks over them a few columns a tick: two columns a step apart whose tops stand steeper than the
/// angle of repose of what the upper one is made of (dug dirt, sand, dirt laid as fill), and steeper than the ground as built stood there,
/// move ground downhill: a small <see cref="DigKind.Scoop"/> off the upper edge and a fill of the same kind and volume at the foot, both
/// through <see cref="Dig"/>, so every peer gets the same ops and nothing new is on the wire. Stone holds a face, and so does ground nobody
/// dug (the steepness must be the digging's). What a fill comes short of is owed to the next one of its kind, so volume is kept. A move
/// never fills onto a player or a body, nor takes ground from under one (<see cref="SlumpBlocked"/>, <see cref="FillBuries"/>'s rule by a body's whole box). Moves come out of the scoops' op budget
/// (<see cref="ConstructWorld.ScoopOps"/>), at most <c>slump.movesPerStep</c> a scoop step, and stop at the slump's own share of the log.
/// </summary>
public sealed partial class Game
{
    /// <summary>Most spots the slump looks over at once (a full queue drops what moves note and makes room for real ops by the oldest).</summary>
    public const int SlumpQueueMax = 64;

    /// <summary>Biggest spot a single op notes (a 60 m crater and its rim).</summary>
    public const float SlumpSpotMax = 72f;

    /// <summary>How far under the foot's top a fill's ball sits, as a share of its radius.</summary>
    public const float SlumpSink = 0.4f;

    /// <summary>Most volume (cubic metres of a kind) the slump carries from fills that came short to the next one.</summary>
    public const float SlumpOwedMax = 8f;

    private struct SlumpSpot
    {
        public Vector3 At, E1, E2;
        public float Radius;
        public int Cursor, Side;
        public byte Passes;
        public bool Moved;
    }

    private readonly SlumpSpot[] _slumpSpots = new SlumpSpot[SlumpQueueMax];
    private readonly float[] _slumpOwed = new float[(int)GroundKind.COUNT];
    private int _slumpCount, _slumpNext, _slumpAt, _slumpTicks, _slumpMoves;
    private bool _slumping;
    private object? _slumpGround;

    /// <summary>Moves made this match (a look at how much has slumped).</summary>
    public int SlumpMoves { get; private set; }

    /// <summary>Spots waiting (the perf window and a test run).</summary>
    public int SlumpSpots => _slumpCount;

    /// <summary>Server: an op that changed the ground notes its spot (from <see cref="Dig"/>; the slump's own moves note theirs themselves).</summary>
    private void NoteSlump(in DigOp op)
    {
        if (_slumping || op.Kind == DigKind.PitBlock || !DiggingTable.Current.SlumpOn)
            return;
        var at = op.At;
        var r = op.Radius;
        if (GroundShape.HasTo(op.Kind))
        {
            at = (op.At + op.To) * 0.5f;
            r += Vector3.Distance(op.At, op.To) * 0.5f;
        }
        AddSlumpSpot(at, MathF.Min(r + 2f * DiggingTable.Current.SlumpStep, SlumpSpotMax), real: true);
    }

    private void AddSlumpSpot(Vector3 at, float radius, bool real)
    {
        var g = DigGroundIfMade;
        if (!ReferenceEquals(g, _slumpGround))
        {
            _slumpCount = 0; // (another map's ground, or the ground made again: the old spots mean nothing)
            _slumpGround = g;
        }
        for (var i = 0; i < _slumpCount; i++)
        {
            ref var s = ref _slumpSpots[i];
            if (s.Radius >= radius && Vector3.DistanceSquared(s.At, at) <= 1f)
            {
                // The same place again. A new op there (a sliced crater's next band, a rig's next bite): look over it from the start; a
                // move there: one more pass once this one is done.
                if (real)
                {
                    s.Cursor = 0;
                    s.Passes = 0;
                }
                else
                    s.Moved = true;
                return;
            }
        }
        int k;
        if (_slumpCount < SlumpQueueMax)
            k = _slumpCount++;
        else if (real)
            k = _slumpNext++ % SlumpQueueMax;
        else
            return;
        var up = Vector3.UnitY;
        if (World.Map.Terrain == null && World.Map.Planetoid is { } pl)
        {
            var rel = at - pl.Center;
            up = rel.LengthSquared() > 1e-6f ? Vector3.Normalize(rel) : Vector3.UnitY;
        }
        var e1 = Vector3.Cross(up, MathF.Abs(up.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
        e1 = Vector3.Normalize(e1);
        _slumpSpots[k] = new SlumpSpot { At = at, E1 = e1, E2 = Vector3.Cross(e1, up), Radius = radius };
    }

    /// <summary>Server, each tick: looks over the queued spots a slice at a time and moves ground where it stands too steep.</summary>
    private void SlumpTick()
    {
        if (++_slumpTicks >= ConstructScoops.Every)
        {
            _slumpTicks = 0;
            _slumpMoves = 0;
        }
        if (_slumpCount == 0 || !IsServer || !TerrainDigLive)
            return;
        var table = DiggingTable.Current;
        if (!table.SlumpOn)
        {
            _slumpCount = 0;
            return;
        }
        if (DigGroundIfMade is not { } g || !ReferenceEquals(g, _slumpGround) || g.Ops.Count >= table.SlumpLogCap)
            return; // (the queue keeps: the log may have room again once it folds)
        var budget = table.SlumpScanPerTick;
        var step = table.SlumpStep;
        while (budget > 0 && _slumpCount > 0)
        {
            var i = _slumpAt % _slumpCount;
            ref var s = ref _slumpSpots[i];
            var half = (int)MathF.Ceiling(s.Radius / step);
            var n = 2 * half + 1;
            var r2 = (s.Radius / step) * (s.Radius / step);
            var blocked = false;
            while (budget > 0 && s.Cursor < n * n)
            {
                int ix = s.Cursor % n - half, iz = s.Cursor / n - half;
                if (ix * ix + iz * iz > r2)
                {
                    s.Cursor++;
                    continue;
                }
                budget--;
                var shift = (s.Passes & 1) * 0.5f; // (every other pass looks between the last one's points)
                var r = SlumpAt(g, table, s.At + s.E1 * ((ix + shift) * step) + s.E2 * ((iz + shift) * step), s.E1, s.E2, step, ref s.Side);
                if (r < 0)
                {
                    blocked = true; // (too steep here, but no move left this step: look again here next tick)
                    break;
                }
                if (r > 0)
                    s.Moved = true;
                s.Cursor++;
                s.Side = 0;
            }
            if (blocked)
                return;
            if (s.Cursor >= n * n)
            {
                if ((s.Moved || s.Passes == 0) && s.Passes < table.SlumpPasses) // (a second pass always, between the first one's points)
                {
                    s.Cursor = 0;
                    s.Passes++;
                    s.Moved = false;
                }
                else
                {
                    _slumpSpots[i] = _slumpSpots[--_slumpCount];
                    continue;
                }
            }
            _slumpAt = i + 1;
        }
    }

    /// <summary>
    /// The solid ground over <paramref name="floor"/> (a level along <paramref name="up"/>) in the columns within <paramref name="r"/> of
    /// <paramref name="at"/> (padded by a column), in cubic metres: what an op there changed is this before less this after. Each column is
    /// read at its middle, dug or as built, the way the ground itself makes it when touched.
    /// </summary>
    private static float SlumpSolid(Vector3 at, Vector3 up, float r, float floor)
    {
        var v = 0f;
        if (World.Map.Terrain is { } t)
        {
            var e = t.Edits;
            var size = e.Size;
            e.ColumnOf(at.X - r - size, at.Z - r - size, out var ci0, out var cj0);
            e.ColumnOf(at.X + r + size, at.Z + r + size, out var ci1, out var cj1);
            for (var cj = cj0; cj <= cj1; cj++)
            for (var ci = ci0; ci <= ci1; ci++)
            {
                float x = t.OriginX + (ci + 0.5f) * size, z = t.OriginZ + (cj + 0.5f) * size;
                if (e.TryColumn(x, z, out var sp))
                    v += SpanSolid(sp, floor);
                else
                {
                    var kind = t.Column(x, z, out var fl, out var ceiling, out var top, out var hollow);
                    v += kind == TerrainVoids.Open ? MathF.Max(0, fl - floor)
                        : kind == TerrainVoids.Cave && hollow ? MathF.Max(0, fl - floor) + MathF.Max(0, top - MathF.Max(ceiling, floor))
                        : MathF.Max(0, top - floor);
                }
            }
            return v * size * size;
        }
        if (World.Map.Planetoid is not { } pl || pl.EditsIfMade is not { } pe)
            return 0;
        var step = (float)pe.Size;
        var e1 = Vector3.Normalize(Vector3.Cross(up, MathF.Abs(up.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var e2 = Vector3.Cross(e1, up);
        var n = (int)MathF.Ceiling((r + step) / step);
        for (var j = -n; j <= n; j++)
        for (var i = -n; i <= n; i++)
        {
            var q = at + e1 * (i * step) + e2 * (j * step) - pl.Center;
            var d = q.Length();
            if (d < 1f)
                continue;
            pe.ColumnAt(q.X / d, q.Y / d, q.Z / d, out var f, out var ci, out var cj);
            pe.ColDir(f, ci, cj, out var x, out var y, out var z);
            if (pe.TryColumn(x, y, z, out var sp))
                v += SpanSolid(sp, floor);
            else
                v += MathF.Max(0, (float)(pl.SurfaceRadius(new Vector3((float)x, (float)y, (float)z), out _) - pl.Radius) - floor);
        }
        return v * step * step;
    }

    /// <summary>A point's height as the ground's columns count it: Y on flat ground, its altitude over a planetoid's radius.</summary>
    private static float SlumpHeight(Vector3 p) =>
        World.Map.Terrain == null && World.Map.Planetoid is { } pl ? (float)((p - pl.Center).Length() - pl.Radius) : p.Y;

    private static float SpanSolid(ReadOnlySpan<float> sp, float floor)
    {
        var v = 0f;
        for (var k = 0; k + 1 < sp.Length; k += 2)
            v += MathF.Max(0, sp[k + 1] - MathF.Max(sp[k], floor));
        return v;
    }

    /// <summary>
    /// Would a fill there put ground on a live player or into a body? <see cref="FillBuries"/>'s rule, cheaper and coarser, for a step that
    /// asks many times a tick: a body counts by its whole box, not part by part, and nothing is allocated.
    /// </summary>
    private bool SlumpBlocked(IDigGround g, in DigOp op)
    {
        var r = World.PlayerRadius;
        foreach (var p in Players.Values)
        {
            if (!p.Alive)
                continue;
            var head = p.Position + GravityFrames.UpAt(p.Position) * World.HeightOf(p.Sim.Stance);
            if (g.FillTouches(in op, Vector3.Min(p.Position, head) - new Vector3(r), Vector3.Max(p.Position, head) + new Vector3(r)))
                return true;
        }
        var reach = 2 * op.Radius;
        foreach (var c in Constructs.Bodies)
        {
            c.WorldBounds(out var bmin, out var bmax);
            if (bmin.X > op.At.X + reach || bmax.X < op.At.X - reach || bmin.Z > op.At.Z + reach || bmax.Z < op.At.Z - reach || bmin.Y > op.At.Y + reach || bmax.Y < op.At.Y - reach)
                continue;
            if (g.FillTouches(in op, bmin, bmax))
                return true;
        }
        return false;
    }

    /// <summary>Forgets every spot (the ground a fresh world digs for itself, its caves, doesn't slump).</summary>
    internal void SlumpForget() => _slumpCount = 0;

    /// <summary>The highest top of the ground at a point (along its up), the top as built there, whether its column is dug or filled, and the point on that top.</summary>
    private static bool SlumpTop(IDigGround g, Vector3 q, out float top, out float built, out bool touched, out Vector3 onTop, out Vector3 up)
    {
        if (World.Map.Terrain is { } t)
        {
            up = Vector3.UnitY;
            var e = t.EditsIfMade;
            touched = e != null && e.TryColumn(q.X, q.Z, out var spans) && spans.Length > 0;
            top = touched && e!.TryColumn(q.X, q.Z, out var sp) ? TerrainEdits.Top(sp) : t.BaseGroundTop(q.X, q.Z);
            onTop = new Vector3(q.X, top, q.Z);
        }
        else if (World.Map.Planetoid is { } pl)
        {
            var rel = q - pl.Center;
            var d = rel.Length();
            if (d < 1f)
            {
                top = built = 0;
                touched = false;
                onTop = up = default;
                return false;
            }
            up = rel / d;
            var e = pl.EditsIfMade;
            touched = e != null && e.TryColumn(up.X, up.Y, up.Z, out var spans) && spans.Length > 0;
            top = touched && e!.TryColumn(up.X, up.Y, up.Z, out var sp) ? sp[^1] : (float)(pl.SurfaceRadius(up, out _) - pl.Radius);
            onTop = new Vector3((float)(pl.Cx + up.X * (pl.Radius + top)), (float)(pl.Cy + up.Y * (pl.Radius + top)), (float)(pl.Cz + up.Z * (pl.Radius + top)));
        }
        else
        {
            top = built = 0;
            touched = false;
            onTop = up = default;
            return false;
        }
        built = touched ? top - g.AboveBuilt(onTop) : top;
        return true;
    }

    /// <summary>
    /// Looks at one column against its neighbours a step along <paramref name="e1"/>, <paramref name="e2"/> and the two diagonals, from
    /// <paramref name="side"/> on. Returns 1 when it moved ground, 0 when nothing there is too steep, -1 when something is but no move is left
    /// this scoop step (<paramref name="side"/> then says where to start again).
    /// </summary>
    private int SlumpAt(IDigGround g, DiggingTable table, Vector3 q, Vector3 e1, Vector3 e2, float step, ref int side)
    {
        if (!SlumpTop(g, q, out var hA, out var bA, out var tA, out var pA, out var upA))
            return 0;
        var tanMin = MathF.Tan(MathF.Min(table.SlumpSand, MathF.Min(table.SlumpDirt, table.SlumpFill)) * (MathF.PI / 180f));
        for (; side < 4; side++)
        {
            var off = side switch { 0 => e1, 1 => e2, 2 => e1 + e2, _ => e1 - e2 } * step;
            var dist = side < 2 ? step : step * MathF.Sqrt(2f);
            if (!SlumpTop(g, q + off, out var hB, out var bB, out var tB, out var pB, out var upB) || !(tA || tB))
                continue; // (ground nobody dug or filled holds whatever its face)
            var aHigh = hA >= hB;
            float hH = aHigh ? hA : hB, hL = aHigh ? hB : hA, bH = aHigh ? bA : bB, bL = aHigh ? bB : bA;
            var dh = hH - hL;
            var builtRise = MathF.Max(0f, bH - bL);
            if (dh - MathF.Max(tanMin * dist, builtRise) < table.SlumpMinExcess)
                continue;
            var r = SlumpMove(g, table, aHigh ? pA : pB, aHigh ? upA : upB, aHigh ? pB : pA, aHigh ? upB : upA, dh, dist, hH - bH, builtRise);
            if (r != 0)
                return r;
        }
        return 0;
    }

    /// <summary>One move from the high column's top <paramref name="hi"/> down to the low one's <paramref name="lo"/>: 1 moved, 0 nothing to move (it holds), -1 no move left this step.</summary>
    private int SlumpMove(IDigGround g, DiggingTable table, Vector3 hi, Vector3 upHi, Vector3 lo, Vector3 upLo, float dh, float dist, float overBuilt, float builtRise)
    {
        Span<float> kinds = stackalloc float[(int)GroundKind.COUNT];
        var across = lo - hi;
        across -= upHi * Vector3.Dot(across, upHi); // (along the ground)
        var edge = hi + across * 0.35f; // (the scoop takes the step's edge, not a dent in its top)
        var tanMin = MathF.Tan(MathF.Min(table.SlumpSand, MathF.Min(table.SlumpDirt, table.SlumpFill)) * (MathF.PI / 180f));
        var excess = dh - MathF.Max(tanMin * dist, builtRise);
        var scoop = new DigOp(DigKind.Scoop, edge, Math.Clamp(excess * 0.5f, table.SlumpMinRadius, table.SlumpMaxRadius)).Quantised;
        kinds.Clear();
        var v = g.Measure(in scoop, table.Ground, table.StoneDepth, kinds);
        if (!(v > 1e-3f) || kinds[(int)GroundKind.Stone] >= 0.5f * v)
            return 0; // (stone holds a face)
        var kind = kinds[(int)GroundKind.Sand] > kinds[(int)GroundKind.Dirt] ? GroundKind.Sand : GroundKind.Dirt;
        var angle = kind == GroundKind.Sand ? table.SlumpSand : overBuilt > 0.05f ? table.SlumpFill : table.SlumpDirt;
        excess = dh - MathF.Max(MathF.Tan(angle * (MathF.PI / 180f)) * dist, builtRise);
        if (excess < table.SlumpMinExcess)
            return 0;
        var r = Math.Clamp(excess * 0.5f, table.SlumpMinRadius, table.SlumpMaxRadius);
        if (MathF.Abs(r - scoop.Radius) > 0.01f)
        {
            scoop = scoop with { Radius = r };
            scoop = scoop.Quantised;
            kinds.Clear();
            v = g.Measure(in scoop, table.Ground, table.StoneDepth, kinds);
            if (!(v > 1e-3f))
                return 0;
        }
        // Ground holds under a player or a body standing on it, as it never fills onto one.
        if (SlumpBlocked(g, scoop with { Kind = DigKind.FillDirt }))
            return 0;
        if (_slumpMoves >= table.SlumpMovesPerStep || Constructs.ScoopOps + 2 > table.ScoopOpsPerStep || g.Ops.Count + 2 > table.SlumpLogCap)
            return -1;
        // What comes off runs on down while the ground under it is still steeper than it rests at (a crater's bowl, a stone face), so a
        // heap gathers at the foot, not a metre down a long slope.
        var tanRest = MathF.Tan(angle * (MathF.PI / 180f));
        var hLo = SlumpHeight(lo);
        for (var run = dist; run < table.SlumpRunout; run += dist)
        {
            if (!SlumpTop(g, lo + across, out _, out _, out _, out var next, out var upNext))
                break;
            var hNext = SlumpHeight(next);
            if (hLo - hNext < tanRest * dist)
                break;
            (lo, upLo, hLo) = (next, upNext, hNext);
        }
        // What the scoop really takes is read off the columns round it (a roof it leaves thin falls in with it: more than Measure says).
        var floor = MathF.Min(SlumpHeight(hi), SlumpHeight(lo)) - 8f; // (only differences count: any level under both ops and the gap a fill closes)
        var fillKind = DigKind.FillDirt + (byte)kind;
        var foot = lo - across * 0.15f; // (the ball sunk a share of its radius: a low cap that spreads, not a lump with air under its sides)
        var fill = new DigOp(fillKind, foot - upLo * (SlumpSink * scoop.Radius), scoop.Radius).Quantised;
        if (SlumpBlocked(g, in fill))
            return 0; // (nowhere to put it: the face holds)
        _slumping = true;
        try
        {
            var before = SlumpSolid(edge, upHi, scoop.Radius, floor);
            if (Dig(scoop) == 0)
                return 0;
            var taken = before - SlumpSolid(edge, upHi, scoop.Radius, floor);
            // The fill at the foot: a ball sized, after the scoop, for what it took and what earlier fills of this kind came short of.
            var want = MathF.Max(0f, taken + _slumpOwed[(int)kind]);
            var vf = want > 1e-3f ? g.Measure(in fill, table.Ground, table.StoneDepth, kinds) : 0f;
            for (var k = 0; k < 3 && vf > 1e-3f && MathF.Abs(vf - want) >= 0.1f * want; k++)
            {
                var fr = Math.Clamp(fill.Radius * MathF.Cbrt(want / vf), 0.2f, 2f);
                fill = new DigOp(fillKind, foot - upLo * (SlumpSink * fr), fr).Quantised;
                vf = g.Measure(in fill, table.Ground, table.StoneDepth, kinds);
            }
            var put = 0f;
            if (want > 1e-3f && vf > 1e-3f && !SlumpBlocked(g, in fill))
            {
                var b2 = SlumpSolid(foot, upLo, fill.Radius, floor);
                if (Dig(fill) > 0)
                    put = SlumpSolid(foot, upLo, fill.Radius, floor) - b2;
            }
            _slumpOwed[(int)kind] = Math.Clamp(want - put, -SlumpOwedMax, SlumpOwedMax);
        }
        finally
        {
            _slumping = false;
        }
        _slumpMoves++;
        Constructs.ScoopOps += 2;
        SlumpMoves++;
        AddSlumpSpot((hi + lo) * 0.5f, table.SlumpFollow, real: false);
        return 1;
    }
}
