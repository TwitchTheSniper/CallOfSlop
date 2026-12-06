using System.Numerics;

namespace CallOfSlop;

/// <summary>A wild zombie lying in wait (server; clients get <see cref="Lurk"/> in the type state byte, Source/Game/ZombiesAmbush.cs).</summary>
public sealed partial class Zombie
{
    /// <summary>How it lies in wait (none: awake). Both sides: the server decides, clients draw it.</summary>
    public ZombieLurk Lurk;

    /// <summary>Server: when it next looks for someone near, and the plates it had when it lay down (a shot plate wakes it).</summary>
    public double LurkCheckAt;

    public byte LurkPlates;

    /// <summary>Server: the speed its leap holds in the air (a pounce: its type's; a drop from a perch: what lands it on its prey; 0: none).</summary>
    public float PounceSpeedNow;
}

/// <summary>
/// The wilds' ambushes (brief D of the Tangle wilds, Sean 2026-12-02; docs/sandbox/WILDS.md "Ambushes"). A type with a
/// <c>lurk</c> (ZombiesRules.json) that the wilds raise lies in wait instead of rising out of the ground and hunting: the
/// barkback stands stiff as a dead snag, the mire lies under shallow water near where it would rise, the dropper clings to
/// a tree trunk 6 to 12 m up (from the trunks <see cref="PlanetFlora.GatherTrunks"/> gives collision), and a row's
/// <c>crawlers</c> share of its walkers lies flat in the crop (maize, rice). A lurker costs no AI and no steering: it is
/// out of the horde controller (<see cref="Zombie.HordeActive"/>), never moved, and only looks for a person a few times a
/// second (a loop over the players). It wakes when a person comes within its type's <c>wakeRange</c> (a snag, a crawler,
/// a mire: rising out of the crop or the water as a ground spawn does, the snag straight into its lurch), when it is hurt
/// (a shot, a plate off, a blast's stagger), or when a person within twice that range fires; a perched dropper drops on a
/// person who comes within its wake range across the ground: a leap down that lands on them, then it swipes where it lands.
/// Allocation-free per tick.
/// </summary>
public sealed partial class Game
{
    /// <summary>Counters (the checks): lurkers laid by kind, woken by kind, and drops from a perch.</summary>
    public readonly int[] WildLurked = new int[5], WildWoke = new int[5];

    public int WildDrops;

    /// <summary>How long a lurker lies before it looks for anyone (it never wakes on a person it was laid beside).</summary>
    private const double LurkGrace = 1.0;

    /// <summary>Perch height up a trunk (m): 6 to 12 as the brief says, and at least this much trunk over it.</summary>
    private const float PerchLow = 6f, PerchHigh = 12f, PerchHeadroom = 1.5f;

    /// <summary>How far round a spot a dropper looks for a trunk, and a mire for shallows (m).</summary>
    private const float PerchSearch = 14f, UnderSearch = 16f;

    private readonly List<ContactShape> _lurkTrunks = new(64);

    /// <summary>
    /// The way a wild zombie of <paramref name="t"/> rising by <paramref name="row"/> lies in wait (none: it rises and hunts):
    /// its type's lurk, or a walker lying in the crop by the row's crawlers share.
    /// </summary>
    private ZombieLurk WildLurkFor(WildBiome row, ZombieTypeDef t, int type)
    {
        if (t.Lurk != ZombieLurk.None)
            return t.Lurk;
        return type == 0 && row.Crawlers > 0 && SbRand() < row.Crawlers ? ZombieLurk.Prone : ZombieLurk.None;
    }

