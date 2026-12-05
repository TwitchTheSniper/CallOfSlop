using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// One light setup for every scene shader (see <see cref="Lighting"/>): the key light, hemisphere ambient, fog strength
/// and the sky gradient fog fades towards. <see cref="Lighting.Default"/> is the game's classic look (maps without a sky);
/// <see cref="SkySettings.Light"/> builds one from a map's "skybox" section.
/// </summary>
/// <param name="SunDir">Unit vector towards the key light (the sun, or the moon at night).</param>
/// <param name="SunColor">Key light colour times strength.</param>
/// <param name="SkyFog">Fog takes the sky gradient's colour along each view ray (false: the flat fog colour).</param>
/// <param name="HazeDir">Towards the real sun (the horizon glow is on its side, even when the moon is the key light).</param>
/// <param name="Haze">Horizon glow colour (xyz) and strength (w).</param>
/// <param name="OuterFog">
/// Flat maps with a boundary (<see cref="Map.OuterFog"/>): centre x, z and a start / end radius (end &lt;= start: off).
/// Past the start radius everything fades fully (not just <see cref="FogMax"/>) into the sky's horizon colour, measured
/// from the map's centre so it doesn't depend on the camera, and the sky gradient below the horizon is the horizon
/// colour, so the far ground meets the sky without a dark band. Zero for every other map (their look is unchanged).
/// </param>
/// <param name="OuterStarts">
/// With <see cref="OuterFog"/>: where the fade starts in each direction (<see cref="Map.OuterFogStarts"/>); the fade
/// then runs over OuterFog's end minus start. Null: the start radius OuterFog.z in every direction.
/// </param>
/// <param name="Up">
/// Which way is up for the hemisphere ambient (sky light from above, ground bounce from below). Zero: world +Y. On a
/// planetoid in a star system it is away from the ground's centre at the camera (SkySettings.Light).
/// </param>
/// <param name="LitFog">
/// Lit fog on a planetoid (<see cref="Lighting.LitFog"/>, 2026-12-01): x the light reaching the air against a clear day's (scales the
/// sky gradient the haze takes), y the sun's share getting through the clouds (scales the sun's haze lobe and the volume fog's
/// sunlight; the time of day is already in both), z the horizon's dip at the camera, w 1 when on. Zero: the old painted fog (flat maps, menus).
/// </param>
public readonly record struct LightSetup(
    Vector3 SunDir, Vector3 SunColor, Vector3 AmbSky, Vector3 AmbGround, float FogMax,
    bool SkyFog, Vector3 Zenith, Vector3 Horizon, Vector3 Ground, Vector3 HazeDir, Vector4 Haze, Vector4 OuterFog = default,
    float[]? OuterStarts = null, Vector3 Up = default, Vector4 LitFog = default);

/// <summary>
/// The scene's one light setup, shared by every renderer so boxes, terrain, foliage, props and meshes are lit the
/// same way: a sun (direction + colour), hemisphere ambient (sky light from above, ground bounce from below,
/// tinted a little by the map's sky colour) and linear distance fog towards the sky.
/// All of it is cheap per-pixel maths, no shadow maps.
///
/// Shaders include <see cref="Glsl"/> right after their #version line and call <see cref="Upload"/> once after
/// linking. Upload remembers the program, and <see cref="Use"/> (called when the map's sky changes, see
/// <see cref="SkyRenderer.Use"/>) re-sends the light to every remembered program, so the per-frame cost is nothing.
/// Per-frame values (camera position, fog colour and range) are set by the renderer that owns the program.
///
/// Maps without a "skybox" section get <see cref="Default"/>: exactly the constants the game always had, and fog
/// towards the flat sky colour. Maps with one get their sky's sun and ambient, and fog that fades into the sky's
/// gradient in each direction (SkyGradient below, the same maths as <see cref="SkySettings.Gradient(Vector3)"/>).
/// </summary>
public static unsafe class Lighting
{
    /// <summary>Unit vector pointing <em>towards</em> the classic sun (high in the sky, from the north-west).</summary>
    public static readonly Vector3 DefaultSunDirection = Vector3.Normalize(new Vector3(-0.4f, 0.8f, -0.3f));

    /// <summary>Classic sunlight colour, slightly warm. Multiplied by <see cref="DefaultSunStrength"/>.</summary>
    public static readonly Vector3 DefaultSunColor = new(1.0f, 0.95f, 0.86f);

    /// <summary>How bright full sun on a surface facing it is, on top of the ambient light.</summary>
    public const float DefaultSunStrength = 0.55f;

    /// <summary>Ambient from the sky (faces pointing up), a little cool.</summary>
    public static readonly Vector3 DefaultSkyAmbient = new(0.50f, 0.52f, 0.56f);

    /// <summary>Ambient bounced off the ground (faces pointing down), a little warm.</summary>
    public static readonly Vector3 DefaultGroundAmbient = new(0.40f, 0.38f, 0.34f);

    /// <summary>How far the sky ambient leans towards the hue of the map's sky colour (0 = not at all).</summary>
    public const float SkyTint = 0.2f;

    /// <summary>Fog never fully hides things: at the fog end distance colours are this much sky.</summary>
    public const float DefaultFogMax = 0.85f;

    /// <summary>The sky colour assumed before a map sets its own (the same as <see cref="Map.Sky"/>'s default).</summary>
    public static readonly Vector3 DefaultSky = new(0.36f, 0.42f, 0.50f);

    /// <summary>The classic light: what every map without a "skybox" section is lit with.</summary>
    public static readonly LightSetup Default = new(DefaultSunDirection, DefaultSunColor * DefaultSunStrength, DefaultSkyAmbient, DefaultGroundAmbient,
        DefaultFogMax, false, DefaultSky, DefaultSky, DefaultSky, DefaultSunDirection, Vector4.Zero);

    /// <summary>The light every registered program has now.</summary>
    public static LightSetup Current { get; private set; } = Default;

    /// <summary>How many times the light has changed (for logs and tests).</summary>
    public static int Changes { get; private set; }

    private static readonly List<uint> Programs = new();

