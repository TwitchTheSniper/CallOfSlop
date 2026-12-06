using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// A start on the ground in front of a big pre-built (docs/story/STARTS.md "A site start"; an opening's <c>"site"</c>): the
/// blueprint is built whole on the flattest dry ground near the map's spawn, and everyone wakes <c>"siteGap"</c> m out past its
/// front (its blueprint's low-z end: the Zero Day works' assembly yard), looking at it. The Zero Day works start
/// (Story/Starts/ZeroDayWorks.json; Sean, 2026-11-25: "spawns you in front of an idle, full Zero Day factory, for quicker
/// testing"). With <c>"siteIdle"</c> every Line Console on it is built stopped, so nothing is ordered until someone starts one.
/// Server only; nothing new on the wire or in the save (the wake spot is the Opening section's crash site).
/// </summary>
public sealed partial class Game
{
    private const float SiteSearch = 1500f; // m round the spawn the flat ground is looked for in
    private const float SiteRing = 48f; // m between the rings of spots tried
    private const float SiteSample = 24f; // m between the ground samples under a spot
    private const float SiteLevel = 2.5f; // m: ground that varies less than this under the whole footprint is taken at once
    private const float SleeperWake = 120f; // m: a site's dormant zombies are laid when a person first comes this near (not before: nothing far from everyone is ticked for nothing)

    private readonly List<(Vector3 At, string Type)> _siteSleepers = new(); // world spots of the site's "sleepers" not yet laid (not saved: a world loaded before anyone went near has none)
    private readonly List<(ushort Id, Zombie Z)> _siteSlept = new(); // the site's sleepers laid and maybe still down (the zombie is the same one while its id maps to it)
    private ushort _siteBody; // the site's construct (0: none)
    private double _siteNoiseSince = -1; // when the site's machines were first heard running (-1: not yet)
    private const float SleeperRouseFirst = 12f, SleeperRouseLast = 55f; // s after the site's machines start that its first and last sleeper get up (played proof P3: within a minute, every time)

