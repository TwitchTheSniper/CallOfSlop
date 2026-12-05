using System.Numerics;
using System.Runtime.InteropServices;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>Settings > Video > Lighting: what lit maps (docs/render/LIGHTING.md) draw.</summary>
public enum LightingQuality : byte
{
    /// <summary>The classic light on every map (the baked grid is ignored).</summary>
    Off = 0,

    /// <summary>The baked light grid.</summary>
    Baked = 1,

    /// <summary>The baked grid plus up to four dynamic lights (muzzle flashes, blasts).</summary>
    Full = 2,
}

/// <summary>
/// The GPU side of baked lighting (docs/render/LIGHTING.md): the drawn map's <see cref="LightBake"/> as three 3D textures on
/// units 12-14, and the small "LitFrame" uniform block every scene shader reads (<see cref="Lighting.Glsl"/>'s ApplyLightAt).
/// One block for all programs, rewritten at most three times a frame (world, first-person gun, off for menus and previews),
/// so switching the light costs one buffer update whatever the number of shaders or lights: there is no per-light loop at
/// draw time. A map without a bake (every unlit map) draws in mode 0, the classic light, exactly as before.
/// </summary>
public static unsafe class LightGrid
{
    public const int UnitA = 12, UnitB = 13, UnitC = 14;

    /// <summary>The uniform block binding point the LitFrame block uses in every program.</summary>
    public const uint Binding = 7;

    /// <summary>
    /// The most dynamic lights (muzzle flashes, blasts, construct lamps: ConstructLamps.cs) a frame takes; more are dropped. They go
    /// to the GPU in a storage buffer (<see cref="LightsBinding"/>, 64 bytes a light) and a compute pass sorts them into clusters of the
    /// view (<see cref="ClusterX"/> x <see cref="ClusterY"/> x <see cref="ClusterZ"/>), so a pixel loops over only the lights whose
    /// range reaches its cluster (Lighting.Glsl's <c>LitList</c>; docs/render/OPENGL46.md "Clustered lights").
    /// </summary>
    /// (32, Karl 2026-11-21: with 12, a ship room's far end went dark or lit by where you stood, a Zero Day deck having 30 lamps
    /// in reach. 1,024 from 2026-11-29, with the clusters: step 1 of the OpenGL 4.6 plan.)
    public const int MaxDynamic = 1024;

    /// <summary>The most of them that are shadowed (LampShadows.cs: a slot each, six cube faces) and that cast beams (LampBeams.cs).</summary>
    public const int MaxShadowed = 32;

    /// <summary>The storage buffer bindings of the lights and the clusters (the particles take 1 to 4, the materials 6).</summary>
    public const uint LightsBinding = 5, ClustersBinding = 7;

    /// <summary>The clusters: tiles across, tiles down and depth slices (by the log of the depth, from <see cref="ClusterNear"/> to <see cref="ClusterFar"/>; the last slice runs on).</summary>
    public const int ClusterX = 16, ClusterY = 9, ClusterZ = 24, Clusters = ClusterX * ClusterY * ClusterZ;

    /// <summary>
    /// The most lights one cluster lists (the lights are in rank order, so the least wanted are the ones left out): as many as
    /// <see cref="ConstructLamps.LampsLit"/>, so only a frame with more lights than that (flashes and blasts in a fight) can fill one,
    /// which <see cref="SendLights"/> logs (merge review: a far slice tens of metres across can hold a whole hall's lamps).
    /// </summary>
    public const int ClusterSlots = 128;

    /// <summary>The depths (m) the slices are spread over.</summary>
    public const float ClusterNear = 0.5f, ClusterFar = 200f;

    /// <summary>
    /// The lights a pixel loops over when the clusters can't be used: no compute pass, an orthographic view, or a pixel outside the
    /// view the clusters were made for (a pass with its own camera drawn after the world's).
    /// </summary>
    public const int PlainMost = 64;

    /// <summary>The dark interiors' lookups (RoomShade.cs), one mat4 each, as the std140 array lays them out.</summary>
    [System.Runtime.CompilerServices.InlineArray(RoomShade.Layers)]
    public struct RoomArray
    {
        private Matrix4x4 _first;
    }

    /// <summary>The lamp shadows' turns (LampShadows.cs), three rows a slot, one vec4 each, as the std140 array lays them out.</summary>
    [System.Runtime.CompilerServices.InlineArray(LampShadows.MaxSlots * 3)]
    public struct LampRowArray
    {
        private Vector4 _first;
    }

    /// <summary>Settings > Video > Baked lighting (off: every map draws with the classic light).</summary>
    public static bool Enabled = true;

    /// <summary>
    /// --light-shots --light-debug only: 3 draws the grid's light alone on white (no sun, sky or texture), 4 the grid's
    /// sky and sun visibility (grey: sky, yellow: sun). 0 (always in the game): the normal light.
    /// </summary>
    public static float DebugView;

    /// <summary>Settings > Video > Dynamic lights (muzzle flashes and blasts light lit maps, at most <see cref="MaxDynamic"/>).</summary>
    public static bool DynamicEnabled = true;