    /// <summary>
    /// GLSL shared by the scene shaders: uniforms plus ApplyLight (hemisphere ambient + wrapped sun diffuse),
    /// SkyGradient and ApplyFog. Paste it after the "#version 460 core" line (RenderCaps.Glsl swaps that line for the context's prelude).
    /// </summary>
    public const string Glsl = """
        uniform vec3 uSunDir;     // towards the sun
        uniform vec3 uSunColor;   // colour * strength
        uniform vec3 uAmbSky;
        uniform vec3 uAmbGround;
        uniform vec3 uUp;         // up for the ambient's sky and ground halves (world +Y but on a planetoid: LightSetup.Up)
        uniform float uSkyTint;
        uniform float uFogMax;
        uniform vec3 uCam;
        uniform vec3 uFog;        // fog / sky colour
        uniform vec2 uFogRange;   // start, end (metres); end <= start turns fog off
        uniform float uSkyFog;    // 1: fog takes the sky gradient's colour along the view ray (maps with a sky)
        uniform vec3 uSkyZenith;
        uniform vec3 uSkyHorizon;
        uniform vec3 uSkyGround;
        uniform vec3 uSkyHazeDir; // towards the real sun
        uniform vec4 uSkyHaze;    // horizon glow colour, strength
        uniform vec4 uOuterFog;   // flat shaped maps: centre x, z, start / end radius (w <= z: off); see LightSetup.OuterFog
        uniform vec4 uOuterR[16]; // with uOuterFog: the fade's start radius per direction, 64 packed 4 to a vec4 (Map.OuterFogStarts)
        uniform sampler3D uAerial; // the haze volume (AerialFog.cs, texture unit 32; read only while its flag in the cloud block is on)
        uniform vec4 uLitFog;     // planetoids: x light on the air / a clear day's, y sun through the clouds, z horizon dip, w 1 = on (LightSetup.LitFog)

        // wrap: 0 = plain Lambert (solid surfaces), ~0.5 = leaves (light leaks round the edges)
        vec3 ApplyLightVis(vec3 albedo, vec3 n, float wrap, vec3 sunColor)
        {
            // Lean the sky light towards the sky's hue (not its brightness, so dark skies don't darken everything).
            float skyLum = max(dot(uFog, vec3(0.3333)), 0.05);
            vec3 sky = mix(uAmbSky, uFog / skyLum * dot(uAmbSky, vec3(0.3333)), uSkyTint);
            vec3 amb = mix(uAmbGround, sky, dot(n, uUp) * 0.5 + 0.5);
            float diff = max((dot(n, uSunDir) + wrap) / (1.0 + wrap), 0.0);
            return albedo * (amb + sunColor * diff);
        }
        vec3 ApplyLight(vec3 albedo, vec3 n, float wrap) { return ApplyLightVis(albedo, n, wrap, uSunColor); }
        // The same with its ambient scaled by ambK (the dark interiors: RoomShade below).
        vec3 ApplyLightVisAmb(vec3 albedo, vec3 n, float wrap, vec3 sunColor, float ambK)
        {
            float skyLum = max(dot(uFog, vec3(0.3333)), 0.05);
            vec3 sky = mix(uAmbSky, uFog / skyLum * dot(uAmbSky, vec3(0.3333)), uSkyTint);
            vec3 amb = mix(uAmbGround, sky, dot(n, uUp) * 0.5 + 0.5) * ambK;
            float diff = max((dot(n, uSunDir) + wrap) / (1.0 + wrap), 0.0);
            return albedo * (amb + sunColor * diff);
        }

        // ---- Baked lighting (docs/render/LIGHTING.md, Source/Render/LightGrid.cs) ----
        // The map's light grid as three 3D textures, and one block of per-pass values shared by every program.
        layout(std140) uniform LitFrame
        {
            vec4 uLitMode;   // x: 0 classic light, 1 the grid at the pixel, 2 the probe below (first-person gun); y: time; z: normal offset (mode 1; the gun's pass: 1 with lamps at the eye, ProbeLamps); w: dynamic lights
            vec4 uLitOrigin; // the grid's min corner; w: the normal offset up and down
            vec4 uLitScale;  // 1 / the grid's size
            vec4 uProbeA;    // mode 2: light rgb, flicker share
            vec4 uProbeB;    // mode 2: light direction (view space), ambient
            vec4 uProbeC;    // mode 2: sun, flicker phasor (x, y), flicker pace
            mat4 uClusterView; // the view the dynamic lights' clusters were made for (its turn: world less uClusterEye to view space)
            vec4 uClusterEye;  // xyz: its eye; w: slices / log(far / near)
            vec4 uClusterQ;    // x: 1 while the clusters are live; y, z: the tangents of the half view across and up; w: the near slice's depth
            vec4 uSurfQ;     // x: the materials setting (0 Low: the classic light, 1 Medium, 2 High; docs/render/MATERIALS.md); y: 1 while glow is marked for the bloom; z: edge bevels on; w: material contrast on
            mat4 uShadowVP;  // world less uShadowC to the sun shadow map's u, v and stored depth (SunShadows.cs)
            vec4 uShadowC;   // xyz: the map's centre; w: the normal offset (m)
            vec4 uShadowQ;   // x: 1 while the map is live; y: the soft edge's radius (uv); z: the depth sign; w: the depth bias
            vec4 uKeyQ;      // x: the key light's multiplier (0: not set, 1); y: the gun's pass aboard a baked design, 1 + the ambient at the eye (0: not); z: its sun there
            mat4 uRoomVP[8]; // world less uRoomC to each dark-interiors map's u, v and stored depth (RoomShade.cs; the size is RoomShade.Layers)
            vec4 uRoomC;     // xyz: the maps' centre (the camera); w: the normal offset (m)
            vec4 uRoomQ;     // x: 1 while the maps are live; y: the ambient a shut room keeps; z: 1 in the gun's pass (read at the eye); w: the signed depth bias
            vec4 uLampRows[96]; // each lamp shadow slot's world-to-body turn, three rows, the first's w 1 / the distance its maps hold (LampShadows.cs; the size is LampShadows.MaxSlots * 3)
            vec4 uLampQ;     // x: 1 while some slot is live; y: the signed depth bias; z: 1 / the maps' distance range; w: the normal offset a metre out (m)
            vec4 uLampP;     // x: the soft compare's step (uv); y: 1 with reversed depth
            mat4 uRoomFarVP[8]; // world less uRoomC to each far dark-interiors map's u, v and stored depth (RoomShade.cs, the far ring)
            vec4 uRoomF;     // x: 1 while some far map is live; y: their normal offset (m); z: their signed depth bias; w: 1 while the near maps are live
            mat4 uWorldVP;   // world less uWorldC to the world shadow map's u, v and stored depth (WorldShadows.cs: a planet's ground and trees)
            vec4 uWorldC;    // xyz: the map's centre; w: the normal offset (m)
            vec4 uWorldQ;    // x: 1 while the map is live; y: the soft edge's radius (uv); z: the depth sign; w: the depth bias
            vec4 uUnderC;    // xyz: the below-ground map's middle (UnderSky.cs); w: its altitude
            vec4 uUnderE;    // xyz: its east axis; w: 1 / a texel's side
            vec4 uUnderN;    // xyz: its north axis; w: texels along a side
            vec4 uUnderU;    // xyz: its up; w: 1 / (2 x its radius from the planet's centre)
            vec4 uUnderQ;    // x: 1 while the map is live; y: the highest roof on it; z: 1 in the gun's pass (read at the eye); w: the share at the eye
        };
        // The frame's dynamic lights (LightGrid.cs: up to LightGrid.MaxDynamic, four vec4s each: position and range; colour * intensity
        // and the lamp shadow slot + 1; a spot's direction and the cosine of its half angle, w under -1 all round, over 1 a strip with xyz
        // its face; a strip's half length along it, zero for a point), and the clusters of the view that list which reach where: a
        // count for each of 16 x 9 x 24, then ClusterSlots light numbers for each (LightGrid.BinSrc fills them).
        layout(std430, binding = 5) readonly buffer LitLights { vec4 uLights[]; };
        layout(std430, binding = 7) readonly buffer LitClusters { uint uClusterN[3456]; uint uClusterI[]; };
        const int ClusterSlots = 128;
        const int PlainMost = 64;
        #define uDynPos(i) uLights[(i) * 4]
        #define uDynCol(i) uLights[(i) * 4 + 1]
        #define uDynSpot(i) uLights[(i) * 4 + 2]
        #define uDynLine(i) uLights[(i) * 4 + 3]

        // The lights to loop over at world point p, of the frame's nd: returns how many, and in cl where the cluster's list of them
        // starts (-1: the first of the frame's, in order, when the clusters are off or p is outside the view they were made for).
        int LitList(vec3 p, int nd, out int cl)
        {
            cl = -1;
            if (nd <= 0)
                return 0;
            if (uClusterQ.x > 0.5)
            {
                vec3 v = mat3(uClusterView) * (p - uClusterEye.xyz);
                float d = -v.z;
                vec2 ndc = v.xy / (max(d, 1e-4) * uClusterQ.yz);
                if (d > 0.0 && abs(ndc.x) < 1.0 && abs(ndc.y) < 1.0)
                {
                    ivec2 t = min(ivec2((ndc * 0.5 + 0.5) * vec2(16.0, 9.0)), ivec2(15, 8));
                    int z = d <= uClusterQ.w ? 0 : min(int(log(d / uClusterQ.w) * uClusterEye.w), 23);
                    int c = t.x + t.y * 16 + z * 144;
                    cl = c * ClusterSlots;
                    return min(int(uClusterN[c]), ClusterSlots);
                }
            }
            return min(nd, PlainMost);
        }

        uniform sampler3D uLitA; // rgb: static light reaching the cell, a: the share that flickers
        uniform sampler3D uLitB; // xyz: the light's average direction (length: how one-sided), w: ambient left (sky seen)
        uniform sampler2D uSunShadow; // the sun shadow map's depth (SunShadows.cs; read only while uShadowQ.x is 1)
        uniform sampler2DShadow uWorldShadow; // the world shadow map, compared in hardware (WorldShadows.cs; read only while uWorldQ.x is 1)
        uniform sampler2DArrayShadow uRoomShade; // the dark interiors' eight depth maps, compared in hardware (RoomShade.cs; read only while uRoomQ.x is 1)
        uniform sampler2DArrayShadow uRoomFar; // ...and their far ring's (read only while uRoomF.x is 1)
        uniform sampler2DArrayShadow uLampShadow; // the lamps' cube faces, six layers a slot, compared in hardware (LampShadows.cs; read only while uLampQ.x is 1)
        uniform sampler3D uLitC; // r: sun reaching the cell, g, b: flicker phasor (128/255 = 0), a: flicker pace
        float gLitAmb = 1.0;     // the ambient factor the last ApplyLightAt used (the box shaders scale their rim light by it)
        #define UNDER_FLOOR 0.03 // (RoomShade.Floor: the 3% every unlit place keeps, Sean 2026-12-02)
        float gUnderSky = -1.0;  // under ground: the share of the sky that reaches p (dug ground: PlanetEdits.SkyAt), set before ApplyLightAt; under 0: not known
        uniform sampler2D uUnder; // the below-ground map round the camera (UnderSky.cs; read only while uUnderQ.x is 1): roof, its hollow's sky, its floor, the sky lower down

        // How much of the sky reaches world point p under dug ground on a planetoid (UnderSky.cs, lighting brief L2): 1 in the open, the
        // share in a covered hollow (a tunnel, a shaft's foot) where some texel round p has a roof over it, filtered over the four.
        float UnderOne(ivec2 ij, float alt)
        {
            int n = int(uUnderN.w);
            if (ij.x < 0 || ij.y < 0 || ij.x >= n || ij.y >= n)
                return 1.0;
            vec4 c = texelFetch(uUnder, ij, 0);
            if (alt >= c.x)
                return 1.0;
            return alt > c.z - 0.5 ? c.y : c.w;
        }

        float UnderAt(vec3 p)
        {
            if (uUnderQ.x < 0.5)
                return 1.0;
            if (uUnderQ.z > 0.5)
                return uUnderQ.w; // (the first-person gun: the share at the eye)
            vec3 q = p - uUnderC.xyz;
            float u = dot(q, uUnderE.xyz), v = dot(q, uUnderN.xyz);
            float alt = uUnderC.w + dot(q, uUnderU.xyz) + (u * u + v * v) * uUnderU.w;
            if (alt >= uUnderQ.y)
                return 1.0; // (over every roof on the map: the open ground's whole cost is this test)
            vec2 t = vec2(u, v) * uUnderE.w + uUnderN.w * 0.5 - 0.5;
            ivec2 i0 = ivec2(floor(t));
            vec2 f = t - vec2(i0);
            float a = mix(UnderOne(i0, alt), UnderOne(i0 + ivec2(1, 0), alt), f.x);
            float b = mix(UnderOne(i0 + ivec2(0, 1), alt), UnderOne(i0 + ivec2(1, 1), alt), f.x);
            return mix(a, b, f.y);
        }
        float gSunVis = 1.0;     // ...how much of the sun it let through (materials: the sun's highlight)
        vec3 gLitDir = vec3(0.0); // ...the baked light's direction and colour there (the same)
        vec3 gLitCol = vec3(0.0);

        """ + LightFlicker.Glsl + """
        // The flicker at a spot (LightFlicker.cs): c = the baked (and filtered) uLitC texel, share = the flickering share.
        // Its average is the old flicker's (1 - 0.3 share); the swing is the cell's blend of each flame's own wave.
        float LitFlicker(float t, vec4 c, float share)
        {
            vec2 z = (c.gb * 255.0 - 128.0) / 127.0 * 0.6;
            return max(1.0 - 0.3 * share + FlameWave(z, min(c.a * (255.0 / 248.0), 1.0), t), 0.0); // (alpha's low bits: the cell's links)
        }

        // The baked grid for a surface at p facing n (LightBake.SampleSurface in C#): read a little over half a cell along n.
        // Most places take the GPU's own trilinear filtering. Where the 8 cells round that point hold a cell inside a box,
        // or something stands between two of them (the low corner's flag: LightBaker.WriteFlags), they are filtered here
        // instead, leaving out cells inside boxes and cells behind the surface, so a thin wall's outside face, or the floor
        // at its foot, never reads the light of the room behind it.
        void LitGrid(vec3 p, vec3 n, out vec4 a, out vec4 b, out vec4 c)
        {
            vec3 uvw = (p + n * vec3(uLitMode.z, uLitOrigin.w, uLitMode.z) - uLitOrigin.xyz) * uLitScale.xyz;
            ivec3 size = textureSize(uLitC, 0);
            vec3 g = uvw * vec3(size) - 0.5;
            ivec3 c0 = clamp(ivec3(floor(g)), ivec3(0), size - 1);
            int flags = int(texelFetch(uLitC, c0, 0).r * 255.0 + 0.5);
            if ((flags & 2) != 0)
            {
                vec3 f = clamp(g - vec3(c0), 0.0, 1.0);
                vec3 cell = 1.0 / (uLitScale.xyz * vec3(size));
                // The home cell (the corner nearest the point): a corner across a blocked link from it (texture C's alpha
                // low bits: +x, +y, +z) is behind a wall that stands between two cell centres.
                ivec3 h = ivec3(greaterThanEqual(f, vec3(0.5)));
                ivec3 hq = min(c0 + h, size - 1);
                bool homeOpen = (int(texelFetch(uLitC, hq, 0).r * 255.0 + 0.5) & 1) == 0;
                ivec3 links = ivec3(int(texelFetch(uLitC, min(c0 + ivec3(0, h.y, h.z), size - 1), 0).a * 255.0 + 0.5) & 1,
                                    int(texelFetch(uLitC, min(c0 + ivec3(h.x, 0, h.z), size - 1), 0).a * 255.0 + 0.5) & 2,
                                    int(texelFetch(uLitC, min(c0 + ivec3(h.x, h.y, 0), size - 1), 0).a * 255.0 + 0.5) & 4);
                bvec3 blocked = bvec3(homeOpen && links.x != 0, homeOpen && links.y != 0, homeOpen && links.z != 0);
                vec4 sa = vec4(0.0);
                vec4 sb = vec4(0.0);
                vec4 sc = vec4(0.0);
                float sum = 0.0;
                for (int i = 0; i < 8; i++)
                {
                    ivec3 o = ivec3(i & 1, (i >> 1) & 1, i >> 2);
                    ivec3 q = min(c0 + o, size - 1);
                    vec3 t = mix(1.0 - f, f, vec3(o));
                    float w = t.x * t.y * t.z;
                    vec4 tc = texelFetch(uLitC, q, 0);
                    vec3 centre = uLitOrigin.xyz + (vec3(q) + 0.5) * cell;
                    bvec3 across = notEqual(o, h);
                    if ((int(tc.r * 255.0 + 0.5) & 1) != 0 || dot(centre - p, n) < 0.0 || w <= 0.0
                        || (blocked.x && across.x) || (blocked.y && across.y) || (blocked.z && across.z))
                        continue;
                    sa += texelFetch(uLitA, q, 0) * w;
                    sb += texelFetch(uLitB, q, 0) * w;
                    sc += tc * w;
                    sum += w;
                }
                if (sum > 1e-4)
                {
                    a = sa / sum;
                    b = sb / sum;
                    c = sc / sum;
                    return;
                }
            }
            a = texture(uLitA, uvw);
            b = texture(uLitB, uvw);
            c = texture(uLitC, uvw);
        }

        // How much of the sun reaches world point p past the ships and vehicles near the camera (SunShadows.cs): 12 taps of the
        // depth map round the point, offset along its normal, fading to 1 at the map's edge. 1 while the map is off.
        // How much of the sun reaches world point p past a planet's own ground, trees and rocks (WorldShadows.cs): four hardware-compared
        // taps (each a 2 x 2 blend) on a turning square round the point, offset along its normal, fading to 1 at the map's edge.
        float WorldShadow(vec3 p, vec3 n)
        {
            if (uWorldQ.x < 0.5)
                return 1.0;
            vec3 s = (uWorldVP * vec4(p - uWorldC.xyz + n * uWorldC.w, 1.0)).xyz;
            vec2 e = abs(s.xy - 0.5) * 2.0;
            float edge = max(e.x, e.y);
            if (edge >= 1.0 || s.z <= 0.0 || s.z >= 1.0)
                return 1.0;
            float cmp = s.z - uWorldQ.z * uWorldQ.w;
            float a = fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715)))) * 1.5708;
            vec2 o1 = vec2(cos(a), sin(a)) * uWorldQ.y;
            vec2 o2 = vec2(-o1.y, o1.x);
            float lit = texture(uWorldShadow, vec3(s.xy + o1, cmp)) + texture(uWorldShadow, vec3(s.xy - o1, cmp))
                + texture(uWorldShadow, vec3(s.xy + o2, cmp)) + texture(uWorldShadow, vec3(s.xy - o2, cmp));
            return mix(lit * 0.25, 1.0, smoothstep(0.8, 1.0, edge));
        }

        """ + CloudVolume.ShadeGlsl + """

        // SunShadow without the clouds: the ships' map and the world's.
        float SunShadowNear(vec3 p, vec3 n)
        {
            float world = WorldShadow(p, n);
            if (uShadowQ.x < 0.5)
                return world;
            vec3 s = (uShadowVP * vec4(p - uShadowC.xyz + n * uShadowC.w, 1.0)).xyz;
            vec2 e = abs(s.xy - 0.5) * 2.0;
            float edge = max(e.x, e.y);
            if (edge >= 1.0 || s.z <= 0.0 || s.z >= 1.0) // (outside the map's square or its depth: nothing there was drawn)
                return world;
            const vec2 taps[12] = vec2[12](vec2(-0.326, -0.406), vec2(-0.840, -0.074), vec2(-0.696, 0.457), vec2(-0.203, 0.621),
                vec2(0.962, -0.195), vec2(0.473, -0.480), vec2(0.519, 0.767), vec2(0.185, -0.893), vec2(0.507, 0.064),
                vec2(0.896, 0.412), vec2(-0.322, -0.933), vec2(-0.792, -0.598));
            float a = fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715)))) * 6.2832;
            mat2 r = mat2(cos(a), sin(a), -sin(a), cos(a)) * uShadowQ.y;
            float lit = 0.0;
            for (int i = 0; i < 12; i++)
            {
                float d = texture(uSunShadow, s.xy + r * taps[i]).r;
                lit += step(-uShadowQ.w, uShadowQ.z * (d - s.z));
            }
            return min(mix(lit / 12.0, 1.0, smoothstep(0.8, 1.0, edge)), world);
        }

        float SunShadow(vec3 p, vec3 n) { return SunShadowNear(p, n) * CloudSun(p); }

        // How open the sky is round world point p facing n, past the ships and vehicles near the camera (RoomShade.cs): amb, the
        // share of the eight diagonal directions in front of the surface (weighted by how squarely it faces each) that reach the
        // edge of their map without meeting a box; sun, the same share towards the sun. A shut room: 0 (the floor, for amb). 1 while
        // the maps are off. In the gun's pass every pixel reads the point at the eye with no normal.
        void RoomShade(vec3 p, vec3 n, out float amb, out float sun)
        {
            amb = 1.0;
            sun = 1.0;
            if (uKeyQ.y > 0.5) // (the gun's pass aboard a baked ship design: its sky at the eye, ShipLightBake.Sky.cs; LightGrid.BeginViewModel)
            {
                amb = uKeyQ.y - 1.0;
                sun = uKeyQ.z;
                return;
            }
            if (uRoomQ.x < 0.5)
                return;
            bool probe = uRoomQ.z > 0.5;
            vec4 q = vec4(probe ? vec3(0.0) : p - uRoomC.xyz + n * uRoomC.w, 1.0);
            float sa = 0.0, wa = 0.0, ss = 0.0, ws = 0.0;
            for (int i = 0; i < 8; i++) // (RoomShade.Dir: bit 0 x, bit 1 y, bit 2 z, set: +)
            {
                vec3 d = vec3((i & 1) == 0 ? -0.57735 : 0.57735, (i & 2) == 0 ? -0.57735 : 0.57735, (i & 4) == 0 ? -0.57735 : 0.57735);
                float w = probe ? 1.0 : max(dot(n, d), 0.0);
                float wsun = max(dot(uSunDir, d), 0.0);
                if (w <= 0.0 && wsun <= 0.0)
                    continue;
                vec3 s = (uRoomVP[i] * q).xyz;
                vec2 e = abs(s.xy - 0.5) * 2.0;
                float edge = max(e.x, e.y);
                // Near the camera the fine map; towards its edge into the far ring (which fades to the sky only at its own edge), so
                // the light doesn't brighten in a ring round the camera that follows it.
                float t = uRoomF.w > 0.5 && edge < 1.0 && s.z > 0.0 && s.z < 1.0 ? smoothstep(0.85, 1.0, edge) : 1.0;
                float lit = t < 1.0 ? texture(uRoomShade, vec4(s.xy, float(i), s.z - uRoomQ.w)) : 1.0;
                float farLit = 1.0;
                if (t > 0.0 && !probe && uRoomF.x > 0.5)
                {
                    vec3 f = (uRoomFarVP[i] * vec4(p - uRoomC.xyz + n * uRoomF.y, 1.0)).xyz;
                    vec2 fe = abs(f.xy - 0.5) * 2.0;
                    float fedge = max(fe.x, fe.y);
                    if (fedge < 1.0 && f.z > 0.0 && f.z < 1.0)
                        farLit = mix(texture(uRoomFar, vec4(f.xy, float(i), f.z - uRoomF.z)), 1.0, smoothstep(0.8, 1.0, fedge));
                }
                lit = mix(lit, farLit, t);
                sa += lit * w;
                wa += w;
                ss += lit * wsun;
                ws += wsun;
            }
            float open = wa > 0.0 ? sa / wa : 1.0;
            sun = ws > 0.0 ? ss / ws : 1.0;
            if (probe) // (the gun has no normal: half the directions open, beside a hull outside or in a doorway, is fully lit)
            {
                open = min(open * 2.0, 1.0);
                sun = min(sun * 2.0, 1.0);
            }
            else // (a surface that sees most of the sky is outside: fully lit. Karl, 2026-12-02: the Grafter's hull between two
                 // windows, in the trough where the hull steps out, read 0.69, 0.84 and 1 from its eight directions, a hard X of
                 // ambient across the panel. Under 0.35 (a room, a window's light on its floor) the share is kept as it is.)
                open = mix(open, 1.0, smoothstep(0.35, 0.7, open));
            amb = mix(uRoomQ.y, 1.0, open);
        }

        // How much of dynamic light i reaches world point p facing n past the walls round it (LampShadows.cs): 1 for a light with
        // no slot (its colour's alpha is the slot + 1) or while the maps are off. The point, nudged along its normal by more the
        // farther it is, is turned into the lamp body's frame and looked up on the cube face its biggest axis names, four soft taps.
        float LampShadow(int i, vec3 p, vec3 n)
        {
            int slot = int(uDynCol(i).a + 0.5) - 1;
            if (slot < 0 || uLampQ.x < 0.5)
                return 1.0;
            vec3 w = p - uDynPos(i).xyz;
            w += n * (0.01 + length(w) * uLampQ.w);
            vec3 v = vec3(dot(uLampRows[slot * 3].xyz, w), dot(uLampRows[slot * 3 + 1].xyz, w), dot(uLampRows[slot * 3 + 2].xyz, w));
            vec3 a = abs(v);
            int face;
            vec2 uv;
            float ma;
            if (a.x >= a.y && a.x >= a.z) { face = v.x >= 0.0 ? 0 : 1; uv = v.yz; ma = a.x; }
            else if (a.y >= a.z) { face = v.y >= 0.0 ? 2 : 3; uv = v.zx; ma = a.y; }
            else { face = v.z >= 0.0 ? 4 : 5; uv = v.xy; ma = a.z; }
            uv = uv / max(ma, 1e-4) * (0.925926 * 0.5) + 0.5; // (LampShadows.Guard)
            float d = min(length(v) * uLampRows[slot * 3].w, 1.0); // (1 / the slot's own reach: LampShadows.StoreOf)
            float r = (uLampP.y > 0.5 ? 1.0 - d : d) - uLampQ.y * uLampRows[slot * 3].w / uLampQ.z; // (the bias is so many cm whatever the slot's reach: LampShadows.SignedBias)
            float layer = float(slot * 6 + face);
            float t = uLampP.x * 0.75;
            float lit = texture(uLampShadow, vec4(uv + vec2(-t, -t), layer, r)) + texture(uLampShadow, vec4(uv + vec2(t, -t), layer, r))
                      + texture(uLampShadow, vec4(uv + vec2(-t, t), layer, r)) + texture(uLampShadow, vec4(uv + vec2(t, t), layer, r));
            return lit * 0.25;
        }

        // Dynamic light i at world point p facing n (a lamp, a muzzle flash, a blast). All round: a soft inverse-square-like falloff to
        // zero at its range, by how much the surface faces it, past its shadow. A spot (Sean 2026-11-23: high-bay pendants as cones of
        // light on the floor): the same inside its cone, soft over the outer 35% of it in cosine, nothing outside it; plus a flat
        // fill under a wider cone, the light its pool throws back (SpotFill of it), so a lit hall's machines aren't black on their
        // sides. Its shadow is read only where it lights.
        const float SpotFill = 0.14;
        // A strip's light behind its face (the room's light thrown back onto the ceiling it hangs from), and what reaches its sides.
        const float StripFill = 0.05;

        vec3 DynLight(int i, vec3 p, vec3 n)
        {
            vec4 lp = uDynPos(i);
            vec3 c = lp.xyz;
            vec3 h = uDynLine(i).xyz;
            float hh = dot(h, h);
            // The nearest point first (a strip's: lit from its nearest point, so a long one reaches as far all along it), and out of
            // reach nothing more is worked out: most lights in a cluster's list miss most of its pixels (no sqrt, no atan for those).
            vec3 rel = p - c;
            float u = 0.0;
            if (hh > 1e-6)
            {
                u = dot(rel, h) / hh;
                c += h * clamp(u, -1.0, 1.0);
            }
            vec3 l = c - p;
            float d2 = dot(l, l);
            if (d2 >= lp.w * lp.w)
                return vec3(0.0);
            float d = sqrt(d2);
            float q = d / lp.w;
            float f = (1.0 - q * q) * (1.0 - q * q);
            float run = 1.0;
            if (hh > 1e-6)
            {
                // A whole bar is one light (Karl 2026-11-28: light from the whole bar, not points along it). Lit from its nearest point
                // alone, a long one would light a spot a few metres off as a 1.8 m piece of it did; a line gives by the angle it fills
                // as seen from p, so it gains that angle over a piece's (StripPiece: the old ConstructLamps.StripSpacing), never under 1.
                float hl = sqrt(hh);
                float t = u * hl;
                float dp = max(length(rel - h * u), 0.1);
                const float StripPiece = 0.9;
                run = max((atan((hl - t) / dp) + atan((hl + t) / dp)) / (2.0 * atan(StripPiece / dp)), 1.0);
            }
            vec3 ld = l / max(d, 1e-3);
            float face = max(dot(n, ld) * 0.8 + 0.2, 0.0);
            vec4 s = uDynSpot(i);
            vec3 lc = uDynCol(i).rgb;
            if (s.w < -1.0)
                return lc * f * face * LampShadow(i, p, n);
            if (s.w > 1.0) // (a strip: a flat diffuser lights its room side by the cosine off its face, twice over so it gives what a bulb gave all round; not the ceiling or wall it is on)
                return lc * (f * face * run) * (2.0 * mix(StripFill, 1.0, max(dot(-ld, s.xyz), 0.0))) * LampShadow(i, p, n);
            float cd = dot(-ld, s.xyz);
            float cone = smoothstep(s.w, mix(s.w, 1.0, 0.35), cd);
            float wide = smoothstep(s.w - 0.35, s.w, cd);
            if (wide <= 0.0)
                return vec3(0.0);
            return lc * f * (face * cone + SpotFill * wide) * LampShadow(i, p, n);
        }

        // A ship design's baked room light (ShipLightBake.cs, Karl 2026-11-28: no cap on a room's lamps) and its sky (ShipLightBake.Sky.cs,
        // dark-first lighting L1, Sean 2026-12-02), only in the design mesh's program (SHIP_GRID: Renderer.Design.cs). Read once a pixel
        // (ShipRead, at the top of ApplyLightAt) a cell and a half off the surface, so a thin wall's far side never reads the room behind
        // it. Its lamps are marked among the frame's dynamic lights (uDynSpot's w 3) and left out here. The sky's share takes the place of
        // the dark interiors' maps (RoomShade) for the design's own pixels: open (1) past the grid and in an open brick, the floor in a
        // brick with none (dark where unknown).
        #ifdef SHIP_GRID
        uniform sampler3D uShipA;  // the atlas of bricks that hold light or a mixed sky (ShipLightBake.Grid): rgb the light reaching the cell (RGB9E5)
        uniform sampler3D uShipB;  // ...xyz its average direction (length: how one-sided), w the sky's share (eased: 1 open)
        uniform usampler3D uShipI; // each brick of 8 cells: its place in the atlas + 1, 0 none (no light, no sky), 0xffffffff no light and all open sky, top bit set its place in uShipSky + 1
        uniform sampler3D uShipSky; // the atlas of bricks with no light and a mixed sky: r the sky's share
        uniform vec4 uShipS;       // xyz: the sky's atlas's size in texels; w: its bricks across
        uniform mat4 uShipM;       // world to the grid's cells
        uniform vec4 uShipQ;       // x: 1 while the body has one, y: the frame's lamp strength, z: the normal offset (m), w: the sky's floor (under 0: no sky, RoomShade's maps)
        uniform vec4 uShipN;       // xyz: the grid's size in cells; w: the atlas's bricks across
        uniform vec4 uShipR;       // xyz: the atlas's size in texels; w: its bricks down
        vec3 gShipLit = vec3(0.0); // (ShipRead's: the baked lamps' light at the pixel)
        float gShipSky = -1.0;     // (...and the sky's share, -1 where the grid doesn't say: RoomShade's maps then)
        // The brick of the low corner of the 8 cells round cell-space point g: its index (0 none, 0xffffffff open) and g within its
        // stored block, which holds its high neighbours' first cells too (ShipLightBake.Stored), so the hardware's filtering inside it
        // is the whole grid's. False: g is past the grid.
        bool ShipBrick(vec3 g, out uint id, out vec3 local)
        {
            id = 0u;
            local = vec3(0.0);
            if (any(lessThan(g, vec3(-0.5))) || any(greaterThan(g, uShipN.xyz - 0.5)))
                return false;
            ivec3 c0 = clamp(ivec3(floor(g)), ivec3(0), ivec3(uShipN.xyz) - 1);
            ivec3 br = c0 / 8;
            id = texelFetch(uShipI, br, 0).r;
            local = clamp(g - vec3(br * 8), vec3(0.0), vec3(8.0));
            return true;
        }
        vec3 ShipAtlas(uint id, vec3 local)
        {
            int k = int(id) - 1;
            int ax = int(uShipN.w + 0.5), ay = int(uShipR.w + 0.5);
            ivec3 slot = ivec3(k % ax, (k / ax) % ay, k / (ax * ay));
            return (vec3(slot * 9) + local + 0.5) / uShipR.xyz;
        }
        // The sky's share at cell-space point g (ShipLightBake.Sky.cs): open past the grid and in an open brick, shut in a brick with none.
        float ShipSkyAt(vec3 g)
        {
            uint id;
            vec3 local;
            if (!ShipBrick(g, id, local) || id == 0xffffffffu)
                return 1.0;
            if (id == 0u)
                return 0.0;
            if ((id & 0x80000000u) != 0u) // (no lamp, a mixed sky: its own atlas, a byte a cell)
            {
                int ks = int(id & 0x7fffffffu) - 1;
                int sx = int(uShipS.w + 0.5), sy = int(uShipS.y / 9.0 + 0.5);
                ivec3 ss = ivec3(ks % sx, (ks / sx) % sy, ks / (sx * sy));
                return clamp(texture(uShipSky, (vec3(ss * 9) + local + 0.5) / uShipS.xyz).r, 0.0, 1.0);
            }
            return clamp(texture(uShipB, ShipAtlas(id, local)).w, 0.0, 1.0);
        }
        void ShipRead(vec3 p, vec3 n)
        {
            gShipLit = vec3(0.0);
            gShipSky = -1.0;
            if (uShipQ.x < 0.5)
                return;
            // The sky further off the surface than the lamps (4 cells): its share steps from open to none at the skin, and on a sloped
            // hull side the 8 cells round a point a cell and a half (or two and a half) out reach back into it (dark patches on the
            // Grafter's nose, 2026-12-02).
            if (uShipQ.w >= 0.0)
                gShipSky = ShipSkyAt((uShipM * vec4(p + n * (uShipQ.z * 2.6667), 1.0)).xyz - 0.5);
            uint id;
            vec3 local;
            if (!ShipBrick((uShipM * vec4(p + n * uShipQ.z, 1.0)).xyz - 0.5, id, local) || id == 0u || (id & 0x80000000u) != 0u)
                return; // (no lamp's light here)
            vec3 uvw = ShipAtlas(id, local);
            vec3 a = texture(uShipA, uvw).rgb;
            vec4 b = texture(uShipB, uvw);
            float one = min(length(b.xyz), 1.0);
            vec3 nb = normalize(mat3(uShipM) * n); // (the baked direction is in the body's frame, as the grid is: a ship turned off its rest heading shaded its faces by the wrong side, 2026-11-29)
            float face = mix(0.6, max(dot(nb, b.xyz / max(one, 1e-3)) * 0.8 + 0.2, 0.0), one); // (DynLight's face, by the light's direction)
            gShipLit = a * face * uShipQ.y;
        }
        vec3 ShipLight(vec3 p, vec3 n) { return gShipLit; } // (as ShipRead read it at this pixel)
        #define SHIP_SKIP(i) if (uDynSpot(i).w > 2.5) continue;
        #define SHIP_FLOOR uShipQ.w
        #else
        void ShipRead(vec3 p, vec3 n) { }
        const float gShipSky = -1.0;
        #define SHIP_FLOOR 0.0
        vec3 ShipLight(vec3 p, vec3 n) { return vec3(0.0); }
        #define SHIP_SKIP(i)
        #endif

        // The first-person gun's pass (drawn in camera space, so no lamp of the frame's reaches it): the lamps as they reach the eye
        // (ConstructLamps.EyeLight), in uLitOrigin, their way in uLitScale (camera space). Zero in any other pass (uLitMode.z).
        vec3 ProbeLamps(vec3 n, float wrap)
        {
            if (uLitMode.z < 0.5 || uLitMode.x > 0.5 && uLitMode.x < 1.5)
                return vec3(0.0);
            vec3 d = uLitScale.xyz;
            float facing = (1.0 - min(length(d), 1.0)) * 0.6 + max((dot(n, d) + wrap) / (1.0 + wrap), 0.0); // (as mode 2's grid probe)
            vec3 l = uLitOrigin.rgb * facing;
            return l / (1.0 + 0.45 * max(max(l.r, l.g), l.b)); // (the soft knee the lamps get in mode 5)
        }

        // ApplyLight plus the baked light at world position p (mode 0: ApplyLight, with the sun shadows and the key light).
        vec3 ApplyLightAt(vec3 albedo, vec3 n, float wrap, vec3 p)
        {
            float key = uKeyQ.x > 0.0 ? uKeyQ.x : 1.0;
            float room, roomSun;
            ShipRead(p, n);
            if (gShipSky >= 0.0) // (a ship design's own pixels: the sky as baked, ShipLightBake.Sky.cs; the sun stays on its shadow maps)
            {
                room = mix(SHIP_FLOOR, 1.0, gShipSky);
                roomSun = gShipSky;
            }
            else
                RoomShade(p, n, room, roomSun);
            if (gUnderSky < 0.0 && uUnderQ.x > 0.5) // (anything else under dug ground: a body, a player or a zombie in a tunnel; UnderSky.cs)
            {
                float under = UnderAt(p);
                if (under < 0.999)
                    gUnderSky = under;
            }
            if (gUnderSky >= 0.0) // (a mine: the sky's light falls to the 3% floor every unlit place keeps, and the sun with it: RoomShade.Floor)
            {
                room = min(room, mix(UNDER_FLOOR, 1.0, gUnderSky));
                roomSun = min(roomSun, smoothstep(0.05, 0.45, gUnderSky));
            }
            gLitAmb = room;
            float shade = SunShadow(p, n);
            if (gUnderSky >= 0.0)
                shade *= roomSun; // (the sun's map may not hold the dug faces: no sun down a tunnel either way)
            if (uShadowQ.x < 0.5)
                shade *= roomSun; // (no sun map: the dark interiors' share towards the sun keeps it out of shut rooms)
            gSunVis = shade;
            if (uLitMode.x < 0.5)
            {
                vec3 sl = ShipLight(p, n);
                sl = sl / (1.0 + 0.45 * max(max(sl.r, sl.g), sl.b));
                return ApplyLightVisAmb(albedo, n, wrap, uSunColor * key * shade, room) + albedo * (sl + ProbeLamps(n, wrap));
            }
            if (uLitMode.x > 4.5) // (an unlit map's classic light plus the frame's dynamic lights: lamps on constructs, ConstructLamps.cs)
            {
                vec3 dl = ShipLight(p, n);
                int cl;
                int nd5 = LitList(p, int(uLitMode.w + 0.5), cl);
                for (int j = 0; j < nd5; j++) // (the lights that reach p's cluster: LitList)
                {
                    int i = cl < 0 ? j : int(uClusterI[cl + j]);
                    SHIP_SKIP(i)
                    dl += DynLight(i, p, n);
                }
                // A soft knee (2026-11-14): a lamp's pool stays strong, but a wall or a roof a metre or two from a lamp is no
                // longer burnt white (ConstructLamps' strengths are set for it: a brightest channel of 1 comes out 0.69, 2 comes out 1.05).
                dl = dl / (1.0 + 0.45 * max(max(dl.r, dl.g), dl.b)); // (on the brightest channel: the sodium's amber keeps its hue)
                gSunVis = shade;
                return ApplyLightVisAmb(albedo, n, wrap, uSunColor * key * shade, room) + albedo * dl;
            }
            vec4 a;
            vec4 b;
            vec4 c;
            if (uLitMode.x < 1.5 || uLitMode.x > 2.5)
                LitGrid(p, n, a, b, c);
            else
            {
                a = uProbeA;
                b = uProbeB;
                c = uProbeC;
            }
            b.w *= room;
            gLitAmb = b.w;
            float skyLum = max(dot(uFog, vec3(0.3333)), 0.05);
            vec3 sky = mix(uAmbSky, uFog / skyLum * dot(uAmbSky, vec3(0.3333)), uSkyTint);
            vec3 amb = mix(uAmbGround, sky, dot(n, uUp) * 0.5 + 0.5) * b.w;
            float sunVis = min(c.r * (255.0 / 252.0), 1.0) * shade; // (its low two bits are flags: LightBaker.WriteFlags; shade: the ships' shadows)
            gSunVis = sunVis;
            gLitDir = b.xyz;
            gLitCol = a.rgb;
            float diff = max((dot(n, uSunDir) + wrap) / (1.0 + wrap), 0.0) * sunVis;
            float facing = (1.0 - min(length(b.xyz), 1.0)) * 0.6 + max((dot(n, b.xyz) + wrap) / (1.0 + wrap), 0.0);
            vec3 lit = a.rgb * facing * LitFlicker(uLitMode.y, c, a.a);
            int cl;
            int nd = LitList(p, uLitMode.x < 1.5 ? int(uLitMode.w + 0.5) : 0, cl);
            lit += ShipLight(p, n);
            for (int j = 0; j < nd; j++) // (the lights that reach p's cluster: LitList)
            {
                int i = cl < 0 ? j : int(uClusterI[cl + j]);
                SHIP_SKIP(i)
                lit += DynLight(i, p, n);
            }
            if (uLitMode.x > 2.5) // (--light-debug's pictures: the grid's light alone, or its sky and sun visibility)
                return uLitMode.x < 3.5 ? lit + vec3(0.02) : vec3(b.w * 0.6 + sunVis * 0.4, b.w * 0.6 + sunVis * 0.4, b.w * 0.6);
            return albedo * (amb + uSunColor * key * diff + lit + ProbeLamps(n, wrap));
        }

        // The sky's colour in direction d (unit) without sun, moon, stars or clouds (SkySettings.Gradient in C#).
        vec3 SkyGradient(vec3 d)
        {
            if (uOuterFog.w > uOuterFog.z) // shaped flat maps: below the horizon is the horizon colour (no dark ground band)
                d = normalize(vec3(d.x, max(d.y, 0.0), d.z) + vec3(0.0, 1e-5, 0.0));
            float y = d.y;
            vec3 c = y >= 0.0 ? mix(uSkyHorizon, uSkyZenith, sqrt(min(y, 1.0)))
                              : mix(uSkyHorizon, uSkyGround, smoothstep(0.0, 0.3, -y));
            float s = max(dot(d, uSkyHazeDir), 0.0);
            float h = uSkyHaze.w * pow(s, 6.0) * (1.0 - 0.6 * min(abs(y), 1.0));
            return mix(c, uSkyHaze.rgb, clamp(h, 0.0, 1.0));
        }

        // The horizon fade's start radius in direction d from the centre (between the two nearest of 64 directions).
        float OuterStart(vec2 d)
        {
            if (dot(d, d) < 1e-8)
                return uOuterR[0].x; // (atan(0, 0) is undefined)
            float a = atan(d.y, d.x) * (64.0 / 6.28318531);
            if (a < 0.0)
                a += 64.0;
            int i = int(a);
            float t = a - float(i);
            i = i % 64;
            int j = (i + 1) % 64;
            return mix(uOuterR[i >> 2][i & 3], uOuterR[j >> 2][j & 3], t);
        }

        // The haze's colour along d (unit). Off a planetoid: the sky's gradient, as painted. On one (uLitFog.w), the haze is light the air
        // scatters (Hoffman-Preetham, Quilez's "better fog", Unreal's sky-lit height fog): the gradient's hue, as bright as the light
        // reaching the air (uLitFog.x: the sun through the clouds and the sky against a clear day), its sun-side glow only as strong as
        // the sun getting through (uLitFog.y), and "up" the camera's, not world +Y, with the horizon dipped as the sky draws it.
        vec3 FogGradient(vec3 d)
        {
            if (uLitFog.w < 0.5)
                return SkyGradient(d);
            float y = (dot(d, uUp) + uLitFog.z) / (1.0 + uLitFog.z);
            vec3 c = y >= 0.0 ? mix(uSkyHorizon, uSkyZenith, sqrt(min(y, 1.0)))
                              : mix(uSkyHorizon, uSkyGround, smoothstep(0.0, 0.3, -y));
            float s = max(dot(d, uSkyHazeDir), 0.0);
            float h = uSkyHaze.w * uLitFog.y * pow(s, 6.0) * (1.0 - 0.6 * min(abs(y), 1.0));
            return mix(c, uSkyHaze.rgb, clamp(h, 0.0, 1.0)) * uLitFog.x;
        }

        // How much of the haze a ray of length dist along d holds against a level one: the air thins with height (scale height
        // 1.5 km), so a ray climbing to a far crown or a peak crosses less of it (the integral of exp(-h/H) along the ray, Quilez).
        // Planetoids only; never more than a level ray's.
        float FogHeight(vec3 d, float dist)
        {
            if (uLitFog.w < 0.5)
                return 1.0;
            float k = dist * max(dot(d, uUp), 0.0) / 1500.0;
            return k < 1e-3 ? 1.0 : (1.0 - exp(-k)) / k;
        }

        // The haze volume (AerialFog.cs) along v (from the eye, dist long): what gets through and what the air adds, from the 3D texture laid
        // round the camera each frame (direction by azimuth and a horizon-packed height, distance by its square root). False while it is off.
        bool AerialApply(inout vec3 col, vec3 v, float dist)
        {
            if (uCloudH[6].w < 0.5)
                return false;
            vec3 d = v / max(dist, 1e-4);
            float e = clamp(dot(d, uCloudH[7].xyz), -1.0, 1.0);
            float az = atan(dot(d, uCloudH[6].xyz), dot(d, uCloudH[5].xyz)) * 0.15915494 + 0.5;
            float el = 0.5 + 0.5 * sign(e) * sqrt(abs(e));
            vec4 a = texture(uAerial, vec3(az, el, sqrt(min(dist * uCloudH[5].w, 1.0))));
            col = col * a.a + a.rgb;
            return true;
        }

        vec3 ApplyFogOpen(vec3 col, vec3 world, vec3 v, float dist)
        {
            if (uSkyFog > 0.5 && AerialApply(col, v, dist))
                return col;
            float f = clamp((dist - uFogRange.x) / (uFogRange.y - uFogRange.x), 0.0, 1.0) * uFogMax * FogHeight(v / max(dist, 1e-4), dist);
            if (uOuterFog.w > uOuterFog.z) // past a shaped map's outline: fully into the horizon, wherever the camera is
            {
                vec2 od = world.xz - uOuterFog.xy;
                float os = OuterStart(od);
                f = max(f, smoothstep(os, os + (uOuterFog.w - uOuterFog.z), length(od)));
            }
            vec3 fogCol = uSkyFog > 0.5 ? FogGradient(v / max(dist, 1e-4)) : uFog;
            return mix(col, fogCol, f);
        }

        vec3 ApplyFog(vec3 col, vec3 world)
        {
            if (uFogRange.y <= uFogRange.x)
                return col;
            vec3 v = world - uCam;
            float dist = length(v);
            // Under ground the air holds no sky light (lighting brief L2): the haze fades with the share of the sky there.
            float sky = gUnderSky >= 0.0 ? gUnderSky : UnderAt(world);
            if (sky < 0.999)
            {
                vec3 open = ApplyFogOpen(col, world, v, dist);
                return mix(col, open, clamp(sky, 0.0, 1.0));
            }
            return ApplyFogOpen(col, world, v, dist);
        }
        """;

