using System.Numerics;
using CallOfSlop.Space;

namespace CallOfSlop;

public static partial class DesignCheck
{
    /// <summary>
    /// <c>--design-check NAME --ascent [--map Tangle] [--to "Caledon Highport"] [--station-orbit M]</c> (brief S, 2026-12-05: the starter
    /// shuttle must climb out of Tangle and reach the Highport): a headless host on the planetoid, the design built on the ground at the pole
    /// and flown from its helm as a player flies it: Shift climbs out of the bubble (Shift and W once past half the climb), then W in space
    /// until the orbit's lowest point is a kilometre up. It logs the time, height and fuel of each stretch, works out the litres a metre a
    /// second from the burn in space, and the fuel the rest of the trip takes on paper: out of the planetoid's pull and down a Hohmann
    /// transfer round its primary to the station's orbit (<c>--station-orbit</c> m over the primary, default 40 km, the Grafter start's
    /// Highport), and in. Fails when it can't get out, can't make orbit, or the tank can't cover the trip with a quarter to spare.
    /// </summary>
    private static int Ascent(Run run, string what, string hash)
    {
        string Arg(string flag, string dflt)
        {
            var i = Array.FindIndex(run.Args, a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));
            return i >= 0 && i + 1 < run.Args.Length ? run.Args[i + 1] : dflt;
        }
        void Say(string s) => Console.WriteLine($"[ascent] {s}");
        var mapName = Arg("--map", "Tangle");
        var stationOrbit = float.TryParse(Arg("--station-orbit", "40000"), System.Globalization.CultureInfo.InvariantCulture, out var so) ? so : 40_000f;
        SavePaths.UseFolder(Path.Combine(Path.GetTempPath(), $"CallOfSlop-ascent-{Environment.ProcessId}"), "ascent check");
        StarSystems.Reload();
        if (Maps.Find(mapName) is not { Planetoid: { } pl } map)
        {
            run.Fail($"--ascent: no planetoid map {mapName}");
            return run.Fails;
        }
        map.RestoreProps();
        World.SetMap(map);
        const ushort port = 26593;
        using var server = new Game(NetPeer.Host(port, 4), new Audio(), "Host", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id, bots: 0, mapId: map.Id) { MapVoteEnabled = false };
        server.Mode = GameMode.Sandbox;
        server.WorldAttach(Game.WorldNew("Ascent Check", map, survival: true));
        var now = 0.0;
        void Step(double seconds)
        {
            const double dt = 0.05;
            for (var t = 0.0; t < seconds; t += dt)
            {
                now += dt;
                server.Update(now, dt);
            }
        }
        Step(1.0);
        for (var wait = 0; wait < 80 && server.Phase != MatchPhase.Playing; wait++)
            Step(0.25);
        if (server.Local is not { } me || server.Space?.Flight is not { } flight)
        {
            run.Fail($"--ascent: no host player ({server.Local != null}) or no space ({server.Space != null}; is the map a body of a star system?), phase {server.Phase}");
            return run.Fails;
        }
        me.ImmuneUntil = now + 1e6;
        server.RequestRespawn();
        for (var wait = 0; wait < 40 && !me.Alive; wait++)
            Step(0.1);
        me.Eva |= Eva.Suit; // (a suit: the check is the ship's climb, not the crew's air)
        me.SuitAir = Eva.SuitSeconds;
        foreach (var c0 in server.Constructs.Bodies.ToList())
            server.Constructs.Remove(c0);
        server.Constructs.KeepShipDesign(hash);
        var bp = DesignParts.BlueprintOf(hash, what);
        var centre = pl.Center;
        var edge = server.SpaceEdge;
        var pad = pl.GroundUnder(centre + new Vector3(20, (float)pl.Radius + 400, 20));
        var ship = ConstructBuild.Build(server.Constructs, bp, pad + new Vector3(0, 4f, 0), Quaternion.Identity, out var why);
        if (ship == null)
        {
            run.Fail($"--ascent: the design didn't build on {mapName}: {why}");
            return run.Fails;
        }
        ship.Rebuild();
        var seat = -1;
        for (var i = 0; i < ship.PartCount && seat < 0; i++)
            if (ship.Parts[i].D.Role == PartRole.Seat && ship.Parts[i].D.Name == "Bridge Helm")
                seat = i;
        if (seat < 0)
        {
            run.Fail("--ascent: no Bridge Helm on the body");
            return run.Fails;
        }
        ref var hand = ref server.SandboxHands.Hand(me.Id);
        hand.SeatBody = ship.Id;
        hand.SeatPart = (ushort)seat;
        ship.Parts[seat].SitterPlus1 = (byte)(me.Id + 1);
        ship.Driver = me.Id;
        ship.DriverSeat = seat;
        ship.Wake();
        Step(4.0);
        var fuel0 = ship.Fuel;
        var mass = ship.Mass;
        var g = (float)(flight.System.Bodies[server.Space!.Bubble.Body].SurfaceGravity);
        Say($"{what} on {mapName}'s ground: {mass / 1000:0.0} t, {fuel0:0} L, {ship.ThrusterCount} jets, gravity {g:0.0} m/s2, the sky's edge {(edge - pl.Radius) / 1000:0.0} km up");

