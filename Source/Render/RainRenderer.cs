using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// The tropical rain's looks (<see cref="RainStorm"/>; docs/weather/WEATHER.md, "Tropical rain"): falling rain round the
/// camera, the grey of a storm's rain curtains over the sky, and lightning. The rain is the snow's trick
/// (<see cref="SnowRenderer"/>): one instanced draw of thin streaks with no buffer, each drop's place in a box round the
/// camera a hash of its number moved by the rain's drift and wrapped in the vertex shader. The bolts are one instanced
/// draw of camera-facing quads, one a channel segment, from a small buffer refilled only when a new channel is built;
/// each flash's brightness, leader and stroke come in as uniforms, so a bolt flickers through its strokes with nothing
/// else uploaded. Client only.
/// </summary>
public static unsafe class RainRenderer
{
    private const string RainVs = """
        #version 460 core
        uniform mat4 uViewProj;  // from the render origin
        uniform vec3 uEye;       // the camera, from the render origin
        uniform vec3 uOffset;    // the drift less the camera, wrapped, plus half the box
        uniform vec3 uStreak;    // a drop's smear: its speed times the time the eye blurs it
        uniform vec4 uP;         // box, -, alpha, fog end
        out float vA;
        out vec2 vUv;

        float Hash(uint x)
        {
            x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16;
            return float(x) * (1.0 / 4294967296.0);
        }

        void main()
        {
            uint id = uint(gl_InstanceID);
            float box = uP.x;
            vec3 r = vec3(Hash(id * 4u + 7u), Hash(id * 4u + 8u), Hash(id * 4u + 9u));
            float k = Hash(id * 4u + 10u);
            vec3 p = mod(r * box + uOffset * mix(0.85, 1.15, k), box) - box * 0.5; // (big drops fall a little faster)
            vec3 along = uStreak * mix(0.75, 1.25, k);
            float len = length(along);
            vec3 dir = len > 1e-4 ? along / len : vec3(0.0, 1.0, 0.0);
            float dist = max(length(p), 1e-3);
            vec3 side = cross(dir, p / dist);
            float sl = length(side);
            side = sl > 1e-3 ? side / sl : vec3(1.0, 0.0, 0.0);
            float width = max(mix(0.003, 0.007, k), dist * 0.0011); // (never thinner than about a pixel)
            vec2 q = vec2(gl_VertexID & 1, (gl_VertexID >> 1) & 1) * 2.0 - 1.0;
            vec3 at = p + side * (width * q.x) + dir * (len * 0.5 * q.y);
            vUv = q;
            float near = smoothstep(0.3, 1.4, dist);
            float far = 1.0 - smoothstep(box * 0.3, box * 0.5, dist);
            float fog = 1.0 - clamp(dist / max(uP.w, 1.0), 0.0, 1.0);
            vA = uP.z * near * far * fog * mix(0.5, 1.0, k) * min(mix(0.003, 0.007, k) / width, 1.0);
            gl_Position = uViewProj * vec4(uEye + at, 1.0);
        }
        """;

    private const string RainFs = """
        #version 460 core
        uniform vec3 uCol;
        in float vA;
        in vec2 vUv;
        out vec4 oColor;
        void main()
        {
            float a = vA * (1.0 - vUv.x * vUv.x) * (1.0 - vUv.y * vUv.y);
            if (a < 0.003)
                discard;
            oColor = vec4(uCol, a);
        }
        """;

    private const string VeilVs = """
        #version 460 core
        void main()
        {
            vec2 p = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2)) * 2.0 - 1.0;
        #if REVZ
            gl_Position = vec4(p, 0.0, 1.0); // on the far plane: only where nothing was drawn (the sky)
        #else
            gl_Position = vec4(p, 1.0, 1.0);
        #endif
        }
        """;

    private const string VeilFs = """
        #version 460 core
        uniform vec4 uCol;
        out vec4 oColor;
        void main() { oColor = uCol; }
        """;