    /// <summary>Sets the light uniforms on <paramref name="program"/> (binds it) and remembers it for <see cref="Use"/>.</summary>
    public static void Upload(GlProgram program)
    {
        program.Use();
        if (!Programs.Contains(program.Id))
            Programs.Add(program.Id);
        LightGrid.Register(program); // the baked light's block and textures (LightGrid.cs)
        SurfaceGpu.Register(program); // the shared material table (Surfaces.cs)
        SurfaceDetail.Register(program); // the materials' detail textures (SurfaceDetail.cs)
        CloudVolume.ShadeBuffer(); // the cloud shadow grid's block, bound before any world is drawn (CloudVolume.Shade.cs)
        Native.glUniform1i(Loc(program.Id, "uAerial\0"u8), AerialFog.Unit); // the haze volume's texture (AerialFog.cs)
        Locs(program.Id, fresh: true);
        Send(program.Id, Current);
        // A neutral sky until the first SetFog, so menus drawn before any map (gun previews) aren't tinted.
        Native.glUniform3f(Loc(program.Id, "uFog\0"u8), DefaultSky.X, DefaultSky.Y, DefaultSky.Z);
    }

    /// <summary>
    /// Makes <paramref name="light"/> the light of every scene shader. Does nothing when it already is; otherwise re-sends
    /// it to every program <see cref="Upload"/> saw (a few dozen glUniform calls) and puts the bound program back.
    /// Returns true if anything changed.
    /// </summary>
    public static bool Use(in LightSetup light)
    {
        if (light == Current)
            return false;
        Current = light;
        Changes++;
        if (Programs.Count == 0)
            return true;
        int bound;
        Native.glGetIntegerv(GL_CURRENT_PROGRAM, &bound);
        for (var i = Programs.Count - 1; i >= 0; i--)
        {
            if (!Native.glIsProgram(new GlProgram(Programs[i])))
            {
                LocCache.Remove(Programs[i]);
                Programs.RemoveAt(i); // deleted by its renderer
                continue;
            }
            Native.glUseProgram(new GlProgram(Programs[i]));
            Send(Programs[i], light);
        }
        Native.glUseProgram(new GlProgram((uint)bound));
        return true;
    }

