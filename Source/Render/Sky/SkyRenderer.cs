using System.Diagnostics;
using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// Draws a map's sky (<see cref="SkySettings"/>) and keeps the scene's light in step with it.
///
/// How it draws: one full-screen triangle at the far plane (z = w, so depth 1.0), depth-tested with LEQUAL and no depth
/// writes, at the END of the opaque world pass (<see cref="Draw"/> is the last call of Program.DrawArena). Early depth
/// testing then skips every pixel the world already covered, so the sky only shades the pixels you actually see it in;
/// players, tracers, smoke and the viewmodel are drawn after it as before. The sight lens copies the back buffer after
/// the world pass, so the view through a scope includes the sky with no extra work. Maps without a sky draw nothing
/// here and keep their flat clear colour.
///
/// Procedural sky, all in one fragment shader: the zenith / horizon / ground gradient (SkyGradient, shared with the fog
/// in <see cref="Lighting.Glsl"/>), stars (one hash per pixel, night skies), the moon (lit by the sun, so it has
/// phases), the sun disc and glow, and two cloud layers drawn from one small tiling noise texture (RGBA = four octaves,
/// so one fetch is a whole fBm): cumulus with a large-scale coverage variation and soft shading, and thin streaky
/// cirrus above. The clouds drift with the wind; offsets are wrapped on the CPU in double precision so they never lose
/// precision on long sessions. Image skies sample a cube map (6 PNG faces) or an equirectangular PNG / HDR panorama
/// (HDR tone mapped with an exposure).
///
/// Cost: one program per kind of sky (procedural High, procedural Low, cube map, panorama; see <see cref="VariantOf"/>),
/// so a pixel runs only its own sky's code: a handful of ALU ops and 3 texture fetches per sky pixel at High, none at
/// Low (no clouds or stars; one fetch inside the moon's disc), and zero CPU allocations per frame. GPU time is measured
/// with timestamp queries (the mesh, prop and foliage renderers use GL_TIME_ELAPSED queries of their own, which can't
/// nest) and logged as a "[sky]" line every few seconds; the timer is read back between passes (<see cref="CollectTimer"/>),
/// never inside the sky's own timed range. <c>--gl-bench</c> logs a "sky alone" line per sky map: a full screen of
/// sky at High and Low, the shader's own cost at that size.
/// If the shader can't be built, the sky is skipped (the flat clear colour shows) and the light still follows the sky.
/// </summary>
public static unsafe class SkyRenderer
{
    private const string VertexSrc = """
        #version 460 core
        uniform mat4 uInvVP;   // inverse of (view without translation) * projection
        out vec4 vRay;
        void main()
        {
            // One triangle covering the screen: (-1,-1), (3,-1), (-1,3), on the far plane.
            vec2 p = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2)) * 2.0 - 1.0;
            vRay = uInvVP * vec4(p, 1.0, 1.0);
        #if REVZ
            gl_Position = vec4(p, 0.0, 1.0); // (reversed depth: the far plane is 0)
        #else
            gl_Position = vec4(p, 1.0, 1.0);
        #endif
        }
        """;

