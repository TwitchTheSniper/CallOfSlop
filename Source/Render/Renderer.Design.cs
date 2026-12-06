using System.Numerics;
using CallOfSlop.ShipDesigner;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// Ship design bodies (DesignParts.cs): a body's design elements as one merged, vertex-coloured triangle mesh in its frame (made by
/// ConstructRenderDesign.cs), drawn with the box shader's own fragment shader (<see cref="InstancedFragment"/>), so the sun, sky, fog and lamps
/// light it as they light the boxes round it. A vertex is its position, flat normal and colour (as the designer's sRGB, the way every box colour is given). Its triangles cast
/// into the sun shadows, the dark interiors and the lamp shadows as shapes (SunShadows.AddDesign).
/// </summary>
public sealed unsafe partial class Renderer
{
    /// <summary>One merged design mesh on the GPU.</summary>
    public sealed class DesignGpu
    {
        internal GlVertexArray Vao;
        internal GlBuffer Vbo;
        public int Count;
    }

    private GlProgram _designProgram, _designDepth;
    private bool _designReady, _designBroken;
    private MergeLoc _dLoc;
    private int _ddViewProj = -1, _ddBody = -1;

    // ---- A design body's baked room light (ShipLightBake.cs; Lighting.Glsl's ShipLight) --------------------------------------------

    /// <summary>The texture units of a ship's light grid (0-24 are taken: VideoFeeds.Unit, SheetUnit).</summary>
    private const int ShipUnitA = 25, ShipUnitB = 26, ShipUnitI = 27, ShipUnitS = 34; // (28-30 are the clouds', 31-33 taken: 33 is UnderSky's sampler2D, and a sampler3D on the same unit made Mesa refuse every design draw)

    /// <summary>A baked ship light grid on the GPU: its two 3D textures and where they lie in the body's rest frame.</summary>
    public sealed class ShipGridGpu
    {
        internal uint TexA, TexB, TexI, TexS;
        public Vector3 Origin, Cells, Atlas, SkyAtlas; // (the grid's low corner in the body's rest frame; its size in cells; the atlas's size in texels; the sky's atlas's)
        public int SkyX; // (the sky's atlas's bricks across)
        internal int FillSZ; // (the sky's atlas's layers sent so far)
        public int AtlasX, AtlasY; // (the atlas's bricks across and down)
        public float Cell;
        public long Bytes;
        public float Offset; // (how far off a surface its grid is read: a cell and a half)
        internal int FillZ; // (the atlas layers sent so far: BeginShipGrid, FillShipGrid)
        public bool Ready; // (all of it sent: drawn)
    }

    private int _dShipM = -1, _dShipQ = -1, _dShipN = -1, _dShipR = -1, _dShipS = -1, _dGlow = -1, _dHeatP = -1, _dHeatN = -1, _dHeatF = -1, _dWear = -1, _ddWear = -1, _dAnimT = -1, _ddAnimT = -1;
    private Vector3 _shipHeatP, _shipHeatN, _shipFlow;
    private CladWear _shipWear;

    /// <summary>A body's worn cladding as the design shaders take it (<see cref="Construct.CladWear"/>, its six sides).</summary>
    [System.Runtime.CompilerServices.InlineArray(6)]
    private struct CladWear
    {
        private float _first;
    }

    /// <summary>
    /// The design draws that follow show this reentry heat (ReentryHeat.cs: K on the +X, -X, +Y, -Y, +Z, -Z faces; null: none) along
    /// <paramref name="flow"/> (the body's frame), and this much of each side's cladding stripped (null: none).
    /// </summary>
    public void ShipHeat(float[]? faces, Vector3 flow, float[]? wear = null)
    {
        (_shipHeatP, _shipHeatN) = faces is { Length: 6 } f ? (new Vector3(f[0], f[2], f[4]), new Vector3(f[1], f[3], f[5])) : (Vector3.Zero, Vector3.Zero);
        _shipFlow = flow.LengthSquared() > 0.5f ? flow : Vector3.UnitZ;
        for (var k = 0; k < 6; k++)
            _shipWear[k] = wear is { Length: 6 } w ? w[k] : 0f;
    }

    /// <summary>
    /// GLSL shared by both design programs (so a plate is hidden in the depth pass exactly as in the lit one): is a vertex with this alpha
    /// (of 255) a cladding plate that heat has stripped? Its alpha is 100 + its side x 15 + its step (ConstructRenderDesign.CladAlpha).
    /// </summary>
    private const string StrippedGlsl = """
        uniform float uWear[6]; // how much of each side's cladding is gone (+X, -X, +Y, -Y, +Z, -Z: Construct.CladWear)
        bool Stripped(float ga)
        {
            if (ga < 99.5 || ga > 189.5)
                return false;
            int c = int(ga - 99.5);
            int face = c / 15;
            return uWear[face] * 16.0 > float(c - face * 15 + 1);
        }
        """;
    /// <summary>
    /// GLSL shared by both design programs: a moving vertex (DesignParts.AnimAlpha: hydroponics' leaves, water, bubbles and drips) moved
    /// and tinted by the designer's own <see cref="DesignAnim.Glsl"/>, alike in both passes (the depth pass tests equal).
    /// </summary>
    private const string AnimGlsl = """
        uniform float uAnimT; // DesignAnim.Time
        """ + DesignAnim.Glsl + """
        float AnimKind(float ga)
        {
            if (ga < 21.5 || ga > 35.5)
                return 0.0;
            return float((int(ga + 0.5) - 20) / 2);
        }
        float AnimZup(float ga) { return float((int(ga + 0.5) - 20) % 2); }
        vec3 AnimPos(vec3 p, float ga) { float k = AnimKind(ga); return k > 0.5 ? DesignAnimMove(p, k, AnimZup(ga), uAnimT) : p; }
        vec3 AnimCol(vec3 c, vec3 p, float ga) { return DesignAnimTint(c, p, AnimKind(ga), AnimZup(ga), uAnimT); }
        """;
    private Vector3[]? _shipGlow;
    private static readonly Vector3[] GlowOnes = [.. Enumerable.Repeat(Vector3.One, DesignParts.MaxLightGroups + 1)];

