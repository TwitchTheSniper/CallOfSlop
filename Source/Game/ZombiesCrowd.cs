using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The mass horde's crowd tier in the Zombies mode (docs/sandbox/MASS-HORDE.md, the spike): only on maps whose section
/// says <c>"crowd": N</c> (Dev/MassHordeTest.json). Each round is N zombies, seeded as crowd particles
/// (<see cref="HordeCrowd"/>) out in the field; near the players the nearest are promoted to full zombies (the
/// individual tier: AI, collision, hit boxes, animation and network as ever), a few a tick up to the individual cap;
/// healthy individuals far from everyone go back to the crowd (hysteresis: promote under 22 m, demote over 34 m held
/// for 2 s). Distances count by sight (CrowdSight.cs, MASS-HORDE.md "Waking and sleeping"): what no player sees counts
/// further, so the players' view wakes first and the unseen sleeps first. Counts always add up: crowd + alive + killed = the round's total. Every other map: nothing here runs.
/// </summary>
public sealed partial class Zombie
{
    /// <summary>A crowd map (ZombiesCrowd.cs): when it was promoted out of the crowd (woken), and when a player last saw it.</summary>
    public double CrowdWokeAt, CrowdSeenAt;

    /// <summary>A crowd map: since when it has counted past the demote range (-1: it doesn't now), the far clock a stray goes back to the crowd by.</summary>
    public double CrowdFarAt = -1;

    /// <summary>
    /// Visual only, the seamless tier change (docs/sandbox/MASS-HORDE.md, "Wake waves"): the offset (m, flat) from where
    /// it is to where the crowd zombie it came out of was drawn, eased out over <see cref="CrowdOffDur"/> s
    /// (<see cref="CrowdOffLeft"/> left), and that one's yaw; <see cref="CrowdTook"/>: a client has looked for the drawn
    /// crowd zombie it came out of.
    /// </summary>
    public Vector3 CrowdOff;

    public float CrowdOffLeft, CrowdOffDur = 1, CrowdOffYaw;

    public bool CrowdTook;
}

public sealed partial class Game
{
    /// <summary>The crowd tier (server; empty on every map without "crowd").</summary>
    public readonly HordeCrowd Crowd = new();

    /// <summary>Self-test: the next crowd round's size instead of the map's (0: the map's).</summary>
    public int CrowdOverride;

    /// <summary>The round's crowd total and the zombies killed in it (the conservation check: crowd + alive + killed = total).</summary>
    public int CrowdRoundTotal, CrowdRoundKills;

    private readonly float[] _crowdTX = new float[HordeController<Zombie>.MaxTargets], _crowdTZ = new float[HordeController<Zombie>.MaxTargets];
    private readonly int[] _crowdPick = new int[64];

    /// <summary>Is this a crowd map (in the Zombies mode)?</summary>
    public bool CrowdOn => ZMap is { Crowd: > 0 };

    /// <summary>The most individuals at once on a crowd map: the crowd's cap, the host's horde cap.</summary>
    public int CrowdIndividualCap => Math.Clamp(Math.Min(ZRules.Crowd.IndividualCap, HostHordeCap), 1, MaxZombies);

    /// <summary>Server, at a crowd round's start: the whole round seeded as particles over the field, away from the players.</summary>
    private void CrowdBeginRound(ZombiesMap zm, int round, double now)
    {
        if (zm.Stress != null)
        {
            StressBeginRound(zm, zm.Stress, round, now); // a stress map: the hordes on their staging areas (ZombiesCrowdStress.cs)
            return;
        }
        var n = Math.Clamp(CrowdOverride > 0 ? CrowdOverride : zm.Crowd, 1, ZombiesMap.MaxCrowd);
        var floor = zm.Areas[zm.StartArea];
        Crowd.Tuning = ZRules.Crowd; // (the rules file's "crowd" section)
        Crowd.Pace = CrowdPace.For(ZRules, Crowd.Tuning, round); // the round's speed mix, as individuals get it (CrowdPace.cs)
        Crowd.SetGoal(false);
        Crowd.Hold = false;
        StressState = StressPhase.Off;
        Crowd.Setup(World.Map, floor.Y0 > -1e5f && floor.Y0 < 1e5f ? floor.Y0 : 0f, n);
        Crowd.Clear();
        _crowdRound = (_crowdRound + 1) & 0xFFFF; // (clients get a keyframe: ZombiesCrowdNet.cs)
        _zToSpawn = 0;
        _zRoundTotal = n;
        CrowdRoundTotal = n;
        CrowdRoundKills = 0;
        // The players' middle: the start area's centre.
        var cx = (floor.X0 + floor.X1) / 2;
        var cz = (floor.Z0 + floor.Z1) / 2;
        var keep = Crowd.Tuning.PromoteRange + 2; // (just outside the promote range: the first arrive in a second or two)
        var rng = HordeCrowd.Hash(ZSeed ^ (uint)(round * 7919) ^ 0xC20D);
        float Rand()
        {
            rng ^= rng << 13;
            rng ^= rng >> 17;
            rng ^= rng << 5;
            return (rng >> 8) / 16777216f;
        }
        var hp = CrowdZombieHealth(round);
        var hx = World.Map.HalfX - 1;
        var hz = World.Map.HalfZ - 1;
        Crowd.MassHP = hp;
        var massFrom = Crowd.Tuning.Mass ? Crowd.Tuning.MassRange + Crowd.Tuning.MassHysteresis : 0f;
        for (var tries = 0; Crowd.Total < n && tries < n * 20; tries++)
        {
            var x = (Rand() * 2 - 1) * hx;
            var z = (Rand() * 2 - 1) * hz;
            var dx = x - cx;
            var dz = z - cz;
            if (dx * dx + dz * dz < keep * keep || !Crowd.Walkable(x, z))
                continue;
            if (massFrom > 0 && dx * dx + dz * dz > massFrom * massFrom)
                Crowd.AddMass(x, z); // far out: straight into the mass tier (HordeCrowd.Mass.cs)
            else
                Crowd.Add(x, z, 0, 0, (uint)Crowd.Count * 2654435761u ^ rng, ServerTick, hp);
        }
        _zRoundTotal = CrowdRoundTotal = Crowd.Total;
        Console.WriteLine($"[zombies] crowd round {round}: {Crowd.Total} zombies in the crowd ({Crowd.MassTotal} of them in the mass tier) ({Crowd.FlowCells} flow cells, {Crowd.Bytes / 1024} KB)");
    }

