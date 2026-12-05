using System.Numerics;

namespace CallOfSlop;

public sealed partial class Zombie
{
    /// <summary>The Sandbox: one of the map's wild zombies (GameSandboxWilds.cs), which goes when nobody is near.</summary>
    public bool SbWild;
}

/// <summary>
/// The Sandbox's wild zombies (Karl, 2026-11-30: "populated with zombies", on Tangle's jungle): a map whose "sandbox"
/// section has a "wilds" object (<see cref="SandboxWilds"/>) raises zombies out of the ground round each person, Survival
/// and Creative alike. Up to its count round each person, one each "every" seconds while there are fewer (twice as fast
/// under half), between "near" and "far" metres away and not straight ahead of them; a wild zombie more than "gone" from
/// every person goes. They are ordinary zombies of the Sandbox's horde (the Zombies AI on the stand-in map, the clients'
/// zombie stream, the host's zombie cap), nobody's, and on a planetoid steer on CurvedFlow's fields. On a planetoid with
/// biome rows (Sean, 2026-12-02) the count, cadence, cast, runners and danger come from the biomes where the person stands
/// and where each rises, quiet ground raises nothing, and a row's surge raises many on noise or at night (WildsGround.cs,
/// docs/sandbox/WILDS.md). Server only; the tick allocates nothing of its own.
/// </summary>
public sealed partial class Game
{
    private readonly double[] _wildNext = new double[256];
    private double _wildSweep;
    private readonly float[] _wildShares = new float[PlanetBiomes.MaxBiomes];
    private readonly Player?[] _wildSurgeFor = new Player?[256];
    private readonly double[] _wildSurgeUntil = new double[256], _wildNoiseAt = Enumerable.Repeat(double.NegativeInfinity, 256).ToArray();
    private int _wildRowAt = -1;
    private bool _wildMoved; // (the last WildSpot moved its try out of held ground)

    /// <summary>Wild zombies raised and sent away in this match (the check, logs).</summary>
    public int WildRaised, WildGone;

    /// <summary>Raised by type id, by planetoid biome (index + 1; 0: ground in no biome or a flat map), and spawn tries refused as quiet by reason (WildQuiet).</summary>
    public readonly int[] WildByType = new int[ZombieTypeDef.MaxTypes], WildByBiome = new int[PlanetBiomes.MaxBiomes + 1], WildQuietCount = new int[WildsGround.QuietReasons];

    /// <summary>Is a player someone the wilds come for: a person standing (not a spawned bot).</summary>
    private bool WildPrey(Player p) => p.Bot == null && !p.SbSpawned && ZPrey(p);

