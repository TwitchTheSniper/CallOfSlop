using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// Volumetric cumulus (Karl, 2026-11-30: "change this generic weather pattern above planets and beautify it"): the sky's
/// flat cloud layer made a real layer of cloud with depth, drawn the planet engine's way (mtdsvvzbff-stack/game-engine,
/// src/Planet.App/CloudDraw.cs, cut down). After the opaque world, one pass at half the window's size marches each
/// pixel's ray through a shell round the planetoid from the cloud base to the
/// tops, stopping at what the world drew there. The shapes come from the baked noise volumes of <see cref="CloudNoise"/>
/// (Perlin-Worley heaps eroded by Worley detail), the cover from the sky's coverage and a slow field over it, and over a
/// planetoid with rain from the storm cells (<see cref="RainStorm"/>): a shower is a heaped cumulus over its rain, a
/// thunderstorm a tower up to about 9 km with an anvil, so what rains and flashes is the cloud you see. Light: the sun
/// through a short march towards it (self-shadowing), scattered by the HG-Draine phase function with multiple-scattering
/// octaves (<see cref="CloudOptics"/>: silver linings looking towards the sun, bright sides, grey undersides), the sky's
/// ambient from above, a lightning flash, and the distance haze into the sky's own gradient. A second pass lays it over
/// the picture where nothing nearer than the cloud layer was drawn (so a ship's outline stays sharp).
/// The pattern drifts round the planetoid's axis at the trade wind (the rain's when there is one), as the storm cells do,
/// from the space clock: every player sees the same clouds. Looks only; nothing on the wire.
/// <para>On with Sky quality High (Low keeps the flat gradient sky); --no-volume-clouds. Cost: <see cref="Steps"/>
/// (up to <see cref="StepsMost"/> on a long grazing ray) samples a half-size pixel where the ray crosses the layer, <see cref="LightSteps"/> more where there is cloud.</para>
/// </summary>
public static unsafe partial class CloudVolume
{
    /// <summary>Samples along each view ray through the layer, and towards the sun from each cloudy one.</summary>
    public const int Steps = 40, StepsMost = 72, LightSteps = 4;

    /// <summary>Storm cells passed to the shader at most (the nearest).</summary>
    public const int MaxCells = 12;

    /// <summary>How far a ray is marched (m).</summary>
    public const float MaxDistance = 60000f;

    /// <summary>How tall the ordinary cumulus can be over the base (m), and a thunderstorm's top over the ground.</summary>
    public const float CumulusDepth = 2600f, StormTop = 9500f;

    /// <summary>The noise tiles (m): the cloud shapes, their eroded edges, and the slow field of more or less cloud.</summary>
    public const float ShapeTile = 9000f, DetailTile = 1500f, CoverTile = 72000f;

    /// <summary>--no-volume-clouds: the old flat layer whatever the setting.</summary>
    public static bool ForcedOff;

    /// <summary>True when this frame's clouds are the volume (the sky's flat cumulus is then left out). Set by <see cref="Plan"/>.</summary>
    public static bool Active { get; private set; }

    /// <summary>True while the game's own frame is drawn (Program.Render sets it round DrawArena and the post passes): only that frame calls <see cref="Apply"/>, so only it may leave the sky's flat cumulus out (the lobby, the menus' background and the picture tools keep it).</summary>
    public static bool MainFrame;

    /// <summary>The clock the pattern drifts on (s): the space clock where there is one.</summary>
    public static double Clock;

    private const int UnitDepth = 17, UnitShape = 28, UnitDetail = 29, UnitCloud = 30;

    private const string QuadVs = """
        #version 460 core
        out vec2 vUv;
        void main()
        {
            vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
            vUv = p;
            gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
        }
        """;

