using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

public sealed partial class Zombie
{
    /// <summary>The Sandbox: a nest's matriarch (its site's id plus one; 0: none), watched by its nest (GameSandboxNests.cs), never sent away or demoted.</summary>
    public int SbNest;
}

/// <summary>
/// The wilds' nests (thread E of the Tangle wilds, Sean 2026-12-02; docs/sandbox/WILDS.md "Nests"): the sources of a map's hordes,
/// by biome. A map's <see cref="WildNests"/> scatters sites over the planetoid by a seed (<see cref="WildNestSites"/>, laid on a
/// worker at the first tick), so only what changed is saved (the NEST section: destroyed for good, or hurt). Round each live nest a
/// territory: the count round a person inside starts at the kind's base and climbs to its scale over its climb time, risings come
/// from the nest's side, the noise mask's quiet doesn't hold there, and the crowd tier masses the kind's horde behind the
/// individuals, refilled as they die (kills change nothing) until the nest is destroyed. Most nests are a structure (a nest part,
/// Constructs/Parts/Nests) stood on the site while a person is within show and taken away past hide, its health kept: every
/// weapon that hurts a construct hurts it, and at no health (or taken apart) the nest is cleared. A few are a matriarch instead
/// (the juggernaut retuned): killing it clears the nest. A cleared nest's territory is quiet for good. Hurting a nest, or
/// standing at its door, raises its alarm: its climb is full and a row's "alarm" surge fires. Server only (clients see the
/// structure as any construct, the matriarch as any zombie); once a second over the sites, nothing allocated a tick.
/// </summary>
public sealed partial class Game
{
    private sealed class NestLive
    {
        public Vector3 At; // the ground under the site (world), once a person has come within a few km
        public bool AtSet, Cleared;
        public float Health = -1; // the structure's part health, or the matriarch's (-1: whole, never hurt)
        public float Heat; // 0 to 1: how far the territory's count has climbed
        public double AlarmUntil, FeedAt, SpawnAt;
        public Construct? Body;
        public ushort Queen;
        public bool BlockedSaid; // (the "something stands on its site" line, once)
        public bool AlarmSaid; // (the "roused" notice, once an alarm: thread F)
        public readonly ulong[] Told = new ulong[(MaxPlayers + 63) / 64]; // (people told it is near, until they go past hide: thread F)
    }

    private List<NestSite>? _nestSites;
    private Task<List<NestSite>>? _nestLaying;
    private Map? _nestMapLaid;
    private NestLive[] _nestLive = [];
    private readonly Dictionary<int, (bool Cleared, float Health)> _nestSaved = new();
    private readonly List<int> _nestNear = new(64);
    private readonly Vector3[] _nestPrey = new Vector3[MaxPlayers];
    private readonly byte[] _nestPreyId = new byte[MaxPlayers];
    private double _nestSweep;
    private readonly bool[] _nestKindMissing = new bool[32];

    /// <summary>The nests laid on this map (null until laid), nests cleared and zombies the nests sent into the crowd in this match (the check).</summary>
    public IReadOnlyList<NestSite>? NestSites => _nestSites;

    public int NestsCleared, NestCrowdFed, NestBodiesMade, NestLootDropped, NestsTold;
    public double NestLayMs, NestSweepWorstMs, NestSweepJitMs, NestStandLastMs;

    /// <summary>Server, each Sandbox tick before the wilds' risings: lay the sites (once), then once a second stand, take away and watch the nests.</summary>
    private void SandboxNestsTick(SandboxWilds w, double now)
    {
        if (w.Nests is not { } n || World.Map.Planetoid is not { } pl)
            return;
        _nestNow = now;
        if (_nestSites == null || !ReferenceEquals(_nestMapLaid, World.Map))
        {
            NestsLay(w, pl);
            return;
        }
        if (now < _nestSweep)
            return;
        _nestSweep = now + 1.0;
        var j0 = System.Runtime.JitInfo.GetCompilationTime(true);
        var t0 = Stopwatch.GetTimestamp();
        NestsSweep(w, n, pl, now);
        var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        var jit = (System.Runtime.JitInfo.GetCompilationTime(true) - j0).TotalMilliseconds;
        NestSweepWorstMs = Math.Max(NestSweepWorstMs, ms - jit); // (the check's measure: less the JIT, which a first call pays once)
        NestSweepJitMs += jit;
    }

