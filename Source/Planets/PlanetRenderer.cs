using System.Collections.Concurrent;
using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// Draws a <see cref="Planetoid"/>'s ground: the streamed terrain's CDLOD (StreamedTerrainRenderer.cs, Strugar 2010) on
/// each of the six cube faces, bent onto the sphere. A face is a quadtree of nodes of <see cref="Planetoid.PageCells"/>
/// cells at their level's spacing (the top level is the whole face); a node near enough the camera is split, so detail
/// falls off with distance. A node's page (65 x 65 texels) holds each vertex's position relative to the page's origin,
/// its normal and colour, worked out on a worker thread from the planetoid's features; the vertex shader only adds the
/// origin, so far-away pages lose nothing to float precision. Vertices morph into the next level's grid near the end of
/// their range (positions, normals and colours together), so levels meet without cracks or pops; skirts hang down along
/// "up" to hide what's left while a page is coming. Nodes below the horizon are skipped (<see cref="BelowHorizon"/>).
/// <para>
/// The sky light and fog lean on the local "up" (away from the centre), not on world +Y: the shader corrects
/// <c>ApplyLightAt</c>'s sky/ground ambient and colours the haze with the sky gradient seen from where the camera stands.
/// </para>
/// </summary>
public sealed unsafe partial class PlanetRenderer
{
    private const int PageCells = Planetoid.PageCells;
    private const int PageVerts = PageCells + 1;
    private const int Quarter = PageCells / 2;
    private const int QuarterVerts = Quarter + 1;
    private const int Apron = PageVerts + 2;

    /// <summary>The finest level is drawn within this many of its node widths of the camera.</summary>
    public const float RangeScale = 2f;

    /// <summary>
    /// Each coarser level's range, in its own node widths, falls from <see cref="RangeScale"/> to this: the triangles a level
    /// shows fall with the square of it, and far off they were a few pixels across. Below about 1.5 a node could border one
    /// two levels coarser, which the morph can't join.
    /// </summary>
    public const float FarRangeScale = 1.6f;

    /// <summary>Pages kept on the GPU (two 65 x 65 RGBA32F layers each: 135 KB).</summary>
    public const int MaxPages = 512;

    private const int MaxLevels = 16;
    private const int MaxInstances = 4096;
    private const int FloatsPerInstance = 8;
    private const int UploadsPerFrame = 4; // (two 135 KB textures a page: at 60 frames a second still 240 pages a second)
    private const int MaxPending = 64;
    private const double LowestSpare = 40; // metres under the lowest ground the top pages found: the pits they missed (BelowHorizon)
    private const int PosUnit = 10, NrmUnit = 11; // texture units (0: the box texture array, 12-14: the light grid)

    private const string VertexSrc = """
        #version 460 core
        layout(location = 0) in vec4 iA; // page origin (world x, y, z); page layer
        layout(location = 1) in vec4 iB; // quarter's first texel x, z; level; spacing (metres; negative: the page has a dug mask)
        uniform mat4 uViewProj;
        uniform vec3 uCam;
        uniform vec3 uCenter;
        uniform vec3 uTexOrigin;
        uniform vec2 uMorph[16];        // per level: morph start, end (metres)
        uniform sampler2DArray uPos;    // per texel: position from the page origin (x, y, z), rockiness (0..1; water: -1 - its depth)
        uniform sampler2DArray uNrm;    // per texel: normal (x, y, z), colour (r + g 256 + b 65536)
        out vec3 vWorld;
        out vec3 vTex;
        out vec3 vNormal;
        out vec3 vUp;
        out vec4 vColor;
        out vec2 vGrid;       // the vertex's texel in the page (cells: dug mask lookups)
        flat out float vDug;  // the page's dug mask layer, or -1
        out float vSkirt;
        const int Q = 32;
        const int N = Q + 1;

        void Fetch(ivec2 t, int layer, out vec3 p, out vec3 n, out vec4 c)
        {
            vec4 a = texelFetch(uPos, ivec3(t, layer), 0);
            vec4 b = texelFetch(uNrm, ivec3(t, layer), 0);
            p = a.xyz;
            n = b.xyz;
            uint q = uint(b.w);
            c = vec4(float(q & 255u) / 255.0, float((q >> 8) & 255u) / 255.0, float(q >> 16) / 255.0, a.w);
        }

        void main()
        {
            int id = gl_VertexID;
            bool skirt = id >= N * N;
            ivec2 g;
            if (!skirt)
                g = ivec2(id % N, id / N);
            else
            {
                int k = id - N * N;
                int side = k / N;
                int t = k - side * N;
                g = side == 0 ? ivec2(t, 0) : side == 1 ? ivec2(Q, t) : side == 2 ? ivec2(t, Q) : ivec2(0, t);
            }
            ivec2 tex = g + ivec2(iB.xy);
            int layer = int(iA.w);
            vec3 p; vec3 n; vec4 c;
            Fetch(tex, layer, p, n, c);
            // Morph into the next level's grid near the end of this level's range: odd vertices slide onto their even
            // neighbour (as on the flat streamed terrain), so at the range's end the grid is the parent's exactly.
            vec2 mr = uMorph[int(iB.z)];
            float m = clamp((distance(uCam, iA.xyz + p) - mr.x) / (mr.y - mr.x), 0.0, 1.0);
            ivec2 odd = tex & 1;
            if (m > 0.0 && odd.x + odd.y > 0)
            {
                vec3 pb; vec3 nb; vec4 cb;
                if (odd.x + odd.y == 2)
                {
                    vec3 pc, pd; vec3 nc, nd; vec4 cc, cd;
                    Fetch(tex - ivec2(1, 0), layer, pb, nb, cb);
                    Fetch(tex - ivec2(0, 1), layer, pc, nc, cc);
                    Fetch(tex - ivec2(1, 1), layer, pd, nd, cd);
                    p = mix(mix(p, pb, m), mix(pc, pd, m), m);
                    n = mix(mix(n, nb, m), mix(nc, nd, m), m);
                    c = mix(mix(c, cb, m), mix(cc, cd, m), m);
                }
                else
                {
                    // (odd along one axis only: the other two corners of the bilinear blend weigh nothing, so one fetch)
                    Fetch(tex - odd, layer, pb, nb, cb);
                    p = mix(p, pb, m);
                    n = mix(n, nb, m);
                    c = mix(c, cb, m);
                }
            }
            vec3 world = iA.xyz + p;
            vec3 up = normalize(world - uCenter);
            vec3 drop = skirt ? up * (abs(iB.w) * 3.0 + 1.0) : vec3(0.0); // a skirt hangs down from the edge: covers a crack while a neighbour's page is coming
            world -= drop;
            vGrid = vec2(tex);
            vDug = iB.w < 0.0 ? iA.w : -1.0;
            vSkirt = skirt ? 1.0 : 0.0;
            vWorld = world;
            vTex = (iA.xyz - uTexOrigin) + p - drop; // (small numbers for the texture lookups, taken before the 24 km world point rounds: the origin moves in whole texture repeats)
            vNormal = n;
            vUp = up;
            vColor = c;
            gl_Position = uViewProj * vec4(world, 1.0);
        }
        """;