    private const string BoltVs = """
        #version 460 core
        layout(location = 0) in vec4 aA;   // segment start (world), weight
        layout(location = 1) in vec4 aB;   // segment end (world), order along the leader's path
        layout(location = 2) in float aFlash;
        uniform mat4 uViewProj;
        uniform vec3 uOrigin;
        uniform vec3 uEye;                 // from the origin
        uniform vec4 uFlash[4];            // x brightness, y leader 0..1, z later stroke (0/1), w fog reach (m)
        uniform float uBase[4];            // per flash: the height over the ground where the channel goes into the cloud (drawn below it)
        uniform vec3 uCentre;              // the planetoid's centre, from the origin
        uniform float uGround;             // its ground radius
        out float vA;
        out vec2 vUv;
        void main()
        {
            int f = int(aFlash + 0.5);
            vec4 fl = uFlash[f];
            vec3 a = aA.xyz - uOrigin, b = aB.xyz - uOrigin;
            vec2 q = vec2(gl_VertexID & 1, (gl_VertexID >> 1) & 1) * 2.0 - 1.0;
            vec3 p = mix(a, b, q.y * 0.5 + 0.5);
            vec3 along = b - a;
            float dist = max(length(p - uEye), 1.0);
            vec3 side = normalize(cross(along, p - uEye) + vec3(1e-5, 0.0, 0.0));
            float w = aA.w;
            float main = step(0.99, w);
            // The leader steps down first; then the strokes: the first lights every branch, later ones the main channel.
            float shown = step(aB.w, fl.y + 0.001);
            float bright = fl.x * mix(w, main + (1.0 - main) * w * 0.15, fl.z) * shown;
            float width = max(mix(0.6, 2.2, w), dist * 0.0022) * (1.0 + 2.0 * min(bright, 1.0));
            // Inside the cloud the channel is hidden: it shows below the cloud base, faded in over 150 m.
            float h = length(p - uCentre) - uGround;
            float inCloud = 1.0 - smoothstep(uBase[f] - 150.0, uBase[f] + 50.0, h);
            float fog = mix(0.35, 1.0, exp(-dist / max(fl.w, 1.0)));
            vA = bright * inCloud * fog;
            vUv = q;
            gl_Position = uViewProj * vec4(p + side * (width * q.x), 1.0);
        }
        """;

    private const string BoltFs = """
        #version 460 core
        in float vA;
        in vec2 vUv;
        out vec4 oColor;
        void main()
        {
            float x = abs(vUv.x);
            float core = 1.0 - smoothstep(0.0, 0.35, x);
            float glow = (1.0 - x) * (1.0 - x) * 0.45;
            float a = vA * (core + glow);
            if (a < 0.003)
                discard;
            oColor = vec4(mix(vec3(0.55, 0.62, 1.0), vec3(1.0), core) * a, 0.0); // (added: the bolt lights, it doesn't cover)
        }
        """;

    private static GlProgram _rain, _veil, _bolt;
    private static GlVertexArray _vao, _boltVao;
    private static GlBuffer _boltVbo;
    private static int _lViewProj, _lEye, _lOffset, _lStreak, _lP, _lCol, _lVeilCol;
    private static int _bViewProj, _bOrigin, _bEye, _bFlash, _bBase, _bCentre, _bGround;
    private static int _boltVersion = -1, _boltCount;
    private static bool _ready, _broken;

    /// <summary>Drops drawn last frame.</summary>
    public static int Drops { get; private set; }

    /// <summary>The most drops at each Particles setting (Low, Medium, High).</summary>
    private static readonly int[] MaxDrops = [5000, 10000, 18000];

    private static readonly float[] Staging = new float[RainStorm.MaxFlashes * LightningBolt.MaxSegments * 9];
    private static readonly float[] FlashU = new float[16], BaseU = new float[4];