    /// <summary>The scatter, on a worker (about 800 candidates, each a height, a slope and the biome shares); taken when done.</summary>
    private void NestsLay(SandboxWilds w, Planetoid pl)
    {
        if (!ReferenceEquals(_nestMapLaid, World.Map))
        {
            _nestSites = null;
            _nestLaying = null;
            _nestLive = [];
            _nestMapLaid = World.Map;
        }
        if (_nestLaying == null)
        {
            var clock = Stopwatch.StartNew();
            _nestLaying = Task.Run(() =>
            {
                var s = WildNestSites.Lay(w, pl);
                NestLayMs = clock.Elapsed.TotalMilliseconds;
                return s;
            });
            return;
        }
        if (!_nestLaying.IsCompleted)
            return;
        List<NestSite> sites;
        try
        {
            sites = _nestLaying.Result;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[nests] the scatter failed ({ex.GetBaseException().Message}): no nests on this map");
            sites = [];
        }
        _nestSites = sites;
        _nestLive = new NestLive[sites.Count];
        var cleared = 0;
        for (var i = 0; i < sites.Count; i++)
        {
            var l = _nestLive[i] = new NestLive();
            if (_nestSaved.TryGetValue(sites[i].Id, out var saved))
            {
                l.Cleared = saved.Cleared;
                l.Health = saved.Health;
                cleared += saved.Cleared ? 1 : 0;
            }
        }
        var kinds = string.Join(", ", w.Nests!.Kinds.Select((k, ki) => $"{k.Key} {sites.Count(s => s.Kind == ki && !s.Matriarch)}"));
        Console.WriteLine($"[nests] {World.Map.Name}: {sites.Count} nests ({kinds}, matriarchs {sites.Count(s => s.Matriarch)}), {cleared} cleared before, laid in {NestLayMs:F0} ms");
    }

    private void NestsSweep(SandboxWilds w, WildNests n, Planetoid pl, double now)
    {
        var sites = _nestSites!;
        var prey = 0;
        foreach (var p in Players.Values)
            if (WildPrey(p) && prey < _nestPrey.Length)
            {
                _nestPrey[prey] = Vector3.Normalize(p.Position - pl.Center);
                _nestPreyId[prey++] = p.Id;
            }
        _nestNear.Clear();
        var far = n.Hide + 400; // (the ground under a site is found within this)
        var cosFar = MathF.Cos(MathF.Min(far / (float)pl.Radius, MathF.PI));
        for (var i = 0; i < sites.Count; i++)
        {
            var s = sites[i];
            var l = _nestLive[i];
            var best = -1f;
            var who = -1;
            for (var k = 0; k < prey; k++)
            {
                var c = Vector3.Dot(_nestPrey[k], s.Dir);
                if (c > best)
                {
                    best = c;
                    who = k;
                }
            }
            if (best < cosFar && l.Body == null && l.Queen == 0)
            {
                if (l.Heat > 0)
                    l.Heat = MathF.Max(0, l.Heat - 0.5f / n.Kinds[s.Kind].Climb);
                Array.Clear(l.Told); // (everyone past hide: told again when they come back)
                continue; // (nobody within a few km: nothing to do; its climb cools)
            }
            var d = who < 0 ? float.MaxValue : MathF.Acos(Math.Clamp(best, -1f, 1f)) * (float)pl.Radius;
            if (!l.AtSet)
            {
                l.At = pl.Center + s.Dir * s.Ground; // (found on the worker with the scatter)
                l.AtSet = true;
            }
            NestWatch(w, n, i, s, l, d, now);
            NestTell(n, s, l, prey, pl, now);
            if (l.Cleared)
            {
                if (d < n.Territory + w.Far + 60)
                    _nestNear.Add(i); // (its quiet ground)
                continue;
            }
            var kind = n.Kinds[s.Kind];
            var inside = d < n.Territory;
            l.Heat = inside ? MathF.Min(1, l.Heat + 1 / kind.Climb) : MathF.Max(0, l.Heat - 0.5f / kind.Climb);
            if (d < 40)
                l.AlarmUntil = Math.Max(l.AlarmUntil, now + kind.Alarm); // (a person at its door)
            if (d < n.Territory + w.Far + 60)
                _nestNear.Add(i);
            if (inside && who >= 0 && (l.Heat >= 0.25f || now < l.AlarmUntil) && now >= l.FeedAt
                && Players.TryGetValue(_nestPreyId[who], out var target))
                NestFeed(w, s, l, kind, target, d, now);
        }
    }

