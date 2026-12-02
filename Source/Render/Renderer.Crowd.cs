using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// The mass horde's crowd on the GPU (docs/sandbox/MASS-HORDE.md, "Rendering"): one instanced draw per level of detail.
/// Each rig (<see cref="CrowdRig"/>) is its boxes' cubes in one vertex buffer (each vertex knows its box), and its walk
/// cycle a float texture; per instance 16 bytes (<see cref="CrowdInstance"/>: position, yaw, walk phase, brightness,
/// the debug tint, held). The vertex shader reads the box's transform for the frame (texelFetch) and places it; the
/// fragment shader is the box shader's own (sun, sky, baked lighting, fog). Each level's stripes are
/// uploaded by orphaning and <c>glBufferSubData</c>, or with the <c>persistent</c> experiment copied into a persistently
/// mapped ring (<see cref="StreamRing"/>) and drawn with a base instance. Texture unit <see cref="CrowdAnimUnit"/> while it draws.
/// </summary>
public sealed unsafe partial class Renderer
{
    /// <summary>The crowd's animation texture unit (units 0-2, 5-7 and 12-14 are taken elsewhere).</summary>
    public const int CrowdAnimUnit = 9;

    private sealed class CrowdGl
    {
        public CrowdRig Rig = null!;
        public GlVertexArray Vao;
        public GlBuffer Mesh, Inst;
        public uint Tex;
        public int InstCapacity;
    }

    private CrowdGl[]? _crowd;
    private bool _crowdBroken;
    private GlProgram _crowdProgram;
    private int _cLocViewProj, _cLocCam, _cLocFog, _cLocFogRange, _cLocTex, _cLocAnim, _cLocFrames, _cLocDbgA, _cLocDbgB, _cLocBaseY, _cLocFrame, _cLocKindSkin, _cLocKindShirt, _cLocKindPants, _cLocKindSize;
    private readonly float[] _kSkin = new float[CrowdKinds.Max * 3], _kShirt = new float[CrowdKinds.Max * 3], _kPants = new float[CrowdKinds.Max * 3], _kSize = new float[CrowdKinds.Max * 2];
    private StreamRing? _crowdRing;
    private int _crowdRingGen = -1;

    /// <summary>The crowd's debug tier colours: crowd and held back.</summary>
    public static readonly Vector3 CrowdTierYellow = new(0.95f, 0.82f, 0.2f), CrowdTierOrange = new(1f, 0.45f, 0.1f);