    private static void Send(uint program, in LightSetup l)
    {
        var loc = Locs(program);
        Native.glUniform3f(loc[0], l.SunDir.X, l.SunDir.Y, l.SunDir.Z);
        Native.glUniform3f(loc[1], l.SunColor.X, l.SunColor.Y, l.SunColor.Z);
        Native.glUniform3f(loc[2], l.AmbSky.X, l.AmbSky.Y, l.AmbSky.Z);
        Native.glUniform3f(loc[3], l.AmbGround.X, l.AmbGround.Y, l.AmbGround.Z);
        var up = l.Up == default ? Vector3.UnitY : l.Up;
        Native.glUniform3f(loc[4], up.X, up.Y, up.Z);
        Native.glUniform1f(loc[5], SkyTint);
        Native.glUniform1f(loc[6], l.FogMax);
        Native.glUniform1f(loc[7], l.SkyFog ? 1f : 0f);
        Native.glUniform3f(loc[8], l.Zenith.X, l.Zenith.Y, l.Zenith.Z);
        Native.glUniform3f(loc[9], l.Horizon.X, l.Horizon.Y, l.Horizon.Z);
        Native.glUniform3f(loc[10], l.Ground.X, l.Ground.Y, l.Ground.Z);
        Native.glUniform3f(loc[11], l.HazeDir.X, l.HazeDir.Y, l.HazeDir.Z);
        Native.glUniform4f(loc[12], l.Haze.X, l.Haze.Y, l.Haze.Z, l.Haze.W);
        Native.glUniform4f(loc[13], l.OuterFog.X, l.OuterFog.Y, l.OuterFog.Z, l.OuterFog.W);
        var starts = stackalloc float[Map.OuterFogDirections];
        for (var i = 0; i < Map.OuterFogDirections; i++)
            starts[i] = l.OuterStarts is { Length: Map.OuterFogDirections } r ? r[i] : l.OuterFog.Z;
        Native.glUniform4fv(loc[14], Map.OuterFogDirections / 4, starts); // packed 4 per vec4 (fewer uniform slots)
        Native.glUniform4f(loc[15], l.LitFog.X, l.LitFog.Y, l.LitFog.Z, l.LitFog.W);
    }

