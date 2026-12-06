using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// The marks of the hit list (ConstructHits.cs) on whatever was struck: a design's skin, box parts, machines, reactors. Each mark is a
/// projected decal: a thin box round the struck spot whose pixels read the depth drawn so far, take the surface they find, and colour it
/// with a pit (shading only), lighter bare metal where the paint chipped off and soot round it, multiplied into the surface as lit, sized by the round; an exit's chips are larger
/// and torn outward, a blast leaves soot streaks. Nothing is drawn as geometry on the face, so nothing can z-fight it and curved skin
/// takes a mark as well as a flat plate. A pixel whose surface faces away from the mark's face is left alone, so a mark on a skin's
/// outside never shows on its inside (that side has its own exit mark) and a person standing at the hull isn't painted.
/// Drawn after the opaque world and the ambient occlusion, before the fog volume: one instanced draw for every mark in view, the
/// instances written by the CPU each frame (a loop over the ring, at most <see cref="ConstructWorld.MaxHullHits"/>). Nothing allocates.
/// </summary>
public static unsafe class HitMarks
{
    /// <summary>Marks drawn (false: none; --no-hit-marks).</summary>
    public static bool On = true;

    public const float Seen = 300f; // metres marks are drawn out to (fading over the last fifth)
    private const int Floats = 16;
    private const uint UnitDepth = 17; // (PostFx's units: its passes are done by now)

    private static bool _ready, _broken;
    private static GlProgram _prog;
    private static GlVertexArray _vao;
    private static GlBuffer _cube, _inst;
    private static int _lVp, _lInvVp, _lOrigin, _lEye, _lCam, _lFog, _lFogRange;
    private static readonly float[] _data = new float[ConstructWorld.MaxHullHits * Floats];

    /// <summary>Marks drawn in the last frame (the checks, the log).</summary>
    public static int LastDrawn;

    private const string VertexSrc = """
        #version 460 core
        layout(location = 0) in vec3 aCorner;   // the unit cube, -1..1
        layout(location = 1) in vec4 iA;        // centre (from the render origin), reach on the face (m)
        layout(location = 2) in vec4 iB;        // out of the face, half depth along it (m)
        layout(location = 3) in vec4 iC;        // the mark's x on the face, seed
        layout(location = 4) in vec4 iD;        // kind (0 round, 1 blast, 2 bore), its stretch along x (negative: an entry), the struck spot's radius (m), strength
        uniform mat4 uVp;                       // view-projection from the render origin
        flat out vec3 vC, vN, vX;
        flat out vec4 vInfo;                    // reach, half depth, seed, kind
        flat out vec3 vMore;                    // exit, size, strength
        void main()
        {
            vec3 n = iB.xyz, x = iC.xyz, y = cross(n, x);
            vec3 p = iA.xyz + (x * aCorner.x + y * aCorner.y) * iA.w + n * (aCorner.z * iB.w);
            vC = iA.xyz; vN = n; vX = x;
            vInfo = vec4(iA.w, iB.w, iC.w, iD.x);
            vMore = iD.yzw;
            gl_Position = uVp * vec4(p, 1.0);
        }
        """;

