using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Artillery in the game (docs/sandbox/CONSTRUCTS.md, "Artillery"): the launch and landing as each PC sees them, a client's copies
/// in flight, and the gunner's aid: a marker where the gun lands as it points now, and a line with the range, the flight time and the
/// elevation. The shells themselves are in Source/Constructs/ConstructShells.cs.
/// </summary>
public sealed partial class Game
{
    public int ShellsLandedSeen; // (hand checks: landing events drawn here)

    private int _arcKey = -1;
    private string _arcLine = "";

    /// <summary>Client, each tick: its shells fly (the server's landing event ends them).</summary>
    private void ClientShellsTick()
    {
        Constructs.FlyShells(World.TickDt);
        Constructs.StepRounds(World.Query, World.TickDt, server: false);
        ShellTrails();
    }

    /// <summary>Flying rounds near this PC's eye, as a streak every few ticks: the same arc as the shot's, on from where its tracer ended. A busy sky draws no more than it can see.</summary>
    private void RoundTrails()
    {
        var w = Constructs;
        if (Local is not { } me)
            return;
        var eye = me.RenderEye;
        for (var k = 0; k < w.RoundCount; k++)
        {
            ref var r = ref w.Rounds[k];
            if (r.Age % 4 == 0 && Vector3.DistanceSquared(eye, r.Pos) < 400f * 400f)
                Tracers.Add(new Tracer { From = r.Pos - r.Vel * (4 * World.TickDt), To = r.Pos, Color = new Vector3(1f, 0.85f, 0.5f), Width = 0.03f, Born = ConstructRender.Now, Life = 0.12f });
        }
    }

    private void ShellTrails()
    {
        RoundTrails();
        var w = Constructs;
        for (var k = 0; k < w.ShellCount; k++)
        {
            ref var s = ref w.Shells[k];
            if (s.Landed)
                continue;
            var burning = s.Kind == ShellKind.Flare || s.Burn > 0 && s.Wait == 0;
            if (s.Age % 4 == 0 && (s.Kind != ShellKind.Bomb || burning))
                Tracers.Add(new Tracer { From = s.Prev - s.Vel * (4 * World.TickDt), To = s.Pos, Color = burning ? new Vector3(1f, 0.65f, 0.25f) : new Vector3(0.85f, 0.8f, 0.7f), Width = burning ? 0.14f : 0.06f, Born = ConstructRender.Now, Life = burning ? 0.7f : 0.35f, Speed = 0 });
            if (Local is { } me && s.Age % 12 == 0 && s.Vel.Y < 0 && Vector3.DistanceSquared(me.RenderEye, s.Pos + s.Vel) < 900f)
                Audio.Effect3D(Sfx.Whizz, s.Pos, 0.9f);
        }
    }

    private void ShellOutFx(in CFireEvent e, double now)
    {
        var kind = (ShellKind)e.Muzzle;
        if (!IsServer)
        {
            Constructs.ClientAddShell(e.Shell, kind, e.At, e.To);
            Constructs.ClientShellFlight(e.Shell, e);
        }
        if (ShellLooks.Carries(kind))
            Constructs.SetShellLook(e); // (its model and its turn on the rack: the same on host and clients, ShellLooks.cs)
        ConstructShotsSeen++;
        if (kind == ShellKind.Bomb)
        {
            Audio.Effect3D(Sfx.Throw, e.At, 0.8f); // (a rack lets go: no flash)
            return;
        }
        var dir = e.To.LengthSquared() > 1e-4f ? Vector3.Normalize(e.To) : Vector3.UnitY;
        ConstructRender.AddFlash(e.At, dir, now, kind is ShellKind.Rocket or ShellKind.Missile ? GunFx.Rocket : GunFx.Cannon, Constructs.Get(e.Body) is { } fc ? fc.PointVel(e.At) : default); // (rides with its ship: GameConstructWeapons)
        if (Constructs.Get(e.Body) is { } c && c.GunOf(e.Part) is var k and >= 0 && c.Guns[k].Def is { } def)
        {
            Audio.Shot(def, e.At, mergeN: c.Guns[k].MergeN);
            if (Local is { } me && (c.Guns[k].Seat >= 0 && c.Guns[k].Seat < c.PartCount && c.Parts[c.Guns[k].Seat].SitterPlus1 == me.Id + 1 || c.Driver == me.Id))
                Shake = MathF.Max(Shake, ConstructWeapons.GunnerShake(ConstructWeapons.PullKick(c.Guns[k])));
        }
        else
            Audio.Effect3D(Sfx.Explosion, e.At, 0.5f); // (a gun this PC hasn't got: a far report)
    }

