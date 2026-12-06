using System.Numerics;
using Brutal.RakNetApi;

namespace CallOfSlop;

/// <summary>
/// Construct weapons in the game (milestone 3; docs/sandbox/CONSTRUCTS.md, "Construct weapons"): the game is the guns'
/// targets (players and bots by their hit boxes, zombies when there is a horde: <see cref="IConstructTargets"/>), whose
/// damage is credited to the gunner, else to whoever last built on the construct (a sentry), else to nobody; the fire
/// events go out each tick (Msg.CFire) and are drawn where they happen: tracers from the gun's muzzle as each machine
/// draws it, muzzle flashes, blasts, the reports. The guns themselves are server-side in Source/Constructs/ConstructWeapons.cs.
/// </summary>
public sealed partial class Game : IConstructTargets
{
    private Zombie? _cwZombie; // the zombie the last RayTarget found
    private readonly CFireEvent[] _cwIn = new CFireEvent[256];

    /// <summary>Fire events drawn on this machine (the self-test: a client sees the server's guns fire).</summary>
    public int ConstructShotsSeen, ConstructBlastsSeen, ConstructShattersSeen; // (the self-test: fire events drawn here)

    private const int CwZombieTarget = 1000, CwCrowdTarget = 1001;

    // The crowd zombie the last RayTarget found (a crowd map, the Sandbox's big groups: ZombiesCrowd.cs): a particle's index,
    // or a mass zombie's cell and slot (particle -1). Read in the same tick, before anything moves the crowd.
    private int _cwParticle = -1, _cwMassCell, _cwMassSlot;

    bool IConstructTargets.RayTarget(Vector3 o, Vector3 d, float maxDist, ushort ignoreBody, out float dist, out int id)
    {
        dist = maxDist;
        id = -1;
        foreach (var p in Players.Values)
        {
            if (!p.Alive)
                continue;
            ref var h = ref SandboxHands.Hand(p.Id);
            if (h.Seated && h.SeatBody == ignoreBody)
                continue; // (its own riders: the gunner sits behind the gun)
            using var pb = World.Body(ShellFrames.ScaleOf(p)); // (a robot shell's frame: its size)
            if ((p.Sim.RideUp != Vector3.Zero ? World.RayHitsBody(p.Position, p.Sim.Stance, p.Yaw, o, d, dist, p.Sim.RideUpW) : World.Hitbox(p.Position, p.Sim.Stance, p.Yaw).Raycast(o, d, dist)) is { } td && td < dist)
            {
                dist = td;
                id = p.Id;
            }
        }
        if (Horde.Count > 0)
        {
            var zd = dist;
            if (ZombieRayHit(o, d, ref zd, ServerTick, out _) is { } z && zd < dist)
            {
                dist = zd;
                id = CwZombieTarget;
                _cwZombie = z;
            }
        }
        if (CrowdOn && Crowd.Total > 0 && CwCrowdRay(o, d, ref dist))
            id = CwCrowdTarget;
        return id >= 0;
    }

    /// <summary>
    /// The crowd and mass tiers for a construct gun's ray (the same capsules a player's shot meets: ZombiesCrowd.cs,
    /// <see cref="CrowdRayHit"/>), so a turret's rounds hurt the zombies that haven't woken as individuals, which near a
    /// moving car is most of them. Notes the one hit for <see cref="CwCrowdHit"/>.
    /// </summary>
    private bool CwCrowdRay(Vector3 o, Vector3 d, ref float dist)
    {
        var cd = dist;
        o = Crowd.Frame.ToLocal(o); // (a round world: the ray in the crowd window's frame, HordeCrowd.Window.cs)
        d = Crowd.Frame.DirToLocal(d);
        var i = Crowd.Count > 0 ? Crowd.RayHit(o, d, ref cd, out _) : -1;
        if (Crowd.MassTotal > 0 && Crowd.MassRayHit(o, d, ref cd, -1f, out var cell, out var slot, out _))
        {
            (dist, _cwParticle, _cwMassCell, _cwMassSlot) = (cd, -1, cell, slot);
            return true; // (nearer than the particle, if any: the mass test ran to its distance)
        }
        if (i < 0)
            return false;
        (dist, _cwParticle) = (cd, i);
        return true;
    }