    // Each program's light uniform locations, in Send's order (the light changes every frame in a star system: the sun and
    // "up" move, and asking GL for 15 names in every scene program each time was CPU for nothing). Upload makes them again,
    // so a program id GL hands out again after a delete never reads an old program's.
    private static readonly Dictionary<uint, int[]> LocCache = new();
    private static readonly string[] SendNames = ["uSunDir", "uSunColor", "uAmbSky", "uAmbGround", "uUp", "uSkyTint", "uFogMax", "uSkyFog", "uSkyZenith", "uSkyHorizon", "uSkyGround", "uSkyHazeDir", "uSkyHaze", "uOuterFog", "uOuterR", "uLitFog"];

    private static int[] Locs(uint program, bool fresh = false)
    {
        if (!fresh && LocCache.TryGetValue(program, out var locs))
            return locs;
        locs = new int[SendNames.Length];
        Span<byte> z = stackalloc byte[32];
        for (var i = 0; i < SendNames.Length; i++)
        {
            var n = System.Text.Encoding.ASCII.GetBytes(SendNames[i], z);
            z[n] = 0;
            fixed (byte* pz = z)
                locs[i] = Native.glGetUniformLocation(new GlProgram(program), pz);
        }
        LocCache[program] = locs;
        return locs;
    }

