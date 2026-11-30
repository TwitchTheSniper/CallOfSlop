namespace CallOfSlop;

/// <summary>
/// The tropical rain's sounds (<see cref="Audio.Rain"/>, <see cref="Audio.Thunder"/>). The rain: a stereo loop of a soft
/// roar (noise through a broad band, a few hundred Hz to a few kHz: millions of drops far and near) under a patter of
/// near drops (short bright ticks, each side its own); the last half second crossfaded into the first so it loops
/// without a seam. Thunder: three claps (near: a crack then the boom and the roll; a mid roll; a far low rumble), each a
/// burst of noise through a low-pass with a train of swells, the sound of a channel kilometres long reaching you a
/// piece at a time. Made once, off the main thread, the first time each is heard.
/// </summary>
public static partial class Synth
{
    /// <summary>The rain loop's length, seconds.</summary>
    public const float RainSeconds = 10f;

    /// <summary>The rain loop: interleaved stereo, 16-bit, <see cref="Audio.SampleRate"/>.</summary>
    public static short[] Rain()
    {
        const int rate = Audio.SampleRate;
        var n = (int)(RainSeconds * rate);
        var fade = rate / 2;
        var raw = new float[2 * (n + fade)];
        for (var ch = 0; ch < 2; ch++)
        {
            var seed = 0xA341316Cu ^ (uint)(ch * 0x85EBCA6B + 5);
            float lp1 = 0, lp2 = 0, hp = 0, tick = 0, tickLp = 0;
            var tickEnv = 0f;
            for (var i = 0; i < n + fade; i++)
            {
                seed ^= seed << 13;
                seed ^= seed >> 17;
                seed ^= seed << 5;
                var w = seed * (1f / uint.MaxValue) * 2f - 1f;
                var t = (double)i / n;
                var swell = (float)(0.85 + 0.1 * Math.Sin(Math.Tau * (2 * t) + ch) + 0.05 * Math.Sin(Math.Tau * (5 * t) + 0.3));
                // The roar: a broad band, 300 Hz to 4 kHz.
                lp1 += (w - lp1) * 0.42f;
                lp2 += (lp1 - lp2) * 0.42f;
                hp += (lp2 - hp) * 0.04f;
                var roar = (lp2 - hp) * 0.9f * swell;
                // Near drops: a tick now and then, a few milliseconds of bright noise.
                if ((seed & 0x3FF) < 3)
                    tickEnv = 0.4f + 0.6f * ((seed >> 10) & 0xFF) / 255f;
                tickEnv *= 0.993f;
                tick = w * tickEnv;
                tickLp += (tick - tickLp) * 0.6f;
                raw[2 * i + ch] = roar + (tick - tickLp) * 0.35f;
            }
        }
        return LoopPcm(raw, n, fade, 0.7f);
    }

    /// <summary>Three thunder claps (near, mid, far), each interleaved stereo, 16-bit.</summary>
    public static short[][] Thunder() => [Clap(0, 6.5f), Clap(1, 8f), Clap(2, 9f)];

    private static short[] Clap(int kind, float seconds)
    {
        const int rate = Audio.SampleRate;
        var n = (int)(seconds * rate);
        var raw = new float[2 * n];
        // The swells: a few for a far roll, more for a near one, each a piece of the channel reaching you.
        var swells = kind == 0 ? 9 : kind == 1 ? 7 : 5;
        var cut = kind == 0 ? 0.06f : kind == 1 ? 0.03f : 0.015f; // (the further, the lower: the air takes the treble)
        for (var ch = 0; ch < 2; ch++)
        {
            var seed = 0x2545F491u ^ (uint)(kind * 0x9E3779B9 + ch * 77 + 1);
            float lp1 = 0, lp2 = 0, lp3 = 0, hp = 0;
            Span<float> at = stackalloc float[9];
            Span<float> size = stackalloc float[9];
            var rs = 0x51ED27u + (uint)kind * 131;
            for (var s = 0; s < swells; s++)
            {
                rs = rs * 1664525u + 1013904223u;
                at[s] = (s == 0 ? 0.02f : 0.15f + (rs >> 8) / 16777216f * (seconds * 0.55f)) + ch * 0.01f;
                rs = rs * 1664525u + 1013904223u;
                size[s] = s == 0 ? 1f : 0.35f + 0.6f * (rs >> 8) / 16777216f;
            }
            for (var i = 0; i < n; i++)
            {
                seed ^= seed << 13;
                seed ^= seed >> 17;
                seed ^= seed << 5;
                var w = seed * (1f / uint.MaxValue) * 2f - 1f;
                var t = (float)i / rate;
                var env = 0f;
                for (var s = 0; s < swells; s++)
                {
                    var a = t - at[s];
                    if (a > 0)
                        env += size[s] * (1f - MathF.Exp(-a / 0.04f)) * MathF.Exp(-a / (0.5f + 0.25f * s));
                }
                env *= 1f - MathF.Min(MathF.Max(t - seconds * 0.75f, 0f) / (seconds * 0.25f), 1f); // (out to silence by the end)
                lp1 += (w - lp1) * cut;
                lp2 += (lp1 - lp2) * cut;
                lp3 += (lp2 - lp3) * cut * 0.5f;
                var boom = lp2 * 6f + lp3 * 9f;
                var v = boom * env;
                if (kind == 0 && t < 0.25f)
                {
                    // The crack of a stroke close by: bright noise for a few tenths of a second.
                    hp += (w - hp) * 0.2f;
                    v += (w - hp) * 1.6f * MathF.Exp(-t / 0.06f) * (1f - MathF.Exp(-t / 0.003f));
                }
                raw[2 * i + ch] = v;
            }
        }
        var peak = 1e-6f;
        foreach (var v in raw)
            peak = MathF.Max(peak, MathF.Abs(v));
        var scale = 0.9f / peak * short.MaxValue;
        var pcm = new short[raw.Length];
        for (var i = 0; i < pcm.Length; i++)
            pcm[i] = (short)Math.Clamp(raw[i] * scale, short.MinValue, short.MaxValue);
        return pcm;
    }

    /// <summary>A loop's tail crossfaded into its head (equal power: noise against noise), scaled to a safe peak.</summary>
    private static short[] LoopPcm(float[] raw, int n, int fade, float level)
    {
        var mixd = new float[2 * n];
        for (var i = 0; i < n; i++)
            for (var ch = 0; ch < 2; ch++)
            {
                var v = raw[2 * i + ch];
                if (i < fade)
                {
                    var a = (float)i / fade;
                    v = v * MathF.Sqrt(a) + raw[2 * (n + i) + ch] * MathF.Sqrt(1f - a);
                }
                mixd[2 * i + ch] = v;
            }
        var peak = 1e-6f;
        foreach (var v in mixd)
            peak = MathF.Max(peak, MathF.Abs(v));
        var scale = level / peak * short.MaxValue;
        var pcm = new short[2 * n];
        for (var i = 0; i < pcm.Length; i++)
            pcm[i] = (short)Math.Clamp(mixd[i] * scale, short.MinValue, short.MaxValue);
        return pcm;
    }
}
