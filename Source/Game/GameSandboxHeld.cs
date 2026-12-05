using System.Numerics;

namespace CallOfSlop;

public sealed partial class Zombie
{
    /// <summary>The Sandbox: a wild zombie moved out of held ground rose this far from the one it came for; it isn't sent away nearer than this (0: as the wilds say).</summary>
    public float SbGone;
}

public sealed partial class Construct
{
    /// <summary>Server, held ground (GameSandboxHeld.cs): the part count <see cref="HeldDrill"/> was read at (-1: never), and whether a Rotary Head is on it.</summary>
    public int HeldDrillParts = -1;

    public bool HeldDrill;
}

/// <summary>
/// Held ground (survival start brief B, Sean 2026-12-05: "the player never sees a zombie appear"). Ground round a base a
/// person holds raises no wild zombie: the footprint of every standing structure (an anchored or pinned body, or one with a
/// drill head on it) plus the wilds' <see cref="SandboxWilds.Held"/> band beyond it. Vehicles, loose pieces, wrecks and nest
/// structures hold nothing. A structure holds its ground once taken: a person has stood within its band with no live
/// zombie inside it (so a site start's building counts once it is cleared), and never while a live nest's territory
/// covers it. It lapses when the body goes or stops standing. A try that lands on held ground isn't dropped: it moves on
/// out past the edge, away from the person, to a spot no person sees (GameSandboxWilds.cs, WildSpot), so as many still
/// come, on foot from the wild.
/// <para>Cost: the bodies are looked at <see cref="HeldScanPerTick"/> a tick in a rolling pass (never every construct per
/// rising); a finished pass rebuilds a hash of 64 m cells naming the structures whose held box reaches them, so a spot asks
/// one cell's few boxes. Nothing is allocated a tick once the arrays have grown.</para>
/// </summary>
public sealed partial class Game
{
    /// <summary>Bodies looked at a tick by the held pass.</summary>
    public const int HeldScanPerTick = 512;

    /// <summary>The held hash's cell (m).</summary>
    public const float HeldCell = 64f;

    private struct HeldSrc
    {
        public ushort Id;
        public Vector3 C, Half;
        public Quaternion Inv;
        public bool Taken, Nest, Holds; // (Holds: a standing structure; else only a noisy body the noise reads: GameSandboxNoise.cs)
    }

    private HeldSrc[] _held = new HeldSrc[64], _heldNext = new HeldSrc[64];
    private int _heldCount, _heldNextCount, _heldCursor;
    private readonly HashSet<ushort> _heldTaken = new();
    private readonly Dictionary<long, int> _heldCells = new();
    private int[] _heldCellSrc = new int[256], _heldCellNext = new int[256];
    private int _heldCellUsed;
    private double _heldTakeAt;
    private long _heldSig;

    /// <summary>Times the held cells were laid in this match (the check).</summary>
    public int HeldLaid;

    /// <summary>Tries that met held ground (moved out), moved spots refused as seen, and the passes done in this match (the check).</summary>
    public int HeldMoved, HeldSeenCount, HeldPasses;

    /// <summary>The held tick's time in this match, machine noise's second included, less the JIT (ms: the sum and the worst; the check).</summary>
    public double HeldMsSum, HeldMsWorst;

    /// <summary>Structures holding ground now, and how many of them are taken.</summary>
    public int HeldStructures
    {
        get
        {
            var n = 0;
            for (var i = 0; i < _heldCount; i++)
                if (_held[i].Holds)
                    n++;
            return n;
        }
    }

    public int HeldTakenCount
    {
        get
        {
            var n = 0;
            for (var i = 0; i < _heldCount; i++)
                if (_held[i].Taken && !_held[i].Nest && _held[i].Holds)
                    n++;
            return n;
        }
    }

    /// <summary>Does a body hold ground: standing (anchored or pinned) or a drill rig, not a wreck, a nest's or empty.</summary>
    private static bool HeldBody(Construct c)
    {
        if (c.PartCount == 0 || c.Wreck || c.WildNest)
            return false;
        if (c.Anchored || c.Pinned)
            return true;
        if (c.HeldDrillParts != c.PartCount)
        {
            // (read once per body and part count, kept on the body: a big vehicle's parts aren't walked every pass)
            c.HeldDrillParts = c.PartCount;
            c.HeldDrill = false;
            for (var i = 0; i < c.PartCount && !c.HeldDrill; i++)
                c.HeldDrill = c.DefOf(i).Drill == DrillPiece.Head;
        }
        return c.HeldDrill;
    }