    /// <summary>Server, a fresh world's site start: the site built near <paramref name="from"/> and the wake spot in front of it. False: it couldn't be built.</summary>
    private bool OpeningSite(OpeningScript script, Vector3 from)
    {
        if (ConstructBuild.FindBlueprint(script.Site) is not { } bp)
        {
            Log($"[opening] no blueprint named {script.Site}: no site");
            return false;
        }
        if (script.SiteAt.Set)
        {
            if (OpeningPlaceGround(script.SiteAt) is { } at)
                from = at; // (the start's own spot for its site: the district's warehouse, brief D)
            else
                Log($"[opening] the site's place {script.SiteAt} isn't on this map: it stands near the spawn");
        }
        var g0 = ConstructWorld.Ground(World.Query, from);
        var c = ConstructBuild.BuildOnGround(Constructs, bp, g0, 0, out var why, beside: false); // (its bodies beside it once it stands where it stays, below)
        if (c == null)
        {
            Log($"[opening] the site {script.Site} didn't build: {why}");
            return false;
        }
        if (c.Dirty)
            c.Rebuild();
        var min = c.LocalMin;
        var max = c.LocalMax;
        var mid = new Vector3((min.X + max.X) * 0.5f, 0, (min.Z + max.Z) * 0.5f);
        var half = new Vector2(max.X - min.X, max.Z - min.Z) * 0.5f;
        var rot0 = ConstructBuild.GroundRot(g0, 0);
        var ex = Vector3.Transform(Vector3.UnitX, rot0);
        var ez = Vector3.Transform(Vector3.UnitZ, rot0);
        Constructs.Remove(c, quiet: true); // (measured: off again, so the ground samples below meet the ground and not its own floor)
        // The flattest dry spot in rings round the spawn: the first whose ground varies under SiteLevel, else the least varied.
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Vector3 best = g0;
        float bestSpread = float.MaxValue, bestTop = Alt(g0);
        var tried = 0;
        for (var r = 0f; r <= SiteSearch && bestSpread >= SiteLevel; r += SiteRing)
        {
            var n = r == 0 ? 1 : 16;
            for (var k = 0; k < n && bestSpread >= SiteLevel; k++)
            {
                var a = k * MathF.Tau / n;
                var at = g0 + (ex * MathF.Cos(a) + ez * MathF.Sin(a)) * r;
                tried++;
                if (!SiteSpotClear(at, half.Length()) || SiteGround(at, ex, ez, half, bestSpread) is not { } s)
                    continue;
                (best, bestSpread, bestTop) = (at, s.Spread, s.Top);
            }
        }
        if (bestSpread == float.MaxValue)
        {
            Log($"[opening] no dry ground for the site {script.Site} within {SiteSearch:0} m of {from.X:0},{from.Z:0}: it stands at the spawn");
            bestSpread = 0;
        }
        // Built again there: upright on the ground at the spot, its footprint's middle on it, its floor on the highest ground under it.
        var gb = ConstructWorld.Ground(World.Query, best);
        Constructs.StockAll = script.SiteStocked;
        try { c = ConstructBuild.BuildOnGround(Constructs, bp, gb, 0, out why, beside: false); }
        finally { Constructs.StockAll = false; }
        if (c == null)
        {
            Log($"[opening] the site {script.Site} didn't build at {best.X:0},{best.Z:0}: {why}");
            return false;
        }
        var rot = ConstructBuild.GroundRot(gb, 0);
        var up = Vector3.Transform(Vector3.UnitY, rot);
        c.Rot = rot;
        c.Pos = gb + up * (bestTop - Alt(gb)) - Vector3.Transform(new Vector3(mid.X, min.Y - 0.02f, mid.Z), rot);
        c.PrevPos = c.NetPos = c.NetFromPos = c.Pos;
        c.NetHistReset();
        c.Rebuild();
        var beside = ConstructBuild.SpawnBeside(Constructs, c, bp); // (bodies a blueprint names beside it, each on a heavy power cable; Zero Day Works II had its gensets so until 2026-12-01)
        _siteSleepers.Clear();
        _siteSlept.Clear();
        _siteBody = c.Id;
        _siteNoiseSince = -1;
        foreach (var (at, type) in bp.Sleepers)
            _siteSleepers.Add((c.ToWorld(at), type)); // (laid when a person first comes near: SiteSleepersTick)
        if (script.Shuttle.Length > 0)
            OpeningShuttle(script, c, bp);
        foreach (var (name, at, turn) in bp.PartBuilt)
            SitePartBuilt(c, name, at, turn);
        int stores = 0, full = 0;
        for (var i = 0; i < c.PartCount; i++)
            if (ConstructStoreVolume.HasContents(c.Parts[i].D) && Constructs.StoreOf(c, i) is { } st)
            {
                stores++;
                if (st.Amount > 0)
                    full++;
            }
        Log($"[opening] the site {script.Site}: {full} of {stores} silo(s) and bunker(s) hold stock{(script.SiteStocked ? " (siteStocked)" : "")}");
        var stopped = script.SiteIdle ? SiteStopConsoles(c) : 0;
        if (SandboxInfiniteParts && ConstructLifters.StockDieWalls(Constructs, c) is var dies and > 0)
            Log($"[opening] the site's Die Walls start with {dies} press dies (creative)"); // (as its bins start full; survival's are empty: dies come off the Die Lathe)
        // Everyone wakes past its front (the blueprint's low z), facing it; or far off at the start's crash site.
        Vector3 wake;
        if (script.CrashAt.Set && OpeningCrash(script, c.WorldCom) is { } crash)
            wake = crash;
        else
        {
            if (script.CrashAt.Set)
                Log($"[opening] the crash site's place {script.CrashAt} isn't on this map: everyone wakes in front of the site");
            var front = c.Pos + Vector3.Transform(new Vector3(mid.X, 0, min.Z - script.SiteGap), rot);
            wake = ConstructWorld.Ground(World.Query, front);
            _opMiddle = _opGate = _opWake = _opCrash = wake;
            _opWakeYaw = GravityFrames.YawOf(wake, Vector3.Transform(Vector3.UnitZ, rot));
        }
        Constructs.Events.Add($"opening: the site ({script.Site}) as construct {c.Id}");
        Log($"[opening] the site {script.Site} is construct {c.Id}, {max.X - min.X:0} x {max.Z - min.Z:0} m, its middle {Vector3.Distance(best, g0):0} m from the spawn on ground varying {bestSpread:0.0} m "
            + $"({tried} spots tried, {sw.Elapsed.TotalMilliseconds:0} ms){(script.SiteIdle ? $", {stopped} Line Console(s) stopped" : "")}{(beside.Count > 0 ? $", {beside.Count} body(ies) beside it" : "")}; everyone wakes at {wake.X:0},{wake.Y:0},{wake.Z:0}");
        return true;
    }