    /// <summary>The design draws that follow light their strips by these room switch glow groups (null: all lit as built).</summary>
    public void ShipGlow(Vector3[]? glow) => _shipGlow = glow;
    /// <summary>uShipQ's w: the floor of a baked sky's ambient (RoomShade.Floor, Sean 2026-12-02: 3% everywhere); under 0 with Dark interiors off (the sky's share left out: open everywhere, as RoomShade then is).</summary>
    private static float ShipSkyFloor => RoomShade.On ? RoomShade.Floor : -1f;
    private ShipGridGpu? _shipGrid;
    private Matrix4x4 _shipM;
    private float _shipStrength;

    /// <summary>
    /// A new GPU grid for baked grid <paramref name="g"/>: its textures made at their size with nothing in them (no copy: the audit of
    /// 2026-11-28 measured 9-22 ms frames sending a whole bake's 31 MB at once), filled a few layers a frame by <see cref="FillShipGrid"/>
    /// and drawn only once full. Null: none can be drawn here.
    /// </summary>
    public ShipGridGpu? BeginShipGrid(ShipLightBake.Grid g)
    {
        if (Recorder != null || !InitDesign())
            return null;
        var m = new ShipGridGpu { TexA = ShipTexture(true), TexB = ShipTexture(true), TexI = ShipTexture(false), TexS = ShipTexture(true) };
        int stx = g.SAX * ShipLightBake.Stored, sty = g.SAY * ShipLightBake.Stored, stz = g.SAZ * ShipLightBake.Stored;
        Native.glActiveTexture(GL_TEXTURE0 + ShipUnitS);
        Native.glBindTexture(GL_TEXTURE_3D, m.TexS);
        Native.glTexImage3D(GL_TEXTURE_3D, 0, (int)GL_R8_SNORM, stx, sty, stz, 0, GL_RED, GL_BYTE, null);
        (m.SkyAtlas, m.SkyX) = (new Vector3(stx, sty, stz), g.SAX);
        int tx = g.AX * ShipLightBake.Stored, ty = g.AY * ShipLightBake.Stored, tz = g.AZ * ShipLightBake.Stored;
        Native.glActiveTexture(GL_TEXTURE0 + ShipUnitA);
        Native.glBindTexture(GL_TEXTURE_3D, m.TexA);
        Native.glTexImage3D(GL_TEXTURE_3D, 0, (int)GL_RGB9_E5, tx, ty, tz, 0, GL_RGB, GL_UNSIGNED_INT_5_9_9_9_REV, null);
        Native.glActiveTexture(GL_TEXTURE0 + ShipUnitB);
        Native.glBindTexture(GL_TEXTURE_3D, m.TexB);
        Native.glTexImage3D(GL_TEXTURE_3D, 0, (int)GL_RGBA8_SNORM, tx, ty, tz, 0, GL_RGBA, GL_BYTE, null);
        Native.glActiveTexture(GL_TEXTURE0 + ShipUnitI);
        Native.glBindTexture(GL_TEXTURE_3D, m.TexI);
        Native.glTexImage3D(GL_TEXTURE_3D, 0, (int)GL_R32UI, g.BX, g.BY, g.BZ, 0, GL_RED_INTEGER, GL_UNSIGNED_INT, null);
        Native.glActiveTexture(GL_TEXTURE0);
        (m.Origin, m.Cells, m.Atlas, m.AtlasX, m.AtlasY, m.Cell) = (g.Origin, new Vector3(g.NX, g.NY, g.NZ), new Vector3(tx, ty, tz), g.AX, g.AY, g.Cell);
        (m.Bytes, m.Offset) = (g.Bytes, g.Cell * 1.5f);
        _shipGrid = null; // (bound again at the next draw)
        return m;
    }