    /// <summary>
    /// The sky fragment shader (after <see cref="Lighting.Glsl"/>, which supplies SkyGradient and the sun). It is built
    /// as one program per kind of sky (SKY_VARIANT: 0 procedural at High, 1 procedural at Low, 2 cube map, 3 panorama),
    /// so no pixel pays for branches it never takes and each program keeps only the registers it needs.
    /// </summary>
    public const string FragmentBody = """

        #ifndef SKY_VARIANT
        #define SKY_VARIANT 0
        #endif
        in vec4 vRay;
        uniform float uHdr;
        uniform float uExposure;
        uniform vec2 uRot;        // cos, sin of the image rotation
        uniform vec3 uSunPos;     // towards the real sun
        uniform vec4 uSunDisc;    // disc colour, cos(radius) (0: no disc)
        uniform vec3 uSunGlow;    // halo colour * strength
        uniform vec3 uMoonPos;
        uniform vec4 uMoon;       // colour, cos(radius) (0: no moon)
        uniform float uStars;
        uniform float uSpace;     // 1 on a planet map: no horizon, stars and the sun and moon all round
        uniform float uDip;       // a planetoid: sin of how far its limb is below level from the camera (the sky's horizon drops to it)
        uniform float uAir;       // how much air is over the camera: 1 on the ground, 0 in space (AirAt): the sky goes black with stars
        uniform float uTime;
        uniform int uBodyCount;     // far bodies of a star system (SpaceSky, phase 4), farthest first
        uniform vec4 uBodyPos[8];   // direction, angular radius (radians)
        uniform vec4 uBodyCol[8];   // colour, how bright as a point (phase x sunlight)
        uniform vec4 uBodySun[8];   // the way from the body to its star, the share of the star's disc it sees
        uniform mat3 uBodyRot[8];   // sky axes to the body's own turning axes (its ground)
        uniform int uShipCount;
        uniform vec4 uShips[16];    // direction, brightness
        uniform int uStarCount;     // the galaxy's other stars (phase 6, Galaxy.cs): points of their own colour
        uniform vec4 uStarPts[9];   // direction, brightness
        uniform vec3 uStarCol[9];
        uniform float uPixel;       // how big a pixel looks (radians)
        uniform vec4 uCloud;      // coverage threshold, density, uv per unit of xz/y, cirrus amount
        uniform vec3 uCloudCol;
        uniform vec3 uCloudShade;
        uniform vec4 uWind;       // cumulus offset, coverage-variation offset
        uniform vec2 uWind2;      // cirrus offset
        uniform vec4 uWeather;    // weather on (1/0), 1 / domain width (m), blend previous -> current, cloud altitude (m)
        uniform vec2 uWxCam;      // camera x, z (m): where on the weather's cloud field the sky is seen from
        uniform sampler2D uWx0;   // the weather's cloud field (previous step, current step): R threshold, G thickness
        uniform sampler2D uWx1;
        uniform sampler2D uNoise; // RGBA = value noise with 4, 8, 16 and 32 cells per tile
        uniform samplerCube uCube;
        uniform sampler2D uPano;
        out vec4 FragColor;

        float Hash13(vec3 p)
        {
            p = fract(p * 0.1031);
            p += dot(p, p.zyx + 31.32);
            return fract((p.x + p.y) * p.z);
        }

        void main()
        {
            vec3 d = normalize(vRay.xyz / vRay.w);
            vec3 dt = d; // the true way: the sun, moon, far bodies and ships sit there (the dip below only bends the gradient)
            if (uDip > 0.0)
                d = normalize(vec3(d.x, (d.y + uDip) / (1.0 + uDip), d.z));
            vec3 col;
            // Thin air high over a planetoid (uAir < 1): the sky goes black, keeping a band of air glowing over the limb
            // (d.y = 0 there after the dip). The band's width follows the planetoid's size in view: 1 - dip shrinks with
            // height as the planetoid does, so from orbit it is a thin rim, on the ground the whole horizon-to-zenith blend.
            float airK = 1.0;
            float limb = 0.0;
            if (uAir < 1.0)
            {
                limb = exp(-max(d.y, 0.0) / max(0.3 * (1.0 - uDip), 0.002));
                airK = mix(limb, 1.0, uAir);
            }
        #if SKY_VARIANT >= 2
            // Image skies: a cube map or an equirectangular panorama, turned round the vertical axis.
            vec3 r = vec3(d.x * uRot.x - d.z * uRot.y, d.y, d.x * uRot.y + d.z * uRot.x);
        #if SKY_VARIANT == 2
            vec3 t = texture(uCube, r).rgb;
        #else
            vec3 t = texture(uPano, vec2(atan(r.x, -r.z) * 0.15915494 + 0.5, acos(clamp(r.y, -1.0, 1.0)) * 0.31830989)).rgb;
        #endif
            col = (uHdr > 0.5 ? vec3(1.0) - exp(-t * uExposure) : t * uExposure) * airK;
        #else
            float above = max(smoothstep(-0.015, 0.015, d.y), uSpace);
            vec3 sky = SkyGradient(d) * airK; // (once: the clouds' haze uses it too)
            col = sky;

        #if SKY_VARIANT == 0
            // Stars: a sparse hash on a grid of directions, twinkling a little; behind everything else.
            float stars = max(uStars, (1.0 - uAir) * (1.0 - limb)); // (out of the air the stars show by day, but not through the limb's glow)
            if (stars > 0.0 && (d.y > 0.0 || uSpace > 0.5))
            {
                vec3 sp = d * 260.0;
                float h = Hash13(floor(sp));
                if (h > 0.992)
                {
                    float r = length(fract(sp) - 0.5);
                    float tw = 0.7 + 0.3 * sin(uTime * (1.3 + h * 4.0) + h * 300.0);
                    float b = 0.25 + 0.75 * fract(h * 917.0);
                    col += vec3(0.88, 0.93, 1.0) * (smoothstep(0.36, 0.06, r) * b * tw * stars * max(smoothstep(0.0, 0.3, d.y), uSpace));
                }
            }
        #endif

            // Moon: a sphere lit by the sun, so its phase follows where the sun is.
            if (uMoon.w > 0.0)
            {
                float md = dot(dt, uMoonPos);
                col += uMoon.rgb * (0.05 * pow(max(md, 0.0), 40.0) + 0.12 * pow(max(md, 0.0), 900.0)) * above;
                if (md > uMoon.w - 0.001)
                {
                    float sinR = sqrt(max(1.0 - uMoon.w * uMoon.w, 1e-8));
                    vec3 q = (dt - uMoonPos * md) / sinR;
                    float r2 = dot(q, q);
                    vec3 n = q - uMoonPos * sqrt(max(1.0 - r2, 0.0));
                    float lit = clamp(dot(n, uSunPos) * 1.4, 0.0, 1.0);
                    float maria = texture(uNoise, q.xz * 0.35 + 0.5).g;
                    vec3 mc = uMoon.rgb * (0.07 + 0.93 * lit) * (0.82 + 0.36 * maria);
                    float a = 1.0 - smoothstep(0.94, 1.0, sqrt(r2));
                    col = mix(col, mc, a * above);
                }
            }

            // Sun: halo, then the disc.
            float sd = max(dot(dt, uSunPos), 0.0);
            col += uSunGlow * (pow(sd, 700.0) * 0.9 + (pow(sd, 48.0) * 0.22 + pow(sd, 6.0) * 0.06) * (0.2 + 0.8 * uAir)) * above; // (the wide glow is the air's)
            float sunDisc = 0.0;
            if (uSunDisc.w > 0.0)
            {
                float aa = max(fwidth(sd), 1e-5);
                sunDisc = smoothstep(uSunDisc.w - aa, uSunDisc.w + aa, sd) * above;
                col = mix(col, max(col, uSunDisc.rgb), sunDisc); // never darker than the glow round it
            }

            // Far bodies (a map in a star system, Source/Render/Sky/SpaceSky.cs): spheres lit from their own side, with
            // their ground turning, drawn over the sun (an eclipse covers it); smaller than a pixel, points of light.
            for (int i = 0; i < uBodyCount; i++)
            {
                vec4 bp = uBodyPos[i];
                vec4 bc = uBodyCol[i];
                float bd = dot(dt, bp.xyz);
                if (bd <= 0.0)
                    continue;
                vec3 off = dt - bp.xyz * bd; // (precise for tiny angles, unlike 1 - dot)
                float px = bp.w / uPixel;   // its radius in pixels
                if (px < 1.0)
                {
                    float ang2 = dot(off, off) / (uPixel * uPixel);
                    col += bc.rgb * (max(px * px * 3.0, 0.35) * bc.w * exp(-ang2 * 1.4) * above);
                }
                else
                {
                    vec3 q = off / sin(bp.w);
                    float r2 = dot(q, q);
                    float edge = 1.0 / px;
                    if (r2 < (1.0 + edge) * (1.0 + edge))
                    {
                        vec4 bs = uBodySun[i];
                        vec3 n = q - bp.xyz * sqrt(max(1.0 - r2, 0.0));
                        float lit = clamp(dot(n, bs.xyz) * 1.4, 0.0, 1.0) * bs.w;
                        vec3 g = uBodyRot[i] * n;
                        vec3 w = abs(g);
                        w /= max(w.x + w.y + w.z, 1e-4);
                        float rock = textureLod(uNoise, g.yz * 0.6 + 0.5, 0.0).g * w.x + textureLod(uNoise, g.zx * 0.6 + 0.5, 0.0).g * w.y
                            + textureLod(uNoise, g.xy * 0.6 + 0.5, 0.0).g * w.z;
                        vec3 bcol = bc.rgb * (0.03 + 0.97 * lit) * (0.7 + 0.6 * rock);
                        float a = 1.0 - smoothstep(1.0 - edge, 1.0 + edge, sqrt(r2));
                        col = mix(col, sky + bcol, a * above); // the air in front still glows; what's behind it (stars, the sun's disc) is covered
                    }
                }
            }
            // Other systems' stars (phase 6): steady points of their colour, a touch wider than a ship's glint.
            for (int i = 0; i < uStarCount; i++)
            {
                vec4 st = uStarPts[i];
                if (dot(dt, st.xyz) <= 0.0)
                    continue;
                vec3 c = cross(dt, st.xyz);
                col += uStarCol[i] * (st.w * exp(-dot(c, c) / (uPixel * uPixel) * 0.8) * above);
            }
            // Ships: points of light while the sun is on them.
            for (int i = 0; i < uShipCount; i++)
            {
                vec4 sh = uShips[i];
                if (dot(dt, sh.xyz) <= 0.0)
                    continue;
                vec3 c = cross(dt, sh.xyz);
                col += vec3(1.0, 0.95, 0.85) * (sh.w * exp(-dot(c, c) / (uPixel * uPixel) * 1.4) * above);
            }

        #if SKY_VARIANT == 0
            // Clouds: a cumulus layer and thin cirrus above it, on flat layers seen in perspective. Along the true way (dt),
            // not the dipped one: high over a planetoid the dip lifts nearly every ray above the horizon, and the layer
            // smeared over the whole view (Karl, 2026-11-04: "going into orbit warps the clouds"); up there they fade out.
            if ((uCloud.y > 0.0 || uCloud.w > 0.0) && dt.y > 0.0)
            {
                vec3 d = dt;
                float fade = smoothstep(0.0, 0.16, d.y);
                vec2 p = d.xz / (d.y + 0.08) * uCloud.z;
                float thr = uCloud.x;
                float wxThick = 0.0;
                if (uWeather.x > 0.5)
                {
                    // A weather map: coverage and thickness come from the simulation at the point of the cloud layer
                    // this pixel sees (rows run south to north, the world's -z), and the pattern moves past the camera.
                    vec2 wp = uWxCam + d.xz / (d.y + 0.08) * uWeather.w;
                    vec2 wuv = vec2(wp.x, -wp.y) * uWeather.y + 0.5;
                    vec2 w = mix(texture(uWx0, wuv).rg, texture(uWx1, wuv).rg, uWeather.z);
                    thr = w.r;
                    wxThick = w.g;
                    p += uWxCam * (uCloud.z / uWeather.w);
                }
                float n = dot(texture(uNoise, p + uWind.xy), vec4(0.50, 0.25, 0.15, 0.10));
                n = n * 0.72 + texture(uNoise, p * 0.23 + uWind.zw).r * 0.28;
                float a = smoothstep(thr, thr + 0.09, n) * uCloud.y * fade;
                float thick = max(smoothstep(thr, thr + 0.30, n), wxThick);
                vec3 cc = mix(uCloudCol, uCloudShade, thick * 0.85);
                cc *= 1.0 - 0.45 * wxThick; // a weather map's rain clouds are darker underneath
                cc += uSunDisc.rgb * (pow(sd, 10.0) * (1.0 - thick) * 0.35); // light through thin edges near the sun
                cc = mix(cc, sky, (1.0 - smoothstep(0.0, 0.35, d.y)) * 0.55); // distance haze
                col = mix(col, cc, a);
                // The disc and its bright core show through the layer, dimmed by how thick the cloud in front is (Sean,
                // 2026-11-23: the sun was a faint smudge behind Caledon's clouds).
                float through = a * (1.0 - 0.55 * thick);
                col += uSunGlow * (pow(sd, 300.0) * 0.6 * through);
                col = mix(col, max(col, uSunDisc.rgb), sunDisc * through);

                vec2 p2 = d.xz / (d.y + 0.05) * (uCloud.z * 0.3) + uWind2;
                float c2 = dot(texture(uNoise, vec2(p2.x * 0.8 + p2.y * 0.3, p2.y * 1.6)).gb, vec2(0.65, 0.35));
                float a2 = smoothstep(0.6, 0.85, c2) * uCloud.w * fade * (1.0 - a);
                col = mix(col, mix(uCloudCol, sky, 0.35), a2);
            }
        #endif
        #endif
            // A touch of noise so 8-bit gradients don't band.
            col += (Hash13(vec3(gl_FragCoord.xy, 7.0)) - 0.5) / 255.0;
            FragColor = vec4(col, 1.0);
        }
        """;