    private static readonly string FragmentSrc = "#version 460 core\n" + Lighting.Glsl + """

        in vec3 vWorld;
        in vec3 vTex;
        in vec3 vNormal;
        in vec3 vUp;
        in vec4 vColor;
        #ifdef DUG_FACES
        in float vLoose; // dug ground: 1 on a fill or an ore face, which takes no rock layers (PlanetRendererDug, PlanetEdits.LooseShade)
        in float vSky;   // dug ground: the share of the sky that reaches it (PlanetEdits.SkyAt; mines are dark, brief K2)
        #endif
        uniform sampler2DArray uTex;
        #ifdef DUG_MASK
        in vec2 vGrid;
        flat in float vDug;
        in float vSkirt;
        uniform sampler2DArray uDug;  // level-0 pages over dug ground: their cells (and a ring of the next pages'), 1 = dug
        #endif
        uniform float uGroundLayer;
        uniform float uRockLayer;
        uniform mat3 uToLocal; // world -> the camera's local frame (y = up there)
        uniform vec3 uCenter;   // the planetoid's middle (also the vertex stage's)
        uniform float uDip;    // sin of how far the limb is below level (the sky's horizon drops to it: SkyRenderer)
        uniform float uWaterTime; // seconds (wrapped): the waves' motion
        uniform vec4 uStrata[6];  // the rock's strata shades (TerrainSurface.Strata; rgb)
        uniform vec4 uStrataP;    // band (m), tilt (m), wobble (m), mix
        uniform vec4 uStrataM;    // the shades' mean (rgb), how many shades (0: no strata)
        uniform float uStrataR;   // the radius heights are measured from
        uniform float uDugWalls;  // 1: dug ground (PlanetRendererDug), whose walls show their bedding
        out vec4 FragColor;

        // Rock strata per pixel (TerrainData.StrataRock, StrataBand and StrataWarp work the same out on the CPU for the
        // dug tops and the map picture: keep them alike). Per pixel, so a sheer wall a few vertices tall still shows its
        // layers; a band under a pixel or two wide fades to the shades' mean, so far cliffs don't shimmer.
        vec3 StrataBand(int i, int n)
        {
            uint h = uint(i) * 2654435761u ^ 0x5bd1e995u;
            h ^= h >> 15;
            h *= 0x2c1b3c6du;
            h ^= h >> 12;
            return uStrata[int(h % uint(n))].rgb * (0.92 + 0.16 * float((h >> 8) & 255u) / 255.0);
        }

        vec3 StrataRock(vec3 base, float u)
        {
            int n = int(uStrataM.w);
            float fi = floor(u);
            int i = int(fi);
            vec3 c = mix(StrataBand(i, n), StrataBand(i + 1, n), smoothstep(0.8, 1.0, u - fi));
            c = mix(c, uStrataM.rgb, smoothstep(0.3, 0.7, fwidth(u)));
            const vec3 L = vec3(0.299, 0.587, 0.114);
            c *= dot(base, L) / max(dot(uStrataM.rgb, L), 0.02);
            return mix(base, c, uStrataP.w);
        }

        float StrataU(vec3 rel)
        {
            float h = length(rel) - uStrataR;
            float warp = uStrataP.y * sin(rel.x / 1300.0 + 1.7 * sin(rel.z / 1700.0)) * cos(rel.z / 1100.0 + 1.3 * sin(rel.y / 1500.0))
                       + uStrataP.z * sin(rel.x / 37.0 + rel.z / 53.0) * cos(rel.y / 41.0 - rel.z / 29.0);
            float u = (h + warp) / uStrataP.x;
            return u + 0.4 * sin(u * 0.9 + 1.3 * sin(u * 0.37)); // (bands thick and thin: still rising with the height)
        }

        vec3 Amb(float y)
        {
            float skyLum = max(dot(uFog, vec3(0.3333)), 0.05);
            vec3 sky = mix(uAmbSky, uFog / skyLum * dot(uAmbSky, vec3(0.3333)), uSkyTint);
            return mix(uAmbGround, sky, y * 0.5 + 0.5);
        }

        // SkyGradient with "up" the camera's: dl is the direction in the local frame, dw the same in the world.
        vec3 GradientLocal(vec3 dl, vec3 dw)
        {
            float y = (dl.y + uDip) / (1.0 + uDip);
            vec3 c = y >= 0.0 ? mix(uSkyHorizon, uSkyZenith, sqrt(min(y, 1.0)))
                              : mix(uSkyHorizon, uSkyGround, smoothstep(0.0, 0.3, -y));
            float s = max(dot(dw, uSkyHazeDir), 0.0);
            float lit = uLitFog.w > 0.5 ? 1.0 : 0.0; // (lit fog: Lighting.FogGradient's light on the gradient and the sun's glow)
            float h = uSkyHaze.w * mix(1.0, uLitFog.y, lit) * pow(s, 6.0) * (1.0 - 0.6 * min(abs(y), 1.0));
            return mix(c, uSkyHaze.rgb, clamp(h, 0.0, 1.0)) * mix(1.0, uLitFog.x, lit);
        }

        float Tri(vec3 p, vec3 w, float layer)
        {
            // (a plane with no weight left costs no lookup: most of the ground leans on one or two)
            float s = 0.0;
            if (w.x > 0.0)
                s += texture(uTex, vec3(p.zy, layer)).r * w.x;
            if (w.y > 0.0)
                s += texture(uTex, vec3(p.xz, layer)).r * w.y;
            if (w.z > 0.0)
                s += texture(uTex, vec3(p.xy, layer)).r * w.z;
            return s;
        }

        // The seas' water (Planetoid.Sea: its flat top is ground, marked by the page's fourth channel): a few sine waves
        // tilt its normal, the sky's gradient reflects off it by Fresnel, the sun glints on it and foam rings the shore.
        // The waves are worked out in vTex (the world less an origin that moves in whole 64 m steps) with wave numbers
        // that are whole cycles per 64 m along each axis, so they never jump when the origin moves. Their gradients are
        // taken into the plane under "up", so they read on a curved sea with no seams. Deep-water speeds (w = sqrt(g k)).
        const int Waves = 8;
        const vec4 Wave[Waves] = vec4[Waves]( // xyz: cycles per 64 m along x, y, z; w: slope
            vec4(2.0, 1.0, -1.0, 0.030), vec4(-1.0, 1.0, 3.0, 0.035), vec4(4.0, -2.0, 3.0, 0.040), vec4(-3.0, 5.0, -2.0, 0.040),
            vec4(7.0, 2.0, -6.0, 0.035), vec4(-5.0, -8.0, 6.0, 0.035), vec4(12.0, -7.0, 9.0, 0.030), vec4(-9.0, 13.0, 11.0, 0.025));

        void WavesAt(vec3 p, float dist, inout vec3 g, inout float hgt, float weight)
        {
            const float TwoPiOver64 = 6.28318530 / 64.0;
            for (int i = 0; i < Waves; i++)
            {
                vec3 k = Wave[i].xyz * TwoPiOver64;
                float kl = length(k);
                float ph = dot(p, k) - sqrt(9.81 * kl) * 0.7 * uWaterTime;
                float fade = clamp(60.0 / (kl * max(dist, 1.0)), 0.0, 1.0); // (a wave a few pixels across fades: no shimmer far off)
                float s = Wave[i].w * fade * weight;
                g += k / kl * s * cos(ph);
                hgt += s / kl * sin(ph);
            }
        }

        // Rivers (Planetoid rivers: sloped water, its top ground like a sea's): the water runs down its own slope, read
        // from the ground's normal (a sea's is flat, so it stays still). The waves are carried along the flow in two
        // phases half a cycle apart and crossfaded, so they move without stretching; rapids froth in streaks and falls
        // are white water. Only where the water is a little deep: a shore's tilted triangles don't flow.
        vec3 WaterAt(vec3 up, vec3 gn, float depth, float dist, vec3 vd)
        {
            vec3 sl = gn - up * dot(gn, up);
            float steep = length(sl);
            float flowing = smoothstep(0.0004, 0.0015, steep) * smoothstep(0.25, 0.9, depth);
            vec3 g = vec3(0.0);
            float hgt = 0.0;
            vec3 flow = vec3(0.0);
            float speed = 0.0;
            if (flowing > 0.0)
            {
                flow = sl / steep;
                speed = min(0.6 + 22.0 * sqrt(steep), 7.0) * flowing;
                const float Cycle = 1.7;
                float p0 = fract(uWaterTime / Cycle), p1 = fract(p0 + 0.5);
                float w0 = 1.0 - abs(2.0 * p0 - 1.0);
                WavesAt(vTex - flow * speed * Cycle * (p0 - 0.5), dist, g, hgt, w0 * 1.4);
                WavesAt(vTex - flow * speed * Cycle * (p1 - 0.5), dist, g, hgt, (1.0 - w0) * 1.4);
            }
            else
                WavesAt(vTex, dist, g, hgt, 1.0);
            // The surface's own tilt on falls and steep rapids (a still sea's "up": its shore triangles tilt, it doesn't).
            vec3 base = normalize(mix(up, gn, smoothstep(0.05, 0.3, steep)));
            vec3 n = normalize(base - (g - base * dot(g, base)));
            float facing = max(dot(n, -vd), 0.0);
            float fres = 0.04 + 0.96 * pow(1.0 - facing, 5.0);
            vec3 r = reflect(vd, n);
            r -= up * (2.0 * min(dot(r, up), 0.0)); // (a ray tilted under the horizon by a wave: the sky still, not the ground)
            vec3 sky = GradientLocal(uToLocal * r, r);
            // The body: the sea's colour by depth (the page's), lighter in the shallows where the bed shows through.
            vec3 body = vColor.rgb * (1.15 + 0.7 * (1.0 - smoothstep(0.0, 3.0, depth)));
            vec3 lit = ApplyLightAt(body, up, 0.0, vWorld);
            lit += body * gLitAmb * (Amb(1.0) - Amb(dot(up, uUp)));
            vec3 col = mix(lit, sky, fres);
            float sunUp = smoothstep(-0.02, 0.08, dot(uSunDir, up));
            col += uSunColor * (pow(max(dot(r, uSunDir), 0.0), 400.0) * 4.0 + pow(max(dot(r, uSunDir), 0.0), 40.0) * 0.08) * sunUp;
            // White water: streaks along the flow on rapids (a fast, steep run), all white down a fall.
            float rough = smoothstep(0.03, 0.16, steep) * smoothstep(0.15, 0.6, depth); // (not a shore triangle up a wall: its depth fades out)
            if (rough > 0.0)
            {
                vec3 side = cross(up, flow);
                float along = dot(vTex, flow) - uWaterTime * speed * 1.3;
                float streak = 0.5 + 0.5 * sin(dot(vTex, side) * 1.7 + sin(along * 0.35) * 2.0) * sin(along * 0.9 + dot(vTex, side) * 0.4);
                float froth = clamp(rough * (0.45 + 0.75 * streak + hgt * 4.0) + smoothstep(0.25, 0.6, steep), 0.0, 0.95);
                vec3 white = ApplyLightAt(vec3(0.86, 0.89, 0.88), n, 0.0, vWorld);
                col = mix(col, white, froth);
            }
            // Foam: a band at the water's edge that breathes in and out with the swell, thinning into the shallows.
            float shore = 1.0 - smoothstep(0.0, 1.4, depth);
            if (shore > 0.0)
            {
                float lap = 0.5 + 0.5 * sin(depth * 5.0 - uWaterTime * 1.3 + hgt * 6.0);
                float foam = shore * shore * smoothstep(0.25, 0.85, lap + shore * 0.45);
                vec3 white = ApplyLightAt(vec3(0.82, 0.85, 0.84), up, 0.0, vWorld);
                col = mix(col, white, clamp(foam, 0.0, 0.9));
            }
            return col;
        }

        void main()
        {
            // The plain program has no discard at all, so the GPU tests and writes depth before shading; quarters over dug
            // ground are drawn apart with this one (PlanetRenderer.AddQuarter).
            #ifdef DUG_MASK
            if (vDug >= 0.0)
            {
                // Dug cells are drawn as blocks (PlanetRendererDug.cs): the surface leaves them out (texel = cell + 1).
                int layer = int(vDug);
                if (vSkirt <= 0.0)
                {
                    ivec2 cell = ivec2(floor(vGrid)) + 1;
                    if (all(greaterThanEqual(cell, ivec2(0))) && all(lessThan(cell, ivec2(66))) && texelFetch(uDug, ivec3(cell, layer), 0).r > 0.5)
                        discard;
                }
                else
                {
                    // A skirt hangs under a cell edge: where a cell either side is dug it would show as a curtain in the hole.
                    ivec2 a = clamp(ivec2(floor(vGrid + vec2(0.5))) + 1, ivec2(0), ivec2(65));
                    ivec2 b = clamp(ivec2(floor(vGrid - vec2(0.5))) + 1, ivec2(0), ivec2(65));
                    if (texelFetch(uDug, ivec3(a, layer), 0).r + texelFetch(uDug, ivec3(b, layer), 0).r
                        + texelFetch(uDug, ivec3(a.x, b.y, layer), 0).r + texelFetch(uDug, ivec3(b.x, a.y, layer), 0).r > 0.5)
                        discard;
                }
            }
            #endif
            vec3 n = normalize(vNormal);
            vec3 up = normalize(vUp);
            vec3 w = max(abs(n) - vec3(0.04), vec3(0.0)); // (a sliver of a plane adds nothing to see: it goes to zero smoothly, so no line shows)
            w /= (w.x + w.y + w.z);
            // Water (the fourth channel under -1 at its vertices, rockiness 0..1 on land): along a shore triangle it runs
            // from one to the other, so the edge is drawn where it crosses half way, blended over a little band.
            // On a steep triangle (a lake's or a gorge pool's shore against a wall) the edge keeps to the water's own vertex, so
            // the water doesn't climb half way up the wall; a fall's triangles are water at every corner and stay whole.
            // (the triangle's own slope, from the position's screen derivatives: the vertex normals at a water corner are flat)
            vec3 fn = cross(dFdx(vTex), dFdy(vTex));
            float fl = length(fn);
            float wall = fl > 1e-12 && vColor.a < -0.2 ? smoothstep(0.06, 0.2, 1.0 - abs(dot(fn / fl, up))) : 0.0;
            float wet = smoothstep(mix(0.45, 0.97, wall), mix(0.65, 1.02, wall), -vColor.a);
            vec3 lit = vec3(0.0);
            vec3 base = vColor.rgb;
            #ifdef DUG_FACES
            float loose = clamp(vLoose, 0.0, 1.0);
            #else
            float loose = 0.0;
            #endif
            float ra = clamp(vColor.a, 0.0, 1.0);
            if (uStrataM.w > 0.5)
            {
                // (in uniform control flow: fwidth needs the neighbouring pixels' values)
                vec3 strata = StrataRock(base, StrataU(vWorld - uCenter));
                base = mix(base, strata, ra * (1.0 - loose));
            }
            if (uDugWalls > 0.5)
            {
                // A dug wall in the world's own ground shows its bedding: thin layers by height, laid along the wall's own plane
                // (by height over the middle, so they line up with the strata and never move with the texture origin), faded
                // out where they would be under a pixel apart and on floors. Fills and ore faces keep their grain.
                vec3 rel = vWorld - uCenter;
                float hb = length(rel) * 2.3 + 0.9 * sin(rel.x / 5.3 + rel.z / 7.1) + 0.6 * sin(rel.y / 4.1 - rel.x / 6.7);
                float lam = sin(hb) * sin(hb * 0.43 + 1.7) * 0.6 + sin(hb * 3.1 + 0.4) * 0.4;
                float steep = 1.0 - abs(dot(n, up));
                float show = smoothstep(0.35, 0.75, steep) * (1.0 - smoothstep(0.6, 1.6, fwidth(hb))) * ra * (1.0 - loose);
                base *= 1.0 + 0.16 * lam * show;
            }
            #ifdef DUG_FACES
            gUnderSky = vSky; // (sky and sun fall to the floor where little sky reaches: Lighting.cs; the water's too)
            #endif
            if (wet < 1.0)
            {
                float ground = Tri(vTex * 0.5, w, uGroundLayer);
                float rock = ra > 0.01 ? Tri(vTex * 0.13 + 0.37, w, uRockLayer) : 0.0;
                vec3 col = base * mix(ground, rock, ra) * 1.25;
                lit = ApplyLightAt(col, n, 0.0, vWorld);
                // ApplyLightAt's ambient leans on uUp (the camera's up in a star system, world +Y otherwise: LightSetup.Up); here the
                // sky is above this point's own "up", so swap the one for the other, scaled as ApplyLightAt scaled its own (gLitAmb).
                lit += col * gLitAmb * (Amb(dot(n, up)) - Amb(dot(n, uUp)));
            }
            if (wet > 0.0)
            {
                vec3 v = vWorld - uCam;
                float dist = length(v);
                vec3 wl = WaterAt(up, n, max(-vColor.a - 1.0, 0.0), dist, v / max(dist, 1e-4));
                #ifdef DUG_FACES
                wl *= mix(UNDER_FLOOR, 1.0, clamp(vSky, 0.0, 1.0)); // (a flooded mine: no sky in its reflection, no sun glint)
                #endif
                lit = wet < 1.0 ? mix(lit, wl, wet) : wl;
            }
            if (uFogRange.y > uFogRange.x)
            {
                vec3 v = vWorld - uCam;
                float dist = length(v);
                vec3 d = v / max(dist, 1e-4);
                vec3 unfogged = lit; // (under ground the air holds no sky light: the haze fades with the sky's share, lighting brief L2)
                float f = clamp((dist - uFogRange.x) / (uFogRange.y - uFogRange.x), 0.0, 1.0) * uFogMax * FogHeight(d, dist);
                if (uSkyFog > 0.5 && AerialApply(lit, v, dist)) // (the haze volume: AerialFog.cs)
                    f = 0.0;
                if (f > 0.0) // (the near ground: no fog, so no sky gradient to work out)
                {
                    vec3 fogCol = uSkyFog > 0.5 ? GradientLocal(uToLocal * d, d) : uFog;
                    lit = mix(lit, fogCol, f);
                }
                if (gUnderSky >= 0.0)
                    lit = mix(unfogged, lit, clamp(gUnderSky, 0.0, 1.0));
            }
            FragColor = vec4(lit, 1.0);
        }
        """;