    /// <summary>A nest's structure or matriarch: stood when a person is within show, taken away past hide (its health kept), cleared when destroyed.</summary>
    private void NestWatch(SandboxWilds w, WildNests n, int i, in NestSite s, NestLive l, float d, double now)
    {
        var kind = n.Kinds[s.Kind];
        if (s.Matriarch)
        {
            if (l.Queen != 0)
            {
                if (!_zById.TryGetValue(l.Queen, out var q) || q.SbNest != s.Id + 1)
                {
                    l.Queen = 0; // (gone without dying, as a host's Clear all takes her: she rises again, her health kept; a death is NestQueenDied's)
                    l.SpawnAt = now + 10;
                    return;
                }
                if (q.State == ZState.Dead)
                {
                    l.Queen = 0;
                    if (!l.Cleared)
                        NestCleared(n, s, l, "its matriarch was killed");
                    return;
                }
                if (q.Health < l.Health - 0.5f)
                    l.AlarmUntil = now + kind.Alarm;
                l.Health = q.Health;
                if (d > n.Hide)
                {
                    NestQueenAway(q);
                    l.Queen = 0;
                }
            }
            else if (!l.Cleared && d < n.Show && now >= l.SpawnAt)
            {
                if (World.Map.Planetoid is { } qpl)
                    l.At = NestGround(qpl, s);
                NestQueenRise(n, s, l, now);
            }
            return;
        }
        if (l.Body is { } c)
        {
            if (!ReferenceEquals(Constructs.Get(c.Id), c) || c.PartCount == 0)
            {
                l.Body = null; // (taken apart, or swept away as a wreck)
                if (!l.Cleared)
                    NestCleared(n, s, l, "its structure was taken apart");
                return;
            }
            ref var part = ref c.Parts[0];
            if (!l.Cleared)
            {
                if (part.Broken || part.Health <= 0)
                {
                    l.Health = 0;
                    NestCleared(n, s, l, "its structure was destroyed");
                }
                else
                {
                    if (part.Health < l.Health - 0.5f)
                        l.AlarmUntil = now + kind.Alarm;
                    l.Health = part.Health;
                }
            }
            if (d > n.Hide)
            {
                Constructs.Remove(c); // (far from everyone: taken away, its health kept; a cleared one's husk goes for good)
                l.Body = null;
            }
            else if (!l.Cleared && World.Map.Planetoid is { } dpl && dpl.EditsIfMade is { Any: true } && NestGroundMoved(dpl, s, l))
            {
                Constructs.Remove(c); // (dug out from under it, or buried: stood again on the ground as it is, its health kept)
                l.Body = null;
                l.SpawnAt = now;
            }
            return;
        }
        if (l.Cleared || d >= n.Show || now < l.SpawnAt)
            return;
        l.SpawnAt = now + 10; // (a failed stand tries again in 10 s)
        if (ConstructParts.Find(kind.Part) is not { } def)
        {
            if (!_nestKindMissing[s.Kind])
                Console.WriteLine($"[nests] REFUSED: kind \"{kind.Key}\" names part \"{kind.Part}\", which isn't loaded: its nests stand no structure");
            _nestKindMissing[s.Kind] = true;
            return;
        }
        if (World.Map.Planetoid is { } gpl)
            l.At = NestGround(gpl, s); // (dug or filled since the scatter: stood on the ground as it is now)
        if (NestSiteTaken(l.At) is { } there)
        {
            if (!l.BlockedSaid)
                Console.WriteLine($"[nests] nest {s.Id} ({kind.Key}): body {there.Id} stands on its site, so it stands no structure while that is there");
            l.BlockedSaid = true;
            return;
        }
        var t0 = Stopwatch.GetTimestamp();
        var yaw = (float)(WildNestSites.Hash(n.Seed, s.Id, 5) * MathF.Tau);
        var body = ConstructBuild.PlaceNew(Constructs, def, l.At, yaw);
        if (body == null)
        {
            Console.WriteLine($"[nests] nest {s.Id} ({kind.Key}): no room for a body (the world is full)");
            return;
        }
        body.Pos -= s.Dir * 0.5f; // (sunk a little: its lumps go on under uneven ground)
        body.PrevPos = body.NetPos = body.NetFromPos = body.Pos;
        body.NetHistReset();
        body.Anchored = body.Pinned = true;
        body.WildNest = true;
        if (l.Health >= 0 && l.Health < body.Parts[0].Health)
        {
            body.Parts[0].Health = l.Health;
            Constructs.HealthDirty.Add((body.Id, 0));
        }
        else
            l.Health = body.Parts[0].Health;
        body.Rebuild();
        l.Body = body;
        NestBodiesMade++;
        NestStandLastMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
    }