    /// <summary>
    /// Server, every tick on a crowd map (from <see cref="TickHorde"/>, before the horde controller's tick): the players'
    /// views, demote (put to sleep) the individuals that count furthest, tick the crowd, promote (wake) this tick's
    /// nearest-counting candidates. No allocation.
    /// </summary>
    internal void CrowdTick(ZombiesMap zm, double now)
    {
        if (!Crowd.Ready)
            return; // (no crowd round yet)
        if (zm.Stress is { } stress)
            StressTick(stress, now); // a stress map: staging, descent, merge, waves (ZombiesCrowdStress.cs)
        var tuning = Crowd.Tuning;
        // The players standing, in id order: the crowd's targets, and the views it wakes and sleeps by (CrowdSight.cs).
        var targets = 0;
        var sight = Crowd.Sight;
        sight.Begin(tuning);
        for (var id = 0; id < 256 && targets < _crowdTX.Length; id++)
            if (Players.TryGetValue((byte)id, out var p) && ZPrey(p))
            {
                if (Crowd.Windowed)
                {
                    // A round world: the crowd's window frame (HordeCrowd.Window.cs); people outside the window aren't hunted by it.
                    var f = Crowd.Frame;
                    var lp = f.ToLocal(p.Position);
                    if (MathF.Abs(lp.X) > CrowdWindowGround.Half || MathF.Abs(lp.Z) > CrowdWindowGround.Half)
                        continue;
                    _crowdTX[targets] = lp.X;
                    _crowdTZ[targets] = lp.Z;
                    var (yaw, pitch) = f.Angles(GravityFrames.Forward(p.Position, p.Yaw, p.Pitch));
                    sight.AddView(f.ToLocal(GravityFrames.Above(p.Position, World.EyeHeight)), yaw, pitch);
                    targets++;
                    continue;
                }
                _crowdTX[targets] = p.Position.X;
                _crowdTZ[targets] = p.Position.Z;
                sight.AddView(p.Position + new Vector3(0, World.EyeHeight, 0), p.Yaw, p.Pitch);
                targets++;
            }
            else if (id > 0 && Players.Count == 0)
                break;
        if (ServerTick % Math.Max(1, tuning.NetEvery) == 0 || _crowdSightViews != targets)
            sight.Occlude(tuning.DemoteRange + 6f); // (the ground between each player and the cells near them, every few ticks)
        _crowdSightViews = targets;

        // Demote (put to sleep): a healthy, plain chasing individual that has been awake a while goes back to the crowd when
        // it counts as far (CrowdSight.Score: its distance, or further when nobody has seen it for a moment) for a while,
        // or, with the individual tier full and crowd zombies waiting, when it counts clearly further than the nearest of
        // them (the furthest-counting first, so what the players can't see sleeps first and what they can see wakes).
        var alive = 0;
        var demoted = 0;
        var pressure = Crowd.Near > 0 && _zAlive >= CrowdIndividualCap ? Crowd.NearBest + tuning.SwapMargin : float.MaxValue;
        _crowdSleepN = 0;
        for (var i = Horde.Count - 1; i >= 0; i--)
        {
            var z = Horde[i];
            if (z.State == ZState.Dead)
                continue;
            alive++;
            if (targets == 0 || z.Lurk != ZombieLurk.None)
                continue; // (a lurker lies where it was laid: ZombiesAmbush.cs)
            var pos = Crowd.Frame.ToLocal(z.Position); // (the window's frame on a round world)
            if (Crowd.Windowed && (MathF.Abs(pos.X) > CrowdWindowGround.Half - 4 || MathF.Abs(pos.Z) > CrowdWindowGround.Half - 4))
                continue; // (outside the window: it stays awake)
            var score = sight.Score(pos.X, pos.Y + 1f, pos.Z, out var seen, out var nearest);
            if (seen)
                z.CrowdSeenAt = now;
            var seenLately = now - z.CrowdSeenAt < tuning.UnseenGrace;
            if (seenLately)
                score = nearest; // (seen a moment ago: it counts at its distance a little longer)
            if (score > tuning.DemoteRange)
            {
                if (z.CrowdFarAt < 0)
                    z.CrowdFarAt = now; // (the far clock starts)
            }
            else
                z.CrowdFarAt = -1;
            // Never one swinging at a player, at a window, on a climb, grabbing, pouncing, a slug, or burning, stunned or
            // slowed (those end in a moment; a burn's damage is still to pay), or one just woken.
            if (z.State != ZState.Chase || now - z.CrowdWokeAt < tuning.MinAwake || z.Slug || z.Grabbing || z.PounceUntil > now
                || z.BurnUntil > now || z.StunnedUntil > now || z.SlowUntil > now || z.SbBody != 0 // (nor a Sandbox spawner's own: it counts them, GameSandboxSpawns.cs)
                || z.SbWild || z.SbNest != 0 || !CrowdCarries(z.Type)) // (nor a wild one, which the wilds count, nor a nest's matriarch, which its nest watches, nor a type the crowd can't take: CrowdCarries)
                continue;
            var healthy = z.Health == z.MaxHealth && z.Limbs == 0;
            // Far: a healthy one as soon as it counts past the demote range (awake a while); a stray (hurt, or a limb
            // lost) once it has counted that far for demoteSeconds on its far clock, so it doesn't hold a slot the
            // zombies nearer the players need (its wounds go with it: the particle keeps its health). One with a limb
            // lost goes only while nobody sees it (it comes back whole).
            var far = healthy
                ? score > tuning.DemoteRange && now - z.StateAt >= tuning.DemoteSeconds
                : tuning.RejoinStrays && z.CrowdFarAt >= 0 && now - z.CrowdFarAt >= tuning.DemoteSeconds && (z.Limbs == 0 || !seenLately);
            // (Never swapped out near the range it would wake again unseen: a zombie at the player's back stays awake, and
            // one put to sleep doesn't walk back into that range while it rests. Only healthy ones are swapped.)
            if (far || healthy && score > pressure && nearest * MathF.Max(1f, tuning.UnseenWeight) > tuning.PromoteRange + tuning.SwapMargin)
                CrowdSleepOffer(i, far ? float.MaxValue : score, tuning.DemotePerTick);
        }
        // The chosen ones, highest index first (removing one leaves the lower indices where they are).
        CrowdSleepSort();
        for (var k = 0; k < _crowdSleepN; k++)
        {
            var i = _crowdSleepIdx[k];
            var z = Horde[i];
            var pos = Crowd.Frame.ToLocal(z.Position);
            var full = Crowd.Count >= Crowd.X.Length;
            // The particles full (a huge horde packed round the players): a healthy one far out goes straight into the mass
            // (its cell), a hurt one stays awake (only the particles carry wounds of their own). Checked before its type
            // takes a slot, so one that stays awake doesn't use up one of the crowd's eight.
            if (full && (!tuning.Mass || z.Health != z.MaxHealth || z.Limbs != 0 || Crowd.MassCount.Length == 0))
                continue;
            var kind = Crowd.KindSlot(z.Type, ZRules.TypeAt(z.Type)); // (its type goes with it: HordeCrowd.Kinds.cs)
            if (kind < 0)
                continue; // (the crowd carries all the types it can: this one stays awake)
            if (full)
            {
                Crowd.AddMass(pos.X, pos.Z, kind);
            }
            else
            {
                var v = (pos - Crowd.Frame.ToLocal(z.PrevPos)) / World.TickDt;
                var pi = Crowd.Add(pos.X, pos.Z, v.X, v.Z, z.Id, ServerTick, z.Health, (int)z.Speed, kind); // (its speed class and type go with it)
                if (pi >= 0)
                {
                    Crowd.RestUntil[pi] = ServerTick + (long)(tuning.MinAwake * World.TickRate);
                    if (tuning.SoftWake)
                        Crowd.Walk[pi] = z.Gait / MathF.Tau * 4f * ZombieAnim.StrideHalf(z.Speed, z.Limbs); // (its point in the walk, drawn on)
                    CrowdNoteSleep(Crowd.Look[pi], now);
                }
            }
            if (z.Health != z.MaxHealth || z.Limbs != 0)
                CrowdStraysRejoined++;
            sight.Score(pos.X, pos.Y + 1f, pos.Z, out var seenNow, out _);
            if (seenNow)
                CrowdSleptSeen++;
            else
                CrowdSleptUnseen++;
            Horde.RemoveAt(i);
            _zById.Remove(z.Id);
            FreeZombieSlot(z);
            Crowd.Demoted++;
            demoted++;
            alive--;
        }

        // The individuals push the crowd's particles.
        var b = 0;
        foreach (var z in Horde)
            if (z.State != ZState.Dead && b < Crowd.BlockX.Length)
            {
                var bp = Crowd.Frame.ToLocal(z.Position);
                Crowd.BlockX[b] = bp.X;
                Crowd.BlockZ[b] = bp.Z;
                b++;
            }
        Crowd.BlockCount = b;

        var room = Math.Max(0, CrowdIndividualCap - alive);
        var ms0 = Crowd.TickMs;
        Crowd.Tick(ServerTick, _crowdTX.AsSpan(0, targets), _crowdTZ.AsSpan(0, targets), room);
        _crowdLastTickMs = Crowd.TickMs - ms0;
        CrowdPerfSample(); // the F9 window's one-second figures (ZombiesCrowdStress.cs)
        if (ServerTick % Math.Max(1, tuning.NetEvery) == 0)
            CrowdCount(); // the cells' counts: the network's (ZombiesCrowdNet.cs) and the crowd surface's (ZombiesCrowdSurface.cs)

        // Promote this tick's nearest candidates (removed from the crowd highest index first, so the others keep theirs).
        var n = Math.Min(Crowd.CandidateCount, Math.Min(room, _crowdPick.Length));
        if (n == 0)
            return;
        Array.Copy(Crowd.Candidates, _crowdPick, n);
        Array.Sort(_crowdPick, 0, n);
        var spawner = zm.Spawners.Count > 0 ? zm.Spawners.FindIndex(s => s.Window < 0) : -1;
        if (spawner < 0)
            spawner = 0;
        for (var k = n - 1; k >= 0; k--)
        {
            var i = _crowdPick[k];
            var at = new Vector3(Crowd.X[i], Crowd.GroundAt(Crowd.X[i], Crowd.Z[i]), Crowd.Z[i]);
            var vx = Crowd.VX[i];
            var vz = Crowd.VZ[i];
            var hp = Crowd.HP[i];
            var cls = (ZSpeed)Crowd.Cls[i];
            var type = Crowd.Kinds.Type[Crowd.Kind[i]]; // (it wakes as the type it was: HordeCrowd.Kinds.cs)
            // (Visual: what is left of its hand-over from the mass, and its point in the walk, go with it.)
            var hw = Crowd.HandWeight(i);
            var hoff = new Vector3(Crowd.HandX[i] * hw, 0, Crowd.HandZ[i] * hw);
            var hleft = Crowd.HandLeft[i] > 0 ? Crowd.HandLeft[i] : 0f;
            var hyaw = Crowd.HandYaw[i];
            var walked = Crowd.Walk[i];
            CrowdNoteWake(Crowd.Look[i], now);
            if (sight.Views > 0)
            {
                sight.Score(at.X, at.Y + 1f, at.Z, out var seenNow, out _);
                if (seenNow)
                    CrowdWokeSeen++;
                else
                    CrowdWokeUnseen++;
            }
            Crowd.RemoveAt(i);
            var local = at;
            at = Crowd.Frame.ToWorld(at); // (a round world: out of the window's frame)
            var z = SpawnZombie(zm, spawner, now, at, type: type);
            z.Health = Math.Clamp((int)MathF.Ceiling(hp), 1, z.MaxHealth); // (a crowd zombie hurt by a blast stays hurt)
            if (Crowd.Pace.ByRound)
                z.Speed = cls; // (its speed class from the crowd: no jump in pace as it wakes; CrowdPace.cs)
            z.CrowdFarAt = -1;
            z.Window = -1;
            z.Area = zm.AreaAt(at);
            SetZState(z, ZState.Chase, now); // (straight in: no rising out of the ground)
            z.CrowdWokeAt = z.CrowdSeenAt = now;
            if (vx * vx + vz * vz > 1e-4f)
                z.Yaw = z.RenderYaw = Crowd.Windowed ? GravityFrames.YawOf(at, Crowd.Frame.DirToWorld(new Vector3(vx, 0, vz))) : MathF.Atan2(vx, -vz);
            if (Crowd.Tuning.SoftWake)
            {
                z.Gait = walked / (4f * ZombieAnim.StrideHalf(z.Speed)) * MathF.Tau % (MathF.Tau * 150); // (its point in the walk, as the crowd drew it)
                if (hleft > 0)
                    (z.CrowdOff, z.CrowdOffLeft, z.CrowdOffDur, z.CrowdOffYaw) = (Crowd.Frame.DirToWorld(hoff), hleft, hleft, CrowdYawToWorld(local, hyaw));
            }
            _zAlive++;
            Crowd.Promoted++;
        }
    }