    /// <summary>Server, each Sandbox tick (after the queued spawns): raise and send away the map's wild zombies.</summary>
    internal void SandboxWildsTick(double now)
    {
        if (World.Map.Sandbox?.Wilds is not { Zombies: > 0 } w || SandboxZMap is not { } zm)
            return;
        SandboxNestsTick(w, now); // (the nests: their scatter, structures, matriarchs and crowds, GameSandboxNests.cs)
        SandboxHeldTick(w, now); // (held ground round bases: GameSandboxHeld.cs)
        // Away: a wild one far from every person goes (once a second).
        if (now >= _wildSweep)
        {
            _wildSweep = now + 1.0;
            for (var i = Horde.Count - 1; i >= 0; i--)
            {
                var z = Horde[i];
                if (z.SbGone > 0)
                    z.SbGone = MathF.Max(0f, z.SbGone - 0.8f); // (a zombie risen past held ground: its leave shrinks 0.8 m a second, under a walker's 1.3, so one stuck out there still goes)
                if (!z.SbWild || WildNear(z.Position, MathF.Max(w.Gone, z.SbGone)))
                    continue;
                if (z.State != ZState.Dead && _zAlive > 0)
                    _zAlive--;
                Horde.RemoveAt(i);
                _zById.Remove(z.Id);
                FreeZombieSlot(z);
                WildGone++;
            }
        }
        // Up: round each person with fewer than their count within "gone", one at a time. On a planetoid with biome rows
        // the count and cadence blend the rows of the biomes where they stand (Tangle wilds, Sean 2026-12-02).
        var pl = World.Map.Planetoid;
        foreach (var p in Players.Values)
        {
            if (!WildPrey(p) || now < _wildNext[p.Id])
                continue;
            float want = w.Zombies, every = w.Every;
            WildBiome? here = null;
            if (pl != null && w.Biomes.Count > 0)
                here = WildHere(w, pl, p.Position, out want, out every);
            // A surge (Sean 2026-12-02: "large quantities when the situation demands it"): the row where they stand names a
            // bigger count for a while on a trigger. Past the individual cap the rest is the crowd tier's (thread G's hook).
            var surging = false;
            if (!ReferenceEquals(_wildSurgeFor[p.Id], p))
            {
                _wildSurgeFor[p.Id] = p; // (a new person on this id: no surge carried over from the last)
                _wildSurgeUntil[p.Id] = 0;
                _wildNoiseAt[p.Id] = double.NegativeInfinity;
            }
            if (here?.Surge is { } sg)
            {
                if (WildSurgeTrigger(p, sg, now))
                    _wildSurgeUntil[p.Id] = Math.Max(_wildSurgeUntil[p.Id], now + sg.Seconds);
                if (now < _wildSurgeUntil[p.Id])
                {
                    surging = true;
                    want = MathF.Max(want, sg.Zombies);
                    every *= 0.25f;
                }
            }
            var count = (int)MathF.Round(want);
            var near = 0;
            var alive = 0;
            var g2 = w.Gone * w.Gone;
            for (var i = 0; i < Horde.Count; i++)
            {
                var z = Horde[i];
                if (z.State == ZState.Dead)
                    continue;
                alive++;
                if (z.SbWild && Vector3.DistanceSquared(z.Position, p.Position) < MathF.Max(g2, z.SbGone * z.SbGone))
                    near++;
            }
            if (near >= count)
            {
                _wildNext[p.Id] = now + every;
                continue;
            }
            _wildNext[p.Id] = now + (near < count / 2 ? every * 0.5 : every);
            var cap = Math.Min(CrowdIndividualCap, SandboxZombieCap);
            if (surging && near + (cap - alive) < count)
                WildSurgeOverflow(p, w, count - near - Math.Max(cap - alive, 0), now);
            if (alive >= cap)
                continue;
            if (!WildSpot(p, w, surging ? 0 : want, out var feet, out var row))
                continue;
            var type = WildType(row);
            var t = ZRules.TypeAt(type);
            var pack = Math.Min(t.Pack, count - near - 1);
            for (var k = 0; k <= Math.Max(pack, 0) && alive + k < Math.Min(CrowdIndividualCap, SandboxZombieCap); k++)
            {
                var at = feet;
                if (k > 0)
                {
                    // A pack rises together: its others a step or two round the first, on the ground.
                    GravityFrames.Frame(feet, out var r, out _, out var n);
                    var a = SbRand() * MathF.Tau;
                    var g = ConstructWorld.Ground(World.Query, feet + (r * MathF.Sin(a) + n * MathF.Cos(a)) * (1.5f + SbRand() * 2f));
                    if (!float.IsFinite(g.X + g.Y + g.Z) || World.Blocked(g + GravityFrames.UpAt(g) * 0.05f))
                        continue;
                    at = g + GravityFrames.UpAt(g) * 0.02f;
                }
                WildRise(zm, now, at, p, row, type, t);
            }
        }
    }