    /// <summary>Draws this frame's crowd instances (one instanced draw per level of detail). Nothing headless.</summary>
    public void DrawCrowd(CrowdInstances inst)
    {
        if (Recorder != null || _crowdBroken || inst.Total == 0)
            return;
        if (_crowd == null && !InitCrowd())
            return;
        FlushBatch(); // (anything batched first: the order stays)
        _crowdProgram.Use();
        var vp = _viewProj;
        Native.glUniformMatrix4fv(_cLocViewProj, 1, false, &vp.M11);
        var cam = CameraPosition;
        Native.glUniform3f(_cLocCam, cam.X, cam.Y, cam.Z);
        Native.glUniform3f(_cLocFog, FogColor.X, FogColor.Y, FogColor.Z);
        Native.glUniform2f(_cLocFogRange, FogRange.X, FogRange.Y);
        Native.glUniform3f(_cLocDbgA, CrowdTierYellow.X, CrowdTierYellow.Y, CrowdTierYellow.Z);
        Native.glUniform3f(_cLocDbgB, CrowdTierOrange.X, CrowdTierOrange.Y, CrowdTierOrange.Z);
        Native.glUniform1f(_cLocBaseY, inst.BaseY);
        var frame = inst.Frame; // (a round world's crowd window to the world; identity on a flat map)
        Native.glUniformMatrix4fv(_cLocFrame, 1, false, &frame.M11);
        CrowdKindUniforms(inst.Kinds);
        var ring = RenderCaps.PersistentBuffers ? _crowdRing ??= new StreamRing(CrowdInstances.Bytes, 65536, "Renderer.crowdRing") : null;
        if (ring != null ? _crowdRingGen != ring.Generation : _crowdRingGen >= 0)
        {
            // (Which buffer the vertex arrays read instances from: the ring, or each level's own; --gl-bench flips it.)
            for (var lod = 0; lod < CrowdInstances.Lods; lod++)
            {
                _crowd![lod].Vao.Bind();
                Native.glBindBuffer(GL_ARRAY_BUFFER, ring != null ? ring.Buffer : _crowd[lod].Inst);
                CrowdInstanceAttribs();
            }
            _crowdRingGen = ring?.Generation ?? -1;
        }
        for (var lod = 0; lod < CrowdInstances.Lods; lod++)
        {
            var n = inst.Count[lod];
            if (n == 0)
                continue;
            var c = _crowd![lod];
            Native.glActiveTexture(GL_TEXTURE0 + CrowdAnimUnit);
            Native.glBindTexture(GL_TEXTURE_2D, c.Tex);
            Native.glUniform1f(_cLocFrames, c.Rig.Frames);
            c.Vao.Bind();
            var first = 0;
            if (ring != null)
            {
                // The persistent experiment: every stripe copied into this frame's segment of the mapped ring, drawn from its base.
                var dst = (byte*)ring.Reserve(n, out first);
                foreach (var st in inst.Stripes)
                {
                    var k = st.Count[lod];
                    if (k == 0)
                        continue;
                    var bytes = (long)k * CrowdInstances.Bytes;
                    fixed (CrowdInstance* p = st.Data[lod])
                        System.Buffer.MemoryCopy(p, dst, bytes, bytes);
                    dst += bytes;
                }
                Native.glDrawArraysInstancedBaseInstance(GL_TRIANGLES, 0, 36 * c.Rig.Boxes, n, (uint)first);
            }
            else
            {
                Native.glBindBuffer(GL_ARRAY_BUFFER, c.Inst);
                var total = n * CrowdInstances.Bytes;
                if (total > c.InstCapacity)
                    c.InstCapacity = Math.Max(total, c.InstCapacity * 2);
                Native.glBufferData(GL_ARRAY_BUFFER, c.InstCapacity, null, GL_STREAM_DRAW); // orphan
                var at = 0;
                foreach (var st in inst.Stripes)
                {
                    var k = st.Count[lod];
                    if (k == 0)
                        continue;
                    fixed (CrowdInstance* p = st.Data[lod])
                        Native.glBufferSubData(GL_ARRAY_BUFFER, at, k * CrowdInstances.Bytes, p);
                    at += k * CrowdInstances.Bytes;
                }
                Native.glDrawArraysInstanced(GL_TRIANGLES, 0, 36 * c.Rig.Boxes, n);
            }
            PerfCounters.Draw(36 * c.Rig.Boxes, n);
        }
        Native.glActiveTexture(GL_TEXTURE0);
        _program.Use();
        _vao.Bind();
    }

    /// <summary>The instance attributes (16 bytes, <see cref="CrowdInstance"/>) from the bound array buffer, into the bound vertex array.</summary>
    private static void CrowdInstanceAttribs()
    {
        const int istride = CrowdInstances.Bytes;
        Native.glVertexAttribPointer(3, 2, GL_FLOAT, false, istride, (void*)0);
        EnableVertexAttribArray(3);
        Native.glVertexAttribDivisor(3, 1);
        Native.glVertexAttribPointer(4, 2, GL_HALF_FLOAT, false, istride, (void*)8);
        EnableVertexAttribArray(4);
        Native.glVertexAttribDivisor(4, 1);
        Native.glVertexAttribPointer(5, 4, GL_UNSIGNED_BYTE, true, istride, (void*)12);
        EnableVertexAttribArray(5);
        Native.glVertexAttribDivisor(5, 1);
    }