    /// <summary>
    /// Where a lurker lies near <paramref name="feet"/>: a snag or a crawler where it stands, a mire on the nearest shallows
    /// (a planetoid's water between 0.4 m and the deep line), a dropper up the nearest trunk tall enough. False: no such place
    /// (it rises and hunts as its type does). <paramref name="yaw"/>: which way it faces (a dropper faces its trunk).
    /// </summary>
    private bool WildLurkPlace(ZombieLurk lurk, ref Vector3 feet, out float yaw)
    {
        yaw = SbRand() * MathF.Tau;
        var pl = World.Map.Planetoid;
        switch (lurk)
        {
            case ZombieLurk.Snag:
            case ZombieLurk.Prone:
                return true;
            case ZombieLurk.Under:
            {
                if (pl is not { HasSeasCached: true })
                    return false;
                GravityFrames.Frame(feet, out var r, out _, out var n);
                var a0 = SbRand() * MathF.Tau;
                for (var ring = 1; ring <= 4; ring++)
                for (var k = 0; k < 6; k++)
                {
                    var a = a0 + k * (MathF.Tau / 6);
                    var guess = feet + (r * MathF.Sin(a) + n * MathF.Cos(a)) * (UnderSearch * ring / 4f);
                    var d = pl.WaterDepth(guess);
                    if (d < 0.4f || d > CurvedFlow.DeepWater)
                        continue;
                    var g = ConstructWorld.Ground(World.Query, guess);
                    if (!float.IsFinite(g.X + g.Y + g.Z))
                        continue;
                    if (!WildLurkAllowed(g))
                        continue;
                    feet = g + GravityFrames.UpAt(g) * 0.02f;
                    return true;
                }
                return false;
            }
            case ZombieLurk.Perch:
            {
                if (pl?.Flora is not { } flora)
                    return false;
                var up = GravityFrames.UpAt(feet);
                var mid = feet + up * (PerchHigh * 0.5f);
                var half = new Vector3(PerchSearch);
                _lurkTrunks.Clear();
                flora.GatherTrunks(mid - half, mid + half, _lurkTrunks);
                var best = -1;
                var bestD = float.MaxValue;
                for (var i = 0; i < _lurkTrunks.Count; i++)
                {
                    var b = _lurkTrunks[i].Box;
                    if (b.Half.Y * 2 < PerchLow + PerchHeadroom)
                        continue; // (too short to hide in)
                    var d = Vector3.DistanceSquared(b.Center - b.AxisY * b.Half.Y, feet);
                    if (d < bestD)
                    {
                        bestD = d;
                        best = i;
                    }
                }
                if (best < 0)
                    return false;
                var box = _lurkTrunks[best].Box;
                _lurkTrunks.Clear();
                var foot = box.Center - box.AxisY * box.Half.Y;
                var h = MathF.Min(PerchLow + SbRand() * (PerchHigh - PerchLow), box.Half.Y * 2 - PerchHeadroom);
                var a = SbRand() * MathF.Tau;
                var side = box.AxisX * MathF.Cos(a) + box.AxisZ * MathF.Sin(a);
                var at = foot + box.AxisY * h + side * (MathF.Max(box.Half.X, box.Half.Z) * 1.42f + World.PlayerRadius + 0.05f);
                if (World.Blocked(at) || !WildLurkAllowed(at))
                    return false;
                feet = at;
                yaw = GravityFrames.YawOf(at, -side); // (facing its trunk, clinging)
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary>
    /// May a lurker moved from where the wilds checked (a mire to shallows, a dropper to a trunk, up to about 16 m) lie at
    /// <paramref name="at"/>: outside the safe circles and no nearer a person than the wilds' near ring's half?
    /// </summary>
    private bool WildLurkAllowed(Vector3 at)
    {
        if (World.Map.Sandbox?.Wilds is not { } w)
            return true;
        if (w.Safe.Count > 0)
        {
            if (World.Map.Planetoid is { } pl)
            {
                WildDir(pl, at, out var x, out var y, out var z);
                if (WildsGround.InSafe(w, pl, x, y, z))
                    return false;
            }
            else if (WildsGround.InSafeFlat(w, at))
                return false;
        }
        return !WildNear(at, w.Near * 0.5f);
    }

    /// <summary>Lays a just-raised zombie down to wait at <paramref name="feet"/> (no rising: it is there, still).</summary>
    private void LurkStart(Zombie z, ZombieLurk lurk, Vector3 feet, float yaw, double now)
    {
        z.Sim = new MoveState { Position = feet, Grounded = lurk != ZombieLurk.Perch };
        z.PrevPos = feet;
        z.Yaw = z.RenderYaw = yaw;
        SetZState(z, ZState.Chase, now);
        z.Lurk = lurk;
        z.LurkPlates = z.Plates;
        z.LurkCheckAt = now + LurkGrace + (z.Id & 15) * 0.01;
        WildLurked[(int)lurk]++;
    }

    /// <summary>
    /// Server, each tick of a lurking zombie in place of its think: still, and a few times a second a look for the nearest
    /// person. True while it still waits.
    /// </summary>
    private bool LurkTick(Zombie z, double now)
    {
        var hurt = z.Health < z.MaxHealth || z.Plates != z.LurkPlates || now < z.StunnedUntil || z.Grabbing;
        if (!hurt && now < z.LurkCheckAt)
            return true;
        z.LurkCheckAt = now + 0.25;
        Player? best = null;
        var bestD = float.MaxValue;
        var heard = false;
        var wake = z.Kind.WakeRange;
        foreach (var p in Players.Values)
        {
            if (!ZPrey(p))
                continue;
            var d = Vector3.DistanceSquared(p.Position, z.Position);
            if (d < bestD)
            {
                bestD = d;
                best = p;
            }
            if (p.Id < _wildNoiseAt.Length && now - _wildNoiseAt[p.Id] < 1.0 && d < 4 * wake * wake)
                heard = true; // (a shot close by: it gets up to see)
        }
        if (z.Lurk == ZombieLurk.Perch)
        {
            if (best == null)
                return !hurt || LurkWake(z, null, now);
            HordeFrame.At = z.Position;
            var to = best.Position - z.Position;
            if (!hurt && !heard && HordeFrame.Flat(to) > wake)
                return true;
            return LurkWake(z, best, now);
        }
        if (!hurt && !heard && bestD > wake * wake)
            return true;
        return LurkWake(z, best, now);
    }

    /// <summary>Wakes a lurker: up out of the crop or the water, the snag lurching off, the dropper dropping (on <paramref name="target"/> if any). Always false (it no longer waits).</summary>
    private bool LurkWake(Zombie z, Player? target, double now)
    {
        var lurk = z.Lurk;
        z.Lurk = ZombieLurk.None;
        WildWoke[(int)lurk]++;
        if (z.Kind.Gait < 0 && z.Speed == ZSpeed.Walk)
            z.Speed = ZSpeed.Run; // (roused, it comes at a run: a walker woken in a building 20 m off took 15 s to arrive and stood as good as still; survival brief Q2, P2. A type with its own gait keeps it)
        if (target != null)
        {
            z.Target = target.Id;
            z.NextTarget = now + 0.5;
        }
        z.StuckAt = now;
        z.StuckPos = z.Position;
        switch (lurk)
        {
            case ZombieLurk.Prone:
            case ZombieLurk.Under:
                SetZState(z, ZState.Rising, now); // (up out of the crop or the water, as a ground spawn climbs out)
                break;
            case ZombieLurk.Perch:
                PerchDrop(z, target, now);
                break;
        }
        return false;
    }

    /// <summary>
    /// A dropper lets go of its trunk: a leap down (the pounce's air state) that lands on <paramref name="target"/>, or
    /// straight down with none; it swipes where it lands, so it hurts nothing it doesn't reach.
    /// </summary>
    private void PerchDrop(Zombie z, Player? target, double now)
    {
        HordeFrame.At = z.Position;
        var up = HordeFrame.Up;
        var g = GravityFrames.Curved ? GravityFrames.GravityAt(z.Position).Length() : World.Gravity;
        var dir = HordeFrame.Forward(z.Yaw);
        var speed = 0f;
        var fall = 1f;
        if (target != null)
        {
            var to = target.Position - z.Position;
            var flat = HordeFrame.Flat(to);
            var drop = MathF.Max(0.5f, -HordeFrame.Vert(to));
            fall = MathF.Sqrt(2 * drop / MathF.Max(g, 0.5f));
            if (flat > 0.2f)
            {
                dir = HordeFrame.Level(to) / flat;
                speed = MathF.Min(flat / fall, z.Kind.PounceSpeed);
            }
        }
        z.Sim.Velocity = dir * speed + up * 1.0f; // (it pushes off the trunk)
        z.Sim.Grounded = false;
        z.PounceSpeedNow = speed;
        z.PounceYaw = z.Yaw = HordeFrame.Yaw(dir);
        z.PounceUntil = now + fall + 1.5;
        z.PounceReadyAt = now + z.Kind.PounceCooldown;
        z.NextSwing = Math.Min(z.NextSwing, now);
        z.StuckAt = now + 1;
        ZPounces++;
        WildDrops++;
    }

    /// <summary>
    /// Checks (<c>--zombie-planet-check</c>): one zombie of <paramref name="typeKey"/> laid in wait as <paramref name="lurk"/>
    /// near <paramref name="at"/>, as the wilds lay one. Null when it can't be (no trunk or shallows near, no stand-in map).
    /// </summary>
    internal Zombie? CheckSpawnLurker(Vector3 at, string typeKey, ZombieLurk lurk, double now)
    {
        if (!WildLurkPlace(lurk, ref at, out var yaw) || CheckSpawnZombie(at, typeKey, now) is not { } z)
            return null;
        if (z.Kind.Gait < 0)
            z.Speed = ZSpeed.Walk; // (until it wakes: LurkWake; a type with its own gait keeps it)
        LurkStart(z, lurk, at, yaw, now);
        return z;
    }

    /// <summary>Checks (<c>--zombie-planet-check --floors</c>): a laid lurker woken at once, as a person close by wakes it.</summary>
    internal void CheckWakeLurker(Zombie z, Player? target, double now) => LurkWake(z, target, now);

    /// <summary>Every new match: the ambush counters start again.</summary>
    private void ResetAmbush()
    {
        Array.Clear(WildLurked);
        Array.Clear(WildWoke);
        WildDrops = 0;
    }
}