    /// <summary>Damage on the crowd zombie the last <see cref="CwCrowdRay"/> found, credited as a player's shot into the crowd is.</summary>
    private void CwCrowdHit(Player? credit, float amount, double now)
    {
        if (credit == null || amount <= 0)
            return;
        if (_cwParticle >= 0)
        {
            if (_cwParticle < Crowd.Count)
                CrowdDamage(credit, _cwParticle, amount, head: false, explosive: false, drops: true, now);
        }
        else if (_cwMassCell >= 0 && _cwMassCell < Crowd.MassCount.Length)
            CrowdMassDamage(credit, _cwMassCell, _cwMassSlot, amount, head: false, explosive: false, drops: true, now);
        _cwParticle = -1;
        _cwMassCell = -1;
        CwCrowdHits++;
    }

    /// <summary>Construct gun hits on crowd and mass zombies (log, self-test).</summary>
    public int CwCrowdHits;

    /// <summary>Construct gun rounds that hit a player or a bot (the sentry check: a zombie sentry's never should).</summary>
    public int CwPlayerHits;

    /// <summary>Who a construct's shots are credited to: the gunner in the gun's seat, else whoever last built on it, else nobody.</summary>
    private Player? ConstructCredit(Construct? by, int gunPart)
    {
        if (by == null)
            return null;
        var k = by.GunOf(gunPart);
        if (k >= 0 && by.Guns[k].Seat is var seat and >= 0 && seat < by.PartCount && by.Parts[seat].SitterPlus1 is var sp and > 0 && Players.TryGetValue((byte)(sp - 1), out var gunner))
            return gunner;
        return by.Owner != 255 && Players.TryGetValue(by.Owner, out var owner) ? owner : null;
    }

    private static byte GunKillId(Construct by, int gunPart) => by.GunOf(gunPart) is var k and >= 0 && by.Guns[k].Def is { } w ? w.Id : Weapons.DefaultPrimary.Id;

    void IConstructTargets.RoundHit(int id, float damage, byte by, byte weapon, Vector3 at, Vector3 dir)
    {
        var amount = Math.Max(1, (int)MathF.Round(damage)); // (a spent round still stings)
        if (id == CwZombieTarget)
        {
            if (_cwZombie is { } z && Players.TryGetValue(by, out var killer))
                DamageZombie(killer, z, amount, false, melee: false, SandboxNow);
            _cwZombie = null;
            return;
        }
        if (id == CwCrowdTarget)
        {
            CwCrowdHit(Players.GetValueOrDefault(by), amount, SandboxNow);
            return;
        }
        if (Players.TryGetValue((byte)id, out var victim) && victim.Alive)
            DamagePlayer(Players.GetValueOrDefault(by) ?? victim, victim, amount, false, weapon, SandboxNow, DamageKind.Bullet, at);
    }

    void IConstructTargets.HitTarget(int id, float damage, GunEffect effects, Construct by, int gunPart, Vector3 at, Vector3 dir)
    {
        var credit = ConstructCredit(by, gunPart);
        var amount = (int)MathF.Round(damage);
        var killId = GunKillId(by, gunPart);
        var now = SandboxNow;
        if (id == CwZombieTarget)
        {
            if (_cwZombie is { } z && amount > 0 && (credit ?? ZombieCredit(by, gunPart, at)) is { } zc)
                DamageZombie(zc, z, amount, false, melee: false, now); // (a map's sentry nobody built: the nearest player's, GameSentryZombies.cs)
            _cwZombie = null;
            return;
        }
        if (id == CwCrowdTarget)
        {
            CwCrowdHit(credit ?? ZombieCredit(by, gunPart, at), amount, now);
            return;
        }
        if (!Players.TryGetValue((byte)id, out var victim) || !victim.Alive)
            return;
        CwPlayerHits++;
        var by2 = credit ?? victim; // (nobody to credit: like a driverless car, the victim's own)
        var hp = victim.Health;
        DamagePlayer(by2, victim, amount, false, killId, now, DamageKind.Bullet, at - dir * 2f);
        if ((effects & GunEffect.Incendiary) != 0 && victim.Alive && victim.Health < hp)
            IgnitePlayer(victim, by2, MathF.Max(ZRules.BurnMin, amount * ZRules.BurnFraction), killId, now);
    }

