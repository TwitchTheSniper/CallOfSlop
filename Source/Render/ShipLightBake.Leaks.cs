using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// How well a baked grid lights the design's own surfaces (<c>--design-check NAME --light-bake --leaks</c>): each still triangle's
/// middle is read as the design shader reads it (Lighting.Glsl ShipRead: the grid a cell and a half off the surface, trilinear, the
/// baked direction's face term) and compared with the lamps traced straight to the surface (each lamp's own strip light and face, past
/// rays from a centimetre off it). A surface the grid lights where no lamp can reach it is a leak (light through a wall, or out of a
/// window onto the skin round it); one the lamps light where the grid gives little is a dark patch (Sean's Grafter S, 2026-12-05).
/// </summary>
public static partial class ShipLightBake
{
    /// <summary>One surface sample: where, its normal, the grid's light there as the shader reads it and the traced light (luminance, before the frame's strength), and any lamp's light a few cm off it whatever way it faces.</summary>
    public readonly record struct Probe(Vector3 At, Vector3 N, float Grid, float Traced, float Seen, int Piece);

    /// <summary>The still pieces' triangles' middles (no glass, no lamp faces, none under <paramref name="minArea"/> m2), read both ways.</summary>
    public static List<Probe> Probes(Ship ship, Snapshot s, float minArea = 1e-3f)
    {
        var pts = new List<(Vector3 P, Vector3 N, int K)>();
        for (var k = 0; k < s.Still.Count; k++)
        {
            var (look, q, t, _, shown) = s.Still[k];
            if (!shown)
                continue;
            for (var v = 0; v + 2 < look.Vertices; v += 3)
            {
                if (!Occludes(look, v))
                    continue;
                var a = P(v);
                var b = P(v + 1);
                var c = P(v + 2);
                if (Vector3.Cross(b - a, c - a).Length() * 0.5f < minArea)
                    continue;
                var n = Vector3.Zero;
                for (var j = 0; j < 3; j++)
                    n += new Vector3(look.Normal[(v + j) * 3], look.Normal[(v + j) * 3 + 1], look.Normal[(v + j) * 3 + 2]);
                if (n.LengthSquared() < 1e-8f)
                    continue;
                var nn = Vector3.Normalize(Vector3.Transform(n, q));
                pts.Add(((a + b + c) / 3f, nn, k));
                if (Vector3.Cross(b - a, c - a).Length() * 0.5f >= 0.02f)
                {
                    // (a big triangle: three more points, towards its corners, so a strip of light along one edge shows)
                    pts.Add((a * (4f / 6f) + (b + c) / 6f, nn, k));
                    pts.Add((b * (4f / 6f) + (a + c) / 6f, nn, k));
                    pts.Add((c * (4f / 6f) + (a + b) / 6f, nn, k));
                }
            }

            Vector3 P(int i) => t + Vector3.Transform(new Vector3(look.Pos[i * 3], look.Pos[i * 3 + 1], look.Pos[i * 3 + 2]), q);
        }
        var occ = new Occluders(ship.Still, ship.Doors, ship.Glass, 0f); // (the lamps' light stops at the glass itself)
        var off = ship.Grid.Cell * 1.5f; // (Renderer.Design.cs: ShipGridGpu.Offset)
        var res = new Probe[pts.Count];
        Parallel.For(0, pts.Count, i =>
        {
            var (p, n, k) = pts[i];
            if (occ.Blocked(p + n * 0.005f, p + n * 0.3f))
            {
                res[i] = new Probe(p, n, 0f, 0f, 0f, -1); // (a surface with another close in front of it: hidden, or a corner's: not read)
                return;
            }
            var grid = 0f;
            if (SampleLight(ship, p + n * off, out var rgb, out var dir))
            {
                var one = MathF.Min(dir.Length(), 1f);
                var face = Lerp(0.6f, MathF.Max(Vector3.Dot(n, dir / MathF.Max(one, 1e-3f)) * 0.8f + 0.2f, 0f), one);
                grid = Luma(rgb) * face;
            }
            var traced = 0f;
            var at = p + n * 0.01f;
            long rays = 0;
            for (var li = 0; li < ship.Lamps.Length; li++)
            {
                if (ship.Eff[li] == Vector3.Zero || !Reaches(ship.Lamps[li], at, 0f))
                    continue;
                var lamp = ship.Lamps[li] with { Colour = ship.Lamps[li].Colour * ship.Eff[li] };
                if (!Light(lamp, at, out var col, out var ld))
                    continue;
                var face = MathF.Max(Vector3.Dot(n, ld) * 0.8f + 0.2f, 0f);
                if (face <= 0f)
                    continue;
                var vis = Visible(lamp, at, occ, ref rays);
                traced += Luma(col) * face * vis;
            }
            // (seen: any lamp light at all a few cm off it, whatever way it faces: none means only a leak can light it)
            var seen = 0f;
            var st = p + n * 0.03f;
            for (var li = 0; li < ship.Lamps.Length && seen <= 0f; li++)
            {
                if (ship.Eff[li] == Vector3.Zero || !Reaches(ship.Lamps[li], st, 0f))
                    continue;
                var lamp = ship.Lamps[li] with { Colour = ship.Lamps[li].Colour * ship.Eff[li] };
                if (Light(lamp, st, out var col, out _))
                    seen += Luma(col) * Visible(lamp, st, occ, ref rays);
            }
            res[i] = new Probe(p, n, grid, traced, seen, k);
        });
        return [.. res];

        static float Lerp(float a, float b, float t) => a + (b - a) * t;
        static float Luma(Vector3 c) => (c.X + c.Y + c.Z) / 3f;
    }
}
