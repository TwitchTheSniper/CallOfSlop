using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Which running modular engines are heard: the <see cref="Voices"/> nearest the listener, each with the loop of its cylinder
/// count, pitched by its rpm, louder with load and size. A power plant with "cylinders" and "rpm" (the Works Generator) is heard
/// the same way while it gives power. Runs on the rpm and load every peer has; nothing allocates.
/// </summary>
public sealed class EngineSounds
{
    public const int Voices = 4;

    public readonly ushort[] Body = new ushort[Voices];
    public readonly int[] Variant = new int[Voices];
    public readonly float[] Gain = new float[Voices], Pitch = new float[Voices], Scale = new float[Voices];
    public readonly Vector3[] At = new Vector3[Voices];
    public int Count;

    /// <summary>What should sound now.</summary>
    public void Pick(ConstructWorld world, Vector3 listener)
    {
        Count = 0;
        Span<float> dist = stackalloc float[Voices];
        foreach (var c in world.Bodies)
        {
            if (c.PlantCount > 0 && c.PlantShow > 0.01f && !c.MainsOff)
                for (var k = 0; k < c.PlantCount; k++)
                {
                    // A power plant heard as an engine (the Works Generator: its "cylinders" and "rpm"), while the body's plants give power.
                    int i = c.Plants[k];
                    if (i >= c.PartCount || c.DefOf(i) is not { PlantCylinders: > 0 } d || !ConstructRender.PlantGives(c, i))
                        continue;
                    var load = Math.Clamp(c.PlantShow, 0f, 1f);
                    Offer(c, c.ToWorld(c.Parts[i].Pos), listener, dist, Synth.EngineLoopVariant(d.PlantCylinders, false),
                        d.PlantRpm * (0.94f + 0.06f * load) / Synth.EngineLoopRpm, // (governed: it holds its speed, dipping a little at light load)
                        Math.Clamp((0.45f + 0.55f * load) * (0.45f + 0.05f * MathF.Min(d.PlantCylinders, 12)), 0, 1),
                        Math.Clamp(MathF.Sqrt(d.PlantRate / 200f), 1f, 6f));
                }
            if (c.ActiveEngine is not { } e || !c.EngineRunning || c.Engine >= c.PartCount || e.Cylinders == 0)
                continue;
            // The firing rate in the loop follows the rpm; a big engine turns slowly and sounds it.
            Offer(c, c.ToWorld(c.Parts[c.Engine].Pos), listener, dist, Synth.EngineLoopVariant(e.Cylinders, e.Misfiring + e.Wrecked > 0),
                MathF.Max(c.Rpm, 1f) / Synth.EngineLoopRpm,
                Math.Clamp((0.35f + 0.65f * c.EngineLoad) * (0.45f + 0.05f * MathF.Min(e.Cylinders, 12)), 0, 1),
                e.Scale); // (the crank's own scale: sized-parts design 6.1)
        }
    }

    /// <summary>Takes a voice for a sound at <paramref name="at"/> when one is free or a farther one can give way.</summary>
    private void Offer(Construct c, Vector3 at, Vector3 listener, Span<float> dist, int variant, float pitch, float gain, float scale)
    {
        var d = Vector3.DistanceSquared(at, listener);
        var slot = Count < Voices ? Count++ : -1;
        if (slot < 0)
        {
            var far = 0;
            for (var k = 1; k < Voices; k++)
                if (dist[k] > dist[far])
                    far = k;
            if (d >= dist[far])
                return;
            slot = far;
        }
        dist[slot] = d;
        Body[slot] = c.Id;
        At[slot] = at;
        Variant[slot] = variant;
        Scale[slot] = scale;
        Pitch[slot] = pitch;
        Gain[slot] = gain;
    }

    /// <summary>Plays what <see cref="Pick"/> chose; each voice stays with its engine while it can.</summary>
    public void Play(Audio audio)
    {
        for (var v = 0; v < Count; v++)
            audio.EngineLoopAt(v, Variant[v], At[v], Gain[v], Pitch[v], Scale[v]);
        for (var v = Count; v < Voices; v++)
            audio.EngineLoopStop(v);
    }
}