        // ---- Out of the bubble: Shift, then Shift and W ---------------------------------------------------------------------
        float Up() => Vector3.Distance(ship.WorldCom, centre) - (float)pl.Radius;
        var h0 = Up();
        var flown = 0.0;
        server.HeldButtons = Buttons.Sprint;
        for (; flown < 600 && ship.SpaceShip == 0; flown += 0.25)
        {
            if (Up() - h0 > 200f)
                server.HeldButtons = Buttons.Sprint | Buttons.Forward;
            Step(0.25);
            if (Math.Abs(flown % 30) < 0.01 && flown > 0)
                Say($"  {flown:0} s: {Up():0} m up, {ship.Vel.Length():0} m/s, {ship.Fuel:0} L");
        }
        server.HeldButtons = Buttons.None;
        var fuelOut = ship.Fuel;
        Say($"out of the bubble: {(ship.SpaceShip != 0 ? "yes" : "NO")} after {flown:0} s, {Up():0} m up, {ship.Vel.Length():0} m/s, {fuel0 - fuelOut:0} L burnt");
        if (ship.SpaceShip == 0)
        {
            run.Fail($"--ascent: it didn't climb out of {mapName}'s bubble in {flown:0} s ({Up():0} m up)");
            return run.Fails;
        }

        // ---- Into orbit: W along the level heading until the low point clears the ground by a kilometre ---------------------
        var body = server.Space.Bubble.Body;
        var mu = flight.System.Bodies[body].Mu;
        double Low(int i)
        {
            flight.Ships.RelativeOf(i, out _, out var r, out var v);
            var en = v.LengthSquared / 2 - mu / r.Length;
            var hh = Vec3d.Cross(r, v).Length;
            var ecc = Math.Sqrt(Math.Max(0, 1 + 2 * en * hh * hh / (mu * mu)));
            return hh * hh / mu / (1 + ecc) - pl.Radius;
        }
        double Speed(int i)
        {
            flight.Ships.RelativeOf(i, out _, out _, out var v);
            return v.Length;
        }
        var si = flight.Ships.IndexOfId(ship.SpaceShip);
        var v0 = si >= 0 ? Speed(si) : 0;
        var fuelBurn0 = ship.Fuel;
        server.HeldButtons = Buttons.Forward;
        var burnt = 0.0;
        for (; burnt < 600 && ship.SpaceShip != 0 && flight.Ships.IndexOfId(ship.SpaceShip) is var bi and >= 0 && Low(bi) < 1000; burnt += 0.05)
            Step(0.05);
        server.HeldButtons = Buttons.None;
        Step(1.0);
        si = flight.Ships.IndexOfId(ship.SpaceShip);
        if (si < 0)
        {
            run.Fail($"--ascent: it fell back in after {burnt:0} s of W in space");
            return run.Fails;
        }
        var low = Low(si);
        // The litres a metre a second: a clean 10 s of W along the way it goes, measured (the burn into orbit can be a second or none).
        // (the change of velocity less gravity's, the pull averaged over the two ends: the thrust's own metres a second)
        var v1 = Speed(si);
        var fuel1 = ship.Fuel;
        flight.Ships.RelativeOf(si, out _, out var ra, out var va);
        var ta = flight.Ships.Time;
        server.HeldButtons = Buttons.Forward;
        Step(10.0);
        server.HeldButtons = Buttons.None;
        Step(1.0);
        si = flight.Ships.IndexOfId(ship.SpaceShip);
        var dvBurn = 0.0;
        if (si >= 0)
        {
            flight.Ships.RelativeOf(si, out _, out var rb, out var vb);
            var span = (flight.Ships.Time.Ns - ta.Ns) * 1e-9;
            Vec3d Pull(Vec3d r) => r * (-mu / (r.Length * r.Length * r.Length));
            dvBurn = (vb - va - (Pull(ra) + Pull(rb)) * (0.5 * span)).Length;
        }
        var litresBurn = fuel1 - ship.Fuel;
        var orbitBurnt = fuelBurn0 - fuel1;
        var perMs = dvBurn > 1 ? litresBurn / dvBurn : double.NaN;
        Say($"orbit: W for {burnt:0} s ({orbitBurnt:0} L), low point {low / 1000:0.00} km, {v1:0} m/s round {flight.System.Bodies[body].Name}; then 10 s of W: {litresBurn:0} L for {dvBurn:0} m/s ({perMs:0.000} L a m/s)");
        if (low < 900 || si < 0)
        {
            run.Fail($"--ascent: W didn't put it in orbit (low point {low:0} m)");
            return run.Fails;
        }