    /// <summary>The matriarch rises on her nest's site, her health as she was left.</summary>
    private void NestQueenRise(WildNests n, in NestSite s, NestLive l, double now)
    {
        if (SandboxZMap is not { } zm)
            return;
        l.SpawnAt = now + 10;
        var type = Math.Max(0, ZRules.TypeIndex(n.MatriarchType));
        _zNow = now;
        HordeSetup(zm);
        var z = SpawnZombie(zm, 0, now, l.At + s.Dir * 0.05f, type);
        z.SbNest = s.Id + 1;
        z.Health = z.MaxHealth = Math.Max(1, (int)MathF.Round(z.Health * n.MatriarchDanger));
        if (l.Health > 0 && l.Health < z.Health)
            z.Health = (int)MathF.Ceiling(l.Health);
        InitLimbs(z);
        l.Health = z.Health;
        _zAlive++;
        l.Queen = z.Id;
    }

    /// <summary>The matriarch goes while nobody is near (her health kept on the nest).</summary>
    private void NestQueenAway(Zombie z)
    {
        var i = Horde.IndexOf(z);
        if (i < 0)
            return;
        if (z.State != ZState.Dead && _zAlive > 0)
            _zAlive--;
        Horde.RemoveAt(i);
        _zById.Remove(z.Id);
        FreeZombieSlot(z);
    }

    /// <summary>How far round a site a structure needs clear ground (the biggest nest part is about 9 m across, the burrow's mound 10).</summary>
    private const float NestRoom = 12;

    /// <summary>A body (a base, a parked vehicle, a wreck) on a nest's site: a nest is never stood inside one (anchored and pinned, it would throw it out). Rare: only when a structure is about to stand.</summary>
    private Construct? NestSiteTaken(Vector3 at)
    {
        foreach (var c in Constructs.Bodies)
            if (!c.WildNest && c.PartCount > 0 && Vector3.Distance(c.WorldCom, at) < c.Radius + NestRoom)
                return c;
        return null;
    }

    /// <summary>A dead matriarch leaves the horde (ZombieAI's sweep of the dead): her nest is cleared, even if the once-a-second sweep never saw her dead.</summary>
    private void NestQueenDied(Zombie z)
    {
        if (_nestSites is not { } sites || World.Map.Sandbox?.Wilds?.Nests is not { } n)
            return;
        for (var i = 0; i < _nestLive.Length && i < sites.Count; i++)
            if (_nestLive[i] is { } l && l.Queen == z.Id && sites[i].Id + 1 == z.SbNest)
            {
                l.Queen = 0;
                if (!l.Cleared)
                    NestCleared(n, sites[i], l, "its matriarch was killed");
                return;
            }
    }