    private static readonly string FragmentSrc = "#version 460 core\n" + Lighting.Glsl + """

        flat in vec3 vC, vN, vX;
        flat in vec4 vInfo;
        flat in vec3 vMore;
        uniform sampler2D uDepthTex;
        uniform mat4 uInvVp;                    // clip to the render origin's space
        uniform vec3 uOrigin;
        uniform vec3 uEyeRel;
        out vec4 FragColor;

        float H(vec2 p) { p = fract(p * vec2(123.34, 456.21)); p += dot(p, p + 45.32); return fract(p.x * p.y); }
        float Vn(vec2 p)
        {
            vec2 i = floor(p), f = fract(p);
            f = f * f * (3.0 - 2.0 * f);
            return mix(mix(H(i), H(i + vec2(1.0, 0.0)), f.x), mix(H(i + vec2(0.0, 1.0)), H(i + vec2(1.0)), f.x), f.y);
        }
        float Fb(vec2 p) { return Vn(p) * 0.5 + Vn(p * 2.03 + 7.1) * 0.3 + Vn(p * 4.1 + 3.3) * 0.2; }

        void main()
        {
            // The surface drawn here, and its facing (before any discard: the derivatives want every pixel of the quad).
            float nd = texelFetch(uDepthTex, ivec2(gl_FragCoord.xy), 0).r;
        #if !REVZ
            nd = nd * 2.0 - 1.0;
        #endif
            vec2 ndc = gl_FragCoord.xy / vec2(textureSize(uDepthTex, 0)) * 2.0 - 1.0;
            vec4 h = uInvVp * vec4(ndc, nd, 1.0);
            vec3 p = h.xyz / h.w;
            vec3 sn = cross(dFdx(p), dFdy(p));
            if (gl_FrontFacing)
                discard; // (each pixel once: the box's back faces, which cover it whether the eye is outside the box or in it)
            float sl = length(sn);
            sn = sl > 1e-12 ? sn / sl : vN;
            if (dot(sn, uEyeRel - p) < 0.0)
                sn = -sn;
            float face = dot(sn, vN);
            vec3 d = p - vC;
            vec3 vY = cross(vN, vX);
            vec2 q = vec2(dot(d, vX), dot(d, vY));
            float lz = dot(d, vN);
            float aa = fwidth(q.x) + fwidth(q.y); // (a pixel across the face, m: taken before any discard, for hard edges later)
            float reach = vInfo.x, half_ = vInfo.y, seed = vInfo.z, kind = vInfo.w;
            float exit = vMore.x, size = vMore.y, strength = vMore.z; // (exit: its stretch, negative for an entry)
        #if REVZ
            bool sky = nd <= 0.0;
        #else
            bool sky = nd >= 1.0;
        #endif
            if (sky || !(abs(lz) <= half_ && dot(q, q) <= reach * reach && face >= 0.3))
                discard; // (the sky, past the box, or a surface facing away; written so a NaN is left out too)
            // Faded by how square the surface is to the mark's face: on a corner the box's far reach would smear down the side.
            float k = strength * smoothstep(0.6, 0.85, face) * (1.0 - smoothstep(0.55, 1.0, abs(lz) / half_)) * (1.0 - smoothstep(0.8, 1.0, length(q) / reach));
            // The mark's own frame: x along the round's way across the face, stretched up to 2 to 1 for a round that struck at a
            // shallow angle, then turned by its seed so a row of hits is not a row of copies.
            float stretch = abs(exit);
            bool isExit = exit > 0.0;
            vec2 m = vec2(q.x / stretch, q.y);
            float turn = fract(seed * 0.1234) * 6.2831853;
            float ct = cos(turn), st = sin(turn);
            vec2 u = vec2(m.x * ct - m.y * st, m.x * st + m.y * ct) / size; // (in the struck spot's radii)
            float r = length(u);
            float ang = atan(u.y, u.x);
            vec2 sd = vec2(seed * 0.0137, seed * 0.0291);
            float rag = Fb(u * 1.3 + sd);
            // The light across the face (the sun, or a fixed one from up-left when the sun is behind it): a raised edge's lit and shadow sides.
            vec3 vY2 = cross(vN, vX);
            vec2 sun = vec2(dot(uSunDir, vX), dot(uSunDir, vY2));
            sun = dot(uSunDir, vN) > 0.05 && dot(sun, sun) > 1e-4 ? normalize(sun) : normalize(vec2(-0.6, 0.8));
            sun = vec2(sun.x / stretch, sun.y);
            sun = normalize(vec2(sun.x * ct - sun.y * st, sun.x * st + sun.y * ct));
            vec2 dir2 = r > 1e-4 ? u / r : vec2(0.0);
            float f = 1.0;
            if (kind > 0.5 && kind < 1.5)
            {
                // A blast: a dark soot core fading out, and streaks of uneven length, width and grain, none past 1.5 of its radius.
                float t = length(q) / reach;
                float core = 1.0 - smoothstep(0.0, 0.3, t * (0.85 + 0.3 * rag)); // (falls off fast: the dent under it still takes light)
                float lane = Vn(vec2(ang * 5.0 + sd.x * 20.0, sd.y)) * 0.6 + Vn(vec2(ang * 13.0 + sd.y * 30.0, sd.x)) * 0.4; // (which way a streak runs, how far)
                float len = 0.35 + 0.65 * lane * lane;
                float grain = 0.55 + 0.45 * Vn(vec2(ang * 40.0, t * 9.0) + sd * 7.0);
                float streak = (1.0 - smoothstep(len * 0.6, len, t)) * smoothstep(0.35, 0.7, lane) * grain;
                float soot = max(core * 0.65, streak * 0.5); // (never to black: at most 65% darker)
                float fleck = step(0.86, Fb(u * 3.0 + sd)) * (1.0 - smoothstep(0.2, 0.6, t)) * 0.6;
                f = mix(1.0, 1.35, fleck * k) * (1.0 - soot * k);
            }
            else if (isExit)
            {
                // An exit: torn metal peeled outward round a black hole, 3 to 6 uneven petals of bare metal, each lit on its sun side and
                // shadowed on the other, a dark gap where it lifts from the skin, a thin ring of soot.
                float hole = 0.5 + 0.12 * rag;
                int n = 3 + int(fract(seed * 0.618) * 3.99);
                float best = 0.0, edgeLit = 0.0, gap = 0.0;
                for (int i = 0; i < 6; i++)
                {
                    if (i >= n)
                        break;
                    // A petal: a torn triangle of plate with straight edges (each side kinked once, at its own place) and a pointed tip,
                    // at most 1.2 holes long; now and then a short stub. It is bent up along its middle, so it shows two flat facets,
                    // the one towards the light lit, the other in shadow.
                    float h = fract(sin(seed * 12.9898 + float(i) * 78.233) * 43758.5453);
                    float h2 = fract(h * 13.37), h3 = fract(h * 5.91);
                    float a0 = (float(i) + 0.35 * (h - 0.5)) * 6.2831853 / float(n);
                    bool stub = fract(h * 3.71) < 0.3;
                    float plen = hole * (stub ? 1.3 + 0.3 * h : 1.7 + 0.5 * h); // (out to its tip, from the middle)
                    float bw = hole * (0.35 + 0.5 * fract(h * 7.31)) * 3.0 / float(n); // (its half width at the hole)
                    vec2 e = vec2(cos(a0), sin(a0)), pe = vec2(-e.y, e.x);
                    float along = dot(u, e), across = dot(u, pe);
                    float side = across >= 0.0 ? 1.0 : -1.0;
                    float kink = mix(0.3, 0.7, side > 0.0 ? h2 : h3);                    // (where this side's edge bends)
                    float kw = mix(0.45, 0.85, side > 0.0 ? h3 : h2);                    // (and how wide it is there)
                    float x = (along - hole * 0.8) / max(plen - hole * 0.8, 1e-3);
                    float half_w = x < kink ? mix(bw, bw * kw, x / kink) : mix(bw * kw, 0.0, (x - kink) / (1.0 - kink));
                    float d = (x >= 0.0 && x <= 1.0) ? half_w - abs(across) : -1.0;
                    float fw = max(aa / size, 1e-4);
                    float in_ = clamp(d / fw + 0.5, 0.0, 1.0);                           // (a hard torn edge)
                    float lip = clamp((d + 0.07) / fw + 0.5, 0.0, 1.0);                  // (a thin dark gap under it)
                    gap = max(gap, lip - in_);
                    if (in_ > best)
                    {
                        best = in_;
                        edgeLit = 0.55 * dot(pe * side, sun) + 0.3 * dot(e, sun);       // (its facet's light: flat, one value a facet)
                    }
                }
                float soot = (1.0 - smoothstep(0.0, 0.5, abs(r - hole - 0.9 - 0.3 * rag))) * 0.45;
                f = mix(1.0, 1.0 - soot * 0.9, k);
                f = mix(f, 0.25, gap * k);                                                   // (the dark gap under a lifted edge)
                f = mix(f, clamp(0.72 + 0.7 * edgeLit, 0.3, 1.45), best * k);               // (bare torn metal, darker than paint, one facet lit)
                f = mix(f, 0.06, (1.0 - smoothstep(hole * 0.85, hole, r * (0.95 + 0.1 * rag))) * k); // (the hole, black)
            }
            else
            {
                // An entry (or a bore's hole): a pit pushed in, its wall on the light's far side lit; lighter chipped paint round it; soot.
                float rr = reach / size;
                float s0 = 1.0 - smoothstep(0.0, rr, r * (0.75 + 0.5 * rag));
                float soot = s0 * s0 * 0.85;
                float edge = 1.35 * (0.7 + 0.6 * Fb(vec2(ang * 2.4, r * 0.4) + sd));
                float chip = 1.0 - smoothstep(edge - 0.15, edge, r);
                chip = max(chip, step(0.74, Fb(u * 4.5 + sd * 3.0)) * (1.0 - smoothstep(edge, edge * 2.0, r)));
                float pit = kind < 0.5 || kind > 2.5 ? 1.0 - smoothstep(0.42, 0.55, r * (0.9 + 0.2 * rag)) : 0.0;
                float wall = dot(-dir2, sun);
                float pitF = 0.14 + 0.5 * max(wall, 0.0) * smoothstep(0.1, 0.45, r);
                f = mix(1.0, 1.5, chip * k);
                f = mix(f, pitF, pit * k);
                if (kind > 2.5)
                    f = mix(f, 0.05, (1.0 - smoothstep(0.26, 0.34, r * (0.85 + 0.3 * rag))) * k); // (a puncture: the round went on through, a black hole at the pit's middle)
                f *= 1.0 - soot * k * 0.9;
            }
            vec3 world = p + uOrigin;
            // The surface as drawn is multiplied (blend DST_COLOR, SRC_ALPHA: dst x (rgb + a), up to 2x), so a mark takes the light the
            // surface has, inside a dark ship or in the sun.
            float keep = ApplyFog(vec3(1.0), world).r - ApplyFog(vec3(0.0), world).r; // (1 less the fog's share)
            f = mix(1.0, f, keep);
            float a = min(f, 1.0);
            FragColor = vec4(vec3(f - a), a);
        }
        """;