    // The layer's geometry, shared by the march and the lay pass: where along a ray (from the eye, relative to the
    // planet's centre) it is in the shell between the cloud base and the highest top.
    private const string ShellGlsl = """
        uniform mat4 uInvVp;       // clip to world less the render origin
        uniform vec3 uEyeRel;      // the camera, from the origin
        uniform vec4 uPlanet;      // xyz: the planet's centre less the origin; w: its ground radius
        uniform vec4 uLayer;       // x: base (m over the ground), y: the ordinary tops, z: coverage 0-1, w: extinction per m at full density
        uniform vec4 uLayer2;      // x: the highest top (storms), y: the march's reach, z: haze distance (m), w: cloud bottom darkening

        vec2 SphereHit(vec3 e, float le, vec3 rd, float r)
        {
            float b = dot(e, rd);
            float c = (le - r) * (le + r);
            float disc = b * b - c;
            if (disc < 0.0)
                return vec2(1e30, -1e30);
            float s = sqrt(disc);
            return vec2(-b - s, -b + s);
        }

        // The part of the ray (rd from the eye) in the cloud shell, clipped to [0, tEnd]; x > y: none.
        vec2 Shell(vec3 rd, float tEnd)
        {
            vec3 e = uEyeRel - uPlanet.xyz;
            float le = length(e);
            float rb = uPlanet.w + uLayer.x, rt = uPlanet.w + uLayer2.x;
            vec2 o = SphereHit(e, le, rd, rt);
            if (o.y <= 0.0 || o.x > o.y)
                return vec2(1.0, 0.0);
            float t0 = max(o.x, 0.0), t1 = o.y;
            vec2 i = SphereHit(e, le, rd, rb);
            if (i.x <= i.y)
            {
                if (i.x > 0.0)
                    t1 = min(t1, i.x);
                else if (i.y > 0.0)
                    t0 = max(t0, i.y);
            }
            return vec2(t0, min(t1, tEnd));
        }

        // The ray through this pixel and how far the world drawn there is (1e30: sky).
        vec3 PixelRay(vec2 uv, float nd, out float sceneD)
        {
        #if !REVZ
            nd = nd * 2.0 - 1.0;
        #endif
            vec4 h = uInvVp * vec4(uv * 2.0 - 1.0, nd, 1.0);
            vec3 ray = h.xyz / h.w - uEyeRel;
            sceneD = length(ray);
        #if REVZ
            if (nd <= 0.0) sceneD = 1e30;
        #else
            if (nd >= 1.0) sceneD = 1e30;
        #endif
            return ray / max(length(ray), 1e-4);
        }
        """;

    // The cloud's density, shared by the march and the cloud shadow (CloudShade): the noise, the storm cells and the layer's shape.
    private const string DensityGlsl = """
        uniform sampler3D uShapeTex;
        uniform sampler3D uDetailTex;
        uniform vec4 uScale;       // x: 1 / shape tile, y: 1 / detail tile, z: 1 / cover tile, w: droplet size (micrometres)
        uniform float uPix;        // a half-size pixel's width per metre of distance (for the noise's mip level: a loop has no derivatives)
        uniform mat3 uSpin;        // planet-centred point to the drifting pattern's frame
        uniform vec3 uShift;       // a shift of the pattern (m; 0 for now)
        uniform int uCellN;
        uniform vec4 uCellA[12];   // the storm cells near: xyz the direction from the centre, w the cloud's reach (m)
        uniform vec4 uCellB[12];   // x: strength 0-1, y: how much of a thunderstorm 0-1

        // How much a storm cell lifts the cloud here (0-1) and how much of it is a thunderstorm.
        vec2 Storms(vec3 n)
        {
            vec2 k = vec2(0.0);
            for (int i = 0; i < uCellN; i++)
            {
                vec4 a = uCellA[i];
                float d = length(n - a.xyz) * uPlanet.w;
                float f = uCellB[i].x * (1.0 - smoothstep(0.35 * a.w, a.w, d));
                if (f > k.x) k = vec2(f, uCellB[i].y);
            }
            return k;
        }

        // Cloud density (0-1) at x (from the planet's centre), alt metres over the ground; storm from Storms.
        float Density(vec3 x, float alt, vec2 storm, bool detail, float t)
        {
            float top = mix(uLayer.y, uLayer2.x, storm.x * storm.y);
            top = max(top, uLayer.y + 1800.0 * storm.x);
            float h = (alt - uLayer.x) / (top - uLayer.x);
            if (h <= 0.0 || h >= 1.0)
                return 0.0;
            vec3 q = uSpin * x + uShift;
            float foot = max(t * uPix, 1.0); // (metres a pixel covers there)
            float low = textureLod(uShapeTex, q * uScale.z, max(log2(foot * uScale.z * 128.0), 0.0)).g;
            float cov = clamp(uLayer.z * 0.78 + (low - 0.5) * 2.6, 0.0, 1.0);
            cov = max(cov, min(storm.x * 1.25, 1.0));
            if (cov <= 0.01)
                return 0.0;
            // A thunderstorm's anvil: the top spreads out wide.
            float anvil = storm.y * storm.x * smoothstep(0.72, 0.9, h) * (1.0 - smoothstep(0.96, 1.0, h));
            // Flat bases, heaped rounded tops.
            float prof = smoothstep(0.0, mix(0.14, 0.06, storm.x), h) * (1.0 - smoothstep(0.35, 1.0, h)); // (a soft, ragged base in fair weather; a storm's is flat and hard)
            vec4 s = textureLod(uShapeTex, q * uScale.x, max(log2(foot * uScale.x * 128.0), 0.0));
            float fbm = s.g * 0.625 + s.b * 0.25 + s.a * 0.125;
            float n = s.r * 0.6 + fbm * 0.4;
            float th = mix(0.86, 0.16, cov);
            float v = n - (1.0 - prof) * 0.42 + anvil * 0.35;
            if (detail)
            {
                vec3 dt = textureLod(uDetailTex, q * uScale.y, max(log2(foot * uScale.y * 32.0), 0.0)).rgb;
                float df = dt.r * 0.625 + dt.g * 0.25 + dt.b * 0.125;
                v -= (df - 0.5) * mix(0.16, 0.08, h) * (1.0 - storm.x * 0.5); // wisps eaten out of the edges, more under the base
            }
            return clamp((v - th) / 0.09, 0.0, 1.0);
        }
        """;