    /// <summary>
    /// Server, a site start with a <c>"shuttle"</c> (the Tangle crash: the Depot Shuttle wreck, brief S; Sean, 2026-12-05: its missing lift
    /// engines "sitting on a rack back at the warehouse to get the player introduced to the socket mechanic"): the part-built entry built
    /// on the ground at <c>"shuttleAt"</c>, its parts left off as plans (ConstructPlans.Apply), and the whole modules cut out of it laid at
    /// the site's <c>"modules"</c> spots, each the very module its socket's ghost was drawn from, standing still until someone moves it.
    /// </summary>
    private void OpeningShuttle(OpeningScript script, Construct site, ConstructBuild.Blueprint siteBp)
    {
        if (ConstructPlans.FindShipped(script.Shuttle) is not { } spec || OpeningDesign(spec.Design) is not { } bp)
        {
            Log($"[opening] the shuttle {script.Shuttle}: no such part-built entry or its design doesn't read");
            return;
        }
        if (OpeningPlaceGround(script.ShuttleAt) is not { } g)
        {
            Log($"[opening] the shuttle's place {script.ShuttleAt} isn't on this map: no shuttle");
            return;
        }
        var wreck = ConstructBuild.BuildOnGround(Constructs, bp, g, 0, out var why, beside: false);
        if (wreck == null)
        {
            Log($"[opening] the shuttle {spec.Design} didn't build at {script.ShuttleAt}: {why}");
            return;
        }
        var keep = new List<Construct>();
        var left = ConstructPlans.Apply(Constructs, wreck, spec, out var modules, keep);
        var laid = 0;
        for (var k = 0; k < keep.Count; k++)
        {
            var m = keep[k];
            if (k >= siteBp.Modules.Count)
            {
                Log($"[opening] the shuttle's module {k + 1} has no spot at the site ({siteBp.Modules.Count}): it stays by the wreck");
                continue;
            }
            if (m.Dirty)
                m.Rebuild();
            var plug = -1; // (the module's plug: the part a socket takes, posed at the spot)
            for (var i = 0; i < m.PartCount; i++)
                if (m.DefOf(i).Name.Contains("Module Plug", StringComparison.Ordinal))
                {
                    plug = i;
                    break;
                }
            if (plug < 0)
            {
                Log($"[opening] the shuttle's module {k + 1} (construct {m.Id}) has no Module Plug: it stays by the wreck");
                continue;
            }
            var (at, turn) = siteBp.Modules[k];
            ref var pp = ref m.Parts[plug];
            m.Rot = Quaternion.Normalize(site.Rot * Rot24.Quat((byte)turn) * Quaternion.Conjugate(Rot24.Quat(pp.Rot)));
            m.Pos = site.ToWorld(at) - Vector3.Transform(pp.Pos, m.Rot);
            m.Vel = Vector3.Zero;
            m.AngVel = Vector3.Zero;
            m.Frozen = true; // (as a kit piece: it stands where it was put until someone moves it, near anyone or not)
            m.Owner = 255;
            m.PrevPos = m.NetPos = m.NetFromPos = m.Pos;
            m.NetHistReset();
            m.Rebuild();
            Constructs.StructureDirty.Add(m.Id);
            laid++;
        }
        Constructs.Events.Add($"opening: the shuttle ({spec.Name}) as construct {wreck.Id}");
        Log($"[opening] the shuttle {spec.Name} is construct {wreck.Id} at {script.ShuttleAt}, {Vector3.Distance(wreck.WorldCom, site.WorldCom):0} m from the site: {left} part(s) left off, {modules} whole module(s), {laid} laid in the site");
    }

