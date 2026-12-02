using System.Numerics;

namespace CallOfSlop;

/// <summary>The frame's particles and post effects (docs/render/MATERIALS.md): the Video settings go to the renderers, new blasts become particles, the pool steps and draws, the post effects go over the world.</summary>
public static unsafe partial class Program
{
    private static double _blastSeen;

    /// <summary>The Video settings, once a frame; a client and the host alike.</summary>
    private static void ApplyVideoLevels()
    {
        LightGrid.SurfaceLevel = (float)_settings.Materials;
        LightGrid.Bevels = _settings.EdgeBevels && !LightGrid.BevelsForcedOff;
        LightGrid.Contrast = _settings.MaterialContrast && !LightGrid.ContrastForcedOff;
        Fx.Level = _settings.Particles;
        Fx.On = !_smokeNoFx;
        (PostFx.Level, PostFx.BloomOn, PostFx.HazeOn, PostFx.AoOn) = (_settings.PostEffects, _settings.Bloom, _settings.HeatHaze, _settings.AmbientOcclusion);
        PostFx.BloomStrength = _settings.BloomStrength;
        (PostFx.AoStrength, PostFx.AoRadius, PostFx.AoClassic) = (_settings.AoStrength, _settings.AoRadius, _settings.AoClassic);
        (SunShadows.On, SunShadows.Size, SunShadows.KeyLight) = (_settings.SunShadows > VideoLevel.Low, _settings.SunShadows == VideoLevel.High ? 4096 : 2048, _settings.KeyLight);
        (WorldShadows.On, WorldShadows.Size, WorldShadows.Reach) = (_settings.WorldShadows > VideoLevel.Low, _settings.WorldShadows == VideoLevel.High ? 4096 : 2048,
            _settings.WorldShadows == VideoLevel.High ? WorldShadows.ReachHigh : WorldShadows.ReachMedium);
        RoomShade.On = _settings.DarkInteriors;
        ShipLightBake.On = _settings.BakedShipLight;
        (LampShadows.On, LampShadows.Size, LampShadows.Slots) = (_settings.LampShadows > VideoLevel.Low, _settings.LampShadows == VideoLevel.High ? 384 : 256, LightGrid.MaxShadowed); // (the first 32 lamps lit, as every lit lamp was: an unshadowed one shone through walls; ConstructLamps lights the rest only where the eye sees them)
        LampBeams.On = _settings.LampBeams;
        VolumeFog.On = _settings.VolumeFog;
        PostFx.EyeOn = _settings.EyeAdjust;
        PostFx.ContactOn = _settings.ContactShadows; // (any Post effects level: one small pass per near body)
        Gfx.MarkGlow = LightGrid.MarkGlow = PostFx.Bloom;
        ConstructRender.OcclusionSetting = _settings.HiddenCulling;
        ConstructRender.ChunkLodSetting = true; // (2026-11-23, Sean: far detail costs frames and shows little; High keeps boxes down to half a pixel)
        if (!ConstructRender.LodPixelsForced)
            ConstructRender.LodPixels = _settings.FarDetail switch { VideoLevel.Low => 3f, VideoLevel.Medium => 1.5f, _ => 0.5f };
    }

    private static bool _smokeNoFx;

    /// <summary>Blasts newer than the last look: the game adds them on every peer (Game.Blasts), so this sees each once and needs nothing from the wire.</summary>
    private static void EmitBlasts(double now)
    {
        var newest = _blastSeen;
        foreach (var b in _game.Blasts)
            if (b.Born > _blastSeen)
            {
                Fx.Blast(b.Pos, b.Radius, b.Tint);
                PostFx.AddHaze(b.Pos + new Vector3(0, b.Radius * 0.4f, 0), b.Radius * 1.6f, 0.8f);
                newest = Math.Max(newest, b.Born);
            }
        _blastSeen = newest;
    }

    private static void DrawParticlesAndPost(double now, int w, int h)
    {
        using (Perf.Pass(PerfArea.Particles, PerfGpuPass.Particles))
        {
            using (Perf.Measure(PerfArea.FxStep))
                FxGpu.Step((float)FrameDt, (float)(now % 4096.0));
            var l = Lighting.Current;
            var ambient = (l.AmbSky + l.AmbGround) * 0.5f + l.SunColor * MathF.Max(Vector3.Dot(l.SunDir, l.Up == default ? Vector3.UnitY : l.Up), 0f) * 0.55f;
            using (Perf.Measure(PerfArea.FxBeams))
                LampBeams.Draw(Gfx); // spot lamps' cones of light in the air (Source/Render/LampBeams.cs)
            using (Perf.Measure(PerfArea.FxDraw))
                FxGpu.Draw(Gfx, ambient);
            if (!CameraFeeds.InPass)
                using (Perf.Measure(PerfArea.FxSnow))
                    SnowRenderer.Draw(Gfx, _settings.Particles, now); // a cold storm's driven snow (nothing without one; Source/Render/SnowRenderer.cs)
            if (!CameraFeeds.InPass)
                using (Perf.Measure(PerfArea.FxSnow))
                    RainRenderer.Draw(Gfx, _settings.Particles, now); // tropical rain and lightning (nothing without one; Source/Render/RainRenderer.cs)
        }
        using (Perf.Pass(PerfArea.PostFx, PerfGpuPass.PostFx))
            PostFx.Apply(Gfx, w, h, now);
    }
}