    /// <summary>The next layers of <paramref name="g"/>'s atlas into <paramref name="m"/>, about <paramref name="bytes"/> of them; once all are in, its index too. True: it is full (and drawn).</summary>
    public bool FillShipGrid(ShipGridGpu m, ShipLightBake.Grid g, int bytes)
    {
        if (m.Ready || m.TexA == 0)
            return m.Ready;
        int tx = g.AX * ShipLightBake.Stored, ty = g.AY * ShipLightBake.Stored, tz = g.AZ * ShipLightBake.Stored;
        var layer = (long)tx * ty;
        var z1 = Math.Min(tz, m.FillZ + Math.Max(1, (int)(bytes / (layer * 8))));
        Native.glPixelStorei(GL_UNPACK_ALIGNMENT, 1);
        Native.glActiveTexture(GL_TEXTURE0 + ShipUnitA);
        Native.glBindTexture(GL_TEXTURE_3D, m.TexA);
        fixed (uint* a = g.Light)
            Native.glTexSubImage3D(GL_TEXTURE_3D, 0, 0, 0, m.FillZ, tx, ty, z1 - m.FillZ, GL_RGB, GL_UNSIGNED_INT_5_9_9_9_REV, a + m.FillZ * layer);
        Native.glActiveTexture(GL_TEXTURE0 + ShipUnitB);
        Native.glBindTexture(GL_TEXTURE_3D, m.TexB);
        fixed (sbyte* b = g.Dir)
            Native.glTexSubImage3D(GL_TEXTURE_3D, 0, 0, 0, m.FillZ, tx, ty, z1 - m.FillZ, GL_RGBA, GL_BYTE, b + m.FillZ * layer * 4);
        Native.glActiveTexture(GL_TEXTURE0);
        m.FillZ = z1;
        if (z1 < tz)
            return false;
        // Then the sky's atlas (a byte a cell), as many layers again.
        int stx = g.SAX * ShipLightBake.Stored, sty = g.SAY * ShipLightBake.Stored, stz = g.SAZ * ShipLightBake.Stored;
        if (m.FillSZ < stz)
        {
            var slayer = (long)stx * sty;
            var s1 = Math.Min(stz, m.FillSZ + Math.Max(1, (int)(bytes / slayer)));
            Native.glActiveTexture(GL_TEXTURE0 + ShipUnitS);
            Native.glBindTexture(GL_TEXTURE_3D, m.TexS);
            fixed (sbyte* sk = g.SkyAtlas)
                Native.glTexSubImage3D(GL_TEXTURE_3D, 0, 0, 0, m.FillSZ, stx, sty, s1 - m.FillSZ, GL_RED, GL_BYTE, sk + m.FillSZ * slayer);
            Native.glActiveTexture(GL_TEXTURE0);
            m.FillSZ = s1;
            if (s1 < stz)
                return false;
        }
        UploadShipIndex(m, g);
        m.Ready = true;
        _shipGrid = null;
        return true;
    }

    [ThreadStatic] private static uint[]? _brickLight;
    [ThreadStatic] private static sbyte[]? _brickDir, _brickSky;

    /// <summary>
    /// Atlas bricks <paramref name="slots"/> (a door's bake wrote them in <paramref name="g"/>), from <paramref name="at"/>, at most
    /// <paramref name="most"/> this call, each its own small copy (9^3 cells, 3.6 KB).
    /// </summary>
    public void UploadShipBricks(ShipGridGpu m, ShipLightBake.Grid g, List<int> slots, ref int at, int most)
    {
        if (m.TexA == 0)
        {
            at = slots.Count;
            return;
        }
        const int S = ShipLightBake.Stored;
        var light = _brickLight ??= new uint[S * S * S];
        var dir = _brickDir ??= new sbyte[S * S * S * 4];
        int tx = g.AX * S, ty = g.AY * S;
        Native.glPixelStorei(GL_UNPACK_ALIGNMENT, 1);
        for (var end = Math.Min(slots.Count, at + most); at < end; at++)
        {
            var slot = slots[at];
            if (slot < 0)
            {
                // (a brick of the sky's own atlas: ShipLightBake.Sky.cs)
                var k = ~slot;
                var sky = _brickSky ??= new sbyte[S * S * S];
                int stx = g.SAX * S, sty = g.SAY * S;
                int qx = k % g.SAX * S, qy = k / g.SAX % g.SAY * S, qz = k / (g.SAX * g.SAY) * S;
                for (var z = 0; z < S; z++)
                    for (var y = 0; y < S; y++)
                        Array.Copy(g.SkyAtlas, ((long)(qz + z) * sty + qy + y) * stx + qx, sky, (z * S + y) * S, S);
                Native.glActiveTexture(GL_TEXTURE0 + ShipUnitS);
                Native.glBindTexture(GL_TEXTURE_3D, m.TexS);
                fixed (sbyte* b = sky)
                    Native.glTexSubImage3D(GL_TEXTURE_3D, 0, qx, qy, qz, S, S, S, GL_RED, GL_BYTE, b);
                continue;
            }
            int sx = slot % g.AX * S, sy = slot / g.AX % g.AY * S, sz = slot / (g.AX * g.AY) * S;
            for (var z = 0; z < S; z++)
                for (var y = 0; y < S; y++)
                {
                    var t = (int)(((long)(sz + z) * ty + sy + y) * tx + sx);
                    Array.Copy(g.Light, t, light, (z * S + y) * S, S);
                    Array.Copy(g.Dir, t * 4, dir, (z * S + y) * S * 4, S * 4);
                }
            Native.glActiveTexture(GL_TEXTURE0 + ShipUnitA);
            Native.glBindTexture(GL_TEXTURE_3D, m.TexA);
            fixed (uint* a = light)
                Native.glTexSubImage3D(GL_TEXTURE_3D, 0, sx, sy, sz, S, S, S, GL_RGB, GL_UNSIGNED_INT_5_9_9_9_REV, a);
            Native.glActiveTexture(GL_TEXTURE0 + ShipUnitB);
            Native.glBindTexture(GL_TEXTURE_3D, m.TexB);
            fixed (sbyte* b = dir)
                Native.glTexSubImage3D(GL_TEXTURE_3D, 0, sx, sy, sz, S, S, S, GL_RGBA, GL_BYTE, b);
        }
        Native.glActiveTexture(GL_TEXTURE0);
        _shipGrid = null;
    }