    /// <summary>The marks of <paramref name="g"/>'s constructs, over the opaque world drawn so far (the frame's size <paramref name="w"/> x <paramref name="h"/>).</summary>
    public static void Draw(Renderer gfx, Game g, int w, int h, double now)
    {
        LastDrawn = 0;
        var world = g.Constructs;
        if (!On || _broken || world.HullHitCount == 0)
            return;
        var count = Fill(gfx, g, world);
        if (count == 0)
            return;
        var depth = PostFx.FreshDepth(gfx, w, h);
        if (depth == 0 || !_ready && !Init())
            return;
        try
        {
            var origin = gfx.Origin;
            var vp = gfx.ViewProjRelative;
            if (!Matrix4x4.Invert(vp, out var inv))
                return;
            var eye = gfx.CameraPosition - origin;
            var cam = gfx.CameraPosition;
            var fog = gfx.FogColor;
            var fogRange = gfx.FogRange;
            Native.glBindFramebuffer(GL_FRAMEBUFFER, Renderer.MainFbo);
            Native.glViewport(0, 0, w, h);
            _prog.Use();
            Native.glUniformMatrix4fv(_lVp, 1, false, &vp.M11);
            Native.glUniformMatrix4fv(_lInvVp, 1, false, &inv.M11);
            Native.glUniform3f(_lOrigin, origin.X, origin.Y, origin.Z);
            Native.glUniform3f(_lEye, eye.X, eye.Y, eye.Z);
            Native.glUniform3f(_lCam, cam.X, cam.Y, cam.Z);
            Native.glUniform3f(_lFog, fog.X, fog.Y, fog.Z);
            Native.glUniform2f(_lFogRange, fogRange.X, fogRange.Y);
            Native.glActiveTexture(GL_TEXTURE0 + UnitDepth);
            Native.glBindTexture(GL_TEXTURE_2D, depth);
            Native.glActiveTexture(GL_TEXTURE0);
            Native.glBindBuffer(GL_ARRAY_BUFFER, _inst);
            fixed (float* d = _data)
                Native.glBufferData(GL_ARRAY_BUFFER, count * Floats * sizeof(float), d, GL_STREAM_DRAW);
            var cull = Native.glIsEnabled((GlEnum)(uint)GlCapability.CullFace);
            Native.glDisable(GlCapability.CullFace);
            Native.glDisable(GlCapability.DepthTest);
            Native.glDepthMask(false);
            Native.glEnable(GlCapability.Blend);
            Native.glBlendFuncSeparate(GL_DST_COLOR, GL_SRC_ALPHA, GL_ZERO, GL_ONE); // (the back buffer's alpha is the bloom's mark: left alone)
            _vao.Bind();
            PerfCounters.Draw(36, count);
            Native.glDrawArraysInstanced(GL_TRIANGLES, 0, 36, count);
            Renderer.BlendDefault();
            Native.glDisable(GlCapability.Blend);
            Native.glEnable(GlCapability.DepthTest);
            Native.glDepthMask(true);
            if (cull)
                Native.glEnable(GlCapability.CullFace);
            LastDrawn = count;
        }
        catch (Exception ex)
        {
            _broken = true;
            Console.WriteLine($"[hitmarks] drawing off: {ex.Message}");
        }
        finally
        {
            gfx.Rebind();
        }
    }

