using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Machine noise draws surges (survival start brief C, Sean 2026-12-05: "a base is attacked because it is loud; a silent
/// base is left alone"). Once a second, with the held pass's standing bodies (GameSandboxHeld.cs): each body's level eases
/// towards the noise its running machines make now (MachineNoise.cs, numbers in Constructs/Noise.json; up in a few seconds,
/// down over "fade" once they stop), raised by "night" after dark. Within "carry" of bodies whose levels add to "threshold"
/// or more, waves come at a person from the wild on top of the biome's rows, and from "surgeAt" on they also count as making
/// noise (their biome row's "noise" surge): one every waveEvery / level seconds (between minEvery and maxEvery), of waveSize x level zombies
/// (at most maxWave), shared among the people there. A wave takes its spot as any rising (WildSpot: past held ground, out of
/// sight), goes into the crowd where the crowd covers it and rises as wild individuals elsewhere. Nothing running: nothing
/// comes. Server only; nothing is allocated a tick.
/// </summary>
public sealed partial class Game
{
    private readonly double[] _noiseWaveAt = new double[256];
    private readonly Player?[] _noiseFor = new Player?[256];

    /// <summary>The noise round each person at the last second (the check, the console's word on a host).</summary>
    public readonly float[] NoiseAt = new float[256];

    /// <summary>Waves sent and the zombies in them, this match (the check).</summary>
    public int NoiseWaves, NoiseWaveZombies, NoiseWaveTries;

    /// <summary>Once a second: the standing bodies' levels, then each person's noise, trigger and waves.</summary>
    private void SandboxNoiseSecond(SandboxWilds w, double now)
    {
        var t = NoiseTable.Current;
        for (var i = 0; i < _heldCount; i++)
        {
            if (Constructs.Get(_held[i].Id) is not { } c)
                continue;
            var raw = MachineNoise.Now(Constructs, c, now);
            if (raw > 0 && t.Night != 1f && Space is { } sp && sp.Bubble.SunElevation(sp.Now, _held[i].C) < -6)
                raw *= t.Night;
            c.NoiseLevel = MachineNoise.Ease(c.NoiseLevel, raw, 1f, t);
        }
        var c2 = t.Carry * t.Carry;
        foreach (var p in Players.Values)
        {
            if (p.Id >= NoiseAt.Length)
                continue;
            if (!ReferenceEquals(_noiseFor[p.Id], p))
            {
                _noiseFor[p.Id] = p;
                _noiseWaveAt[p.Id] = 0;
            }
            var level = 0f;
            if (WildPrey(p))
                for (var i = 0; i < _heldCount; i++)
                    if (Vector3.DistanceSquared(_held[i].C, p.Position) < c2 && Constructs.Get(_held[i].Id) is { NoiseLevel: > 0 } c)
                        level += c.NoiseLevel;
            NoiseAt[p.Id] = level;
            if (level < t.Threshold || level <= 0)
            {
                _noiseWaveAt[p.Id] = 0; // (quiet: the next loud spell starts its clock again)
                continue;
            }
            if (level >= t.SurgeAt)
                WildNoise(p, now); // (the biome row's noise surge, as a shot; a lone genset is under it)
            var every = Math.Clamp(t.WaveEvery / level, t.MinEvery, t.MaxEvery);
            if (_noiseWaveAt[p.Id] <= 0)
            {
                _noiseWaveAt[p.Id] = now + every; // (the first wave a spell after it got loud, never at once)
                continue;
            }
            _noiseWaveAt[p.Id] = Math.Min(_noiseWaveAt[p.Id], now + every); // (louder since: the wave comes sooner)
            if (now < _noiseWaveAt[p.Id])
                continue;
            _noiseWaveAt[p.Id] = now + every;
            // Shared among the people in the noise: each sends its share.
            var people = 0;
            foreach (var q in Players.Values)
                if (WildPrey(q) && Vector3.DistanceSquared(q.Position, p.Position) < c2)
                    people++;
            var n = Math.Min((int)MathF.Round(t.WaveSize * level / Math.Max(people, 1)), t.MaxWave);
            NoiseWaveTries++;
            if (n > 0 && !NoiseWave(p, w, n, now))
                _noiseWaveAt[p.Id] = now + 1; // (no spot this second: tried again in the next)
        }
    }

    /// <summary>A wave of <paramref name="n"/> at <paramref name="p"/>: from a wild spot, into the crowd where it covers it, else as wild individuals.</summary>
    private bool NoiseWave(Player p, SandboxWilds w, int n, double now)
    {
        if (!WildSpot(p, w, 0, out var feet, out var row))
            return false;
        NoiseWaves++;
        if (SandboxCrowdCovers(feet))
        {
            _sbJobs.Add(new SbJob
            {
                Kind = SbSpawnKind.Zombies,
                Left = n,
                At = feet,
                Radius = MathF.Max(4f, MathF.Sqrt(n) * 0.6f),
                Owner = 255,
                Crowded = true,
                Row = row,
            });
            NoiseWaveZombies += n;
            return true;
        }
        if (SandboxZMap is not { } zm)
            return true;
        var cap = Math.Min(CrowdIndividualCap, SandboxZombieCap);
        var alive = 0;
        for (var i = 0; i < Horde.Count; i++)
            if (Horde[i].State != ZState.Dead)
                alive++;
        for (var k = 0; k < n && alive < cap; k++)
        {
            var at = feet;
            if (k > 0)
            {
                GravityFrames.Frame(feet, out var r, out _, out var f);
                var a = SbRand() * MathF.Tau;
                var g = ConstructWorld.Ground(World.Query, feet + (r * MathF.Sin(a) + f * MathF.Cos(a)) * (1.5f + SbRand() * MathF.Sqrt(n) * 1.5f));
                if (!float.IsFinite(g.X + g.Y + g.Z) || World.Blocked(g + GravityFrames.UpAt(g) * 0.05f) || HeldAt(g))
                    continue;
                at = g + GravityFrames.UpAt(g) * 0.02f;
            }
            var type = WildType(row);
            WildRise(zm, now, at, p, row, type, ZRules.TypeAt(type));
            alive++;
            NoiseWaveZombies++;
        }
        return true;
    }

    private void ResetSandboxNoise()
    {
        Array.Clear(_noiseWaveAt);
        Array.Clear(_noiseFor);
        Array.Clear(NoiseAt);
        NoiseWaves = NoiseWaveZombies = NoiseWaveTries = 0;
    }
}
