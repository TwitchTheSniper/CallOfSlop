using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// The clouds' shadow (fog step 2, Sean 2026-12-01: option C of the research page "Why Tangle's fog glows"): a grid of
/// <see cref="ShadeN"/> x <see cref="ShadeN"/> cells, <see cref="ShadeSide"/> m across on the cloud base round the camera, each how much
/// sunlight gets through the layer above it (the same density as the volume clouds draw, marched towards the sun). A compute pass
/// writes it every frame before the world is drawn (the clouds drift), into a storage buffer every scene shader reads
/// (<c>Lighting.Glsl</c>'s <c>CloudSun</c>, inside <c>SunShadow</c>): the ground, the plants, the props and the volume fog all lie in the
/// moving shade of the cloud overhead. Past the grid the sky's average cover stands in. Off (the grid's flag 0) without volume
/// clouds: Sky quality below High, no planetoid, a flat map; --no-cloud-shadow. Looks only; nothing on the wire.
/// </summary>
public static unsafe partial class CloudVolume
{
    /// <summary>The grid's cells a side (Lighting.Glsl's CloudSun has it as a constant too).</summary>
    public const int ShadeN = 128;

    /// <summary>How far the grid reaches, a side (m), and how far the camera may move from its middle before it is laid again.</summary>
    public const float ShadeSide = 24000f, ShadeMove = 2000f;

    /// <summary>The storage block's binding (only GlCompute's --gl-bench check uses 0 too, before any world; the frame binds it again).</summary>
    public const uint ShadeBinding = 0;

    /// <summary>The share of the sun kept in a cloud's shadow (what the cloud scatters on, and the grid's coarse edges).</summary>
    public const float ShadeFloor = 0.3f;

    /// <summary>Samples along each cell's ray to the sun through the layer.</summary>
    public const int ShadeSteps = 10;

    public const int HeadFloats = 32; // (8 vec4s before the cells: the clouds' 5, the haze volume's 3)

    /// <summary>--no-cloud-shadow: the volume clouds cast no shadow (a before picture, a cost check).</summary>
    public static bool ShadeForcedOff;

    /// <summary>True when this frame's grid was made (F9, checks).</summary>
    public static bool ShadeLive { get; private set; }

    private static GlCompute? _shadeCs;
    private static bool _shadeBroken;
    private static uint _shadeBuf;
    private static Vector3 _shadeUp, _shadeR, _shadeS;
    private static Planetoid? _shadePlanet;
    private static int _sSun, _sAxR, _sAxS, _sAxU, _sGrid, _sPlanet, _sLayer, _sLayer2, _sScale, _sPix, _sSpin, _sShift, _sCellN, _sCellA, _sCellB;
    private static readonly float[] ShadeHead = new float[HeadFloats];

    private static readonly string ShadeCs = "#version 460 core\nlayout(local_size_x = 8, local_size_y = 8) in;\n" + ShellGlsl + DensityGlsl + """
        layout(std430, binding = 0) writeonly buffer CloudShadeOut { vec4 head[8]; float shade[]; };
        uniform vec3 uSun;         // towards the sun (world axes)
        uniform vec3 uAxR;         // the grid's across axis at its middle
        uniform vec3 uAxS;         // ...its along axis
        uniform vec3 uAxU;         // ...and up there, from the planet's centre
        uniform vec2 uGrid;        // x: the cloud base's radius from the centre (m), y: the grid's side (m)
        const int N = 128;
        const int S = 10;
        void main()
        {
            ivec2 c = ivec2(gl_GlobalInvocationID.xy);
            if (c.x >= N || c.y >= N)
                return;
            vec2 l = (vec2(c) + 0.5) / float(N) - 0.5;
            vec3 dir = normalize(uAxU * uGrid.x + (uAxR * l.x + uAxS * l.y) * uGrid.y);
            vec3 x = dir * uGrid.x;
            float mu = max(dot(uSun, dir), 0.1);
            float len = min((uLayer2.x - uLayer.x) / mu, 20000.0);
            vec2 storm = uCellN > 0 ? Storms(dir) : vec2(0.0);
            float dt = len / float(S);
            float od = 0.0;
            for (int k = 0; k < S; k++)
            {
                vec3 q = x + uSun * (dt * (float(k) + 0.5));
                od += Density(q, length(q) - uPlanet.w, storm, false, 1.0) * dt;
            }
            shade[c.y * N + c.x] = exp(-od * uLayer.w * (1.0 + storm.x));
        }
        """;

