using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// Eye adjustment (dark-first lighting brief L3, docs/render/MATERIALS.md "Post effects"): a slow auto exposure, so walking from day
/// into an unlit hull, a works hall or a mine lets the eye open, and walking back out it closes again. All on the GPU, nothing read
/// back: the frame's luminance (centre weighted, as a log average) goes to a 256 x 128 target and its mip chain down to one texel; a
/// one-texel pass eases the gain toward <c>Key / average</c> from last frame's gain (two one-texel targets, swapped each frame); a
/// full-screen pass multiplies the world by it with blending. The gain never goes under 1, so open ground by day (whose average is
/// over the key) looks exactly as it did; in the dark it rises at most to <see cref="EyeMaxGain"/>. It opens slowly
/// (<see cref="EyeOpenSeconds"/>) and closes fast (<see cref="EyeCloseSeconds"/>). It runs over the world and the first-person gun
/// (lit by the same light at the eye, so it stays with the room round it), before the HUD; menus never pass through it.
/// Settings > Video > Eye adjustment; <c>--no-eye-adjust</c> turns it off whatever the setting (a before picture, a cost check).
/// </summary>
public static unsafe partial class PostFx
{
    /// <summary>Settings > Video > Eye adjustment.</summary>
    public static bool EyeOn = true;

    /// <summary>--no-eye-adjust.</summary>
    public static bool EyeForcedOff;

    /// <summary>The frame's log-average brightness (0..1 as drawn) at and above which the gain is 1: a day outside sits over it.</summary>
    public const float EyeKey = 0.22f;

    /// <summary>The most the eye opens: twice as bright as drawn (a narrow range: a lampless room stays dark, it is just readable).</summary>
    public const float EyeMaxGain = 2f;

    /// <summary>Time constants (s): opening in the dark is slow, closing in the light fast.</summary>
    public const float EyeOpenSeconds = 2.5f, EyeCloseSeconds = 0.45f;

    private const int EyeLumW = 256, EyeLumH = 128, EyeLumTop = 8; // (256 x 128: its 8th mip is 1 x 1)

    private const string EyeLumFs = """
        #version 460 core
        in vec2 vUv;
        uniform sampler2D uTex;
        uniform vec2 uTexel; // the lum target's texel
        out vec4 FragColor;
        float L(vec2 uv) { return dot(texture(uTex, uv).rgb, vec3(0.2126, 0.7152, 0.0722)); }
        void main()
        {
            vec2 d = uTexel * 0.25;
            float l = (L(vUv + vec2(-d.x, -d.y)) + L(vUv + vec2(d.x, -d.y)) + L(vUv + vec2(-d.x, d.y)) + L(vUv + d)) * 0.25;
            vec2 c = vUv - 0.5;
            float w = 1.0 - 0.6 * min(dot(c, c) * 4.0, 1.0); // (the middle counts most: what you look at)
            FragColor = vec4(log(max(l, 0.004)) * w, w, 0.0, 1.0);
        }
        """;

    private const string EyeAdaptFs = """
        #version 460 core
        uniform sampler2D uTex;  // the lum target, mipmapped
        uniform sampler2D uTex2; // last frame's gain
        uniform vec4 uAdapt;     // dt (s), reset (1), key, max gain
        uniform vec2 uTau;       // opening, closing time constants (s)
        out vec4 FragColor;
        void main()
        {
            vec2 m = textureLod(uTex, vec2(0.5), 8.0).rg;
            float avg = exp(m.x / max(m.y, 1e-4));
            float target = clamp(uAdapt.z / max(avg, 1e-4), 1.0, uAdapt.w);
            float prev = texelFetch(uTex2, ivec2(0), 0).r;
            float g = target;
            if (uAdapt.y < 0.5 && prev >= 1.0 && prev <= uAdapt.w)
                g = prev + (target - prev) * (1.0 - exp(-uAdapt.x / (target > prev ? uTau.x : uTau.y)));
            FragColor = vec4(g, 0.0, 0.0, 1.0);
        }
        """;

    // Multiplies what is under it by the gain: blend (DST_COLOR, ONE) gives dst * (g - 1) + dst. A gain of 1 writes nothing.
    private const string EyeApplyFs = """
        #version 460 core
        uniform sampler2D uTex; // this frame's gain
        out vec4 FragColor;
        void main()
        {
            float g = texelFetch(uTex, ivec2(0), 0).r;
            if (g <= 1.002)
                discard;
            FragColor = vec4(vec3(min(g - 1.0, 1.0)), 0.0);
        }
        """;

    private static GlProgram _eyeLum, _eyeAdapt, _eyeApply;
    private static int _lEyeLumTexel, _lEyeAdapt, _lEyeTau;
    private static readonly Target EyeLum = new(), EyeA = new(), EyeB = new();
    private static bool _eyeReady, _eyeBroken, _eyeFlip, _eyeBlitChecked, _eyeReset = true;
    private static double _eyeLastAt = double.NegativeInfinity; // (Glfw time of the last frame it ran: a gap means a load or a menu)
    private static long _sceneCopiedAt = -1; // (the render frame, StreamRing.Frame, Apply last copied the back buffer into Scene)