    /// <summary>Each type slot's skin, shirt and trousers and its width and height (CrowdKinds): slot 0 is drawn as the rig was baked.</summary>
    private void CrowdKindUniforms(CrowdKinds k)
    {
        for (var s = 0; s < CrowdKinds.Max; s++)
        {
            var on = s < k.N;
            Vector3 a = on ? k.Skin[s] : CrowdRig.Skin, b = on ? k.Shirt[s] : CrowdRig.Shirt, c = on ? k.Pants[s] : CrowdRig.Pants;
            (_kSkin[s * 3], _kSkin[s * 3 + 1], _kSkin[s * 3 + 2]) = (a.X, a.Y, a.Z);
            (_kShirt[s * 3], _kShirt[s * 3 + 1], _kShirt[s * 3 + 2]) = (b.X, b.Y, b.Z);
            (_kPants[s * 3], _kPants[s * 3 + 1], _kPants[s * 3 + 2]) = (c.X, c.Y, c.Z);
            _kSize[s * 2] = on ? Math.Clamp(k.Width[s], 0.3f, 3f) : 1f;
            _kSize[s * 2 + 1] = on ? Math.Clamp(k.Height[s], 0.3f, 3f) : 1f;
        }
        fixed (float* p = _kSkin)
            Native.glUniform3fv(_cLocKindSkin, CrowdKinds.Max, p);
        fixed (float* p = _kShirt)
            Native.glUniform3fv(_cLocKindShirt, CrowdKinds.Max, p);
        fixed (float* p = _kPants)
            Native.glUniform3fv(_cLocKindPants, CrowdKinds.Max, p);
        fixed (float* p = _kSize)
            Native.glUniform2fv(_cLocKindSize, CrowdKinds.Max, p);
    }

    /// <summary>The crowd's vertex shader: a rig box placed for the instance's frame of the walk cycle.</summary>
    private const string CrowdVertexSrc = """
        #version 460 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNormal;
        layout(location = 2) in float aBox;
        layout(location = 3) in vec2 iXZ;
        layout(location = 4) in vec2 iYPhase;
        layout(location = 5) in vec4 iLook;
        uniform mat4 uViewProj;
        uniform sampler2D uAnim;
        uniform float uFrames;
        uniform float uBaseY;
        uniform mat4 uFrame; // the crowd's frame to the world (a round world's window; identity on a flat map)
        uniform vec3 uDbgA;
        uniform vec3 uDbgB;
        uniform vec3 uKindSkin[8]; // each type slot's colours and size (CrowdKinds; slot 0 the walker the rig was baked as)
        uniform vec3 uKindShirt[8];
        uniform vec3 uKindPants[8];
        uniform vec2 uKindSize[8];
        const vec3 RigSkin = vec3(0.36, 0.52, 0.3), RigShirt = vec3(0.33, 0.3, 0.26), RigPants = vec3(0.18, 0.2, 0.27);
        out vec3 vWorld;
        out vec3 vRel; // (the box shader's opening test: a crowd is never cut)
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
        void main()
        {
            // The frame: the gait (the whole part: walk, run, sprint; the rig's rows gait by gait, CrowdRig.Gaits) and the
            // cycle's phase (the fraction).
            int frames = int(uFrames);
            int gaits = max(textureSize(uAnim, 0).y / frames, 1);
            int gait = clamp(int(floor(iYPhase.y)), 0, gaits - 1);
            int frame = int(floor(fract(iYPhase.y) * uFrames)) % frames + gait * frames;
            int b = int(aBox + 0.5) * 4;
            vec4 r0 = texelFetch(uAnim, ivec2(b, frame), 0);
            vec4 r1 = texelFetch(uAnim, ivec2(b + 1, frame), 0);
            vec4 r2 = texelFetch(uAnim, ivec2(b + 2, frame), 0);
            vec4 r3 = texelFetch(uAnim, ivec2(b + 3, frame), 0);
            // Row vectors (System.Numerics): p * M.
            vec3 local = aPos.x * r0.xyz + aPos.y * r1.xyz + aPos.z * r2.xyz + r3.xyz;
            vec3 n = aNormal.x * r0.xyz + aNormal.y * r1.xyz + aNormal.z * r2.xyz;
            // Its type (the top four bits of the last byte; bit 3: held): its size against the walker's (from its feet).
            int bits = int(iLook.w * 255.0 + 0.5);
            int kind = (bits >> 4) & 7;
            bool held = (bits & 8) != 0;
            vec2 ks = uKindSize[kind];
            local *= vec3(ks.x, ks.y, ks.x);
            n = n / vec3(ks.x, ks.y, ks.x);
            float yaw = iLook.x * 6.28318531;
            float s = sin(yaw), c = cos(yaw);
            // Turned to its yaw (World.FlatForward: yaw 0 faces -z).
            vec3 w = vec3(local.x * c - local.z * s, local.y, local.x * s + local.z * c) + vec3(iXZ.x, iYPhase.x + uBaseY, iXZ.y);
            w = (uFrame * vec4(w, 1.0)).xyz;
            vWorld = w;
            vRel = w;
            vNormal = normalize(mat3(uFrame) * vec3(n.x * c - n.z * s, n.y, n.x * s + n.z * c));
            // The box's own frame, for the shared materials' patterns (the box shader's inputs, as Renderer's instanced
            // draw writes them): a crowd that leaves them out doesn't link, and nothing of it is drawn.
            vSize = vec3(length(r0.xyz), length(r1.xyz), length(r2.xyz));
            vLocal = aPos * vSize;
            vLocalN = aNormal;
            vBody = vLocal;
            vBodyN = aNormal;
            vUpL = vec3(0.0, 1.0, 0.0);
            float bright = iLook.y * 1.5;
            vec3 base = vec3(r0.w, r1.w, r2.w);
            if (kind > 0)
            {
                // The rig's skin, shirt and trousers boxes (each a shade of the walker's: ZombieAnim.Draw) take the type's in
                // the same shade; eyes, mouths and the rest stay.
                float fs = dot(base, RigSkin) / dot(RigSkin, RigSkin), ft = dot(base, RigShirt) / dot(RigShirt, RigShirt), fp = dot(base, RigPants) / dot(RigPants, RigPants);
                if (distance(base, RigSkin * fs) < 0.006) base = uKindSkin[kind] * fs;
                else if (distance(base, RigShirt * ft) < 0.006) base = uKindShirt[kind] * ft;
                else if (distance(base, RigPants * fp) < 0.006) base = uKindPants[kind] * fp;
            }
            vec3 col = base * bright;
            vColorI = vec4(mix(col, (held ? uDbgB : uDbgA) * bright, iLook.z), 1.0);
            vModeI = r3.w;
            vLayerI = 0.0;
            gl_Position = uViewProj * vec4(w, 1.0);
        }
        """;