    private static readonly string MarchFs = "#version 460 core\n" + Lighting.Glsl + ShellGlsl + DensityGlsl + """
        in vec2 vUv;
        out vec4 FragColor;
        uniform sampler2D uDepthTex;
        uniform vec3 uFlash;       // a lightning flash's light in the cloud
        uniform vec3 uAlbedo;      // the sky's cloud colour (SkySettings.CloudColor)
        uniform vec3 uShade;       // ...and its shade under the base (SkySettings.CloudShade)
        uniform mat3 uSkyLocal;    // world direction to the sky gradient's frame (a planetoid's local up is +y)

        const int Steps = 40, StepsMost = 72;
        const int LightSteps = 4;
        const float PI = 3.14159265;

        float Hgp(float g, float mu)
        {
            float d = 1.0 + g * g - 2.0 * g * mu;
            return (1.0 - g * g) / (4.0 * PI * d * sqrt(d));
        }
        // The HG-Draine phase function for droplets d micrometres across (CloudOptics.Phase), capped.
        float Phase(float mu, float d)
        {
            d = clamp(d, 5.0, 50.0);
            float gHg = exp(-0.0990567 / (d - 1.67154));
            float gD = exp(-2.20679 / (d + 3.91029) - 0.428934);
            float a = exp(3.62489 - 8.29288 / (d + 5.52825));
            float wD = exp(-0.599085 / (d - 0.641583) - 0.665888);
            float dr = Hgp(gD, mu) * (1.0 + a * mu * mu) / (1.0 + a * (1.0 + 2.0 * gD * gD) / 3.0);
            return min((1.0 - wD) * Hgp(gHg, mu) + wD * dr, 10.0);
        }
        // Sunlight scattered to the eye by a sample whose optical depth to the sun is od (CloudOptics.SunScatter).
        float SunScatter(float od, float p)
        {
            float iso = 1.0 / (4.0 * PI), sum = 0.0, a = 1.0;
            for (int o = 0; o < 3; o++, a *= 0.5)
                sum += a * exp(-a * od) * (iso + (p - iso) * a);
            return sum * 4.5;
        }

        void main()
        {
            float sceneD;
            vec3 rd = PixelRay(vUv, texture(uDepthTex, vUv).r, sceneD);
            vec2 seg = Shell(rd, min(sceneD, uLayer2.y));
            if (seg.x >= seg.y)
            {
                FragColor = vec4(0.0, 0.0, 0.0, 1.0);
                return;
            }
            vec3 e = uEyeRel - uPlanet.xyz;
            // White-noise start (a structured pattern shows as stairs along long grazing rays); the tent in the lay pass smooths it.
            float jitter = fract(sin(dot(gl_FragCoord.xy, vec2(12.9898, 78.233))) * 43758.5453);
            float mu = dot(rd, uSunDir);
            float phase = Phase(mu, uScale.w);
            vec3 sky = SkyGradient(normalize(uSkyLocal * rd));
            vec3 scat = vec3(0.0);
            float trans = 1.0, tSum = 0.0, wSum = 0.0;
            // How far the cloud base's horizon is: the eye's horizon plus the base's own.
            float R = uPlanet.w, le = length(e), rb = R + uLayer.x;
            float limb = max(sqrt(max(le * le - R * R, 0.0)) + sqrt(max(rb * rb - R * R, 0.0)), 25000.0);
            float len = seg.y - seg.x;
            float prevT = seg.x;
            // More samples along a long ray (a grazing one through the layer towards the horizon), at most StepsMost.
            int steps = clamp(int(len / 220.0), Steps, StepsMost);
            for (int k = 0; k < steps; k++)
            {
                float u = (float(k) + jitter) / float(steps);
                float t = seg.x + len * u * u;
                float dt = t - prevT;
                prevT = t;
                vec3 x = e + rd * t;
                float r = length(x);
                vec3 up = x / r;
                float alt = r - uPlanet.w;
                vec2 storm = uCellN > 0 ? Storms(up) : vec2(0.0);
                float d = Density(x, alt, storm, true, t) * (1.0 - smoothstep(0.85 * limb, 1.15 * limb, t)); // (thins towards the limb: the layer hugs a small world, not a collar over its edge)
                if (d <= 0.001)
                    continue;
                float sigma = d * uLayer.w * (1.0 + storm.x);
                // Towards the sun: a short march for the cloud's own shadow.
                float day = smoothstep(-0.06, 0.08, dot(uSunDir, up));
                float od = 0.0;
                if (day > 0.0)
                {
                    float step = 70.0;
                    vec3 lp = x;
                    for (int j = 0; j < LightSteps; j++)
                    {
                        lp += uSunDir * step;
                        float lr = length(lp);
                        od += Density(lp, lr - uPlanet.w, storm, false, t + 1000.0) * step;
                        step *= 2.2;
                    }
                    od *= uLayer.w * (1.0 + storm.x);
                }
                float top = max(mix(uLayer.y, uLayer2.x, storm.x * storm.y), uLayer.y + 1800.0 * storm.x);
                float h = clamp((alt - uLayer.x) / (top - uLayer.x), 0.0, 1.0);
                vec3 light = uSunColor * (SunScatter(od, phase) * day * 2.6) * uAlbedo;
                // The light from round about: the sky's own cloud shade under the base (SkySettings.CloudShade, as bright
                // as the day's ambient), the zenith's colour and the cloud's white on the tops; darker under a storm.
                float dayLum = clamp(dot(uAmbSky, vec3(0.2126, 0.7152, 0.0722)) * 2.2, 0.04, 1.3);
                vec3 amb = mix(mix(uShade, uSkyZenith, 0.25) * dayLum, (uSkyZenith * 0.6 + uAlbedo * 0.3) * dayLum, sqrt(h)); // (shade blue-grey, the sun's side warm white)
                amb *= 1.0 - uLayer2.w * storm.x * (1.0 - h);
                light += amb + uFlash * (1.0 - 0.5 * h);
                float through = exp(-sigma * dt);
                float absorbed = trans * (1.0 - through);
                scat += absorbed * light;
                tSum += absorbed * t;
                wSum += absorbed;
                trans *= through;
                if (trans < 0.01)
                    break;
            }
            float alpha = 1.0 - trans;
            if (alpha < 0.002)
            {
                FragColor = vec4(0.0, 0.0, 0.0, 1.0);
                return;
            }
            // The air between the eye and the cloud: far cloud fades into the sky's own colour.
            float tMean = tSum / max(wSum, 1e-5);
            float haze = 1.0 - exp(-tMean / uLayer2.z);
            scat = mix(scat, sky * alpha, haze);
            FragColor = vec4(scat, trans);
        }
        """;