    /// <summary>The instances of the marks in view, from the render origin, at each body's drawn pose. Returns their count.</summary>
    private static int Fill(Renderer gfx, Game g, ConstructWorld world)
    {
        Span<Vector4> view = stackalloc Vector4[6];
        TerrainRenderer.FrustumPlanes(gfx.ViewProj, view);
        var eye = gfx.CameraPosition;
        var origin = gfx.Origin;
        var alpha = g.TickAlpha;
        var n = 0;
        for (var k = 0; k < world.HullHitCount; k++)
        {
            ref var m = ref world.HullHits[k];
            if (m.Body == 0 || !world.HullHitLive(k, out var c))
                continue;
            c.WorldFrame(c.Parts[m.Part].Seg, out var q, out var t);
            var at = t + Vector3.Transform(m.Pos, q);
            var nn = Vector3.Transform(m.N, q);
            if (g.IsServer && c.PrevPos != c.Pos | c.PrevRot != c.Rot)
            {
                // The body's drawn pose (the host draws between its last two ticks).
                var bp = Vector3.Lerp(c.PrevPos, c.Pos, alpha);
                var turn = Quaternion.Slerp(c.PrevRot, c.Rot, alpha) * Quaternion.Conjugate(c.Rot);
                at = bp + Vector3.Transform(at - c.Pos, turn);
                nn = Vector3.Transform(nn, turn);
                q = turn * q;
            }
            var dist = Vector3.Distance(at, eye);
            if (dist > Seen)
                continue;
            var blast = m.Kind == HitKind.Blast;
            var size = m.Size * (0.85f + 0.3f * (m.Seed * 0.6180339f % 1f)); // (each a little different)
            // A round that struck at a shallow angle: its mark drawn out along its way, up to 2 to 1.
            var way = Vector3.Transform(m.Dir, q);
            var square = MathF.Abs(Vector3.Dot(way, nn));
            var stretch = blast ? 1f : Math.Clamp(1f / MathF.Max(square, 0.5f), 1f, 2f);
            var reach = size * (blast ? 1.5f : m.Kind == HitKind.Bore ? 3.6f : 3.2f) * stretch;
            if (!TerrainRenderer.Visible(view, at - new Vector3(reach), at + new Vector3(reach)))
                continue;
            // Under a pixel: no mark (a hand gun's at 300 m).
            if (reach * gfx.Proj.M22 * 400f < dist)
                continue;
            var half = 0.05f + reach * (blast ? 0.14f : 0.25f); // (a blast's soot reaches only just behind the face: a room seen through a window stays seen)
            // The mark's x on the face: the round's way across the face (so an exit's tear leans the way it went), turned by its seed.
            var x = way - nn * Vector3.Dot(way, nn);
            if (x.LengthSquared() < 1e-4f)
                x = MathF.Abs(nn.Y) < 0.9f ? Vector3.Cross(Vector3.UnitY, nn) : Vector3.Cross(Vector3.UnitX, nn);
            x = Vector3.Normalize(x);
            var strength = MathF.Min(1f, 0.75f + 0.05f * m.Count) * (1f - Math.Clamp((dist - Seen * 0.8f) / (Seen * 0.2f), 0f, 1f));
            var rel = at - origin;
            var o = n * Floats;
            _data[o] = rel.X;
            _data[o + 1] = rel.Y;
            _data[o + 2] = rel.Z;
            _data[o + 3] = reach;
            _data[o + 4] = nn.X;
            _data[o + 5] = nn.Y;
            _data[o + 6] = nn.Z;
            _data[o + 7] = half;
            _data[o + 8] = x.X;
            _data[o + 9] = x.Y;
            _data[o + 10] = x.Z;
            _data[o + 11] = m.Seed % 1000;
            _data[o + 12] = (float)m.Kind;
            _data[o + 13] = m.Exit ? stretch : -stretch;
            _data[o + 14] = size;
            _data[o + 15] = strength;
            n++;
        }
        return n;
    }