    private static int Loc(uint program, ReadOnlySpan<byte> nameZ)
    {
        fixed (byte* p = nameZ)
            return Native.glGetUniformLocation(new GlProgram(program), p);
    }

    /// <summary>The uniform names <see cref="Glsl"/> declares (the self-test checks the shader and the C# agree); the array uOuterR is apart.</summary>
    public static readonly string[] UniformNames =
        ["uSunDir", "uSunColor", "uAmbSky", "uAmbGround", "uUp", "uSkyTint", "uFogMax", "uCam", "uFog", "uFogRange", "uSkyFog", "uSkyZenith", "uSkyHorizon", "uSkyGround", "uSkyHazeDir", "uSkyHaze", "uOuterFog", "uLitFog", "uLitA", "uLitB", "uLitC", "uSunShadow", "uWorldShadow"];

    /// <summary>How much of the sun a full cloud cover keeps off the air (the rest of the sky's cover in proportion).</summary>
    public const float CloudSunBlock = 0.75f;

    /// <summary>The sun's weight in the light the haze scatters, against the sky's ambient at 1 (the sun lights the air from one side).</summary>
    public const float FogSunShare = 0.5f;

    /// <summary>
    /// <paramref name="now"/> with its lit fog (<see cref="LightSetup.LitFog"/>) on a planetoid with a sky: the haze is light the air
    /// scatters, so it is as bright as the sun and sky reaching it, against a clear day's (Fog colour from the light, research page
    /// "Why Tangle's fog glows", 2026-12-01). The clouds (the sky's cover and the weather's) keep the sun off it, a set sun leaves only the
    /// sky. <paramref name="stormK"/>: how far a storm already turned the sky's colours to its own lit grey (RainStorm.Gloom, ColdStorm's
    /// level), which this leaves alone. Steps of 1/64, so the light is re-sent only when it really changes. Any other map: unchanged.
    /// </summary>
    public static LightSetup LitFog(Map map, in LightSetup now, float stormK, Vector3 camera)
    {
        if (map.Planetoid is not { } pl || map.Skybox is not { } s || !now.SkyFog)
            return now;
        var clear = s.Light();
        var clearSun = Lum(s.SunColor) * s.SunIntensity * DefaultSunStrength;
        var refLight = MathF.Max(Lum(clear.AmbSky) + FogSunShare * clearSun, 1e-3f);
        var cover = s.CloudCoverage + (1f - s.CloudCoverage) * SkyRenderer.WeatherCover;
        var sun = Lum(now.SunColor) * (1f - CloudSunBlock * Math.Clamp(cover, 0f, 1f));
        var iso = (Lum(now.AmbSky) + FogSunShare * sun) / refLight;
        iso += (1f - iso) * Math.Clamp(stormK, 0f, 1f);
        var lobe = 1f - CloudSunBlock * Math.Clamp(cover, 0f, 1f); // (the sun's share through the clouds alone: the haze and the sun's colour carry the time of day)
        var dip = PlanetRenderer.HorizonDip(pl, camera);
        LitTerms = (Lum(now.AmbSky), Lum(now.SunColor), 1f / refLight, Math.Clamp(stormK, 0f, 1f), lobe);
        return now with
        {
            LitFog = new Vector4(MathF.Round(Math.Clamp(iso, 0f, 1.25f) * 64f) / 64f, MathF.Round(Math.Clamp(lobe, 0f, 1f) * 64f) / 64f,
                MathF.Round(dip * 256f) / 256f, 1f),
        };
    }