    /// <summary>
    /// The grid as every scene shader reads it (in <see cref="Lighting.Glsl"/>; a compute shader declares <c>uSunDir</c> first): the block and
    /// <c>CloudSun</c>. The head's first five vec4s are the clouds' grid, the next three the haze volume's (<see cref="AerialFog"/>).
    /// </summary>
    public const string ShadeGlsl = """
        layout(std430, binding = 0) readonly buffer CloudShade { vec4 uCloudH[8]; float uCloudT[]; }; // the cloud shadow grid (CloudVolume.Shade.cs)

        // How much of the sun gets through the clouds to world point p (CloudVolume.Shade.cs): the sun's ray from p to the cloud base,
        // read off the cloud shadow grid there (bilinear), fading to the sky's average cover at the grid's edge; never below the
        // floor (uCloudH[3].w: light the cloud scatters on). 1 while the grid is off (no volume clouds) or above the base.
        float CloudSun(vec3 p)
        {
            if (uCloudH[2].w < 0.5)
                return 1.0;
            vec3 e = p - uCloudH[0].xyz;
            float gb = uCloudH[0].w;
            float c = dot(e, e) - gb * gb;
            if (c > 0.0)
                return 1.0;
            float b = dot(e, uSunDir);
            vec3 d = (e + uSunDir * (-b + sqrt(max(b * b - c, 0.0)))) / gb;
            float du = dot(d, uCloudH[3].xyz);
            float tr = uCloudH[4].x;
            if (du > 0.2)
            {
                vec2 l = vec2(dot(d, uCloudH[1].xyz), dot(d, uCloudH[2].xyz)) / du * gb * uCloudH[1].w;
                float edge = max(abs(l.x), abs(l.y)) * 2.0;
                if (edge < 1.0)
                {
                    const int N = 128; // (CloudVolume.ShadeN)
                    vec2 g = (l + 0.5) * float(N) - 0.5;
                    ivec2 i0 = clamp(ivec2(floor(g)), ivec2(0), ivec2(N - 2));
                    vec2 f = clamp(g - vec2(i0), 0.0, 1.0);
                    int k = i0.y * N + i0.x;
                    float t = mix(mix(uCloudT[k], uCloudT[k + 1], f.x), mix(uCloudT[k + N], uCloudT[k + N + 1], f.x), f.y);
                    tr = mix(t, tr, smoothstep(0.8, 1.0, edge));
                }
            }
            return mix(uCloudH[3].w, 1.0, tr);
        }
        """;

    /// <summary>Makes the storage buffer (the grid off) and binds it, so every scene shader has a block to read before any world is drawn.</summary>
    public static void ShadeBuffer()
    {
        if (_shadeBuf == 0)
        {
            GlBuffer b = default;
            Native.glGenBuffers(1, &b);
            _shadeBuf = b.Id;
            Native.glBindBuffer(GL_SHADER_STORAGE_BUFFER, new GlBuffer(_shadeBuf));
            Native.glBufferData(GL_SHADER_STORAGE_BUFFER, (nint)(HeadFloats + ShadeN * ShadeN) * sizeof(float), null, GL_DYNAMIC_DRAW);
            Array.Clear(ShadeHead);
            fixed (float* h = ShadeHead)
                Native.glBufferSubData(GL_SHADER_STORAGE_BUFFER, 0, HeadFloats * sizeof(float), h);
            Native.glBindBuffer(GL_SHADER_STORAGE_BUFFER, default);
        }
        Native.glBindBufferBase(GL_SHADER_STORAGE_BUFFER, ShadeBinding, new GlBuffer(_shadeBuf));
    }

