using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// Volumetric fog over a planetoid (landing and orbit atmosphere step 4, Karl 2026-11-29: a ship coming down through thick night fog,
/// its floodlights making cones in it). Each planet's own fog (Air.json "worlds", <see cref="WorldAir"/>): a density at its ground
/// thinning with height, broken up by a slow drifting noise. After the opaque world (and its ambient occlusion), one pass at half the
/// window's size marches each pixel's ray from the eye to what it meets (at most <see cref="MaxDistance"/>), and at each step lights
/// the fog with the sun (through the ships' sun shadow, so a hull throws a shaft of shade), the sky's ambient, and the frame's lamps
/// from the GPU's light clusters (<c>LitList</c>: the same lights as the surfaces, their shadows too), each scattered forward by a
/// Henyey-Greenstein lobe, so a floodlight looked along glows. Fog only fills the open air: a point under a roof (the dark interiors'
/// maps, <c>RoomShade</c>) holds none, so a cabin isn't fogged. A second pass lays it over the picture (colour times what gets
/// through, plus what the fog scattered), leaving the back buffer's alpha (the bloom's mark) alone. The old distance fog in every
/// shader stays as the far haze; this is the near, thick, lit fog. Client only; nothing on the wire.
/// <para>Video > Volumetric fog; --no-volume-fog. Cost: <see cref="Steps"/> samples a half-size pixel, each a few lights.</para>
/// </summary>
public static unsafe class VolumeFog
{
    /// <summary>Samples along each ray.</summary>
    public const int Steps = 28;

    /// <summary>How far a ray is marched (m): past this the shaders' own distance fog is the haze.</summary>
    public const float MaxDistance = 1200f;

    /// <summary>Lamps lighting each sample at most (the nearest the cluster lists first).</summary>
    public const int LampsPerSample = 24;

    /// <summary>How much of each light the fog scatters back: lamps (their light is a surface's, so less), the sun, the sky's ambient.</summary>
    public const float LampGain = 0.22f, SunGain = 0.5f, AmbientGain = 0.9f;

    /// <summary>The setting (Video: Volumetric fog); <see cref="ForcedOff"/>: --no-volume-fog.</summary>
    public static bool On = true, ForcedOff;

    /// <summary>The weather's scale on the planet's fog this frame (density, height): ground mist and rain (<see cref="RainStorm.FogScale"/>), 1 and 1 otherwise.</summary>
    public static (float Density, float Height) Weather = (1f, 1f);

    /// <summary>The weather's scale on the light the fog scatters (1 clear; under a storm's cloud the fog is as dark as the ground it lies on, not lit like open sky: RainStorm.Gloom).</summary>
    public static float WeatherLight = 1f;

    /// <summary>True when the last frame drew fog (F9, checks).</summary>
    public static bool LastDrawn { get; private set; }

    private const int UnitDepth = 17, UnitFog = 18; // (PostFx's units: its passes are done by now)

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