    /// <summary>The LitFrame block as std140 lays it out: 6 vec4s, then the dynamic lights' clusters, the materials setting, the sun shadow map and the key light.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct FrameBlock
    {
        public Vector4 Mode;    // x: 0 off, 1 grid, 2 probe; y: time; z: normal offset (m); w: dynamic lights
        public Vector4 Origin;  // grid min corner; w: the normal offset up and down (cells can be taller than wide)
        public Vector4 Scale;   // 1 / grid size
        public Vector4 ProbeA;  // probe: light rgb, flicker share
        public Vector4 ProbeB;  // probe: direction (view space), ambient
        public Vector4 ProbeC;  // probe: sun, flicker phasor x, y, pace (as stored: LightFlicker)
        public Matrix4x4 ClusterView; // the view the clusters were made for (its turn alone is read: world less ClusterEye to view)
        public Vector4 ClusterEye;    // xyz: its eye; w: slices / log(ClusterFar / ClusterNear)
        public Vector4 ClusterQ;      // x: 1 while the clusters are live; y, z: the tangents of the half view across and up; w: ClusterNear
        public Vector4 Surf;    // x: the materials setting (Surfaces.cs); z: edge bevels on; w: material contrast on
        public Matrix4x4 ShadowVP; // world (less ShadowC) to the sun shadow map's u, v and stored depth (SunShadows.cs)
        public Vector4 ShadowC;   // xyz: the map's centre; w: the normal offset (m)
        public Vector4 ShadowQ;   // x: 1 while the map is live; y: the soft edge's radius (uv); z: the depth sign; w: the depth bias
        public Vector4 Key;       // x: the key light's multiplier (Video: Key light)
        public RoomArray RoomVP;  // world (less RoomC) to each dark-interiors map's u, v and stored depth (RoomShade.cs)
        public Vector4 RoomC;     // xyz: the maps' centre (the camera); w: the normal offset (m)
        public Vector4 RoomQ;     // x: 1 while the maps are live; y: the ambient a shut room keeps; z: 1 in the gun's pass (read at the eye); w: the signed depth bias
        public LampRowArray LampRows; // each lamp shadow slot's world-to-body turn, three rows (LampShadows.cs)
        public Vector4 LampQ;     // x: 1 while some slot is live; y: the signed depth bias; z: 1 / LampShadows.Store; w: the normal offset a metre out (m)
        public Vector4 LampP;     // x: the soft compare's step (uv); y: 1 with reversed depth
        public RoomArray RoomFarVP; // world (less RoomC) to each far dark-interiors map's u, v and stored depth (RoomShade.cs, the far ring)
        public Vector4 RoomF;     // x: 1 while some far map is live; y: their normal offset (m); z: their signed depth bias; w: 1 while the near maps are live
        public Matrix4x4 WorldVP; // world (less WorldC) to the world shadow map's u, v and stored depth (WorldShadows.cs)
        public Vector4 WorldC;    // xyz: the map's centre; w: the normal offset (m)
        public Vector4 WorldQ;    // x: 1 while the map is live; y: the soft edge's radius (uv); z: the depth sign; w: the depth bias
        public Vector4 UnderC;    // xyz: the below-ground map's middle (UnderSky.cs); w: its altitude
        public Vector4 UnderE;    // xyz: its east axis; w: 1 / a texel's side
        public Vector4 UnderN;    // xyz: its north axis; w: texels along a side
        public Vector4 UnderU;    // xyz: its up; w: 1 / (2 x its radius from the planet's centre), the curve under the tangent plane
        public Vector4 UnderQ;    // x: 1 while the map is live; y: the highest roof on it; z: 1 in the gun's pass (read at the eye); w: the share at the eye
    }

    /// <summary>Settings > Video > Materials: 0 Low (the classic light), 1 Medium, 2 High.</summary>
    public static float SurfaceLevel = 1f;

    /// <summary>Settings > Video > Edge bevels (Materials Medium and High): box edges drawn as thin chamfers in <c>SurfaceLit</c>. <see cref="BevelsForcedOff"/>: --no-bevels, for a before picture.</summary>
    public static bool Bevels = true, BevelsForcedOff;

    /// <summary>Settings > Video > Material contrast (Materials Medium and High): paint at a satin roughness, dark framing and rubber rough, in <c>SurfaceLit</c>. <see cref="ContrastForcedOff"/>: --no-contrast.</summary>
    public static bool Contrast = true, ContrastForcedOff;

    /// <summary>The world is being drawn for the bloom: props mark what glows in the back buffer's alpha (PostFx.cs). Menus and pictures never do.</summary>
    public static bool MarkGlow;

    private static float _lastMark;
    private static bool _shadowSent, _worldSent, _roomSent, _lampSent, _underSent, _gunPass;

    private static FrameBlock _block;
    // (the lights as they go to the storage buffer: position and range, colour and shadow slot + 1, spot or strip face, a strip's half length)
    private static readonly Vector4[] DynPos = new Vector4[MaxDynamic], DynCol = new Vector4[MaxDynamic], DynSpot = new Vector4[MaxDynamic], DynLine = new Vector4[MaxDynamic];