    /// <summary>
    /// This frame's cloud shadow grid, after <see cref="Plan"/> and before the world is drawn: made when the clouds are the volume,
    /// otherwise switched off (the scene shaders then leave the sun alone).
    /// </summary>
    public static void Shade(Renderer gfx)
    {
        ShadeLive = false;
        ShadeBuffer();
        var map = World.Map;
        if (!Active || ShadeForcedOff || _sky is not { } s || map.Planetoid is not { } pl || !ShadeInit())
        {
            ShadeOff();
            return;
        }
        var eye = gfx.CameraPosition;
        var rel = eye - pl.Center;
        var len = rel.Length();
        if (len < 1f)
        {
            ShadeOff();
            return;
        }
        var up = rel / len;
        if (!ReferenceEquals(_shadePlanet, pl) || Vector3.Distance(up * pl.Ground, _shadeUp * pl.Ground) > ShadeMove)
        {
            _shadePlanet = pl;
            _shadeUp = up;
            PlanetRenderer.LocalAxes(pl, eye, out _shadeR, out _, out _shadeS);
        }
        var sun = Lighting.Current.SunDir;
        var gb = pl.Ground + _base;

        // The layer, the pattern's drift and the storm cells, as Apply has them (the shapes only: no detail, a coarse mip).
        var wind = map.Rain?.Wind ?? s.CloudSpeed;
        var radius = Math.Max(pl.Radius, 100.0);
        var angle = -(Clock * wind / radius) % (2 * Math.PI);
        var spin = Matrix4x4.CreateRotationY((float)angle);
        var storms = PackCells(map, eye, (_top - _base) * 2.5f);
        var stormTop = storms > 0 ? MathF.Max(StormTop, _top + 2000f) : _top;
        var cs = _shadeCs!;
        cs.Program.Use();
        Native.glUniform3f(_sSun, sun.X, sun.Y, sun.Z);
        Native.glUniform3f(_sAxR, _shadeR.X, _shadeR.Y, _shadeR.Z);
        Native.glUniform3f(_sAxS, _shadeS.X, _shadeS.Y, _shadeS.Z);
        Native.glUniform3f(_sAxU, _shadeUp.X, _shadeUp.Y, _shadeUp.Z);
        Native.glUniform2f(_sGrid, gb, ShadeSide);
        Native.glUniform4f(_sPlanet, 0f, 0f, 0f, pl.Ground);
        Native.glUniform4f(_sLayer, _base, _top, _cover, _ext);
        Native.glUniform4f(_sLayer2, stormTop, MaxDistance, 30000f, 0.55f);
        Native.glUniform4f(_sScale, 1f / ShapeTile, 1f / DetailTile, 1f / CoverTile, 14f);
        Native.glUniform1f(_sPix, ShadeSide / ShadeN); // (Density's mip: a cell's width at t = 1)
        var m3 = stackalloc float[9];
        Mat3(spin, m3);
        Native.glUniformMatrix3fv(_sSpin, 1, false, m3);
        Native.glUniform3f(_sShift, 0f, 0f, 0f);
        Native.glUniform1i(_sCellN, storms);
        if (storms > 0)
        {
            fixed (float* a = CellA)
                Native.glUniform4fv(_sCellA, storms, a);
            fixed (float* b = CellB)
                Native.glUniform4fv(_sCellB, storms, b);
        }
        Native.glActiveTexture(GL_TEXTURE0 + UnitShape);
        Native.glBindTexture(GL_TEXTURE_3D, _shape);
        Native.glActiveTexture(GL_TEXTURE0 + UnitDetail);
        Native.glBindTexture(GL_TEXTURE_3D, _detail);
        Native.glActiveTexture(GL_TEXTURE0);
        cs.Dispatch(ShadeN / 8, ShadeN / 8);
        GlCompute.Barrier(GL_SHADER_STORAGE_BARRIER_BIT);

        var c = pl.Center;
        var avg = 1f - Lighting.CloudSunBlock * Math.Clamp(_cover, 0f, 1f);
        Span<float> h = [c.X, c.Y, c.Z, gb, _shadeR.X, _shadeR.Y, _shadeR.Z, 1f / ShadeSide, _shadeS.X, _shadeS.Y, _shadeS.Z, 1f,
            _shadeUp.X, _shadeUp.Y, _shadeUp.Z, ShadeFloor, avg, 0f, 0f, 0f];
        h.CopyTo(ShadeHead); // (the clouds' 20; the haze volume's are its own: SetHead)
        WriteHead();
        ShadeLive = true;
    }

