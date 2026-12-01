using System.Numerics;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The cold storm (Source/Weather/ColdStorm.cs, docs/weather/WEATHER.md "Cold storm") from the game's side, on a map
/// with a "storm" section: moved on once a frame with the camera, its whiteout given to the fog and the light, its snow
/// and sky veil drawn (SnowRenderer.cs), its wind sounded (Audio.Storm.cs) and its frost drawn at the screen's edges.
/// Nothing on the wire and nothing on maps without one.
/// </summary>
public static unsafe partial class Program
{
    private static double _stormSeen = -1;

    /// <summary>The storm for this frame, at the camera (just after the map's fog is set, before anything is drawn).</summary>
    private static void StormFrame(double now, Vector3 eye)
    {
        var map = World.Map;
        if (_wsDusk > 0)
        {
            ConstructLamps.Dark = _wsDusk; // (the window tool's --dusk: lamps throw their dark light on any map, StormLight dims the rest)
            Gfx.SetFog(map.Sky * Vector3.Lerp(Vector3.One, ColdStorm.DuskTint, _wsDusk), map.FogStart, map.FogEnd); // (the haze dims with it)
            return;
        }
        if (map.Rain != null && !_wsCalm)
        {
            RainFrame(now, eye); // (tropical rain instead: Program.Rain.cs)
            return;
        }
        if (RainStorm.Settings != null)
            RainIdle(); // (left a rainy world, or --calm: the rain, its sky and its sound stop here)
        if (map.Storm == null && ColdStorm.Settings == null || _wsCalm)
        {
            NightFrame(now, eye); // (no storm here, or a check picture asked for clear air: --calm; the night still darkens a planetoid's far side)
            return;
        }
        var dt = _stormSeen < 0 ? 0 : now - _stormSeen;
        _stormSeen = now;
        ColdStorm.Frame(map, dt, eye, map.Light, _game.SandboxOn ? _game.Constructs : null);
        ConstructLamps.Dark = ColdStorm.Dusk * ColdStorm.Outside; // (out in the dusk lamps throw pools of light; indoors they stay as they were)
        if (!ColdStorm.Active)
        {
            _game.Audio.StormWindStop();
            return;
        }
        var (c, start, end) = ColdStorm.Fog(map.Sky, map.FogStart, map.FogEnd);
        Gfx.SetFog(c, start, end);
        _game.Audio.StormWind(ColdStorm.Level, ColdStorm.Outside, ColdStorm.Gust);
    }

    private static double _nightSeen = -1, _nightNextRay;
    private static float _nightOpen = 1f, _nightOpenTarget = 1f;

    /// <summary>
    /// Night on a planetoid with no storm: the sun under the horizon where the camera stands (it sets from 6 degrees up to 9 under),
    /// out under the open sky (the storm's shelter rays, ten times a second, eased), turns the lamps to their dark light
    /// (<see cref="ConstructLamps.Dark"/>: further reach and throw), which before came only from Glacier's cold storm, so a night
    /// landing anywhere else had 16 m lamps. A floodlight keeps its own colour and range either way.
    /// </summary>
    private static void NightFrame(double now, Vector3 eye)
    {
        if (World.Map.Planetoid == null || GravityFrames.Point is not { } planet || SpaceSky.Away)
        {
            ConstructLamps.Dark = 0f;
            _nightSeen = -1;
            return;
        }
        var up = GravityFrames.UpOf(planet, eye);
        var sunUp = Vector3.Dot(Lighting.Current.SunDir, up);
        var k = Math.Clamp((0.1f - sunUp) / 0.25f, 0f, 1f);
        var night = k * k * (3f - 2f * k);
        var dt = _nightSeen < 0 ? 1.0 : now - _nightSeen;
        _nightSeen = now;
        if (night <= 0f)
        {
            ConstructLamps.Dark = 0f;
            return;
        }
        if (now >= _nightNextRay || dt >= 1.0)
        {
            _nightNextRay = now + 0.1;
            var side = MathF.Abs(up.Y) < 0.9f ? Vector3.Normalize(Vector3.Cross(up, Vector3.UnitY)) : Vector3.UnitX;
            _nightOpenTarget = ColdStorm.Openness(eye, up, side, _game.SandboxOn ? _game.Constructs : null);
            if (dt >= 1.0)
                _nightOpen = _nightOpenTarget;
        }
        _nightOpen += (_nightOpenTarget - _nightOpen) * (1f - MathF.Exp(-(float)dt * 3f));
        ConstructLamps.Dark = night * _nightOpen;
    }