    // ---- What's drawn from ------------------------------------------------------------------------------------------

    private sealed class Source(Planetoid p, int gen, ResourceField? ore)
    {
        public readonly Planetoid Planet = p;
        public readonly int Gen = gen;
        public readonly ResourceField? Ore = ore; // the world's deposits: their ground colours (ResourceSphere.cs TintGround)
        public readonly FarDug Far = new(); // dug ground for the coarse pages (PlanetRendererFar.cs)
    }

    private Source? _src;

    private int _gen;
    private int _levels;
    private readonly float[] _range = new float[MaxLevels];
    private readonly Vector2[] _morph = new Vector2[MaxLevels];
    private double _cell;

    // ---- Pages ------------------------------------------------------------------------------------------------------

    private readonly Dictionary<long, int> _pageOf = new(MaxPages * 2);
    private readonly long[] _pageKey = new long[MaxPages];
    private readonly int[] _pageUsed = new int[MaxPages];
    private readonly int[] _pageDrawn = new int[MaxPages]; // the frame a level-0 page's quarters were last picked (its dug blocks draw then)
    private readonly Vector3[] _pageOrigin = new Vector3[MaxPages];
    private readonly Vector3[] _pageMin = new Vector3[MaxPages * 5], _pageMax = new Vector3[MaxPages * 5]; // the page, then its four quarters
    private readonly float[] _pageTop = new float[MaxPages * 5]; // the same five: the farthest vertex from the centre
    private int _pagesHeld;
    private readonly HashSet<long> _pending = new(MaxPending * 2);