    private static readonly string FragmentSrc = "#version 460 core\n" + Lighting.Glsl + FragmentBody;

    /// <summary>The fragment source of one kind of sky (<see cref="VariantOf"/>): the variant's define, then the rest.</summary>
    public static string VariantSource(int variant) => $"#version 460 core\n#define SKY_VARIANT {variant}\n" + Lighting.Glsl + FragmentBody;

    /// <summary>The program a sky is drawn with: 0 procedural at High, 1 procedural at Low (no clouds or stars), 2 cube map, 3 panorama.</summary>
    public static int VariantOf(SkyType type, SkyQuality quality) => type switch
    {
        SkyType.Cubemap => 2,
        SkyType.Equirect => 3,
        _ => quality == SkyQuality.High ? 0 : 1,
    };

    private const int Variants = 4;

    /// <summary>The uniforms the sky shader declares (besides <see cref="Lighting.UniformNames"/>); the self-test checks both sides agree.</summary>
    public static readonly string[] UniformNames =
        ["uInvVP", "uHdr", "uExposure", "uRot", "uSunPos", "uSunDisc", "uSunGlow", "uMoonPos", "uMoon", "uStars", "uSpace", "uTime",
         "uCloud", "uCloudCol", "uCloudShade", "uWind", "uWind2", "uWeather", "uWxCam", "uDip",
         "uBodyCount", "uBodyPos", "uBodyCol", "uBodySun", "uBodyRot", "uShipCount", "uShips", "uPixel", "uStarCount", "uStarPts", "uStarCol", "uAir", "uNoise", "uCube", "uPano", "uWx0", "uWx1"];

    // Indices into a program's uniform locations: UniformNames in order, up to the samplers (set once at link).
    private const int UInvVP = 0, UHdr = 1, UExposure = 2, URot = 3, USunPos = 4, USunDisc = 5, USunGlow = 6, UMoonPos = 7, UMoon = 8, UStars = 9,
        USpace = 10, UTime = 11, UCloud = 12, UCloudCol = 13, UCloudShade = 14, UWind = 15, UWind2 = 16, UWeather = 17, UWxCam = 18, UDip = 19,
        UBodyCount = 20, UBodyPos = 21, UBodyCol = 22, UBodySun = 23, UBodyRot = 24, UShipCount = 25, UShips = 26, UPixel = 27, UStarCount = 28, UStarPts = 29, UStarCol = 30, UAir = 31, ULocs = 32;

    /// <summary>The vertex shader source (for the self-test's shader check).</summary>
    public static string VertexSource => VertexSrc;

    /// <summary>The full fragment shader source (procedural at High when built without a SKY_VARIANT define).</summary>
    public static string FragmentSource => FragmentSrc;

    /// <summary>Texture units the sky uses (unit 0 is the box renderer's texture array, 1 the sight lens copy).</summary>
    private const uint NoiseUnit = 5, CubeUnit = 6, PanoUnit = 7;

    /// <summary>Noise texture size; each channel tiles (4, 8, 16, 32 cells across).</summary>
    public const int NoiseSize = 256;

    private static readonly GlProgram[] Programs = new GlProgram[Variants];
    private static readonly bool[] Built = new bool[Variants];
    private static readonly int[] Locs = new int[Variants * ULocs];
    private static GlVertexArray _vao;
    private static uint _noise;
    private static bool _ready, _failed, _checkedFirstDraw;

    // Image textures, a few kept (thumbnails of other image maps mustn't re-upload the current one every frame).
    private static readonly List<(SkyImage Image, uint Texture)> ImageTextures = new();
    private const int MaxImageTextures = 3;

    /// <summary>True when the shader failed to build (the sky is then skipped; the light still follows the sky).</summary>
    public static bool Failed => _failed;

    // ---- Light ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// Gives every scene shader <paramref name="map"/>'s light: its sky's sun, ambient and gradient fog, or the classic
    /// light for maps without a sky, plus the horizon fade past a flat shaped map's outline (<see cref="Map.OuterFog"/>).
    /// Nothing happens when it's already set, so calling it every frame is free.
    /// </summary>
    public static void Use(Map map) => Lighting.Use(map.Light);

