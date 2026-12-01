namespace CallOfSlop;

/// <summary>
/// A river's white water (<see cref="Audio.WhiteWater"/>): two mono loops. The roar of a fall: deep noise (under about
/// 1.5 kHz, most of it a few hundred Hz) that swells slowly as the curtain thickens and thins, with a hiss of spray over
/// it. The rush of rapids: a brighter band (a few hundred Hz to 3 kHz) full of gurgles, short resonant bubbles of
/// random pitch that pop and ring out. Each loop's last half second is crossfaded into its first so it loops without a
/// seam. Made once, off the main thread, the first time either is heard.
/// </summary>
public static partial class Synth
{
    /// <summary>The loops' length, seconds.</summary>
    public const float WaterSeconds = 8f;

    /// <summary>The falls' roar: mono, 16-bit, <see cref="Audio.SampleRate"/>.</summary>
    public static short[] WaterRoar()
    {
        const int rate = Audio.SampleRate;
        var n = (int)(WaterSeconds * rate);
        var fade = rate / 2;
        var raw = new float[n + fade];
        var seed = 0x7F4A7C15u;
        float lp1 = 0, lp2 = 0, lp3 = 0, hp = 0, hiss = 0;
        for (var i = 0; i < n + fade; i++)
        {
            seed ^= seed << 13;
            seed ^= seed >> 17;
            seed ^= seed << 5;
            var w = seed * (1f / uint.MaxValue) * 2f - 1f;
            var t = (double)i / n;
            var swell = (float)(0.8 + 0.12 * Math.Sin(Math.Tau * 3 * t) + 0.08 * Math.Sin(Math.Tau * 7 * t + 1.1));
            lp1 += (w - lp1) * 0.12f;
            lp2 += (lp1 - lp2) * 0.12f;
            lp3 += (lp2 - lp3) * 0.06f;
            hp += (w - hp) * 0.5f;
            hiss += (w - hp - hiss) * 0.3f;
            raw[i] = (lp2 * 2.2f + lp3 * 2.8f) * swell + hiss * 0.12f;
        }
        return LoopMono(raw, n, fade, 0.75f);
    }

    /// <summary>The rapids' rush: mono, 16-bit, <see cref="Audio.SampleRate"/>.</summary>
    public static short[] WaterRush()
    {
        const int rate = Audio.SampleRate;
        var n = (int)(WaterSeconds * rate);
        var fade = rate / 2;
        var raw = new float[n + fade];
        var seed = 0x1B873593u;
        float lp1 = 0, lp2 = 0, hp = 0;
        // The gurgles: a few ringing bubbles at once, each a damped sine whose pitch rises as it pops.
        Span<float> ph = stackalloc float[6];
        Span<float> f = stackalloc float[6];
        Span<float> env = stackalloc float[6];
        for (var i = 0; i < n + fade; i++)
        {
            seed ^= seed << 13;
            seed ^= seed >> 17;
            seed ^= seed << 5;
            var w = seed * (1f / uint.MaxValue) * 2f - 1f;
            lp1 += (w - lp1) * 0.3f;
            lp2 += (lp1 - lp2) * 0.3f;
            hp += (lp2 - hp) * 0.03f;
            var v = (lp2 - hp) * 1.1f;
            if ((seed & 0x1FF) < 2)
            {
                var b = (int)((seed >> 9) % 6);
                f[b] = 300f + ((seed >> 12) & 0x3FF) * 1.1f;
                env[b] = 0.25f + 0.35f * ((seed >> 22) & 0xFF) / 255f;
                ph[b] = 0;
            }
            for (var b = 0; b < 6; b++)
            {
                if (env[b] < 1e-4f)
                    continue;
                ph[b] += MathF.Tau * f[b] / rate;
                f[b] *= 1.00004f;
                v += MathF.Sin(ph[b]) * env[b];
                env[b] *= 0.9985f;
            }
            raw[i] = v;
        }
        return LoopMono(raw, n, fade, 0.7f);
    }

    /// <summary>A mono loop's tail crossfaded into its head (equal power), scaled to a safe peak.</summary>
    private static short[] LoopMono(float[] raw, int n, int fade, float level)
    {
        var mixd = new float[n];
        for (var i = 0; i < n; i++)
        {
            var v = raw[i];
            if (i < fade)
            {
                var a = (float)i / fade;
                v = v * MathF.Sqrt(a) + raw[n + i] * MathF.Sqrt(1f - a);
            }
            mixd[i] = v;
        }
        var peak = 1e-6f;
        foreach (var v in mixd)
            peak = MathF.Max(peak, MathF.Abs(v));
        var scale = level / peak * short.MaxValue;
        var pcm = new short[n];
        for (var i = 0; i < n; i++)
            pcm[i] = (short)Math.Clamp(mixd[i] * scale, short.MinValue, short.MaxValue);
        return pcm;
    }
}
