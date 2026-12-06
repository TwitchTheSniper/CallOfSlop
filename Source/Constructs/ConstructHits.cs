using System.Numerics;

namespace CallOfSlop;

/// <summary>What left a <see cref="HullHit"/>.</summary>
public enum HitKind : byte
{
    Round, // a round that struck (or went through) a face
    Blast, // a blast's soot on a face near it
    Bore, // a heavy penetrating round's hole (ConstructBores.cs draws the hole; the hit adds the soot and chipped paint round it)
    Puncture, // where a round that went on through went in (damage look brief 3): a pit with a black hole a few cm across at its middle, drawn only (no real hole: ConstructTorn.cs tears big rounds' real ones)
}

/// <summary>
/// One place a round or a blast struck a part's face (<see cref="ConstructWorld.HullHits"/>): kept in its part's segment frame, with
/// the way the round was going, so what is drawn there knows whether the face was struck from outside (an entry: pushed in) or from
/// behind (an exit: bulged out). Drawn as a mark (Render/HitMarks.cs); the dents of brief 2 read the same list.
/// </summary>
public struct HullHit
{
    public ushort Body;
    public ushort Part; // its index when made (found again by Key when the parts were renumbered)
    public Vector3 Key; // the part's Pos then: how it is found again
    public ConstructPartDef? Base, Def; // ...with the file part it was made from (a holed part keeps its base), and its def last seen
    public Vector3 Pos, N, Dir; // on the face, out of the face, and the round's way (the part's segment frame, unit)
    public float Size; // the struck spot's radius (m): the pit and the bare metal round it; soot reaches a few times further
    public HitKind Kind;
    public bool Exit; // the round came out of this face (it bulges outward); false: it went in here
    public byte Count; // hits merged into this one (a burst on one spot): it darkens and spreads a little with each
    public uint Seed; // its ragged shape, the same on every PC
    public double Born; // the clock the game draws by
}

/// <summary>
/// The hit list (docs/sandbox/constructs/damage-look.md): every place a round or a blast struck a part, on every PC, from the fire events the
/// server already sends. A shot's event carries its gun (so its muzzle) and where the round ended; this PC walks the same line through its own
/// copy of the constructs (as <see cref="ConstructBores.Mark"/> does for a bore) and puts a hit where the round went into each face and,
/// when it went on through (<see cref="CFireHit.Through"/>), where it came out: a round through a ship marks both sides. A blast puts soot
/// on the faces round it. Nothing new on the wire and nothing saved (as the window cracks and the bore holes): the list is looks only and
/// changes no collider, room, air or light. Kept in a ring of <see cref="MaxHullHits"/> (the oldest go first), at most
/// <see cref="MaxHitsPerBody"/> a body (its own oldest go first), hits close together on one face merged into one, and at most
/// <see cref="MaxWalksPerFrame"/> lines walked a frame (a burst over that leaves no mark rather than a slow frame).
/// </summary>
public sealed partial class ConstructWorld
{
    public const int MaxHullHits = 2048, MaxHitsPerBody = 384;
    public const int MaxWalksPerFrame = 48; // shot lines and blasts walked for hits in one frame
    public const int MaxWalkParts = 16; // faces one line marks at most
    public const int MergeLook = 192; // the latest hits a new one may merge with

    public HullHit[] HullHits = []; // (made with the first)
    public int HullHitCount;
    public long HullHitsAdded, HullHitsMerged, HullHitWalksDropped; // (counts, for the checks and the log)
    private int _hitNext;
    private readonly Dictionary<ushort, int> _hitsOn = new(); // hits each body has in the ring
    private double _hitFrame = double.NaN;
    private int _hitWalks;

    /// <summary>The hit's radius for a round of this <paramref name="damage"/> and <paramref name="calibre"/> (0 small, 1 huge, as the cracks take it).</summary>
    public static float HitSize(float damage, float calibre) => Math.Clamp(0.012f + MathF.Sqrt(MathF.Max(damage, 1f)) * 0.0055f + calibre * 0.04f, 0.012f, 0.35f);

    /// <summary>A walk this frame, if the frame's cap allows it.</summary>
    private bool HitWalk(double now)
    {
        if (now != _hitFrame)
            (_hitFrame, _hitWalks) = (now, 0);
        if (_hitWalks >= MaxWalksPerFrame)
        {
            HullHitWalksDropped++;
            return false;
        }
        _hitWalks++;
        return true;
    }