    private readonly record struct Request(Source Src, long Key, int Face, int Level, int Nx, int Nz);

    private sealed class Result
    {
        public int Gen;
        public long Key;
        public int FarSerial; // the far dug tops' serial when it was made (PlanetRendererFar.cs)
        public readonly float[] Pos = new float[PageVerts * PageVerts * 4];
        public readonly float[] Nrm = new float[PageVerts * PageVerts * 4];
        public Vector3 Origin;
        public readonly Vector3[] Min = new Vector3[5], Max = new Vector3[5];
        public readonly float[] Top = new float[5];
    }

    private readonly ConcurrentQueue<Request> _requests = new();
    private readonly ConcurrentQueue<Result> _results = new();
    private readonly ConcurrentQueue<Result> _free = new();
    private readonly SemaphoreSlim _wake = new(0);
    private Thread? _worker;
    private volatile bool _stop;

    // The worker's own scratch (only it touches it; Reset's own pages use another).
    private double[] _wp = new double[Apron * Apron * 3];
    private double[] _wh = new double[Apron * Apron];

    // ---- Per frame ----------------------------------------------------------------------------------------------------

    private readonly float[] _inst = new float[MaxInstances * FloatsPerInstance];
    private int _instances;
    private int _frame;
    private Vector3 _cam, _camUp;
    private double _lowest;  // from the centre: the ball that stands in for the ground (BelowHorizon)
    private double _horizon; // the angle from under the camera to that ball's horizon (-1: inside it)
    private Vector4[] _planes = new Vector4[6];
    private int _made;

    /// <summary>Triangles in one instance: the 32 x 32 grid and its four skirts (their outer faces: a crack is seen from its low side, and that's the side the far edge's skirt shows).</summary>
    public const int TrianglesPerInstance = Quarter * Quarter * 2 + 4 * Quarter * 2;

    /// <summary>Instances (quarter-nodes) drawn last frame, pages held, pages made since the planetoid was set, triangles.</summary>
    public (int Instances, int Pages, int Made, int Triangles) Stats => (_instances, _pagesHeld, _made, _instances * TrianglesPerInstance);

    /// <summary>The last drawn frame's ground (the F9 recording's "planet" line): quarters drawn, those with the masked program, pages held, triangles.</summary>
    public static (int Instances, int Masked, int Pages, int Triangles) LastDrawn;

    /// <summary>Has the worker nothing left to do (the self-test waits on it)?</summary>
    public bool Settled => _requests.IsEmpty && _results.IsEmpty && _pending.Count == 0;

    /// <summary>The instances picked last <see cref="Update"/>: (origin x, y, z, page, texel x, z, level, spacing) each (the self-test).</summary>
    public ReadOnlySpan<float> Instances => _inst.AsSpan(0, _instances * FloatsPerInstance);

    /// <summary>The level count and level 0's range.</summary>
    public (int Levels, float Range0) Layout => (_levels, _range[0]);

    // ---- GL -----------------------------------------------------------------------------------------------------------

    private readonly bool _headless;
    private bool _glReady;

    /// <summary>The ground's program: without the dug mask's discard the GPU can test depth before shading, so that's the one used until a dug page is in view.</summary>
    private struct Ground
    {
        public GlProgram Program;
        public int ViewProj, Cam, Center, TexOrigin, Morph, Pos, Nrm, Tex, GroundLayer, Rock, Fog, FogRange, ToLocal, Dip, Dug, WaterTime, Strata, StrataP, StrataM, StrataR;
    }

    private Ground _plain, _masked;
    private int _plainCount, _maskCount; // this frame's instances: the plain ones first, then those drawn with the masked program
    private GlVertexArray _vao;
    private GlBuffer _ibo, _instVbo;
    private uint _posTex, _nrmTex;
    private int _indexCount;

    /// <param name="headless">No GL at all: the selection and the pages only (the self-test).</param>
    public PlanetRenderer(bool headless = false) => _headless = headless;

    /// <summary>The planetoid being drawn (null: none).</summary>
    public Planetoid? Planet => _src?.Planet;

    /// <summary>The deposits whose ground colours the pages show (null: none).</summary>
    public ResourceField? Ore => _src?.Ore;

    /// <summary>Starts drawing <paramref name="p"/> (or nothing): every page is dropped, the worker's old work thrown away.</summary>
    public void Reset(Planetoid? p, ResourceField? ore = null)
    {
        _gen++;
        LastDrawn = default;
        _pageOf.Clear();
        _pending.Clear();
        _pagesHeld = 0;
        _made = 0;
        _instances = 0;
        while (_requests.TryDequeue(out _))
        {
        }
        while (_results.TryDequeue(out var r))
            _free.Enqueue(r);
        for (var k = 0; k < MaxPages; k++)
        {
            _pageKey[k] = -1;
            _pageUsed[k] = int.MinValue;
            _pageDugStamp[k] = -1;
            _pageDug[k] = false;
        }
        ResetDug();
        ResetFar();
        ResetFlood();
        ResetCavity();
        _src = p == null ? null : new Source(p, _gen, ore);
        if (_src == null)
            return;
        _levels = Math.Min(p!.Levels, MaxLevels);
        _cell = p.Cell;
        for (var l = 0; l < _levels; l++)
        {
            var width = (float)((PageCells << l) * _cell);
            // At least a level's own diagonal past the level before: whatever is drawn at l - 1 ends inside this range.
            _range[l] = l == 0 ? RangeScale * width : MathF.Max(FarRangeScale * width, _range[l - 1] + 1.5f * width * 0.5f);
            // A vertex stays on its own grid out past the finer level's nodes, which reach about a node's diagonal beyond
            // that level's range (they meet this level there, and turn into it there), so the morph runs in what's left.
            var finer = l == 0 ? 0f : _range[l - 1] + width * 0.5f * 1.414f;
            _morph[l] = l == 0 ? new Vector2(_range[l] * 0.6f, _range[l] * 0.9f)
                : new Vector2(MathF.Max(_range[l - 1] * 1.02f, MathF.Min(finer, _range[l] * 0.8f)), _range[l] * 0.95f);
        }
        // The top two levels now, on this thread (30 pages): there's always ground, from the first frame. They also sample
        // the whole world (Planetoid.MinHeight is the features' limit, which no ground reaches: 1.6 km too low on the Dev map).
        _lowest = double.MaxValue;
        var wp = new double[Apron * Apron * 3];
        var wh = new double[Apron * Apron];
        for (var l = _levels - 1; l >= Math.Max(_levels - 2, 0); l--)
        {
            var per = 1 << (_levels - 1 - l);
            for (var f = 0; f < 6; f++)
            for (var nz = 0; nz < per; nz++)
            for (var nx = 0; nx < per; nx++)
            {
                var req = new Request(_src, KeyOf(f, l, nx, nz), f, l, nx, nz);
                var res = _free.TryDequeue(out var d) ? d : new Result();
                MakePage(req, res, wp, wh);
                foreach (var h in wh)
                    _lowest = Math.Min(_lowest, h);
                _pending.Add(req.Key);
                _results.Enqueue(res);
            }
        }
        _lowest = Math.Max(p.Radius + _lowest - LowestSpare, p.Radius + p.MinHeight);
        if (_worker == null)
        {
            _worker = new Thread(Work) { IsBackground = true, Name = "Planet pages", Priority = ThreadPriority.BelowNormal };
            _worker.Start();
        }
    }

    private void Work()
    {
        while (!_stop)
        {
            _wake.Wait();
            while (_requests.TryDequeue(out var r))
            {
                if (r.Src.Gen != Volatile.Read(ref _gen))
                    continue;
                var res = _free.TryDequeue(out var d) ? d : new Result();
                MakePage(r, res, _wp, _wh);
                _results.Enqueue(res);
            }
        }
    }

    private static long KeyOf(int face, int level, int nx, int nz) => ((long)face << 56) | ((long)level << 48) | ((long)nz << 24) | (uint)nx;