    /// <summary>
    /// Server, a site start: one of its blueprint's <c>"partBuilt"</c> bodies (the Tangle Depot's half-finished flatbed, brief V): the
    /// entry's design built at its spot in the site's frame, then its parts left off as the entry says (loose beside it, or gone).
    /// </summary>
    private void SitePartBuilt(Construct site, string name, Vector3 at, int turn)
    {
        if (ConstructPlans.FindShipped(name) is not { } spec || OpeningDesign(spec.Design) is not { } bp)
        {
            Log($"[opening] the site's part-built {name}: no such entry in Constructs/PartBuilt.json or its design doesn't read");
            return;
        }
        var b = ConstructBuild.Build(Constructs, bp, site.ToWorld(at), Quaternion.Normalize(site.Rot * Rot24.Quat((byte)turn)), out var why);
        if (b == null)
        {
            Log($"[opening] the site's part-built {name} didn't build: {why}");
            return;
        }
        if (b.Dirty)
            b.Rebuild();
        b.Pos -= Vector3.Transform(Vector3.UnitY, b.Rot) * b.LocalMin.Y; // (its lowest point, the wheels, on the spot: the spot is the floor's top)
        b.PrevPos = b.NetPos = b.NetFromPos = b.Pos;
        b.NetHistReset();
        b.Rebuild();
        var left = ConstructPlans.Apply(Constructs, b, spec);
        Constructs.Events.Add($"opening: the site's part-built {name} as construct {b.Id}");
        Log($"[opening] the site's part-built {name} is construct {b.Id}: {left} part(s) left off");
    }

    /// <summary>
    /// Server, ten times a second while the opening runs: the site's dormant zombies (its blueprint's <c>"sleepers"</c>; the
    /// Tangle Depot's dark bays, Sean 2026-12-05) laid prone at their spots once a living person comes within
    /// <see cref="SleeperWake"/> m of any. They wake as any prone lurker does: near, loud or hurt (ZombiesAmbush.cs).
    /// </summary>
    private void SiteSleepersTick(double now)
    {
        SiteSleepersRouse(now);
        if (_siteSleepers.Count == 0)
            return;
        var near = false;
        foreach (var p in Players.Values)
        {
            if (p.Bot != null || !p.Alive)
                continue;
            foreach (var s in _siteSleepers)
                if (Vector3.DistanceSquared(p.Position, s.At) < SleeperWake * SleeperWake)
                {
                    near = true;
                    break;
                }
            if (near)
                break;
        }
        if (!near)
            return;
        if (World.Map.Sandbox?.Wilds is not { Zombies: > 0 })
        {
            Log($"[opening] the site's {_siteSleepers.Count} dormant zombie(s) not laid: this map's wilds raise no zombies");
            _siteSleepers.Clear();
            return;
        }
        var laid = 0;
        foreach (var (at, type) in _siteSleepers)
            if (CheckSpawnLurker(at, type, ZombieLurk.Prone, now) is { } z)
            {
                laid++;
                _siteSlept.Add((z.Id, z));
            }
            else
                Log($"[opening] a site sleeper ({type}) couldn't be laid at {at.X:0.0},{at.Y:0.0},{at.Z:0.0}");
        Log($"[opening] the site's {laid} of {_siteSleepers.Count} dormant zombie(s) laid: someone came near");
        _siteSleepers.Clear();
    }

    /// <summary>
    /// Server, with <see cref="SiteSleepersTick"/>: the site's sleepers still down get up once its genset runs, one after another from <see cref="SleeperRouseFirst"/> to <see cref="SleeperRouseLast"/> s after they were
    /// first heard, each going for the nearest person. A lurker's own wake (near, loud, hurt) still comes first. Played proof P3: the
    /// genset beside them woke them after 3 min once and not in 16 min the next time; brief W says starting it wakes them.
    /// </summary>
    private void SiteSleepersRouse(double now)
    {
        if (_siteSlept.Count == 0)
            return;
        if (_siteNoiseSince < 0)
        {
            if (Constructs.Get(_siteBody) is not { GenHeads: > 0, EngineRunning: true, Gen: GenState.Running or GenState.Overloaded or GenState.Starting })
                return; // (its genset, not a machine at work on the batteries' charge)
            _siteNoiseSince = now;
            Log($"[opening] the site's genset runs: its {_siteSlept.Count} sleeper(s) get up within {SleeperRouseLast:0} s");
        }
        var n = _siteSlept.Count;
        for (var k = n - 1; k >= 0; k--)
        {
            var (id, z) = _siteSlept[k];
            if (!_zById.TryGetValue(id, out var live) || !ReferenceEquals(live, z) || !z.Alive || z.Lurk != ZombieLurk.Prone)
            {
                _siteSlept.RemoveAt(k); // (dead, or up already)
                continue;
            }
            var due = _siteNoiseSince + SleeperRouseFirst + (SleeperRouseLast - SleeperRouseFirst) * k / Math.Max(1, n - 1);
            if (now < due)
                continue;
            Player? best = null;
            var bestD = float.MaxValue;
            foreach (var p in Players.Values)
                if (ZPrey(p) && Vector3.DistanceSquared(p.Position, z.Position) is var d && d < bestD)
                {
                    bestD = d;
                    best = p;
                }
            LurkWake(z, best, now);
            _siteSlept.RemoveAt(k);
        }
    }

