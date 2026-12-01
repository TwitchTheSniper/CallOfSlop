using System.Numerics;
using Brutal.Numerics;
using Brutal.OpenAlApi;

namespace CallOfSlop;

/// <summary>
/// A river's white water heard (<see cref="WaterSpray"/>, <see cref="Synth.WaterRoar"/>, <see cref="Synth.WaterRush"/>):
/// the falls' roar and the rapids' rush, two looping mono sources set a few metres from the listener on the side the
/// water is, each as loud as the white water near it. On the Weather row of the mixer under the Effects volume. The
/// sounds are made off the main thread the first time they are heard.
/// </summary>
public sealed partial class Audio
{
    private readonly AlSource[] _waterSources = new AlSource[2];
    private readonly AlBuffer[] _waterBuffers = new AlBuffer[2];
    private readonly bool[] _waterPlaying = new bool[2];
    private Task<short[][]>? _waterPcm;
    private bool _waterBroken;

    /// <summary>The white water for this frame: each loop's level (0 to 1, 0 stops it) and where it sounds from (world).</summary>
    public void WhiteWater(float roar, Vector3 roarAt, float rush, Vector3 rushAt)
    {
        if (!Enabled || _waterBroken)
            return;
        var mix = Mix.Gain(MixBus.Weather);
        if (mix <= 0f || roar < 0.004f && rush < 0.004f)
        {
            WhiteWaterStop();
            return;
        }
        try
        {
            if (_waterBuffers[0].IsNull())
            {
                _waterPcm ??= Task.Run(() => new[] { Synth.WaterRoar(), Synth.WaterRush() });
                if (!_waterPcm.IsCompleted)
                    return;
                var pcm = _waterPcm.Result;
                for (var i = 0; i < 2; i++)
                {
                    _waterBuffers[i] = Al.GenBuffer();
                    _waterBuffers[i].SetData(AlFormat.Mono16, System.Runtime.InteropServices.MemoryMarshal.AsBytes(pcm[i].AsSpan()), SampleRate);
                    _waterSources[i] = Al.GenSource();
                    _waterSources[i].RolloffFactor = 0f;
                    _waterSources[i].Looping = true;
                    _waterSources[i].Buffer = _waterBuffers[i];
                }
            }
            WaterVoice(0, roar * 0.9f, roarAt, mix, 0.95f + 0.1f * roar);
            WaterVoice(1, rush * 0.55f, rushAt, mix, 1f);
        }
        catch (Exception ex)
        {
            _waterBroken = true;
            Console.WriteLine($"[water] no white water sound: {ex.Message}");
        }
    }

    private void WaterVoice(int i, float level, Vector3 at, float mix, float pitch)
    {
        var src = _waterSources[i];
        var gain = level * EffectsVolume * DeafenGain;
        if (gain < 0.002f)
        {
            if (_waterPlaying[i])
            {
                src.Stop();
                _waterPlaying[i] = false;
            }
            return;
        }
        var (g, cap) = VoiceGain(gain, mix);
        src.MaxGain = cap;
        src.Gain = g;
        src.Pitch = pitch;
        src.Position = new float3(at.X, at.Y, at.Z);
        if (EfxEnabled)
        {
            // Far off, a fall is a low rumble: the air and the trees take its hiss first.
            _lowpass.GainHf = (0.25f + 0.75f * MathF.Min(level * 2f, 1f)) * DeafenHf;
            src.DirectFilter = _lowpass;
        }
        if (!_waterPlaying[i] || src.State != AlSourceState.Playing)
        {
            src.Play();
            _waterPlaying[i] = true;
        }
    }

    /// <summary>The white water off (no river near, another world, the menus).</summary>
    public void WhiteWaterStop()
    {
        for (var i = 0; i < 2; i++)
            if (_waterPlaying[i])
            {
                _waterSources[i].Stop();
                _waterPlaying[i] = false;
            }
    }

    private void DisposeWater()
    {
        for (var i = 0; i < 2; i++)
        {
            if (!_waterSources[i].IsNull())
            {
                _waterSources[i].Stop();
                Al.DeleteSources([_waterSources[i]]);
                _waterSources[i] = default;
            }
            if (!_waterBuffers[i].IsNull())
            {
                Al.DeleteBuffers([_waterBuffers[i]]);
                _waterBuffers[i] = default;
            }
            _waterPlaying[i] = false;
        }
    }
}