    private bool InitCrowd()
    {
        try
        {
            var fsSrc = FragmentSrc.Replace("uniform vec4 uColor;", "in vec4 vColorI;\n#define uColor vColorI")
                .Replace("uniform float uMode;", "flat in float vModeI;\n#define uMode vModeI")
                .Replace("uniform float uLayer;", "flat in float vLayerI;\n#define uLayer vLayerI");
            var vs = CreateShader(GlShaderType.Vertex).SetSource(RenderCaps.Glsl(CrowdVertexSrc)).Compile();
            var fs = CreateShader(GlShaderType.Fragment).SetSource(RenderCaps.Glsl(fsSrc)).Compile();
            _crowdProgram = CreateProgram();
            Native.glAttachShader(_crowdProgram, vs);
            Native.glAttachShader(_crowdProgram, fs);
            Native.glLinkProgram(_crowdProgram);
            int linked;
            Native.glGetProgramiv(_crowdProgram, GL_LINK_STATUS, &linked);
            if (linked == 0)
            {
                var log = stackalloc byte[1024];
                int len;
                Native.glGetProgramInfoLog(_crowdProgram, 1024, &len, log);
                throw new InvalidOperationException("crowd shader link failed: " + System.Text.Encoding.ASCII.GetString(log, Math.Clamp(len, 0, 1024)).Trim());
            }
            vs.Dispose();
            fs.Dispose();
            Lighting.Upload(_crowdProgram);
            int Loc(ReadOnlySpan<byte> name)
            {
                fixed (byte* p = name)
                    return Native.glGetUniformLocation(_crowdProgram, p);
            }
            _cLocViewProj = Loc("uViewProj\0"u8);
            _cLocCam = Loc("uCam\0"u8);
            _cLocFog = Loc("uFog\0"u8);
            _cLocFogRange = Loc("uFogRange\0"u8);
            _cLocTex = Loc("uTex\0"u8);
            _cLocAnim = Loc("uAnim\0"u8);
            _cLocFrames = Loc("uFrames\0"u8);
            _cLocBaseY = Loc("uBaseY\0"u8);
            _cLocFrame = Loc("uFrame\0"u8);
            _cLocKindSkin = Loc("uKindSkin\0"u8);
            _cLocKindShirt = Loc("uKindShirt\0"u8);
            _cLocKindPants = Loc("uKindPants\0"u8);
            _cLocKindSize = Loc("uKindSize\0"u8);
            _cLocDbgA = Loc("uDbgA\0"u8);
            _cLocDbgB = Loc("uDbgB\0"u8);
            _crowdProgram.Use();
            Native.glUniform1i(_cLocTex, 0);
            Native.glUniform1i(_cLocAnim, CrowdAnimUnit);

            var cube = BuildCube(); // 36 vertices x (position, normal)
            _crowd = new CrowdGl[CrowdInstances.Lods];
            for (var lod = 0; lod < CrowdInstances.Lods; lod++)
            {
                var rig = CrowdRig.Bake(lod);
                var c = new CrowdGl { Rig = rig };
                // The rig's mesh: its boxes' cubes, each vertex with its box number.
                var mesh = new float[rig.Boxes * 36 * 7];
                for (var b = 0; b < rig.Boxes; b++)
                    for (var v = 0; v < 36; v++)
                    {
                        var o = (b * 36 + v) * 7;
                        for (var k = 0; k < 6; k++)
                            mesh[o + k] = cube[v * 6 + k];
                        mesh[o + 6] = b;
                    }
                c.Vao = GenVertexArray();
                c.Vao.Bind();
                c.Mesh = GenBuffer();
                Native.glBindBuffer(GL_ARRAY_BUFFER, c.Mesh);
                fixed (float* p = mesh)
                    Native.glBufferData(GL_ARRAY_BUFFER, mesh.Length * sizeof(float), p, GL_STATIC_DRAW);
                const int stride = 7 * sizeof(float);
                Native.glVertexAttribPointer(0, 3, GL_FLOAT, false, stride, (void*)0);
                EnableVertexAttribArray(0);
                Native.glVertexAttribPointer(1, 3, GL_FLOAT, false, stride, (void*)(3 * sizeof(float)));
                EnableVertexAttribArray(1);
                Native.glVertexAttribPointer(2, 1, GL_FLOAT, false, stride, (void*)(6 * sizeof(float)));
                EnableVertexAttribArray(2);
                c.Inst = GenBuffer();
                Native.glBindBuffer(GL_ARRAY_BUFFER, c.Inst);
                c.InstCapacity = 4096 * CrowdInstances.Bytes;
                Native.glBufferData(GL_ARRAY_BUFFER, c.InstCapacity, null, GL_STREAM_DRAW);
                CrowdInstanceAttribs();
                // The walk, run and sprint cycles: a float texture, a row per frame, gait by gait.
                GlTexture tex = default;
                Native.glGenTextures(1, &tex);
                c.Tex = tex.Id;
                Native.glActiveTexture(GL_TEXTURE0 + CrowdAnimUnit);
                Native.glBindTexture(GL_TEXTURE_2D, c.Tex);
                Native.glPixelStorei(GL_UNPACK_ALIGNMENT, 4);
                fixed (float* p = rig.Texels)
                    Native.glTexImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA32F, rig.Width, rig.Rows, 0, GL_RGBA, GL_FLOAT, p);
                Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST);
                Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_NEAREST);
                Native.glActiveTexture(GL_TEXTURE0);
                _crowd[lod] = c;
            }
            _program.Use();
            _vao.Bind();
            var err = (uint)Native.glGetError();
            if (err != 0)
                Console.WriteLine($"[render] GL error 0x{err:X} while setting up the crowd (continuing)");
            Console.WriteLine($"[render] crowd rigs ready: {string.Join(", ", _crowd.Select(c => $"{c.Rig.Name} {c.Rig.Boxes} boxes x {c.Rig.Frames} frames x {c.Rig.Gaits} gaits"))}");
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[render] crowd drawing off: {ex.Message}");
            _crowdBroken = true;
            _crowd = null;
            _program.Use();
            _vao.Bind();
            return false;
        }
    }
}