    void IConstructTargets.FlameWorld(Vector3 from, Vector3 dir, float dist, float damage, Construct by, int gunPart) =>
        ShotProps(ConstructCredit(by, gunPart), from, dir, dist, damage, SandboxNow);

    void IConstructTargets.ExplodePart(Vector3 at, PropBreakable blast, Construct? by)
    {
        // Credit: whoever owns the construct (a loose bomb nobody owns is neutral, like a mine nobody shot).
        var credit = by != null && by.Owner != 255 && Players.TryGetValue(by.Owner, out var o) ? o : null;
        PropExplode(at, blast, credit, env: credit == null, SandboxNow);
    }

    void IConstructTargets.BlastTargets(Vector3 at, float radius, float damage, Construct? by)
    {
        if (DigAllowed(null, -1))
            BlastCrater(at, radius); // construct guns' explosive rounds dig the ground too (GameTerrainDig.cs), by the rounds' rate limit
        BlastBodies(at, radius, damage, by != null && by.Owner != 255 && Players.TryGetValue(by.Owner, out var o) ? o : null);
    }

    void IConstructTargets.RoundDig(Vector3 at, float damage, Construct by, int gunPart)
    {
        if (!TerrainDigLive || !DigAllowed(by, gunPart))
            return;
        var r = ConstructWeaponParts.Current;
        Dig(new DigOp(DigKind.Crater, at, Math.Clamp(r.DigRadius * MathF.Sqrt(damage / r.DigDamage), 0.25f, r.DigRadiusMax)));
    }

    private double _digFull; // when the world's dig allowance is whole again

    /// <summary>Rounds digging, the rate limit: <c>digPerSecond</c> for the world (a burst of one second's worth) and <c>digGunPerSecond</c> a gun.</summary>
    private bool DigAllowed(Construct? by, int gunPart)
    {
        var r = ConstructWeaponParts.Current;
        if (r.DigPerSecond <= 0)
            return false;
        var now = SandboxNow;
        _digFull = Math.Max(_digFull, now);
        if (_digFull - now > 1.0)
            return false; // (more than a second's worth spent)
        if (by != null && gunPart >= 0 && gunPart < by.PartCount && r.DigGunPerSecond > 0)
        {
            ref var p = ref by.Parts[gunPart];
            var tick = (ushort)ServerTick;
            if (p.DigTick != 0 && (ushort)(tick - p.DigTick) < (int)(World.TickRate / r.DigGunPerSecond))
                return false;
            p.DigTick = tick == 0 ? (ushort)1 : tick;
        }
        _digFull += 1.0 / r.DigPerSecond;
        return true;
    }

    /// <summary>A shell's crater this wide (m) or wider is dug in bands (<see cref="IConstructTargets.MegaGround"/>), not in one tick.</summary>
    public const float BandedCrater = 8f;

    void IConstructTargets.ShellBlast(Vector3 at, float radius, float damage, float crater, bool burns, Construct? by, int gunPart)
    {
        if (crater >= BandedCrater)
            ((IConstructTargets)this).MegaGround(at, crater); // (a big gun's: dug in bands over a few ticks, as a massive blast's is; at once, an 18 m crater took 50 to 1000 ms)
        else if (crater > 0)
            BlastCraterSized(at, crater); // (a shell digs through the same path as a bomb: GameTerrainDig.cs)
        var credit = ConstructCredit(by, gunPart);
        BlastBodies(at, radius, damage, credit, ZombieCredit(by, gunPart, at));
        if (!burns)
            return;
        foreach (var victim in Players.Values)
            if (victim.Alive && Vector3.DistanceSquared(victim.Chest, at) < radius * radius)
                IgnitePlayer(victim, credit ?? victim, ZRules.BurnMin, Throwables.KillIdBase, SandboxNow);
    }