    // ---- The seamless tier change (docs/sandbox/MASS-HORDE.md, "Wake waves") ---------------------------------------

    /// <summary>
    /// A frame of an individual on a crowd map (visual only). A client: one that has just appeared out of the crowd takes
    /// over the drawn crowd zombie nearest it (<see cref="CrowdAgents.TakeOver"/>: its place, yaw and walk), which stops
    /// drawing. Host and client: while it has an offset to where it was drawn in the crowd, it is drawn there, eased out
    /// over a moment and turned from that one's yaw to its own, so nothing jumps as it changes tier.
    /// </summary>
    /// <summary>How far (m) a client's individual looks for the drawn crowd zombie it came out of.</summary>
    public const float CrowdTakeOverReach = 6f;

    private void CrowdHandFrame(Zombie z, float dt)
    {
        if (!IsServer && !z.CrowdTook && z.Alive && ZRules.Crowd.SoftWake)
        {
            z.CrowdTook = true;
            // (Within a few metres: the client's picture of the cells trails the server by a send or two, more with lag, and a
            // crowd chasing a car is metres on by then; the offset is eased out below, so a far take-over slides, never pops.)
            var rp = CrowdDrawFrame.ToLocal(z.RenderPos); // (the drawn crowd's frame: a round world's window)
            if (DrawnCrowd is { } a && a.TakeOver(rp.X, rp.Z, CrowdTakeOverReach, (int)z.Speed, counted: true, out var pose) >= 0)
            {
                var off = CrowdDrawFrame.DirToWorld(new Vector3(pose.X - rp.X, 0, pose.Z - rp.Z));
                var dur = Math.Clamp(off.Length() / CrowdView.HandSpeed, CrowdView.HandMin, CrowdView.HandMax);
                (z.CrowdOff, z.CrowdOffLeft, z.CrowdOffDur, z.CrowdOffYaw) = (off, dur, dur, CrowdYawToWorld(CrowdDrawFrame, rp, pose.Yaw));
                z.Gait = pose.Walk / (4f * ZombieAnim.StrideHalf(z.Speed)) * MathF.Tau % (MathF.Tau * 150);
                z.AnimPrevSet = false; // (its drawn speed starts afresh, from the crowd's walk)
            }
        }
        if (z.CrowdOffLeft <= 0)
            return;
        var t = MathF.Min(1f, z.CrowdOffLeft / MathF.Max(z.CrowdOffDur, 1e-3f));
        var w = t * t * (3f - 2f * t);
        var ter = World.Map.Terrain;
        var g0 = ter?.Sample(z.RenderPos.X, z.RenderPos.Z) ?? 0f;
        z.RenderPos += z.CrowdOff * w;
        if (ter != null)
            z.RenderPos.Y += ter.Sample(z.RenderPos.X, z.RenderPos.Z) - g0; // (on the ground where it is drawn)
        z.RenderYaw = World.LerpAngle(z.RenderYaw, z.CrowdOffYaw, w);
        z.CrowdOffLeft = MathF.Max(0f, z.CrowdOffLeft - dt);
    }