    /// <summary>A node's page: positions from the planetoid's own features at the level's spacing, then normals and colours.</summary>
    private static void MakePage(Request r, Result dst, double[] wp, double[] wh)
    {
        var pl = r.Src.Planet;
        var s = 1 << r.Level;
        int i0 = r.Nx * PageCells * s, j0 = r.Nz * PageCells * s;
        dst.FarSerial = Volatile.Read(ref r.Src.Far.Serial); // (before the tops are read: PlanetRendererFar.cs)
        for (var jj = 0; jj < Apron; jj++)
        for (var ii = 0; ii < Apron; ii++)
        {
            pl.DirOf(r.Face, i0 + (ii - 1) * s, j0 + (jj - 1) * s, out var x, out var y, out var z);
            var k = jj * Apron + ii;
            wh[k] = pl.HeightAt(x, y, z);
            wp[k * 3] = x;
            wp[k * 3 + 1] = y;
            wp[k * 3 + 2] = z;
        }
        // A coarse page over dug ground takes the dug tops' heights (the near pages cut it out and draw its blocks).
        var dugShare = FarHeights(r, wh, i0, j0, s);
        for (var k = 0; k < Apron * Apron; k++)
        {
            var rad = pl.Radius + wh[k];
            wp[k * 3] *= rad;
            wp[k * 3 + 1] *= rad;
            wp[k * 3 + 2] *= rad;
        }
        pl.DirOf(r.Face, i0 + Quarter * s, j0 + Quarter * s, out var ox, out var oy, out var oz);
        double orx = ox * pl.Radius, ory = oy * pl.Radius, orz = oz * pl.Radius; // the origin, from the centre
        dst.Gen = r.Src.Gen;
        dst.Key = r.Key;
        dst.Origin = new Vector3((float)(pl.Cx + orx), (float)(pl.Cy + ory), (float)(pl.Cz + orz));
        for (var q = 0; q < 5; q++)
        {
            dst.Min[q] = new Vector3(float.MaxValue);
            dst.Max[q] = new Vector3(float.MinValue);
            dst.Top[q] = 0;
        }
        var surf = pl.Surface;
        var cellSize = (float)(pl.Cell * s);
        var o = 0;
        for (var j = 0; j < PageVerts; j++)
        for (var i = 0; i < PageVerts; i++)
        {
            var k = (j + 1) * Apron + i + 1;
            double px = wp[k * 3], py = wp[k * 3 + 1], pz = wp[k * 3 + 2];
            // Normal: across the grid's j and i directions (v x u is "out", the faces' handedness).
            var du = new Vector3((float)(wp[(k + 1) * 3] - wp[(k - 1) * 3]), (float)(wp[(k + 1) * 3 + 1] - wp[(k - 1) * 3 + 1]), (float)(wp[(k + 1) * 3 + 2] - wp[(k - 1) * 3 + 2]));
            var dv = new Vector3((float)(wp[(k + Apron) * 3] - wp[(k - Apron) * 3]), (float)(wp[(k + Apron) * 3 + 1] - wp[(k - Apron) * 3 + 1]), (float)(wp[(k + Apron) * 3 + 2] - wp[(k - Apron) * 3 + 2]));
            var n = Vector3.Normalize(Vector3.Cross(dv, du));
            var len = Math.Sqrt(px * px + py * py + pz * pz);
            var up = new Vector3((float)(px / len), (float)(py / len), (float)(pz / len));
            var c = Math.Clamp(Vector3.Dot(n, up), -1f, 1f);
            var h = (float)wh[k];
            var local = new Vector3(MathF.Sqrt(MathF.Max(0, 1 - c * c)), c, 0);
            var slope = MathF.Acos(c) * (180f / MathF.PI);
            var rule = slope >= surf.RockSlope ? TerrainMaterial.Rock
                : slope >= surf.DirtSlope ? TerrainMaterial.Dirt
                : surf.SandBelow is { } sb && h <= sb ? TerrainMaterial.Sand
                : TerrainMaterial.Grass;
            var here = pl.Biomes is { } bio ? bio.SurfaceAt(surf, up.X, up.Y, up.Z, pl.Radius, h, slope, pl) : surf; // (the biomes' ground: PlanetBiomes.cs)
            pl.GroundMarks(px / len, py / len, pz / len, h, out var wet, out var scree); // (wet ground and scree: PlanetoidMarks.cs)
            var (col, rock) = TerrainData.ColourOf(here, local, h, (byte)rule, (float)(px + py * 0.5), (float)(pz - py * 0.5), wet, scree, float.PositiveInfinity); // (strata: per pixel, StrataRock)
            if (dugShare != null && dugShare[k] > 0 && rule != TerrainMaterial.Rock && rule != TerrainMaterial.Dirt)
            {
                // Dug or heaped ground is bare earth from afar, as its blocks are near (PlanetRendererFar.cs).
                var (dirt, dirtRock) = TerrainData.ColourOf(here, local, h, (byte)TerrainMaterial.Dirt, (float)(px + py * 0.5), (float)(pz - py * 0.5), wet, scree, float.PositiveInfinity);
                col = Vector3.Lerp(col, dirt, dugShare[k]);
                rock = rock + (dirtRock - rock) * dugShare[k];
            }
            if (r.Src.Ore is { } ore)
                col = ore.TintGround(px, py, pz, col, rock); // (each resource's own earth over its deposits)
            var water = -1f;
            if (pl.HasSeasCached)
                col = pl.SeaTint(up.X, up.Y, up.Z, h, col, out water); // (the seas' water, beaches and dry beds: Planetoid.Sea)
            // Hollows darken with how far they sit below their neighbours (a cheap cavity term): a crevasse reads as a
            // crack going down into shadow, not a strip of lit wall, and gullies and dips get a little depth.
            var cavity = (float)((wh[k - 1] + wh[k + 1] + wh[k - Apron] + wh[k + Apron]) * 0.25 - h) / cellSize;
            if (cavity > 0 && water < 0)
                col *= 1f - MathF.Min(cavity * CavityDark, 0.62f);
            var rel = new Vector3((float)(px - orx), (float)(py - ory), (float)(pz - orz));
            dst.Pos[o] = rel.X;
            dst.Pos[o + 1] = rel.Y;
            dst.Pos[o + 2] = rel.Z;
            dst.Pos[o + 3] = water >= 0 ? -1f - water : Math.Clamp(rock, 0f, 1f); // (water: under -1 by its depth, for the shader's waves and foam)
            dst.Nrm[o] = n.X;
            dst.Nrm[o + 1] = n.Y;
            dst.Nrm[o + 2] = n.Z;
            dst.Nrm[o + 3] = B(col.X) + B(col.Y) * 256f + B(col.Z) * 65536f;
            o += 4;
            var w = dst.Origin + rel;
            var top = (float)len;
            Grow(dst, 0, w, top);
            // A vertex on a quarter's edge belongs to both quarters.
            for (var q = 0; q < 4; q++)
            {
                int qi = (q & 1) * Quarter, qj = (q >> 1) * Quarter;
                if (i >= qi && i <= qi + Quarter && j >= qj && j <= qj + Quarter)
                    Grow(dst, 1 + q, w, top);
            }
        }
        // Skirts hang below the edges.
        var pad = new Vector3((float)(pl.Cell * s * 3 + 1));
        for (var q = 0; q < 5; q++)
        {
            dst.Min[q] -= pad;
            dst.Max[q] += pad;
        }

        static float B(float v) => Math.Clamp(MathF.Round(v * 255f), 0f, 255f);

        static void Grow(Result d, int q, Vector3 w, float top)
        {
            d.Min[q] = Vector3.Min(d.Min[q], w);
            d.Max[q] = Vector3.Max(d.Max[q], w);
            d.Top[q] = MathF.Max(d.Top[q], top);
        }
    }

    // ---- Each frame -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// Takes finished pages (a few per frame onto the GPU), then picks what to draw from <paramref name="cam"/> inside
    /// <paramref name="planes"/> (TerrainRenderer.FrustumPlanes), asking for pages that are missing.
    /// </summary>
    public void Update(Vector3 cam, ReadOnlySpan<Vector4> planes)
    {
        _instances = _plainCount = _maskCount = 0;
        if (_src is not { } src)
            return;
        _frame++;
        _cam = cam;
        var rel = cam - src.Planet.Center;
        _camUp = rel.LengthSquared() > 1e-6f ? Vector3.Normalize(rel) : Vector3.UnitY;
        var dist = rel.Length();
        _horizon = dist > _lowest ? Math.Acos(_lowest / dist) : -1;
        planes.CopyTo(_planes);
        TakeResults(src, UploadsPerFrame);
        UpdateDug(src.Planet);
        UpdateFar(src);
        UpdateFlood(src.Planet); // (water over flooded dug ground: PlanetRendererFlood.cs)
        // Near ground first (the faces here, the quarters in Select): one draw shades in this order, so what the ground
        // nearer the camera hides never gets as far as the fragment shader.
        Span<float> near = stackalloc float[6];
        Span<int> order = stackalloc int[6];
        for (var f = 0; f < 6; f++)
        {
            near[f] = -Vector3.Dot(FaceDir(f), _camUp);
            order[f] = f;
        }
        Nearest(near, order);
        for (var f = 0; f < 6; f++)
            Select(order[f], _levels - 1, 0, 0);
        // The masked quarters were laid from the far end down (AddQuarter): put them straight after the plain ones, nearest
        // first as they were taken, so one buffer holds both draws.
        _plainCount = _instances;
        if (_maskCount > 0)
        {
            // (reversed where they lie, then moved in one copy: the two ranges can overlap near the cap, and Array.Copy moves a
            // whole overlapping range safely, where one instance at a time would overwrite masked ones not yet moved)
            var top = MaxInstances - _maskCount;
            for (int a = top, b = MaxInstances - 1; a < b; a++, b--)
                for (var k = 0; k < FloatsPerInstance; k++)
                    (_inst[a * FloatsPerInstance + k], _inst[b * FloatsPerInstance + k]) = (_inst[b * FloatsPerInstance + k], _inst[a * FloatsPerInstance + k]);
            Array.Copy(_inst, top * FloatsPerInstance, _inst, _plainCount * FloatsPerInstance, _maskCount * FloatsPerInstance);
        }
        _instances = _plainCount + _maskCount;
        AskFarRemakes(src);
        if (_requests.Count > 0 && _wake.CurrentCount == 0) // (one wake is enough: the worker drains the whole queue)
            _wake.Release();
    }