    /// <summary>A blast on the players and zombies in reach.</summary>
    private void BlastBodies(Vector3 at, float radius, float damage, Player? credit, Player? zombieCredit = null)
    {
        var now = SandboxNow;
        foreach (var victim in Players.Values)
        {
            if (!victim.Alive)
                continue;
            var to = victim.Chest - at;
            var dist = to.Length();
            if (dist > radius)
                continue;
            if (dist > 0.3f && (World.Query.Raycast(at, to / dist, dist, QueryFilter.All) < dist - 0.05f || Throwables.ConstructCover(at, to / dist, dist)))
                continue; // walls shield, and hulls
            var k = 1f - dist / radius;
            var amount = (int)MathF.Round(damage * k * k * 0.5f); // (players take half what parts do: a cannon shell shouldn't one-shot from across the yard)
            if (amount > 0)
                DamagePlayer(credit ?? victim, victim, amount, false, Throwables.KillIdBase, now, DamageKind.Explosive, at);
        }
        if (Horde.Count > 0 && (credit ?? zombieCredit) is { } zc)
            BlastZombies(zc, at, radius, damage, now); // (a map's sentry nobody built: the nearest player's)
    }

    /// <summary>Server, after the constructs' step: the tick's fire events go out (and the host draws them).</summary>
    private void SandboxFireFlush(double now)
    {
        var w = Constructs;
        // Glass that broke since the last flush (shots between ticks and the guns' rounds): shards on every PC.
        for (var k = 0; k < w.Shattered.Count && w.FireCount < w.Fires.Length; k++)
            w.Fires[w.FireCount++] = new CFireEvent { Kind = CFireKind.Shatter, At = w.Shattered[k].Centre, Half = w.Shattered[k].Half };
        w.Shattered.Clear();
        if (w.FireCount > 0)
        {
            ConstructNet.WriteFires(SbW, w);
            Net.Broadcast(SbW.Span, PacketReliability.ReliableOrdered);
            for (var k = 0; k < w.FireCount; k++)
                ConstructFireFx(w.Fires[k], now);
        }
        w.FlushedFires = true;
        w.FireCount = 0;
        for (var from = 0; from < w.AmmoDirty.Count;)
        {
            from = ConstructNet.WriteAmmo(SbW, w, w.AmmoDirty, from);
            Net.Broadcast(SbW.Span, PacketReliability.ReliableOrdered);
        }
        w.AmmoDirty.Clear();
    }

    /// <summary>Client: a Msg.CFire: each event drawn.</summary>
    private void OnConstructFire(ref PacketReader r, double now)
    {
        var n = ConstructNet.ReadFires(ref r, _cwIn);
        for (var k = 0; k < n; k++)
            ConstructFireFx(_cwIn[k], now);
    }

    /// <summary>One fire event where it happens (host and clients): a shot's tracer from the gun's muzzle as drawn here, its flash and report; a blast or a cook-off.</summary>
    /// <summary>World links seen tearing off (the self-test).</summary>
    public int ConstructSnapsSeen;

