using System.Numerics;
using CallOfSlop.Space;

namespace CallOfSlop;

/// <summary>
/// The tropical rain (Source/Weather/RainStorm.cs, docs/weather/WEATHER.md "Tropical rain") from the game's side, on a
/// map with a "rain" section: moved on once a frame from the space clock (the host's, so every player has the same
/// weather), its haze and rain given to the fog, the light and the volumetric fog, its overcast to the sky, its rain and
/// thunder sounded. Called from <see cref="StormFrame"/> in place of the cold storm.
/// </summary>
public static unsafe partial class Program
{
    private static double _rainSeen = -1;

    /// <summary>How long the ground's heat lags the sun, seconds: a tropical afternoon is hottest about 2.5 hours after noon.</summary>
    private const double RainHeatLag = 2.5 * 3600;

    private static void RainFrame(double now, Vector3 eye)
    {
        var map = World.Map;
        var dt = _rainSeen < 0 ? 0 : now - _rainSeen;
        _rainSeen = now;
        _stormSeen = now; // (StormIdle stops it all in the menus)
        double? clock = null;
        var sunLag = map.Light.SunDir;
        if (_session is { Space: { } space } s && space.IsFor(map) && !SpaceSky.Away)
        {
            var t = s.SpaceRenderTime;
            clock = t.Seconds;
            var lag = (long)(RainHeatLag * SpaceTime.NsPerSecond);
            sunLag = space.Bubble.SunDirection(t.Ns > lag ? t + -lag : t, eye);
        }
        RainStorm.Frame(map, clock, dt, eye, sunLag, map.Light, _game.SandboxOn ? _game.Constructs : null);
        NightFrame(now, eye); // (the night's lamps; the storm's gloom darkens it further)
        ConstructLamps.Dark = MathF.Max(ConstructLamps.Dark, RainStorm.Gloom * RainStorm.Outside * 0.75f);
        var (c, start, end) = RainStorm.Fog(map.Sky, map.FogStart, map.FogEnd);
        Gfx.SetFog(c, start, end);
        VolumeFog.Weather = RainStorm.FogScale();
        VolumeFog.WeatherLight = MathF.Round((1f - 0.72f * RainStorm.Gloom) * 64f) / 64f; // (the storm darkens the ground; its fog with it, or it stacks into a bright band at the horizon)
        SkyRenderer.WeatherCover = MathF.Round(RainStorm.Cover * 40f) / 40f;
        SkyRenderer.WeatherFlash = new Vector3(0.6f, 0.65f, 0.85f) * MathF.Min(RainStorm.FlashSky * 0.8f, 1.2f);
        var audio = _game.Audio;
        audio.Rain(RainStorm.Rain, RainStorm.Outside);
        while (RainStorm.TakeThunder(out var d, out var energy, out var ground))
            audio.Thunder(d, energy, ground);
    }

    /// <summary>Back to calm (the menus, a load).</summary>
    private static void RainIdle()
    {
        _rainSeen = -1;
        RainStorm.Reset();
        VolumeFog.Weather = (1f, 1f);
        VolumeFog.WeatherLight = 1f;
        SkyRenderer.WeatherCover = 0f;
        SkyRenderer.WeatherFlash = Vector3.Zero;
        _session?.Audio.RainStop();
    }
}