    private void ShellLandFx(in CFireEvent e, double now)
    {
        if (!IsServer)
            Constructs.ClientDropShell(e.Shell);
        var kind = (ShellKind)e.Muzzle;
        if (kind == ShellKind.Flare)
            return; // (it burnt out)
        ShellsLandedSeen++;
        ConstructBlastsSeen++;
        var r = MathF.Max(1f, e.Radius);
        if (r >= ConstructWorld.MegaRadius)
        {
            MegaBlastFx.Add(e.At, r, e.Ext, now); // (a massive blast: its own flash, fireball, ring, plume and late bang, Render/Fx/MegaBlastFx.cs)
            return;
        }
        if (kind == ShellKind.Smoke)
            for (var i = 0; i < 3; i++)
            {
                var a = i * MathF.Tau / 3f;
                Smokes.Add(new SmokeCloud(e.At + new Vector3(MathF.Cos(a) * 3f, 0.5f, MathF.Sin(a) * 3f), now, now + Throwables.SmokeDuration));
            }
        if (kind != ShellKind.Smoke)
            Constructs.AddBlastHits(e.At, r, now); // (soot on the faces round it: ConstructHits.cs)
        Blasts.Add(new Blast(e.At, now, r, ThrowableKind.Frag, kind == ShellKind.Incendiary ? new Vector3(1f, 0.45f, 0.1f) : default));
        if (Blasts.Count > MaxBlasts)
            Blasts.RemoveAt(0);
        Audio.Effect3D(Sfx.Explosion, e.At, 1f);
        if (Local is { } me)
            Shake = MathF.Max(Shake, Math.Clamp(r / 8f - Vector3.Distance(me.RenderEye, e.At) / (r * 6f), 0f, 1f));
    }

    /// <summary>The shell gun a seated player works, or -1.</summary>
    private int ArtilleryGun(Player me, out Construct? c)
    {
        c = null;
        ref var h = ref SandboxHands.Hand(me.Id);
        if (!h.Seated || Constructs.Get(h.SeatBody) is not { GunCount: > 0 } body)
            return -1;
        for (var k = 0; k < body.GunCount; k++)
            if (body.Guns[k].RoundV > 0 && body.Guns[k].Seat == h.SeatPart && body.Guns[k].Def != null)
            {
                c = body;
                return k;
            }
        return -1;
    }

    /// <summary>Each frame for the HUD: a gunner's line ("" for none), and the marker where their gun lands as it points now. The line is made again only when a number in it changes.</summary>
    public string ArtilleryHudLine(Player me)
    {
        ConstructRender.GunnerMarked = false;
        var k = ArtilleryGun(me, out var c);
        if (k < 0)
            return BombHudLine(me);
        var lands = ConstructShells.Predict(c!, k, World.Query, out var land, out var secs);
        ConstructRender.GunnerMarked = lands;
        ConstructRender.GunnerMark = land;
        ConstructWeapons.MuzzleWorld(c!, k, out var muzzle, out var fwd);
        var up = GravityFrames.UpAt(muzzle);
        var elev = (int)MathF.Round(MathF.Asin(Math.Clamp(Vector3.Dot(fwd, up), -1, 1)) * 180f / MathF.PI);
        var flat = land - muzzle;
        flat -= up * Vector3.Dot(flat, up);
        var range = (int)MathF.Round(flat.Length());
        var tenths = (int)(secs * 10);
        var locked = LockText(c!, k, muzzle, fwd, out var lockKey);
        var key = (range * 1000 + tenths) * 200 + elev + 100 + (lands ? 0 : 1 << 30) + SandboxKeys.Stamp * 7 + lockKey * 131;
        if (key != _arcKey)
        {
            _arcKey = key;
            _arcLine = SandboxKeys.Line(c!.DefOf(c.Guns[k].Part).Name, lands ? $"lands {range} m out, {tenths / 10f:0.0} s, elevation {elev}" : $"elevation {elev}", lands ? null : "lands past the map", locked ?? ((c.Guns[k].Effects & GunEffect.Shell) != 0 ? $"{SandboxKeys.Aim}: high arc" : null));
        }
        return _arcLine;
    }

