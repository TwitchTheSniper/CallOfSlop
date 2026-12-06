using System.Numerics;

namespace CallOfSlop;

public static partial class DesignCheck
{
    /// <summary>
    /// <c>--design-check NAME --windows</c>: each pane of glass out of a compartment (a hull window's or a room's glass, the air's Glass ways)
    /// met by a ray from inside its room out through its middle and by one from outside back in: both must meet that glass first (a round stops on
    /// it, cracks it and wears it down), and its part must have colliders (a person can't walk through it). Then the first pane is shot
    /// out: it shatters, a ray from inside passes where it was, and its room vents in space (Sean, 2026-12-06: windows had no collision).
    /// </summary>
    private static void Windows(Run run)
    {
        var c = run.Body;
        var world = run.World;
        if (c.RoomAir is not { } R)
        {
            run.Fail("the body has no compartments");
            return;
        }
        var L = R.L;
        DesignAirLeaks.Wait(L);
        var seen = new HashSet<int>();
        int panes = 0, inOk = 0, outOk = 0, solid = 0;
        (int Part, int Comp, Vector3 Pin, Vector3 Dir, float Reach)? first = null;
        for (var i = 0; i < L.Ways.Length; i++)
        {
            var w = L.Ways[i];
            if (w.Kind != AirWayKind.Glass || w.B >= 0 || !R.WayNamed[i] || R.WayPart[i] < 0 || L.GlassSeen is { } gs && !gs[i] || !seen.Add(R.WayPart[i]))
                continue;
            var gp = R.WayPart[i];
            var d = c.DefOf(gp);
            c.WorldFrame(c.Parts[gp].Seg, out var q, out var t);
            c.PartBounds(gp, out var mn, out var mx);
            var gl = c.ToLocal(t + Vector3.Transform((mn + mx) * 0.5f, q));
            // A spot well inside its room: its middle moved in from the box's nearest point to the pane.
            var best = float.MaxValue;
            var pin = Vector3.Zero;
            foreach (var (bmin, bmax, _) in L.Rooms[w.A].Boxes)
            {
                var near = Vector3.Clamp(gl, bmin, bmax);
                var dd = Vector3.DistanceSquared(near, gl);
                if (dd < best)
                    (best, pin) = (dd, Vector3.Lerp(near, (bmin + bmax) * 0.5f, 0.3f));
            }
            var span = gl - pin;
            var reach = span.Length();
            if (reach < 0.02f)
                continue;
            var dir = span / reach;
            // (the middle of its biggest slab, along its face outward: the face nearest the way out of the room)
            if (d.Hulls is { Length: > 0 } ph)
            {
                var turn = Quaternion.Conjugate(c.Rot) * q * Rot24.Quat(c.Parts[gp].Rot);
                var h0 = ph[0];
                var mid = Vector3.Zero;
                foreach (var v in h0.V)
                    mid += v;
                mid /= h0.V.Length;
                gl = c.ToLocal(t + Vector3.Transform(Vector3.Transform(mid, Rot24.Quat(c.Parts[gp].Rot)) + c.Parts[gp].Pos, q));
                // (its biggest face, turned to face out of the room)
                var (nb, na) = (dir, -1f);
                for (var f = 0; f + 1 < h0.FaceStart.Length; f++)
                {
                    var area = Vector3.Zero;
                    var v0 = h0.V[h0.FaceIdx[h0.FaceStart[f]]];
                    for (var k = h0.FaceStart[f] + 1; k + 1 < h0.FaceStart[f + 1]; k++)
                        area += Vector3.Cross(h0.V[h0.FaceIdx[k]] - v0, h0.V[h0.FaceIdx[k + 1]] - v0);
                    if (area.Length() > na)
                        (na, nb) = (area.Length(), Vector3.Transform(h0.N[f], turn));
                }
                dir = Vector3.Normalize(Vector3.Dot(nb, dir) < 0 ? -nb : nb);
                if (run.Has("--trace"))
                {
                    var nn = Vector3.Transform(dir, Quaternion.Conjugate(turn));
                    var self = h0.Ray(mid - nn * 0.3f, nn, 1f, out var sd, out _);
                    Console.WriteLine($"[windows]   trace part {gp}: slab mid {mid:0.00} n {nn:0.00} pos {c.Parts[gp].Pos:0.00} rot {c.Parts[gp].Rot} seg {c.Parts[gp].Seg}; own ray {self} {sd:0.00}; bounds {mn:0.00}..{mx:0.00}; {ph.Length} slabs, faces {h0.N.Length}");
                }
            }
            var dw = Vector3.Transform(dir, c.Rot);
            panes++;
            var hulls = d.Hulls?.Length ?? 0;
            if (hulls > 0)
                solid++;
            // (from just inside the pane, in its reveal: a spot deep in the room may stand in a cabinet or a fitting)
            pin = gl - dir * MathF.Min(0.3f, reach);
            reach = Vector3.Distance(gl, pin);
            var fromIn = world.Raycast(c.ToWorld(pin), dw, reach + 0.5f, out var hi, only: c) ? hi.Part == gp ? "glass" : $"part {hi.Part} {DesignParts.ShownName(c.DefOf(hi.Part))} at {hi.Distance:0.00} of {reach:0.00} m" : "nothing";
            var fromOut = world.Raycast(c.ToWorld(gl + dir * 1.5f), -dw, 1.8f, out var ho, only: c) ? ho.Part == gp ? "glass" : $"part {ho.Part} {DesignParts.ShownName(c.DefOf(ho.Part))} at {ho.Distance:0.00} m" : "nothing";
            if (fromIn != "glass")
            {
                // (a pane on a shoulder over its room's box is seen from the room, not square on: from the spot in the room to its middle)
                var deep = Vector3.Zero;
                foreach (var (bmin, bmax, _) in L.Rooms[w.A].Boxes)
                    if (Vector3.DistanceSquared(Vector3.Clamp(gl, bmin, bmax), gl) <= best + 1e-4f)
                        deep = Vector3.Lerp(Vector3.Clamp(gl, bmin, bmax), (bmin + bmax) * 0.5f, 0.3f);
                var aim = gl - deep;
                if (aim.Length() > 0.02f && world.Raycast(c.ToWorld(deep), Vector3.Transform(Vector3.Normalize(aim), c.Rot), aim.Length() + 0.5f, out var h2, only: c))
                    fromIn = h2.Part == gp ? "glass" : fromIn + $" (from the room: part {h2.Part} {DesignParts.ShownName(c.DefOf(h2.Part))} at {h2.Distance:0.00} of {aim.Length():0.00} m)";
            }
            inOk += fromIn == "glass" ? 1 : 0;
            outOk += fromOut == "glass" ? 1 : 0;
            Console.WriteLine($"[windows] {w.Name} part {gp} ({d.Name}, {d.Health:0} hp, {hulls} hulls) out of {L.Rooms[w.A].Name}: from inside {fromIn}; from outside {fromOut}");
            first ??= (gp, w.A, pin, dir, reach);
        }
        Console.WriteLine($"[windows] {panes} panes: {solid} with colliders, {inOk} met from inside, {outOk} from outside");
        if (panes == 0)
            return;
        if (solid < panes || inOk < panes || outOk < panes)
            run.Fail("a window's glass has no collider or isn't met as glass");
        // The first shot out, in space.
        var (part, comp, from, way, len) = first!.Value;
        ShipRooms.TestOutside = 0;
        (world.PlayerSpots[0], world.PlayerSpotCount) = (c.WorldCom, 1);
        for (var s = 0; s < 2 * World.TickRate; s++)
            world.Step(World.Query, World.TickDt);
        var before = R.Pressure(comp);
        var parts = c.PartCount;
        world.DamagePart(c, part, 1e5f, out _, raw: true);
        if (c.PartCount != parts - 1)
            run.Fail("the shot-out pane didn't go");
        if (world.Shattered.Count == 0)
            run.Fail("the pane didn't shatter");
        if (world.Raycast(c.ToWorld(from), Vector3.Transform(way, c.Rot), len + 0.05f, out var after, only: c))
            run.Fail($"a ray from inside still meets part {after.Part} {DesignParts.ShownName(c.DefOf(after.Part))} at {after.Distance:0.00} of {len:0.00} m where the pane was");
        ShipRooms.Wake(c);
        for (var s = 0; s < 5 * World.TickRate; s++)
            world.Step(World.Query, World.TickDt);
        var vented = R.Pressure(comp);
        Console.WriteLine($"[windows] pane shot out: {L.Rooms[comp].Name} {before:0.000} -> {vented:0.000} atm in 5 s");
        if (vented > before * 0.9f)
            run.Fail("the room didn't vent through the broken window");
        ShipRooms.TestOutside = null;
    }
}