    private bool Select(int face, int level, int nx, int nz)
    {
        var src = _src!;
        var key = KeyOf(face, level, nx, nz);
        var page = _pageOf.TryGetValue(key, out var p) ? p : -1;
        Vector3 min, max;
        float top;
        if (page >= 0)
        {
            min = _pageMin[page * 5];
            max = _pageMax[page * 5];
            top = _pageTop[page * 5];
        }
        else
        {
            Estimate(src.Planet, face, level, nx, nz, out min, out max);
            top = (float)src.Planet.Radius + src.Planet.MaxHeight;
        }
        if (!SphereTouchesBox(_cam, _range[level], min, max))
            return false;
        if (!TerrainRenderer.Visible(_planes, min, max) || BelowHorizon(src.Planet.Center, min, max, top))
            return true; // out of view: nothing, and no page wanted for it
        if (page < 0)
        {
            Ask(src, key, face, level, nx, nz);
            return false;
        }
        _pageUsed[page] = _frame;
        if (level == 0 || !SphereTouchesBox(_cam, _range[level - 1], min, max))
        {
            if (level == 0)
                _pageDrawn[page] = _frame;
            for (var q = 0; q < 4; q++)
                AddQuarter(page, level, q);
            return true;
        }
        Span<float> near = stackalloc float[4];
        Span<int> order = stackalloc int[4];
        for (var q = 0; q < 4; q++)
        {
            var mid = (_pageMin[page * 5 + 1 + q] + _pageMax[page * 5 + 1 + q]) * 0.5f;
            near[q] = Vector3.DistanceSquared(mid, _cam);
            order[q] = q;
        }
        Nearest(near, order);
        for (var k = 0; k < 4; k++)
        {
            var q = order[k];
            if (!Select(face, level - 1, nx * 2 + (q & 1), nz * 2 + (q >> 1)))
                AddQuarter(page, level, q);
        }
        return true;
    }

    /// <summary><paramref name="order"/> by <paramref name="key"/>, smallest first (a handful: an insertion sort; <paramref name="key"/> is left sorted too).</summary>
    private static void Nearest(Span<float> key, Span<int> order)
    {
        for (var i = 1; i < key.Length; i++)
        {
            var (k, o) = (key[i], order[i]);
            var j = i - 1;
            for (; j >= 0 && key[j] > k; j--)
                (key[j + 1], order[j + 1]) = (key[j], order[j]);
            (key[j + 1], order[j + 1]) = (k, o);
        }
    }

    /// <summary>A cube face's middle direction (Planetoid's faces: +X, -X, +Y, -Y, +Z, -Z).</summary>
    private static Vector3 FaceDir(int f) => f switch
    {
        0 => Vector3.UnitX,
        1 => -Vector3.UnitX,
        2 => Vector3.UnitY,
        3 => -Vector3.UnitY,
        4 => Vector3.UnitZ,
        _ => -Vector3.UnitZ,
    };

    /// <summary>A node's bounds before its page is made: nine directions over it at the lowest and highest the ground can be.</summary>
    private static void Estimate(Planetoid pl, int face, int level, int nx, int nz, out Vector3 min, out Vector3 max)
    {
        var size = PageCells << level;
        min = new Vector3(float.MaxValue);
        max = new Vector3(float.MinValue);
        double r0 = pl.Radius + pl.MinHeight, r1 = pl.Radius + pl.MaxHeight;
        for (var b = 0; b <= 2; b++)
        for (var a = 0; a <= 2; a++)
        {
            pl.DirOf(face, (nx + a * 0.5) * size, (nz + b * 0.5) * size, out var x, out var y, out var z);
            var lo = new Vector3((float)(pl.Cx + x * r0), (float)(pl.Cy + y * r0), (float)(pl.Cz + z * r0));
            var hi = new Vector3((float)(pl.Cx + x * r1), (float)(pl.Cy + y * r1), (float)(pl.Cz + z * r1));
            min = Vector3.Min(min, Vector3.Min(lo, hi));
            max = Vector3.Max(max, Vector3.Max(lo, hi));
        }
        // (a face's middle bulges out past its corners and edge midpoints: pad by the sagitta of the node's arc)
        var arc = size * pl.Cell;
        var sag = (float)(arc * arc / (8 * pl.Radius) + pl.Cell * (1 << level) * 3 + 1);
        min -= new Vector3(sag);
        max += new Vector3(sag);
    }

    /// <summary>
    /// Is the box, whose highest point is <paramref name="top"/> from the centre, wholly below the horizon? A smooth ball a
    /// little under the lowest ground found stands in for the ground, so a slope never hides what it shouldn't: a line of
    /// sight touching that ball leaves the camera at <see cref="_horizon"/> round from under it and reaches height
    /// <paramref name="top"/> the same way again past the touch.
    /// </summary>
    private bool BelowHorizon(Vector3 centre, Vector3 min, Vector3 max, float top)
    {
        if (_horizon < 0)
            return false;
        var c = (min + max) * 0.5f - centre;
        var len = c.Length();
        var r = (max - min).Length() * 0.5f;
        if (r >= len)
            return false;
        var past = top > _lowest ? Math.Acos(_lowest / top) : 0;
        var away = Math.Acos(Math.Clamp(Vector3.Dot(c, _camUp) / len, -1f, 1f)) - Math.Asin(r / len);
        return away > _horizon + past + 0.002; // (about 20 m to spare)
    }

    private void AddQuarter(int page, int level, int q)
    {
        if (_instances + _maskCount == MaxInstances)
            return;
        var min = _pageMin[page * 5 + 1 + q];
        var max = _pageMax[page * 5 + 1 + q];
        if (!TerrainRenderer.Visible(_planes, min, max) || BelowHorizon(_src!.Planet.Center, min, max, _pageTop[page * 5 + 1 + q]))
            return;
        var dug = level == 0 && _pageDug[page];
        // A quarter over dug ground needs the masked program's discard; the rest keep early depth testing.
        var masked = dug;
        var o = (masked ? MaxInstances - 1 - _maskCount++ : _instances++) * FloatsPerInstance;
        var origin = _pageOrigin[page];
        _inst[o] = origin.X;
        _inst[o + 1] = origin.Y;
        _inst[o + 2] = origin.Z;
        _inst[o + 3] = page;
        _inst[o + 4] = (q & 1) * Quarter;
        _inst[o + 5] = (q >> 1) * Quarter;
        _inst[o + 6] = level;
        _inst[o + 7] = (float)(_cell * (1 << level)) * (dug ? -1f : 1f); // (negative: its dug mask is on)
    }

    private void Ask(Source src, long key, int face, int level, int nx, int nz)
    {
        if (_pending.Count >= MaxPending || !_pending.Add(key))
            return;
        _requests.Enqueue(new Request(src, key, face, level, nx, nz));
    }

    private static bool SphereTouchesBox(Vector3 c, float r, Vector3 min, Vector3 max)
    {
        var d = Vector3.Max(Vector3.Max(min - c, c - max), Vector3.Zero);
        return d.LengthSquared() <= r * r;
    }