    /// <summary>The last <see cref="LitFog"/>'s light on the air (the haze volume lights each of its samples with them, <see cref="AerialFog"/>):
    /// the sky's ambient and the sun's brightness (before the clouds), one over a clear day's, the storm's share, the sun through the cover.</summary>
    public static (float Amb, float Sun, float InvRef, float StormK, float CloudAvg) LitTerms;

    private static float Lum(Vector3 c) => (c.X + c.Y + c.Z) / 3f;

    /// <summary>
    /// C# mirror of <see cref="Glsl"/>'s SkyGradient under <paramref name="l"/> (the self-test checks horizons with it).
    /// </summary>
    public static Vector3 SkyGradient(in LightSetup l, Vector3 d)
    {
        if (l.OuterFog.W > l.OuterFog.Z)
            d = Vector3.Normalize(new Vector3(d.X, MathF.Max(d.Y, 0f), d.Z) + new Vector3(0f, 1e-5f, 0f));
        return SkySettings.Gradient(d, l.Zenith, l.Horizon, l.Ground, l.HazeDir, new Vector3(l.Haze.X, l.Haze.Y, l.Haze.Z), l.Haze.W);
    }

    /// <summary>C# mirror of <see cref="Glsl"/>'s OuterStart: the horizon fade's start radius in direction <paramref name="d"/> (x, z) from its centre.</summary>
    public static float OuterStart(in LightSetup l, Vector2 d)
    {
        const int n = Map.OuterFogDirections;
        if (l.OuterStarts is not { Length: n } r)
            return l.OuterFog.Z;
        var a = MathF.Atan2(d.Y, d.X) * (n / MathF.Tau);
        if (a < 0f)
            a += n;
        var i = (int)a;
        var t = a - i;
        i %= n;
        return r[i] + (r[(i + 1) % n] - r[i]) * t;
    }