    /// <summary>Server, each Sandbox tick with wilds: the rolling pass over the bodies, and once a second the taking of ground.</summary>
    private void SandboxHeldTick(SandboxWilds w, double now)
    {
        // (with "held" 0 the pass still runs: machine noise reads its standing bodies, GameSandboxNoise.cs; HeldAt answers no)
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var j0 = System.Runtime.JitInfo.GetCompilationTime(true);
        var bodies = Constructs.Bodies;
        var end = Math.Min(_heldCursor + HeldScanPerTick, bodies.Count);
        for (var i = _heldCursor; i < end; i++)
        {
            var c = bodies[i];
            var holds = HeldBody(c);
            if (!holds && (c.PartCount == 0 || c.Wreck || c.WildNest || !MachineNoise.Noisy(c)))
                continue; // (neither standing nor noisy: a vehicle's digging pieces still make noise, but hold nothing)
            if (_heldNextCount == _heldNext.Length)
                Array.Resize(ref _heldNext, _heldNext.Length * 2);
            var mid = (c.LocalMin + c.LocalMax) * 0.5f;
            ref var s = ref _heldNext[_heldNextCount++];
            s.Id = c.Id;
            s.C = c.ToWorld(mid);
            s.Half = (c.LocalMax - c.LocalMin) * 0.5f;
            s.Inv = Quaternion.Conjugate(c.Rot);
            s.Taken = _heldTaken.Contains(c.Id);
            s.Nest = WildNestScale(s.C) > 1f;
            s.Holds = holds;
        }
        _heldCursor = end;
        if (_heldCursor >= bodies.Count)
            HeldPassDone(w);
        if (now >= _heldTakeAt)
        {
            _heldTakeAt = now + 1.0;
            HeldTake(w);
            SandboxNoiseSecond(w, now); // (machine noise: GameSandboxNoise.cs)
        }
        var ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds - (System.Runtime.JitInfo.GetCompilationTime(true) - j0).TotalMilliseconds; // (less the JIT: performance.md 2026-11-27)
        HeldMsSum += ms;
        HeldMsWorst = Math.Max(HeldMsWorst, ms);
    }

    /// <summary>A pass is done: its structures become the held set, ids no longer standing lose their taking, and the cells are laid again.</summary>
    private void HeldPassDone(SandboxWilds w)
    {
        (_held, _heldNext) = (_heldNext, _held);
        _heldCount = _heldNextCount;
        _heldNextCount = 0;
        _heldCursor = 0;
        HeldPasses++;
        if (_heldTaken.Count > 0)
        {
            // A structure taken after the pass looked at it keeps its taking (HeldTake adds to _heldTaken); ids gone lapse.
            for (var i = 0; i < _heldCount; i++)
                _held[i].Taken |= _heldTaken.Contains(_held[i].Id);
            _heldTaken.Clear();
            for (var i = 0; i < _heldCount; i++)
                if (_held[i].Taken)
                    _heldTaken.Add(_held[i].Id);
        }
        // The cells are laid again only when what stands changed (a body set down, gone, moved or taken in or out of it).
        var sig = (long)_heldCount * 1_000_003;
        for (var i = 0; i < _heldCount; i++)
        {
            ref var h = ref _held[i];
            if (!h.Holds)
            {
                sig = sig * 31 + i; // (a noisy body's place moves the cells' indices only: it lays none)
                continue;
            }
            sig = sig * 31 + h.Id + 65536;
            sig = sig * 31 + (long)MathF.Round(h.C.X) * 7 + (long)MathF.Round(h.C.Y) * 13 + (long)MathF.Round(h.C.Z) * 17 + (long)MathF.Round(h.Half.X + h.Half.Y + h.Half.Z);
        }
        sig = sig * 31 + (long)w.Held;
        if (sig == _heldSig && _heldCells.Count > 0)
            return;
        _heldSig = sig;
        HeldLaid++;
        _heldCells.Clear();
        _heldCellUsed = 0;
        for (var i = 0; i < _heldCount; i++)
        {
            ref var s = ref _held[i];
            if (!s.Holds)
                continue;
            var r = s.Half.Length() + w.Held;
            var lo = HeldKeyOf(s.C - new Vector3(r));
            var hi = HeldKeyOf(s.C + new Vector3(r));
            for (var x = lo.X; x <= hi.X; x++)
                for (var y = lo.Y; y <= hi.Y; y++)
                    for (var z = lo.Z; z <= hi.Z; z++)
                    {
                        if (_heldCellUsed == _heldCellSrc.Length)
                        {
                            Array.Resize(ref _heldCellSrc, _heldCellUsed * 2);
                            Array.Resize(ref _heldCellNext, _heldCellUsed * 2);
                        }
                        var key = HeldKey(x, y, z);
                        _heldCellSrc[_heldCellUsed] = i;
                        _heldCellNext[_heldCellUsed] = _heldCells.TryGetValue(key, out var head) ? head : -1;
                        _heldCells[key] = _heldCellUsed++;
                    }
        }
    }