    private void TakeResults(Source src, int most)
    {
        for (var n = 0; n < most && _results.TryDequeue(out var r); n++)
        {
            if (r.Gen != src.Gen)
            {
                _free.Enqueue(r);
                n--;
                continue;
            }
            _pending.Remove(r.Key);
            var layer = FreeLayer();
            if (layer < 0)
            {
                _free.Enqueue(r);
                continue;
            }
            TookFar(r);
            // A page made again over changed dug ground (PlanetRendererFar.cs): the old layer is let go (FreeLayer leaves it
            // alone for two frames, as the GPU may still be drawing it).
            if (_pageOf.TryGetValue(r.Key, out var old) && old != layer)
            {
                _pageKey[old] = -1;
                _pageDug[old] = false;
                _pageDugStamp[old] = -1;
                _pagesHeld--;
            }
            if (_pageKey[layer] >= 0)
                _pageOf.Remove(_pageKey[layer]);
            else
                _pagesHeld++;
            _pageDugStamp[layer] = -1;
            _pageDug[layer] = false;
            _pageKey[layer] = r.Key;
            _pageOf[r.Key] = layer;
            _pageOrigin[layer] = r.Origin;
            for (var q = 0; q < 5; q++)
            {
                _pageMin[layer * 5 + q] = r.Min[q];
                _pageMax[layer * 5 + q] = r.Max[q];
                _pageTop[layer * 5 + q] = r.Top[q];
            }
            _pageUsed[layer] = _frame;
            _made++;
            if (!_headless && _glReady)
            {
                Native.glActiveTexture(GL_TEXTURE0 + PosUnit);
                Native.glBindTexture(GL_TEXTURE_2D_ARRAY, _posTex);
                fixed (float* p = r.Pos)
                    Native.glTexSubImage3D(GL_TEXTURE_2D_ARRAY, 0, 0, 0, layer, PageVerts, PageVerts, 1, GL_RGBA, GL_FLOAT, p);
                Native.glActiveTexture(GL_TEXTURE0 + NrmUnit);
                Native.glBindTexture(GL_TEXTURE_2D_ARRAY, _nrmTex);
                fixed (float* p = r.Nrm)
                    Native.glTexSubImage3D(GL_TEXTURE_2D_ARRAY, 0, 0, 0, layer, PageVerts, PageVerts, 1, GL_RGBA, GL_FLOAT, p);
                Native.glActiveTexture(GL_TEXTURE0);
            }
            _free.Enqueue(r);
        }
    }

    /// <summary>How much a vertex darkens per cell of depth below its four neighbours' mean (a crevasse's floor, a gully).</summary>
    private const float CavityDark = 0.8f;

    private int FreeLayer()
    {
        int best = -1, oldest = int.MaxValue;
        for (var p = 0; p < MaxPages; p++)
        {
            if (_pageKey[p] < 0)
            {
                if (_pageUsed[p] < _frame - 2) // (a page let go when made again may still be read by the GPU)
                    return p;
                continue;
            }
            // (not one drawn in the last two frames: the GPU may still be reading it, and writing it there makes the driver
            // wait for that frame or copy the layer aside)
            if (_pageUsed[p] < oldest && _pageUsed[p] < _frame - 2)
            {
                oldest = _pageUsed[p];
                best = p;
            }
        }
        return best;
    }

    // ---- Drawing ------------------------------------------------------------------------------------------------------

    /// <summary>Picks and draws the ground for <paramref name="gfx"/>'s camera (fog and lights as the box renderer has them).</summary>
    public void Draw(Renderer gfx, ReadOnlySpan<Vector4> planes)
    {
        if (_src is not { } src)
            return;
        if (!_glReady)
            InitGl();
        Update(gfx.CameraPosition, planes);
        LastDrawn = default;
        if (_instances == 0 && _dug.Count == 0)
            return;
        var cam = gfx.CameraPosition;
        var to = new Vector3(MathF.Floor(cam.X / 64f) * 64f, MathF.Floor(cam.Y / 64f) * 64f, MathF.Floor(cam.Z / 64f) * 64f);
        var toLocal = LocalFrame(src.Planet, cam);
        Enable(GlCapability.CullFace); // (slopes facing away: the rest of the frame draws with it off)
        Native.glCullFace(GlFace.Back);
        if (_instances > 0)
        {
            Native.glActiveTexture(GL_TEXTURE0 + PosUnit);
            Native.glBindTexture(GL_TEXTURE_2D_ARRAY, _posTex);
            Native.glActiveTexture(GL_TEXTURE0 + NrmUnit);
            Native.glBindTexture(GL_TEXTURE_2D_ARRAY, _nrmTex);
            Native.glActiveTexture(GL_TEXTURE0 + DugUnit);
            Native.glBindTexture(GL_TEXTURE_2D_ARRAY, _dugTex);
            Native.glActiveTexture(GL_TEXTURE0);
            _vao.Bind();
            Native.glBindBuffer(GL_ARRAY_BUFFER, _instVbo);
            Native.glBufferData(GL_ARRAY_BUFFER, MaxInstances * FloatsPerInstance * sizeof(float), null, GL_DYNAMIC_DRAW); // (orphan: never waits for a frame still drawing from it)
            fixed (float* p = _inst)
                Native.glBufferSubData(GL_ARRAY_BUFFER, 0, (nint)_instances * FloatsPerInstance * sizeof(float), p);
            PerfCounters.Draw(_indexCount * _instances);
            LastDrawn = (_instances, _maskCount, _pagesHeld, _instances * TrianglesPerInstance);
            // Two draws from the one buffer: the plain quarters (no discard: depth is tested and written before shading, so
            // the near ground drawn first hides the far), then those over dug ground with the masked program.
            if (_plainCount > 0)
            {
                Bind(in _plain, gfx, src, cam, to, in toLocal);
                Native.glDrawElementsInstanced(GL_TRIANGLES, _indexCount, GL_UNSIGNED_INT, (void*)0, _plainCount);
            }
            if (_maskCount > 0)
            {
                Bind(in _masked, gfx, src, cam, to, in toLocal);
                Native.glDrawElementsInstancedBaseInstance(GL_TRIANGLES, _indexCount, GL_UNSIGNED_INT, (void*)0, _maskCount, (uint)_plainCount);
            }
        }
        DrawDug(gfx, src.Planet, planes, to, toLocal); // (PlanetEdits.Emit winds every quad to its normal)
        DrawFlood(gfx, src.Planet, planes, to, toLocal); // (water over flooded dug ground, over the blocks it covers)
        Native.glDisable(GlCapability.CullFace);
        DrawCavity(gfx, src.Planet); // a hollow planetoid's cavity (PlanetRendererCavity.cs), after the ground that hides most of it
    }

    /// <summary>Uses <paramref name="g"/> and sends it this frame's uniforms.</summary>
    private void Bind(in Ground g, Renderer gfx, Source src, Vector3 cam, Vector3 to, in Matrix3x3 toLocal)
    {
        g.Program.Use();
        var vp = gfx.ViewProj;
        Native.glUniformMatrix4fv(g.ViewProj, 1, false, &vp.M11);
        Native.glUniform3f(g.Cam, cam.X, cam.Y, cam.Z);
        var c = src.Planet.Center;
        Native.glUniform3f(g.Center, c.X, c.Y, c.Z);
        Native.glUniform3f(g.TexOrigin, to.X, to.Y, to.Z);
        fixed (Vector2* m = _morph)
            Native.glUniform2fv(g.Morph, MaxLevels, (float*)m);
        var l = toLocal;
        Native.glUniformMatrix3fv(g.ToLocal, 1, false, &l.M11);
        Native.glUniform1f(g.Dip, HorizonDip(src.Planet, cam));
        Native.glUniform1i(g.Tex, 0);
        Native.glUniform1i(g.Pos, PosUnit);
        Native.glUniform1i(g.Nrm, NrmUnit);
        Native.glUniform1i(g.Dug, DugUnit);
        Native.glUniform1f(g.GroundLayer, (float)Material.Dirt);
        Native.glUniform1f(g.Rock, (float)Material.Dirt); // (the dirt grain at another scale: the concrete layer's blocks drew a grid of mortar lines over every slope)
        var fog = gfx.FogColor;
        Native.glUniform3f(g.Fog, fog.X, fog.Y, fog.Z);
        Native.glUniform2f(g.FogRange, gfx.FogRange.X, gfx.FogRange.Y);
        Native.glUniform1f(g.WaterTime, (float)(WaterClock.Elapsed.TotalSeconds % 3600.0));
        // The rock's strata (the world's own: each biome's rock brightness comes in with the vertex colour).
        SetStrata(src.Planet, g.Strata, g.StrataP, g.StrataM, g.StrataR);
    }

    /// <summary>Sets the program in use's strata uniforms from the world's surface (none: off). The ground's and the dug ground's.</summary>
    private static void SetStrata(Planetoid planet, int strata, int strataP, int strataM, int strataR)
    {
        var surf = planet.Surface;
        if (surf.Strata is { Length: > 0 } shades)
        {
            var sv = stackalloc float[6 * 4];
            for (var k = 0; k < 6; k++)
            {
                var c6 = shades[Math.Min(k, shades.Length - 1)];
                sv[k * 4] = c6.X;
                sv[k * 4 + 1] = c6.Y;
                sv[k * 4 + 2] = c6.Z;
                sv[k * 4 + 3] = 0;
            }
            Native.glUniform4fv(strata, 6, sv);
            Native.glUniform4f(strataP, (float)surf.StrataBand, (float)surf.StrataTilt, (float)surf.StrataWobble, (float)surf.StrataMix);
            var mean = TerrainData.StrataMean(shades);
            Native.glUniform4f(strataM, mean.X, mean.Y, mean.Z, Math.Min(shades.Length, 6));
            Native.glUniform1f(strataR, (float)planet.Radius);
        }
        else
            Native.glUniform4f(strataM, 0, 0, 0, 0);
    }