    // Laid over the picture: colour x what got through + what the cloud scattered, the alpha (the bloom's mark) left
    // alone; a pixel whose world is nearer than the cloud layer keeps its own colour (the half-size cloud can't blur
    // over a ship's outline).
    private static readonly string LayFs = "#version 460 core\n" + ShellGlsl + """
        in vec2 vUv;
        out vec4 FragColor;
        uniform sampler2D uDepthTex;
        uniform sampler2D uCloudTex;
        void main()
        {
            float sceneD;
            vec3 rd = PixelRay(vUv, texture(uDepthTex, vUv).r, sceneD);
            vec2 seg = Shell(rd, min(sceneD, uLayer2.y));
            if (seg.x >= seg.y)
                discard;
            // A small tent over the half-size cloud: smooths the march's start pattern away.
            vec2 px = 1.0 / vec2(textureSize(uCloudTex, 0));
            vec4 c = texture(uCloudTex, vUv) * 0.28
                   + (texture(uCloudTex, vUv + px * vec2(0.75, 0.75)) + texture(uCloudTex, vUv + px * vec2(-0.75, 0.75))
                    + texture(uCloudTex, vUv + px * vec2(0.75, -0.75)) + texture(uCloudTex, vUv - px * 0.75)) * 0.12
                   + (texture(uCloudTex, vUv + px * vec2(1.6, 0.0)) + texture(uCloudTex, vUv - px * vec2(1.6, 0.0))
                    + texture(uCloudTex, vUv + px * vec2(0.0, 1.6)) + texture(uCloudTex, vUv - px * vec2(0.0, 1.6))) * 0.06;
            if (c.a > 0.998)
                discard;
            FragColor = c;
        }
        """;

