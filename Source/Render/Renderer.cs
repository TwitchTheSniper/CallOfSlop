using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// Minimal OpenGL 3.3 renderer. Everything in the game is a coloured box: the room, the crates,
/// the players, the gun, the tracers and even the HUD.
/// Matrices are System.Numerics (row-vector, M = S * R * T) uploaded untransposed, which GLSL
/// reads as the transpose, so "uMVP * vec4(p, 1)" in the shader is correct.
/// </summary>
public sealed unsafe partial class Renderer
{
    private const string VertexSrc = """
        #version 460 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNormal;
        uniform mat4 uMVP;
        uniform mat4 uModel;
        uniform vec3 uOrigin; // the render origin (SetCameraAt): uModel and uMVP are relative to it, so far from the map's middle nothing shakes
        out vec3 vWorld;
        out vec3 vRel;         // the point from the render origin (a flush pod's opening: CutGlsl)
        out vec3 vNormal;
        out vec3 vLocal;       // the point in the box, metres from its middle (a material's detail stays on a moving part)
        out vec3 vLocalN;      // the box's own face normal
        flat out vec3 vSize;   // the box's size (a material's edge wear)
        out vec3 vBody;        // the point in the body (a material's detail texture runs on across boxes): this draw knows no body, so the box
        flat out vec3 vBodyN;
        flat out vec3 vUpL;    // the world's up in the box (a material's weather)
        void main()
        {
            vRel = (uModel * vec4(aPos, 1.0)).xyz;
            vWorld = vRel + uOrigin;
            vNormal = mat3(uModel) * aNormal;
            vSize = vec3(length(uModel[0].xyz), length(uModel[1].xyz), length(uModel[2].xyz));
            vLocal = aPos * vSize;
            vLocalN = aNormal;
            vBody = vLocal;
            vBodyN = aNormal;
            vUpL = vec3(uModel[0].y, uModel[1].y, uModel[2].y) / max(vSize, vec3(1e-6));
            gl_Position = uMVP * vec4(aPos, 1.0);
        }
        """;

    // uMode: 0 = lit, 1 = lit + world-space texture (layer uLayer of uTex), 2 = unlit (HUD, tracers, muzzle flash)
    // uLayer from Surfaces.FirstShaded up in mode 0: a shared material's row, with the box's wear in the fraction (Surfaces.Code).
    // Sun, ambient and fog come from Lighting.Glsl (shared with the foliage renderer).
    private static readonly string FragmentSrc = "#version 460 core\n" + Lighting.Glsl + Surfaces.Glsl + """

        in vec3 vWorld;
        in vec3 vRel;
        in vec3 vNormal;
        in vec3 vLocal;
        in vec3 vLocalN;
        flat in vec3 vSize;
        in vec3 vBody;
        #ifdef HEAT_GLOW
        in float vHeatK;      // a design's skin: its reentry heat (K over the air: ReentryHeat.cs)
        uniform vec4 uHeatF;  // the flow through the body's frame, and the time (s)
        uniform float uGlowAlpha;
        #endif
        flat in vec3 vBodyN;
        flat in vec3 vUpL;
        uniform vec4 uColor;
        uniform float uMode;
        uniform float uLayer;
        uniform sampler2DArray uTex;
        // Body blood (Source/Render/BodyBloodRender.cs): up to 8 marks on the body being drawn, each a sphere (centre,
        // radius) and (opacity, seed); uBloodN = 0 everywhere else. uBloodRot turns world offsets into the body's facing
        // so the ragged edges stay put on the body as it turns.
        uniform vec4 uBlood[16];
        uniform float uBloodN;
        uniform vec3 uBloodCol;
        uniform vec2 uBloodRot;
        out vec4 FragColor;
        // Openings (Renderer.Cuts.cs): only the CUTS variant of each box program has them (a discard costs early depth
        // testing, so the plain programs keep none). Up to CutMax boxes, three rows each taking a point from the render
        // origin into the box's unit cube; a box drawn with the cut mark (mode + 4 x code, code = first x 64 + count: its
        // body's own openings) is not drawn inside one of them: a flush pod's pocket.
        #ifdef CUTS
        uniform vec4 uCut[96];

        bool InCut(int code)
        {
            vec4 p = vec4(vRel, 1.0);
            int first = code / 64;
            int last = min(first + code - first * 64, 32);
            for (int i = first; i < last; i++)
            {
                vec3 q = vec3(dot(uCut[i * 3], p), dot(uCut[i * 3 + 1], p), dot(uCut[i * 3 + 2], p));
                if (max(abs(q.x), max(abs(q.y), abs(q.z))) < 1.0)
                    return true;
            }
            return false;
        }
        #endif

        float BloodHash(vec3 p)
        {
            p = fract(p * vec3(0.1031, 0.1030, 0.0973));
            p += dot(p, p.yxz + 33.33);
            return fract((p.x + p.y) * p.z);
        }

        vec3 Bleed(vec3 col)
        {
            float cover = 0.0, wet = 0.0;
            int n = int(uBloodN + 0.5);
            for (int i = 0; i < n; i++)
            {
                vec4 s = uBlood[i * 2];
                vec4 a = uBlood[i * 2 + 1];
                vec3 d = vWorld - s.xyz;
                float r = length(d) / s.w;
                if (r > 1.7)
                    continue;
                vec3 q = vec3(d.x * uBloodRot.x + d.z * uBloodRot.y, d.y, d.z * uBloodRot.x - d.x * uBloodRot.y); // into the body's facing
                vec3 cell = floor(q * 34.0) + a.y * 97.0;                // 3 cm blocks, the game's blocky look
                float h = BloodHash(cell);
                float blob = 1.0 - step(0.62 + 0.5 * h, r);              // ragged splat
                float drop = step(0.9, BloodHash(cell + 17.0)) * (1.0 - step(1.65, r)); // flecks around it
                float m = max(blob, drop) * a.x;
                cover = max(cover, m);
                wet = max(wet, (1.0 - clamp(r, 0.0, 1.0)) * a.x);
            }
            return mix(col, uBloodCol * (1.0 - 0.35 * wet), cover);     // darker where it pooled
        }

        void main()
        {
            float mode = uMode;
            if (mode > 3.5)
            {
                float code = floor(mode * 0.25);
                mode -= 4.0 * code;
        #ifdef CUTS
                if (InCut(int(code + 0.5)))
                    discard;
        #endif
            }
            vec3 col = uColor.rgb;
            if (mode > 1.5)
            {
                FragColor = uColor;
                return;
            }
            if (uBloodN > 0.5)
                col = Bleed(col);

            vec3 n = normalize(vNormal);
            if (mode > 0.5)
            {
                // Planar mapping in world space, one repeat per 2 m. Side faces keep "up" as v.
                vec2 uv = abs(n.y) > 0.5 ? vWorld.xz : (abs(n.x) > 0.5 ? vec2(vWorld.z, vWorld.y) : vec2(vWorld.x, vWorld.y));
                float t = texture(uTex, vec3(uv * 0.5, uLayer)).r;
                col *= t * 1.25;
            }

            // Hemisphere ambient + sun, plus a little rim light on the sides so box edges read.
            float rim = 0.12 * (1.0 - abs(n.y));
            if (uSurfQ.x > 0.5 && uLayer >= 7.0 && mode < 0.5) // a shared material (Surfaces.cs); Low, the rows of the old textures and everything else: the classic light
                col = SurfaceLit(col, n, vWorld, vRel, vLocal, vLocalN, vSize, uLayer, vBody, vBodyN, normalize(vUpL)) + col * rim * 0.5 * gLitAmb;
            else
                col = ApplyLightAt(col, n, 0.0, vWorld) + col * rim * gLitAmb;
            float outA = uColor.a;
        #ifdef HEAT_GLOW
            // Reentry heat on a ship design's skin (ReentryHeat.cs; vHeatK its heat in K): dull red to orange-white, in streaks along
            // the flow (uHeatF: the flow in the body's frame, w the time), marked for the bloom once it is bright.
            if (vHeatK > 550.0)
            {
                float k = smoothstep(550.0, 1500.0, vHeatK);
                vec3 f = uHeatF.xyz;
                vec3 s1 = normalize(cross(f, abs(f.x) < 0.9 ? vec3(1.0, 0.0, 0.0) : vec3(0.0, 1.0, 0.0)));
                vec3 s2 = cross(f, s1);
                // Smooth noise across the flow, stretched along it: streaks down the sides, a mottled glow on the face that meets it.
                vec3 q = vec3(dot(vBody, s1) * 2.2, dot(vBody, s2) * 2.2, dot(vBody, f) * 0.25 - uHeatF.w * 0.6);
                vec3 qi = floor(q), qf = fract(q);
                qf = qf * qf * (3.0 - 2.0 * qf);
                #define HH(o) fract(sin(dot(qi + o, vec3(12.9898, 78.233, 37.719))) * 43758.5453)
                float streak = mix(mix(mix(HH(vec3(0, 0, 0)), HH(vec3(1, 0, 0)), qf.x), mix(HH(vec3(0, 1, 0)), HH(vec3(1, 1, 0)), qf.x), qf.y),
                                   mix(mix(HH(vec3(0, 0, 1)), HH(vec3(1, 0, 1)), qf.x), mix(HH(vec3(0, 1, 1)), HH(vec3(1, 1, 1)), qf.x), qf.y), qf.z);
                #undef HH
                float flick = 0.9 + 0.1 * sin(uHeatF.w * 11.0 + streak * 6.2832);
                float s4 = streak * streak;
                float g = k * k * (0.3 + 2.6 * s4 * s4) * flick; // (a dull glow all over, bright thin streaks through it)
                col += mix(vec3(1.0, 0.16, 0.03), vec3(1.0, 0.62, 0.3), k) * (g * 3.0);
                if (g > 0.25)
                    outA = uGlowAlpha;
            }
        #endif
            // Distance haze towards the sky colour, so big maps fade out instead of ending abruptly.
            FragColor = vec4(ApplyFog(col, vWorld), outA);
        }
        """;

