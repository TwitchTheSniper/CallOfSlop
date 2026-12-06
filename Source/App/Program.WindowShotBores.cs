using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The window tool's verb for bores (docs/sandbox/design/capital-battles.md): <c>bore PART[#n] [N] [SIDE]</c> (host) fires N railgun
/// slugs (the Zero Day Railgun's damage and budget) at that part from 80 m out on SIDE (x, -x, y, -y, z or -z of its body; x by
/// default), a metre or two apart, through the server's own bore (<see cref="ConstructBores.Through"/>): its damage, spall, the
/// holes on every PC and the break-up. It says how far each went and how many parts it went through.
/// </summary>
public static unsafe partial class Program
{
    private static bool WsBoreKnown(string action) => action.Split(' ', 2)[0].ToLowerInvariant() is "bore" or "hits" or "blast";

    private static bool WsBoreVerb(Game g, string verb, string arg)
    {
        if (verb == "hits")
            return WsHits(g, arg);
        if (verb == "blast")
            return WsBlastVerb(g, arg);
        if (verb != "bore")
            return false;
        if (!g.IsServer)
        {
            WsFail("bore: host only");
            return true;
        }
        var words = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var side = "x";
        if (words.Count > 1 && words[^1] is "x" or "-x" or "y" or "-y" or "z" or "-z")
        {
            side = words[^1];
            words.RemoveAt(words.Count - 1);
        }
        var n = 1;
        if (words.Count > 1 && int.TryParse(words[^1], out var nn))
        {
            n = Math.Clamp(nn, 1, 200);
            words.RemoveAt(words.Count - 1);
        }
        var name = string.Join(' ', words);
        var (c, part) = WsFind(g, name);
        if (c == null || part < 0)
        {
            WsFail($"bore: no part \"{name}\"");
            return true;
        }
        var gun = ConstructParts.Find("Zero Day Railgun");
        var damage = gun?.GunDamage ?? 900f;
        var budget = gun?.GunPierce is > 0 ? gun.GunPierce : 3000f;
        var axis = side.TrimStart('-') switch { "y" => Vector3.UnitY, "z" => Vector3.UnitZ, _ => Vector3.UnitX } * (side[0] == '-' ? -1 : 1);
        var dir = -Vector3.Transform(axis, c.Rot);
        var right = Vector3.Normalize(Vector3.Cross(dir, MathF.Abs(dir.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var up = Vector3.Cross(right, dir);
        var at = ConstructRender.PartCentre(c, part);
        var w = g.Constructs;
        for (var k = 0; k < n; k++)
        {
            var off = right * ((k % 5) - 2) * 1.5f + up * ((k / 5 % 5) - 2) * 1.5f;
            var from = at + off - dir * 80f;
            if (!w.Raycast(from, dir, 200f, out var hit))
            {
                WsSay($"bore {k}: missed");
                continue;
            }
            var before = ConstructBores.Bored;
            ConstructBores.Through(w, 0, hit, dir, damage, budget, 1100f, 1100f, 0f, (byte)g.LocalId, 0, out var end);
            WsSay($"bore {k}: in at {hit.Body.DefOf(hit.Part).Name}, through {ConstructBores.Bored - before} part(s), {Vector3.Distance(hit.Point, end):0.0} m, entering at {hit.Point.X.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)},{hit.Point.Y.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)},{hit.Point.Z.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)} (for view X,Y,Z | ...)");
        }
        return true;
    }

    /// <summary>
    /// <c>hits PART[#n] [N] [SIDE] [DAMAGE] [through|blast]</c> (host): N marks of the hit list (ConstructHits.cs) on that part's body, as
    /// rounds of DAMAGE (default 60) from 80 m out on SIDE (as <c>bore</c> takes it) would leave them on this PC, a metre or two apart:
    /// "through" marks every face each line crosses, in and out (a round through the ship); "blast" puts a blast of DAMAGE/100 m where
    /// each line meets the body. Looks only: no damage is done.
    /// </summary>
    private static bool WsHits(Game g, string arg)
    {
        if (!g.IsServer)
        {
            WsFail("hits: host only");
            return true;
        }
        var words = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        float eyeAt = 0, eyeSide = 0;
        var eyeWord = words.FirstOrDefault(x => x.StartsWith("eye", StringComparison.Ordinal) && float.TryParse(x[3..].Split(',')[0], System.Globalization.CultureInfo.InvariantCulture, out eyeAt));
        if (eyeWord != null && eyeWord.Split(',') is { Length: 2 } es)
            float.TryParse(es[1], System.Globalization.CultureInfo.InvariantCulture, out eyeSide); // ("eyeD,S": S m to the side as well, for a glancing look along the skin)
        if (eyeWord != null)
            words.Remove(eyeWord); // ("eyeD": the eye put D m out from the part on the side the rounds came from; negative: the far side, looking back)
        var through = words.Remove("through");
        var blast = words.Remove("blast");
        var damage = 60f;
        if (words.Count > 1 && words[^1].StartsWith('d') && float.TryParse(words[^1][1..], System.Globalization.CultureInfo.InvariantCulture, out var dd))
        {
            damage = dd;
            words.RemoveAt(words.Count - 1);
        }
        var side = "x";
        if (words.Count > 1 && words[^1] is "x" or "-x" or "y" or "-y" or "z" or "-z")
        {
            side = words[^1];
            words.RemoveAt(words.Count - 1);
        }
        var n = 1;
        if (words.Count > 1 && int.TryParse(words[^1], out var nn))
        {
            n = Math.Clamp(nn, 1, 200);
            words.RemoveAt(words.Count - 1);
        }
        var name = string.Join(' ', words);
        var (c, part) = WsFind(g, name);
        if (c == null || part < 0)
        {
            WsFail($"hits: no part \"{name}\"");
            return true;
        }
        var axis = side.TrimStart('-') switch { "y" => Vector3.UnitY, "z" => Vector3.UnitZ, _ => Vector3.UnitX } * (side[0] == '-' ? -1 : 1);
        var dir = -Vector3.Transform(axis, c.Rot);
        var right = Vector3.Normalize(Vector3.Cross(dir, MathF.Abs(dir.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var up = Vector3.Cross(right, dir);
        var at = ConstructRender.PartCentre(c, part);
        var w = g.Constructs;
        var now = ConstructRender.Now;
        var before = w.HullHitsAdded;
        for (var k = 0; k < n; k++)
        {
            var off = right * (((k + 2) % 5) - 2) * 1.3f + up * (((k / 5 + 2) % 5) - 2) * 1.3f; // (the first on the part's middle)
            var from = at + off - dir * 80f;
            if (blast)
            {
                if (w.Raycast(from, dir, 200f, out var hit))
                    w.AddBlastHits(hit.Point - dir * 0.3f, damage / 100f, now + k * 1e-3);
                continue;
            }
            var end = from + dir * 200f;
            if (!through && w.Raycast(from, dir, 200f, out var h2))
                end = h2.Point;
            w.AddShotHits(from, end, through, damage, 0.2f, now + k * 1e-3);
        }
        if (eyeWord != null && g.Local is { } me)
        {
            var eye = at - dir * eyeAt + right * eyeSide + up * (MathF.Abs(eyeAt) * 0.15f);
            g.NoclipShot = true;
            me.NoclipWanted = g.NoclipAllowed(me);
            WsEyeTo(g, me, eye);
            g.LookFrame = me.Position;
            var to = at - me.Eye;
            (g.LookYaw, g.LookPitch) = GravityFrames.Curved ? GravityFrames.Angles(me.Position, to) : (MathF.Atan2(to.X, -to.Z), MathF.Asin(Math.Clamp(Vector3.Normalize(to).Y, -1f, 1f)));
            _wsWait = 3;
        }
        int rounds = 0, exits = 0, blasts = 0, bores = 0;
        for (var k = 0; k < w.HullHitCount; k++)
            if (w.HullHits[k].Body != 0)
                _ = w.HullHits[k].Kind switch { HitKind.Blast => blasts++, HitKind.Bore => bores++, _ => w.HullHits[k].Exit ? exits++ : rounds++ };
        WsSay($"hits: {rounds} entries, {exits} exits, {blasts} blasts, {bores} bores; {w.HullHitsAdded - before} added, {w.HullHitCount} in the ring, {w.HullHitsMerged} merged, {w.HullHitWalksDropped} walks dropped; {w.Bodies.Sum(b => b.DentCount)} dents, {ConstructRender.DentMeshes} bands dented ({ConstructRender.LastDentMs:0.0} ms the last)");
        return true;
    }

    /// <summary>
    /// <c>blast PART[#n] [RADIUS] [SIDE]</c> (host): a blast of RADIUS m (9 by default: a 320-damage shell's) just off the skin over that part,
    /// on SIDE of its body as <c>bore</c> takes it, through the server's own <see cref="ConstructWorld.Blast"/> (its damage and its torn hole:
    /// ConstructTorn.cs).
    /// </summary>
    private static bool WsBlastVerb(Game g, string arg)
    {
        if (!g.IsServer)
        {
            WsFail("blast: host only");
            return true;
        }
        var words = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var side = "x";
        if (words.Count > 1 && words[^1] is "x" or "-x" or "y" or "-y" or "z" or "-z")
        {
            side = words[^1];
            words.RemoveAt(words.Count - 1);
        }
        var radius = 9f;
        if (words.Count > 1 && float.TryParse(words[^1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var r))
        {
            radius = Math.Clamp(r, 0.5f, 60f);
            words.RemoveAt(words.Count - 1);
        }
        var name = string.Join(' ', words);
        var (c, part) = WsFind(g, name);
        if (c == null || part < 0)
        {
            WsFail($"blast: no part \"{name}\"");
            return true;
        }
        var axis = side.TrimStart('-') switch { "y" => Vector3.UnitY, "z" => Vector3.UnitZ, _ => Vector3.UnitX } * (side[0] == '-' ? -1 : 1);
        var dir = -Vector3.Transform(axis, c.Rot);
        var at = ConstructRender.PartCentre(c, part);
        var w = g.Constructs;
        if (!w.Raycast(at - dir * 80f, dir, 200f, out var hit))
        {
            WsFail("blast: nothing on that side");
            return true;
        }
        var torn = ConstructTorn.Torn;
        var centre = hit.Point - dir * 0.3f;
        w.Blast(centre, radius, 320f * radius * radius / 81f);
        w.AddBlastHits(centre, radius, ConstructRender.Now); // (its soot, as a CFire blast event lays it on every PC: ConstructHits.cs)
        WsSay($"blast: {radius:0.0} m at {hit.Body.DefOf(hit.Part).Name}, {ConstructTorn.Torn - torn} torn hole(s) queued");
        return true;
    }
}