    // ---- Waking and sleeping by sight (docs/sandbox/MASS-HORDE.md, "Waking and sleeping") ------------------------

    private int _crowdSightViews = -1;
    private readonly int[] _crowdSleepIdx = new int[64];
    private readonly float[] _crowdSleepScore = new float[64];
    private int _crowdSleepN;

    /// <summary>Keeps the <paramref name="want"/> individuals that count furthest (insertion, furthest first).</summary>
    private void CrowdSleepOffer(int i, float score, int want)
    {
        want = Math.Min(want, _crowdSleepIdx.Length);
        if (want <= 0)
            return;
        var n = _crowdSleepN;
        if (n == want && score <= _crowdSleepScore[n - 1])
            return;
        var k = n < want ? n++ : n - 1;
        while (k > 0 && _crowdSleepScore[k - 1] < score)
        {
            _crowdSleepScore[k] = _crowdSleepScore[k - 1];
            _crowdSleepIdx[k] = _crowdSleepIdx[k - 1];
            k--;
        }
        _crowdSleepScore[k] = score;
        _crowdSleepIdx[k] = i;
        _crowdSleepN = n;
    }

    /// <summary>The chosen individuals by index, highest first.</summary>
    private void CrowdSleepSort()
    {
        for (var a = 1; a < _crowdSleepN; a++)
            for (var b = a; b > 0 && _crowdSleepIdx[b] > _crowdSleepIdx[b - 1]; b--)
                (_crowdSleepIdx[b], _crowdSleepIdx[b - 1]) = (_crowdSleepIdx[b - 1], _crowdSleepIdx[b]);
    }

