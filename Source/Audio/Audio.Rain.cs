using Brutal.Numerics;
using Brutal.OpenAlApi;

namespace CallOfSlop;

/// <summary>
/// The tropical rain's sound (<see cref="RainStorm"/>, <see cref="Synth.Rain"/>, <see cref="Synth.Thunder"/>): the rain
/// as one looping stereo source round the listener, louder as it pours and drumming dull on the roof when you are under
/// one (the EFX low-pass), and thunder from a small pool of its own, each clap its distance behind its flash (the
/// weather sends it when the sound has come that far), quieter and duller the further it rolls. Both on the Weather row
/// of the mixer under the Effects volume. The sounds are made off the main thread the first time they are heard.
/// </summary>
public sealed partial class Audio
{
    private AlSource _rainSource;
    private AlBuffer _rainBuffer;
    private Task<short[]>? _rainPcm;
    private bool _rainPlaying, _rainBroken;
    private readonly AlSource[] _thunderSources = new AlSource[3];
    private readonly AlBuffer[] _thunderBuffers = new AlBuffer[3];
    private Task<short[][]>? _thunderPcm;
    private int _thunderNext;

    /// <summary>The rain for this frame: <paramref name="level"/> how hard it rains (0 stops it), <paramref name="outside"/> how much you are out in it.</summary>
    public void Rain(float level, float outside)
    {
        if (!Enabled || _rainBroken)
            return;
        var mix = Mix.Gain(MixBus.Weather);
        var gain = MathF.Pow(level, 0.8f) * (0.35f + 0.65f * outside) * 0.75f * EffectsVolume * DeafenGain;
        if (gain < 0.002f || mix <= 0f)
        {
            RainStop();
            return;
        }
        try
        {
            if (_rainBuffer.IsNull())
            {
                _rainPcm ??= Task.Run(Synth.Rain);
                if (!_rainPcm.IsCompleted)
                    return;
                var pcm = _rainPcm.Result;
                _rainBuffer = Al.GenBuffer();
                _rainBuffer.SetData(AlFormat.Stereo16, System.Runtime.InteropServices.MemoryMarshal.AsBytes(pcm.AsSpan()), SampleRate);
                _rainSource = Al.GenSource();
                _rainSource.SourceRelative = true;
                _rainSource.Position = new float3(0, 0, 0);
                _rainSource.RolloffFactor = 0f;
                _rainSource.Looping = true;
                _rainSource.Buffer = _rainBuffer;
            }
            var (g, cap) = VoiceGain(gain, mix);
            _rainSource.MaxGain = cap;
            _rainSource.Gain = g;
            _rainSource.Pitch = 0.92f + 0.12f * level; // (heavier rain: bigger drops, a deeper roar as well as more of it)
            if (EfxEnabled)
            {
                _lowpass.GainHf = (0.12f + 0.88f * outside * outside) * DeafenHf; // (under a roof: the drumming on it)
                _rainSource.DirectFilter = _lowpass;
            }
            if (!_rainPlaying || _rainSource.State != AlSourceState.Playing)
            {
                _rainSource.Play();
                _rainPlaying = true;
            }
        }
        catch (Exception ex)
        {
            _rainBroken = true;
            Console.WriteLine($"[rain] no rain sound: {ex.Message}");
        }
    }

    /// <summary>The rain off (fair weather, or the menus).</summary>
    public void RainStop()
    {
        if (!_rainPlaying)
            return;
        _rainSource.Stop();
        _rainPlaying = false;
    }

    /// <summary>A clap of thunder heard now from a flash <paramref name="distance"/> m away (<paramref name="ground"/>: a stroke to the ground cracks close by).</summary>
    public void Thunder(float distance, float energy, bool ground)
    {
        if (!Enabled || _rainBroken)
            return;
        var mix = Mix.Gain(MixBus.Weather);
        var gain = energy * MathF.Min(1f, 1400f / MathF.Max(distance, 200f)) * EffectsVolume * DeafenGain;
        if (gain < 0.01f || mix <= 0f)
            return;
        try
        {
            _thunderPcm ??= Task.Run(Synth.Thunder);
            if (!_thunderPcm.IsCompleted)
                return; // (the first claps while the sound is made go unheard)
            if (_thunderBuffers[0].IsNull())
            {
                var pcm = _thunderPcm.Result;
                for (var i = 0; i < _thunderBuffers.Length; i++)
                {
                    _thunderBuffers[i] = Al.GenBuffer();
                    _thunderBuffers[i].SetData(AlFormat.Stereo16, System.Runtime.InteropServices.MemoryMarshal.AsBytes(pcm[i].AsSpan()), SampleRate);
                    _thunderSources[i] = Al.GenSource();
                    _thunderSources[i].SourceRelative = true;
                    _thunderSources[i].Position = new float3(0, 0, 0);
                    _thunderSources[i].RolloffFactor = 0f;
                }
            }
            // Near (under 1.5 km): the crack and the boom; further: the long roll, the furthest the lowest.
            var kind = ground && distance < 1500f ? 0 : distance < 5000f ? 1 : 2;
            var src = _thunderSources[_thunderNext];
            _thunderNext = (_thunderNext + 1) % _thunderSources.Length;
            src.Stop();
            src.Buffer = _thunderBuffers[kind];
            var (g, cap) = VoiceGain(gain, mix);
            src.MaxGain = cap;
            src.Gain = g;
            src.Pitch = 1.05f - 0.25f * MathF.Min(distance / 12000f, 1f);
            if (EfxEnabled)
            {
                _lowpass.GainHf = MathF.Max(1f - distance / 6000f, 0.08f) * DeafenHf;
                src.DirectFilter = _lowpass;
            }
            src.Play();
        }
        catch (Exception ex)
        {
            _rainBroken = true;
            Console.WriteLine($"[rain] no thunder: {ex.Message}");
        }
    }

    private void DisposeRain()
    {
        if (!_rainSource.IsNull())
        {
            _rainSource.Stop();
            Al.DeleteSources([_rainSource]);
            _rainSource = default;
        }
        if (!_rainBuffer.IsNull())
        {
            Al.DeleteBuffers([_rainBuffer]);
            _rainBuffer = default;
        }
        for (var i = 0; i < _thunderSources.Length; i++)
        {
            if (!_thunderSources[i].IsNull())
            {
                _thunderSources[i].Stop();
                Al.DeleteSources([_thunderSources[i]]);
                _thunderSources[i] = default;
            }
            if (!_thunderBuffers[i].IsNull())
            {
                Al.DeleteBuffers([_thunderBuffers[i]]);
                _thunderBuffers[i] = default;
            }
        }
        _rainPlaying = false;
    }
}