    /// <summary>
    /// C# mirror of <see cref="Glsl"/>'s ApplyFog: <paramref name="col"/> at <paramref name="world"/> seen from
    /// <paramref name="cam"/>, with the flat fog colour <paramref name="fog"/> and range (start, end) as SetFog gives them.
    /// </summary>
    public static Vector3 ApplyFog(in LightSetup l, Vector3 col, Vector3 world, Vector3 cam, Vector3 fog, Vector2 range)
    {
        if (range.Y <= range.X)
            return col;
        var v = world - cam;
        var dist = v.Length();
        var f = Math.Clamp((dist - range.X) / (range.Y - range.X), 0f, 1f) * l.FogMax;
        if (l.OuterFog.W > l.OuterFog.Z)
        {
            var od = new Vector2(world.X - l.OuterFog.X, world.Z - l.OuterFog.Y);
            var os = OuterStart(l, od);
            var t = Math.Clamp((od.Length() - os) / (l.OuterFog.W - l.OuterFog.Z), 0f, 1f);
            f = MathF.Max(f, t * t * (3f - 2f * t));
        }
        var fogCol = l.SkyFog ? SkyGradient(l, v / MathF.Max(dist, 1e-4f)) : fog;
        return Vector3.Lerp(col, fogCol, f);
    }
}
