namespace CallOfSlop;

/// <summary>
/// The ground's marks from its features, for its colour (Tangle terrain variety, Sean 2026-12-01): how wet a place is
/// (a sea's shore, a gorge's floor) and how much scree lies there (a karst tower's skirt, a gorge wall's foot). They are
/// functions of the direction and height alone, like the height, so every page, the dug tops and the map picture agree.
/// TerrainData.ColourOf turns them into mud, darker wet ground and speckled broken rock.
/// </summary>
public sealed partial class Planetoid
{
    /// <summary>
    /// The features that leave marks (seas holding water, rifts that cut down, karst fields), in order; none unless the
    /// world's surface asks for marks (its <c>wetDark</c> or <c>scree</c>), so other worlds keep their look.
    /// </summary>
    [NotBaked]
    private Placed[]? _marks;

    private Placed[] Marking => _marks ??= Surface.WetDark <= 0 && Surface.Scree == null ? [] : PlacedFeatures.Where(p => p.Local && (p.F.Type == "sea" && p.Flag || p.F.Type == "rift" && p.A > 0 || p.F.Type == "karst" || p.F.Type == "river" || p.F.Type == "outcrops")).ToArray();

    /// <summary>A sea's wet shore: up to this many metres over its water.</summary>
    private const double WetShore = 12;

    /// <summary>
    /// How wet the ground is at unit direction (x, y, z), height <paramref name="h"/> (0 dry to 1 soaked), and how much
    /// scree lies on it (0 to 1; ColourOf shows it only on gentle ground). A river's banks are wet up its shelf
    /// (PlanetoidRivers.cs).
    /// </summary>
    public void GroundMarks(double x, double y, double z, double h, out float wet, out float scree)
    {
        double w = 0, sc = 0;
        foreach (var p in Marking)
        {
            var c = x * p.Dx + y * p.Dy + z * p.Dz;
            if (c <= p.CosReach)
                continue;
            switch (p.F.Type)
            {
                case "sea":
                {
                    var above = h - p.G;
                    if (above <= 0 || above >= WetShore) // (the water itself is the sea's own colour: SeaTint)
                        break;
                    var sw = SeaWeight(p, x, y, z, Math.Acos(Math.Clamp(c, -1, 1)) * Radius, out _);
                    w = Math.Max(w, (1 - TerrainGen.Smoothstep(above / WetShore)) * Math.Min(sw * 3, 1));
                    break;
                }
                case "rift":
                {
                    Local(p, x, y, z, c, out var lx, out var lz, out _);
                    RiftMarks(p, lx, lz, ref w, ref sc);
                    break;
                }
                case "river":
                    RiverMarks(p, x, y, z, h, ref w);
                    break;
                case "outcrops": // (broken rock round and on each outcrop)
                {
                    Local(p, x, y, z, c, out var lx, out var lz, out var d);
                    if (d >= p.R + p.E)
                        break;
                    Outcrops(p, lx, lz, out var core);
                    sc = Math.Max(sc, core * 0.85 * (d <= p.R ? 1 : 1 - TerrainGen.Smoothstep((d - p.R) / p.E)));
                    break;
                }
                case "karst":
                {
                    Local(p, x, y, z, c, out var lx, out var lz, out var d);
                    if (d >= p.R + p.E)
                        break;
                    var fade = d <= p.R ? 1 : 1 - TerrainGen.Smoothstep((d - p.R) / p.E);
                    sc = Math.Max(sc, KarstFoot(p, lx, lz) * fade);
                    break;
                }
            }
        }
        wet = (float)w;
        scree = (float)sc;
    }

    /// <summary>Local ground coordinates round a placed feature's centre, as <see cref="HeightOver"/> works them out.</summary>
    private void Local(Placed p, double x, double y, double z, double c, out double lx, out double lz, out double d)
    {
        double tx = x - c * p.Dx, ty = y - c * p.Dy, tz = z - c * p.Dz;
        var s = Math.Sqrt(tx * tx + ty * ty + tz * tz);
        var ang = Math.Atan2(s, c);
        d = ang * Radius;
        lx = lz = 0;
        if (s > 1e-12)
        {
            var k = ang * Radius / s;
            lx = (tx * p.Ex + ty * p.Ey + tz * p.Ez) * k;
            lz = -(tx * p.Nx + ty * p.Ny + tz * p.Nz) * k;
        }
    }