    /// <summary>Back to the classic light (gun previews and menus look the same on every map).</summary>
    public static void UseDefaultLight()
    {
        Lighting.Use(Lighting.Default);
        LightGrid.Off(); // gun pictures and previews: no map's baked light either
        CloudVolume.ShadeOff(aerialToo: true); // ...nor the clouds' shadow or the haze volume (the next world frame lays them again)
    }

    // ---- Drawing --------------------------------------------------------------------------------------------------

    /// <summary>
    /// Draws <paramref name="map"/>'s sky behind everything drawn so far (call after the opaque world, with the world
    /// camera still set). Does nothing for maps without a sky. <paramref name="timed"/>: count it in the [sky] GPU stats
    /// (off for thumbnails).
    /// </summary>
    /// <summary>The weather's cloud over the camera this frame, 0 (the sky's own) to 1 (closed in), and a lightning flash's light in the clouds (RainStorm; Program.Rain.cs).</summary>
    public static float WeatherCover;
    public static Vector3 WeatherFlash;

    public static void Draw(Renderer g, Map map, SkyQuality quality, double time, bool timed = true)
    {
        if (map.Skybox is not { } s || g.Recorder != null || !EnsureReady())
            return;
        var image = s.Type != SkyType.Procedural && s.Loaded != null ? ImageTexture(s.Loaded) : 0;
        if (s.Type != SkyType.Procedural && image == 0)
            return;
        var variant = VariantOf(s.Type, quality);
        if (!EnsureProgram(variant))
            return;
        var view = g.View;
        view.M41 = view.M42 = view.M43 = 0;
        if (!Matrix4x4.Invert(view * g.Proj, out var inv))
            return;
        // A planetoid: the sky's "up" is away from the centre where the camera is (rays, sun and moon turned into that frame).
        var local = Matrix4x4.Identity;
        if (map.Planetoid is { } planet)
        {
            PlanetRenderer.LocalAxes(planet, g.CameraPosition, out var right, out var up, out var south);
            local = new Matrix4x4(right.X, up.X, south.X, 0, right.Y, up.Y, south.Y, 0, right.Z, up.Z, south.Z, 0, 0, 0, 0, 1);
            inv *= local;
        }
        if (timed)
            Timer.Begin(map, s, quality);
        Programs[variant].Use();
        _vao.Bind();
        var l = variant * ULocs;
        Native.glUniformMatrix4fv(Locs[l + UInvVP], 1, false, &inv.M11);
        Native.glUniform1f(Locs[l + UHdr], s.Loaded?.Hdr == true ? 1f : 0f);
        Native.glUniform1f(Locs[l + UExposure], s.Exposure);
        var rot = s.Rotation * MathF.PI / 180f;
        Native.glUniform2f(Locs[l + URot], MathF.Cos(rot), MathF.Sin(rot));

        var sun = Vector3.TransformNormal(s.SunDir, local);
        Native.glUniform3f(Locs[l + USunPos], sun.X, sun.Y, sun.Z);
        var disc = Vector3.Min(s.SunColor * MathF.Max(1.3f * s.SunIntensity, 1.15f), Vector3.One);
        var discCos = s.SunDisc ? MathF.Cos(s.SunSize * 0.5f * MathF.PI / 180f) : 0f;
        Native.glUniform4f(Locs[l + USunDisc], disc.X, disc.Y, disc.Z, discCos);
        var glow = s.SunColor * s.SunGlow;
        Native.glUniform3f(Locs[l + USunGlow], glow.X, glow.Y, glow.Z);
        var moon = Vector3.TransformNormal(s.MoonDir, local);
        Native.glUniform3f(Locs[l + UMoonPos], moon.X, moon.Y, moon.Z);
        Native.glUniform4f(Locs[l + UMoon], s.MoonColor.X, s.MoonColor.Y, s.MoonColor.Z, s.Moon ? MathF.Cos(s.MoonSize * 0.5f * MathF.PI / 180f) : 0f);
        Native.glUniform1f(Locs[l + UStars], s.Stars);
        Native.glUniform1f(Locs[l + USpace], World.Map.PointGravity != null && World.Map.Planetoid == null ? 1f : 0f); // a planet map: sky all round (MapPlanet.cs); a planetoid has a horizon
        Native.glUniform1f(Locs[l + UTime], (float)(time % 3600.0));
        SetFarBodies(l, s, local, g);

        // Clouds: one noise tile is 4 "cells" of CloudScale metres; uv per unit of (x/y, z/y) on the layer.
        var uvScale = s.CloudAltitude / (4f * s.CloudScale);
        var clouds = map.Planetoid is { } cp ? CloudsAt(s, (float)((g.CameraPosition - cp.Center).Length() - (cp.Radius + cp.Base))) : 1f; // (a planetoid: gone once you climb through them)
        var cover = s.CloudCoverage + (1f - s.CloudCoverage) * WeatherCover; // (a storm overhead closes the sky in: RainStorm)
        var shade = s.CloudShade * (1f - 0.55f * WeatherCover) + WeatherFlash;
        var cloudCol = s.CloudColor * (1f - 0.35f * WeatherCover) + WeatherFlash;
        Native.glUniform4f(Locs[l + UCloud], CoverageThreshold(cover), cover > 0 && !CloudVolume.Active ? MathF.Min(s.CloudDensity * (1f + WeatherCover), 1.5f) * clouds : 0f, uvScale, Math.Clamp(cover * 1.2f, 0f, 0.3f) * clouds);
        Native.glUniform3f(Locs[l + UCloudCol], cloudCol.X, cloudCol.Y, cloudCol.Z);
        Native.glUniform3f(Locs[l + UCloudShade], shade.X, shade.Y, shade.Z);
        var weather = Weather.Sky(out var wxPrev, out var wxCur, out var wxBlend, out var wxInvSize, out var wxDrift) && variant == 0 && map.Weather != null;
        var w = weather ? DriftOffsets(s, wxDrift) : WindOffsets(s, time);
        Native.glUniform4f(Locs[l + UWind], w.X, w.Y, w.Z, w.W);
        if (weather)
        {
            var cam = g.CameraPosition;
            Native.glUniform4f(Locs[l + UWeather], 1f, wxInvSize, wxBlend, s.CloudAltitude);
            Native.glUniform2f(Locs[l + UWxCam], cam.X, cam.Z);
            Native.glActiveTexture(GL_TEXTURE0 + Weather.SkyUnitA);
            Native.glBindTexture(GL_TEXTURE_2D, wxPrev);
            Native.glActiveTexture(GL_TEXTURE0 + Weather.SkyUnitB);
            Native.glBindTexture(GL_TEXTURE_2D, wxCur);
        }
        else
            Native.glUniform4f(Locs[l + UWeather], 0f, 0f, 0f, 1f);
        var w2 = CirrusOffset(s, time);
        Native.glUniform2f(Locs[l + UWind2], w2.X, w2.Y);

        Native.glActiveTexture(GL_TEXTURE0 + NoiseUnit);
        Native.glBindTexture(GL_TEXTURE_2D, _noise);
        if (image != 0)
        {
            Native.glActiveTexture(GL_TEXTURE0 + (s.Type == SkyType.Cubemap ? CubeUnit : PanoUnit));
            Native.glBindTexture(s.Type == SkyType.Cubemap ? GL_TEXTURE_CUBE_MAP : GL_TEXTURE_2D, image);
        }

        if (!_checkedFirstDraw)
            while (GlDebug.Error() != 0) { } // only our own errors count below
        g.SetBlend(false);
        DepthMask(false);
        if (map.Planetoid is { } pl)
        {
            // The horizon glow's side, in the same local frame as the rays (Lighting set it in world axes).
            var haze = Vector3.TransformNormal(s.SunDir, local);
            fixed (byte* name = "uSkyHazeDir\0"u8)
                Native.glUniform3f(Native.glGetUniformLocation(Programs[variant], name), haze.X, haze.Y, haze.Z);
        }
        Native.glUniform1f(Locs[l + UDip], map.Planetoid is { } dp ? PlanetRenderer.HorizonDip(dp, g.CameraPosition) : 0f);
        Native.glUniform1f(Locs[l + UAir], SpaceSky.Away ? 0f : map.Planetoid is { } ap ? AirAt(map, ap, g.CameraPosition) : 1f);
        PerfCounters.Draw(3); // the perf window's counters (Source/Perf/PerfCounters.cs)
        Native.glDrawArrays(GL_TRIANGLES, 0, 3);
        DepthMask(true);
        g.Rebind(); // the box renderer's program, cube and texture array (unit 0) again
        if (!_checkedFirstDraw)
        {
            _checkedFirstDraw = true;
            var err = GlDebug.Error();
            Console.WriteLine($"[sky] first sky drawn ({s.Describe()}), GL error 0x{err:X}");
        }
        if (timed)
            Timer.End();
    }