    private static bool Init()
    {
        try
        {
            var vs = CreateShader(GlShaderType.Vertex).SetSource(RenderCaps.Glsl(VertexSrc)).Compile();
            var fs = CreateShader(GlShaderType.Fragment).SetSource(RenderCaps.Glsl(FragmentSrc)).Compile();
            _prog = CreateProgram();
            Native.glAttachShader(_prog, vs);
            Native.glAttachShader(_prog, fs);
            Native.glLinkProgram(_prog);
            GlDebug.Label(GL_PROGRAM, _prog.Id, "HitMarks");
            int linked;
            Native.glGetProgramiv(_prog, GL_LINK_STATUS, &linked);
            if (linked == 0)
            {
                var log = stackalloc byte[2048];
                int len;
                Native.glGetProgramInfoLog(_prog, 2048, &len, log);
                throw new InvalidOperationException("shader link failed: " + System.Text.Encoding.UTF8.GetString(log, Math.Max(len, 0)));
            }
            vs.Dispose();
            fs.Dispose();
            Lighting.Upload(_prog);
            _prog.Use();
            Native.glUniform1i(Loc("uDepthTex\0"u8), (int)UnitDepth);
            _lVp = Loc("uVp\0"u8);
            _lInvVp = Loc("uInvVp\0"u8);
            _lOrigin = Loc("uOrigin\0"u8);
            _lEye = Loc("uEyeRel\0"u8);
            _lCam = Loc("uCam\0"u8);
            _lFog = Loc("uFog\0"u8);
            _lFogRange = Loc("uFogRange\0"u8);

            _vao = GenVertexArray();
            _vao.Bind();
            _cube = GenBuffer();
            Native.glBindBuffer(GL_ARRAY_BUFFER, _cube);
            var cube = stackalloc float[36 * 3];
            var v = 0;
            for (var a = 0; a < 3; a++)
                for (var s = -1; s <= 1; s += 2)
                {
                    // Face a, side s: corners counter-clockwise seen from outside (U x V along the face's way out).
                    var nrm = Vector3.Zero;
                    nrm[a] = s;
                    var uu = Vector3.Zero;
                    uu[(a + 1) % 3] = 1;
                    var vv = Vector3.Cross(nrm, uu);
                    Span<Vector3> c4 = [nrm - uu - vv, nrm + uu - vv, nrm + uu + vv, nrm - uu + vv];
                    foreach (var i in (ReadOnlySpan<int>)[0, 1, 2, 0, 2, 3])
                    {
                        cube[v++] = c4[i].X;
                        cube[v++] = c4[i].Y;
                        cube[v++] = c4[i].Z;
                    }
                }
            Native.glBufferData(GL_ARRAY_BUFFER, 36 * 3 * sizeof(float), cube, GL_STATIC_DRAW);
            Native.glVertexAttribPointer(0, 3, GL_FLOAT, false, 3 * sizeof(float), (void*)0);
            EnableVertexAttribArray(0);
            _inst = GenBuffer();
            Native.glBindBuffer(GL_ARRAY_BUFFER, _inst);
            Native.glBufferData(GL_ARRAY_BUFFER, Floats * sizeof(float), null, GL_STREAM_DRAW);
            for (uint a = 0; a < 4; a++)
            {
                Native.glVertexAttribPointer(1 + a, 4, GL_FLOAT, false, Floats * sizeof(float), (void*)(a * 4 * sizeof(float)));
                EnableVertexAttribArray(1 + a);
                Native.glVertexAttribDivisor(1 + a, 1);
            }
            Console.WriteLine("[hitmarks] renderer ready");
            _ready = true;
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[hitmarks] off, could not set up: {ex.Message}");
            _broken = true;
            return false;
        }
    }

    private static int Loc(ReadOnlySpan<byte> name)
    {
        fixed (byte* n = name)
            return Native.glGetUniformLocation(_prog, n);
    }
}