    private GlProgram _program;
    private GlVertexArray _vao;
    private GlBuffer _vbo;
    private int _locOrigin = -1;
    private int _locMvp, _locModel, _locColor, _locMode, _locLayer, _locTex, _locCam, _locFog, _locFogRange;
    private int _locBlood = -1, _locBloodN = -1, _locBloodCol = -1, _locBloodRot = -1;
    private bool _bloodOn;
    private uint _texture;

    private Matrix4x4 _viewProj = Matrix4x4.Identity, _viewProjRel = Matrix4x4.Identity;

    public void Init()
    {
        // --- Shaders -----------------------------------------------------------
        var vs = CreateShader(GlShaderType.Vertex).SetSource(RenderCaps.Glsl(VertexSrc)).Compile();
        var fs = CreateShader(GlShaderType.Fragment).SetSource(RenderCaps.Glsl(FragmentSrc)).Compile();

        _program = CreateProgram();
        Native.glAttachShader(_program, vs);
        Native.glAttachShader(_program, fs);
        Native.glLinkProgram(_program);
        GlDebug.Label(GL_PROGRAM, _program.Id, "Renderer");

        int linked;
        Native.glGetProgramiv(_program, GL_LINK_STATUS, &linked);
        if (linked == 0)
        {
            var log = stackalloc byte[2048];
            int len;
            Native.glGetProgramInfoLog(_program, 2048, &len, log);
            throw new InvalidOperationException(
                "Shader link failed: " + System.Text.Encoding.UTF8.GetString(log, Math.Max(len, 0))
            );
        }
        vs.Dispose();
        fs.Dispose();
        Lighting.Upload(_program);

        _locMvp = Uniform("uMVP\0"u8);
        _locModel = Uniform("uModel\0"u8);
        _locOrigin = Uniform("uOrigin\0"u8);
        _locColor = Uniform("uColor\0"u8);
        _locMode = Uniform("uMode\0"u8);
        _locLayer = Uniform("uLayer\0"u8);
        _locTex = Uniform("uTex\0"u8);
        _locCam = Uniform("uCam\0"u8);
        _locFog = Uniform("uFog\0"u8);
        _locFogRange = Uniform("uFogRange\0"u8);
        _locBlood = Uniform("uBlood\0"u8);
        _locBloodN = Uniform("uBloodN\0"u8);
        _locBloodCol = Uniform("uBloodCol\0"u8);
        _locBloodRot = Uniform("uBloodRot\0"u8); // uBloodN starts at 0 (uniforms default to zero)
        CreateTextures();

        // --- Unit cube (36 verts, position + normal) ----------------------------
        var verts = BuildCube();
        _vao = GenVertexArray();
        _vao.Bind();
        _vbo = GenBuffer();
        Native.glBindBuffer(GL_ARRAY_BUFFER, _vbo);
        fixed (float* p = verts)
            Native.glBufferData(GL_ARRAY_BUFFER, verts.Length * sizeof(float), p, GL_STATIC_DRAW);

        const int stride = 6 * sizeof(float);
        Native.glVertexAttribPointer(0, 3, GL_FLOAT, false, stride, (void*)0);
        EnableVertexAttribArray(0);
        Native.glVertexAttribPointer(1, 3, GL_FLOAT, false, stride, (void*)(3 * sizeof(float)));
        EnableVertexAttribArray(1);

        Enable(GlCapability.DepthTest);
        DepthFunc(GlFunc.LessEqual);
        if (RenderCaps.ReversedDepth)
        {
            // Reversed depth (RenderCaps.ReversedDepth, docs/render/DEPTH.md): clip depth 0..1, near at 1, nearer wins.
            Native.glClipControl(GL_LOWER_LEFT, GL_ZERO_TO_ONE);
            DepthFunc(GlFunc.GreaterEqual);
            Native.glClearDepth(0.0);
        }
        BlendDefault();
    }

    /// <summary>
    /// A projection as the GPU takes it: unchanged on the conventional path; reversed (near 1, far 0, clip depth 0..1)
    /// with <see cref="RenderCaps.ReversedDepth"/>. Worked in doubles: the far plane's coefficient is a small difference of
    /// numbers near 1, and the near plane's is exact.
    /// </summary>
    public static Matrix4x4 GpuProjection(in Matrix4x4 p)
    {
        if (!RenderCaps.ReversedDepth)
            return p;
        var r = p; // z' = (w - z) / 2: GL's -1..1 (near -1) becomes 1..0
        r.M13 = (float)(0.5 * ((double)p.M14 - p.M13));
        r.M23 = (float)(0.5 * ((double)p.M24 - p.M23));
        r.M33 = (float)(0.5 * ((double)p.M34 - p.M33));
        r.M43 = (float)(0.5 * ((double)p.M44 - p.M43));
        return r;
    }

    /// <summary>
    /// The near and far frustum planes from a view-projection's third and fourth columns (Gribb and Hartmann), for the
    /// depth convention <see cref="GpuProjection"/> gave it: GL's w + z and w - z, or reversed depth's w - z and z.
    /// </summary>
    public static void DepthPlanes(Vector4 c3, Vector4 c4, out Vector4 near, out Vector4 far)
    {
        if (RenderCaps.ReversedDepth)
        {
            near = c4 - c3;
            far = c3;
        }
        else
        {
            near = c4 + c3;
            far = c4 - c3;
        }
    }

    /// <summary>A polygon offset toward the camera when negative, as on the conventional path, whichever way depth runs.</summary>
    public static void PolygonOffset(float factor, float units)
    {
        if (RenderCaps.ReversedDepth)
            Native.glPolygonOffset(-factor, -units);
        else
            Native.glPolygonOffset(factor, units);
    }

    // ---- The scene target (reversed depth): the world is drawn here, with a 32-bit float depth buffer ----------------
    private GlFramebuffer _sceneFbo, _resolveFbo;
    private uint _sceneColor, _sceneDepth, _resolveTex;
    private int _sceneW, _sceneH, _sceneSamples = -1;
    private bool _sceneBroken;

