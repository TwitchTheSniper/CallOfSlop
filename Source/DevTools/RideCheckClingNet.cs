using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--ride-check [BLUEPRINT] --cling --net [--speed V] [--turn DEG/S] [--lag MS]</c>: a real host and a joined client in one process. The client
/// sits in a Shell Control Chair and wakes in a Spider Shell (the frame with <c>"surface": "any"</c>, ConstructRideCling.cs), the host
/// sets it down in the ship, drives the ship along its nose and turning ("spider drive" of the window tool), and the client walks four
/// ways with its own keys for 4 s each; then the ship burns 2 g and 5 g away from its feet. It reports the faces each side walked on,
/// the client's prediction against the host (its feet in the ship's frame, its up), and the tear-offs on both sides.
/// </summary>
public static partial class RideCheck
{
    private static int ClingNet(Map yard, string name, float speed, float turn, int lag)
    {
        const ushort port = 26613;
        var clock = Stopwatch.StartNew();
        var now = 0.0;
        void Pump(Game s, Game c, double seconds, Action? each = null)
        {
            var until = clock.Elapsed.TotalSeconds + seconds;
            while (clock.Elapsed.TotalSeconds < until)
            {
                var t = clock.Elapsed.TotalSeconds;
                var dt = Math.Clamp(t - now, 0.001, 0.1);
                now = t;
                s.Update(now, dt);
                c.Update(now, dt);
                each?.Invoke();
                Thread.Sleep(2);
            }
        }
        var saves = Path.Combine(Path.GetTempPath(), $"CallOfSlop-cling-net-{Environment.ProcessId}");
        SavePaths.UseFolder(saves, "cling net check");
        using var server = new Game(NetPeer.Host(port, 4), new Audio(), "Host", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id, bots: 0, mapId: (byte)Array.IndexOf(Maps.All, yard)) { MapVoteEnabled = false };
        server.Mode = GameMode.Sandbox;
        using var a = new Game(NetPeer.Join("127.0.0.1", port), new Audio(), "Client", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id);
        Pump(server, a, 1.5);
        for (var wait = 0; wait < 40 && server.Phase != MatchPhase.Playing; wait++)
            Pump(server, a, 0.25);
        Pump(server, a, 0.5);
        if (a.LocalId == byte.MaxValue || !server.Players.TryGetValue(a.LocalId, out var sp))
        {
            Console.WriteLine("cling --net: the client didn't join");
            return 1;
        }
        if (!sp.Alive)
            server.SelfTestRespawn(sp, now);
        var w = server.Constructs;
        // The ship, a Spider Shell and a chair on its channel beside the client.
        var at = sp.Position + new Vector3(30, 0, 0);
        var bp = ConstructBuild.FindBlueprint(name);
        var ship = bp == null ? null : ConstructBuild.BuildOnGround(w, bp, ConstructWorld.Ground(World.Query, at.X, at.Z), 0, out _);
        var shellDef = ConstructParts.Find("Spider Shell");
        var chairDef = ConstructParts.Find("Shell Control Chair");
        if (ship == null || shellDef == null || chairDef == null)
        {
            Console.WriteLine($"cling --net: no {name}, Spider Shell or Shell Control Chair");
            return 1;
        }
        ship.Rebuild();
        Construct Put(ConstructPartDef d, Vector3 off)
        {
            var c = w.Create(ConstructWorld.Ground(World.Query, sp.Position.X + off.X, sp.Position.Z + off.Z), Quaternion.Identity)!;
            w.AddPart(c, d, Vector3.Zero, 0);
            c.Frozen = true;
            c.Rebuild();
            w.StructureDirty.Add(c.Id);
            return c;
        }
        var shell = Put(shellDef, new Vector3(-3, 0, 2));
        var chair = Put(chairDef, new Vector3(1.2f, 0, 0));
        Pump(server, a, 1.5);
        a.SandboxSend(CActKind.Use, body: chair.Id, part: 0);
        for (var wait = 0; wait < 20 && !(sp.InShell && a.Local is { InShell: true }); wait++)
            Pump(server, a, 0.25);
        if (!sp.InShell || !ShellFrames.Clings(sp.ShellFrame) || a.Local is not { } me)
        {
            Console.WriteLine($"cling --net: the client didn't wake in the Spider (host: in shell {sp.InShell}, frame {sp.ShellFrame}; shell body {shell.Id} live {w.IsLive(shell)}; notice \"{a.SandboxNotice}\")");
            return 1;
        }
        if (lag > 0)
            Console.WriteLine($"cling --net: simulating {lag} ms and 1% loss on the client: {a.Net.SimulateBadNetwork(lag, lag / 5, 1f)}");
        // Set down on a deck inside, then the ship lifted and driven.
        var spots = Spots(ship, 4);
        if (spots.Count == 0)
        {
            Console.WriteLine($"cling --net: no standing spot in {name}");
            return 1;
        }
        sp.Teleport(ship.ToWorld(spots[spots.Count / 2].Item2) + Vector3.UnitY * 0.05f);
        Pump(server, a, 1.5);
        Game.SpiderTest = new Game.SpiderTestDrive { Body = ship.Id };
        ConstructEdits.Unfreeze(w, ship);
        ship.Pinned = false;
        ship.Pos += Vector3.UnitY;
        ship.Dirty = true;
        Pump(server, a, 0.5);
        (Game.SpiderTest.Speed, Game.SpiderTest.Turn) = (speed, turn);
        Console.WriteLine($"cling --net {name}: client {a.LocalId} in the {ShellFrames.Of(sp.ShellFrame).Name}, on body {sp.Sim.RideBody} (the ship is {ship.Id}), ship at {speed:0.0} m/s turning {turn * 180 / MathF.PI:0} deg/s");
        var homeUp = ConstructRide.UpFor(ship, Vector3.UnitY);
        string Face(Vector3 up) => up == Vector3.Zero ? "none" : Vector3.Dot(Vector3.Normalize(up), homeUp) is var d && d > 0.7f ? "floor" : d < -0.7f ? "ceiling" : "wall";
        var facesHost = new HashSet<string>();
        var facesClient = new HashSet<string>();
        int samples = 0, off = 0, upOff = 0, tornHost = 0, tornClient = 0, frameless = 0;
        var worst = 0f;
        int fixes = 0, bigFixes = 0;
        var worstFix = 0f;
        var lastFix = -1f;
        var tornIn = new int[3];
        var phase = 0;
        void Watch()
        {
            if (a.LastCorrection != lastFix)
            {
                lastFix = a.LastCorrection;
                if (lastFix > 0.05f)
                    fixes++;
                if (lastFix > 0.25f)
                    bigFixes++;
                worstFix = MathF.Max(worstFix, lastFix);
            }
            if (sp.Sim.RideBody != ship.Id)
            {
                frameless++;
                return;
            }
            facesHost.Add(Face(sp.Sim.RideUp));
            if (me.Sim.RideBody == ship.Id)
            {
                facesClient.Add(Face(me.Sim.RideUp));
                samples++;
                var d = Vector3.Distance(me.Sim.RideLocal, sp.Sim.RideLocal);
                worst = MathF.Max(worst, d);
                if (d > 0.3f)
                    off++;
                if (Vector3.Dot(Vector3.Normalize(me.Sim.RideUp), Vector3.Normalize(sp.Sim.RideUp)) < 0.9f)
                    upOff++;
            }
            if ((sp.Sim.Cling & ConstructRide.ClingTorn) != 0)
            {
                tornHost++;
                tornIn[phase]++;
            }
            if ((me.Sim.Cling & ConstructRide.ClingTorn) != 0)
                tornClient++;
        }
        for (var k = 0; k < 4; k++)
        {
            a.LookYaw = World.WrapAngle(a.LookYaw + MathF.PI * 0.5f);
            a.LookPitch = 0f;
            a.HeldButtons = Buttons.Forward;
            Pump(server, a, 4, Watch);
        }
        a.HeldButtons = Buttons.None;
        Pump(server, a, 1, Watch);
        var walked = $"faces host {string.Join("/", facesHost)}, client {string.Join("/", facesClient)}";
        foreach (var (g, ph) in new[] { (2f, 1), (5f, 2) })
        {
            phase = ph;
            var away = sp.Sim.RideUpW != Vector3.Zero ? Vector3.Normalize(sp.Sim.RideUpW) : Vector3.UnitY;
            Game.SpiderTest.Burn = -away * (g * ShipGravity.G / ShipGravity.FeltPerMover);
            Game.SpiderTest.BurnTicks = World.TickRate;
            Console.WriteLine($"  burn {g:0} g off its {Face(sp.Sim.RideUp)}");
            var n = 0;
            Pump(server, a, 2.5, () =>
            {
                Watch();
                if (Trace && n++ % 10 == 0)
                    Console.WriteLine($"     felt {(sp.Sim.RideFeltOn ? sp.Sim.RideFelt : Vector3.Zero):0.0} up {sp.Sim.RideUp:0.00} grounded {sp.Sim.Grounded} cling {sp.Sim.Cling} body {sp.Sim.RideBody} local {sp.Sim.RideLocal:0.00} rvel {sp.Sim.RideVel:0.00} air {sp.Sim.RideAir} ship vel {ship.Vel:0.0} accel {ship.Accel:0.0} felt {ship.Felt:0.0}");
            });
            // (the burn's speed is kept: taken away in a tick, it would be a crash that throws the rider off, ConstructRide's CrashAccel)
        }
        Game.SpiderTest = default;
        Console.WriteLine($"  {walked}; prediction: {samples} samples, {off} over 0.3 m off the host's feet (worst {worst:0.00} m), {upOff} with another up; client corrections over 5 cm {fixes}, over 25 cm {bigFixes} (worst {worstFix:0.00} m); torn on the host {tornHost} ticks (2 g {tornIn[1]}, 5 g {tornIn[2]}, walking {tornIn[0]}), on the client {tornClient}; off the ship {frameless} samples; ends on body {sp.Sim.RideBody}");
        var faults = (tornIn[0] > 0 || tornIn[1] > 0 ? 1 : 0) + (samples == 0 || bigFixes > 3 ? 1 : 0);
        Console.WriteLine($"ride check --cling --net: {faults} fault(s)");
        try
        {
            Directory.Delete(saves, true);
        }
        catch (IOException)
        {
        }
        return faults;
    }
}