    /// <summary>
    /// Every PC: a round from <paramref name="from"/> ended at <paramref name="to"/>: a hit where it went into each face it met on the way and,
    /// when it went on through (<paramref name="through"/>), where it came out of each (none on the face it stopped in, nor on glass, which
    /// cracks: DesignGlassCracks.cs). <paramref name="ignore"/>: the body the gun is on. Returns the hits added.
    /// </summary>
    public int AddShotHits(Vector3 from, Vector3 to, bool through, float damage, float calibre, double now, Construct? ignore = null)
    {
        var d = to - from;
        var len = d.Length();
        if (len < 0.01f || !HitWalk(now))
            return 0;
        d /= len;
        var size = HitSize(damage, calibre);
        var pos = from;
        var left = len + 0.05f;
        var travelled = 0f;
        var added = 0;
        for (var k = 0; k < MaxWalkParts && left > 0; k++)
        {
            if (!Raycast(pos, d, left, out var hit, ignore) || hit.RoutePlus1 > 0 || hit.TrackPlus1 > 0)
                break;
            var c = hit.Body;
            var stops = !through && !hit.Glass || travelled + hit.Distance >= len - 0.03f;
            if (!hit.Glass && AddHit(c, hit.Part, hit.Point, hit.Normal, d, size, stops ? HitKind.Round : HitKind.Puncture, exit: false, now))
                added++;
            // The round stopped in the part whose face its end is on (a Through shot's end is where it went into the last part).
            if (stops)
                break;
            var exit = ConstructBores.ExitFace(c, hit.Part, hit.Point, d, out var normal);
            var gone = hit.Distance + exit;
            if (gone > left)
                break;
            if (!hit.Glass && ConstructBores.RealExit(c, hit.Part, hit.Point, d, exit, Vector3.Zero, out var outAt, out var outN))
            {
                if (AddHit(c, hit.Part, outAt, outN, d, size * 1.15f, HitKind.Round, exit: true, now))
                    added++;
            }
            else if (!hit.Glass && AddHit(c, hit.Part, hit.Point + d * exit, normal, d, size * 1.15f, HitKind.Round, exit: true, now))
                added++;
            pos = hit.Point + d * (exit + 0.01f);
            left -= gone + 0.01f;
            travelled += gone + 0.01f;
        }
        return added;
    }

    /// <summary>Every PC: a blast of <paramref name="radius"/> at <paramref name="at"/>: soot on the faces round it (a few rays out from its middle).</summary>
    public int AddBlastHits(Vector3 at, float radius, double now)
    {
        if (radius <= 0.1f || !HitWalk(now))
            return 0;
        var reach = MathF.Min(radius * 1.3f + 0.3f, 24f);
        var added = 0;
        var seed = HitSeed(at);
        for (var r = 0; r < BlastRays.Length; r++)
        {
            var d = BlastRays[r];
            if (!Raycast(at, d, reach, out var hit) || hit.Glass || hit.RoutePlus1 > 0 || hit.TrackPlus1 > 0)
                continue;
            if (Vector3.Dot(hit.Normal, d) > -0.2f)
                continue; // (a face the blast only grazes)
            var near = 1f - hit.Distance / reach;
            var size = Math.Clamp(radius * (0.18f + 0.22f * near), 0.08f, 2.5f);
            if (AddHit(hit.Body, hit.Part, hit.Point, hit.Normal, d, size, HitKind.Blast, exit: false, now, seed + (uint)r * 0x9e3779b9u))
                added++;
        }
        return added;
    }

    // Fourteen ways out of a blast: the six faces of a cube and its eight corners.
    private static readonly Vector3[] BlastRays =
    [
        Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ,
        Vector3.Normalize(new(1, 1, 1)), Vector3.Normalize(new(1, 1, -1)), Vector3.Normalize(new(1, -1, 1)), Vector3.Normalize(new(1, -1, -1)),
        Vector3.Normalize(new(-1, 1, 1)), Vector3.Normalize(new(-1, 1, -1)), Vector3.Normalize(new(-1, -1, 1)), Vector3.Normalize(new(-1, -1, -1)),
    ];