    private static GlProgram _march, _lay;
    private static GlVertexArray _vao;
    private static int _lAlbedo, _lShade, _lPix, _lInvVp, _lEye, _lPlanet, _lLayer, _lLayer2, _lScale, _lSpin, _lShift, _lFlash, _lSkyLocal, _lCellN, _lCellA, _lCellB;
    private static int _yInvVp, _yEye, _yPlanet, _yLayer, _yLayer2;
    private static uint _tex, _shape, _detail;
    private static GlFramebuffer _fbo;
    private static int _w, _h;
    private static bool _ready, _broken;
    private static Task<(byte[] Shape, byte[] Detail)>? _bake;
    private static readonly float[] CellA = new float[4 * MaxCells], CellB = new float[4 * MaxCells];

    // This frame's plan (Plan): the layer and its look.
    private static SkySettings? _sky;
    private static float _base, _top, _cover, _ext;

    /// <summary>
    /// Whether this frame's clouds are the volume, decided before the sky is drawn (it leaves its flat cumulus out then):
    /// a procedural sky with clouds at High, the noise baked, not away in space.
    /// </summary>
    public static void Plan(Map map, SkyQuality quality, bool away)
    {
        Active = false;
        _sky = null;
        if (!MainFrame || away || _broken || ForcedOff || quality != SkyQuality.High || map.Planetoid == null || map.Skybox is not { Type: SkyType.Procedural } s || s.CloudDensity <= 0f || SpaceSky.Away)
            return;
        var cover = s.CloudCoverage + (1f - s.CloudCoverage) * SkyRenderer.WeatherCover * 0.6f;
        if (cover <= 0.01f && !RainStorm.Active)
            return;
        if (!NoiseReady() || !Init())
            return;
        _sky = s;
        _cover = cover;
        _base = s.CloudAltitude;
        _top = _base + MathF.Max(900f, CumulusDepth * (0.45f + 0.55f * cover));
        _ext = 0.014f * Math.Clamp(s.CloudDensity, 0.2f, 1.5f);
        Active = true;
    }