    /// <summary>Grid <paramref name="g"/>'s index into <paramref name="m"/> (a brick per texel: 24,000 on the Zero Day, 97 KB).</summary>
    public void UploadShipIndex(ShipGridGpu m, ShipLightBake.Grid g)
    {
        if (m.TexI == 0)
            return;
        Native.glPixelStorei(GL_UNPACK_ALIGNMENT, 1);
        Native.glActiveTexture(GL_TEXTURE0 + ShipUnitI);
        Native.glBindTexture(GL_TEXTURE_3D, m.TexI);
        fixed (uint* i = g.Index)
            Native.glTexSubImage3D(GL_TEXTURE_3D, 0, 0, 0, 0, g.BX, g.BY, g.BZ, GL_RED_INTEGER, GL_UNSIGNED_INT, i);
        Native.glActiveTexture(GL_TEXTURE0);
        _shipGrid = null;
    }

    private static uint ShipTexture(bool linear)
    {
        GlTexture tex = default;
        Native.glGenTextures(1, &tex);
        Native.glActiveTexture(GL_TEXTURE0 + ShipUnitA);
        Native.glBindTexture(GL_TEXTURE_3D, tex.Id);
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_MIN_FILTER, (int)(linear ? GL_LINEAR : GL_NEAREST));
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_MAG_FILTER, (int)(linear ? GL_LINEAR : GL_NEAREST));
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_WRAP_R, (int)GL_CLAMP_TO_EDGE);
        Native.glActiveTexture(GL_TEXTURE0);
        return tex.Id;
    }

    /// <summary>Its textures go (on the render thread).</summary>
    public void FreeShipGrid(ShipGridGpu g)
    {
        if (g.TexA == 0)
            return;
        var t = stackalloc uint[4] { g.TexA, g.TexB, g.TexI, g.TexS };
        Native.glDeleteTextures(4, (GlTexture*)t);
        (g.TexA, g.TexB, g.TexI, g.TexS) = (0, 0, 0, 0);
        if (ReferenceEquals(_shipGrid, g))
            _shipGrid = null;
    }

    /// <summary>
    /// The design draws that follow are lit by <paramref name="grid"/> (null: none) laid in the body at <paramref name="body"/> (its world
    /// pose, not a moving part's: the light stays with the body), at the frame's lamp strength <paramref name="strength"/>.
    /// </summary>
    public void ShipGrid(ShipGridGpu? grid, in Matrix4x4 body, float strength)
    {
        _shipGrid = grid is { TexA: > 0, Ready: true } ? grid : null;
        if (_shipGrid is not { } g)
            return;
        Matrix4x4.Invert(body, out var inv);
        _shipM = inv * Matrix4x4.CreateTranslation(-g.Origin) * Matrix4x4.CreateScale(1f / g.Cell); // (world to cells)
        _shipStrength = strength;
        BindShipGrid(g);
    }

    private static void BindShipGrid(ShipGridGpu g)
    {
        Native.glActiveTexture(GL_TEXTURE0 + ShipUnitA);
        Native.glBindTexture(GL_TEXTURE_3D, g.TexA);
        Native.glActiveTexture(GL_TEXTURE0 + ShipUnitB);
        Native.glBindTexture(GL_TEXTURE_3D, g.TexB);
        Native.glActiveTexture(GL_TEXTURE0 + ShipUnitI);
        Native.glBindTexture(GL_TEXTURE_3D, g.TexI);
        Native.glActiveTexture(GL_TEXTURE0 + ShipUnitS);
        Native.glBindTexture(GL_TEXTURE_3D, g.TexS);
        Native.glActiveTexture(GL_TEXTURE0);
    }

    // ---- Queued solid design draws (one depth pass and one lit pass for every design body in view) --------------------------------

    /// <summary>A solid design mesh queued this frame: its mesh, its frame from the render origin, and the room light and glow it is lit by.</summary>
    private struct DesignDraw
    {
        public DesignGpu Mesh;
        public Matrix4x4 Frame, ShipM;
        public ShipGridGpu? Grid;
        public float Strength;
        public Vector3[]? Glow;
        public Vector3 HeatP, HeatN, Flow;
        public CladWear Wear;
    }

    private DesignDraw[] _designQueue = new DesignDraw[64];
    private int _designQueued;

    /// <summary>
    /// Queues a solid design mesh at <paramref name="frame"/>, lit by the grid and glow set now (<see cref="ShipGrid"/>, <see cref="ShipGlow"/>),
    /// for <see cref="FlushDesigns"/>: as <see cref="DrawDesign"/> with depthFirst, but every body's depth goes down in one pass and every body is
    /// lit in a second, so the programs and their shared uniforms are set twice a frame, not four times a mesh (the fleet bench, 2026-11-28:
    /// 16 still New Horizons cost 1.3 ms of CPU a frame drawn one by one, about 80 us a ship, with the GPU 0.4 ms).
    /// </summary>
    public void QueueDesign(DesignGpu m, in Matrix4x4 frame)
    {
        if (m.Count == 0 || m.Vao.Id == 0 || !_designReady)
            return;
        if (_designQueued == _designQueue.Length)
            Array.Resize(ref _designQueue, _designQueue.Length * 2); // (grows once to the most bodies seen, then never again)
        ref var d = ref _designQueue[_designQueued++];
        d.Mesh = m;
        d.Frame = FromOrigin(frame);
        d.Grid = _shipGrid;
        d.ShipM = _shipM;
        d.Strength = _shipStrength;
        d.Glow = _shipGlow;
        (d.HeatP, d.HeatN, d.Flow, d.Wear) = (_shipHeatP, _shipHeatN, _shipFlow, _shipWear);
    }

    /// <summary>Draws every design mesh queued since the last flush: all their depth, then all of them lit where nearest (<see cref="DrawDesign"/>'s depth-first, over all the bodies at once).</summary>
    public void FlushDesigns()
    {
        var n = _designQueued;
        if (n == 0)
            return;
        _designQueued = 0;
        if (_designDepth.Id != 0)
        {
            _designDepth.Use();
            var vp = _viewProjRel;
            Native.glUniformMatrix4fv(_ddViewProj, 1, false, &vp.M11);
            Native.glUniform1f(_ddAnimT, DesignAnim.Time(ConstructRender.Now));
            Native.glColorMask(false, false, false, false);
            for (var i = 0; i < n; i++)
            {
                ref var d = ref _designQueue[i];
                d.Mesh.Vao.Bind();
                fixed (Matrix4x4* f = &d.Frame)
                    Native.glUniformMatrix4fv(_ddBody, 1, false, &f->M11);
                if (_ddWear >= 0)
                    fixed (CladWear* cw = &d.Wear)
                        Native.glUniform1fv(_ddWear, 6, (float*)cw);
                Native.glDrawArrays(GL_TRIANGLES, 0, d.Mesh.Count);
            }
            Native.glColorMask(true, true, true, true);
        }
        MergedUniforms(_designProgram, in _dLoc);
        Native.glUniform1f(_dAnimT, DesignAnim.Time(ConstructRender.Now));
        ShipGridGpu? bound = null;
        var gridOn = -1; // (the grid uniforms as last set: -1 none yet, 0 off, 1 on)
        Vector3[]? glow = null;
        var glowSet = false;
        Vector3 heatP = default, heatN = default, flow = default;
        for (var i = 0; i < n; i++)
        {
            ref var d = ref _designQueue[i];
            d.Mesh.Vao.Bind();
            fixed (Matrix4x4* f = &d.Frame)
                Native.glUniformMatrix4fv(_dLoc.Body, 1, false, &f->M11);
            if (d.Grid is { TexA: > 0 } sg)
            {
                if (!ReferenceEquals(bound, sg))
                {
                    BindShipGrid(sg); // (the grids sent during the walk bound their own textures: each is bound again here)
                    bound = sg;
                }
                fixed (Matrix4x4* sm = &d.ShipM)
                    Native.glUniformMatrix4fv(_dShipM, 1, false, &sm->M11);
                Native.glUniform4f(_dShipQ, 1f, d.Strength, sg.Offset, ShipSkyFloor);
                Native.glUniform4f(_dShipN, sg.Cells.X, sg.Cells.Y, sg.Cells.Z, sg.AtlasX);
                Native.glUniform4f(_dShipR, sg.Atlas.X, sg.Atlas.Y, sg.Atlas.Z, sg.AtlasY);
                Native.glUniform4f(_dShipS, sg.SkyAtlas.X, sg.SkyAtlas.Y, sg.SkyAtlas.Z, sg.SkyX);
                gridOn = 1;
            }
            else if (gridOn != 0)
            {
                Native.glUniform4f(_dShipQ, 0f, 0f, 0f, 0f);
                gridOn = 0;
            }
            if (_dGlow >= 0 && (!glowSet || !ReferenceEquals(glow, d.Glow) || d.Glow != null))
            {
                (glow, glowSet) = (d.Glow, true); // (a body's glow array changes in place as its switches fade: set again for each body that has one)
                fixed (Vector3* g = d.Glow ?? GlowOnes)
                    Native.glUniform3fv(_dGlow, DesignParts.MaxLightGroups + 1, (float*)g);
            }
            if (_dHeatP >= 0 && (i == 0 || d.HeatP != heatP || d.HeatN != heatN || d.Flow != flow))
            {
                (heatP, heatN, flow) = (d.HeatP, d.HeatN, d.Flow);
                Native.glUniform3f(_dHeatP, heatP.X, heatP.Y, heatP.Z);
                Native.glUniform3f(_dHeatN, heatN.X, heatN.Y, heatN.Z);
                Native.glUniform4f(_dHeatF, flow.X, flow.Y, flow.Z, (float)(ConstructRender.Now % 1000.0));
            }
            if (_dWear >= 0)
                fixed (CladWear* cw = &d.Wear)
                    Native.glUniform1fv(_dWear, 6, (float*)cw);
            Native.glDrawArrays(GL_TRIANGLES, 0, d.Mesh.Count);
            PerfCounters.Draw(d.Mesh.Count);
            d.Mesh = null!;
            d.Grid = null;
            d.Glow = null;
        }
        _shipGrid = null; // (the textures bound here are not the renderer's idea of the bound grid)
        _program.Use();
        _vao.Bind();
    }

    /// <summary>
    /// The depth-only program of a design mesh's first pass (<see cref="DrawDesign"/>): the same position as the lit one (both
    /// <c>invariant</c>), no colour. Null (0) where it would not link: the mesh is then drawn lit alone, as before.
    /// </summary>
    private void MakeDesignDepth()
    {
        const string vs = """
            #version 460 core
            layout(location = 0) in vec3 aPos;
            layout(location = 2) in vec4 aCol;
            uniform mat4 uViewProj;
            uniform mat4 uBody;
            invariant gl_Position;
            """ + StrippedGlsl + AnimGlsl + """
            void main()
            {
                vec4 w = uBody * vec4(AnimPos(aPos, aCol.a * 255.0), 1.0);
                gl_Position = Stripped(aCol.a * 255.0) ? vec4(2.0, 2.0, 2.0, 1.0) : uViewProj * w; // (a stripped plate: off the screen, as in the lit pass)
            }
            """;
        const string fs = """
            #version 460 core
            void main() { }
            """;
        try
        {
            var v = CreateShader(GlShaderType.Vertex).SetSource(RenderCaps.Glsl(vs)).Compile();
            var f = CreateShader(GlShaderType.Fragment).SetSource(RenderCaps.Glsl(fs)).Compile();
            var program = CreateProgram();
            Native.glAttachShader(program, v);
            Native.glAttachShader(program, f);
            Native.glLinkProgram(program);
            int linked;
            Native.glGetProgramiv(program, GL_LINK_STATUS, &linked);
            v.Dispose();
            f.Dispose();
            if (linked == 0)
            {
                Console.WriteLine("[render] ship design depth pass off: it did not link");
                return;
            }
            GlDebug.Label(GL_PROGRAM, program.Id, "Renderer.designDepth");
            fixed (byte* p = "uViewProj\0"u8)
                _ddViewProj = Native.glGetUniformLocation(program, p);
            fixed (byte* p = "uBody\0"u8)
                _ddBody = Native.glGetUniformLocation(program, p);
            fixed (byte* p = "uWear\0"u8)
                _ddWear = Native.glGetUniformLocation(program, p);
            fixed (byte* p = "uAnimT\0"u8)
                _ddAnimT = Native.glGetUniformLocation(program, p);
            _designDepth = program;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[render] ship design depth pass off: {ex.Message}");
        }
    }

    private bool InitDesign()
    {
        if (_designReady || _designBroken)
            return _designReady;
        try
        {
            const string vsSrc = """
                #version 460 core
                layout(location = 0) in vec3 aPos;
                layout(location = 1) in vec3 aNormal;
                layout(location = 2) in vec4 aCol;
                uniform mat4 uViewProj;
                uniform mat4 uBody;
                uniform vec3 uOrigin;
                uniform vec3 uCam;
                uniform float uGlowAlpha;
                uniform vec3 uGlow[63]; // (each room light switch's glow group: its tint times its level; 0 always one: DesignParts.Switches.cs)
                uniform vec3 uHeatP;    // the reentry heat of the body's +X, +Y, +Z faces (K: ReentryHeat.cs)
                uniform vec3 uHeatN;    // ...and of its -X, -Y, -Z faces
                out float vHeatK;
                """ + StrippedGlsl + AnimGlsl + """
                out vec3 vWorld;
                out vec3 vRel;
                out vec3 vNormal;
                out vec3 vLocal;
                out vec3 vLocalN;
                flat out vec3 vSize;
                out vec3 vBody;
                flat out vec3 vBodyN;
                flat out vec3 vUpL;
                out vec4 vColorI;
                flat out float vModeI;
                flat out float vLayerI;
                invariant gl_Position; // (the depth pass below works it out the same, to the bit: DrawDesign)
                void main()
                {
                    float ga = aCol.a * 255.0;
                    vec4 w = uBody * vec4(AnimPos(aPos, ga), 1.0); // (a moving run: DesignAnim, as the depth pass moves it)
                    vRel = w.xyz;
                    vWorld = w.xyz + uOrigin;
                    vec3 n = mat3(uBody) * aNormal;
                    if (dot(n, uCam - vWorld) < 0.0)
                        n = -n; // (seen from its other side: lit as the side that faces the eye, as the designer's yard draws it)
                    vNormal = n;
                    vSize = vec3(1.0);
                    vLocal = aPos;
                    vLocalN = aNormal;
                    vBody = aPos;
                    vBodyN = aNormal;
                    vUpL = vec3(uBody[0].y, uBody[1].y, uBody[2].y);
                    bool skin = ga > 190.5 && ga < 191.5 || ga > 99.5 && ga < 189.5; // (the hull's skin (ConstructRenderDesign.SkinAlpha) and cladding (CladAlpha), drawn opaque)
                    vec3 np = max(aNormal, vec3(0.0)), nn = max(-aNormal, vec3(0.0));
                    vHeatK = skin ? dot(np * np, uHeatP) + dot(nn * nn, uHeatN) : 0.0; // (a face's share of each side by its normal)
                    vec4 base = skin ? vec4(aCol.rgb, 1.0) : AnimKind(ga) > 0.5 ? vec4(AnimCol(aCol.rgb, aPos, ga), 1.0) : aCol;
                    bool glow = ga > 191.5 && ga < 254.5; // (a lamp's face, DesignParts.GlowAlpha less its switch's group: unlit and bright, marked for the bloom as the merged boxes' glow is)
                    vec3 gl = glow ? uGlow[int(254.5 - ga)] : vec3(1.0);
                    bool lit = glow && max(gl.r, max(gl.g, gl.b)) > 0.02; // (its room's switch off: a pale diffuser, lit as any surface)
                    vModeI = lit ? 2.0 : 0.0;
                    vColorI = lit ? vec4(aCol.rgb * gl, uGlowAlpha) : glow ? vec4(aCol.rgb * 0.45, 1.0) : base; // (glass has its alpha: DesignParts.GlassAlpha, drawn blended in ConstructRender.DrawGlass; the rest is 1)
                    vLayerI = 0.0;
                    gl_Position = Stripped(ga) ? vec4(2.0, 2.0, 2.0, 1.0) : uViewProj * w; // (a plate heat has stripped: off the screen, as in the depth pass)
                }
                """;
            _designProgram = MakeMerged(vsSrc, out _dLoc, "#define SHIP_GRID\n#define HEAT_GLOW");
            int Loc(ReadOnlySpan<byte> name)
            {
                fixed (byte* p = name)
                    return Native.glGetUniformLocation(_designProgram, p);
            }
            (_dShipM, _dShipQ, _dShipN, _dShipR, _dShipS) = (Loc("uShipM\0"u8), Loc("uShipQ\0"u8), Loc("uShipN\0"u8), Loc("uShipR\0"u8), Loc("uShipS\0"u8));
            _dGlow = Loc("uGlow\0"u8);
            _dAnimT = Loc("uAnimT\0"u8);
            (_dHeatP, _dHeatN, _dHeatF, _dWear) = (Loc("uHeatP\0"u8), Loc("uHeatN\0"u8), Loc("uHeatF\0"u8), Loc("uWear\0"u8));
            Native.glUniform1i(Loc("uShipI\0"u8), ShipUnitI);
            Native.glUniform1i(Loc("uShipA\0"u8), ShipUnitA);
            Native.glUniform1i(Loc("uShipB\0"u8), ShipUnitB);
            Native.glUniform1i(Loc("uShipSky\0"u8), ShipUnitS);
            MakeDesignDepth();
            _program.Use();
            _vao.Bind();
            _designReady = true;
            Console.WriteLine("[render] ship design meshes ready");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[render] ship design meshes off: {ex.Message}");
            _designBroken = true;
            _program.Use();
            _vao.Bind();
        }
        return _designReady;
    }

    /// <summary>A merged design mesh to the GPU (positions, normals, packed colours), into <paramref name="into"/>'s buffers when it has them. Null: none can be drawn here.</summary>
    public DesignGpu? UploadDesign(DesignGpu? into, float[] pos, float[] normal, uint[] colour, int vertices)
    {
        if (Recorder != null || !InitDesign())
            return null;
        var m = into ?? new DesignGpu();
        if (m.Vao.Id == 0)
        {
            m.Vao = GenVertexArray();
            m.Vbo = GenBuffer();
            m.Vao.Bind();
            Native.glBindBuffer(GL_ARRAY_BUFFER, m.Vbo);
            const int stride = 7 * sizeof(float);
            Native.glVertexAttribPointer(0, 3, GL_FLOAT, false, stride, (void*)0);
            EnableVertexAttribArray(0);
            Native.glVertexAttribPointer(1, 3, GL_FLOAT, false, stride, (void*)(3 * sizeof(float)));
            EnableVertexAttribArray(1);
            Native.glVertexAttribPointer(2, 4, GL_UNSIGNED_BYTE, true, stride, (void*)(6 * sizeof(float)));
            EnableVertexAttribArray(2);
            GlDebug.Label(GL_VERTEX_ARRAY, m.Vao.Id, "Renderer.design");
        }
        var data = new float[Math.Max(1, vertices) * 7];
        for (var i = 0; i < vertices; i++)
        {
            data[i * 7] = pos[i * 3];
            data[i * 7 + 1] = pos[i * 3 + 1];
            data[i * 7 + 2] = pos[i * 3 + 2];
            data[i * 7 + 3] = normal[i * 3];
            data[i * 7 + 4] = normal[i * 3 + 1];
            data[i * 7 + 5] = normal[i * 3 + 2];
            data[i * 7 + 6] = BitConverter.UInt32BitsToSingle(colour[i]);
        }
        Native.glBindBuffer(GL_ARRAY_BUFFER, m.Vbo);
        fixed (float* p = data)
            Native.glBufferData(GL_ARRAY_BUFFER, data.Length * sizeof(float), p, GL_STATIC_DRAW);
        m.Count = vertices;
        Native.glBindBuffer(GL_ARRAY_BUFFER, _vbo);
        _vao.Bind();
        return m;
    }

    /// <summary>Vertices <paramref name="first"/> to <paramref name="first"/> + <paramref name="count"/> of <paramref name="m"/> drawn as nothing (zeroed: their triangles fold to a point), as a dented band's are once it is drawn on its own (ConstructRenderDents.cs).</summary>
    public void HideDesignRange(DesignGpu m, int first, int count)
    {
        if (m.Vao.Id == 0 || count <= 0 || first < 0 || first + count > m.Count)
            return;
        var zero = new float[count * 7];
        Native.glBindBuffer(GL_ARRAY_BUFFER, m.Vbo);
        fixed (float* p = zero)
            Native.glBufferSubData(GL_ARRAY_BUFFER, (nint)first * 7 * sizeof(float), zero.Length * sizeof(float), p);
        Native.glBindBuffer(GL_ARRAY_BUFFER, _vbo);
    }

    /// <summary>Its GPU buffers go (on the render thread).</summary>
    public void FreeDesign(DesignGpu m)
    {
        if (m.Vao.Id == 0)
            return;
        var b = m.Vbo;
        Native.glDeleteBuffers(1, &b);
        var a = m.Vao;
        Native.glDeleteVertexArrays(1, &a);
        m.Vao = default;
        m.Vbo = default;
        m.Count = 0;
    }

    /// <summary>
    /// Draws a merged design mesh at <paramref name="frame"/> (its body's pose; relative to the origin while <see cref="Relative"/>).
    /// <paramref name="depthFirst"/> (a solid mesh): its depth alone first, then lit where it is nearest, so each pixel is lit once.
    /// A design's mesh is in part order, the hull skin first and the rooms and their fittings inside it after, so from inside the
    /// ship every layer behind the nearest was lit too, with every lamp near (Karl, 2026-11-27: 60 fps aboard his Zero Day design
    /// with the GPU 10 ms a frame on it). The depth test passes on equal (LessEqual, GreaterEqual reversed), and both programs
    /// work the position out alike (<c>invariant</c>). Never for glass, which is blended over what is behind it.
    /// </summary>
    public void DrawDesign(DesignGpu m, in Matrix4x4 frame, bool depthFirst = false)
    {
        if (m.Count == 0 || m.Vao.Id == 0 || !_designReady)
            return;
        var f = FromOrigin(frame);
        m.Vao.Bind();
        if (depthFirst && _designDepth.Id != 0)
        {
            _designDepth.Use();
            var vp = _viewProjRel;
            Native.glUniformMatrix4fv(_ddViewProj, 1, false, &vp.M11);
            Native.glUniformMatrix4fv(_ddBody, 1, false, &f.M11);
            Native.glUniform1f(_ddAnimT, DesignAnim.Time(ConstructRender.Now));
            if (_ddWear >= 0)
                fixed (CladWear* cw = &_shipWear)
                    Native.glUniform1fv(_ddWear, 6, (float*)cw);
            Native.glColorMask(false, false, false, false);
            Native.glDrawArrays(GL_TRIANGLES, 0, m.Count);
            Native.glColorMask(true, true, true, true);
        }
        MergedUniforms(_designProgram, in _dLoc);
        Native.glUniformMatrix4fv(_dLoc.Body, 1, false, &f.M11);
        Native.glUniform1f(_dAnimT, DesignAnim.Time(ConstructRender.Now));
        if (_shipGrid is { } sg)
        {
            var sm = _shipM;
            Native.glUniformMatrix4fv(_dShipM, 1, false, &sm.M11);
            Native.glUniform4f(_dShipQ, 1f, _shipStrength, sg.Offset, ShipSkyFloor);
            Native.glUniform4f(_dShipN, sg.Cells.X, sg.Cells.Y, sg.Cells.Z, sg.AtlasX);
            Native.glUniform4f(_dShipR, sg.Atlas.X, sg.Atlas.Y, sg.Atlas.Z, sg.AtlasY);
            Native.glUniform4f(_dShipS, sg.SkyAtlas.X, sg.SkyAtlas.Y, sg.SkyAtlas.Z, sg.SkyX);
        }
        else
            Native.glUniform4f(_dShipQ, 0f, 0f, 0f, 0f);
        if (_dGlow >= 0)
            fixed (Vector3* g = _shipGlow ?? GlowOnes)
                Native.glUniform3fv(_dGlow, DesignParts.MaxLightGroups + 1, (float*)g);
        if (_dWear >= 0)
            fixed (CladWear* cw = &_shipWear)
                Native.glUniform1fv(_dWear, 6, (float*)cw);
        Native.glDrawArrays(GL_TRIANGLES, 0, m.Count);
        PerfCounters.Draw(m.Count);
        _program.Use();
        _vao.Bind();
    }
}