    /// <summary>Once a frame: no world drawn for a moment (the menus, a load) means the wind stops and the storm starts afresh.</summary>
    private static void StormIdle(double now)
    {
        if (_stormSeen >= 0 && now - _stormSeen >= 0.3)
            WaterSpray.Stop(_game?.Audio); // (the menus: the rivers' sound with the weather's)
        if (_stormSeen < 0 || now - _stormSeen < 0.3)
            return;
        _stormSeen = -1;
        ColdStorm.Reset();
        RainIdle();
        ConstructLamps.Dark = 0f;
        PartAmbience.Reset();
        _game?.Audio.StormWindStop();
    }

    /// <summary>The map's light as the storm leaves it (the map's own when there is none).</summary>
    private static LightSetup StormLight(Map map) => _wsDusk > 0 ? DuskLight(map.Light, _wsDusk) : ColdStorm.Settings != null ? ColdStorm.Light(map.Light)
        : RainStorm.Settings != null && map.Rain != null && !_wsCalm ? RainStorm.Light(map.Light) : map.Light;

    /// <summary>How far the weather already turned the sky's colours to its own grey (Lighting.LitFog leaves that part's light to it).</summary>
    private static float StormFogK(Map map) => _wsDusk > 0 ? 0f : ColdStorm.Settings != null ? (ColdStorm.Active ? MathF.Round(ColdStorm.Level * 40f) / 40f : 0f)
        : RainStorm.Settings != null && map.Rain != null && !_wsCalm ? MathF.Round(RainStorm.Gloom * 40f) / 40f : 0f;

    /// <summary>The window tool's dusk (--dusk F): the sun all but gone and the rest of the light little and blue, as a storm's dusk leaves it.</summary>
    private static LightSetup DuskLight(in LightSetup light, float dusk)
    {
        var dim = Vector3.Lerp(Vector3.One, ColdStorm.DuskTint, dusk);
        return light with
        {
            SunColor = light.SunColor * (1f - 0.9f * dusk),
            AmbSky = light.AmbSky * dim,
            AmbGround = light.AmbGround * dim,
            Zenith = light.Zenith * dim,
            Horizon = light.Horizon * dim,
            Ground = light.Ground * dim,
        };
    }

    /// <summary>Frost creeping in from the edges of the screen while you are out in the cold (under the HUD).</summary>
    private static void DrawStormFrost()
    {
        var f = ColdStorm.Frost;
        if (f < 0.01f || !ColdStorm.Active)
            return;
        var screen = ImGui.GetIO().DisplaySize;
        var dl = ImGui.GetBackgroundDrawList();
        var a = MathF.Pow(f, 1.4f);
        var rim = new ImColor8(225, 238, 250, (byte)(a * 150));
        var clear = new ImColor8(225, 238, 250, 0);
        var bx = screen.X * (0.08f + 0.14f * a);
        var by = screen.Y * (0.08f + 0.14f * a);
        dl.AddRectFilledMultiColor(new float2(0, 0), new float2(bx, screen.Y), rim, clear, clear, rim);
        dl.AddRectFilledMultiColor(new float2(screen.X - bx, 0), screen, clear, rim, rim, clear);
        dl.AddRectFilledMultiColor(new float2(0, 0), new float2(screen.X, by), rim, rim, clear, clear);
        dl.AddRectFilledMultiColor(new float2(0, screen.Y - by), screen, clear, clear, rim, rim);
        // Thicker rime in the corners, where it starts.
        var corner = new ImColor8(235, 245, 255, (byte)(a * 120));
        var cx = bx * 1.2f;
        var cy = by * 1.2f;
        dl.AddRectFilledMultiColor(new float2(0, 0), new float2(cx, cy), corner, clear, clear, clear);
        dl.AddRectFilledMultiColor(new float2(screen.X - cx, 0), new float2(screen.X, cy), clear, corner, clear, clear);
        dl.AddRectFilledMultiColor(new float2(screen.X - cx, screen.Y - cy), screen, clear, clear, corner, clear);
        dl.AddRectFilledMultiColor(new float2(0, screen.Y - cy), new float2(cx, screen.Y), clear, clear, clear, corner);
    }
}
