using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Zombie bodies block players wherever there are zombies (Zombies mode, docs/archive/ZOMBIES-MODE.md "Zombie bodies"; Sandbox's
/// wilds and hordes too, Karl 2026-11-30: they walked into people on Tangle). Every zombie that isn't dead is an upright
/// cylinder at its feet, upright along the local up (a planetoid's, <see cref="GravityFrames.Frame"/>; +Y on a flat map) (<see cref="ZBlockRadius"/>, the standing height; a crawler is a low one,
/// <see cref="ZBlockCrawlHeight"/>). After each tick of a player's movement (server, the client's prediction and its replay:
/// the same function on both) the player's body is pushed out of every cylinder it overlaps and the part of its velocity
/// going into one is taken away, so a dense horde is a wall, a single zombie is slid round and a gap wider than a body lets
/// you through. A push never goes into a wall (it is dropped, or kept to one axis), and a zombie the player is deep inside
/// (it spawned or climbed onto them) only pushes and never holds their velocity, so nobody is ever trapped in one. Landing
/// on a head slides you off (the cylinder pushes sideways while your feet are below its top). Downed players neither block
/// nor are blocked. Zombies walking are held off standing players the same way (<see cref="ZBlockZombie"/>), so a chasing
/// horde stops at your body instead of shoving you. The server reads its zombies' positions; a client the newest
/// <see cref="Msg.ZEnts"/> position of each (no wire change). A uniform grid (<see cref="HordeGrid"/>) is rebuilt each tick
/// for the lookups; no allocation.
/// </summary>
public sealed partial class Game
{
    /// <summary>A zombie body's radius (m): a little under a player's (0.4) so two zombies 1.6 m apart leave a body-wide gap.</summary>
    public const float ZBlockRadius = 0.35f;

    /// <summary>A crawler's (no legs; ZombieLimbs.cs) body height (m): a prone body, which a jump clears.</summary>
    public const float ZBlockCrawlHeight = 0.6f;

    /// <summary>The most a player is pushed out of zombies in one tick (m): faster than a sprint step, but no snap.</summary>
    public const float ZBlockMaxPush = 0.3f;

    /// <summary>Deeper than this into a zombie (m from its centre) a player is only pushed out, never held (no trapping).</summary>
    public const float ZBlockDeep = 0.35f;

    private const int ZBlockQueryMax = 32;

    private readonly HordeGrid _zBlockGrid = new();
    private Vector3[] _zBlockPos = new Vector3[MaxZombies]; // (sized for the most zombies at once, so a growing horde never allocates mid-round)
    private float[] _zBlockHeight = new float[MaxZombies];
    private float[] _zBlockRadius = new float[MaxZombies]; // (a type's width scales its body: ZombieTypes.cs)
    private bool[] _zBlockOn = new bool[MaxZombies];

    /// <summary>The widest a type's body may be (a 2.5x type): the grid is asked this far round a player.</summary>
    private const float ZBlockMaxRadius = ZBlockRadius * 2.5f;
    private int _zBlockCount;

    /// <summary>Standing players' feet and heights (for zombies walking; rebuilt each horde tick).</summary>
    private readonly Vector3[] _zBlockPlayerPos = new Vector3[MaxPlayers];
    private readonly float[] _zBlockPlayerHeight = new float[MaxPlayers];
    private int _zBlockPlayers;

    /// <summary>Players pushed out of zombies and pushes refused by a wall (self-test, logs).</summary>
    public long ZBlockPushes, ZBlockWallRefused;

    /// <summary>Rebuilds the zombie bodies from the horde: the server's positions, or (client) the newest one heard.</summary>
    private void ZBlockBuild(bool client)
    {
        var n = Horde.Count;
        if (n == 0 && _zBlockCount == 0 && _zBlockGrid.Count == 0)
            return; // (other modes: nothing to clear)
        if (_zBlockPos.Length < n)
        {
            var cap = Math.Max(n, _zBlockPos.Length * 2);
            _zBlockPos = new Vector3[cap];
            _zBlockHeight = new float[cap];
            _zBlockRadius = new float[cap];
            _zBlockOn = new bool[cap];
        }
        for (var i = 0; i < n; i++)
        {
            var z = Horde[i];
            _zBlockOn[i] = z.State != ZState.Dead && z.Lurk is ZombieLurk.None or ZombieLurk.Snag; // (one lying in the crop or the water, or up a tree, holds nobody off)
            _zBlockPos[i] = client && z.Snaps.Count > 0 ? z.Snaps[^1].Pos : z.Sim.Position;
            _zBlockHeight[i] = (z.Crawler ? ZBlockCrawlHeight : World.PlayerHeight) * z.Kind.Height;
            _zBlockRadius[i] = ZBlockRadius * z.Kind.Width;
        }
        _zBlockCount = n;
        _zBlockGrid.Setup(World.Map.HalfX, World.Map.HalfZ);
        _zBlockGrid.Reserve(MaxZombies); // (once: a growing horde never allocates mid-round)
        _zBlockGrid.Build(_zBlockPos.AsSpan(0, n), _zBlockOn.AsSpan(0, n));
    }

    /// <summary>Server, each horde tick: the standing players, which walking zombies are held off.</summary>
    private void ZBlockGatherPlayers()
    {
        _zBlockPlayers = 0;
        foreach (var p in Players.Values)
        {
            if (_zBlockPlayers == _zBlockPlayerPos.Length)
                break;
            if (!IsStanding(p) || p.Sim.MantleTicks > 0)
                continue;
            _zBlockPlayerPos[_zBlockPlayers] = p.Sim.Position;
            _zBlockPlayerHeight[_zBlockPlayers] = World.HeightOf(p.Sim.Stance);
            _zBlockPlayers++;
        }
    }

    /// <summary>
    /// After a tick of <paramref name="p"/>'s movement: out of every zombie body it overlaps, and no velocity into one
    /// (server and client prediction alike).
    /// </summary>
    private void ZBlockPlayer(Player p, ref MoveState s)
    {
        if (s.Noclip)
            return; // flying: nothing pushes them, and no construct runs them over (NoclipMove.cs)
        if (s.NoclipExit)
            NoclipLeft(ref s); // just left it: out of whatever they are in (GameNoclip.cs)
        SepPlayer(p, ref s); // eased apart from other players' and bots' bodies (PlayerSeparation.cs)
        ZBlockOutOfBodies(p, ref s);
        CrowdSurfacePlayer(p, ref s); // a crowd map: the crowd as ground (ZombiesCrowdSurface.cs)
        CorpsePlayer(p, ref s); // Sandbox: settled bodies are ground, a tall pile a wall (GameCorpses.cs)
        SandboxPlayer(p, ref s); // Sandbox: drivers in their seats, everyone else out of (or on) the constructs (GameSandbox.cs)
    }

    private void ZBlockOutOfBodies(Player p, ref MoveState s)
    {
        if (_zBlockGrid.Count == 0 || s.MantleTicks > 0 || IsDowned(p))
            return;
        if (s.RideBody != 0)
            return; // (riding a construct's frame: its own placing holds them, and the zombies are held off them instead, ZBlockZombie)
        var feet = s.Position;
        var h = World.HeightOf(s.Stance);
        Span<int> near = stackalloc int[ZBlockQueryMax];
        var n = _zBlockGrid.Query(feet, World.PlayerRadius + ZBlockMaxRadius, near);
        if (n == 0)
            return;
        GravityFrames.Frame(feet, out var right, out var up, out var north); // (the local ground plane: +Y up on a flat map)
        var push = Vector3.Zero;
        var vel = s.Velocity;
        for (var k = 0; k < n; k++)
        {
            var i = near[k];
            var off = feet - _zBlockPos[i];
            var v = Vector3.Dot(off, up); // (their feet's height over the zombie's)
            if (v >= _zBlockHeight[i] - 0.05f || v + h <= 0.05f)
                continue; // over its head, or under it
            var contact = World.PlayerRadius + _zBlockRadius[i];
            var flat = off - up * v;
            var d2 = flat.LengthSquared();
            if (d2 >= contact * contact)
                continue;
            Vector3 nrm;
            float d;
            if (d2 < 1e-6f)
            {
                // Right on top of it: away along the way it was going (back), or a fixed way.
                var vf = vel - up * Vector3.Dot(vel, up);
                var vl = vf.Length();
                nrm = vl > 1e-3f ? -vf / vl : right;
                d = 0;
            }
            else
            {
                d = MathF.Sqrt(d2);
                nrm = flat / d;
            }
            push += nrm * (contact - d);
            if (d >= ZBlockDeep)
            {
                // Held: no velocity into it (what is left slides along it).
                var into = Vector3.Dot(vel, nrm);
                if (into < 0)
                    vel -= nrm * into;
            }
        }
        var len = push.Length();
        if (len < 1e-5f)
        {
            s.Velocity = vel;
            return;
        }
        if (len > ZBlockMaxPush)
            push *= ZBlockMaxPush / len;
        s.Velocity = vel;
        if (ZBlockTryPush(ref s.Position, push, h, right, up, north))
        {
            ZBlockPushes++;
            NotePushed(p); // (the outside log's "pushed", ZombiesOutside.cs)
        }
    }

    /// <summary>
    /// Moves <paramref name="feet"/> by the flat <paramref name="push"/> unless that puts the body in the world: then one
    /// axis of the local frame's ground plane (<paramref name="right"/>, <paramref name="north"/>), or nothing (a zombie never
    /// pushes anyone into a wall). True if it moved.
    /// </summary>
    private bool ZBlockTryPush(ref Vector3 feet, Vector3 push, float h, Vector3 right, Vector3 up, Vector3 north)
    {
        if (!ZBlockBodyBlocked(feet + push, h, up))
        {
            feet += push;
            return true;
        }
        float px = Vector3.Dot(push, right), pz = Vector3.Dot(push, north);
        var ax = right * px;
        var az = north * pz;
        var (first, second) = MathF.Abs(px) >= MathF.Abs(pz) ? (ax, az) : (az, ax);
        if (first.LengthSquared() > 1e-10f && !ZBlockBodyBlocked(feet + first, h, up))
        {
            feet += first;
            return true;
        }
        if (second.LengthSquared() > 1e-10f && !ZBlockBodyBlocked(feet + second, h, up))
        {
            feet += second;
            return true;
        }
        ZBlockWallRefused++;
        return false;
    }

    /// <summary>The same, in the local frame at <paramref name="feet"/> (the crowd surface's and the players' separation pushes).</summary>
    private bool ZBlockTryPush(ref Vector3 feet, Vector3 push, float h)
    {
        GravityFrames.Frame(feet, out var right, out var up, out var north);
        return ZBlockTryPush(ref feet, push, h, right, up, north);
    }

    private static bool ZBlockBodyBlocked(Vector3 feet, float h) => ZBlockBodyBlocked(feet, h, Vector3.UnitY);

    private static bool ZBlockBodyBlocked(Vector3 feet, float h, Vector3 up) =>
        MoverPhysics.BlockedAll(feet + up * 0.03f, MathF.Max(0.1f, h - 0.06f), double.NaN);

    /// <summary>Server, after a walking zombie's tick of movement: held off every standing player's body.</summary>
    private void ZBlockZombie(Zombie z)
    {
        if (_zBlockPlayers == 0)
            return;
        var feet = z.Sim.Position;
        var h = (z.Crawler ? ZBlockCrawlHeight : World.PlayerHeight) * z.Kind.Height;
        var contact = World.PlayerRadius + ZBlockRadius * z.Kind.Width; // (its type's width: ZombieTypes.cs)
        GravityFrames.Frame(feet, out var right, out var up, out var north); // (the local ground plane: +Y up on a flat map)
        var push = Vector3.Zero;
        var vel = z.Sim.Velocity;
        for (var k = 0; k < _zBlockPlayers; k++)
        {
            var off = feet - _zBlockPlayerPos[k];
            var v = Vector3.Dot(off, up);
            if (v >= _zBlockPlayerHeight[k] - 0.05f || v + h <= 0.05f)
                continue;
            var flat = off - up * v;
            var d2 = flat.LengthSquared();
            if (d2 >= contact * contact || d2 < 1e-6f)
                continue; // (right on top: the player's own push sorts it out)
            var d = MathF.Sqrt(d2);
            var nrm = flat / d;
            push += nrm * (contact - d);
            var into = Vector3.Dot(vel, nrm);
            if (into < 0)
                vel -= nrm * into;
        }
        if (push == Vector3.Zero)
            return;
        var len = push.Length();
        if (len > ZBlockMaxPush)
            push *= ZBlockMaxPush / len;
        z.Sim.Velocity = vel;
        ZBlockTryPush(ref z.Sim.Position, push, h, right, up, north);
    }
}