    private void ConstructFireFx(in CFireEvent e, double now)
    {
        if (e.Kind is CFireKind.Bore or CFireKind.Scrap)
        {
            BoreFx(e, now); // (GameSandboxBores.cs)
            return;
        }
        if (e.Kind == CFireKind.RoundOut)
        {
            if (!IsServer)
                Constructs.AddRound(new CRound { Pos = e.At, Tested = e.At, Vel = e.To }); // (this PC's copy, for its tracer: ConstructRounds.cs)
            return;
        }
        if (e.Kind == CFireKind.ShellOut)
        {
            ShellOutFx(e, now);
            return;
        }
        if (e.Kind == CFireKind.ShellStop)
        {
            if (!IsServer)
                Constructs.ClientShellStop(e.Shell, e.At);
            return;
        }
        if (e.Kind == CFireKind.ShellSteer)
        {
            if (!IsServer)
                Constructs.ClientShellSteer(e);
            return;
        }
        if (e.Kind == CFireKind.ShellLand)
        {
            ShellLandFx(e, now);
            return;
        }
        if (e.Kind == CFireKind.Shatter)
        {
            // A glass part broke: small shards burst out of where it was (the prop debris pool), and the glass sound.
            ConstructShattersSeen++;
            var half = Vector3.Max(e.Half, new Vector3(0.01f));
            var area = half.X * half.Y + half.Y * half.Z + half.X * half.Z;
            PropDebris.SpawnBox(new Box(e.At, half), e.At + new Vector3(0, 0.3f, 0), PropDamage.Bullet, (int)(e.At.X * 131 + e.At.Z * 977) ^ (int)(PropDebris.Spawned & 0xFFFF),
                Math.Clamp((int)(area * 10), 6, 24), 0.03f, 0.1f, 2.5f, Map.GlassColor, new Vector3(0.85f, 0.93f, 0.97f));
            Audio.Effect3D(Sfx.BreakGlass, e.At, 0.85f);
            return;
        }
        if (e.Kind == CFireKind.LinkSnap)
        {
            // A world link tore off (board item wl01): a pipe spills a splash of dark fuel, a cable throws a few sparks.
            ConstructSnapsSeen++;
            var spill = e.Part == (byte)RouteType.Pipe;
            PropDebris.SpawnBox(new Box(e.At, new Vector3(0.04f)), e.At + new Vector3(0, 0.2f, 0), PropDamage.Bullet, (int)(e.At.X * 131 + e.At.Z * 977) ^ (int)(PropDebris.Spawned & 0xFFFF),
                8, 0.015f, 0.04f, spill ? 1.2f : 2.5f, spill ? new Vector3(0.18f, 0.15f, 0.08f) : new Vector3(1f, 0.85f, 0.4f), spill ? new Vector3(0.3f, 0.25f, 0.1f) : new Vector3(1f, 1f, 0.7f));
            return;
        }
        if (e.Kind == CFireKind.ConnectorSnap)
        {
            // A rope or spring went: its two halves whip back to their ends (ConnectorRender), with a crack and a puff of fibres from where it parted.
            ConstructSnapsSeen++;
            var mid = (e.At + e.To) * 0.5f;
            ConnectorRender.Whip(e.At, e.To, (ConnectorKind)(e.Part & 15), (byte)(e.Part >> 4), now);
            PropDebris.SpawnBox(new Box(mid, new Vector3(0.05f)), mid + new Vector3(0, 0.2f, 0), PropDamage.Bullet, (int)(mid.X * 131 + mid.Z * 977) ^ (int)(PropDebris.Spawned & 0xFFFF),
                10, 0.01f, 0.03f, 3f, new Vector3(0.62f, 0.52f, 0.36f), new Vector3(0.85f, 0.78f, 0.6f));
            Audio.Effect3D(Sfx.Crack, mid, 0.8f);
            return;
        }
        if (e.Kind != CFireKind.Shot)
        {
            ConstructBlastsSeen++;
            var r = MathF.Max(0.5f, e.Radius);
            if (e.Kind is CFireKind.Blast or CFireKind.CookOff)
                Constructs.AddBlastHits(e.At, r, now); // (soot on the faces round it: ConstructHits.cs)
            Blasts.Add(new Blast(e.At, now, r, ThrowableKind.Frag, e.Kind == CFireKind.CookOff ? new Vector3(1f, 0.55f, 0.2f) : default));
            if (Blasts.Count > MaxBlasts)
                Blasts.RemoveAt(0);
            Audio.Effect3D(Sfx.Explosion, e.At, e.Kind == CFireKind.CookOff ? 1f : Math.Clamp(r / 3f, 0.4f, 1f));
            if (Local is { } me)
                Shake = MathF.Max(Shake, Math.Clamp(r / 3f - Vector3.Distance(me.RenderEye, e.At) / 20f, 0f, 1f));
            return;
        }
        ConstructShotsSeen++;
        if (Constructs.Get(e.Body) is not { } c || c.GunOf(e.Part) is not (var k and >= 0) || c.Guns[k].Def is not { } def)
            return;
        ConstructWeapons.MuzzleWorld(c, k, e.Muzzle, out var muzzle, out var fwd);
        ref var g = ref c.Guns[k];
        var (colour, width) = g.Fx switch
        {
            GunFx.Flame => (new Vector3(1f, 0.5f, 0.12f), 0.22f),
            GunFx.Cannon => (new Vector3(1f, 0.8f, 0.45f), 0.09f),
            GunFx.Rocket => (new Vector3(0.85f, 0.82f, 0.78f), 0.12f),
            GunFx.Harpoon => (new Vector3(0.55f, 0.57f, 0.6f), 0.05f),
            GunFx.Beam => (new Vector3(1f, 0.22f, 0.16f), MathF.Min(0.3f, 0.04f + (float)def.Damage * 0.0004f)), // (a laser's beam: red, wider with its pulse)
            _ => (new Vector3(1f, 0.85f, 0.5f), 0.025f + def.Caliber * 0.02f),
        };
        var speed = g.Fx == GunFx.Beam ? 0f : g.Speed > 0 ? g.Speed : g.Fx == GunFx.Flame ? 22f : g.RoundV is > 0 and < TracerBaseSpeed * 0.95f ? g.RoundV : 0f; // (a slow charge's round is seen to fly)
        var life = speed > 0 ? 0.25f + Vector3.Distance(muzzle, e.At) / speed : 0f;
        var bow = speed > 0 && g.RoundV > 0 ? PowderCharge.Bow(g.RoundV, Vector3.Distance(muzzle, e.At)) : 0f;
        var carry = c.PointVel(muzzle); // (the gun's own speed: its flash, smoke and tracer ride with it, a ship's in orbit too)
        Tracers.Add(new Tracer { From = muzzle, To = e.At, Color = colour, Width = width, Born = now, Speed = speed, Life = g.Fx == GunFx.Beam ? BeamLife : MathF.Min(life, bow > 0 ? 4f : 1.5f), Bow = bow,
            Carry = carry, CarryEnd = (e.Hit & (CFireHit.World | CFireHit.Part | CFireHit.Target)) == 0 });
        ConstructRender.AddFlash(muzzle, fwd, now, g.Fx, carry);
        // A round that ended on a design's window cracks it there, to the round's size (DesignGlassCracks.cs).
        if ((e.Hit & CFireHit.Part) != 0 && g.Fx != GunFx.Flame)
            Constructs.AddGlassCrack(muzzle, e.At, (float)def.Damage, def.Caliber, now);
        // ...and leaves a mark on each face it went into, and on each it came out of when it went through (ConstructHits.cs; a bore's
        // own event marks its way, GameSandboxBores.cs).
        if ((e.Hit & CFireHit.Part) != 0 && g.Fx != GunFx.Flame && !(g.Pierce > 0 && ConstructBores.On))
            Constructs.AddShotHits(muzzle, e.At, (e.Hit & CFireHit.Through) != 0, (float)def.Damage, def.Caliber, now, c);
        // One report a pull (the first pellet's event), not one per pellet.
        if (_cwLastReport.Body != e.Body || _cwLastReport.Part != e.Part || now - _cwLastReport.At > 0.03)
        {
            _cwLastReport = (e.Body, e.Part, now);
            // Board item gr01: the gunner (in the gun's seat, or driving the body it is on) feels the kick: a small shake to its size.
            if (Local is { } me && (g.Seat >= 0 && g.Seat < c.PartCount && c.Parts[g.Seat].SitterPlus1 == me.Id + 1 || c.Driver == me.Id))
            {
                var shake = ConstructWeapons.GunnerShake(ConstructWeapons.PullKick(g));
                Shake = MathF.Max(Shake, shake);
                ConstructGunnerShake = MathF.Max(ConstructGunnerShake, shake);
            }
            if (g.Fx == GunFx.Flame)
                Audio.Effect3D(Sfx.NapalmIgnite, muzzle, 0.5f);
            else if (g.Fx == GunFx.Beam)
                Audio.Effect3D(Sfx.TrophyZap, muzzle, 0.6f);
            else
                Audio.Shot(def, muzzle, mergeN: g.MergeN); // a merged receiver reports lower and bassier (ReceiverMerge.json "sound")
        }
    }

    private (ushort Body, ushort Part, double At) _cwLastReport;

    private const float BeamLife = 0.12f; // s a laser's beam is drawn (an instant streak's fade is 0.25 s)

    /// <summary>The largest gunner's recoil shake this peer has felt (the self-test).</summary>
    public float ConstructGunnerShake;

    /// <summary>A hand gun's rounds that ended on a design's window crack it there, to the gun's size (DesignGlassCracks.cs): on every PC.</summary>
    private void ShotCracks(ReadOnlySpan<Vector3> ends, Vector3 from, WeaponDef def, double now)
    {
        if (Mode != GameMode.Sandbox)
            return;
        foreach (var end in ends)
        {
            Constructs.AddGlassCrack(from, end, def.Damage, def.Caliber, now);
            Constructs.AddShotHits(from, end, false, def.Damage, def.Caliber, now); // (a mark where it struck a part: ConstructHits.cs)
        }
    }
}