    // (the lights' storage ring, the clusters' buffer and the pass that fills it; the camera they are made for, noted by Renderer.SetCameraAt)
    private static StreamRing? _lights;
    private static GlBuffer _clusters;
    private static GlCompute? _binner;
    private static bool _lightsBroken;
    private static int _clusterFullLogs;
    private static bool _forcedOffSaid;
    private static int _lightAlign = 1; // (a bound range starts on a multiple of this many lights: GL_SHADER_STORAGE_BUFFER_OFFSET_ALIGNMENT / 64)
    private static int _locView = -1, _locEye = -1, _locQ = -1;
    private static Matrix4x4 _camView;
    private static Vector3 _camEye;
    private static Vector2 _camTan;
    private static bool _camPerspective;

    /// <summary>--no-light-clusters: every pixel loops over the first <see cref="PlainMost"/> lights (a before for the clusters' cost).</summary>
    public static bool ClustersForcedOff;

    /// <summary>Cluster passes run since start.</summary>
    public static long ClusterPasses;

    /// <summary>The lights the last world pass sent (0: none).</summary>
    public static int LastSent;

    /// <summary>A light that shines all round (<see cref="FrameBlock.DynS"/>'s w).</summary>
    private static readonly Vector4 AllRound = new(0f, 0f, 0f, -2f);
    private static int _dynCount;

    private static bool _ready, _broken;
    private static GlBuffer _ubo;
    private static uint _texA, _texB, _texC;
    private static LightBake? _uploaded;
    private static float _lastMode = -1f;

    /// <summary>GPU bytes the current map's light textures take (0: none).</summary>
    public static long GpuBytes { get; private set; }

    /// <summary>Uploads since start (the log and the smoke tool).</summary>
    public static int Uploads { get; private set; }

    /// <summary>Called by <see cref="Lighting.Upload"/> for each scene program: its LitFrame block and the three samplers.</summary>
    public static void Register(GlProgram program)
    {
        if (!Init())
            return;
        uint index;
        fixed (byte* n = "LitFrame\0"u8)
            index = Native.glGetUniformBlockIndex(program, n);
        if (index != GL_INVALID_INDEX)
            Native.glUniformBlockBinding(program, index, Binding);
        SetSampler(program, "uLitA\0"u8, UnitA);
        SetSampler(program, "uLitB\0"u8, UnitB);
        SetSampler(program, "uLitC\0"u8, UnitC);
        SetSampler(program, "uSunShadow\0"u8, SunShadows.Unit);
        SetSampler(program, "uWorldShadow\0"u8, WorldShadows.Unit);
        SetSampler(program, "uRoomShade\0"u8, RoomShade.Unit);
        SetSampler(program, "uRoomFar\0"u8, RoomShade.FarUnit);
        SetSampler(program, "uLampShadow\0"u8, LampShadows.Unit);
        SetSampler(program, "uUnder\0"u8, UnderSky.Unit);
    }

    private static void SetSampler(GlProgram program, ReadOnlySpan<byte> nameZ, int unit)
    {
        fixed (byte* p = nameZ)
        {
            var loc = Native.glGetUniformLocation(program, p);
            if (loc >= 0)
                Native.glUniform1i(loc, unit);
        }
    }

    /// <summary>Do Lighting.Glsl and the clusters' pass take the cluster sizes this class makes? Checked when the block is made.</summary>
    public static bool ShaderAgrees => Lighting.Glsl.Contains($"uClusterN[{Clusters}]", StringComparison.Ordinal) && Lighting.Glsl.Contains($"const int ClusterSlots = {ClusterSlots};", StringComparison.Ordinal)
        && Lighting.Glsl.Contains($"const int PlainMost = {PlainMost};", StringComparison.Ordinal) && BinSrc.Contains($"uClusterN[{Clusters}]", StringComparison.Ordinal)
        && BinSrc.Contains($"const uint Slots = {ClusterSlots}u;", StringComparison.Ordinal) && BinSrc.Contains($"local_size_x = {ClusterX}, local_size_y = {ClusterY},", StringComparison.Ordinal)
        && BinSrc.Contains($"z == {ClusterZ - 1}u", StringComparison.Ordinal);

    private static bool Init()
    {
        if (_ready || _broken)
            return _ready;
        if (!ShaderAgrees)
            throw new InvalidOperationException("LightGrid's cluster sizes and Lighting.Glsl's (or the clusters' pass) are not the same: change both");
        try
        {
            _ubo = GenBuffer();
            Native.glBindBuffer(GL_UNIFORM_BUFFER, _ubo);
            _block = default;
            fixed (FrameBlock* p = &_block)
                Native.glBufferData(GL_UNIFORM_BUFFER, sizeof(FrameBlock), p, GL_DYNAMIC_DRAW);
            Native.glBindBufferBase(GL_UNIFORM_BUFFER, Binding, _ubo);
            Native.glBindBuffer(GL_UNIFORM_BUFFER, default);
            // 1x1x1 stand-ins so the samplers always have a complete 3D texture (they are only read in modes 1 and 2).
            _texA = MakeTexture(UnitA);
            _texB = MakeTexture(UnitB);
            _texC = MakeTexture(UnitC);
            var zeroA = stackalloc ushort[4];
            var zeroB = stackalloc sbyte[4];
            var zeroC = stackalloc byte[4] { 0, 128, 128, 0 }; // (128: no flicker)
            Upload(_texA, UnitA, 1, 1, 1, GL_RGBA16F, GL_RGBA, GL_HALF_FLOAT, zeroA);
            Upload(_texB, UnitB, 1, 1, 1, GL_RGBA8_SNORM, GL_RGBA, GL_BYTE, zeroB);
            Upload(_texC, UnitC, 1, 1, 1, GL_RGBA8, GL_RGBA, GL_UNSIGNED_BYTE, zeroC);
            Native.glActiveTexture(GL_TEXTURE0);
            _lastMode = 0f;
            _ready = true;
            Console.WriteLine($"[lighting] baked light ready (uniform block binding {Binding}, texture units {UnitA}-{UnitC}), GL error 0x{GlDebug.Error():x}");
        }
        catch (Exception ex)
        {
            _broken = true;
            Console.WriteLine($"[lighting] baked light unavailable: {ex.Message}");
        }
        return _ready;
    }