    /// <summary>
    /// How much air is over <paramref name="cam"/> above a planetoid, for the sky's colour: the planet's own air
    /// (<see cref="ConstructAir.Planet"/>: none on Crumb, so its sky is black with stars by day), full up to 30% of the
    /// way to where space starts (Game.SpaceEdge: the map's half size, or 500 m over the radius) and falling to black at that
    /// edge, so a ship leaving the bubble is already in the dark (it was still 73% blue there before, black only at 4x the height).
    /// Heights are over <see cref="Planetoid.Ground"/>, as the flight's air.
    /// </summary>
    public static float AirAt(Map map, Planetoid pl, Vector3 cam)
    {
        var thick = MathF.Min(1f, ConstructAir.Planet.Surface * 2f);
        if (thick <= 0f)
            return 0f;
        var ground = pl.Ground;
        var edge = MathF.Max(MathF.Max(map.HalfX, map.HalfZ), (float)pl.Radius + 500f) - ground;
        if (edge <= 0f)
            return thick;
        var t = Math.Clamp(((cam - pl.Center).Length() - ground - 0.3f * edge) / (0.7f * edge), 0f, 1f);
        return thick * (1f - t * t * (3f - 2f * t));
    }

    /// <summary>
    /// How much of the cloud layers shows at <paramref name="height"/> m over a planetoid's ground level: all of them under
    /// the layer, fading as you climb through it, none above (the sky draws them as flat layers overhead; seen from above
    /// they'd need the ground's side of the sky, which a planetoid doesn't draw).
    /// </summary>
    public static float CloudsAt(SkySettings s, float height)
    {
        var lo = s.CloudAltitude * 0.85f;
        var hi = s.CloudAltitude * 1.4f;
        var t = Math.Clamp((height - lo) / (hi - lo), 0f, 1f);
        return 1f - t * t * (3f - 2f * t);
    }

    // Packed far-body uniforms (no allocation per frame).
    private static readonly float[] BodyPos = new float[4 * Space.SpaceSkyView.MaxBodies], BodyCol = new float[4 * Space.SpaceSkyView.MaxBodies],
        BodySun = new float[4 * Space.SpaceSkyView.MaxBodies], BodyRot = new float[9 * Space.SpaceSkyView.MaxBodies], ShipVec = new float[4 * Space.SpaceSkyView.MaxShips],
        StarPts = new float[4 * Space.SpaceSkyView.MaxStars], StarCol = new float[3 * Space.SpaceSkyView.MaxStars];

    /// <summary>How bright a ship's point is at full sun.</summary>
    public const float ShipBrightness = 0.45f;

    /// <summary>
    /// The far bodies and ships of a map in a star system (<see cref="SpaceSky.View"/>), turned into the sky's frame
    /// (<paramref name="local"/>: a planetoid's local axes at the camera), or none.
    /// </summary>
    private static void SetFarBodies(int l, SkySettings s, Matrix4x4 local, Renderer g)
    {
        var view = SpaceSky.View;
        var on = SpaceSky.Active && ReferenceEquals(SpaceSky.Sky, s);
        var bodies = on ? view.BodyCount : 0;
        var ships = on ? view.ShipCount : 0;
        // A pixel's size: the projection's vertical half-angle tangent over half the viewport.
        var pixel = g.Proj.M22 > 0 ? 2f / (g.Proj.M22 * g.ViewportHeight) : 1e-3f;
        Native.glUniform1f(Locs[l + UPixel], pixel);
        Native.glUniform1i(Locs[l + UBodyCount], bodies);
        Native.glUniform1i(Locs[l + UShipCount], ships);
        var stars = on ? view.StarCount : 0;
        Native.glUniform1i(Locs[l + UStarCount], stars);
        for (var i = 0; i < stars; i++)
        {
            ref readonly var o = ref view.Stars[i];
            var dir = Vector3.TransformNormal(o.Dir, local);
            StarPts[4 * i] = dir.X; StarPts[4 * i + 1] = dir.Y; StarPts[4 * i + 2] = dir.Z; StarPts[4 * i + 3] = o.Phase;
            StarCol[3 * i] = o.Color.X; StarCol[3 * i + 1] = o.Color.Y; StarCol[3 * i + 2] = o.Color.Z;
        }
        if (stars > 0)
        {
            fixed (float* p = StarPts)
                Native.glUniform4fv(Locs[l + UStarPts], stars, p);
            fixed (float* p = StarCol)
                Native.glUniform3fv(Locs[l + UStarCol], stars, p);
        }
        if (bodies + ships == 0)
            return;
        var back = Matrix4x4.Transpose(local); // sky axes -> game axes
        for (var i = 0; i < bodies; i++)
        {
            ref readonly var o = ref view.Bodies[i];
            var dir = Vector3.TransformNormal(o.Dir, local);
            var sun = Vector3.TransformNormal(o.SunDir, local);
            BodyPos[4 * i] = dir.X; BodyPos[4 * i + 1] = dir.Y; BodyPos[4 * i + 2] = dir.Z; BodyPos[4 * i + 3] = (float)o.AngularRadius;
            BodyCol[4 * i] = o.Color.X; BodyCol[4 * i + 1] = o.Color.Y; BodyCol[4 * i + 2] = o.Color.Z; BodyCol[4 * i + 3] = o.Phase * o.Light;
            BodySun[4 * i] = sun.X; BodySun[4 * i + 1] = sun.Y; BodySun[4 * i + 2] = sun.Z; BodySun[4 * i + 3] = o.Light;
            // Column j: the sky's axis j in the body's frame (sky -> game -> body).
            for (var j = 0; j < 3; j++)
            {
                var e = Vector3.TransformNormal(j == 0 ? Vector3.UnitX : j == 1 ? Vector3.UnitY : Vector3.UnitZ, back);
                var c = o.ToBodyX * e.X + o.ToBodyY * e.Y + o.ToBodyZ * e.Z;
                BodyRot[9 * i + 3 * j] = c.X; BodyRot[9 * i + 3 * j + 1] = c.Y; BodyRot[9 * i + 3 * j + 2] = c.Z;
            }
        }
        for (var i = 0; i < ships; i++)
        {
            ref readonly var o = ref view.Ships[i];
            var dir = Vector3.TransformNormal(o.Dir, local);
            ShipVec[4 * i] = dir.X; ShipVec[4 * i + 1] = dir.Y; ShipVec[4 * i + 2] = dir.Z; ShipVec[4 * i + 3] = ShipBrightness * o.Light * (0.3f + 0.7f * o.Phase);
        }
        fixed (float* p = BodyPos)
            Native.glUniform4fv(Locs[l + UBodyPos], bodies, p);
        fixed (float* p = BodyCol)
            Native.glUniform4fv(Locs[l + UBodyCol], bodies, p);
        fixed (float* p = BodySun)
            Native.glUniform4fv(Locs[l + UBodySun], bodies, p);
        fixed (float* p = BodyRot)
            Native.glUniformMatrix3fv(Locs[l + UBodyRot], bodies, false, p);
        if (ships > 0)
            fixed (float* p = ShipVec)
                Native.glUniform4fv(Locs[l + UShips], ships, p);
    }