    /// <summary>Raises one wild zombie of <paramref name="type"/> at <paramref name="feet"/>, by its row's runners and danger.</summary>
    private void WildRise(ZombiesMap zm, double now, Vector3 feet, Player p, WildBiome row, int type, ZombieTypeDef t)
    {
        _zNow = now;
        HordeSetup(zm);
        var z0 = SpawnZombie(zm, 0, now, feet, type);
        z0.SbWild = true;
        z0.SbGone = _wildMoved ? Vector3.Distance(feet, p.Position) + 40f : 0f; // (risen past held ground: not sent away on its walk in)
        if (t.Gait < 0)
            z0.Speed = SbRand() < row.Runners ? ZSpeed.Run : ZSpeed.Walk; // (a type with its own gait keeps it: skitterers sprint)
        if (row.Danger != 1f)
        {
            z0.Health = z0.MaxHealth = Math.Max(1, (int)MathF.Round(z0.Health * row.Danger));
            InitLimbs(z0); // (limbs from the new health)
        }
        z0.Yaw = z0.RenderYaw = GravityFrames.YawOf(feet, p.Position - feet); // (rising, facing the one it came for)
        // An ambush (ZombiesAmbush.cs): a type with a lurk, or a crop's crawler, lies in wait near the spot instead of rising.
        var lurk = WildLurkFor(row, t, type);
        var lurkAt = feet;
        if (lurk != ZombieLurk.None && WildLurkPlace(lurk, ref lurkAt, out var lurkYaw) && !HeldAt(lurkAt)) // (never a perch on held ground: GameSandboxHeld.cs)
            LurkStart(z0, lurk, lurkAt, lurkYaw, now);
        _zAlive++;
        _sbZombieSpawns++;
        WildRaised++;
        if (z0.Type < WildByType.Length)
            WildByType[z0.Type]++;
        if (_wildRowAt >= 0 && _wildRowAt < WildByBiome.Length)
            WildByBiome[_wildRowAt]++;
    }

    /// <summary>
    /// The count and cadence round a person standing at <paramref name="at"/>: the rows blended by the biomes' shares there.
    /// Returns the row with the most share there (its surge is the one that counts).
    /// </summary>
    private WildBiome WildHere(SandboxWilds w, Planetoid pl, Vector3 at, out float want, out float every)
    {
        WildDir(pl, at, out var x, out var y, out var z);
        var h = pl.HeightAt(x, y, z);
        var slope = WildsGround.Slope(pl, x, y, z, h);
        var sum = WildsGround.Shares(pl, x, y, z, h, slope, _wildShares);
        want = WildsGround.Count(w, _wildShares, sum) * WildNestScale(at);
        every = WildsGround.Every(w, _wildShares, sum);
        var best = -1;
        var most = 1 - MathF.Min(sum, 1); // (ground in no biome: the default row)
        for (var b = 0; b < w.RowOf.Length; b++)
            if (_wildShares[b] > most)
            {
                most = _wildShares[b];
                best = b;
            }
        return w.Row(best);
    }

    /// <summary>Is a surge's trigger on for <paramref name="p"/>: night where they stand, their own shots or blasts in the last few seconds, or a nest's alarm.</summary>
    private bool WildSurgeTrigger(Player p, WildSurge sg, double now)
    {
        if ((sg.On & WildSurge.Noise) != 0 && now - _wildNoiseAt[p.Id] < 3)
            return true;
        if ((sg.On & WildSurge.Night) != 0 && Space is { } sp && sp.Bubble.SunElevation(sp.Now, p.Position) < -6)
            return true;
        return (sg.On & WildSurge.Alarm) != 0 && WildAlarm(p);
    }

    /// <summary>Server: a person made a noise the wilds hear (a shot at a zombie, a blast): a surge with "noise" starts round them.</summary>
    internal void WildNoise(Player? p, double now)
    {
        if (p != null && p.Id < _wildNoiseAt.Length)
            _wildNoiseAt[p.Id] = now;
    }

    private static void WildDir(Planetoid pl, Vector3 at, out double x, out double y, out double z)
    {
        var d = at - pl.Center;
        double dx = d.X, dy = d.Y, dz = d.Z;
        var l = Math.Max(Math.Sqrt(dx * dx + dy * dy + dz * dz), 1e-6);
        x = dx / l;
        y = dy / l;
        z = dz / l;
    }

