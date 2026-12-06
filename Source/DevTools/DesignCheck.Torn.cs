using System.Numerics;

namespace CallOfSlop;

public static partial class DesignCheck
{
    /// <summary>
    /// <c>--design-check NAME --torn [--shots N] [--blasts N]</c>: torn holes (damage look brief D: ConstructTorn.cs, DesignParts.Torn.cs) on the
    /// spawned body. N railgun slugs bored through it side to side (ConstructBores.Through: each skin they cross torn, in and out), N shell
    /// blasts just off its other side (ConstructWorld.Blast), the holes cut as the game cuts them (ConstructBores.Step), then: how many skins were
    /// torn, how many holes go in and how many come out (by the hole's way against the body's middle), merges, the longest key against
    /// ConstructParts.MaxRuntimeName, every torn key parsed back, and what cutting cost.
    /// </summary>
    private static void Torn(Run run)
    {
        var c = run.Body;
        var w = run.World;
        var shots = int.Parse(ArgOf(run, "--shots", "6"), System.Globalization.CultureInfo.InvariantCulture);
        var blasts = int.Parse(ArgOf(run, "--blasts", "3"), System.Globalization.CultureInfo.InvariantCulture);
        var side = Vector3.Transform(Vector3.UnitX, c.Rot);
        var along = Vector3.Transform(Vector3.UnitZ, c.Rot);
        var mid = c.WorldCom;
        var span = MathF.Max(2f, c.Radius * 0.6f);
        var queued0 = ConstructTorn.Torn;
        var cutMs0 = DesignParts.CutMs;
        var gun = ConstructParts.Find("Zero Day Railgun");
        var damage = gun?.GunDamage ?? 900f;
        var budget = gun?.GunPierce is > 0 ? gun.GunPierce : 3000f;
        var through = 0;
        for (var k = 0; k < shots; k++)
        {
            var at = mid + along * (span * ((k + 0.5f) / Math.Max(1, shots) - 0.5f));
            var dir = -side;
            if (!w.Raycast(at - dir * 80f, dir, 200f, out var hit, only: c))
                continue;
            ConstructBores.Through(w, 0, hit, dir, damage, budget, 1100f, 1100f, 0f, 255, 0, out var end);
            if (Vector3.Dot(end - mid, dir) > 0)
                through++;
        }
        var blasted = 0;
        for (var k = 0; k < blasts; k++)
        {
            var at = mid + along * (span * ((k + 0.5f) / Math.Max(1, blasts) - 0.5f)) + Vector3.UnitY * 0.5f;
            var dir = side;
            if (!w.Raycast(at - dir * 80f, dir, 200f, out var hit, only: c))
                continue;
            w.Blast(hit.Point - dir * 0.3f, 9f, 320f);
            blasted++;
        }
        var queued = ConstructTorn.Torn - queued0;
        for (var tick = 0L; tick < 20_000 && w.HolesWaiting.Count > 0; tick += ConstructBores.HoleEvery)
            ConstructBores.Step(w, tick);
        int parts = 0, holes = 0, ins = 0, outs = 0, longest = 0, badKeys = 0;
        var biggest = 0f;
        foreach (var body in w.Bodies.ToArray())
        for (var i = 0; i < body.PartCount; i++)
        {
            var c2 = body;
            var d = c2.DefOf(i);
            var cuts = DesignParts.CutsOf(d);
            var any = false;
            Freeform.PartWorld(c2, i, out var pos, out var rot);
            foreach (var h in cuts)
            {
                if (!h.Torn)
                    continue;
                any = true;
                holes++;
                biggest = MathF.Max(biggest, h.HalfW);
                var hp = pos + Vector3.Transform(h.Origin, rot);
                if (Vector3.Dot(Vector3.Transform(h.Dir, rot), hp - mid) < 0)
                    ins++;
                else
                    outs++;
            }
            if (!any)
                continue;
            parts++;
            longest = Math.Max(longest, d.Name.Length);
            if (ConstructParts.Find(d.Name) is not { } back || back.Name != d.Name)
                badKeys++;
        }
        if (ArgOf(run, "--torn-shot", "") is { Length: > 0 } shotDir)
            TornShots(w, shotDir);
        Console.WriteLine($"[torn] {w.Bodies.Count} bodies after (the ship and what broke off it)");
        Console.WriteLine($"[torn] {shots} slug(s) ({through} through the far side), {blasted} blast(s): {queued} tear(s) queued, {holes} torn hole(s) in {parts} part(s), {ins} going in, {outs} coming out; biggest {biggest * 200:0} cm across");
        Console.WriteLine($"[torn] longest torn key {longest} of {ConstructParts.MaxRuntimeName} characters; cutting took {DesignParts.CutMs - cutMs0:0.0} ms in all");
        if (holes == 0)
            run.Fail("nothing was torn");
        if (shots > 0 && through > 0 && (ins == 0 || outs == 0))
            run.Fail("slugs went through, but the holes don't go both in and out");
        if (badKeys > 0)
            run.Fail($"{badKeys} torn key(s) don't read back");
        if (longest > ConstructParts.MaxRuntimeName)
            run.Fail("a torn key is past MaxRuntimeName");
    }