    /// <summary>The cloud over the opaque world drawn so far (after the ambient occlusion, before the volumetric fog and the blended effects).</summary>
    public static void Apply(Renderer gfx, int w, int h)
    {
        if (!Active || _sky is not { } s || !Init())
            return;
        var map = World.Map;
        var depth = PostFx.FreshDepth(gfx, w, h);
        if (depth == 0)
            return;
        Size(Math.Max(w / 2, 1), Math.Max(h / 2, 1));
        var origin = gfx.Origin;
        if (!Matrix4x4.Invert(gfx.ViewProjRelative, out var inv))
            return;
        var eyeRel = gfx.CameraPosition - origin;

        // The shell round the planetoid; the pattern turns round its axis with the wind.
        var pl = map.Planetoid!;
        var centre = pl.Center - origin;
        var ground = pl.Ground;
        var wind = map.Rain?.Wind ?? s.CloudSpeed;
        var radius = Math.Max(pl.Radius, 100.0);
        var angle = -(Clock * wind / radius) % (2 * Math.PI); // (the cells' drift round +Y, RainStorm.CellsAt)
        var spin = Matrix4x4.CreateRotationY((float)angle);
        var shift = Vector3.Zero;
        PlanetRenderer.LocalAxes(pl, gfx.CameraPosition, out var right, out var up, out var south);
        var skyLocal = new Matrix4x4(right.X, up.X, south.X, 0, right.Y, up.Y, south.Y, 0, right.Z, up.Z, south.Z, 0, 0, 0, 0, 1);
        var storms = PackCells(map, gfx.CameraPosition, (_top - _base) * 2.5f);
        var stormTop = storms > 0 ? MathF.Max(StormTop, _top + 2000f) : _top;
        var haze = 30000f;
        if (RainStorm.Active) // (in rain the cloud overhead greys into the downpour; the humid haze alone doesn't hide it)
            haze += (MathF.Min(haze, MathF.Max(RainStorm.Visibility * 2.5f, 600f)) - haze) * MathF.Min(RainStorm.Rain * 2f, 1f);

        Native.glDisable(GlCapability.DepthTest);
        Native.glDisable(GlCapability.Blend);
        Native.glDepthMask(false);
        _vao.Bind();
        Native.glBindFramebuffer(GL_DRAW_FRAMEBUFFER, _fbo);
        Native.glViewport(0, 0, _w, _h);
        _march.Use();
        Native.glUniformMatrix4fv(_lInvVp, 1, false, &inv.M11);
        Native.glUniform3f(_lEye, eyeRel.X, eyeRel.Y, eyeRel.Z);
        Native.glUniform4f(_lPlanet, centre.X, centre.Y, centre.Z, ground);
        Native.glUniform4f(_lLayer, _base, _top, _cover, _ext);
        Native.glUniform4f(_lLayer2, stormTop, MaxDistance, haze, 0.55f);
        var droplets = 14f + 14f * MathF.Min(RainStorm.Rain * 1.5f, 1f);
        Native.glUniform1f(_lPix, 2f / (MathF.Max(gfx.Proj.M22, 1e-3f) * _h));
        Native.glUniform4f(_lScale, 1f / ShapeTile, 1f / DetailTile, 1f / CoverTile, droplets);
        var m3 = stackalloc float[9];
        Mat3(spin, m3);
        Native.glUniformMatrix3fv(_lSpin, 1, false, m3);
        Native.glUniform3f(_lShift, shift.X, shift.Y, shift.Z);
        var flash = SkyRenderer.WeatherFlash * 1.6f;
        Native.glUniform3f(_lFlash, flash.X, flash.Y, flash.Z);
        var albedo = s.CloudColor * (1f - 0.3f * SkyRenderer.WeatherCover);
        Native.glUniform3f(_lAlbedo, albedo.X, albedo.Y, albedo.Z);
        var shade = s.CloudShade * (1f - 0.5f * SkyRenderer.WeatherCover);
        Native.glUniform3f(_lShade, shade.X, shade.Y, shade.Z);
        Mat3(skyLocal, m3);
        Native.glUniformMatrix3fv(_lSkyLocal, 1, false, m3);
        Native.glUniform1i(_lCellN, storms);
        if (storms > 0)
        {
            fixed (float* a = CellA)
                Native.glUniform4fv(_lCellA, storms, a);
            fixed (float* b = CellB)
                Native.glUniform4fv(_lCellB, storms, b);
        }
        Native.glActiveTexture(GL_TEXTURE0 + UnitDepth);
        Native.glBindTexture(GL_TEXTURE_2D, depth);
        Native.glActiveTexture(GL_TEXTURE0 + UnitShape);
        Native.glBindTexture(GL_TEXTURE_3D, _shape);
        Native.glActiveTexture(GL_TEXTURE0 + UnitDetail);
        Native.glBindTexture(GL_TEXTURE_3D, _detail);
        Native.glDrawArrays(GL_TRIANGLES, 0, 3);

        Native.glBindFramebuffer(GL_DRAW_FRAMEBUFFER, Renderer.MainFbo);
        Native.glViewport(0, 0, w, h);
        Native.glEnable(GlCapability.Blend);
        Native.glBlendFunc(GL_ONE, GL_SRC_ALPHA);
        Native.glColorMask(true, true, true, false);
        _lay.Use();
        Native.glUniformMatrix4fv(_yInvVp, 1, false, &inv.M11);
        Native.glUniform3f(_yEye, eyeRel.X, eyeRel.Y, eyeRel.Z);
        Native.glUniform4f(_yPlanet, centre.X, centre.Y, centre.Z, ground);
        Native.glUniform4f(_yLayer, _base, _top, _cover, _ext);
        Native.glUniform4f(_yLayer2, stormTop, MaxDistance, haze, 0.55f);
        Native.glActiveTexture(GL_TEXTURE0 + UnitCloud);
        Native.glBindTexture(GL_TEXTURE_2D, _tex);
        Native.glDrawArrays(GL_TRIANGLES, 0, 3);
        Native.glBindFramebuffer(GL_FRAMEBUFFER, Renderer.MainFbo);
        Native.glColorMask(true, true, true, true);
        Native.glDisable(GlCapability.Blend);
        Native.glEnable(GlCapability.DepthTest);
        Native.glDepthMask(true);
        Native.glActiveTexture(GL_TEXTURE0);
        gfx.AfterFx();
    }