    // The latest zombies put to sleep (their particle's look) and when: one woken again soon after is a flicker (counted).
    private const int CrowdSleepRing = 128;
    private readonly uint[] _crowdSleptLook = new uint[CrowdSleepRing];
    private readonly double[] _crowdSleptAt = new double[CrowdSleepRing];
    private int _crowdSleptN;

    /// <summary>Zombies woken within <see cref="CrowdFlickerSeconds"/> of being put to sleep (self-test: no flicker over a turn).</summary>
    public int CrowdRewoken;

    public const double CrowdFlickerSeconds = 3;

    /// <summary>Individuals put to sleep that a player sees, and that nobody does (self-test, log).</summary>
    public int CrowdSleptSeen, CrowdSleptUnseen;

    /// <summary>Strays (hurt or limb-lost individuals far from every player) put back into the crowd (self-test, log).</summary>
    public int CrowdStraysRejoined;

    /// <summary>Crowd zombies woken (promoted) that a player saw, and that nobody did (near enough to wake unseen; self-test, log).</summary>
    public int CrowdWokeSeen, CrowdWokeUnseen;

    private void CrowdNoteSleep(uint look, double now)
    {
        var k = _crowdSleptN++ & (CrowdSleepRing - 1);
        _crowdSleptLook[k] = look;
        _crowdSleptAt[k] = now;
    }

    private void CrowdNoteWake(uint look, double now)
    {
        for (var k = 0; k < Math.Min(_crowdSleptN, CrowdSleepRing); k++)
            if (_crowdSleptLook[k] == look && now - _crowdSleptAt[k] < CrowdFlickerSeconds)
            {
                CrowdRewoken++;
                _crowdSleptAt[k] = double.MinValue;
                return;
            }
    }

    /// <summary>A crowd zombie's health in round <paramref name="round"/>: an individual walker's (the round's health and the walker type's multiplier, as TypeSetup gives it).</summary>
    internal float CrowdZombieHealth(int round)
    {
        var t = ZRules.TypeAt(0);
        var hp = ZRules.ZombieHealth(Math.Max(1, round));
        return t.HealthFixed > 0 ? t.HealthFixed : Math.Max(1, (int)MathF.Round(hp * t.HealthMult));
    }

    /// <summary>Server: a zombie died (kill credit as ever); the crowd round's conservation count.</summary>
    private void CrowdNoteKill()
    {
        if (CrowdRoundTotal > 0)
            CrowdRoundKills++;
    }

    // ---- Combat against the crowd (docs/sandbox/MASS-HORDE.md, "Combat") --------------------------------------------

    private const int CrowdShotMax = 64;
    private readonly int[] _crowdShotIdx = new int[CrowdShotMax];
    private readonly float[] _crowdShotDmg = new float[CrowdShotMax];
    private readonly bool[] _crowdShotHead = new bool[CrowdShotMax];
    private int _crowdShotN;
    private readonly int[] _crowdHits = new int[4096];

    // A trigger pull's hits on mass zombies (cell, slot), added up per zombie like individuals', and the first one's ray (pierce).
    private readonly int[] _massShotCell = new int[CrowdShotMax], _massShotSlot = new int[CrowdShotMax];
    private readonly float[] _massShotDmg = new float[CrowdShotMax];
    private readonly bool[] _massShotHead = new bool[CrowdShotMax];
    private int _massShotN;
    private (Vector3 O, Vector3 D, float Dist) _massShotRay;

    /// <summary>Crowd zombies killed by shots and blasts (log, self-test), and drops rolled for them.</summary>
    public int CrowdShotKills, CrowdBlastKills, CrowdDropRolls;

    /// <summary>Hits on mass zombies by shots (self-test, log), and the last one's spot (the self-test aims there).</summary>
    public int MassShotHits, MassShotKills;

    /// <summary>The most drops and power-ups rolled for one blast's crowd kills (a blast in a crowd of hundreds stays readable). Points are never capped.</summary>
    public const int CrowdBlastDrops = 4;

    /// <summary>How far a hand gun's shot reaches into the far crowd (m): as far as a crowd zombie is drawn (CrowdAgents' fog cut), at most this.</summary>
    public const float CrowdShotReach = 1200f;