    /// <summary>A type from a row's cast, by weight (found against the game's zombie rules once; a key with no type rises as the walker; <paramref name="capped"/>: a type whose MaxAlive is out too).</summary>
    private int WildType(WildBiome row, bool capped = true)
    {
        if (!ReferenceEquals(row.CastRules, ZRules))
            WildCast(row);
        var r = SbRand() * (row.CastCum.Length > 0 ? row.CastCum[^1] : 0);
        for (var i = 0; i < row.CastCum.Length; i++)
            if (r < row.CastCum[i])
            {
                var k = row.CastTypes[i];
                var t = ZRules.TypeAt(k);
                return capped && t.MaxAlive > 0 && ZAliveOfType(k) >= t.MaxAlive ? 0 : k; // (a capped type, the juggernaut: the walker once its cap is out; a crowd's horde isn't capped: SandboxCrowdKind)
            }
        return 0;
    }

    /// <summary>A row's cast against the game's rules (once; its own method: the per-tick one makes no closure).</summary>
    private void WildCast(WildBiome row)
    {
        var n = row.CastKeys.Count;
        row.CastTypes = new int[n];
        row.CastCum = new float[n];
        var cum = 0f;
        for (var i = 0; i < n; i++)
        {
            var k = ZRules.TypeIndex(row.CastKeys[i]);
            if (k < 0 || k >= ZombieTypeDef.MaxTypes || !ZRules.Types[k].Enabled)
            {
                Console.WriteLine($"[wilds] {(row.Name == "" ? "the default row" : row.Name)}: no zombie type \"{row.CastKeys[i]}\" yet, the walker rises instead");
                k = 0;
            }
            else if (GravityFrames.Curved && !WildLeapsOnCurved && ZRules.Types[k].Special is "pounce" or "climb")
            {
                Console.WriteLine($"[wilds] {row.Name}: \"{row.CastKeys[i]}\" leaps or climbs in world +Y, wrong on a round world: the walker rises instead until that is fixed");
                k = 0;
            }
            row.CastTypes[i] = k;
            row.CastCum[i] = cum += row.CastWeights[i];
        }
        row.CastRules = ZRules;
    }

    /// <summary>
    /// Do pounces and free climbs work along a planetoid's local up? They do since the Tangle wilds' thread B (the leap's arc
    /// and the climb's wall height in the zombie's own frame, ZombieTypes.cs; `--zombie-planet-check`), so a cast's pouncers
    /// and climbers rise as themselves on a round world. False would raise walkers in their place.
    /// </summary>
    internal const bool WildLeapsOnCurved = true;

    // ---- Nests' hooks (thread E: wilds.nests): WildNestScale, WildCleared, WildAlarm and WildNestToward are in GameSandboxNests.cs. ----

    // ---- The crowd tier's hook (thread G: crowds on round worlds). ----

    /// <summary>
    /// A surge round <paramref name="p"/> wants <paramref name="more"/> zombies past the individual cap: the crowd tier
    /// masses them (docs/sandbox/WILDS.md, "Surges"). At most once a second a batch of up to <see cref="WildCrowdBatch"/>
    /// rises on the wild ring (a spot as an individual's, out of their face) as a crowd group of the biome there, its cast
    /// carried by the crowd (HordeCrowd.Kinds.cs), until the crowd holds what the surge wants; they promote to individuals
    /// as the cap frees. A surge's crowd stays when it ends: a horde is there until it is killed.
    /// </summary>
    private void WildSurgeOverflow(Player p, SandboxWilds w, int more, double now)
    {
        WildSurgeWanted = Math.Max(WildSurgeWanted, more);
        if (now < _wildCrowdAt[p.Id] || more <= 0)
            return;
        _wildCrowdAt[p.Id] = now + 1.0;
        var have = Crowd.Total;
        for (var i = 0; i < _sbJobs.Count; i++)
            if (_sbJobs[i].Row != null)
                have += _sbJobs[i].Left;
        var add = Math.Min(more - have, WildCrowdBatch);
        if (add <= 0 || !WildSpot(p, w, 0, out var feet, out var row) || !SandboxCrowdCovers(feet))
            return;
        _sbJobs.Add(new SbJob
        {
            Kind = SbSpawnKind.Zombies,
            Left = add,
            At = feet,
            Radius = MathF.Max(4f, MathF.Sqrt(add) * 0.6f),
            Owner = 255,
            Crowded = true,
            Row = row,
        });
        WildCrowdRaised += add;
    }