    /// <summary>The waves' clock (the seas' motion is only drawn, so wall time serves).</summary>
    private static readonly System.Diagnostics.Stopwatch WaterClock = System.Diagnostics.Stopwatch.StartNew();

    /// <summary>
    /// World -> the local frame at <paramref name="at"/> (y up away from the centre, -z towards the gravity's north), as
    /// the 3 x 3 matrix GLSL reads column by column: its columns are the local axes' world components' rows.
    /// </summary>
    public static Matrix3x3 LocalFrame(Planetoid pl, Vector3 at)
    {
        LocalAxes(pl, at, out var right, out var up, out var south);
        // GLSL mat3 * v: row r of the result is dot(row r, v); column-major upload: element (col, row).
        return new Matrix3x3
        {
            M11 = right.X, M12 = up.X, M13 = south.X,
            M21 = right.Y, M22 = up.Y, M23 = south.Y,
            M31 = right.Z, M32 = up.Z, M33 = south.Z,
        };
    }

    /// <summary>
    /// How far below level the planetoid's limb is from <paramref name="cam"/>, as the sine of the angle (0 at the ground,
    /// about 0.37 from 700 m up a 10 km planetoid): the sky's horizon is drawn there, not at level.
    /// </summary>
    public static float HorizonDip(Planetoid pl, Vector3 cam)
    {
        var d = (cam - pl.Center).Length();
        var r = pl.Radius + pl.Base;
        return d <= r ? 0f : (float)Math.Sqrt(Math.Max(0, 1 - r * r / ((double)d * d)));
    }

    /// <summary>The local axes at a point over the planetoid: right, up (away from the centre) and south (+z).</summary>
    public static void LocalAxes(Planetoid pl, Vector3 at, out Vector3 right, out Vector3 up, out Vector3 south)
    {
        var rel = at - pl.Center;
        up = rel.LengthSquared() > 1e-6f ? Vector3.Normalize(rel) : Vector3.UnitY;
        var axis = World.Map.PointGravity?.Axis ?? -Vector3.UnitZ;
        var north = axis - up * Vector3.Dot(axis, up);
        if (north.LengthSquared() < 1e-8f)
            north = Vector3.Cross(up, Vector3.UnitX);
        north = Vector3.Normalize(north);
        south = -north;
        right = Vector3.Cross(up, south); // x = y cross z
    }

    private void InitGl()
    {
        _plain = MakeGround(FragmentSrc);
        _masked = MakeGround(FragmentSrc.Replace("#version 460 core\n", "#version 460 core\n#define DUG_MASK\n"));

        var idx = new List<uint>(Quarter * Quarter * 6 + 4 * Quarter * 6);
        const uint nv = QuarterVerts;
        for (uint z = 0; z < Quarter; z++)
        for (uint x = 0; x < Quarter; x++)
        {
            uint a = z * nv + x, b = a + 1, c = a + nv, d = c + 1;
            idx.AddRange([a, c, d, a, d, b]); // the collision's split and winding (Planetoid.Gather)
        }
        for (uint side = 0; side < 4; side++)
        for (uint k = 0; k < Quarter; k++)
        {
            uint e0 = Edge(side, k), e1 = Edge(side, k + 1);
            uint s0 = nv * nv + side * nv + k, s1 = s0 + 1;
            // The face away from the grid (sides 0 and 1 run with the grid's u and v, so their edge-first order faces in).
            if (side < 2)
                idx.AddRange([e0, s1, s0, e0, e1, s1]);
            else
                idx.AddRange([e0, s0, s1, e0, s1, e1]);
        }
        _indexCount = idx.Count;
        _vao = GenVertexArray();
        _vao.Bind();
        _ibo = GenBuffer();
        Native.glBindBuffer(GL_ELEMENT_ARRAY_BUFFER, _ibo);
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(idx);
        fixed (uint* p = span)
            Native.glBufferData(GL_ELEMENT_ARRAY_BUFFER, span.Length * sizeof(uint), p, GL_STATIC_DRAW);
        _instVbo = GenBuffer();
        Native.glBindBuffer(GL_ARRAY_BUFFER, _instVbo);
        Native.glBufferData(GL_ARRAY_BUFFER, MaxInstances * FloatsPerInstance * sizeof(float), null, GL_DYNAMIC_DRAW);
        for (uint a = 0; a < 2; a++)
        {
            Native.glVertexAttribPointer(a, 4, GL_FLOAT, false, FloatsPerInstance * sizeof(float), (void*)(a * 4 * sizeof(float)));
            EnableVertexAttribArray(a);
            Native.glVertexAttribDivisor(a, 1);
        }
        _posTex = MakeArray(PosUnit);
        _nrmTex = MakeArray(NrmUnit);
        InitDugGl();
        Native.glActiveTexture(GL_TEXTURE0);
        _glReady = true;
        // The pages made before GL was ready (Reset's own) are uploaded as the frames take them, so nothing is lost.
        Console.WriteLine($"[planet] drawing ready: {MaxPages} pages of {PageVerts} x {PageVerts} ({MaxPages * PageVerts * PageVerts * 32 / (1024 * 1024)} MB), "
                          + $"{_indexCount / 3} triangles an instance, GL error 0x{(uint)GlDebug.Error():X}");

        static uint Edge(uint side, uint k) => side switch
        {
            0 => k,
            1 => k * nv + Quarter,
            2 => Quarter * nv + k,
            _ => k * nv,
        };

        static uint MakeArray(int unit)
        {
            GlTexture tex = default;
            Native.glGenTextures(1, &tex);
            Native.glActiveTexture(GL_TEXTURE0 + (uint)unit);
            Native.glBindTexture(GL_TEXTURE_2D_ARRAY, tex.Id);
            Native.glTexImage3D(GL_TEXTURE_2D_ARRAY, 0, (int)GL_RGBA32F, PageVerts, PageVerts, MaxPages, 0, GL_RGBA, GL_FLOAT, null);
            Native.glTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST);
            Native.glTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_MAG_FILTER, (int)GL_NEAREST);
            Native.glTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
            Native.glTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
            return tex.Id;
        }
    }

    private static Ground MakeGround(string fragment)
    {
        var vs = CreateShader(GlShaderType.Vertex).SetSource(RenderCaps.Glsl(VertexSrc)).Compile();
        var fs = CreateShader(GlShaderType.Fragment).SetSource(RenderCaps.Glsl(fragment)).Compile();
        var program = CreateProgram();
        Native.glAttachShader(program, vs);
        Native.glAttachShader(program, fs);
        Native.glLinkProgram(program);
        GlDebug.Label(GL_PROGRAM, program.Id, "PlanetRenderer");
        int linked;
        Native.glGetProgramiv(program, GL_LINK_STATUS, &linked);
        vs.Dispose();
        fs.Dispose();
        if (linked == 0)
        {
            var log = stackalloc byte[2048];
            int len;
            Native.glGetProgramInfoLog(program, 2048, &len, log);
            throw new InvalidOperationException("planet shader link failed: " + System.Text.Encoding.UTF8.GetString(log, Math.Max(len, 0)));
        }
        var g = new Ground
        {
            Program = program,
            ViewProj = Uniform(program, "uViewProj\0"u8),
            Cam = Uniform(program, "uCam\0"u8),
            Center = Uniform(program, "uCenter\0"u8),
            TexOrigin = Uniform(program, "uTexOrigin\0"u8),
            Morph = Uniform(program, "uMorph\0"u8),
            Pos = Uniform(program, "uPos\0"u8),
            Nrm = Uniform(program, "uNrm\0"u8),
            Tex = Uniform(program, "uTex\0"u8),
            GroundLayer = Uniform(program, "uGroundLayer\0"u8),
            Rock = Uniform(program, "uRockLayer\0"u8),
            Fog = Uniform(program, "uFog\0"u8),
            FogRange = Uniform(program, "uFogRange\0"u8),
            ToLocal = Uniform(program, "uToLocal\0"u8),
            Dip = Uniform(program, "uDip\0"u8),
            Dug = Uniform(program, "uDug\0"u8),
            WaterTime = Uniform(program, "uWaterTime\0"u8),
            Strata = Uniform(program, "uStrata\0"u8),
            StrataP = Uniform(program, "uStrataP\0"u8),
            StrataM = Uniform(program, "uStrataM\0"u8),
            StrataR = Uniform(program, "uStrataR\0"u8),
        };
        Lighting.Upload(program);
        return g;
    }

    private static int Uniform(GlProgram program, ReadOnlySpan<byte> nameZ)
    {
        fixed (byte* p = nameZ)
            return Native.glGetUniformLocation(program, p);
    }
}

/// <summary>A 3 x 3 matrix laid out for <c>glUniformMatrix3fv</c> (nine floats, M11 first).</summary>
public struct Matrix3x3
{
    public float M11, M12, M13, M21, M22, M23, M31, M32, M33;
}