    private static bool Init()
    {
        if (_ready || _broken)
            return _ready;
        try
        {
            _rain = Link(RainVs, RainFs, "Rain");
            _veil = Link(VeilVs, VeilFs, "Rain.veil");
            _bolt = Link(BoltVs, BoltFs, "Rain.bolt");
            _lViewProj = Loc(_rain, "uViewProj\0"u8);
            _lEye = Loc(_rain, "uEye\0"u8);
            _lOffset = Loc(_rain, "uOffset\0"u8);
            _lStreak = Loc(_rain, "uStreak\0"u8);
            _lP = Loc(_rain, "uP\0"u8);
            _lCol = Loc(_rain, "uCol\0"u8);
            _lVeilCol = Loc(_veil, "uCol\0"u8);
            _bViewProj = Loc(_bolt, "uViewProj\0"u8);
            _bOrigin = Loc(_bolt, "uOrigin\0"u8);
            _bEye = Loc(_bolt, "uEye\0"u8);
            _bFlash = Loc(_bolt, "uFlash\0"u8);
            _bBase = Loc(_bolt, "uBase\0"u8);
            _bCentre = Loc(_bolt, "uCentre\0"u8);
            _bGround = Loc(_bolt, "uGround\0"u8);
            _vao = GenVertexArray(); // (no attributes for the rain)
            _boltVao = GenVertexArray();
            _boltVao.Bind();
            GlBuffer vbo = default;
            Native.glGenBuffers(1, &vbo);
            _boltVbo = vbo;
            Native.glBindBuffer(GL_ARRAY_BUFFER, vbo);
            Native.glBufferData(GL_ARRAY_BUFFER, Staging.Length * sizeof(float), null, GL_DYNAMIC_DRAW);
            const int stride = 9 * sizeof(float);
            Native.glEnableVertexAttribArray(0);
            Native.glVertexAttribPointer(0, 4, GL_FLOAT, false, stride, (void*)0);
            Native.glVertexAttribDivisor(0, 1);
            Native.glEnableVertexAttribArray(1);
            Native.glVertexAttribPointer(1, 4, GL_FLOAT, false, stride, (void*)(4 * sizeof(float)));
            Native.glVertexAttribDivisor(1, 1);
            Native.glEnableVertexAttribArray(2);
            Native.glVertexAttribPointer(2, 1, GL_FLOAT, false, stride, (void*)(8 * sizeof(float)));
            Native.glVertexAttribDivisor(2, 1);
            Native.glBindVertexArray(default);
            _ready = true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[rain] rain off: {ex.Message}");
            _broken = true;
        }
        return _ready;
    }

    private static GlProgram Link(string vsrc, string fsrc, string label)
    {
        var vs = CreateShader(GlShaderType.Vertex).SetSource(RenderCaps.Glsl(vsrc)).Compile();
        var fs = CreateShader(GlShaderType.Fragment).SetSource(RenderCaps.Glsl(fsrc)).Compile();
        var p = CreateProgram();
        Native.glAttachShader(p, vs);
        Native.glAttachShader(p, fs);
        Native.glLinkProgram(p);
        GlDebug.Label(GL_PROGRAM, p.Id, label);
        int linked;
        Native.glGetProgramiv(p, GL_LINK_STATUS, &linked);
        if (linked == 0)
            throw new InvalidOperationException($"the {label} shader did not link");
        vs.Dispose();
        fs.Dispose();
        return p;
    }

    private static int Loc(GlProgram p, ReadOnlySpan<byte> name)
    {
        fixed (byte* n = name)
            return Native.glGetUniformLocation(p, n);
    }