    /// <summary>
    /// A hit on part <paramref name="part"/> of <paramref name="c"/> at a world point on its face (out along <paramref name="normal"/>), by a round
    /// going <paramref name="dir"/>. Merged into a hit close by on the same face, else a new one in the ring. False when nothing was kept.
    /// </summary>
    public bool AddHit(Construct c, int part, Vector3 at, Vector3 normal, Vector3 dir, float size, HitKind kind, bool exit, double now, uint seed = 0)
    {
        if (part < 0 || part >= c.PartCount || normal.LengthSquared() < 1e-8f)
            return false;
        if (DentsMade)
            HullDents.FromHit(c, part, at, dir, size, kind, exit); // (the server's: a big hit on the skin dents it, HullDents.cs)
        if (HullHits.Length == 0)
            HullHits = new HullHit[MaxHullHits];
        c.WorldFrame(c.Parts[part].Seg, out var q, out var t);
        var iq = Quaternion.Conjugate(q);
        var pos = Vector3.Transform(at - t, iq);
        var n = Vector3.Normalize(Vector3.Transform(normal, iq));
        var way = Vector3.Transform(dir, iq);
        way = way.LengthSquared() > 1e-8f ? Vector3.Normalize(way) : -n;
        var key = c.Parts[part].Pos;
        // A burst on one spot: the latest hits on the same face near it take it in (darker, a little wider) rather than fill the ring.
        for (int j = 0, k = _hitNext; j < Math.Min(HullHitCount, MergeLook); j++)
        {
            k = k == 0 ? MaxHullHits - 1 : k - 1;
            ref var h = ref HullHits[k];
            if (h.Body != c.Id || h.Key != key || h.Kind != kind || h.Exit != exit || Vector3.Dot(h.N, n) < 0.9f)
                continue;
            var near = kind == HitKind.Blast ? 0.6f * MathF.Max(h.Size, size) : 0.5f * MathF.Max(h.Size, size);
            if (Vector3.DistanceSquared(h.Pos, pos) > near * near)
                continue;
            if (h.Count < 255)
                h.Count++;
            h.Size = MathF.Min(MathF.Max(h.Size, size) * (h.Count < 12 ? 1.06f : 1f), MathF.Max(h.Size, size) * 1.5f);
            h.Born = now;
            HullHitsMerged++;
            return true;
        }
        // Its slot: the next in the ring, or the body's own oldest when it has its fill.
        var slot = _hitNext;
        if (_hitsOn.TryGetValue(c.Id, out var on) && on >= MaxHitsPerBody)
        {
            var oldest = HullHitCount < MaxHullHits ? 0 : _hitNext;
            for (var j = 0; j < HullHitCount; j++)
            {
                var k = (oldest + j) % MaxHullHits;
                if (HullHits[k].Body == c.Id)
                {
                    slot = k;
                    break;
                }
            }
        }
        else
            _hitNext = (_hitNext + 1) % MaxHullHits;
        ref var s = ref HullHits[slot];
        if (slot < HullHitCount && s.Body != 0)
            Forget(s.Body);
        HullHitCount = Math.Max(HullHitCount, slot + 1);
        var d = c.DefOf(part);
        s = new HullHit
        {
            Body = c.Id, Part = (ushort)part, Key = key, Def = d, Base = HullHoles.BaseOf(d), Pos = pos, N = n, Dir = way,
            Size = size, Kind = kind, Exit = exit, Count = 1, Seed = seed != 0 ? seed : HitSeed(at), Born = now,
        };
        _hitsOn[c.Id] = _hitsOn.GetValueOrDefault(c.Id) + 1;
        HullHitsAdded++;
        return true;
    }

    private void Forget(ushort body)
    {
        if (_hitsOn.TryGetValue(body, out var on))
        {
            if (on <= 1)
                _hitsOn.Remove(body);
            else
                _hitsOn[body] = on - 1;
        }
    }

    /// <summary>
    /// Is hit <paramref name="k"/>'s part still on its body? Finds it again after a renumbering (parts keep their order); false (and the hit
    /// goes) when it is gone. A part holed since (HullHoles) is the same part.
    /// </summary>
    public bool HullHitLive(int k, out Construct c)
    {
        ref var h = ref HullHits[k];
        c = null!;
        if (h.Body == 0)
            return false;
        if (Get(h.Body) is not { } body)
        {
            Forget(h.Body);
            h.Body = 0;
            return false;
        }
        c = body;
        var i = Math.Min(h.Part, body.PartCount - 1);
        if (i >= 0 && body.Parts[i].Pos == h.Key && SameHit(ref h, body, i))
            return true;
        for (i = body.PartCount - 1; i >= 0; i--)
            if (body.Parts[i].Pos == h.Key && SameHit(ref h, body, i))
            {
                h.Part = (ushort)i;
                return true;
            }
        Forget(h.Body);
        h.Body = 0;
        return false;
    }

    private static bool SameHit(ref HullHit h, Construct c, int i)
    {
        var d = c.DefOf(i);
        if (ReferenceEquals(d, h.Def))
            return true;
        if (!ReferenceEquals(HullHoles.BaseOf(d), h.Base))
            return false;
        h.Def = d;
        return true;
    }

    /// <summary>Every hit dropped (a new world, the self-test).</summary>
    public void ClearHullHits()
    {
        Array.Clear(HullHits);
        HullHitCount = 0;
        _hitNext = 0;
        _hitsOn.Clear();
    }

    // (the same on every PC: HashCode is seeded per run)
    private static uint HitSeed(Vector3 at) => ((uint)(int)MathF.Round(at.X * 100) * 73856093u ^ (uint)(int)MathF.Round(at.Y * 100) * 19349663u ^ (uint)(int)MathF.Round(at.Z * 100) * 83492791u) | 1u;
}