    /// <summary>
    /// Server and client, per ray of a hand gun's shot that met nothing within its reach (<paramref name="reach"/>, World.Range
    /// for most guns): how far it may go on into the far crowd, stopped by the ground and constructs. Before, a straight shot
    /// ended at World.Range (200 m), so a horde both peers drew further off couldn't be hurt at all. A round that falls
    /// (<paramref name="arcSpeed"/> over 0) flies on as a round of its own instead (ConstructRounds.cs), and a gun with a
    /// reach of its own (flames, ropes) stops there. Returns <paramref name="dist"/> unchanged otherwise.
    /// </summary>
    internal float CrowdShotFar(Vector3 o, Vector3 d, float dist, float reach, WeaponDef def, float arcSpeed)
    {
        if (!CrowdOn || dist < reach - 0.01f || def.Reach > 0 || arcSpeed > 0)
            return dist;
        var fog = World.Map.FogEnd;
        var far = fog > reach ? MathF.Min(fog + 2f, CrowdShotReach) : CrowdShotReach;
        if (far <= dist)
            return dist;
        // (from the reach's end on: what lies within it was already tested)
        var from = o + d * dist;
        var more = World.Query.Raycast(from, d, far - dist, QueryFilter.Shots);
        if (SandboxOn && Constructs.Raycast(from, d, more, out var ch) && ch.Distance < more)
            more = ch.Distance;
        return dist + more;
    }

    /// <summary>
    /// Server, per ray of a shot that hit no individual zombie: the nearest crowd zombie on it, a particle or a mass
    /// zombie (a shot past the front into the crowd, or into the far horde). Shortens <paramref name="dist"/>. Returns
    /// whether it hit one.
    /// </summary>
    internal bool CrowdRayHit(Vector3 o, Vector3 d, ref float dist, float rayDamage, WeaponDef def, float headMult)
    {
        if (!CrowdOn || Crowd.Total == 0)
            return false;
        var head = false;
        var wo = o;
        var wd = d;
        o = Crowd.Frame.ToLocal(o); // (a round world: the ray in the window's frame, a rigid move, so distances hold)
        d = Crowd.Frame.DirToLocal(d);
        var i = Crowd.Count > 0 ? Crowd.RayHit(o, d, ref dist, out head) : -1;
        if (Crowd.MassTotal > 0 && Crowd.MassRayHit(o, d, ref dist, -1f, out var cell, out var slot, out var mHead))
        {
            var damageAt = rayDamage * def.DamageMultAt(dist) * PenFactor(dist); // (at the hit, as on an individual)
            CrowdMassShotAdd(cell, slot, damageAt * (mHead ? headMult * ZRules.ZombieHeadMult : 1f), mHead, (wo, wd, dist)); // (the world's ray: the pierce casts it)
            return true; // (nearer than the particle, if any: the mass test ran to the particle's distance)
        }
        if (i < 0)
            return false;
        var dmg = rayDamage * def.DamageMultAt(dist) * PenFactor(dist) * (head ? headMult * ZRules.ZombieHeadMult : 1f);
        for (var k = 0; k < _crowdShotN; k++)
            if (_crowdShotIdx[k] == i)
            {
                _crowdShotDmg[k] += dmg;
                _crowdShotHead[k] |= head;
                return true;
            }
        if (_crowdShotN < CrowdShotMax)
        {
            _crowdShotIdx[_crowdShotN] = i;
            _crowdShotDmg[_crowdShotN] = dmg;
            _crowdShotHead[_crowdShotN] = head;
            _crowdShotN++;
        }
        return true;
    }

    private void CrowdMassShotAdd(int cell, int slot, float dmg, bool head, (Vector3 O, Vector3 D, float Dist) ray)
    {
        for (var k = 0; k < _massShotN; k++)
            if (_massShotCell[k] == cell && _massShotSlot[k] == slot)
            {
                _massShotDmg[k] += dmg;
                _massShotHead[k] |= head;
                return;
            }
        if (_massShotN >= CrowdShotMax)
            return;
        if (_massShotN == 0)
            _massShotRay = ray;
        _massShotCell[_massShotN] = cell;
        _massShotSlot[_massShotN] = slot;
        _massShotDmg[_massShotN] = dmg;
        _massShotHead[_massShotN] = head;
        _massShotN++;
    }