    /// <summary>
    /// The noise value above which a pixel is cloud, for a coverage of 0-1, so that about that share of the cloud layer
    /// is covered. Calibrated once on the real noise texture with the shader's own mix (<see cref="Calibration"/>), so it
    /// holds whatever the noise looks like.
    /// </summary>
    public static float CoverageThreshold(float coverage)
    {
        if (coverage <= 0)
            return 2f; // never
        var table = Calibration;
        var f = Math.Clamp(coverage, 0f, 1f) * (table.Length - 1);
        var i = Math.Min((int)f, table.Length - 2);
        return table[i] + (table[i + 1] - table[i]) * (f - i);
    }

    /// <summary>The middle of the shader's soft cloud edge, above the threshold (smoothstep(thr, thr + 0.09, n)).</summary>
    private const float EdgeMid = 0.045f;

    private static float[]? _calibration;
    private static byte[]? _noiseCache;

    /// <summary>The cloud noise texels (made once; see <see cref="MakeNoise"/>).</summary>
    public static byte[] Noise => _noiseCache ??= MakeNoise();

    /// <summary>Thresholds for coverage 0, 1/32 ... 1: quantiles of the shader's noise mix over many layer positions.</summary>
    private static float[] Calibration
    {
        get
        {
            if (_calibration != null)
                return _calibration;
            var values = SampleMix(Noise, 40000, 77);
            Array.Sort(values);
            var table = new float[33];
            for (var k = 0; k <= 32; k++)
            {
                var q = 1f - k / 32f; // coverage c: the (1 - c) quantile is where cloud starts
                table[k] = values[Math.Clamp((int)(q * (values.Length - 1)), 0, values.Length - 1)] - EdgeMid;
            }
            table[32] = MathF.Min(table[32], -0.1f); // full coverage: everything
            return _calibration = table;
        }
    }

    /// <summary>The shader's cumulus noise mix at <paramref name="count"/> pseudo-random layer positions.</summary>
    private static float[] SampleMix(byte[] noise, int count, int seed)
    {
        var rng = new Random(seed);
        var values = new float[count];
        for (var k = 0; k < count; k++)
        {
            var u = rng.NextDouble() * 64;
            var v = rng.NextDouble() * 64;
            Texel(noise, u, v, out var r, out var g, out var b, out var a);
            var fbm = (r * 0.50f + g * 0.25f + b * 0.15f + a * 0.10f) / 255f;
            Texel(noise, u * 0.23, v * 0.23, out var br, out _, out _, out _);
            values[k] = fbm * 0.72f + br / 255f * 0.28f;
        }
        return values;
    }

    /// <summary>Cloud layer offsets in noise tiles, wrapped to 0-1 in double precision (cumulus xy, coverage variation zw).</summary>
    public static Vector4 WindOffsets(SkySettings s, double time)
    {
        var tiles = time * s.CloudSpeed / (4.0 * s.CloudScale);
        var h = s.CloudHeading * Math.PI / 180.0;
        double dx = -Math.Sin(h) * tiles, dz = Math.Cos(h) * tiles; // the pattern moves towards the heading (north = -z)
        return new Vector4((float)Frac(dx), (float)Frac(dz), (float)Frac(dx * 0.23), (float)Frac(dz * 0.23));
    }

    /// <summary>
    /// Cloud layer offsets for a weather map: the pattern has drifted <paramref name="drift"/> metres (x east, z south)
    /// with the simulated wind (Source/Weather/Weather.cs), in noise tiles wrapped to 0-1.
    /// </summary>
    public static Vector4 DriftOffsets(SkySettings s, Vector2 drift)
    {
        double tile = 4.0 * s.CloudScale;
        double dx = -drift.X / tile, dz = -drift.Y / tile; // the noise is sampled at p + offset: moving it east samples further west
        return new Vector4((float)Frac(dx), (float)Frac(dz), (float)Frac(dx * 0.23), (float)Frac(dz * 0.23));
    }

    private static Vector2 CirrusOffset(SkySettings s, double time)
    {
        var tiles = time * s.CloudSpeed * 1.5 / (4.0 * s.CloudScale);
        var h = s.CloudHeading * Math.PI / 180.0;
        return new Vector2((float)Frac(-Math.Sin(h) * tiles * 0.3), (float)Frac(Math.Cos(h) * tiles * 0.3));
    }

    private static double Frac(double v) => v - Math.Floor(v);

    /// <summary>Turns <paramref name="d"/> round the vertical axis by <paramref name="radians"/> (the shader's image rotation).</summary>
    public static Vector3 Rotate(Vector3 d, float radians)
    {
        float c = MathF.Cos(radians), sn = MathF.Sin(radians);
        return new Vector3(d.X * c - d.Z * sn, d.Y, d.X * sn + d.Z * c);
    }

    // ---- Noise ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// The cloud noise: <see cref="NoiseSize"/> squared RGBA8, each channel tiling value noise (quintic interpolation)
    /// with 4, 8, 16 and 32 cells across, stretched to the full 0-255 range. Deterministic.
    /// </summary>
    public static byte[] MakeNoise()
    {
        const int n = NoiseSize;
        var px = new byte[n * n * 4];
        var plane = new float[n * n];
        int[] cells = [4, 8, 16, 32];
        for (var c = 0; c < 4; c++)
        {
            var k = cells[c];
            var rng = new Random(9173 + c * 101);
            var lattice = new float[k * k];
            for (var i = 0; i < lattice.Length; i++)
                lattice[i] = (float)rng.NextDouble();
            float lo = float.MaxValue, hi = float.MinValue;
            for (var y = 0; y < n; y++)
                for (var x = 0; x < n; x++)
                {
                    float fx = x * k / (float)n, fy = y * k / (float)n;
                    int x0 = (int)fx, y0 = (int)fy;
                    float tx = Quintic(fx - x0), ty = Quintic(fy - y0);
                    int x1 = (x0 + 1) % k, y1 = (y0 + 1) % k;
                    x0 %= k;
                    y0 %= k;
                    var a = lattice[y0 * k + x0] + (lattice[y0 * k + x1] - lattice[y0 * k + x0]) * tx;
                    var b = lattice[y1 * k + x0] + (lattice[y1 * k + x1] - lattice[y1 * k + x0]) * tx;
                    var v = a + (b - a) * ty;
                    plane[y * n + x] = v;
                    lo = MathF.Min(lo, v);
                    hi = MathF.Max(hi, v);
                }
            var scale = 255f / MathF.Max(hi - lo, 1e-6f);
            for (var i = 0; i < plane.Length; i++)
                px[i * 4 + c] = (byte)Math.Clamp((int)MathF.Round((plane[i] - lo) * scale), 0, 255);
        }
        return px;
    }