    private int _seekFrames;
    private ushort _seekLock;

    /// <summary>What a missile or a lead sight has now, for the gunner's line ("" for nothing yet, null for a gun with neither), and a number that changes when the line should.</summary>
    private string? LockText(Construct c, int k, Vector3 muzzle, Vector3 fwd, out int key)
    {
        ref var g = ref c.Guns[k];
        key = 0;
        if (g.Sight == SightKind.None && !((g.Effects & GunEffect.Shell) != 0 && g.Shell == ShellKind.Missile))
            return null;
        Construct? t;
        if (g.Sight == SightKind.Seeker)
        {
            if (_seekFrames++ % 20 == 0)
                _seekLock = ConstructOrdnance.Seek(Constructs, c, muzzle, fwd, g.SightReach, g.SightCos, World.Query); // (a look at every body ahead: not each frame)
            t = Constructs.Get(_seekLock);
        }
        else
            t = ConstructOrdnance.Track(Constructs, c, ref g, ConstructWeapons.SeatEye(c, g.Seat), World.Forward(LookYaw, LookPitch), World.Query);
        if (t == null)
            return "no lock";
        var m = (int)Vector3.Distance(t.WorldCom, muzzle) / 10 * 10;
        key = m + 1;
        return $"locked at {m} m";
    }

    private int _bombKey = -1;
    private string _bombLine = "";

    /// <summary>A pilot's or gunner's line for the bomb racks in their reach, and the cross where the next bomb lands as the craft flies now.</summary>
    private string BombHudLine(Player me)
    {
        ref var h = ref SandboxHands.Hand(me.Id);
        if (!h.Seated || Constructs.Get(h.SeatBody) is not { RackCount: > 0 } c || h.SeatPart != c.DriveSeat && h.SeatPart != c.ControlSeat && !ConstructModules.HasTurret(c, h.SeatPart))
            return "";
        var held = 0;
        var first = -1;
        var firstRack = -1;
        Span<ushort> bombs = stackalloc ushort[ConstructOrdnance.MaxHeld];
        for (var k = 0; k < c.RackCount; k++)
        {
            int rack = c.Racks[k].Part;
            if (rack >= c.PartCount || ConstructOrdnance.Held(c, rack, bombs) is not (> 0 and var n))
                continue;
            held += n;
            if (first < 0)
                (first, firstRack) = (bombs[0], rack);
        }
        if (first < 0)
            return "";
        var at = ConstructOrdnance.ReleaseAt(c, firstRack, first);
        var lands = ConstructShells.Fall(at, c.PointVel(at) + c.SegPointVel(c.Parts[first].Seg, at), World.Query, out var land, out var secs);
        ConstructRender.GunnerMarked = lands;
        ConstructRender.GunnerMark = land;
        var tenths = (int)(secs * 10);
        var key = held * 1000 + tenths + (lands ? 0 : 1 << 30) + SandboxKeys.Stamp * 7;
        if (key != _bombKey)
        {
            _bombKey = key;
            _bombLine = SandboxKeys.Line(c.DefOf(first).Name, $"{held} held", lands ? $"lands in {tenths / 10f:0.0} s" : "lands past the map", null);
        }
        return _bombLine;
    }
}