    /// <summary>The grid off (its flag 0); <paramref name="aerialToo"/>: the haze volume too, for the offscreen pictures (part tiles, gun previews) and the menus.</summary>
    public static void ShadeOff(bool aerialToo = false)
    {
        if (_shadeBuf == 0 || ShadeHead[11] == 0f && (!aerialToo || ShadeHead[27] == 0f))
            return;
        ShadeHead[11] = 0f;
        if (aerialToo)
            ShadeHead[27] = 0f;
        WriteHead();
    }

    /// <summary>The haze volume's part of the head (floats 20 to 31, <see cref="AerialFog"/>), sent at once.</summary>
    public static void SetHead(ReadOnlySpan<float> aerial)
    {
        ShadeBuffer();
        aerial.CopyTo(ShadeHead.AsSpan(20, 12));
        WriteHead();
    }

    /// <summary>The haze volume's flag (float 27).</summary>
    public static bool AerialFlag => ShadeHead[27] != 0f;

    private static void WriteHead()
    {
        Native.glBindBuffer(GL_SHADER_STORAGE_BUFFER, new GlBuffer(_shadeBuf));
        fixed (float* h = ShadeHead)
            Native.glBufferSubData(GL_SHADER_STORAGE_BUFFER, 0, HeadFloats * sizeof(float), h);
        Native.glBindBuffer(GL_SHADER_STORAGE_BUFFER, default);
    }

    private static bool ShadeInit()
    {
        if (_shadeCs != null)
            return true;
        if (_shadeBroken)
            return false;
        _shadeCs = GlCompute.Create(ShadeCs, "CloudVolume.shade");
        if (_shadeCs == null)
        {
            _shadeBroken = true;
            Console.WriteLine("[clouds] cloud shadow off: its compute program did not build");
            return false;
        }
        var p = _shadeCs.Program;
        p.Use();
        Sampler(p, "uShapeTex\0"u8, UnitShape);
        Sampler(p, "uDetailTex\0"u8, UnitDetail);
        _sSun = Loc(p, "uSun\0"u8);
        _sAxR = Loc(p, "uAxR\0"u8);
        _sAxS = Loc(p, "uAxS\0"u8);
        _sAxU = Loc(p, "uAxU\0"u8);
        _sGrid = Loc(p, "uGrid\0"u8);
        _sPlanet = Loc(p, "uPlanet\0"u8);
        _sLayer = Loc(p, "uLayer\0"u8);
        _sLayer2 = Loc(p, "uLayer2\0"u8);
        _sScale = Loc(p, "uScale\0"u8);
        _sPix = Loc(p, "uPix\0"u8);
        _sSpin = Loc(p, "uSpin\0"u8);
        _sShift = Loc(p, "uShift\0"u8);
        _sCellN = Loc(p, "uCellN\0"u8);
        _sCellA = Loc(p, "uCellA\0"u8);
        _sCellB = Loc(p, "uCellB\0"u8);
        return true;
    }
}