    /// <summary>Once a second: a structure not yet taken is taken when a person stands within its band and no live zombie does.</summary>
    private void HeldTake(SandboxWilds w)
    {
        for (var i = 0; i < _heldCount; i++)
        {
            ref var s = ref _held[i];
            if (s.Taken || s.Nest || !s.Holds)
                continue;
            var person = false;
            foreach (var p in Players.Values)
                if (WildPrey(p) && HeldOut(ref s, p.Position) < w.Held)
                {
                    person = true;
                    break;
                }
            if (!person)
                continue;
            var zombie = false;
            for (var k = 0; k < Horde.Count && !zombie; k++)
                zombie = Horde[k].State != ZState.Dead && HeldOut(ref s, Horde[k].Position) < w.Held;
            if (zombie)
                continue;
            s.Taken = true;
            _heldTaken.Add(s.Id);
        }
    }

    /// <summary>How far a point lies outside a structure's box (0 inside).</summary>
    private static float HeldOut(ref HeldSrc s, Vector3 at)
    {
        var l = Vector3.Transform(at - s.C, s.Inv);
        var d = Vector3.Max(Vector3.Abs(l) - s.Half, Vector3.Zero);
        return d.Length();
    }

    /// <summary>Is a spot held ground: within the band of a taken structure no live nest covers.</summary>
    internal bool HeldAt(Vector3 at)
    {
        if (_heldCount == 0 || World.Map.Sandbox?.Wilds is not { Held: > 0 } w)
            return false;
        var k = HeldKeyOf(at);
        if (!_heldCells.TryGetValue(HeldKey(k.X, k.Y, k.Z), out var e))
            return false;
        for (; e >= 0; e = _heldCellNext[e])
        {
            ref var s = ref _held[_heldCellSrc[e]];
            if (s.Taken && !s.Nest && s.Holds && HeldOut(ref s, at) < w.Held)
                return true;
        }
        return false;
    }

    private static (int X, int Y, int Z) HeldKeyOf(Vector3 at) =>
        ((int)MathF.Floor(at.X / HeldCell), (int)MathF.Floor(at.Y / HeldCell), (int)MathF.Floor(at.Z / HeldCell));

    private static long HeldKey(int x, int y, int z) =>
        ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (uint)(z & 0x1FFFFF);

    /// <summary>A try's point brought down to a planetoid's ground by its height (no ray; a flat map's as it is).</summary>
    private static Vector3 HeldGroundOf(Planetoid? pl, Vector3 at)
    {
        if (pl == null)
            return at;
        var d = at - pl.Center;
        var l = d.Length();
        if (l < 1e-3f)
            return at;
        d /= l;
        return pl.Center + d * (float)(pl.Radius + pl.HeightAt(d.X, d.Y, d.Z));
    }

    /// <summary>
    /// A try that landed on held ground walks on out along <paramref name="dir"/> (away from the person) in 16 m steps until
    /// it leaves every held band, then 10 m more, so it rises in the wild past the base. False: no edge within 800 m.
    /// </summary>
    private bool HeldMoveOut(Planetoid? pl, ref Vector3 guess, Vector3 dir)
    {
        for (var k = 0; k < 50; k++)
        {
            guess += dir * 16f;
            if (!HeldAt(HeldGroundOf(pl, guess)))
            {
                guess += dir * 10f;
                return true;
            }
        }
        return false;
    }

    /// <summary>Does any person see a zombie standing at <paramref name="feet"/>? Within the wilds' held sight, a clear line from their eye to its head (ground, trunks, rocks, constructs and dense cover hide it).</summary>
    private bool HeldSeen(SandboxWilds w, Vector3 feet)
    {
        var head = feet + GravityFrames.UpAt(feet) * 1.6f;
        var r2 = w.HeldSight * w.HeldSight;
        foreach (var p in Players.Values)
        {
            if (!WildPrey(p))
                continue;
            var eye = p.Eye;
            var d = head - eye;
            var d2 = d.LengthSquared();
            if (d2 > r2)
                continue;
            var dist = MathF.Sqrt(d2);
            if (dist < 0.5f)
                return true;
            var u = d / dist;
            if (World.Query.Raycast(eye, u, dist, QueryFilter.All) < dist - 0.3f)
                continue;
            if (Constructs.Raycast(eye, u, dist - 0.3f, out _))
                continue;
            if (World.Map.Concealed(eye, head))
                continue;
            return true;
        }
        return false;
    }

    /// <summary>Every new match: nothing held until a pass has looked.</summary>
    private void ResetSandboxHeld()
    {
        _heldCount = _heldNextCount = _heldCursor = 0;
        _heldTaken.Clear();
        _heldCells.Clear();
        _heldCellUsed = 0;
        _heldTakeAt = 0;
        HeldMoved = HeldSeenCount = HeldPasses = HeldLaid = 0;
        _heldSig = 0;
        ResetSandboxNoise();
        HeldMsSum = HeldMsWorst = 0;
    }
}
