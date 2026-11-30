using System.Runtime.CompilerServices;

namespace CallOfSlop;

/// <summary>
/// The volumetric clouds' noise volumes (ported from the planet engine, mtdsvvzbff-stack/game-engine src/Planet.Weather/CloudNoise.cs; after Schneider's Nubis): tileable 3D textures baked once at
/// start-up, so the march reads a texel instead of evaluating noise octaves at every sample.
/// <list type="bullet">
/// <item><see cref="Shape"/> (128^3 RGBA): r Perlin-Worley (Perlin fbm made billowy by Worley fbm), g, b, a Worley
/// fbm at 4, 8 and 16 cells a tile, the base shapes and the erosion of their edges;</item>
/// <item><see cref="Detail"/> (32^3 RGB(A)): Worley fbm at 2, 4 and 8 cells, the fine erosion up close;</item>
/// <item><see cref="Curl"/> (32^3 RGB(A), signed around 128): the curl of a Perlin vector potential, a divergence-free
/// swirl that bends the detail into wisps.</item>
/// </list>
/// Every channel wraps (lattice indices are taken modulo the period), so the tile repeats without a seam, and the
/// shape and detail channels are rescaled to mean 0.5 and spread <see cref="Spread"/>, so their mip chains fade to 0.5
/// far away, the same mean the shader's thresholds expect. Deterministic for a seed; slices are baked in parallel.
/// </summary>
public static class CloudNoise
{
    /// <summary>The bake runs in the background mid-game: half the cores at most, so the server tick and the frame keep theirs.</summary>
    private static readonly ParallelOptions Bake = new() { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };

    public const int ShapeN = 128, DetailN = 32, CurlN = 32;
    /// <summary>The standard deviation each shape and detail channel is rescaled to (around a mean of 0.5).</summary>
    public const float Spread = 0.18f;