    private static float Quintic(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

    /// <summary>
    /// The share of the cloud layer covered at <paramref name="coverage"/>, measured on <paramref name="noise"/> with the
    /// shader's own mix (the self-test checks coverage means what it says).
    /// </summary>
    public static float MeasuredCoverage(byte[] noise, float coverage)
    {
        var thr = CoverageThreshold(coverage);
        var values = SampleMix(noise, 20000, 4242); // other positions than the calibration's, so this isn't circular
        return values.Count(v => v > thr + EdgeMid) / (float)values.Length;
    }

    private static float Texel(byte[] noise, double u, double v, out float r, out float g, out float b, out float a)
    {
        const int n = NoiseSize;
        var x = (int)((u - Math.Floor(u)) * n) % n;
        var y = (int)((v - Math.Floor(v)) * n) % n;
        var i = (y * n + x) * 4;
        (r, g, b, a) = (noise[i], noise[i + 1], noise[i + 2], noise[i + 3]);
        return r;
    }

    // ---- GL setup -------------------------------------------------------------------------------------------------

    private static bool EnsureReady()
    {
        if (_ready || _failed)
            return _ready;
        try
        {
            _vao = GenVertexArray(); // core profile needs a bound VAO even with no vertex buffers
            _noise = MakeNoiseTexture();
            Native.glEnable(GlCapability.TextureCubeMapSeamless); // no seams between cube faces
            Timer.Init();
            _ready = true;
            Console.WriteLine($"[sky] sky renderer ready, GPU timer {(Timer.Available ? "on" : "unavailable")}, noise {NoiseSize}x{NoiseSize} RGBA8, GL error 0x{GlDebug.Error():X}");
        }
        catch (Exception ex)
        {
            _failed = true;
            Console.WriteLine($"[sky] sky renderer failed, maps keep their flat sky colour (the light still follows their sky): {ex.Message}");
        }
        return _ready;
    }

    /// <summary>Builds one kind of sky's program on first use (a map with an image sky, or the other quality, builds its own).</summary>
    private static bool EnsureProgram(int variant)
    {
        if (Built[variant])
            return true;
        if (_failed)
            return false;
        try
        {
            using var vs = CreateShader(GlShaderType.Vertex).SetSource(RenderCaps.Glsl(VertexSrc)).Compile();
            using var fs = CreateShader(GlShaderType.Fragment).SetSource(RenderCaps.Glsl(VariantSource(variant))).Compile();
            var program = CreateProgram().Attach(vs, fs).Link();
            GlDebug.Label(GL_PROGRAM, program.Id, "SkyRenderer");
            DetachShader(program, vs);
            DetachShader(program, fs);
            Lighting.Upload(program); // SkyGradient's colours follow the map's sky like every other shader's (also binds it)
            for (var i = 0; i < ULocs; i++)
                Locs[variant * ULocs + i] = Uniform(program, UniformNames[i]);
            Native.glUniform1i(Uniform(program, "uNoise"), (int)NoiseUnit);
            Native.glUniform1i(Uniform(program, "uCube"), (int)CubeUnit);
            Native.glUniform1i(Uniform(program, "uPano"), (int)PanoUnit);
            Native.glUniform1i(Uniform(program, "uWx0"), (int)Weather.SkyUnitA);
            Native.glUniform1i(Uniform(program, "uWx1"), (int)Weather.SkyUnitB);
            Programs[variant] = program;
            Built[variant] = true;
            Console.WriteLine($"[sky] sky shader {variant} ({VariantNames[variant]}) ready, GL error 0x{GlDebug.Error():X}");
            return true;
        }
        catch (Exception ex)
        {
            _failed = true;
            Console.WriteLine($"[sky] sky shader {variant} ({VariantNames[variant]}) failed, maps keep their flat sky colour (the light still follows their sky): {ex.Message}");
            return false;
        }
    }

    private static readonly string[] VariantNames = ["procedural, High", "procedural, Low", "cube map", "panorama"];

    private static int Uniform(GlProgram program, string name)
    {
        Span<byte> z = stackalloc byte[name.Length + 1];
        for (var i = 0; i < name.Length; i++)
            z[i] = (byte)name[i];
        z[name.Length] = 0;
        fixed (byte* p = z)
            return Native.glGetUniformLocation(program, p);
    }

    private static uint MakeNoiseTexture()
    {
        var px = Noise;
        GlTexture tex = default;
        Native.glGenTextures(1, &tex);
        Native.glActiveTexture(GL_TEXTURE0 + NoiseUnit);
        Native.glBindTexture(GL_TEXTURE_2D, tex.Id);
        Native.glPixelStorei(GL_UNPACK_ALIGNMENT, 1);
        fixed (byte* p = px)
            Native.glTexImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA8, NoiseSize, NoiseSize, 0, GL_RGBA, GL_UNSIGNED_BYTE, p);
        Native.glGenerateMipmap(GL_TEXTURE_2D);
        Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR_MIPMAP_LINEAR);
        Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
        Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_REPEAT);
        Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_REPEAT);
        Native.glActiveTexture(GL_TEXTURE0);
        return tex.Id;
    }

    /// <summary>The GL texture for an image sky, uploaded on first use (a few are kept).</summary>
    private static uint ImageTexture(SkyImage img)
    {
        for (var i = 0; i < ImageTextures.Count; i++)
            if (ReferenceEquals(ImageTextures[i].Image, img))
                return ImageTextures[i].Texture;
        if (ImageTextures.Count >= MaxImageTextures)
        {
            var old = new GlTexture(ImageTextures[0].Texture);
            Native.glDeleteTextures(1, &old);
            ImageTextures.RemoveAt(0);
        }
        GlTexture tex = default;
        Native.glGenTextures(1, &tex);
        var unit = img.Type == SkyType.Cubemap ? CubeUnit : PanoUnit;
        Native.glActiveTexture(GL_TEXTURE0 + unit);
        Native.glPixelStorei(GL_UNPACK_ALIGNMENT, 1);
        if (img.Type == SkyType.Cubemap)
        {
            Native.glBindTexture(GL_TEXTURE_CUBE_MAP, tex.Id);
            for (var f = 0; f < 6; f++)
                fixed (byte* p = img.Faces[f])
                    Native.glTexImage2D(GL_TEXTURE_CUBE_MAP_POSITIVE_X + (uint)f, 0, (int)GL_RGBA8, img.Width, img.Height, 0, GL_RGBA, GL_UNSIGNED_BYTE, p);
            Native.glGenerateMipmap(GL_TEXTURE_CUBE_MAP);
            Native.glTexParameteri(GL_TEXTURE_CUBE_MAP, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR_MIPMAP_LINEAR);
            Native.glTexParameteri(GL_TEXTURE_CUBE_MAP, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
            Native.glTexParameteri(GL_TEXTURE_CUBE_MAP, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
            Native.glTexParameteri(GL_TEXTURE_CUBE_MAP, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
            Native.glTexParameteri(GL_TEXTURE_CUBE_MAP, GL_TEXTURE_WRAP_R, (int)GL_CLAMP_TO_EDGE);
        }
        else
        {
            Native.glBindTexture(GL_TEXTURE_2D, tex.Id);
            if (img.Rgb is { } rgb)
                fixed (float* p = rgb)
                    Native.glTexImage2D(GL_TEXTURE_2D, 0, (int)GL_RGB16F, img.Width, img.Height, 0, GL_RGB, GL_FLOAT, p);
            else
                fixed (byte* p = img.Rgba)
                    Native.glTexImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA8, img.Width, img.Height, 0, GL_RGBA, GL_UNSIGNED_BYTE, p);
            // No mipmaps: the u wrap seam would pick a tiny mip there. Sky images are smooth, so plain bilinear is fine.
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_REPEAT);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
        }
        Native.glActiveTexture(GL_TEXTURE0);
        ImageTextures.Add((img, tex.Id));
        Console.WriteLine($"[sky] uploaded {(img.Type == SkyType.Cubemap ? $"cubemap 6x {img.Width}x{img.Height}" : $"panorama {img.Width}x{img.Height}{(img.Hdr ? " HDR (RGB16F)" : "")}")}, "
                          + $"{img.GpuBytes / 1024} KB, decoded by {img.Decoder}, GL error 0x{GlDebug.Error():X}");
        return tex.Id;
    }

    // ---- GPU timing -----------------------------------------------------------------------------------------------

    /// <summary>Average sky GPU milliseconds over the window since <see cref="ResetWindow"/> (-1 if no timer results yet).</summary>
    public static double WindowGpuMs => Timer.WindowSamples > 0 ? Timer.WindowMs / Timer.WindowSamples : -1;

    /// <summary>Starts a new measuring window for <see cref="WindowGpuMs"/> (the smoke test uses one per preset).</summary>
    public static void ResetWindow() => Timer.ResetWindow();

    /// <summary>
    /// Reads back the sky's finished GPU timings (never waits). Call it between timed passes, not inside one: polling a
    /// query makes most drivers submit the commands so far, and in a CPU-bound frame the GPU then sits idle until the
    /// CPU submits more, which a timestamp range round the poll counts. It used to poll inside <see cref="Draw"/>, so the
    /// F9 window's Sky pass could take in the CPU time of the horde drawn after it (0.85-3.2 ms on Horde Stress).
    /// </summary>
    public static void CollectTimer() => Timer.Collect();

    /// <summary>
    /// Timestamp queries around the sky draw, a few frames in flight, read back when ready; logs a "[sky]" line every
    /// 5 seconds while a sky is being drawn.
    /// </summary>
    private static class Timer
    {
        private const int Ring = 4;
        private static readonly GlQuery[] Queries = new GlQuery[Ring * 2];
        private static readonly bool[] Pending = new bool[Ring];
        public static bool Available;
        private static int _frame;
        private static bool _inFrame;
        private static double _logMs, _logAt;
        private static int _logSamples, _logFrames;
        public static double WindowMs;
        public static int WindowSamples;
        private static Map? _map;
        private static SkySettings? _sky;
        private static SkyQuality _quality;
        private static int _vw, _vh;
        private static Map? _logMap;
        private static int _logsLeft; // the periodic GPU line: the first few per map only (a log line allocates; play would never stop paying)

        public static void Init()
        {
            if (Native.glGenQueries == null || Native.glQueryCounter == null || Native.glGetQueryObjectui64v == null || Native.glGetQueryObjectiv == null)
                return;
            fixed (GlQuery* q = Queries)
                Native.glGenQueries(Queries.Length, q);
            Available = true;
        }

        public static void ResetWindow()
        {
            Collect();
            WindowMs = 0;
            WindowSamples = 0;
        }

        public static void Begin(Map map, SkySettings sky, SkyQuality quality)
        {
            _map = map;
            _sky = sky;
            _quality = quality;
            _inFrame = false;
            if (!Available)
                return;
            var slot = _frame % Ring; // (read back by CollectTimer, outside the timed range)
            if (Pending[slot])
                return;
            Native.glQueryCounter(Queries[slot * 2].Id, GL_TIMESTAMP);
            _inFrame = true;
        }

        public static void End()
        {
            if (_inFrame)
            {
                var slot = _frame % Ring;
                Native.glQueryCounter(Queries[slot * 2 + 1].Id, GL_TIMESTAMP);
                Pending[slot] = true;
                _frame++;
            }
            _logFrames++;
            var now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            if (_logAt == 0)
            {
                _logAt = now + 3;
                int* vp = stackalloc int[4];
                Native.glGetIntegerv(GL_VIEWPORT, vp);
                (_vw, _vh) = (vp[2], vp[3]);
            }
            if (now < _logAt)
                return;
            _logAt = now + 5;
            if (!ReferenceEquals(_logMap, _map))
                (_logMap, _logsLeft) = (_map, 3);
            if (_logsLeft <= 0)
            {
                _logMs = 0;
                _logSamples = _logFrames = 0;
                return;
            }
            _logsLeft--;
            int* v = stackalloc int[4];
            Native.glGetIntegerv(GL_VIEWPORT, v);
            (_vw, _vh) = (v[2], v[3]);
            var gpu = _logSamples > 0 ? $"{_logMs / _logSamples:0.000} ms GPU" : "GPU time unavailable";
            Console.WriteLine($"[sky] {_map?.Name}: {_sky?.Describe()}, quality {_quality}: {gpu} (avg of {_logSamples} timed of {_logFrames} frames) at {_vw}x{_vh}");
            _logMs = 0;
            _logSamples = _logFrames = 0;
        }

        public static void Collect()
        {
            if (!Available)
                return;
            for (var s = 0; s < Ring; s++)
            {
                if (!Pending[s])
                    continue;
                int available;
                Native.glGetQueryObjectiv(Queries[s * 2 + 1].Id, GL_QUERY_RESULT_AVAILABLE, &available);
                if (available == 0)
                    continue;
                ulong t0, t1;
                Native.glGetQueryObjectui64v(Queries[s * 2].Id, GL_QUERY_RESULT, &t0);
                Native.glGetQueryObjectui64v(Queries[s * 2 + 1].Id, GL_QUERY_RESULT, &t1);
                Pending[s] = false;
                var ms = t1 > t0 ? (t1 - t0) / 1e6 : 0;
                _logMs += ms;
                _logSamples++;
                WindowMs += ms;
                WindowSamples++;
            }
        }
    }
}