    private static readonly string MarchFs = "#version 460 core\n" + Lighting.Glsl + """
        in vec2 vUv;
        out vec4 FragColor;
        uniform sampler2D uDepthTex;
        uniform mat4 uInvVp;       // clip to world less uOrigin
        uniform vec3 uOrigin;      // the render origin (world)
        uniform vec3 uEyeRel;      // the camera, from the origin
        uniform vec4 uPlanet;      // xyz: the planet's centre less the origin; w: its ground radius (Planetoid.Ground)
        uniform vec4 uFogA;        // x: density at the ground (1/m); y: scale height (m); z: the march's reach (m); w: time (s)
        uniform vec4 uFogB;        // rgb: the fog's tint (what it scatters); w: forward scattering g
        uniform vec4 uFogC;        // x: lamp scatter gain; y: sun gain; z: ambient gain; w: the weather's scale on sun and sky light
        uniform sampler2D uMistGround; // the local ground's smoothed height over uPlanet.w (m), round uMistC (MistGround: the mist lies in the valleys)
        uniform vec4 uMistC;       // xyz: the grid's middle direction from the centre; w: 1 while the grid is live
        uniform vec4 uMistX;       // xyz: the grid's across axis; w: 1 / its side (m)
        uniform vec4 uMistZ;       // xyz: the grid's along axis; w: the planet's ground radius for the projection (m)
        const int Steps = 28;
        const int LampMost = 24;

        float Hash(vec3 p) { return fract(sin(dot(p, vec3(12.9898, 78.233, 37.719))) * 43758.5453); }
        float Noise(vec3 p)
        {
            vec3 i = floor(p), f = fract(p);
            f = f * f * (3.0 - 2.0 * f);
            float a = mix(mix(Hash(i), Hash(i + vec3(1, 0, 0)), f.x), mix(Hash(i + vec3(0, 1, 0)), Hash(i + vec3(1, 1, 0)), f.x), f.y);
            float b = mix(mix(Hash(i + vec3(0, 0, 1)), Hash(i + vec3(1, 0, 1)), f.x), mix(Hash(i + vec3(0, 1, 1)), Hash(i + vec3(1, 1, 1)), f.x), f.y);
            return mix(a, b, f.z);
        }
        float Hg(float c, float g)
        {
            float g2 = g * g;
            return (1.0 - g2) / pow(max(1.0 + g2 - 2.0 * g * c, 1e-4), 1.5); // (4 pi times the lobe: 1 everywhere for g = 0)
        }
        // A lamp's light reaching fog at p (DynLight with the surface turned to face it): points and spots, not room strips.
        vec3 FogLamp(int i, vec3 p, vec3 rd, float g)
        {
            vec4 lp = uDynPos(i);
            vec4 s = uDynSpot(i);
            if (s.w > 1.0)
                return vec3(0.0);
            vec3 l = lp.xyz - p;
            float d2 = dot(l, l);
            if (d2 >= lp.w * lp.w)
                return vec3(0.0);
            float d = sqrt(d2);
            float q = d / lp.w;
            float f = (1.0 - q * q) * (1.0 - q * q);
            vec3 ld = l / max(d, 1e-3);
            float cone = 1.0;
            if (s.w >= -1.0)
            {
                cone = smoothstep(s.w, mix(s.w, 1.0, 0.35), dot(-ld, s.xyz));
                if (cone <= 0.0)
                    return vec3(0.0);
            }
            return uDynCol(i).rgb * (f * cone * Hg(dot(-ld, -rd), g)) * LampShadow(i, p, ld);
        }
        void main()
        {
            float nd = texture(uDepthTex, vUv).r;
        #if !REVZ
            nd = nd * 2.0 - 1.0;
        #endif
            vec4 h = uInvVp * vec4(vUv * 2.0 - 1.0, nd, 1.0);
            vec3 hitRel = h.xyz / h.w;
            vec3 ray = hitRel - uEyeRel;
            float sceneD = length(ray);
            vec3 rd = ray / max(sceneD, 1e-4);
        #if REVZ
            bool sky = nd <= 0.0;
        #else
            bool sky = nd >= 1.0;
        #endif
            float reach = sky ? uFogA.z : min(sceneD, uFogA.z);
            float jitter = fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715))));
            float g = uFogB.w;
            float sunPhase = Hg(dot(uSunDir, rd), g) * 0.7 + 0.3;
            // Lit fog (Lighting.LitFog): the clouds keep the sun off the mist as they keep it off the haze, and the sun and sky
            // the mist scatters are never brighter than the haze along the same ray (the forward lobe alone put 2x white into
            // thick mist looked at towards a sun behind cloud: research page "Why Tangle's fog glows", 2026-12-01).
            bool litFog = uLitFog.w > 0.5;
            float cloudSun = litFog && uCloudH[2].w < 0.5 ? uLitFog.y : 1.0; // (with the cloud shadow grid SunShadow has the clouds itself)
            float capLum = litFog ? dot(FogGradient(rd), vec3(0.3333)) * 1.1 : 1e9;
            vec3 scat = vec3(0.0);
            float trans = 1.0;
            float prevT = 0.0;
            int nd5 = int(uLitMode.w + 0.5); // (the frame's dynamic lights)
            for (int k = 0; k < Steps; k++)
            {
                float u = (float(k) + jitter) / float(Steps);
                float t = reach * u * u;
                float dt = t - prevT;
                prevT = t;
                vec3 pr = uEyeRel + rd * t;
                vec3 fromC = pr - uPlanet.xyz;
                float r = length(fromC);
                vec3 up = fromC / max(r, 1e-3);
                // Height over the planet's base as before, but never more than one scale height over the local ground's mean (MistGround,
                // smoothed over a few hundred metres): low plains keep the old fog, a valley or a plateau high in the mountains holds a mist of
                // its own (at most 1/e of the ground's), and a gorge below its surroundings pools more (to half a scale height under them).
                float under = 0.0;
                if (uMistC.w > 0.5)
                {
                    float c = dot(up, uMistC.xyz);
                    if (c > 0.5)
                    {
                        vec2 l = vec2(dot(up, uMistX.xyz), dot(up, uMistZ.xyz)) / c * uMistZ.w;
                        under = textureLod(uMistGround, l * uMistX.w + 0.5, 0.0).r;
                    }
                }
                float overBase = r - uPlanet.w;
                float height = max(min(max(overBase, 0.0), overBase - under + uFogA.y), -0.5 * uFogA.y);
                float dens = uFogA.x * exp(-height / uFogA.y);
                if (dens < 1e-6)
                    continue;
                vec3 p = pr + uOrigin; // (world: what the lighting reads)
                float n = Noise(p * 0.018 + vec3(uFogA.w * 0.05, 0.0, uFogA.w * 0.031)) * 0.65 + Noise(p * 0.07 - vec3(0.0, uFogA.w * 0.04, 0.0)) * 0.35;
                dens *= 0.35 + 1.3 * n;
                float amb, sunOpen;
                RoomShade(p, up, amb, sunOpen); // (a point under a roof: a shut room holds no fog)
                float open = uRoomQ.x > 0.5 ? clamp((amb - uRoomQ.y) / max(1.0 - uRoomQ.y, 1e-3), 0.0, 1.0) : 1.0;
                dens *= open;
                if (dens < 1e-6)
                    continue;
                float day = smoothstep(-0.15, 0.1, dot(uSunDir, up));
                vec3 light = uAmbSky * (uFogC.z * mix(0.06, 1.0, day));
                light += uSunColor * (uFogC.y * sunPhase * day * cloudSun * SunShadow(p, vec3(0.0)));
                light *= uFogC.w;
                float lightLum = dot(light, vec3(0.3333));
                light *= min(capLum / max(lightLum, 1e-5), 1.0); // (by brightness: the mist keeps its own colour)
                int cl;
                int nl = min(LitList(p, nd5, cl), LampMost);
                vec3 lamps = vec3(0.0);
                for (int j = 0; j < nl; j++)
                {
                    int i = cl < 0 ? j : int(uClusterI[cl + j]);
                    lamps += FogLamp(i, p, rd, g);
                }
                light += lamps * uFogC.x;
                float ext = dens * dt;
                float through = exp(-ext);
                scat += trans * (1.0 - through) * light * uFogB.rgb;
                trans *= through;
                if (trans < 0.01)
                    break;
            }
            FragColor = vec4(scat, trans);
        }
        """;