    /// <summary>
    /// Server, a crash start (the opening's <c>"crashAt"</c>; Sean, 2026-12-05, the Tangle crash): the burnt wreck (the opening's
    /// <c>"wreck"</c>) lies at the crash site, its nose towards <paramref name="site"/>, and everyone wakes <c>"crashGap"</c> m from
    /// it on the site's side, looking at it. Late joiners and respawns before a bunk wake there too (the Opening section keeps
    /// the spot). The wake spot, or null when the place isn't on this map.
    /// </summary>
    private Vector3? OpeningCrash(OpeningScript script, Vector3 site)
    {
        if (OpeningPlaceGround(script.CrashAt) is not { } g)
            return null;
        var up = GravityFrames.UpAt(g);
        var toSite = site - g;
        toSite -= up * Vector3.Dot(toSite, up);
        var away = toSite.Length();
        var dir = away > 1f ? toSite / away : Vector3.Normalize(Vector3.Cross(up, MathF.Abs(up.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ));
        Construct? wreck = null;
        if (script.Wreck.Length > 0 && ConstructBuild.FindBlueprint(script.Wreck) is { } bp)
        {
            // Nose (+z) along the way it came down, towards the site: yaw measured as GroundRot measures it (its basis at g).
            var basis = GravityFrames.Basis(g);
            var lx = Vector3.Dot(dir, new Vector3(basis.M11, basis.M12, basis.M13));
            var lz = Vector3.Dot(dir, new Vector3(basis.M31, basis.M32, basis.M33));
            wreck = ConstructBuild.BuildOnGround(Constructs, bp, g, MathF.Atan2(-lx, lz), out var why, beside: false); // (GroundRot: local +z goes to -sin(yaw) r + cos(yaw) (-n))
            if (wreck == null)
                Log($"[opening] the wreck {script.Wreck} didn't build at the crash site: {why}");
            else
                OpeningBurn(wreck);
        }
        var wake = ConstructWorld.Ground(World.Query, g + dir * script.CrashGap);
        _opMiddle = _opGate = _opWake = _opCrash = wake;
        _opWakeYaw = GravityFrames.YawOf(wake, wreck?.WorldCom - wake ?? -dir);
        Log($"[opening] the crash site {script.CrashAt}{(wreck != null ? $": the wreck {script.Wreck} is construct {wreck.Id}" : "")}, {away:0} m from the site; everyone wakes at {wake.X:0},{wake.Y:0},{wake.Z:0}");
        return wake;
    }

    /// <summary>A crash's wreck: every part burnt out (broken, no health: darkened, nothing works, salvage only), lying still where it came down. Not a debris wreck, so it never clears away.</summary>
    private void OpeningBurn(Construct c)
    {
        for (var i = 0; i < c.PartCount; i++)
        {
            ref var p = ref c.Parts[i];
            p.Broken = true;
            p.Health = 0;
        }
        c.Damaged = true;
        c.Owner = 255;
        c.Frozen = true; // (as a kit piece: it lies as it came down until someone moves it)
        c.Dirty = true;
        c.Rebuild();
        Constructs.StructureDirty.Add(c.Id);
        Constructs.Events.Add($"opening: the wreck as construct {c.Id}, burnt out ({c.PartCount} parts)");
    }

    /// <summary>The ground at a place of the opening's on this planetoid (a name from the map's places, or a latitude and longitude), or null.</summary>
    private Vector3? OpeningPlaceGround(OpeningScript.Place place)
    {
        if (World.Map.Planetoid is not { } pl || !place.Set)
            return null;
        Vector3 dir;
        if (place.Named)
        {
            if (!OpeningNamedPlace(pl, place.Name, out dir))
                return null;
        }
        else
        {
            float la = place.Lat * MathF.PI / 180, lo = place.Lon * MathF.PI / 180;
            dir = new Vector3(MathF.Cos(la) * MathF.Sin(lo), MathF.Sin(la), MathF.Cos(la) * MathF.Cos(lo)); // (as Planetoid's places: +y the north pole)
        }
        return ConstructWorld.Ground(World.Query, pl.Center + Vector3.Normalize(dir) * (float)(pl.Radius + pl.MaxHeight + 50));
    }

    /// <summary>A map's named place (brief D's district: "start.crash", "start.warehouse"): its direction from the centre.</summary>
    private static bool OpeningNamedPlace(Planetoid pl, string name, out Vector3 dir)
    {
        if (pl.Place(name, out dir))
            return true;
        Console.WriteLine($"[start] REFUSED: the map has no place \"{name}\" (planetoid.places)");
        return false;
    }

    /// <summary>A ground point's height: over a planetoid's centre, else its y.</summary>
    private static float Alt(Vector3 g) => World.Map.Planetoid is { } pl ? (g - pl.Center).Length() : g.Y;

    /// <summary>
    /// The ground under a footprint of half size <paramref name="half"/> (along <paramref name="ex"/> and <paramref name="ez"/>)
    /// round <paramref name="at"/>: how much it varies and its highest point, or null when it is a sea's water or varies more
    /// than <paramref name="worst"/> (no better than a spot already found).
    /// </summary>
    private (float Spread, float Top)? SiteGround(Vector3 at, Vector3 ex, Vector3 ez, Vector2 half, float worst)
    {
        int nx = Math.Max(2, (int)MathF.Ceiling(half.X * 2 / SiteSample)), nz = Math.Max(2, (int)MathF.Ceiling(half.Y * 2 / SiteSample));
        float low = float.MaxValue, high = float.MinValue;
        var pl = World.Map.Planetoid;
        for (var i = 0; i <= nx; i++)
            for (var j = 0; j <= nz; j++)
            {
                var p = at + ex * (-half.X + 2 * half.X * i / nx) + ez * (-half.Y + 2 * half.Y * j / nz);
                var g = ConstructWorld.Ground(World.Query, p);
                var h = Alt(g);
                low = MathF.Min(low, h);
                high = MathF.Max(high, h);
                if (high - low >= worst)
                    return null;
                if (pl is { HasSeasCached: true } && (g - pl.Center) is var rel && rel.LengthSquared() > 1f)
                {
                    var d = Vector3.Normalize(rel);
                    if (pl.IsWater(d.X, d.Y, d.Z, pl.HeightAt(d.X, d.Y, d.Z)))
                        return null; // (the works on a sea's flat water)
                }
            }
        return (high - low, high);
    }

    /// <summary>Is a spot clear of every other body (the map's own constructs) by the site's reach?</summary>
    private bool SiteSpotClear(Vector3 at, float reach)
    {
        foreach (var b in Constructs.Bodies)
        {
            var near = reach + b.Radius + 2f;
            if (Vector3.DistanceSquared(b.WorldCom, at) < near * near)
                return false;
        }
        return true;
    }

    /// <summary>Every Line Console on the body stopped (its Run off): the site stands idle until someone starts one. How many.</summary>
    private static int SiteStopConsoles(Construct c)
    {
        var n = 0;
        for (var i = 0; i < c.PartCount; i++)
        {
            ref var p = ref c.Parts[i];
            var d = p.D;
            if (p.Broken || !ProductionLines.IsConsole(d))
                continue;
            if (d.CfgSlot[(int)CfgKey.StartOn] is var slot and >= 0)
                ConstructConfig.Set(ref p, d, slot, 0); // (built stopped, and stays so through a save)
            p.State = (byte)(p.State & ~1);
            n++;
        }
        return n;
    }
}