    /// <summary>The storm cells nearest the camera into the uniform arrays; how many.</summary>
    private static int PackCells(Map map, Vector3 eye, float reachScale)
    {
        if (!RainStorm.Active || map.Planetoid is not { } pl)
            return 0;
        var cells = RainStorm.Cells;
        var here = Vector3.Normalize(eye - pl.Center);
        Span<float> best = stackalloc float[MaxCells];
        Span<int> pick = stackalloc int[MaxCells];
        var n = 0;
        for (var i = 0; i < cells.Length; i++)
        {
            if (cells[i].Strength < 0.03f)
                continue;
            var d = Vector3.DistanceSquared(here, cells[i].Dir);
            if (n < MaxCells)
            {
                best[n] = d;
                pick[n++] = i;
                continue;
            }
            var worst = 0;
            for (var j = 1; j < n; j++)
                if (best[j] > best[worst])
                    worst = j;
            if (d < best[worst])
            {
                best[worst] = d;
                pick[worst] = i;
            }
        }
        for (var j = 0; j < n; j++)
        {
            ref readonly var c = ref cells[pick[j]];
            CellA[4 * j] = c.Dir.X;
            CellA[4 * j + 1] = c.Dir.Y;
            CellA[4 * j + 2] = c.Dir.Z;
            CellA[4 * j + 3] = MathF.Max(c.Radius * 2.5f, reachScale * 0.5f);
            CellB[4 * j] = Math.Clamp(c.Strength * 1.4f, 0f, 1f);
            CellB[4 * j + 1] = c.Storm;
            CellB[4 * j + 2] = 0f;
            CellB[4 * j + 3] = 0f;
        }
        return n;
    }

    private static void Mat3(in Matrix4x4 m, float* o)
    {
        // Column-major mat3 of the System.Numerics row-vector matrix's transpose (v * M = M^T v).
        o[0] = m.M11; o[1] = m.M12; o[2] = m.M13;
        o[3] = m.M21; o[4] = m.M22; o[5] = m.M23;
        o[6] = m.M31; o[7] = m.M32; o[8] = m.M33;
    }

    /// <summary>The noise volumes: baked once off the main thread (a second or two), uploaded when done.</summary>
    private static bool NoiseReady()
    {
        if (_shape != 0)
            return true;
        if (_broken)
            return false;
        _bake ??= Task.Run(() => (CloudNoise.Shape(7), CloudNoise.Detail(7)));
        if (!_bake.IsCompleted)
            return false;
        if (_bake.IsFaulted)
        {
            Console.WriteLine($"[clouds] noise bake failed: {_bake.Exception?.GetBaseException().Message}");
            _broken = true;
            return false;
        }
        var (shape, detail) = _bake.Result;
        _shape = Upload3D(shape, CloudNoise.ShapeN, UnitShape);
        _detail = Upload3D(detail, CloudNoise.DetailN, UnitDetail);
        _bake = null;
        Native.glActiveTexture(GL_TEXTURE0);
        return _shape != 0;
    }