    /// <summary>Server: a trigger pull's damage on crowd and mass zombies (one event each, like individuals). Returns hit flags (1 hit, 2 head, 4 kill).</summary>
    internal byte CrowdShotApply(Player shooter, WeaponDef def, double now)
    {
        byte flags = 0;
        var n = _crowdShotN;
        _crowdShotN = 0;
        if (n > 0)
        {
            // Highest index first (removing one moves the last particle into its place).
            for (var a = 1; a < n; a++)
                for (var b = a; b > 0 && _crowdShotIdx[b] > _crowdShotIdx[b - 1]; b--)
                {
                    (_crowdShotIdx[b], _crowdShotIdx[b - 1]) = (_crowdShotIdx[b - 1], _crowdShotIdx[b]);
                    (_crowdShotDmg[b], _crowdShotDmg[b - 1]) = (_crowdShotDmg[b - 1], _crowdShotDmg[b]);
                    (_crowdShotHead[b], _crowdShotHead[b - 1]) = (_crowdShotHead[b - 1], _crowdShotHead[b]);
                }
            for (var k = 0; k < n; k++)
            {
                var i = _crowdShotIdx[k];
                if (i >= Crowd.Count)
                    continue;
                var head = _crowdShotHead[k];
                flags |= (byte)(head ? 3 : 1);
                if (CrowdDamage(shooter, i, _crowdShotDmg[k], head, explosive: false, drops: true, now))
                {
                    flags |= 4;
                    CrowdShotKills++;
                }
            }
        }
        var m = _massShotN;
        if (m > 0)
        {
            // Penetrating rounds go on through the next mass zombies behind the first, as through individuals (ZombiesAmmoEffects.cs, Pierce).
            var mainDmg = 0f;
            for (var k = 0; k < m; k++)
                mainDmg = MathF.Max(mainDmg, _massShotDmg[k]);
            if (def.BuildFlags.Length > 0 && (ZEffectFlags(def.BuildFlags) & (uint)ZEffect.Penetrating) != 0)
                CrowdMassPierce(MathF.Round(mainDmg));
            // Per cell, highest slot first (a kill moves the cell's top slot into the dead one's).
            for (var a = 1; a < _massShotN; a++)
                for (var b = a; b > 0 && MassShotAfter(b, b - 1); b--)
                {
                    (_massShotCell[b], _massShotCell[b - 1]) = (_massShotCell[b - 1], _massShotCell[b]);
                    (_massShotSlot[b], _massShotSlot[b - 1]) = (_massShotSlot[b - 1], _massShotSlot[b]);
                    (_massShotDmg[b], _massShotDmg[b - 1]) = (_massShotDmg[b - 1], _massShotDmg[b]);
                    (_massShotHead[b], _massShotHead[b - 1]) = (_massShotHead[b - 1], _massShotHead[b]);
                }
            for (var k = 0; k < _massShotN; k++)
            {
                var head = _massShotHead[k];
                flags |= (byte)(head ? 3 : 1);
                MassShotHits++;
                if (CrowdMassDamage(shooter, _massShotCell[k], _massShotSlot[k], _massShotDmg[k], head, explosive: false, drops: true, now))
                {
                    flags |= 4;
                    CrowdShotKills++;
                    MassShotKills++;
                }
            }
            _massShotN = 0;
        }
        if ((n > 0 || m > 0) && Horde.Count == 0)
            HordeGunfire(shooter, now); // (ZombieShotApply already told the horde otherwise)
        return flags;
    }

    /// <summary>Should mass hit <paramref name="b"/> come before <paramref name="a"/> (cell ascending, slot descending)?</summary>
    private bool MassShotAfter(int b, int a) =>
        _massShotCell[b] < _massShotCell[a] || (_massShotCell[b] == _massShotCell[a] && _massShotSlot[b] > _massShotSlot[a]);

    /// <summary>A penetrating round: on along the first mass hit's ray through up to <see cref="ZombiesRules.PierceTargets"/> more mass zombies (until a wall).</summary>
    private void CrowdMassPierce(float mainDamage)
    {
        var (o, d, dist) = _massShotRay;
        var end = MathF.Min(dist + ZRules.PierceRange, World.Query.Raycast(o, d, dist + ZRules.PierceRange, QueryFilter.Shots));
        var after = dist + 1e-3f;
        var dmg = MathF.Max(1, MathF.Round(mainDamage * ZRules.PierceFraction));
        var lo = Crowd.Frame.ToLocal(o);
        var ld = Crowd.Frame.DirToLocal(d);
        for (var p = 0; p < ZRules.PierceTargets; p++)
        {
            var reach = end;
            if (!Crowd.MassRayHit(lo, ld, ref reach, after, out var cell, out var slot, out _))
                break;
            Fx(ZFxKind.Pierce, o + d * reach, Sfx.FleshHit3D);
            CrowdMassShotAdd(cell, slot, dmg, false, default);
            after = reach + 1e-3f;
        }
    }

    /// <summary>
    /// Server: a blast in the crowd: every crowd zombie in the radius, particle or mass, takes the blast's damage falling
    /// off with distance (as individuals do): points for each hit and kill credit for each dead one, like individuals;
    /// at most <see cref="CrowdBlastDrops"/> drop and power-up rolls for the blast.
    /// </summary>
    internal void CrowdBlast(Player owner, Vector3 center, float radius, float maxDamage, double now)
    {
        if (!CrowdOn || Crowd.Total == 0)
            return;
        center = Crowd.Frame.ToLocal(center); // (a round world: the window's frame)
        if (MathF.Abs(center.Y - Crowd.GroundAt(center.X, center.Z)) > radius + HordeCrowd.BodyHeight)
            return;
        var drops = 0;
        if (Crowd.Count > 0)
        {
            var n = Crowd.Within(center, radius, _crowdHits);
            Array.Sort(_crowdHits, 0, n);
            for (var k = n - 1; k >= 0; k--)
            {
                var i = _crowdHits[k];
                if (i >= Crowd.Count)
                    continue;
                var to = new Vector3(Crowd.X[i], Crowd.GroundAt(Crowd.X[i], Crowd.Z[i]) + 1.1f, Crowd.Z[i]) - center;
                var dist = to.Length();
                if (dist > radius)
                    continue;
                var dmg = maxDamage * MathF.Pow(1f - dist / radius, 1.4f);
                if (CrowdDamage(owner, i, dmg, head: false, explosive: true, drops: drops < CrowdBlastDrops, now))
                {
                    CrowdBlastKills++;
                    drops++;
                }
            }
        }
        if (Crowd.MassTotal == 0)
            return;
        // The mass: each of its zombies in the radius (at its spot: HordeCrowd.MassHits.cs), highest slot first in each cell.
        Crowd.MassCellsNear(center, radius, out var c0, out var c1, out var r0, out var r1);
        var cols = Crowd.MassCols;
        for (var r = r0; r <= r1; r++)
            for (var c = c0; c <= c1; c++)
            {
                var cell = r * cols + c;
                for (var slot = Crowd.MassCount[cell] - 1; slot >= 0; slot--)
                {
                    var feet = Crowd.MassFeet(cell, slot);
                    var dist = (feet + new Vector3(0, 1.1f, 0) - center).Length();
                    if (dist > radius)
                        continue;
                    var dmg = maxDamage * MathF.Pow(1f - dist / radius, 1.4f);
                    if (CrowdMassDamage(owner, cell, slot, dmg, head: false, explosive: true, drops: drops < CrowdBlastDrops, now)) // (its drop at the world spot: CrowdMassDamage)
                    {
                        drops++;
                        CrowdBlastKills++;
                        CrowdMassKills++;
                    }
                }
            }
    }