    /// <summary>The shape volume, x fastest then y then z, four bytes a texel.</summary>
    public static byte[] Shape(int seed)
    {
        const int n = ShapeN;
        var v = new float[n * n * n * 4];
        Parallel.For(0, n, Bake, z =>
        {
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n, w = (y + 0.5f) / n, s = (z + 0.5f) / n;
                    float g = WorleyFbm(u, w, s, 4, seed + 11), b = WorleyFbm(u, w, s, 8, seed + 12), a = WorleyFbm(u, w, s, 16, seed + 13);
                    float p = Math.Clamp(PerlinFbm(u, w, s, 4, 4, seed) * 0.5f + 0.5f, 0, 1);
                    // Perlin-Worley: the Perlin fbm lifted towards one inside the Worley cells (remap(p, 0, 1, worley, 1)),
                    // so the soft Perlin field gets the rounded, heaped look of cumulus.
                    float pw = g + p * (1 - g);
                    int i = ((z * n + y) * n + x) * 4;
                    v[i] = pw; v[i + 1] = g; v[i + 2] = b; v[i + 3] = a;
                }
        });
        return Normalise(v, 4, 4);
    }

    /// <summary>The detail volume, four bytes a texel (a is unused, 128).</summary>
    public static byte[] Detail(int seed)
    {
        const int n = DetailN;
        var v = new float[n * n * n * 4];
        Parallel.For(0, n, Bake, z =>
        {
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n, w = (y + 0.5f) / n, s = (z + 0.5f) / n;
                    int i = ((z * n + y) * n + x) * 4;
                    v[i] = WorleyFbm(u, w, s, 2, seed + 21);
                    v[i + 1] = WorleyFbm(u, w, s, 4, seed + 22);
                    v[i + 2] = WorleyFbm(u, w, s, 8, seed + 23);
                    v[i + 3] = 0.5f;
                }
        });
        return Normalise(v, 4, 3);
    }

    /// <summary>The curl volume: x, y, z of a divergence-free field, as 128 + 127 * c with |c| at most one.</summary>
    public static byte[] Curl(int seed)
    {
        const int n = CurlN, f = 4;
        var v = new float[n * n * n * 4];
        const float h = 0.25f / n; // finite-difference step, in tile units
        Parallel.For(0, n, Bake, z =>
        {
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n, w = (y + 0.5f) / n, s = (z + 0.5f) / n;
                    // The potential (A, B, C) = three Perlin fields; curl = (dC/dy - dB/dz, dA/dz - dC/dx, dB/dx - dA/dy).
                    float dCdy = (P(u, w + h, s, 2) - P(u, w - h, s, 2)), dBdz = (P(u, w, s + h, 1) - P(u, w, s - h, 1));
                    float dAdz = (P(u, w, s + h, 0) - P(u, w, s - h, 0)), dCdx = (P(u + h, w, s, 2) - P(u - h, w, s, 2));
                    float dBdx = (P(u + h, w, s, 1) - P(u - h, w, s, 1)), dAdy = (P(u, w + h, s, 0) - P(u, w - h, s, 0));
                    int i = ((z * n + y) * n + x) * 4;
                    v[i] = dCdy - dBdz; v[i + 1] = dAdz - dCdx; v[i + 2] = dBdx - dAdy; v[i + 3] = 0;
                }
        });
        float max = 1e-9f;
        foreach (float c in v) max = MathF.Max(max, MathF.Abs(c));
        var b = new byte[v.Length];
        for (int i = 0; i < v.Length; i++) b[i] = (byte)Math.Clamp(MathF.Round(128 + 127 * v[i] / max), 0, 255);
        return b;

        float P(float u, float w, float s, int k) => Perlin(u * f, w * f, s * f, f, seed + 31 + k);
    }

    /// <summary>Rescales the first <paramref name="used"/> channels to mean 0.5 and spread <see cref="Spread"/>, and
    /// quantises to bytes (the rest are written as 128).</summary>
    static byte[] Normalise(float[] v, int stride, int used)
    {
        var b = new byte[v.Length];
        int count = v.Length / stride;
        for (int c = 0; c < stride; c++)
        {
            if (c >= used) { for (int i = c; i < v.Length; i += stride) b[i] = 128; continue; }
            double sum = 0, sq = 0;
            for (int i = c; i < v.Length; i += stride) { sum += v[i]; sq += (double)v[i] * v[i]; }
            double mean = sum / count, sd = Math.Sqrt(Math.Max(sq / count - mean * mean, 1e-12));
            float k = (float)(Spread / sd), m = (float)mean;
            for (int i = c; i < v.Length; i += stride)
                b[i] = (byte)Math.Clamp(MathF.Round(255 * (0.5f + (v[i] - m) * k)), 0, 255);
        }
        return b;
    }

    /// <summary>Worley fbm at <paramref name="f"/>, 2f and 4f cells a tile (weights 0.625, 0.25, 0.125), inverted so
    /// the cells' middles are high: round heaps.</summary>
    public static float WorleyFbm(float u, float v, float w, int f, int seed) =>
        0.625f * Worley(u * f, v * f, w * f, f, seed) + 0.25f * Worley(u * 2 * f, v * 2 * f, w * 2 * f, 2 * f, seed + 1)
        + 0.125f * Worley(u * 4 * f, v * 4 * f, w * 4 * f, 4 * f, seed + 2);

    /// <summary>Perlin fbm, <paramref name="octaves"/> doubling from <paramref name="f"/> a tile; about -1..1.</summary>
    public static float PerlinFbm(float u, float v, float w, int f, int octaves, int seed)
    {
        float sum = 0, amp = 1, norm = 0;
        for (int o = 0; o < octaves; o++, f *= 2, amp *= 0.5f)
        {
            sum += amp * Perlin(u * f, v * f, w * f, f, seed + o);
            norm += amp;
        }
        return sum / norm * 1.4f; // a single Perlin octave spans about -0.7..0.7
    }

    /// <summary>1 - the distance to the nearest feature point (one a cell), cells wrapping every
    /// <paramref name="period"/>; 0..1.</summary>
    public static float Worley(float x, float y, float z, int period, int seed)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y), iz = (int)MathF.Floor(z);
        float fx = x - ix, fy = y - iy, fz = z - iz, best = 9;
        for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    uint h = Hash(Wrap(ix + dx, period), Wrap(iy + dy, period), Wrap(iz + dz, period), seed);
                    float px = dx + (h & 1023) / 1023f - fx, py = dy + ((h >> 10) & 1023) / 1023f - fy, pz = dz + ((h >> 20) & 1023) / 1023f - fz;
                    best = MathF.Min(best, px * px + py * py + pz * pz);
                }
        return 1 - MathF.Min(MathF.Sqrt(best), 1);
    }

    /// <summary>Gradient (Perlin) noise with lattice wrapping every <paramref name="period"/>; about -0.7..0.7.</summary>
    public static float Perlin(float x, float y, float z, int period, int seed)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y), iz = (int)MathF.Floor(z);
        float fx = x - ix, fy = y - iy, fz = z - iz;
        float u = Fade(fx), v = Fade(fy), w = Fade(fz);
        int x0 = Wrap(ix, period), x1 = Wrap(ix + 1, period), y0 = Wrap(iy, period), y1 = Wrap(iy + 1, period);
        int z0 = Wrap(iz, period), z1 = Wrap(iz + 1, period);
        float a = Lerp(Grad(x0, y0, z0, fx, fy, fz), Grad(x1, y0, z0, fx - 1, fy, fz), u);
        float b = Lerp(Grad(x0, y1, z0, fx, fy - 1, fz), Grad(x1, y1, z0, fx - 1, fy - 1, fz), u);
        float c = Lerp(Grad(x0, y0, z1, fx, fy, fz - 1), Grad(x1, y0, z1, fx - 1, fy, fz - 1), u);
        float d = Lerp(Grad(x0, y1, z1, fx, fy - 1, fz - 1), Grad(x1, y1, z1, fx - 1, fy - 1, fz - 1), u);
        return Lerp(Lerp(a, b, v), Lerp(c, d, v), w);

        float Grad(int i, int j, int k, float dx, float dy, float dz)
        {
            // One of the twelve cube-edge directions.
            switch (Hash(i, j, k, seed) % 12)
            {
                case 0: return dx + dy; case 1: return -dx + dy; case 2: return dx - dy; case 3: return -dx - dy;
                case 4: return dx + dz; case 5: return -dx + dz; case 6: return dx - dz; case 7: return -dx - dz;
                case 8: return dy + dz; case 9: return -dy + dz; case 10: return dy - dz; default: return -dy - dz;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float Fade(float t) => t * t * t * (t * (t * 6 - 15) + 10);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float Lerp(float a, float b, float t) => a + (b - a) * t;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int Wrap(int i, int p) { i %= p; return i < 0 ? i + p : i; }

    static uint Hash(int x, int y, int z, int seed)
    {
        uint h = (uint)x * 0x8da6b343u ^ (uint)y * 0xd8163841u ^ (uint)z * 0xcb1ab31fu ^ (uint)seed * 0x9e3779b9u;
        h ^= h >> 16; h *= 0x7feb352du; h ^= h >> 15; h *= 0x846ca68bu; h ^= h >> 16;
        return h;
    }
}