    private static uint Upload3D(byte[] data, int n, int unit)
    {
        GlTexture t = default;
        Native.glGenTextures(1, &t);
        Native.glActiveTexture((GlEnum)(GL_TEXTURE0 + unit));
        Native.glBindTexture(GL_TEXTURE_3D, t.Id);
        fixed (byte* p = data)
            Native.glTexImage3D(GL_TEXTURE_3D, 0, (int)GL_RGBA8, n, n, n, 0, GL_RGBA, GL_UNSIGNED_BYTE, p);
        Native.glGenerateMipmap(GL_TEXTURE_3D);
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR_MIPMAP_LINEAR);
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_WRAP_S, (int)GL_REPEAT);
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_WRAP_T, (int)GL_REPEAT);
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_WRAP_R, (int)GL_REPEAT);
        return t.Id;
    }

    private static void Size(int w, int h)
    {
        if (w == _w && h == _h && _tex != 0)
            return;
        _w = w;
        _h = h;
        if (_tex == 0)
        {
            GlTexture t = default;
            Native.glGenTextures(1, &t);
            _tex = t.Id;
            GlFramebuffer fb;
            Native.glGenFramebuffers(1, &fb);
            _fbo = fb;
        }
        Native.glActiveTexture(GL_TEXTURE0 + UnitCloud);
        Native.glBindTexture(GL_TEXTURE_2D, _tex);
        Native.glTexImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA16F, w, h, 0, GL_RGBA, GL_FLOAT, null);
        Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
        Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
        Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
        Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
        Native.glBindFramebuffer(GL_FRAMEBUFFER, _fbo);
        Native.glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, _tex, 0);
        Native.glBindFramebuffer(GL_FRAMEBUFFER, Renderer.MainFbo);
        Native.glActiveTexture(GL_TEXTURE0);
    }

    private static bool Init()
    {
        if (_ready || _broken)
            return _ready;
        try
        {
            _march = Link(QuadVs, MarchFs, "CloudVolume.march");
            Lighting.Upload(_march); // (the sun, the sky's ambient and gradient, as every scene shader)
            _march.Use();
            Sampler(_march, "uDepthTex\0"u8, UnitDepth);
            Sampler(_march, "uShapeTex\0"u8, UnitShape);
            Sampler(_march, "uDetailTex\0"u8, UnitDetail);
            _lInvVp = Loc(_march, "uInvVp\0"u8);
            _lEye = Loc(_march, "uEyeRel\0"u8);
            _lPlanet = Loc(_march, "uPlanet\0"u8);
            _lLayer = Loc(_march, "uLayer\0"u8);
            _lLayer2 = Loc(_march, "uLayer2\0"u8);
            _lScale = Loc(_march, "uScale\0"u8);
            _lSpin = Loc(_march, "uSpin\0"u8);
            _lShift = Loc(_march, "uShift\0"u8);
            _lFlash = Loc(_march, "uFlash\0"u8);
            _lAlbedo = Loc(_march, "uAlbedo\0"u8);
            _lShade = Loc(_march, "uShade\0"u8);
            _lPix = Loc(_march, "uPix\0"u8);
            _lSkyLocal = Loc(_march, "uSkyLocal\0"u8);
            _lCellN = Loc(_march, "uCellN\0"u8);
            _lCellA = Loc(_march, "uCellA\0"u8);
            _lCellB = Loc(_march, "uCellB\0"u8);
            _lay = Link(QuadVs, LayFs, "CloudVolume.lay");
            _lay.Use();
            Sampler(_lay, "uDepthTex\0"u8, UnitDepth);
            Sampler(_lay, "uCloudTex\0"u8, UnitCloud);
            _yInvVp = Loc(_lay, "uInvVp\0"u8);
            _yEye = Loc(_lay, "uEyeRel\0"u8);
            _yPlanet = Loc(_lay, "uPlanet\0"u8);
            _yLayer = Loc(_lay, "uLayer\0"u8);
            _yLayer2 = Loc(_lay, "uLayer2\0"u8);
            _vao = GenVertexArray();
            _ready = true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[clouds] volumetric clouds off: {ex.Message}");
            _broken = true;
        }
        return _ready;
    }

    private static GlProgram Link(string vs, string fs, string label)
    {
        var v = CreateShader(GlShaderType.Vertex).SetSource(RenderCaps.Glsl(vs)).Compile();
        var f = CreateShader(GlShaderType.Fragment).SetSource(RenderCaps.Glsl(fs)).Compile();
        var p = CreateProgram();
        Native.glAttachShader(p, v);
        Native.glAttachShader(p, f);
        Native.glLinkProgram(p);
        GlDebug.Label(GL_PROGRAM, p.Id, label);
        int linked;
        Native.glGetProgramiv(p, GL_LINK_STATUS, &linked);
        if (linked == 0)
            throw new InvalidOperationException(label + " did not link");
        v.Dispose();
        f.Dispose();
        return p;
    }

    private static int Loc(GlProgram p, ReadOnlySpan<byte> name)
    {
        fixed (byte* n = name)
            return Native.glGetUniformLocation(p, n);
    }

    private static void Sampler(GlProgram p, ReadOnlySpan<byte> name, int unit) => Native.glUniform1i(Loc(p, name), unit);
}