    private static uint MakeTexture(int unit)
    {
        GlTexture tex = default;
        Native.glGenTextures(1, &tex);
        Native.glActiveTexture((uint)(GL_TEXTURE0 + unit));
        Native.glBindTexture(GL_TEXTURE_3D, tex.Id);
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_WRAP_R, (int)GL_CLAMP_TO_EDGE);
        return tex.Id;
    }

    private static void Upload(uint tex, int unit, int nx, int ny, int nz, uint internalFormat, uint format, uint type, void* data)
    {
        Native.glActiveTexture((uint)(GL_TEXTURE0 + unit));
        Native.glBindTexture(GL_TEXTURE_3D, tex);
        Native.glPixelStorei(GL_UNPACK_ALIGNMENT, 1);
        Native.glTexImage3D(GL_TEXTURE_3D, 0, (int)internalFormat, nx, ny, nz, 0, format, type, data);
    }

    /// <summary>Makes <paramref name="bake"/> the grid on the texture units (uploaded once per map; a no-op while it already is).</summary>
    private static void Bind(LightBake bake)
    {
        if (ReferenceEquals(bake, _uploaded))
            return;
        fixed (ushort* a = bake.Light)
            Upload(_texA, UnitA, bake.NX, bake.NY, bake.NZ, GL_RGBA16F, GL_RGBA, GL_HALF_FLOAT, a);
        fixed (sbyte* b = bake.Dir)
            Upload(_texB, UnitB, bake.NX, bake.NY, bake.NZ, GL_RGBA8_SNORM, GL_RGBA, GL_BYTE, b);
        fixed (byte* c = bake.Sun)
            Upload(_texC, UnitC, bake.NX, bake.NY, bake.NZ, GL_RGBA8, GL_RGBA, GL_UNSIGNED_BYTE, c);
        Native.glActiveTexture(GL_TEXTURE0);
        _uploaded = bake;
        GpuBytes = bake.Bytes;
        Uploads++;
        Console.WriteLine($"[lighting] light grid {bake.NX} x {bake.NY} x {bake.NZ} at {bake.Cell:0.##} m{(bake.CellY != bake.Cell ? $" ({bake.CellY:0.##} m tall)" : "")}, {bake.Sources.Length} lights, {bake.Bytes / 1024} KB uploaded");
    }

    // ---- Dynamic lights ---------------------------------------------------------------------------------------------

    /// <summary>Dynamic lights this frame still has room for (phase 7b: lamps on constructs take what is left: ConstructLamps.cs).</summary>
    public static int DynamicFree => MaxDynamic - _dynCount;

    /// <summary>Adds a light for this frame only (a muzzle flash, a blast); at most <see cref="MaxDynamic"/>, the rest are dropped.</summary>
    public static void AddDynamic(Vector3 pos, Vector3 color, float range)
    {
        if (_dynCount >= MaxDynamic || range <= 0f)
            return;
        DynPos[_dynCount] = new Vector4(pos, range);
        DynCol[_dynCount] = new Vector4(color, 0f);
        DynSpot[_dynCount] = AllRound;
        DynLine[_dynCount] = default;
        _dynCount++;
    }

    /// <summary>
    /// A spot light for this frame: as <see cref="AddDynamic(Vector3, Vector3, float)"/>, lighting only within <paramref name="cosHalf"/> of
    /// <paramref name="dir"/> (unit), soft towards its edge, plus a little all-round fill inside a wider cone (the light thrown back off what it
    /// lights: Lighting.Glsl's <c>DynLight</c>).
    /// </summary>
    public static void AddDynamic(Vector3 pos, Vector3 color, float range, Vector3 dir, float cosHalf)
    {
        if (_dynCount >= MaxDynamic || range <= 0f)
            return;
        DynPos[_dynCount] = new Vector4(pos, range);
        DynCol[_dynCount] = new Vector4(color, 0f);
        DynSpot[_dynCount] = new Vector4(dir, cosHalf);
        DynLine[_dynCount] = default;
        _dynCount++;
    }

    /// <summary>
    /// A light strip for this frame (Karl's Lighting Lab, 2026-11-27: ceiling strips lit as bare bulbs left hot spots on the ceiling they hang
    /// from, and lost their reach along a long strip): a line from <paramref name="pos"/> - <paramref name="half"/> to <paramref name="pos"/> +
    /// <paramref name="half"/>, lighting from its nearest point, and only on its <paramref name="face"/> (unit) side as a flat diffuser does
    /// (by the cosine off its face), with a faint fill behind it for the light the room throws back (Lighting.Glsl's <c>DynLight</c>, <c>StripFill</c>).
    /// </summary>
    /// <param name="baked">Its light is in a ship's baked grid (ShipLightBake.cs): the design mesh's shader leaves it out (w 3; still a strip, over 1, everywhere else).</param>
    public static void AddStrip(Vector3 pos, Vector3 color, float range, Vector3 face, Vector3 half, bool baked = false)
    {
        if (_dynCount >= MaxDynamic || range <= 0f)
            return;
        DynPos[_dynCount] = new Vector4(pos, range);
        DynCol[_dynCount] = new Vector4(color, 0f);
        DynSpot[_dynCount] = new Vector4(face, baked ? 3f : 2f);
        DynLine[_dynCount] = new Vector4(half, 0f);
        _dynCount++;
    }

    /// <summary>Dynamic light <paramref name="light"/> is shadowed by lamp shadow slot <paramref name="slot"/> (LampShadows.cs: its colour's alpha, slot + 1; 0 none).</summary>
    public static void SetDynamicSlot(int light, int slot)
    {
        if ((uint)light < (uint)_dynCount)
            DynCol[light].W = slot + 1;
    }

    // ---- Passes ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// The world pass: the drawn map's grid at every pixel (mode 1), or the classic light when the map has none, the
    /// setting is off or the GPU path failed. Takes this frame's dynamic lights and clears the list for the next frame.
    /// </summary>
    public static void BeginWorld(Map map, double time)
    {
        var bake = Enabled ? map.LightBake : null;
        if (!Init())
            return;
        if (bake != null)
            Bind(bake);
        Fill(ref _block, bake, time, DynamicEnabled ? _dynCount : 0, DynPos, DynCol, DynSpot, DynLine);
        if (DebugView > 0 && bake != null)
            _block.Mode.X = DebugView;
        _block.ClusterQ = Vector4.Zero;
        var n = (int)_block.Mode.W;
        if (n > 0 && !SendLights(n))
        {
            _block.Mode.W = 0f; // (no storage buffer: no dynamic lights, as with the setting off)
            if (_block.Mode.X > 4.5f)
                _block.Mode = Vector4.Zero;
            n = 0;
        }
        LastSent = n;
        _dynCount = 0;
        Send();
    }

    /// <summary>The camera the next world pass's clusters are made for (Renderer.SetCameraAt: the world's view, the GPU projection, the eye).</summary>
    public static void NoteCamera(Vector3 eye, Matrix4x4 view, Matrix4x4 proj)
    {
        _camEye = eye;
        _camView = view;
        _camPerspective = proj.M34 != 0f && proj.M11 != 0f && proj.M22 != 0f;
        _camTan = _camPerspective ? new Vector2(1f / MathF.Abs(proj.M11), 1f / MathF.Abs(proj.M22)) : default;
    }

    /// <summary>
    /// Writes this frame's <paramref name="n"/> lights into the storage ring, binds them at <see cref="LightsBinding"/> and, with a
    /// perspective camera, runs the pass that lists each cluster's lights (a work group per depth slice, an invocation per cluster).
    /// False when there is no storage buffer at all.
    /// </summary>
    private static bool SendLights(int n)
    {
        if (_lights == null && !MakeLights())
            return false;
        var ring = _lights!;
        var v = (Vector4*)ring.Reserve(n + _lightAlign - 1, out var first);
        var start = (first + _lightAlign - 1) / _lightAlign * _lightAlign; // (a bound range starts on the driver's alignment)
        v += (start - first) * 4;
        for (var i = 0; i < n; i++)
        {
            v[0] = DynPos[i];
            v[1] = DynCol[i];
            v[2] = DynSpot[i];
            v[3] = DynLine[i];
            v += 4;
        }
        if (n > ClusterSlots && _clusterFullLogs < 3)
        {
            _clusterFullLogs++;
            Console.WriteLine($"[lighting] {n} dynamic lights this frame, more than a cluster lists ({ClusterSlots}): where more than that reach one cluster, the last added are left out there");
        }
        Native.glBindBufferRange(GL_SHADER_STORAGE_BUFFER, LightsBinding, ring.Buffer, (nint)((long)start * 64), (nint)((long)n * 64));
        Native.glBindBufferBase(GL_SHADER_STORAGE_BUFFER, ClustersBinding, _clusters);
        if (ClustersForcedOff && !_forcedOffSaid)
        {
            _forcedOffSaid = true;
            Console.WriteLine($"[lighting] clusters off (--no-light-clusters): every pixel loops over the first {PlainMost} dynamic lights");
        }
        if (_binner == null || !_camPerspective || ClustersForcedOff)
            return true; // (every pixel loops over the first PlainMost)
        int bound;
        Native.glGetIntegerv(GL_CURRENT_PROGRAM, &bound);
        var prog = _binner.Program;
        var view = _camView;
        var k = ClusterZ / MathF.Log(ClusterFar / ClusterNear);
        Native.glProgramUniformMatrix4fv(prog, _locView, 1, false, &view.M11);
        Native.glProgramUniform4f(prog, _locEye, _camEye.X, _camEye.Y, _camEye.Z, n);
        Native.glProgramUniform4f(prog, _locQ, _camTan.X, _camTan.Y, ClusterNear, k);
        _binner.Dispatch(1, 1, ClusterZ);
        Native.glMemoryBarrier((GlBitfield)GL_SHADER_STORAGE_BARRIER_BIT); // (the lit passes read what it wrote)
        Native.glUseProgram(new GlProgram((uint)bound));
        _block.ClusterView = view;
        _block.ClusterEye = new Vector4(_camEye, k);
        _block.ClusterQ = new Vector4(1f, _camTan.X, _camTan.Y, ClusterNear);
        ClusterPasses++;
        return true;
    }

    private static bool MakeLights()
    {
        if (_lightsBroken)
            return false;
        try
        {
            int align;
            Native.glGetIntegerv(GL_SHADER_STORAGE_BUFFER_OFFSET_ALIGNMENT, &align);
            _lightAlign = Math.Max(1, (align + 63) / 64);
            _lights = new StreamRing(64, 256, "LightGrid.lights");
            GlBuffer b;
            Native.glCreateBuffers(1, &b);
            Native.glNamedBufferStorage(b, (nint)((long)Clusters * (1 + ClusterSlots) * sizeof(uint)), null, 0);
            GlDebug.Label(GL_BUFFER, b.Id, "LightGrid.clusters");
            _clusters = b;
            _binner = GlCompute.Create(BinSrc, "LightGrid.bin");
            if (_binner != null)
            {
                var prog = _binner.Program;
                fixed (byte* a = "uCView\0"u8)
                    _locView = Native.glGetUniformLocation(prog, a);
                fixed (byte* a = "uCEye\0"u8)
                    _locEye = Native.glGetUniformLocation(prog, a);
                fixed (byte* a = "uCQ\0"u8)
                    _locQ = Native.glGetUniformLocation(prog, a);
            }
            Console.WriteLine($"[lighting] dynamic lights in a storage buffer (binding {LightsBinding}, up to {MaxDynamic}); clusters {ClusterX} x {ClusterY} x {ClusterZ} "
                + (_binner != null ? "built" : $"OFF (their pass did not build: every pixel loops over the first {PlainMost})") + $"; offset alignment {align} B, GL error 0x{GlDebug.Error():x}");
            return true;
        }
        catch (Exception ex)
        {
            _lightsBroken = true;
            _lights = null;
            Console.WriteLine($"[lighting] dynamic lights unavailable: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// The clusters' pass: a work group per depth slice, an invocation per tile of it. The group loads the lights a batch at a time
    /// (turned into view space, each a sphere of its range plus a strip's half length) and each invocation keeps those that reach its
    /// cluster's box, in rank order, up to <see cref="ClusterSlots"/>. The last slice runs on past <see cref="ClusterFar"/>.
    /// </summary>
    private const string BinSrc = """
        #version 460 core
        layout(local_size_x = 16, local_size_y = 9, local_size_z = 1) in;
        layout(std430, binding = 5) readonly buffer LitLights { vec4 uLights[]; };
        layout(std430, binding = 7) writeonly buffer LitClusters { uint uClusterN[3456]; uint uClusterI[]; };
        uniform mat4 uCView; // the world's view (its turn alone: world less the eye to view space)
        uniform vec4 uCEye;  // xyz: the eye; w: the lights
        uniform vec4 uCQ;    // x, y: the tangents of the half view across and up; z: the near slice's depth; w: slices / log(far / near)
        const uint Slots = 128u;
        const uint Group = 144u;
        shared vec4 sL[144];
        void main()
        {
            uvec2 t = gl_LocalInvocationID.xy;
            uint z = gl_WorkGroupID.z;
            uint idx = t.x + t.y * 16u + z * 144u;
            float z0 = z == 0u ? 0.0 : uCQ.z * exp(float(z) / uCQ.w);
            float z1 = z == 23u ? 1.0e7 : uCQ.z * exp(float(z + 1u) / uCQ.w);
            vec2 a0 = (vec2(t) / vec2(16.0, 9.0) * 2.0 - 1.0) * uCQ.xy;
            vec2 a1 = (vec2(t + 1u) / vec2(16.0, 9.0) * 2.0 - 1.0) * uCQ.xy;
            vec3 lo = vec3(min(a0 * z0, a0 * z1), z0);
            vec3 hi = vec3(max(a1 * z0, a1 * z1), z1);
            uint n = uint(uCEye.w + 0.5);
            uint count = 0u;
            for (uint b = 0u; b < n; b += Group)
            {
                uint li = b + gl_LocalInvocationIndex;
                if (li < n)
                {
                    vec4 pr = uLights[li * 4u];
                    vec3 v = mat3(uCView) * (pr.xyz - uCEye.xyz);
                    float r = pr.w * 1.02 + length(uLights[li * 4u + 3u].xyz) + 0.05;
                    sL[gl_LocalInvocationIndex] = vec4(v.x, v.y, -v.z, r);
                }
                barrier();
                uint m = min(Group, n - b);
                for (uint k = 0u; k < m; k++)
                {
                    vec4 s = sL[k];
                    vec3 d = clamp(s.xyz, lo, hi) - s.xyz;
                    if (dot(d, d) <= s.w * s.w && count < Slots)
                    {
                        uClusterI[idx * Slots + count] = b + k;
                        count++;
                    }
                }
                barrier();
            }
            uClusterN[idx] = count;
        }
        """;

    /// <summary>The gun's pass aboard a baked design: 1 + its ambient at the eye, and the sun there (uKeyQ's y and z; zero in every other pass).</summary>
    private static Vector2 _eyeSky;

    /// <summary>The first-person gun (drawn in camera space): the grid sampled once at the eye, its direction turned into view space (mode 2).</summary>
    public static void BeginViewModel(Map map, Vector3 eye, Matrix4x4 view, double time)
    {
        var bake = Enabled ? map.LightBake : null;
        if (!Init())
            return;
        LampShadows.EndWorld(); // (the gun's probe pass lights no lamps itself)
        SunShadows.EndWorld(); // (camera space: the world's shadow map means nothing here, and an unlit map's probe is mode 0)
        WorldShadows.EndWorld();
        RoomShade.BeginProbe(); // (the dark interiors' maps are read at the eye: the gun is as dark as the room)
        // (aboard a baked design, its sky at the eye instead: ShipLightBake.Sky.cs, as its walls round the eye have it)
        var (light, ldir) = (ConstructLamps.EyeLight, ConstructLamps.EyeDir);
        if (ConstructRender.EyeSky(eye, Lighting.Current.SunDir, out var amb, out var sun, out var baked, out var bakedDir))
        {
            if (RoomShade.On)
                _eyeSky = new Vector2(1f + RoomShade.Floor + (1f - RoomShade.Floor) * amb, sun);
            (light, ldir) = (light + baked, ldir + bakedDir); // (its baked lamps too: they light its walls but are no live lamps)
        }
        FillProbe(ref _block, bake, eye, view, time);
        FillProbeLamps(ref _block, light, ldir, view);
        _gunPass = true; // (under ground: the share at the eye, UnderSky.Eye)
        Send();
        _gunPass = false;
        _eyeSky = Vector2.Zero;
    }

    /// <summary>Menus, gun pictures and thumbnails: the classic light (mode 0).</summary>
    public static void Off()
    {
        SunShadows.EndWorld();
        WorldShadows.EndWorld();
        RoomShade.EndWorld();
        LampShadows.EndWorld();
        if (!_ready || (_lastMode == 0f && _lastMark == 0f && !_shadowSent && !_worldSent && !_roomSent && !_lampSent && !_underSent))
            return;
        _block.Mode = Vector4.Zero;
        MarkGlow = false;
        _menuPass = true; // (menus and pictures: no ground under them)
        Send();
        _menuPass = false;
    }

    private static bool _menuPass;

    /// <summary>
    /// The material swatches (SurfaceThumbs): the classic light like any picture, but with the materials drawn at Medium at least
    /// whatever the setting, so a swatch shows its pattern; <c>false</c> puts the setting back. No GL work when the block can't be made.
    /// </summary>
    public static void Swatches(bool on)
    {
        if (!Init())
            return;
        _block.Mode = Vector4.Zero;
        MarkGlow = false;
        var keep = SurfaceLevel;
        if (on)
            SurfaceLevel = MathF.Max(keep, 1f);
        _menuPass = true;
        Send();
        _menuPass = false;
        SurfaceLevel = keep;
    }

    private static void Send()
    {
        _block.Surf.X = SurfaceLevel;
        _block.Surf.Z = Bevels ? 1f : 0f;
        _block.Surf.W = Contrast ? 1f : 0f;
        _block.Surf.Y = _lastMark = MarkGlow ? 1f : 0f;
        _block.Key = new Vector4(SunShadows.KeyLight, _eyeSky.X, _eyeSky.Y, 0f);
        if (SunShadows.Live && _block.Mode.X is < 1.5f or > 2.5f) // (not the first-person gun's probe pass, drawn in its own space)
        {
            _block.ShadowVP = SunShadows.Lookup;
            _block.ShadowC = new Vector4(SunShadows.Centre, SunShadows.NormalOffset);
            _block.ShadowQ = new Vector4(1f, SunShadows.TexelUv * 1.6f, SunShadows.DepthSign, SunShadows.DepthBias);
        }
        else
            _block.ShadowQ = Vector4.Zero;
        _shadowSent = _block.ShadowQ.X > 0f;
        if (WorldShadows.Live && _block.Mode.X is < 1.5f or > 2.5f)
        {
            _block.WorldVP = WorldShadows.Lookup;
            _block.WorldC = new Vector4(WorldShadows.Centre, WorldShadows.NormalOffset);
            _block.WorldQ = new Vector4(1f, WorldShadows.TexelUv * 1.2f, WorldShadows.DepthSign, WorldShadows.DepthBias);
        }
        else
            _block.WorldQ = Vector4.Zero;
        _worldSent = _block.WorldQ.X > 0f;
        if (RoomShade.Live)
        {
            for (var i = 0; i < RoomShade.Layers; i++)
                _block.RoomVP[i] = RoomShade.Lookup[i];
            _block.RoomC = new Vector4(RoomShade.Centre, RoomShade.NormalOffset);
            _block.RoomQ = new Vector4(1f, RoomShade.Floor, RoomShade.Probe ? 1f : 0f, RoomShade.SignedBias);
            for (var i = 0; i < RoomShade.Layers; i++)
                _block.RoomFarVP[i] = RoomShade.FarLookup[i];
            _block.RoomF = new Vector4(RoomShade.FarLive ? 1f : 0f, RoomShade.FarNormalOffset, RoomShade.FarSignedBias, RoomShade.NearLive ? 1f : 0f);
        }
        else
            _block.RoomQ = Vector4.Zero;
        _roomSent = _block.RoomQ.X > 0f;
        if (LampShadows.Live && _block.Mode.X is < 1.5f or > 2.5f)
        {
            for (var i = 0; i < LampShadows.MaxSlots * 3; i++)
                _block.LampRows[i] = LampShadows.Rows[i];
            _block.LampQ = new Vector4(1f, LampShadows.SignedBias, 1f / LampShadows.Store, LampShadows.NormalPerMetre);
            _block.LampP = new Vector4(LampShadows.TexelUv, RenderCaps.ReversedDepth ? 1f : 0f, 0f, 0f);
        }
        else
            _block.LampQ = Vector4.Zero;
        _lampSent = _block.LampQ.X > 0f;
        if (UnderSky.Live && !_menuPass) // (dark below ground: UnderSky.cs; Lighting.Glsl's UnderAt)
        {
            _block.UnderC = new Vector4(UnderSky.Centre, UnderSky.CentreAlt);
            _block.UnderE = new Vector4(UnderSky.East, 1f / UnderSky.Cell);
            _block.UnderN = new Vector4(UnderSky.North, UnderSky.Texels);
            _block.UnderU = new Vector4(UnderSky.Up, UnderSky.Bend);
            _block.UnderQ = new Vector4(1f, UnderSky.MaxRoof, _gunPass ? 1f : 0f, UnderSky.Eye);
        }
        else
            _block.UnderQ = Vector4.Zero;
        _underSent = _block.UnderQ.X > 0f;
        Native.glBindBuffer(GL_UNIFORM_BUFFER, _ubo);
        fixed (FrameBlock* p = &_block)
            Native.glBufferSubData(GL_UNIFORM_BUFFER, 0, sizeof(FrameBlock), p);
        Native.glBindBuffer(GL_UNIFORM_BUFFER, default);
        _lastMode = _block.Mode.X;
    }

    /// <summary>How far along its normal a pixel samples the grid (a little over half a cell, so a wall reads the air in front of it).</summary>
    public static float NormalOffset(LightBake bake) => bake.Cell * LightBake.NormalNudge;

    /// <summary>The same up and down (taller cells: a floor reads the air a little over half a cell above it).</summary>
    public static float NormalOffsetY(LightBake bake) => bake.CellY * LightBake.NormalNudge;

    /// <summary>Fills the world pass's block (no GL: the self-test runs it; no allocation). The lights themselves go to the storage buffer (<see cref="SendLights"/>).</summary>
    public static void Fill(ref FrameBlock b, LightBake? bake, double time, int dynamic, Vector4[] dynPos, Vector4[] dynCol, Vector4[]? dynSpot = null, Vector4[]? dynLine = null)
    {
        var n = Math.Min(dynamic, MaxDynamic);
        if (bake == null)
        {
            // An unlit map: the classic light, plus this frame's dynamic lights when there are any (mode 5: phase 7b's lamps on constructs, ConstructLamps.cs).
            b.Mode = n > 0 ? new Vector4(5f, PropAnim.ShaderTime(time), 0f, n) : Vector4.Zero;
            if (n == 0)
                return;
        }
        else
        {
            b.Mode = new Vector4(1f, PropAnim.ShaderTime(time), NormalOffset(bake), n);
            b.Origin = new Vector4(bake.Origin, NormalOffsetY(bake));
            b.Scale = new Vector4(1f / (bake.NX * bake.Cell), 1f / (bake.NY * bake.CellY), 1f / (bake.NZ * bake.Cell), 0f);
        }
    }

    /// <summary>
    /// The lamps at the eye for the first-person gun's pass (ConstructLamps.EyeLight, world <paramref name="dir"/>): Mode.Z 1 with
    /// the light in Origin and its way in camera space in Scale, which that pass reads no grid from (Lighting.Glsl's ProbeLamps).
    /// </summary>
    public static void FillProbeLamps(ref FrameBlock b, Vector3 light, Vector3 dir, Matrix4x4 view)
    {
        if (light.X + light.Y + light.Z <= 1e-4f)
        {
            b.Mode.Z = 0f;
            return;
        }
        var sum = light.X + light.Y + light.Z;
        var d = Vector3.TransformNormal(dir / sum, view); // (its length: how one-sided)
        b.Mode.Z = 1f;
        b.Origin = new Vector4(light, 0f);
        b.Scale = new Vector4(d, 0f);
    }

    /// <summary>Fills the first-person gun's block: one CPU sample of the grid at <paramref name="eye"/> (no GL, no allocation).</summary>
    public static void FillProbe(ref FrameBlock b, LightBake? bake, Vector3 eye, Matrix4x4 view, double time)
    {
        if (bake == null)
        {
            b.Mode = Vector4.Zero;
            return;
        }
        bake.Sample(eye, out var light, out var dir, out var sun);
        var d = Vector3.TransformNormal(new Vector3(dir.X, dir.Y, dir.Z), view); // world to camera space, as the gun's normals
        b.Mode = new Vector4(2f, PropAnim.ShaderTime(time), 0f, 0f);
        b.ProbeA = light;
        b.ProbeB = new Vector4(d, dir.W);
        b.ProbeC = sun; // (the gun flickers with the room)
    }
}