    private const string LayFs = """
        #version 460 core
        in vec2 vUv;
        out vec4 FragColor;
        uniform sampler2D uFogTex;
        void main() { FragColor = texture(uFogTex, vUv); } // (blended: picture x a + rgb)
        """;

    private const int UnitMist = 16; // (free: 17-18 are PostFx's, 25-27 a ship's light grid)

    /// <summary>
    /// The ground the mist measures its height from (valley mist, 2026-12-01): the planet's ground height round the camera on a
    /// <see cref="MistCells"/> grid <see cref="MistStep"/> m apart, each the mean over <see cref="MistBlur"/> cells either way, so a valley floor
    /// sits under its mean and a ridge over it. Made on a worker when the camera has moved <see cref="MistMove"/> m from the grid's middle; the
    /// frame only uploads (1,600 floats).
    /// </summary>
    public const int MistCells = 40, MistBlur = 4;

    public const float MistStep = 64f, MistMove = 320f;

    private static uint _mistTex;
    private static Vector3 _mistDir, _mistX, _mistZ;
    private static Planetoid? _mistPlanet;
    private static bool _mistLive, _mistBusy;
    private static float[]? _mistReady;
    private static (Vector3 Dir, Vector3 X, Vector3 Z) _mistReadyAxes;
    private static Planetoid? _mistReadyPlanet;
    private static readonly object _mistLock = new();