    /// <summary>Check (--crowd-world-check --mix): <paramref name="n"/> zombies of <paramref name="row"/>'s cast queued into the crowd at <paramref name="at"/>, as a surge's overflow is.</summary>
    internal void SelfTestQueueCrowdCast(Vector3 at, int n, WildBiome row) =>
        _sbJobs.Add(new SbJob { Kind = SbSpawnKind.Zombies, Left = n, At = at, Radius = MathF.Max(4f, MathF.Sqrt(n) * 0.45f), Owner = 255, Crowded = true, Row = row });

    /// <summary>The most a surge sends into the crowd at once.</summary>
    public const int WildCrowdBatch = 400;

    /// <summary>Wild zombies a surge queued into the crowd in this match (the check).</summary>
    public int WildCrowdRaised;

    private readonly double[] _wildCrowdAt = new double[256];

    /// <summary>The most zombies a surge wanted past the individual cap in this match (the check; thread G's measure).</summary>
    public int WildSurgeWanted;

    /// <summary>Is any person within <paramref name="r"/> of <paramref name="at"/>?</summary>
    private bool WildNear(Vector3 at, float r)
    {
        foreach (var p in Players.Values)
            if (WildPrey(p) && Vector3.DistanceSquared(p.Position, at) < r * r)
                return true;
        return false;
    }

    /// <summary>
    /// A spot to raise a wild zombie for <paramref name="p"/>: open ground between near and far, not within 50 degrees of
    /// where they look unless past 60 m, not in a trunk, a rock or a construct, and not far above or below them. A few tries.
    /// On a planetoid the spot is asked for its biome and its lie (WildsGround.cs): quiet ground raises nothing, a biome is
    /// picked by the shares there and its row's count against <paramref name="want"/> (the person's) is the chance it rises,
    /// so the jungle side of a savanna edge fills and the grass side stays thin. <paramref name="row"/> is the row it rose by.
    /// </summary>
    private bool WildSpot(Player p, SandboxWilds w, float want, out Vector3 feet, out WildBiome row)
    {
        feet = default;
        row = w.Default;
        _wildRowAt = 0;
        _wildMoved = false;
        GravityFrames.Frame(p.Position, out var right, out var up, out var north);
        var look = GravityFrames.FlatForward(p.Position, p.Yaw);
        var pl = World.Map.Planetoid;
        // Inside a live nest's territory they come from its side (within about 65 degrees of the bearing to it).
        var fromNest = WildNestToward(p, out var nest);
        var toNest = 0f;
        if (fromNest)
        {
            var v = nest - p.Position;
            toNest = MathF.Atan2(Vector3.Dot(v, right), Vector3.Dot(v, north));
        }
        for (var tries = 0; tries < 4; tries++)
        {
            var a = fromNest ? toNest + (SbRand() - 0.5f) * 2.3f : SbRand() * MathF.Tau;
            var dist = w.Near + SbRand() * (w.Far - w.Near);
            var dir = right * MathF.Sin(a) + north * MathF.Cos(a);
            if (Vector3.Dot(dir, look) > 0.64f && dist < 60f)
                continue; // (not in their face: they come from the sides, behind and far ahead)
            var guess = p.Position + dir * dist;
            // Held ground (GameSandboxHeld.cs): nothing rises round a base; the try walks on out past its edge instead.
            var moved = false;
            if (HeldAt(HeldGroundOf(pl, guess)))
            {
                WildQuietCount[(int)WildQuiet.Held]++;
                HeldMoved++;
                if (!HeldMoveOut(pl, ref guess, dir))
                    continue;
                moved = true;
            }
            // The rules first (the planetoid's own ground under the spot, read by direction): quiet ground costs no ray.
            if (WildCleared(guess))
            {
                WildQuietCount[(int)WildQuiet.Cleared]++;
                continue;
            }
            if (pl == null)
            {
                if (w.Safe.Count > 0 && WildsGround.InSafeFlat(w, guess))
                {
                    WildQuietCount[(int)WildQuiet.Safe]++;
                    continue;
                }
            }
            else if (!WildGround(w, pl, guess, want, ref row))
                continue;
            var at = ConstructWorld.Ground(World.Query, guess);
            if (!float.IsFinite(at.X + at.Y + at.Z))
                continue;
            var u = GravityFrames.UpAt(at);
            var rise = moved && pl != null ? Vector3.Distance(at, pl.Center) - Vector3.Distance(p.Position, pl.Center) : Vector3.Dot(at - p.Position, up); // (moved far out: by the world's own up)
            if (MathF.Abs(rise) > (moved ? 45f : 25f))
                continue; // (a cliff top or a gorge floor: it would never reach them)
            if (World.Blocked(at + u * 0.05f) || Constructs.Raycast(at + u * 3f, -u, 3.1f, out _))
                continue;
            if (HeldAt(at))
            {
                WildQuietCount[(int)WildQuiet.Held]++; // (the ground under the try lay on held ground after all: another try)
                continue;
            }
            if (moved && HeldSeen(w, at))
            {
                HeldSeenCount++; // (a person would see it rise: another try)
                continue;
            }
            feet = at + u * 0.02f;
            _wildMoved = moved;
            return true;
        }
        return false;
    }