    public static bool Eye => EyeOn && !EyeForcedOff;

    private static bool EyeInit()
    {
        if (_eyeReady || _eyeBroken)
            return _eyeReady;
        if (!Init())
            return false;
        try
        {
            _eyeLum = Link(QuadVs, EyeLumFs, "PostFx.eyeLum");
            _lEyeLumTexel = Loc(_eyeLum, "uTexel\0"u8);
            _eyeAdapt = Link(QuadVs, EyeAdaptFs, "PostFx.eyeAdapt");
            _lEyeAdapt = Loc(_eyeAdapt, "uAdapt\0"u8);
            _lEyeTau = Loc(_eyeAdapt, "uTau\0"u8);
            _eyeApply = Link(QuadVs, EyeApplyFs, "PostFx.eyeApply");
            Size(EyeLum, EyeLumW, EyeLumH, GL_RG32F, true);
            Native.glActiveTexture(GL_TEXTURE0 + Unit0);
            Native.glBindTexture(GL_TEXTURE_2D, EyeLum.Tex);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR_MIPMAP_NEAREST);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAX_LEVEL, EyeLumTop);
            Native.glGenerateMipmap(GL_TEXTURE_2D); // (the chain exists from the start: complete before its first read)
            Size(EyeA, 1, 1, GL_R32F, false);
            Size(EyeB, 1, 1, GL_R32F, false);
            _eyeReady = true;
            Console.WriteLine("[postfx] eye adjustment ready");
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[postfx] eye adjustment off: {ex.Message}");
            _eyeBroken = true;
            return false;
        }
    }

    /// <summary>
    /// The eye's exposure over the world and the first-person gun: call once a main frame, after the gun and before the HUD.
    /// <paramref name="now"/> is the frame's clock (s); a gap of over half a second since it last ran (a load, a menu: the world isn't
    /// drawn then, and FrameDt is capped at 0.1 s, so it can't tell) starts the eye afresh at its target.
    /// </summary>
    public static void ApplyEye(Renderer gfx, int w, int h, double now)
    {
        var gap = now - _eyeLastAt;
        _eyeLastAt = now;
        if (!Eye || w <= 0 || h <= 0)
        {
            _eyeReset = true;
            return;
        }
        if (!EyeInit())
            return;
        Resize(w, h);
        if (_sceneCopiedAt != StreamRing.Frame)
        {
            // No bloom or haze copy this frame: the back buffer as it is now (the gun in it too). The first blit is checked on its
            // own (glGetError only, pending errors cleared first, as Apply's), so a failed copy turns the eye off with a log line
            // rather than measuring an undefined picture.
            if (!_eyeBlitChecked)
                for (var k = 0; k < 16 && Native.glGetError() != 0; k++) { }
            Native.glBindFramebuffer(GL_READ_FRAMEBUFFER, Renderer.MainFbo);
            Native.glBindFramebuffer(GL_DRAW_FRAMEBUFFER, Scene.Fbo);
            Native.glBlitFramebuffer(0, 0, w, h, 0, 0, w, h, GL_COLOR_BUFFER_BIT, GL_NEAREST);
            if (!_eyeBlitChecked)
            {
                _eyeBlitChecked = true;
                var e = (uint)Native.glGetError();
                if (e != 0)
                {
                    Console.WriteLine($"[postfx] eye adjustment off: the back buffer could not be copied (GL error 0x{e:x}, {w}x{h})");
                    _eyeBroken = true;
                    _eyeReady = false;
                    End(gfx, w, h);
                    return;
                }
            }
        }
        Begin();
        _eyeLum.Use();
        Native.glUniform2f(_lEyeLumTexel, 1f / EyeLumW, 1f / EyeLumH);
        Bind(Unit0, Scene.Tex);
        Pass(EyeLum);
        Native.glActiveTexture(GL_TEXTURE0 + Unit0);
        Native.glBindTexture(GL_TEXTURE_2D, EyeLum.Tex);
        Native.glGenerateMipmap(GL_TEXTURE_2D);

        var (prev, next) = _eyeFlip ? (EyeB, EyeA) : (EyeA, EyeB);
        _eyeFlip = !_eyeFlip;
        _eyeAdapt.Use();
        var reset = _eyeReset || gap > 0.5;
        Native.glUniform4f(_lEyeAdapt, (float)Math.Clamp(gap, 0.0, 0.1), reset ? 1f : 0f, EyeKey, EyeMaxGain);
        Native.glUniform2f(_lEyeTau, EyeOpenSeconds, EyeCloseSeconds);
        Bind(Unit1, prev.Tex);
        Pass(next);
        _eyeReset = false;

        Native.glBindFramebuffer(GL_DRAW_FRAMEBUFFER, Renderer.MainFbo);
        Viewport(0, 0, w, h);
        Native.glEnable(GlCapability.Blend);
        Native.glBlendFunc(GL_DST_COLOR, GL_ONE);
        Native.glColorMask(true, true, true, false); // (the alpha is left alone: 1 after the bloom, or its glow mark when bloom is off)
        _eyeApply.Use();
        Bind(Unit0, next.Tex);
        Native.glDrawArrays(GL_TRIANGLES, 0, 3);
        End(gfx, w, h);
    }
}