    private void NestCleared(WildNests n, in NestSite s, NestLive l, string how)
    {
        l.Cleared = true;
        l.Heat = 0;
        NestsCleared++;
        var name = s.Matriarch ? "a matriarch's nest" : $"the {n.Kinds[s.Kind].Part.Replace(" Nest", "").ToLowerInvariant()}";
        Console.WriteLine($"[nests] nest {s.Id} ({(s.Matriarch ? "matriarch" : n.Kinds[s.Kind].Key)}) cleared: {how}");
        NestLoot(s, l);
        foreach (var p in Players.Values)
            if (WildPrey(p) && Vector3.DistanceSquared(p.Position, l.At) < n.Hide * n.Hide)
                SandboxHands.Notices.Add((p.Id, $"Nest destroyed: the ground round {name} is quiet for good"));
    }

    /// <summary>
    /// The mass behind the individuals: the crowd tier is topped up towards the kind's horde (times the climb; all of it in an
    /// alarm), a batch at a time, on the ground between the person and the nest (220 m from them at most, so the crowd's window
    /// holds it). Endless: refilled as they die, until the nest is destroyed.
    /// </summary>
    private void NestFeed(SandboxWilds w, in NestSite s, NestLive l, WildNestKind kind, Player p, float d, double now)
    {
        l.FeedAt = now + 3;
        var want = (int)(kind.Horde * (now < l.AlarmUntil ? 1f : l.Heat));
        var have = Crowd.Total;
        for (var i = 0; i < _sbJobs.Count; i++)
            if (_sbJobs[i].Row != null)
                have += _sbJobs[i].Left;
        var add = Math.Min(want - have, WildCrowdBatch / 2);
        if (add <= 0 || World.Map.Planetoid is not { } pl)
            return;
        var from = Vector3.Normalize(p.Position - pl.Center);
        var t = MathF.Min(1f, 220f / MathF.Max(d, 1f)) * (0.85f + 0.15f * SbRand());
        var dir = Vector3.Normalize(Vector3.Lerp(from, s.Dir, t));
        var feet = pl.Center + dir * (float)(pl.Radius + pl.HeightAt(dir.X, dir.Y, dir.Z)); // (one height: SurfaceRadius may make a whole ground tile there)
        if (!SandboxCrowdCovers(feet))
            return;
        _sbJobs.Add(new SbJob
        {
            Kind = SbSpawnKind.Zombies,
            Left = add,
            At = feet,
            Radius = MathF.Max(4f, MathF.Sqrt(add) * 0.6f),
            Owner = 255,
            Crowded = true,
            Row = w.Row(s.Biome),
        });
        NestCrowdFed += add;
    }

    // ---- The wilds' hooks (GameSandboxWilds.cs) ----

    /// <summary>A multiplier on the count at a spot: a live nest's territory, its kind's base climbing to its scale (all of it in an alarm). 1: none.</summary>
    private float WildNestScale(Vector3 at)
    {
        var most = 1f;
        if (World.Map.Sandbox?.Wilds?.Nests is not { } n)
            return most;
        var t2 = n.Territory * n.Territory;
        foreach (var i in _nestNear)
        {
            var l = _nestLive[i];
            if (l.Cleared || Vector3.DistanceSquared(at, l.At) > t2)
                continue;
            var k = n.Kinds[_nestSites![i].Kind];
            var heat = NestAlarmOn(l) ? 1f : l.Heat;
            most = MathF.Max(most, k.Base + heat * (k.Scale - k.Base));
        }
        return most;
    }

    private bool NestAlarmOn(NestLive l) => _nestNow < l.AlarmUntil;

    private double _nestNow;

    /// <summary>Is a spot quiet because the nest that owned it was destroyed (cleared for good, saved with the world)?</summary>
    private bool WildCleared(Vector3 at)
    {
        if (World.Map.Sandbox?.Wilds?.Nests is not { } n)
            return false;
        var t2 = n.Territory * n.Territory;
        foreach (var i in _nestNear)
            if (_nestLive[i].Cleared && Vector3.DistanceSquared(at, _nestLive[i].At) < t2)
                return true;
        return false;
    }

    /// <summary>Is a nest whose territory holds <paramref name="p"/> raising its alarm (a surge's "alarm" trigger)?</summary>
    private bool WildAlarm(Player p)
    {
        if (World.Map.Sandbox?.Wilds?.Nests is not { } n)
            return false;
        var t2 = n.Territory * n.Territory;
        foreach (var i in _nestNear)
            if (!_nestLive[i].Cleared && NestAlarmOn(_nestLive[i]) && Vector3.DistanceSquared(p.Position, _nestLive[i].At) < t2)
                return true;
        return false;
    }