    /// <summary>
    /// The storm's grey over the sky (after the sky, before anything blended): rain curtains and a dark base where it is
    /// overcast, lit from inside by a flash. Nothing in fair weather.
    /// </summary>
    public static void DrawVeil(Renderer gfx)
    {
        if (!RainStorm.Active || !Init())
            return;
        var a = Math.Clamp(RainStorm.Gloom * 0.55f + RainStorm.Rain * 0.35f + RainStorm.Mist * 0.4f, 0f, 0.92f);
        var flash = MathF.Min(RainStorm.FlashSky, 1.2f);
        if (a < 0.01f && flash < 0.01f)
            return;
        var c = RainStorm.Color * 0.95f + new Vector3(0.7f, 0.75f, 0.95f) * (flash * 0.6f);
        _veil.Use();
        Native.glUniform4f(_lVeilCol, c.X, c.Y, c.Z, MathF.Max(a, MathF.Min(flash * 0.5f, 0.6f)));
        _vao.Bind();
        Native.glEnable(GlCapability.Blend);
        Renderer.BlendDefault();
        Native.glDepthMask(false);
        Native.glDrawArrays(GL_TRIANGLES, 0, 3);
        PerfCounters.Draw(3);
        Native.glDepthMask(true);
        Native.glDisable(GlCapability.Blend);
        gfx.AfterFx();
    }

    /// <summary>
    /// The rain round the camera and the lightning's channels, in the blended pass (the depth buffer read, never
    /// written). As many drops as it rains and you are out in it, up to <paramref name="level"/>'s most.
    /// </summary>
    public static void Draw(Renderer gfx, VideoLevel level, double time)
    {
        Drops = 0;
        if (!RainStorm.Active || !Init())
            return;
        DrawBolts(gfx);
        var amount = RainStorm.Rain * RainStorm.Outside;
        if (amount < 0.01f)
            return;
        var n = (int)(MaxDrops[Math.Clamp((int)level, 0, MaxDrops.Length - 1)] * Math.Clamp(amount * 1.15f, 0f, 1f));
        if (n <= 0)
            return;
        const float box = RainStorm.RainBox;
        var eye = gfx.CameraPosition;
        var drift = RainStorm.Drift;
        var offset = new Vector3(Wrap(drift.X - eye.X + box * 0.5f), Wrap(drift.Y - eye.Y + box * 0.5f), Wrap(drift.Z - eye.Z + box * 0.5f));
        var eyeRel = eye - gfx.Origin;
        var vel = RainStorm.Wind * (1f - RainStorm.Shear) - RainStorm.Up * RainStorm.FallSpeed;
        var streak = vel * 0.075f; // (a drop smeared over about a twelfth of a second: rain reads as streaks)
        var col = RainStorm.Color * 1.25f + new Vector3(0.06f, 0.07f, 0.08f) + new Vector3(0.6f, 0.65f, 0.8f) * MathF.Min(RainStorm.FlashLight * 2f, 1f);
        var fogEnd = MathF.Max(gfx.FogRange.Y, 8f);

        _rain.Use();
        var vp = gfx.ViewProjRelative;
        Native.glUniformMatrix4fv(_lViewProj, 1, false, &vp.M11);
        Native.glUniform3f(_lEye, eyeRel.X, eyeRel.Y, eyeRel.Z);
        Native.glUniform3f(_lOffset, offset.X, offset.Y, offset.Z);
        Native.glUniform3f(_lStreak, streak.X, streak.Y, streak.Z);
        Native.glUniform4f(_lP, box, 0f, MathF.Min(0.28f + 0.35f * amount, 0.62f), fogEnd);
        Native.glUniform3f(_lCol, col.X, col.Y, col.Z);
        _vao.Bind();
        Native.glEnable(GlCapability.Blend);
        Renderer.BlendDefault();
        Native.glDepthMask(false);
        Native.glDrawArraysInstanced(GL_TRIANGLE_STRIP, 0, 4, n);
        PerfCounters.Draw(4, n);
        Native.glDepthMask(true);
        Native.glDisable(GlCapability.Blend);
        gfx.AfterFx();
        Drops = n;
    }