        // ---- The rest on paper: out of the pull, a Hohmann transfer round the primary, and in to the station's orbit ---------
        var bodies = flight.System.Bodies;
        var primary = bodies[body].Parent;
        var toGo = 0.0;
        if (primary >= 0 && bodies[primary].Mu > 0)
        {
            var muP = bodies[primary].Mu;
            var r1 = bodies[body].Orbit.A;
            var r2 = bodies[primary].Radius + stationOrbit;
            var at = 2 / (r1 + r2);
            var vTransferFar = Math.Sqrt(muP * (2 / r1 - at));
            var vTransferNear = Math.Sqrt(muP * (2 / r2 - at));
            var vInf = Math.Abs(Math.Sqrt(muP / r1) - vTransferFar);
            var rNow = pl.Radius + Math.Max(low, 1000);
            var escape = Math.Sqrt(vInf * vInf + 2 * mu / rNow) - Math.Sqrt(mu / rNow);
            var capture = Math.Abs(vTransferNear - Math.Sqrt(muP / r2));
            toGo = escape + capture;
            Say($"on paper to a {stationOrbit / 1000:0} km orbit of {bodies[primary].Name}: out of {bodies[body].Name}'s pull {escape:0} m/s (v-inf {vInf:0}), match the station's orbit {capture:0} m/s; {toGo:0} m/s");
        }
        var need = (fuel0 - fuel1) + toGo * perMs;
        var share = fuel0 > 0 ? need / fuel0 : double.PositiveInfinity;
        Say($"fuel: {fuel0 - fuel1:0} L to orbit, about {toGo * perMs:0} L for the rest: {need:0} of {fuel0:0} L ({share * 100:0}% of the tank)");
        if (!(share <= 0.75))
            run.Fail($"--ascent: the trip takes {share * 100:0}% of the tank (at most 75%, a quarter to spare)");
        Console.WriteLine(run.Fails == 0 ? "[design] check: passed" : $"[design] check: {run.Fails} failure(s)");
        return run.Fails;
    }
}