    /// <summary>The ground of the nearest live nest whose territory holds <paramref name="p"/>: risings come from its side.</summary>
    private bool WildNestToward(Player p, out Vector3 at)
    {
        at = default;
        if (World.Map.Sandbox?.Wilds?.Nests is not { } n)
            return false;
        var best = n.Territory * n.Territory;
        var found = false;
        foreach (var i in _nestNear)
        {
            var l = _nestLive[i];
            var d2 = Vector3.DistanceSquared(p.Position, l.At);
            if (!l.Cleared && d2 < best)
            {
                best = d2;
                at = l.At;
                found = true;
            }
        }
        return found;
    }

    // ---- Saves (the NEST section) ----

    /// <summary>What a save keeps of the nests: each one cleared or hurt, by its site's id (null: nothing to keep).</summary>
    internal byte[]? NestsBytes()
    {
        var w = new SaveWriter(64);
        var n = 0;
        w.U8(1);
        var countAt = w.Length;
        w.I32(0);
        if (_nestSites is { } sites)
            for (var i = 0; i < sites.Count; i++)
            {
                var l = _nestLive[i];
                if (!l.Cleared && l.Health < 0)
                    continue;
                w.I32(sites[i].Id).U8((byte)(l.Cleared ? 1 : 0)).F32(l.Health);
                n++;
            }
        else
            foreach (var (id, (cleared, health)) in _nestSaved)
            {
                w.I32(id).U8((byte)(cleared ? 1 : 0)).F32(health);
                n++;
            }
        if (n == 0)
            return null;
        w.PatchI32(countAt, n);
        return w.Span.ToArray();
    }

    /// <summary>A save's nests, applied as the sites are laid.</summary>
    internal void NestsLoad(byte[] bytes)
    {
        _nestSaved.Clear();
        var r = new SaveReader(bytes);
        if (r.U8() != 1)
            return; // (a later format: read as no nests changed)
        var count = r.Count(9);
        for (var k = 0; k < count; k++)
        {
            var id = r.I32();
            var cleared = r.U8() != 0;
            var health = r.F32();
            _nestSaved[id] = (cleared, float.IsFinite(health) ? health : -1);
        }
        if (_nestSites is { } sites) // (laid already: the save's state over it)
            for (var i = 0; i < sites.Count; i++)
                if (_nestSaved.TryGetValue(sites[i].Id, out var s))
                    (_nestLive[i].Cleared, _nestLive[i].Health) = s;
    }

    /// <summary>Every new match or world: no nests stood, their scatter laid again for the map, nothing saved yet.</summary>
    private void ResetNests()
    {
        foreach (var l in _nestLive)
            if (l.Body is { } c && ReferenceEquals(Constructs.Get(c.Id), c))
                Constructs.Remove(c);
        _nestSaved.Clear();
        _nestNear.Clear();
        _nestSites = null;
        _nestLaying = null;
        _nestMapLaid = null;
        _nestLive = [];
        _nestSweep = 0;
        NestsCleared = NestCrowdFed = NestBodiesMade = NestLootDropped = NestsTold = 0;
        NestSweepWorstMs = 0;
        Array.Clear(_nestKindMissing);
    }

    /// <summary>Check: zombies queued for the crowd and not yet in it.</summary>
    internal int CrowdQueued
    {
        get
        {
            var q = 0;
            foreach (var j in _sbJobs)
                if (j.Crowded)
                    q += j.Left;
            return q;
        }
    }

    /// <summary>Check (--wilds-check --nests): the live state of nest <paramref name="i"/> of <see cref="NestSites"/>.</summary>
    internal (bool Cleared, float Health, float Heat, bool Alarm, Construct? Body, ushort Queen, Vector3 At) NestState(int i)
    {
        var l = _nestLive[i];
        return (l.Cleared, l.Health, l.Heat, NestAlarmOn(l), l.Body, l.Queen, l.At);
    }
}