    /// <summary>
    /// <c>--torn-shot DIR</c>: close pictures of the first torn holes, from the side the round came from and from the side it went on to, by
    /// a small software rasteriser over the cut element's own look (vertex colours, flat light; the container's GL draws no design hull). For
    /// checking the look; not the game's renderer.
    /// </summary>
    private static void TornShots(ConstructWorld w, string dir)
    {
        Directory.CreateDirectory(dir);
        var holes = new List<(ConstructPartDef D, DesignParts.Look L, HullHoles.Hole H)>();
        foreach (var body in w.Bodies)
            for (var i = 0; i < body.PartCount; i++)
                if (DesignParts.LookOf(body.DefOf(i)) is { } l)
                    foreach (var h in DesignParts.CutsOf(body.DefOf(i)))
                        if (h.Torn)
                            holes.Add((body.DefOf(i), l, h));
        // (the biggest first, then one of each size: a blast's and a slug's)
        holes.Sort((x, y) => y.H.W.CompareTo(x.H.W));
        var shown = 0;
        var lastW = -1;
        foreach (var (d, l, h) in holes)
        {
            if (shown >= 4 || h.W == lastW && shown >= 2)
                continue;
            lastW = h.W;
            var near = 0f;
            if (DesignParts.CutSpan(d, h with { Torn = false }, out var n0, out _))
                near = n0;
            var centre = h.Origin + h.Dir * near;
            var r = h.HalfW;
            var side = Vector3.Normalize(Vector3.Cross(h.Dir, h.Up));
            foreach (var (name, eyeDir) in new[] { ("from", -h.Dir * 0.9f + h.Up * 0.35f + side * 0.25f), ("past", h.Dir * 0.9f + h.Up * 0.35f - side * 0.25f) })
            {
                var file = Path.Combine(dir, $"torn{shown}_{name}.png");
                TornRender(l, centre, Vector3.Normalize(eyeDir) * r * 4.2f, r * 3.2f, file);
                Console.WriteLine($"[torn] picture {file}: {DesignParts.ShownName(d)}, {r * 200:0} cm across, looking {(name == "from" ? "the way the round came from" : "from the side it went on to")}");
            }
            shown++;
        }
    }

    private static void TornRender(DesignParts.Look l, Vector3 centre, Vector3 eyeOff, float crop, string file)
    {
        const int size = 640;
        var eye = centre + eyeOff;
        var fwd = Vector3.Normalize(centre - eye);
        var up0 = MathF.Abs(fwd.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX;
        var right = Vector3.Normalize(Vector3.Cross(fwd, up0));
        var up = Vector3.Cross(right, fwd);
        var focal = size / 2f / MathF.Tan(0.45f);
        var rgb = new byte[size * size * 3];
        for (var k = 0; k < rgb.Length; k += 3)
            (rgb[k], rgb[k + 1], rgb[k + 2]) = ((byte)150, (byte)170, (byte)190);
        var depth = new float[size * size];
        Array.Fill(depth, float.MaxValue);
        var sun = Vector3.Normalize(-fwd * 0.6f + up * 0.7f - right * 0.4f);
        Span<Vector3> sp = stackalloc Vector3[3];
        Span<Vector3> col = stackalloc Vector3[3];
        for (var t = 0; t + 2 < l.Vertices; t += 3)
        {
            var inside = false;
            for (var k = 0; k < 3; k++)
            {
                var v = new Vector3(l.Pos[(t + k) * 3], l.Pos[(t + k) * 3 + 1], l.Pos[(t + k) * 3 + 2]);
                inside |= Vector3.Distance(v, centre) < crop;
                var rel = v - eye;
                var z = Vector3.Dot(rel, fwd);
                sp[k] = new Vector3(size / 2f + Vector3.Dot(rel, right) * focal / MathF.Max(z, 0.01f), size / 2f - Vector3.Dot(rel, up) * focal / MathF.Max(z, 0.01f), z);
                var c = l.Colour[t + k];
                col[k] = new Vector3(c & 0xff, c >> 8 & 0xff, c >> 16 & 0xff) / 255f;
            }
            if (!inside || sp[0].Z < 0.02f || sp[1].Z < 0.02f || sp[2].Z < 0.02f)
                continue;
            var nrm = new Vector3(l.Normal[t * 3], l.Normal[t * 3 + 1], l.Normal[t * 3 + 2]);
            var lit = 0.35f + 0.65f * MathF.Abs(Vector3.Dot(nrm, sun));
            var a = sp[0];
            var b = sp[1];
            var cc = sp[2];
            var area = (b.X - a.X) * (cc.Y - a.Y) - (b.Y - a.Y) * (cc.X - a.X);
            if (MathF.Abs(area) < 1e-6f)
                continue;
            int x0 = Math.Max(0, (int)MathF.Min(a.X, MathF.Min(b.X, cc.X))), x1 = Math.Min(size - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, cc.X))));
            int y0 = Math.Max(0, (int)MathF.Min(a.Y, MathF.Min(b.Y, cc.Y))), y1 = Math.Min(size - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, cc.Y))));
            for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    var w0 = ((b.X - px) * (cc.Y - py) - (b.Y - py) * (cc.X - px)) / area;
                    var w1 = ((cc.X - px) * (a.Y - py) - (cc.Y - py) * (a.X - px)) / area;
                    var w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0)
                        continue;
                    var z = w0 * a.Z + w1 * b.Z + w2 * cc.Z;
                    var di = y * size + x;
                    if (z >= depth[di])
                        continue;
                    depth[di] = z;
                    var c = Vector3.Clamp((col[0] * w0 + col[1] * w1 + col[2] * w2) * lit, Vector3.Zero, Vector3.One);
                    rgb[di * 3] = (byte)(c.X * 255);
                    rgb[di * 3 + 1] = (byte)(c.Y * 255);
                    rgb[di * 3 + 2] = (byte)(c.Z * 255);
                }
        }
        MapKit.PngWriter.Write(file, size, size, rgb);
    }

    private static string ArgOf(Run run, string flag, string fallback)
    {
        var i = Array.FindIndex(run.Args, a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < run.Args.Length ? run.Args[i + 1] : fallback;
    }
}