    private static void DrawBolts(Renderer gfx)
    {
        var flashes = RainStorm.Flashes;
        var any = false;
        for (var i = 0; i < flashes.Length; i++)
        {
            ref readonly var f = ref flashes[i];
            var b = 0f;
            float leader = 0f;
            var stroke = -1;
            if (f.Ground && f.Energy > 0f && LightningBolt.Segments[i] > 0)
                b = LightningBolt.Light(RainStorm.AgeOf(f), true, f.Strokes, f.Positive, f.Seed, out stroke, out leader) * f.Energy;
            FlashU[4 * i] = b < 0.02f ? 0f : MathF.Min(b * 2.5f, 3f);
            FlashU[4 * i + 1] = stroke < 0 ? leader : 1f;
            FlashU[4 * i + 2] = stroke > 0 ? 1f : 0f;
            FlashU[4 * i + 3] = MathF.Max(RainStorm.Visibility * 2f, 1500f);
            BaseU[i] = RainStorm.BoltBase;
            any |= FlashU[4 * i] > 0f;
        }
        if (!any || World.Map.Planetoid is not { } pl)
            return;
        if (_boltVersion != LightningBolt.Version)
        {
            _boltVersion = LightningBolt.Version;
            var k = 0;
            for (var f = 0; f < RainStorm.MaxFlashes; f++)
                for (var s = 0; s < LightningBolt.Segments[f]; s++)
                {
                    var i = f * LightningBolt.MaxSegments + s;
                    var a = LightningBolt.Points[2 * i];
                    var b = LightningBolt.Points[2 * i + 1];
                    var o = k * 9;
                    (Staging[o], Staging[o + 1], Staging[o + 2], Staging[o + 3]) = (a.X, a.Y, a.Z, LightningBolt.Weight[i]);
                    (Staging[o + 4], Staging[o + 5], Staging[o + 6], Staging[o + 7]) = (b.X, b.Y, b.Z, LightningBolt.Order[i]);
                    Staging[o + 8] = f;
                    k++;
                }
            _boltCount = k;
            Native.glBindBuffer(GL_ARRAY_BUFFER, _boltVbo);
            fixed (float* p = Staging)
                Native.glBufferSubData(GL_ARRAY_BUFFER, 0, k * 9 * sizeof(float), p);
        }
        if (_boltCount == 0)
            return;
        var origin = gfx.Origin;
        var eyeRel = gfx.CameraPosition - origin;
        var centre = pl.Center - origin;
        _bolt.Use();
        var vp = gfx.ViewProjRelative;
        Native.glUniformMatrix4fv(_bViewProj, 1, false, &vp.M11);
        Native.glUniform3f(_bOrigin, origin.X, origin.Y, origin.Z);
        Native.glUniform3f(_bEye, eyeRel.X, eyeRel.Y, eyeRel.Z);
        Native.glUniform3f(_bCentre, centre.X, centre.Y, centre.Z);
        Native.glUniform1f(_bGround, pl.Ground);
        fixed (float* p = FlashU)
            Native.glUniform4fv(_bFlash, 4, p);
        fixed (float* p = BaseU)
            Native.glUniform1fv(_bBase, 4, p);
        _boltVao.Bind();
        Native.glEnable(GlCapability.Blend);
        Native.glBlendFunc(GL_ONE, GL_ONE);
        Native.glColorMask(true, true, true, false);
        Native.glDepthMask(false);
        Native.glDrawArraysInstanced(GL_TRIANGLE_STRIP, 0, 4, _boltCount);
        PerfCounters.Draw(4, _boltCount);
        Native.glColorMask(true, true, true, true);
        Native.glDepthMask(true);
        Renderer.BlendDefault();
        Native.glDisable(GlCapability.Blend);
        Native.glBindVertexArray(default);
        gfx.AfterFx();
    }

    private static float Wrap(float v)
    {
        v %= RainStorm.RainBox;
        return v < 0 ? v + RainStorm.RainBox : v;
    }
}