    /// <summary>
    /// A gorge (the rift in <see cref="Apply"/>): its floor wet, wettest in the middle, and scree in a band at the walls'
    /// foot, from a little out on the floor to a third of the way up the side. Shallow cuts (under 15 m) stay dry.
    /// </summary>
    private static void RiftMarks(Placed p, double lx, double lz, ref double wet, ref double scree)
    {
        if (p.A < 15)
            return;
        double north = -lz, along = lx * p.Sin + north * p.Cos, across = lx * p.Cos - north * p.Sin;
        var end = (p.B - Math.Abs(along)) / (p.C * 2);
        if (end <= 0)
            return;
        if (p.E > 0)
            across += p.E * Noise3(along / p.G, 0.5, 0.5, p.J);
        var a = Math.Abs(across);
        if (a >= p.C)
            return;
        var ends = end >= 1 ? 1 : TerrainGen.Smoothstep(end);
        double edge = p.D * p.C, side = (1 - p.D) * p.C;
        // Wet: the whole floor, fading over the side's lowest fifth.
        var wv = a <= edge ? 1 : 1 - TerrainGen.Smoothstep((a - edge) / Math.Max(side * 0.2, 1));
        wet = Math.Max(wet, wv * ends * (a <= edge ? 0.75 + 0.25 * (1 - a / Math.Max(edge, 1)) : 0.75));
        // Scree: up from 15% of the side out on the floor to the foot, then out to a third of the way up.
        var u = (a - edge) / Math.Max(side, 1);
        var sv = u < 0 ? TerrainGen.Smoothstep(Math.Clamp((u + 0.15) / 0.2, 0, 1)) : 1 - TerrainGen.Smoothstep(Math.Clamp((u - 0.05) / 0.3, 0, 1));
        scree = Math.Max(scree, sv * ends);
    }

    /// <summary>
    /// The scree on a karst field's tower skirts (as <see cref="Karst"/> and <see cref="KarstHeight"/> place them): full at
    /// a wall's foot, thinning out to the skirt's end. Only the nine cells round the point are asked.
    /// </summary>
    private static double KarstFoot(Placed p, double lx, double lz)
    {
        var cell = p.G;
        var ix = (int)Math.Floor(lx / cell);
        var iz = (int)Math.Floor(lz / cell);
        double best = 0;
        for (var dx = -1; dx <= 1; dx++)
            for (var dz = -1; dz <= 1; dz++)
            {
                int a = ix + dx, b = iz + dz;
                if ((Hash3(a, b, 10, p.J) + 1) * 0.5 >= p.D)
                    continue;
                var rw = p.C * (1 + 0.3 * Hash3(a, b, 13, p.J));
                var span = rw * KarstSpan / 1.3;
                var mx = (a + 0.5 + 0.5 * Hash3(a, b, 11, p.J)) * cell;
                var mz = (b + 0.5 + 0.5 * Hash3(a, b, 12, p.J)) * cell;
                double rx = lx - mx, rz = lz - mz;
                var r2 = rx * rx + rz * rz;
                if (r2 >= span * span)
                    continue;
                var ang = Math.Atan2(rz, rx);
                var phase = Hash3(a, b, 15, p.J);
                var flute = 1 + 0.1 * Math.Sin(5 * ang + phase * 6) + 0.05 * Math.Sin(9 * ang + phase * 11);
                var t = Math.Sqrt(r2) / (rw * flute);
                if (t < 0.9 || t >= 1.75)
                    continue;
                best = Math.Max(best, t < 1.1 ? 1 : 1 - TerrainGen.Smoothstep((t - 1.1) / 0.65));
            }
        return best;
    }
}