    /// <summary>A planetoid spot's rules: quiet ground, the biome picked by share and its chance (false: nothing rises here).</summary>
    private bool WildGround(SandboxWilds w, Planetoid pl, Vector3 at, float want, ref WildBiome row)
    {
        WildDir(pl, at, out var x, out var y, out var z);
        var h = pl.HeightAt(x, y, z);
        var slope = WildsGround.Slope(pl, x, y, z, h);
        var q = WildsGround.Quiet(w, pl, x, y, z, h, slope);
        if (q == WildQuiet.Mask && WildNestScale(at) > 1)
            q = WildQuiet.None; // (a live nest's territory: the noise mask's quiet stretches don't hold there)
        if (q != WildQuiet.None)
        {
            WildQuietCount[(int)q]++;
            return false;
        }
        if (w.Biomes.Count == 0)
            return true; // (no rows: every spot as the section says)
        var sum = WildsGround.Shares(pl, x, y, z, h, slope, _wildShares);
        var b = WildsGround.Pick(_wildShares, w.RowOf.Length, sum, SbRand());
        var r = w.Row(b);
        if (r.Zombies <= 0)
        {
            WildQuietCount[(int)WildQuiet.Biome]++;
            return false;
        }
        if (SbRand() * MathF.Max(want, 1f) > r.Zombies * WildNestScale(at))
        {
            WildQuietCount[(int)WildQuiet.Thin]++;
            return false;
        }
        row = r;
        _wildRowAt = b + 1;
        return true;
    }

    /// <summary>Every new match: the wilds' clocks start again.</summary>
    private void ResetSandboxWilds()
    {
        Array.Clear(_wildNext);
        Array.Clear(_wildCrowdAt);
        WildCrowdRaised = 0;
        _wildSweep = 0;
        WildRaised = WildGone = 0;
        Array.Clear(WildByType);
        Array.Clear(WildByBiome);
        Array.Clear(WildQuietCount);
        Array.Clear(_wildSurgeUntil);
        Array.Clear(_wildSurgeFor);
        Array.Fill(_wildNoiseAt, double.NegativeInfinity);
        WildSurgeWanted = 0;
        ResetAmbush(); // (ZombiesAmbush.cs)
        ZFlow.Clear();
        ResetNests(); // (GameSandboxNests.cs)
        ResetSandboxHeld(); // (GameSandboxHeld.cs)
    }
}