    /// <summary>
    /// Server: damage on crowd zombie <paramref name="i"/>: points for the hit, or for the kill exactly as an individual
    /// (DamageZombie's kill: kills, headshots, kill points, drops and power-ups when <paramref name="drops"/>);
    /// a dead one leaves the crowd. Returns true if it killed.
    /// </summary>
    private bool CrowdDamage(Player attacker, int i, float amount, bool head, bool explosive, bool drops, double now)
    {
        amount = MathF.Round(amount); // (whole points of damage, as DamageZombie takes them)
        if (amount <= 0 || !DamageEnabled)
            return false;
        if (now < ZInstaKillUntil)
            amount = MathF.Max(amount, Crowd.HP[i]);
        Crowd.HP[i] -= amount;
        CrowdHitsBy[attacker.Id]++;
        attacker.LastCombatTime = now;
        if (Crowd.HP[i] > 0)
        {
            EarnPoints(attacker, ZRules.HitPoints, now);
            return false;
        }
        var at = Crowd.Frame.ToWorld(new Vector3(Crowd.X[i], Crowd.GroundAt(Crowd.X[i], Crowd.Z[i]), Crowd.Z[i]));
        var type = Crowd.Kinds.Type[Crowd.Kind[i]];
        Crowd.RemoveAt(i);
        CrowdKillCredit(attacker, at, head, explosive, drops, now, type);
        return true;
    }

    /// <summary>
    /// Server: damage on mass zombie <paramref name="slot"/> of cell <paramref name="cell"/> (HordeCrowd.MassHits.cs),
    /// exactly as on an individual (DamageZombie): the damage rounded, Insta-Kill, points for the hit, or the kill's
    /// credit; a wounded survivor keeps its health. Returns true if it killed.
    /// </summary>
    private bool CrowdMassDamage(Player attacker, int cell, int slot, float amount, bool head, bool explosive, bool drops, double now)
    {
        amount = MathF.Round(amount); // (whole points of damage, as DamageZombie takes them)
        if (amount <= 0 || !DamageEnabled || slot >= Crowd.MassCount[cell])
            return false;
        var hp = Crowd.MassHealth(cell, slot);
        if (now < ZInstaKillUntil)
            amount = MathF.Max(amount, hp);
        hp -= amount;
        CrowdHitsBy[attacker.Id]++;
        attacker.LastCombatTime = now;
        if (hp > 0)
        {
            Crowd.SetMassHealth(cell, slot, hp);
            EarnPoints(attacker, ZRules.HitPoints, now);
            return false;
        }
        var at = Crowd.Frame.ToWorld(Crowd.MassFeet(cell, slot));
        var kind = Crowd.KillMass(cell, slot);
        CrowdKillCredit(attacker, at, head, explosive, drops, now, kind > 0 ? Crowd.Kinds.Type[kind] : 0);
        return true;
    }

    /// <summary>
    /// Can a zombie of <paramref name="type"/> go to sleep in the crowd? Its type is one the crowd carries or has room
    /// for (<see cref="CrowdKinds.Max"/>), and not a boss.
    /// </summary>
    private bool CrowdCarries(int type)
    {
        if (type <= 0)
            return true;
        if (ZRules.TypeAt(type).BossEvery > 0)
            return false;
        return Crowd.Kinds.Find(type) >= 0 || Crowd.Kinds.N < CrowdKinds.Max || Crowd.Total == 0;
    }

    /// <summary>Server: crowd and mass zombies hit, by the player credited (since the start; --zrange-host's log).</summary>
    public readonly int[] CrowdHitsBy = new int[256];

    /// <summary>Server: individual zombies hit, by the player credited (since the start; --zrange-host's log).</summary>
    public readonly int[] ZHitsBy = new int[256];

    /// <summary>Mass zombies killed by blasts (log, self-test).</summary>
    public int CrowdMassKills;

    /// <summary>
    /// Server: one crowd or mass zombie killed by <paramref name="attacker"/> at <paramref name="at"/>, credited exactly
    /// as an individual's kill (DamageZombie): the count, kills, headshots, kill points (its type's,
    /// <paramref name="type"/>), and the drop and power-up rolls when <paramref name="drops"/>.
    /// </summary>
    private void CrowdKillCredit(Player attacker, Vector3 at, bool head, bool explosive, bool drops, double now, int type = 0)
    {
        CrowdNoteKill();
        var zp = ZP(attacker);
        zp.Kills++;
        if (head)
            zp.Headshots++;
        attacker.Kills++;
        var killPoints = head ? ZRules.HeadshotKillPoints + (int)PerkSum(zp, static d => d.HeadshotPoints) : ZRules.KillPoints;
        EarnPoints(attacker, (int)MathF.Round(killPoints * ZRules.TypeAt(type).PointsMult), now);
        if (drops)
        {
            CrowdDropRolls++;
            RollDrop(at, ZRound, now, PerkMult(zp, static d => d.PartDrops));
            RollPowerUp(at, now, zp);
        }
    }
}