    /// <summary>Starts a new grid when the camera has left this one (or the planet changed); takes a finished one.</summary>
    private static void UpdateMist(Planetoid pl, Vector3 eye)
    {
        lock (_mistLock)
        {
            if (_mistReady != null)
            {
                if (ReferenceEquals(_mistReadyPlanet, pl))
                {
                    if (_mistTex == 0)
                    {
                        GlTexture t = default;
                        Native.glGenTextures(1, &t);
                        _mistTex = t.Id;
                    }
                    Native.glActiveTexture(GL_TEXTURE0 + UnitMist);
                    Native.glBindTexture(GL_TEXTURE_2D, _mistTex);
                    fixed (float* p = _mistReady)
                        Native.glTexImage2D(GL_TEXTURE_2D, 0, (int)GL_R32F, MistCells, MistCells, 0, GL_RED, GL_FLOAT, p);
                    Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
                    Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
                    Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
                    Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
                    Native.glActiveTexture(GL_TEXTURE0);
                    (_mistDir, _mistX, _mistZ) = _mistReadyAxes;
                    _mistPlanet = pl;
                    _mistLive = true;
                }
                _mistReady = null;
            }
            if (_mistBusy)
                return;
        }
        var rel = eye - pl.Center;
        var len = rel.Length();
        if (len < 1f)
            return;
        var dir = rel / len;
        if (_mistLive && ReferenceEquals(_mistPlanet, pl) && Vector3.Distance(dir * pl.Ground, _mistDir * pl.Ground) < MistMove)
            return;
        if (!ReferenceEquals(_mistPlanet, pl))
            _mistLive = false;
        var ex = Vector3.Normalize(Vector3.Cross(MathF.Abs(dir.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX, dir));
        var ez = Vector3.Cross(ex, dir);
        _mistBusy = true;
        ThreadPool.UnsafeQueueUserWorkItem(_ => MakeMist(pl, dir, ex, ez), null);
    }

    /// <summary>The worker's part: the raw heights round the middle, then their mean over a square, over the planet's base.</summary>
    private static void MakeMist(Planetoid pl, Vector3 dir, Vector3 ex, Vector3 ez)
    {
        float[]? grid = null;
        try
        {
            const int raw = MistCells + 2 * MistBlur;
            var h = new double[raw * raw];
            for (var j = 0; j < raw; j++)
            for (var i = 0; i < raw; i++)
            {
                double lx = (i - (raw - 1) * 0.5) * MistStep, lz = (j - (raw - 1) * 0.5) * MistStep;
                double x = dir.X * pl.Ground + ex.X * lx + ez.X * lz, y = dir.Y * pl.Ground + ex.Y * lx + ez.Y * lz, z = dir.Z * pl.Ground + ex.Z * lx + ez.Z * lz;
                var l = Math.Sqrt(x * x + y * y + z * z);
                h[j * raw + i] = pl.HeightAt(x / l, y / l, z / l);
            }
            grid = new float[MistCells * MistCells];
            const int n = (2 * MistBlur + 1) * (2 * MistBlur + 1);
            for (var j = 0; j < MistCells; j++)
            for (var i = 0; i < MistCells; i++)
            {
                double sum = 0;
                for (var b = 0; b <= 2 * MistBlur; b++)
                for (var a = 0; a <= 2 * MistBlur; a++)
                    sum += h[(j + b) * raw + i + a];
                grid[j * MistCells + i] = (float)(sum / n + pl.Radius - pl.Ground); // (over the ground radius the shader measures from)
            }
        }
        catch (Exception ex2)
        {
            Console.WriteLine($"[postfx] valley mist: {ex2.Message}");
        }
        lock (_mistLock)
        {
            if (grid != null)
            {
                _mistReady = grid;
                _mistReadyAxes = (dir, ex, ez);
                _mistReadyPlanet = pl;
            }
            _mistBusy = false;
        }
    }

    private static GlProgram _march, _lay;
    private static GlVertexArray _vao;
    private static int _lInvVp, _lOrigin, _lEye, _lPlanet, _lA, _lB, _lC, _lMistC, _lMistX, _lMistZ;
    private static uint _tex;
    private static GlFramebuffer _fbo;
    private static int _w, _h;
    private static bool _ready, _broken;

    /// <summary>Whether this frame has fog to draw: the setting, a planetoid with fog in its air, near enough to the ground for it to show.</summary>
    public static bool Wanted(Map map, Vector3 eye, out WorldAir air)
    {
        air = default;
        if (!On || ForcedOff || map.Planetoid is not { } pl || SpaceSky.Away)
            return false;
        air = ConstructAir.Planet;
        if (air.FogDensity <= 0f)
            return false;
        var height = Vector3.Distance(eye, pl.Center) - pl.Ground;
        return air.FogDensity * MathF.Exp(-MathF.Max(height - MaxDistance, 0f) / air.FogHeight) > 1e-5f; // (high above, the fog under it is out of the march's reach)
    }

    /// <summary>The fog over the opaque world drawn so far (after the ambient occlusion, before the blended effects).</summary>
    public static void Apply(Renderer gfx, int w, int h, double now)
    {
        LastDrawn = false;
        var map = World.Map;
        if (!Wanted(map, gfx.CameraPosition, out var air) || !Init())
            return;
        var depth = PostFx.FreshDepth(gfx, w, h);
        if (depth == 0)
            return;
        Size(Math.Max(w / 2, 1), Math.Max(h / 2, 1));
        var pl = map.Planetoid!;
        var origin = gfx.Origin;
        if (!Matrix4x4.Invert(gfx.ViewProjRelative, out var inv))
            return;
        var eyeRel = gfx.CameraPosition - origin;
        var centre = pl.Center - origin;
        Native.glDisable(GlCapability.DepthTest);
        Native.glDisable(GlCapability.Blend);
        Native.glDepthMask(false);
        _vao.Bind();
        Native.glBindFramebuffer(GL_DRAW_FRAMEBUFFER, _fbo);
        Native.glViewport(0, 0, _w, _h);
        _march.Use();
        Native.glUniformMatrix4fv(_lInvVp, 1, false, &inv.M11);
        Native.glUniform3f(_lOrigin, origin.X, origin.Y, origin.Z);
        Native.glUniform3f(_lEye, eyeRel.X, eyeRel.Y, eyeRel.Z);
        Native.glUniform4f(_lPlanet, centre.X, centre.Y, centre.Z, pl.Ground);
        Native.glUniform4f(_lA, air.FogDensity * Weather.Density, air.FogHeight * Weather.Height, MaxDistance, (float)(now % 100000.0));
        Native.glUniform4f(_lB, air.FogTint.X, air.FogTint.Y, air.FogTint.Z, 0.55f);
        var under = UnderSky.Eye; // (the eye under ground: the air round it holds no sky or sun light, only the lamps'; lighting brief L2)
        Native.glUniform4f(_lC, LampGain, SunGain * under, AmbientGain * under, WeatherLight);
        UpdateMist(pl, gfx.CameraPosition);
        _march.Use(); // (the upload may have bound another texture unit only, but keep the program sure)
        var mistOn = _mistLive && ReferenceEquals(_mistPlanet, pl) && _mistTex != 0;
        Native.glUniform4f(_lMistC, _mistDir.X, _mistDir.Y, _mistDir.Z, mistOn ? 1f : 0f);
        Native.glUniform4f(_lMistX, _mistX.X, _mistX.Y, _mistX.Z, 1f / (MistCells * MistStep));
        Native.glUniform4f(_lMistZ, _mistZ.X, _mistZ.Y, _mistZ.Z, pl.Ground);
        if (mistOn)
        {
            Native.glActiveTexture(GL_TEXTURE0 + UnitMist);
            Native.glBindTexture(GL_TEXTURE_2D, _mistTex);
        }
        Native.glActiveTexture(GL_TEXTURE0 + UnitDepth);
        Native.glBindTexture(GL_TEXTURE_2D, depth);
        Native.glDrawArrays(GL_TRIANGLES, 0, 3);
        // Laid over the picture: colour x what got through + what the fog scattered; the alpha (the bloom's mark) left alone.
        Native.glBindFramebuffer(GL_DRAW_FRAMEBUFFER, Renderer.MainFbo);
        Native.glViewport(0, 0, w, h);
        Native.glEnable(GlCapability.Blend);
        Native.glBlendFunc(GL_ONE, GL_SRC_ALPHA);
        Native.glColorMask(true, true, true, false);
        _lay.Use();
        Native.glActiveTexture(GL_TEXTURE0 + UnitFog);
        Native.glBindTexture(GL_TEXTURE_2D, _tex);
        Native.glDrawArrays(GL_TRIANGLES, 0, 3);
        Native.glBindFramebuffer(GL_FRAMEBUFFER, Renderer.MainFbo);
        Native.glColorMask(true, true, true, true);
        Native.glDisable(GlCapability.Blend);
        Native.glEnable(GlCapability.DepthTest);
        Native.glDepthMask(true);
        Native.glActiveTexture(GL_TEXTURE0);
        gfx.AfterFx();
        LastDrawn = true;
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
        Native.glActiveTexture(GL_TEXTURE0 + UnitFog);
        Native.glBindTexture(GL_TEXTURE_2D, _tex);
        Native.glTexImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA16F, w, h, 0, GL_RGBA, GL_FLOAT, null);
        Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
        Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
        Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
        Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
        Native.glBindFramebuffer(GL_FRAMEBUFFER, _fbo);
        Native.glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, _tex, 0);
        Native.glBindFramebuffer(GL_FRAMEBUFFER, Renderer.MainFbo);
    }

    private static bool Init()
    {
        if (_ready || _broken)
            return _ready;
        try
        {
            _march = Link(QuadVs, MarchFs, "VolumeFog.march");
            Lighting.Upload(_march); // (the LitFrame block, the light clusters and the shadow maps, as every scene shader)
            _march.Use();
            Sampler(_march, "uDepthTex\0"u8, UnitDepth);
            _lInvVp = Loc(_march, "uInvVp\0"u8);
            _lOrigin = Loc(_march, "uOrigin\0"u8);
            _lEye = Loc(_march, "uEyeRel\0"u8);
            _lPlanet = Loc(_march, "uPlanet\0"u8);
            _lA = Loc(_march, "uFogA\0"u8);
            _lB = Loc(_march, "uFogB\0"u8);
            _lC = Loc(_march, "uFogC\0"u8);
            Sampler(_march, "uMistGround\0"u8, UnitMist);
            _lMistC = Loc(_march, "uMistC\0"u8);
            _lMistX = Loc(_march, "uMistX\0"u8);
            _lMistZ = Loc(_march, "uMistZ\0"u8);
            _lay = Link(QuadVs, LayFs, "VolumeFog.lay");
            _lay.Use();
            Sampler(_lay, "uFogTex\0"u8, UnitFog);
            _vao = GenVertexArray();
            _ready = true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[postfx] volumetric fog off: {ex.Message}");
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