    /// <summary>
    /// The framebuffer the frame's world goes to: the scene target between <see cref="BeginScene"/> and <see cref="Present"/>,
    /// else the window's. Passes that bind "the screen" again (PostFx) bind this.
    /// </summary>
    public static GlFramebuffer MainFbo { get; private set; }

    /// <summary>Is the scene target bound for this frame (a float depth buffer under the world)?</summary>
    public static bool SceneTargetOn => MainFbo.Id != 0;

    /// <summary>
    /// The main frame's world into the scene target (reversed depth only; the window's own depth buffer is 24-bit fixed,
    /// which reversed depth can't help). It has the window's samples (4x MSAA), so edges stay as smooth as drawn straight
    /// to the window. Call before <see cref="BeginFrame"/>; <see cref="Present"/> puts it in the window.
    /// </summary>
    public void BeginScene(int width, int height)
    {
        if (!RenderCaps.ReversedDepth || _sceneBroken || width <= 0 || height <= 0)
            return;
        if (_sceneSamples < 0)
        {
            int samples = 0, max = 0;
            Native.glBindFramebuffer(GL_FRAMEBUFFER, default);
            Native.glGetIntegerv(GL_SAMPLES, &samples);
            Native.glGetIntegerv(GL_MAX_SAMPLES, &max);
            _sceneSamples = Math.Clamp(samples, 0, Math.Max(max, 0));
        }
        if (_sceneFbo.Id == 0 || width != _sceneW || height != _sceneH)
        {
            if (_sceneFbo.Id == 0)
            {
                GlFramebuffer fb;
                Native.glGenFramebuffers(1, &fb);
                _sceneFbo = fb;
                Native.glGenFramebuffers(1, &fb);
                _resolveFbo = fb;
                GlRenderbuffer rb;
                Native.glGenRenderbuffers(1, &rb);
                _sceneColor = rb.Id;
                Native.glGenRenderbuffers(1, &rb);
                _sceneDepth = rb.Id;
                GlTexture tex;
                Native.glGenTextures(1, &tex);
                _resolveTex = tex.Id;
            }
            _sceneW = width;
            _sceneH = height;
            var n = _sceneSamples;
            Native.glBindRenderbuffer(GL_RENDERBUFFER, new GlRenderbuffer(_sceneColor));
            if (n > 0)
                Native.glRenderbufferStorageMultisample(GL_RENDERBUFFER, n, GL_RGBA8, width, height);
            else
                Native.glRenderbufferStorage(GL_RENDERBUFFER, GL_RGBA8, width, height);
            Native.glBindRenderbuffer(GL_RENDERBUFFER, new GlRenderbuffer(_sceneDepth));
            if (n > 0)
                Native.glRenderbufferStorageMultisample(GL_RENDERBUFFER, n, GL_DEPTH_COMPONENT32F, width, height);
            else
                Native.glRenderbufferStorage(GL_RENDERBUFFER, GL_DEPTH_COMPONENT32F, width, height);
            Native.glBindRenderbuffer(GL_RENDERBUFFER, default);
            Native.glBindFramebuffer(GL_FRAMEBUFFER, _sceneFbo);
            Native.glFramebufferRenderbuffer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_RENDERBUFFER, new GlRenderbuffer(_sceneColor));
            Native.glFramebufferRenderbuffer(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_RENDERBUFFER, new GlRenderbuffer(_sceneDepth));
            var status = Native.glCheckFramebufferStatus(GL_FRAMEBUFFER);
            // The resolve target: one sample, the same RGBA8, drawn into the window by a full-screen triangle (a blit may
            // not write a multisampled window).
            Native.glActiveTexture(GL_TEXTURE0);
            Native.glBindTexture(GL_TEXTURE_2D, _resolveTex);
            Native.glTexImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA8, width, height, 0, GL_RGBA, GL_UNSIGNED_BYTE, null);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_NEAREST);
            Native.glBindFramebuffer(GL_FRAMEBUFFER, _resolveFbo);
            Native.glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, _resolveTex, 0);
            var resolved = Native.glCheckFramebufferStatus(GL_FRAMEBUFFER);
            Native.glBindTexture(GL_TEXTURE_2D_ARRAY, _texture); // (the box shader's unit 0, as BeginFrame leaves it)
            Native.glBindFramebuffer(GL_FRAMEBUFFER, default);
            if (status != GL_FRAMEBUFFER_COMPLETE || resolved != GL_FRAMEBUFFER_COMPLETE)
            {
                Console.WriteLine($"[gl] the scene target is incomplete (0x{status:X}, resolve 0x{resolved:X}): the world draws to the window's 24-bit depth from now on");
                _sceneBroken = true; // (tried once: no retry, and no log line, every frame)
                return;
            }
            Console.WriteLine($"[gl] scene target {width}x{height}, {n} samples: RGBA8 + 32-bit float depth (reversed)");
        }
        Native.glBindFramebuffer(GL_FRAMEBUFFER, _sceneFbo);
        MainFbo = _sceneFbo;
    }

    /// <summary>The scene target's picture to the window, and the window bound again (nothing when no target is bound).</summary>
    public void Present()
    {
        if (!SceneTargetOn)
            return;
        if (_batching)
            FlushBatch();
        Native.glBindFramebuffer(GL_READ_FRAMEBUFFER, _sceneFbo);
        if (_sceneSamples <= 0)
        {
            Native.glBindFramebuffer(GL_DRAW_FRAMEBUFFER, default);
            Native.glBlitFramebuffer(0, 0, _sceneW, _sceneH, 0, 0, _sceneW, _sceneH, GL_COLOR_BUFFER_BIT, GL_NEAREST);
            Native.glBindFramebuffer(GL_FRAMEBUFFER, default);
        }
        else
        {
            Native.glBindFramebuffer(GL_DRAW_FRAMEBUFFER, _resolveFbo); // resolve the samples (same size, same RGBA8)
            Native.glBlitFramebuffer(0, 0, _sceneW, _sceneH, 0, 0, _sceneW, _sceneH, GL_COLOR_BUFFER_BIT, GL_NEAREST);
            Native.glBindFramebuffer(GL_FRAMEBUFFER, default);
            if (!PostFx.DrawFullScreen(_resolveTex, _sceneW, _sceneH))
                _sceneBroken = true; // (no way into the window: draw straight to it from the next frame)
            Viewport(0, 0, _sceneW, _sceneH);
            AfterFx();
            Native.glBindTexture(GL_TEXTURE_2D_ARRAY, _texture);
        }
        MainFbo = default;
    }

    /// <summary>Plain alpha blending that leaves the back buffer's alpha alone: that is the bloom's glow mark (PostFx.cs).</summary>
    public static void BlendDefault() => Native.glBlendFuncSeparate(GL_SRC_ALPHA, GL_ONE_MINUS_SRC_ALPHA, GL_ZERO, GL_ONE);

    /// <summary>Alpha blending that also marks what it draws as glowing, for the bloom (tracers, blasts).</summary>
    public static void BlendGlowing() => Native.glBlendFuncSeparate(GL_SRC_ALPHA, GL_ONE_MINUS_SRC_ALPHA, GL_ZERO, GL_ONE_MINUS_SRC_ALPHA);

    /// <summary>After a renderer that used its own state (Fx, PostFx): this one's shader, mesh and blending, as they were.</summary>
    public void AfterFx()
    {
        BlendDefault();
        _program.Use();
        _vao.Bind();
        Native.glActiveTexture(GL_TEXTURE0);
        if (_blendOn)
            Native.glEnable(GlCapability.Blend);
    }

    private int Uniform(ReadOnlySpan<byte> nameZ)
    {
        fixed (byte* p = nameZ)
            return Native.glGetUniformLocation(_program, p);
    }

    /// <summary>The height of the viewport last set (pixels): how big a pixel looks, for the sky's far bodies and ships.</summary>
    public int ViewportHeight { get; private set; } = 720;

    public void BeginFrame(int width, int height, Vector3 clear)
    {
        StreamRing.Frame++; // persistent instance rings move to their next segment
        ShipLightGpu.Pump(StreamRing.Frame); // a ship light bake's lamps on the GPU, a frame's share (ShipLightGpu.cs; once a frame, before any drawing)
        Viewport(0, 0, width, height);
        ViewportHeight = Math.Max(1, height);
        Native.glClearColor(clear.X, clear.Y, clear.Z, 1f);
        Clear(GlClearBit.Color | GlClearBit.Depth);
        _program.Use();
        _vao.Bind();
        Native.glActiveTexture(GL_TEXTURE0);
        Native.glBindTexture(GL_TEXTURE_2D_ARRAY, _texture);
        Native.glUniform1i(_locTex, 0);
        Enable(GlCapability.DepthTest);
        Native.glDisable(GlCapability.Blend);
        _blendOn = false;
        BlendDefault();
        LightGrid.Off(); // each frame starts with the classic light; the world pass turns a lit map's grid on (LightGrid.cs)
    }

    /// <summary>A scene pass inside a frame (a camera's picture, into a render target of that size): <see cref="BeginFrame"/> without starting a new frame.</summary>
    public void BeginPass(int width, int height, Vector3 clear)
    {
        var ring = StreamRing.Frame;
        BeginFrame(width, height, clear);
        StreamRing.Frame = ring;
    }

    public void SetCamera(Matrix4x4 view, Matrix4x4 proj) => SetCameraAt(Vector3.Zero, view, proj);

    /// <summary>
    /// The camera with a render origin (docs/space/SPACE.md, "Far from the middle"): <paramref name="viewFromOrigin"/> is the
    /// view as seen from a world placed with <paramref name="origin"/> at (0, 0, 0). The box shader then works in
    /// coordinates relative to the origin (<see cref="Draw"/> takes world matrices and moves them, or matrices relative to
    /// it while <see cref="Relative"/> is set), so a ship 150 km from the map's middle doesn't shake from float rounding.
    /// <see cref="ViewProj"/>, <see cref="View"/> and <see cref="CameraPosition"/> stay in world coordinates for the other
    /// renderers, whose far ground loses nothing that shows.
    /// </summary>
    /// <summary>The view from the render origin, as <see cref="SetCameraAt"/> was given it.</summary>
    public Matrix4x4 ViewRelative { get; private set; } = Matrix4x4.Identity;

    public void SetCameraAt(Vector3 origin, Matrix4x4 viewFromOrigin, Matrix4x4 proj)
    {
        ViewRelative = viewFromOrigin;
        if (_batching)
            FlushBatch();
        Origin = origin;
        Relative = false;
        proj = GpuProjection(proj); // (reversed depth: what the shaders take; CPU culling planes still hold, docs/render/DEPTH.md)
        _viewProjRel = viewFromOrigin * proj;
        var view = origin == Vector3.Zero ? viewFromOrigin : Matrix4x4.CreateTranslation(-origin) * viewFromOrigin;
        _viewProj = view * proj;
        View = view;
        Proj = proj;
        _program.Use(); // (its uniforms: a renderer drawn since may have left its own program bound, whose locations differ)
        if (Matrix4x4.Invert(viewFromOrigin, out var inv))
        {
            CameraPosition = origin + new Vector3(inv.M41, inv.M42, inv.M43);
            Native.glUniform3f(_locCam, CameraPosition.X, CameraPosition.Y, CameraPosition.Z);
        }
        Native.glUniform3f(_locOrigin, origin.X, origin.Y, origin.Z);
        LightGrid.NoteCamera(CameraPosition, view, proj); // (the dynamic lights' clusters are made for the camera of the world pass that follows)
    }

    /// <summary>The render origin of the last <see cref="SetCameraAt"/> (zero: none).</summary>
    public Vector3 Origin { get; private set; }

    /// <summary>
    /// While set, matrices given to <see cref="Draw"/> and <see cref="DrawBody"/> are relative to <see cref="Origin"/>
    /// already (a construct's body frame worked out from its position minus the origin: ConstructRender). Off after every
    /// <see cref="SetCameraAt"/>.
    /// </summary>
    public bool Relative;

    /// <summary>A matrix relative to <see cref="Origin"/> (moved unless it is one already).</summary>
    private Matrix4x4 FromOrigin(in Matrix4x4 m)
    {
        if (Relative || Origin == Vector3.Zero)
            return m;
        var r = m;
        r.M41 -= Origin.X;
        r.M42 -= Origin.Y;
        r.M43 -= Origin.Z;
        return r;
    }

    /// <summary>Distance fog towards <paramref name="color"/> between start and end metres (end &lt;= start: off).</summary>
    public void SetFog(Vector3 color, float start, float end)
    {
        FogColor = color;
        FogRange = new Vector2(start, end);
        _program.Use(); // (as in SetCameraAt: the box program's uniforms, whatever was drawn last)
        Native.glUniform3f(_locFog, color.X, color.Y, color.Z);
        Native.glUniform2f(_locFogRange, start, end);
    }

    // ---- State other renderers (foliage) share ----------------------------------------------

    /// <summary>The current view * projection matrix (row-vector convention, as uploaded).</summary>
    public Matrix4x4 ViewProj => _viewProj;

    /// <summary>The view-projection from the render origin (<see cref="Origin"/>), for geometry already relative to it.</summary>
    public Matrix4x4 ViewProjRelative => _viewProjRel;

    /// <summary>The view and projection matrices from the last <see cref="SetCamera"/> (the sky needs them apart).</summary>
    public Matrix4x4 View { get; private set; } = Matrix4x4.Identity;

    /// <inheritdoc cref="View"/>
    public Matrix4x4 Proj { get; private set; } = Matrix4x4.Identity;

    /// <summary>The camera position from the last <see cref="SetCamera"/>.</summary>
    public Vector3 CameraPosition { get; private set; }

    /// <summary>The fog colour and (start, end) range from the last <see cref="SetFog"/>.</summary>
    public Vector3 FogColor { get; private set; }

    public Vector2 FogRange { get; private set; }

    /// <summary>The surface texture array (see <see cref="Textures"/>), bound to texture unit 0 while drawing.</summary>
    public uint TextureArray => _texture;

    /// <summary>Re-binds this renderer's shader, cube mesh and texture array after another renderer used its own.</summary>
    // ---- Instanced batches -------------------------------------------------------------------------------

    /// <summary>Floats per batched box (the model matrix, the colour and alpha, the mode and the material layer), and boxes per instanced draw.</summary>
    public const int BatchFloats = 22, BatchMax = 4096;

    private readonly float[] _batch = new float[BatchMax * BatchFloats];
    private int _batchCount;
    private bool _batching, _batchBlended, _blendOn, _instReady, _instBroken;
    private int _batchDepth;
    private GlProgram _instProgram, _instCutProgram;
    private GlVertexArray _instVao;
    private GlBuffer _instVbo;
    private InstLoc _iLoc, _icLoc;

    /// <summary>An instanced box program's uniform locations (Cut: -1 in the plain one).</summary>
    private struct InstLoc
    {
        public int ViewProj, Body, Origin, Cam, Fog, FogRange, Cut;
    }

    /// <summary>The instanced box program, plain or with the openings (<c>CUTS</c>: Renderer.Cuts.cs); throws if it doesn't link.</summary>
    private GlProgram MakeInstanced(string vsSrc, bool cuts, out InstLoc loc)
    {
        var fsSrc = InstancedFragment(cuts);
        var vs = CreateShader(GlShaderType.Vertex).SetSource(RenderCaps.Glsl(vsSrc)).Compile();
        var fs = CreateShader(GlShaderType.Fragment).SetSource(RenderCaps.Glsl(fsSrc)).Compile();
        var program = CreateProgram();
        Native.glAttachShader(program, vs);
        Native.glAttachShader(program, fs);
        Native.glLinkProgram(program);
        GlDebug.Label(GL_PROGRAM, program.Id, cuts ? "Renderer.instCutProgram" : "Renderer.instProgram");
        int linked;
        Native.glGetProgramiv(program, GL_LINK_STATUS, &linked);
        if (linked == 0)
        {
            var log = stackalloc byte[2048];
            int len;
            Native.glGetProgramInfoLog(program, 2048, &len, log);
            throw new InvalidOperationException("instanced box shader link failed: " + System.Text.Encoding.UTF8.GetString(log, Math.Max(len, 0)));
        }
        vs.Dispose();
        fs.Dispose();
        Lighting.Upload(program); // the sun and sky like every scene shader (and their changes); (binds it)
        int Loc(ReadOnlySpan<byte> name)
        {
            fixed (byte* p = name)
                return Native.glGetUniformLocation(program, p);
        }
        loc = new InstLoc
        {
            ViewProj = Loc("uViewProj\0"u8), Body = Loc("uBody\0"u8), Origin = Loc("uOrigin\0"u8), Cam = Loc("uCam\0"u8),
            Fog = Loc("uFog\0"u8), FogRange = Loc("uFogRange\0"u8), Cut = cuts ? Loc("uCut\0"u8) : -1,
        };
        Native.glUniform1i(Loc("uTex\0"u8), 0);
        return program;
    }

    /// <summary>The box fragment shader with its per-draw look from per-instance inputs (the instanced, merged and crowd programs), with or without the openings.</summary>
    private static string InstancedFragment(bool cuts)
    {
        var src = FragmentSrc.Replace("uniform vec4 uColor;", "in vec4 vColorI;\n#define uColor vColorI")
            .Replace("uniform float uMode;", "flat in float vModeI;\n#define uMode vModeI")
            .Replace("uniform float uLayer;", "flat in float vLayerI;\n#define uLayer vLayerI");
        return cuts ? src.Replace("#version 460 core\n", "#version 460 core\n#define CUTS\n") : src;
    }

    /// <summary>Instanced draws and the boxes in them since the last read (the smoke test's zombie line).</summary>
    public int BatchDraws, BatchBoxes;

    /// <summary>
    /// Until <see cref="EndBatch"/>, opaque <see cref="Draw"/> calls (no blood, no blending) are collected and drawn as
    /// one instanced draw per <see cref="BatchMax"/> boxes with the same shader maths (an instanced copy of the box
    /// shader). A blended box or blood flushes the batch first, so what can show the order keeps it; a contoured box goes
    /// straight out past the batch, which the depth buffer doesn't mind. Used for a zombie horde and the constructs:
    /// hundreds of bodies of a dozen boxes each. With <paramref name="blended"/> (blending on before this call) the boxes
    /// are blended too, in the order given (the tracers). Batches nest: the outermost one's end draws. Nothing happens
    /// headless (recording) or if the instanced shader couldn't be made.
    /// </summary>
    public void BeginBatch(bool blended = false)
    {
        if (Recorder != null || _instBroken)
            return;
        if (_batching)
        {
            _batchDepth++;
            return;
        }
        if (!_instReady && !InitInstanced())
            return;
        _batching = true;
        _batchBlended = blended;
        _batchDepth = 1;
        _batchCount = 0;
    }

    /// <summary>Draws what the batch collected and goes back to drawing each box at once.</summary>
    public void EndBatch()
    {
        if (!_batching || --_batchDepth > 0)
            return;
        FlushBatch();
        _batching = false;
    }

    private void FlushBatch()
    {
        if (_batchCount > 0)
            FlushInstances(_batch, ref _batchCount, _instProgram, in _iLoc);
        if (_cutBatchCount > 0)
            FlushInstances(_cutBatch, ref _cutBatchCount, _instCutProgram, in _icLoc); // (boxes round flush pods' pockets: Renderer.Cuts.cs)
    }

    /// <summary>The per-draw uniforms of an instanced box program: this frame's camera, fog and (the cut variant) openings.</summary>
    private void InstanceUniforms(GlProgram program, in InstLoc loc)
    {
        program.Use();
        var vp = _viewProjRel;
        Native.glUniformMatrix4fv(loc.ViewProj, 1, false, &vp.M11);
        Native.glUniform3f(loc.Origin, Origin.X, Origin.Y, Origin.Z);
        var identity = Matrix4x4.Identity;
        Native.glUniformMatrix4fv(loc.Body, 1, false, &identity.M11);
        var cam = CameraPosition;
        Native.glUniform3f(loc.Cam, cam.X, cam.Y, cam.Z);
        Native.glUniform3f(loc.Fog, FogColor.X, FogColor.Y, FogColor.Z);
        Native.glUniform2f(loc.FogRange, FogRange.X, FogRange.Y);
        if (loc.Cut >= 0)
            PushCuts(loc.Cut, ref _cutInst);
    }

    private void FlushInstances(float[] data, ref int count, GlProgram program, in InstLoc loc)
    {
        InstanceUniforms(program, in loc);
        PerfCounters.Draw(36, count); // the perf window's counters (Source/Perf/PerfCounters.cs)
        if (RenderCaps.PersistentBuffers && Ring() is { } ring)
        {
            // The persistent experiment: straight into this frame's segment of the persistent ring, drawn from its base instance
            // (written first: a write can grow the ring, and the VAO must point at the buffer it ended up in).
            int first;
            fixed (float* p = data)
                first = ring.Write(p, count, BatchFloats);
            RingVao(ring);
            Native.glDrawArraysInstancedBaseInstance(GL_TRIANGLES, 0, 36, count, (uint)first);
        }
        else
        {
            _instVao.Bind();
            Native.glBindBuffer(GL_ARRAY_BUFFER, _instVbo);
            Native.glBufferData(GL_ARRAY_BUFFER, data.Length * sizeof(float), null, GL_STREAM_DRAW); // orphan: no stall on the last copy
            fixed (float* p = data)
                Native.glBufferSubData(GL_ARRAY_BUFFER, 0, count * BatchFloats * sizeof(float), p);
            Native.glDrawArraysInstanced(GL_TRIANGLES, 0, 36, count);
        }
        BatchDraws++;
        BatchBoxes += count;
        count = 0;
        _program.Use();
        _vao.Bind();
    }

    /// <summary>While set, what is drawn opaque and unlit (mode 2: a lit lamp, a glowing box) marks the back buffer's alpha for the bloom (PostFx.cs).</summary>
    public bool MarkGlow;

    private StreamRing? _ring;
    private GlVertexArray _ringVao;
    private int _ringGen = -1;
    private bool _ringBroken;

    /// <summary>The persistent instance ring (made on first use), or null if it can't be made (then the batch takes the orphaned buffer).</summary>
    private StreamRing? Ring()
    {
        if (_ringBroken)
            return null;
        try
        {
            return _ring ??= new StreamRing(BatchFloats * sizeof(float), BatchMax * 2, "Renderer.batchRing");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[render] persistent instance ring off: {ex.Message}");
            _ringBroken = true;
            return null;
        }
    }

    /// <summary>Binds the ring's VAO, made or re-pointed when the ring was (re)made.</summary>
    private void RingVao(StreamRing ring)
    {
        if (_ringVao.Id == 0)
        {
            _ringVao = GenVertexArray();
            GlDebug.Label(GL_VERTEX_ARRAY, _ringVao.Id, "Renderer.batchRing");
        }
        _ringVao.Bind();
        if (_ringGen != ring.Generation)
        {
            BoxInstanceAttributes(ring.Buffer);
            _ringGen = ring.Generation;
        }
    }

    /// <summary>The instanced box VAO's attributes: the cube from the box buffer, the instances from <paramref name="instances"/> (bound VAO).</summary>
    private void BoxInstanceAttributes(GlBuffer instances)
    {
        Native.glBindBuffer(GL_ARRAY_BUFFER, _vbo);
        const int stride = 6 * sizeof(float);
        Native.glVertexAttribPointer(0, 3, GL_FLOAT, false, stride, (void*)0);
        EnableVertexAttribArray(0);
        Native.glVertexAttribPointer(1, 3, GL_FLOAT, false, stride, (void*)(3 * sizeof(float)));
        EnableVertexAttribArray(1);
        Native.glBindBuffer(GL_ARRAY_BUFFER, instances);
        const int istride = BatchFloats * sizeof(float);
        for (uint a = 0; a < 5; a++)
        {
            Native.glVertexAttribPointer(2 + a, 4, GL_FLOAT, false, istride, (void*)(a * 4 * sizeof(float)));
            EnableVertexAttribArray(2 + a);
            Native.glVertexAttribDivisor(2 + a, 1);
        }
        Native.glVertexAttribPointer(7, 2, GL_FLOAT, false, istride, (void*)(20 * sizeof(float)));
        EnableVertexAttribArray(7);
        Native.glVertexAttribDivisor(7, 1);
    }

    private bool InitInstanced()
    {
        try
        {
            const string vsSrc = """
                #version 460 core
                layout(location = 0) in vec3 aPos;
                layout(location = 1) in vec3 aNormal;
                layout(location = 2) in vec4 iM0;
                layout(location = 3) in vec4 iM1;
                layout(location = 4) in vec4 iM2;
                layout(location = 5) in vec4 iM3;
                layout(location = 6) in vec4 iColor;
                layout(location = 7) in vec2 iModeLayer;
                uniform mat4 uViewProj;
                uniform mat4 uBody;
                uniform vec3 uOrigin;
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
                void main()
                {
                    mat4 inst = mat4(iM0, iM1, iM2, iM3);
                    mat4 model = uBody * inst;
                    vec4 w = model * vec4(aPos, 1.0);
                    vRel = w.xyz;
                    vWorld = w.xyz + uOrigin;
                    vNormal = mat3(model) * aNormal;
                    vSize = vec3(length(iM0.xyz), length(iM1.xyz), length(iM2.xyz));
                    vLocal = aPos * vSize;
                    vLocalN = aNormal;
                    // (the batch's instances are world matrices from the render origin, not body ones: a moving or far box would
                    // slide through its texture, so this path maps in the box, as a lone draw does; merged bodies map in the body)
                    vBody = vLocal;
                    vBodyN = aNormal;
                    vUpL = vec3(model[0].y, model[1].y, model[2].y) / max(vSize, vec3(1e-6));
                    vColorI = iColor;
                    vModeI = iModeLayer.x;
                    vLayerI = iModeLayer.y;
                    gl_Position = uViewProj * w;
                }
                """;
            // The box shader's own fragment code, with the per-draw uniforms coming from the instance instead; and its
            // variant with the openings (Renderer.Cuts.cs), for the boxes round flush pods alone.
            _instProgram = MakeInstanced(vsSrc, false, out _iLoc);
            _instCutProgram = MakeInstanced(vsSrc, true, out _icLoc);

            _instVao = GenVertexArray();
            _instVao.Bind();
            GlDebug.Label(GL_VERTEX_ARRAY, _instVao.Id, "Renderer.batch");
            _instVbo = GenBuffer();
            Native.glBindBuffer(GL_ARRAY_BUFFER, _instVbo);
            Native.glBufferData(GL_ARRAY_BUFFER, _batch.Length * sizeof(float), null, GL_STREAM_DRAW);
            GlDebug.Label(GL_BUFFER, _instVbo.Id, "Renderer.batch");
            BoxInstanceAttributes(_instVbo);
            _program.Use();
            _vao.Bind();
            var err = GlDebug.Error();
            if (err != 0)
                Console.WriteLine($"[render] GL error 0x{err:X} while setting up the instanced boxes (continuing)");
            Console.WriteLine($"[render] instanced boxes ready ({BatchMax} a draw)");
            _instReady = true;
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[render] instanced boxes off (one draw each): {ex.Message}");
            _instBroken = true;
            _program.Use();
            _vao.Bind();
            return false;
        }
    }

    public void Rebind()
    {
        _program.Use();
        _vao.Bind();
        Native.glActiveTexture(GL_TEXTURE0);
        Native.glBindTexture(GL_TEXTURE_2D_ARRAY, _texture);
    }

    public void ClearDepthBuffer()
    {
        if (_batching)
            FlushBatch();
        Clear(GlClearBit.Depth);
    }

    /// <summary>Restrict drawing to a rectangle of the framebuffer (pixels, origin bottom-left).</summary>
    public void SetViewport(int x, int y, int w, int h)
    {
        ViewportHeight = Math.Max(1, h);
        Viewport(x, y, Math.Max(1, w), ViewportHeight);
    }

    public void SetDepthTest(bool on)
    {
        if (_batching)
            FlushBatch();
        if (on)
            Enable(GlCapability.DepthTest);
        else
            Native.glDisable(GlCapability.DepthTest);
    }

    /// <summary>Turn depth writes off for soft transparent things like smoke.</summary>
    public void SetDepthWrite(bool on)
    {
        if (Recorder != null)
            Recorder.SetDepthWrite(on);
        else
            DepthMask(on);
    }

    /// <summary>
    /// Self-test hook: while set, <see cref="Draw"/>, <see cref="SetBlend"/> and <see cref="SetDepthWrite"/> report to it
    /// instead of calling OpenGL, so draw code can be checked headlessly (see Source/Scene).
    /// </summary>
    public IDrawRecorder? Recorder;

    public void SetBlend(bool on)
    {
        if (Recorder != null)
        {
            Recorder.SetBlend(on);
            return;
        }
        if (_batching)
            FlushBatch();
        _blendOn = on;
        if (on)
            Enable(GlCapability.Blend);
        else
            Native.glDisable(GlCapability.Blend);
    }

    /// <summary>
    /// Body blood for the next draws (one body): <paramref name="marks"/> marks, two vec4s each in <paramref name="data"/>
    /// (centre + radius, opacity + seed), painted in <paramref name="color"/> on whatever lit box surface they touch; the
    /// offsets are turned by <paramref name="yaw"/> so the pattern rides with the body. No extra draw calls: the body's own
    /// boxes paint it in the fragment shader. <see cref="ClearBlood"/> after the body. Does nothing headless or recording.
    /// </summary>
    public void SetBlood(ReadOnlySpan<Vector4> data, int marks, Vector3 color, float yaw)
    {
        if (Recorder != null || _locBloodN < 0 || marks <= 0)
            return;
        if (_batching)
            FlushBatch();
        marks = Math.Min(marks, Math.Min(8, data.Length / 2));
        float c = MathF.Cos(yaw), sn = MathF.Sin(yaw);
        fixed (Vector4* p = data)
        {
            if (Native.glProgramUniform4fv != null && Native.glProgramUniform1f != null && Native.glProgramUniform3f != null && Native.glProgramUniform2f != null)
            {
                // Straight into this renderer's program, whichever program is bound.
                Native.glProgramUniform4fv(_program, _locBlood, marks * 2, (float*)p);
                Native.glProgramUniform1f(_program, _locBloodN, marks);
                Native.glProgramUniform3f(_program, _locBloodCol, color.X, color.Y, color.Z);
                Native.glProgramUniform2f(_program, _locBloodRot, c, sn);
            }
            else
            {
                _program.Use();
                Native.glUniform4fv(_locBlood, marks * 2, (float*)p);
                Native.glUniform1f(_locBloodN, marks);
                Native.glUniform3f(_locBloodCol, color.X, color.Y, color.Z);
                Native.glUniform2f(_locBloodRot, c, sn);
            }
        }
        _bloodOn = true;
    }

    /// <summary>No body blood on the next draws (cheap when none was set).</summary>
    public void ClearBlood()
    {
        if (!_bloodOn)
            return;
        _bloodOn = false;
        if (Native.glProgramUniform1f != null)
            Native.glProgramUniform1f(_program, _locBloodN, 0f);
        else
        {
            _program.Use();
            Native.glUniform1f(_locBloodN, 0f);
        }
    }

    /// <summary>Draws the unit cube transformed by <paramref name="model"/>.</summary>
    /// <summary>
    /// A planet map: an extra transform applied after every <see cref="Draw"/>'s model matrix while set (see
    /// <see cref="StandAt"/>), so code that draws something upright with world axes stands it on the curve instead.
    /// </summary>
    private Matrix4x4 _tilt = Matrix4x4.Identity;

    private bool _tilted;

    /// <summary>Restores the previous tilt when disposed (<see cref="StandAt"/>).</summary>
    public readonly struct TiltScope : IDisposable
    {
        private readonly Renderer? _g;
        private readonly bool _wasTilted;
        private readonly Matrix4x4 _was;

        public TiltScope(Renderer g, bool tilted, Matrix4x4 tilt)
        {
            _g = g;
            _wasTilted = tilted;
            _was = tilt;
        }

        public void Dispose()
        {
            if (_g != null)
            {
                _g._tilted = _wasTilted;
                _g._tilt = _was;
            }
        }
    }

    /// <summary>
    /// On a planet map, until the returned scope is disposed: things drawn upright round <paramref name="p"/> stand on the
    /// ground there (<see cref="GravityFrames.StandAt"/>). Nothing at all on other maps.
    /// </summary>
    public TiltScope StandAt(Vector3 p)
    {
        if (!GravityFrames.Curved)
            return default;
        var scope = new TiltScope(this, _tilted, _tilt);
        _tilt = GravityFrames.StandAt(p);
        _tilted = true;
        return scope;
    }

    // ---- What is drawn, kept (ConstructRenderBatch's idle machine blocks: drawn as merged meshes while it stays the same) --------

    /// <summary>One box as <see cref="Draw"/> was given it: its matrix (in <see cref="CaptureInto"/>'s frame), tint and look code (below zero: glowing), shape.</summary>
    public struct Captured
    {
        public Matrix4x4 Model;
        public Vector3 Color;
        public float Code;
        public int Shape;
    }

    private bool _capturing, _captureBad, _captureOnly;
    private Captured[] _captured = new Captured[64];
    private int _capturedCount;
    private Matrix4x4 _captureInto;

    /// <summary>Starts keeping every <see cref="Draw"/> (drawn as well), each matrix times <paramref name="into"/> (the inverse of a body's matrix: its own frame).</summary>
    public void CaptureBegin(in Matrix4x4 into, bool draw = true) => (_capturing, _captureBad, _captureOnly, _capturedCount, _captureInto) = (true, false, !draw, 0, into);

    /// <summary>Stops keeping: the boxes drawn since <see cref="CaptureBegin"/>, or false when one can't be drawn as a merged slot (blended, see-through, cut open).</summary>
    public bool CaptureEnd(out ReadOnlySpan<Captured> boxes)
    {
        (_capturing, _captureOnly) = (false, false);
        boxes = _captured.AsSpan(0, _capturedCount);
        return !_captureBad;
    }

    private void Capture(in Matrix4x4 model, Vector3 color, float alpha, int mode, float layer, int shape)
    {
        if (mode is not (0 or 2) || alpha < 1f || CutMode(mode) != mode || _tilted)
        {
            _captureBad = true;
            return;
        }
        if (_capturedCount == _captured.Length)
            Array.Resize(ref _captured, _captured.Length * 2); // (grows to the biggest part once)
        _captured[_capturedCount++] = new Captured { Model = model * _captureInto, Color = color, Code = mode == 2 ? -1f : layer, Shape = shape };
    }

    // ---- Bounds of what is drawn (ConstructRenderBatch's walked parts that move: where they were last drawn) -----------------

    private bool _tracking, _tracked;
    private Vector3 _trackLo, _trackHi;

    /// <summary>Starts gathering the bounds of every <see cref="Draw"/> (in the matrices' own space) until <see cref="TrackEnd"/>.</summary>
    public void TrackBegin() => (_tracking, _tracked) = (true, false);

    /// <summary>Stops gathering: the bounds of what was drawn since <see cref="TrackBegin"/>; false when nothing was.</summary>
    public bool TrackEnd(out Vector3 lo, out Vector3 hi)
    {
        _tracking = false;
        (lo, hi) = (_trackLo, _trackHi);
        return _tracked;
    }

    private void Track(in Matrix4x4 model)
    {
        // (the unit cube round the middle: half its rows' lengths a side, as a sphere round it)
        var r = 0.5f * MathF.Sqrt(new Vector3(model.M11, model.M12, model.M13).LengthSquared() + new Vector3(model.M21, model.M22, model.M23).LengthSquared() + new Vector3(model.M31, model.M32, model.M33).LengthSquared());
        var at = model.Translation;
        if (!_tracked)
            (_trackLo, _trackHi, _tracked) = (at - new Vector3(r), at + new Vector3(r), true);
        else
            (_trackLo, _trackHi) = (Vector3.Min(_trackLo, at - new Vector3(r)), Vector3.Max(_trackHi, at + new Vector3(r)));
    }

    /// <summary>
    /// Draws the unit cube transformed by <paramref name="model"/>, or with <paramref name="shape"/> &gt; 0 a weapon part's
    /// contoured shape inside it (<see cref="PartShapes"/>; uploaded into the box buffer the first time it's needed).
    /// </summary>
    public void Draw(in Matrix4x4 model, Vector3 color, float alpha = 1f, int mode = 0, Material material = Material.Grid, int shape = 0, float surface = 0)
    {
        if (_tracking)
            Track(in model);
        if (_capturing)
        {
            Capture(in model, color, alpha, mode, surface > 0 ? surface : (float)material, shape);
            if (_captureOnly)
                return; // (only looked at: ConstructRenderBatch's idle block on its check frame, drawn by its idle mesh)
        }
        if (_tilted)
        {
            var tilted = model * _tilt;
            _tilted = false;
            Draw(tilted, color, alpha, mode, material, shape, surface);
            _tilted = true;
            return;
        }
        if (Recorder != null)
        {
            var world = model;
            if (Relative)
                world.Translation += Origin;
            Recorder.Draw(world, color, alpha, mode, material);
            return;
        }
        var m = FromOrigin(model);
        var layer = surface > 0 ? surface : (float)material; // (a shared material's code, Surfaces.Code; else the old texture layer)
        if (MarkGlow && mode == 2 && !_blendOn)
            alpha = 0f; // (this pixel glows: PostFx reads the mark, and with blending off it changes nothing else)
        mode = CutMode(mode); // (a body round flush pods: their pockets aren't drawn on it, Renderer.Cuts.cs)
        if (mode >= 4)
        {
            // Cut-marked: drawn by the cut variant, never the plain programs (they keep no discard).
            if (_batching && !_bloodOn && shape == 0 && !_blendOn)
            {
                BatchCut(m, color, alpha, mode, layer);
                return;
            }
            if (_batching)
                FlushBatch(); // (keep the order)
            DrawCutOne(m, color, alpha, mode, layer, shape);
            return;
        }
        if (_batching)
        {
            if (!_bloodOn && shape == 0 && (_batchBlended || !_blendOn))
            {
                // Batched: one instanced draw per few thousand boxes instead of one draw each.
                // (m: relative to the render origin, as the batch's shader takes it)
                WriteInstance(_batch, _batchCount * BatchFloats, m, color, alpha, mode, layer);
                if (++_batchCount == BatchMax)
                    FlushBatch();
                return;
            }
            if (_bloodOn || _blendOn)
                FlushBatch(); // keep the order: everything batched so far goes first
        }
        Native.glUniform1f(_locLayer, layer);
        var mvp = m * _viewProjRel;
        Native.glUniformMatrix4fv(_locMvp, 1, false, &mvp.M11);
        Native.glUniformMatrix4fv(_locModel, 1, false, &m.M11);
        Native.glUniform4f(_locColor, color.X, color.Y, color.Z, alpha);
        Native.glUniform1f(_locMode, mode);
        if (shape == 0)
        {
            PerfCounters.Draw(36); // the perf window's counters (Source/Perf/PerfCounters.cs)
            Native.glDrawArrays(GL_TRIANGLES, 0, 36);
            return;
        }
        if (_shapeVersion != PartShapes.Version)
            UploadShapes();
        if (ShapeRange(shape, out var first, out var count))
        {
            PerfCounters.Draw(count); // the perf window's counters (Source/Perf/PerfCounters.cs)
            Native.glDrawArrays(GL_TRIANGLES, first, count);
        }
    }

    private int _shapeVersion; // PartShapes.Version starts at 0 with no shapes

    // The box buffer: the unit cube, then each part shape's vertices, kept on the CPU as well (_shapeMirror) so a new shape is
    // added at the end and only it is sent. Karl's F9 (2026-11-21, autocannon rounds holing a Zero Day): every holed hull facet is
    // a new shape, and each one copied and sent every shape made so far (ToArray of megabytes, then glBufferData): 18-22 ms
    // frames about once a second and 230 KB allocated a frame. A slot given a new mesh (a freed shape taken again) adds it at
    // the end too; once more than half the buffer is such leftovers it is packed again in one go.
    private int[] _shapeStart = [], _shapeCount = []; // per shape id: first vertex and vertices (id 0: the cube)
    private float[]?[] _shapeSent = []; // the mesh each slot holds in the buffer (compared by reference)
    private readonly List<float[]> _shapeRefs = [];
    private float[] _shapeMirror = [];
    private int _shapeUsed, _shapeWaste, _shapeCapacity; // floats in the mirror, floats left behind by replaced meshes, floats the GPU buffer holds

    /// <summary>The vertices of shape <paramref name="shape"/> in the box buffer (after <see cref="UploadShapes"/>).</summary>
    private bool ShapeRange(int shape, out int first, out int count)
    {
        if ((uint)shape < (uint)_shapeStart.Length && (shape == 0 || _shapeSent[shape] != null))
        {
            (first, count) = (_shapeStart[shape], _shapeCount[shape]);
            return true;
        }
        (first, count) = (0, 0);
        return false;
    }

    /// <summary>Brings the box buffer up to every part shape made so far, sending only the shapes it doesn't hold yet.</summary>
    private void UploadShapes()
    {
        const int fpv = PartShapes.FloatsPerVertex;
        _shapeVersion = PartShapes.MeshRefs(_shapeRefs);
        var n = _shapeRefs.Count;
        if (_shapeStart.Length < n)
        {
            var size = Math.Max(n, _shapeStart.Length * 2);
            Array.Resize(ref _shapeStart, size);
            Array.Resize(ref _shapeCount, size);
            Array.Resize(ref _shapeSent, size);
        }
        var repack = _shapeUsed == 0 || _shapeWaste > 65536 && _shapeWaste * 2 > _shapeUsed;
        if (repack)
        {
            Array.Clear(_shapeSent);
            var cube = BuildCube();
            Grow(cube.Length + PartShapes.FloatsTotal() * 3 / 2, keep: false); // (room for half as much again: a battle's holed facets add shapes)
            cube.CopyTo(_shapeMirror, 0);
            (_shapeUsed, _shapeWaste) = (cube.Length, 0);
            (_shapeStart[0], _shapeCount[0]) = (0, cube.Length / fpv);
        }
        var from = _shapeUsed;
        var grew = false;
        for (var id = 1; id < n; id++)
        {
            var mesh = _shapeRefs[id];
            if (ReferenceEquals(_shapeSent[id], mesh))
                continue;
            if (_shapeSent[id] != null)
                _shapeWaste += _shapeCount[id] * fpv; // (a freed slot taken by another mesh: the old vertices stay behind)
            grew |= Grow(_shapeUsed + mesh.Length, keep: true);
            mesh.CopyTo(_shapeMirror, _shapeUsed);
            (_shapeStart[id], _shapeCount[id]) = (_shapeUsed / fpv, mesh.Length / fpv);
            _shapeUsed += mesh.Length;
            _shapeSent[id] = mesh;
        }
        _shapeRefs.Clear(); // (holds no meshes between uploads)
        Native.glBindBuffer(GL_ARRAY_BUFFER, _vbo);
        fixed (float* p = _shapeMirror)
        {
            if (repack || grew || _shapeCapacity != _shapeMirror.Length)
            {
                Native.glBufferData(GL_ARRAY_BUFFER, _shapeMirror.Length * sizeof(float), null, GL_STATIC_DRAW);
                Native.glBufferSubData(GL_ARRAY_BUFFER, 0, _shapeUsed * sizeof(float), p);
                _shapeCapacity = _shapeMirror.Length;
            }
            else if (_shapeUsed > from)
                Native.glBufferSubData(GL_ARRAY_BUFFER, from * sizeof(float), (_shapeUsed - from) * sizeof(float), p + from);
        }
    }

    /// <summary>Makes the mirror hold <paramref name="floats"/> (doubling); true when it had to grow.</summary>
    private bool Grow(int floats, bool keep)
    {
        if (_shapeMirror.Length >= floats)
            return false;
        var size = Math.Max(floats, Math.Max(_shapeMirror.Length * 2, 65536));
        if (keep)
            Array.Resize(ref _shapeMirror, size);
        else
            _shapeMirror = new float[size];
        return true;
    }

    public void DrawBox(Box box, Vector3 color, int mode = 0, Material material = Material.Grid) =>
        Draw(Matrix4x4.CreateScale(box.Half * 2) * Matrix4x4.CreateTranslation(box.Center), color, 1f, mode, material);

    /// <summary>Uploads the generated textures (see <see cref="Textures"/>) as one 2D texture array with mipmaps.</summary>
    private void CreateTextures()
    {
        var pixels = Textures.Generate();
        GlTexture tex = default;
        Native.glGenTextures(1, &tex);
        _texture = tex.Id;
        Native.glActiveTexture(GL_TEXTURE0);
        Native.glBindTexture(GL_TEXTURE_2D_ARRAY, _texture);
        Native.glPixelStorei(GL_UNPACK_ALIGNMENT, 1);
        fixed (byte* p = pixels)
            Native.glTexImage3D(GL_TEXTURE_2D_ARRAY, 0, (int)GL_RGBA8, Textures.Size, Textures.Size, (int)Material.Count, 0, GL_RGBA, GL_UNSIGNED_BYTE, p);
        Native.glGenerateMipmap(GL_TEXTURE_2D_ARRAY);
        // Crisp texels up close (blocky style), smooth mipmaps far away so it doesn't shimmer.
        Native.glTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR_MIPMAP_LINEAR);
        Native.glTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_MAG_FILTER, (int)GL_NEAREST);
        Native.glTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_WRAP_S, (int)GL_REPEAT);
        Native.glTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_WRAP_T, (int)GL_REPEAT);
        RenderCaps.Anisotropy(GL_TEXTURE_2D_ARRAY, 8f);
    }

    /// <summary>Screen-space rectangle in pixels (origin bottom-left). Use with an ortho camera.</summary>
    public void Rect(float x, float y, float w, float h, Vector3 color, float alpha = 1f) =>
        Draw(
            Matrix4x4.CreateScale(w, h, 1) * Matrix4x4.CreateTranslation(x + w / 2, y + h / 2, 0),
            color,
            alpha,
            mode: 2
        );

    private static float[] BuildCube()
    {
        // Each face: normal, then 2 triangles.
        (Vector3 n, Vector3 u, Vector3 v)[] faces =
        [
            (Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ),
            (-Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY),
            (Vector3.UnitY, Vector3.UnitZ, Vector3.UnitX),
            (-Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ),
            (Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY),
            (-Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX),
        ];

        var data = new List<float>(36 * 6);
        foreach (var (n, u, v) in faces)
        {
            var c = n * 0.5f;
            Vector3 a = c - u * 0.5f - v * 0.5f,
                b = c + u * 0.5f - v * 0.5f,
                d = c + u * 0.5f + v * 0.5f,
                e = c - u * 0.5f + v * 0.5f;
            Vector3[] corners = [a, b, d, a, d, e];
            foreach (var p in corners)
                data.AddRange([p.X, p.Y, p.Z, n.X, n.Y, n.Z]);
        }
        return data.ToArray();
    }
}
