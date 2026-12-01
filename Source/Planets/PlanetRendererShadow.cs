using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// The ground into the world shadow map (WorldShadows.cs): the pages already on the GPU whose quarters fall in the light's column, at the
/// levels the camera draws them (so the shadow's ground is the drawn ground), with a depth-only program on the ground's own vertex stage.
/// No frustum and no horizon test (a ridge behind you shades the valley ahead), and no pages asked for: a missing child draws as its parent.
/// </summary>
public sealed unsafe partial class PlanetRenderer
{
    private const string ShadowFs = """
        #version 460 core
        void main() { }
        """;

    private GlProgram _shadowProg;
    private int _sViewProj, _sCam, _sCenter, _sTexOrigin, _sMorph, _sPos, _sNrm;
    private bool _shadowReady, _shadowBroken;
    private readonly float[] _shadowInst = new float[MaxInstances * FloatsPerInstance];
    private int _shadowCount;

    /// <summary>Bumps when what the shadow draws could change (pages uploaded, a new planet).</summary>
    public int ShadowVersion => _made * 31 + _gen;

    /// <summary>Draws the ground in <paramref name="column"/> with <paramref name="viewProj"/> into the bound depth target; returns the quarters drawn.</summary>
    public int DrawShadow(in Matrix4x4 viewProj, Vector3 cam, in ShadowColumn column)
    {
        if (_src is not { } src || _headless || !_glReady || !InitShadow())
            return 0;
        _shadowCount = 0;
        for (var f = 0; f < 6; f++)
            SelectShadow(f, _levels - 1, 0, 0, cam, in column);
        if (_shadowCount == 0)
            return 0;
        _shadowProg.Use();
        var vp = viewProj;
        Native.glUniformMatrix4fv(_sViewProj, 1, false, &vp.M11);
        Native.glUniform3f(_sCam, cam.X, cam.Y, cam.Z);
        var c = src.Planet.Center;
        Native.glUniform3f(_sCenter, c.X, c.Y, c.Z);
        Native.glUniform3f(_sTexOrigin, 0f, 0f, 0f);
        fixed (Vector2* m = _morph)
            Native.glUniform2fv(_sMorph, MaxLevels, (float*)m);
        Native.glUniform1i(_sPos, PosUnit);
        Native.glUniform1i(_sNrm, NrmUnit);
        Native.glActiveTexture(GL_TEXTURE0 + PosUnit);
        Native.glBindTexture(GL_TEXTURE_2D_ARRAY, _posTex);
        Native.glActiveTexture(GL_TEXTURE0 + NrmUnit);
        Native.glBindTexture(GL_TEXTURE_2D_ARRAY, _nrmTex);
        Native.glActiveTexture(GL_TEXTURE0);
        _vao.Bind();
        Native.glBindBuffer(GL_ARRAY_BUFFER, _instVbo);
        Native.glBufferData(GL_ARRAY_BUFFER, MaxInstances * FloatsPerInstance * sizeof(float), null, GL_DYNAMIC_DRAW); // (orphan: the frame's own draw fills it again)
        fixed (float* p = _shadowInst)
            Native.glBufferSubData(GL_ARRAY_BUFFER, 0, (nint)_shadowCount * FloatsPerInstance * sizeof(float), p);
        PerfCounters.Draw(_indexCount * _shadowCount);
        Native.glDrawElementsInstanced(GL_TRIANGLES, _indexCount, GL_UNSIGNED_INT, (void*)0, _shadowCount);
        Native.glBindVertexArray(default);
        return _shadowCount;
    }

    private bool SelectShadow(int face, int level, int nx, int nz, Vector3 cam, in ShadowColumn column)
    {
        if (!_pageOf.TryGetValue(KeyOf(face, level, nx, nz), out var page))
            return false; // (not made: the parent's quarter stands in)
        var min = _pageMin[page * 5];
        var max = _pageMax[page * 5];
        if (!SphereTouchesBox(cam, _range[level], min, max))
            return false;
        if (!column.Touches(min, max))
            return true;
        var leaf = level == 0 || !SphereTouchesBox(cam, _range[level - 1], min, max);
        for (var q = 0; q < 4; q++)
        {
            if (!leaf && SelectShadow(face, level - 1, nx * 2 + (q & 1), nz * 2 + (q >> 1), cam, in column))
                continue;
            if (_shadowCount == MaxInstances || !column.Touches(_pageMin[page * 5 + 1 + q], _pageMax[page * 5 + 1 + q]))
                continue;
            var o = _shadowCount++ * FloatsPerInstance;
            var origin = _pageOrigin[page];
            _shadowInst[o] = origin.X;
            _shadowInst[o + 1] = origin.Y;
            _shadowInst[o + 2] = origin.Z;
            _shadowInst[o + 3] = page;
            _shadowInst[o + 4] = (q & 1) * Quarter;
            _shadowInst[o + 5] = (q >> 1) * Quarter;
            _shadowInst[o + 6] = level;
            _shadowInst[o + 7] = (float)(_cell * (1 << level));
        }
        return true;
    }

    private bool InitShadow()
    {
        if (_shadowReady || _shadowBroken)
            return _shadowReady;
        try
        {
            var vs = CreateShader(GlShaderType.Vertex).SetSource(RenderCaps.Glsl(VertexSrc)).Compile();
            var fs = CreateShader(GlShaderType.Fragment).SetSource(RenderCaps.Glsl(ShadowFs)).Compile();
            _shadowProg = CreateProgram();
            Native.glAttachShader(_shadowProg, vs);
            Native.glAttachShader(_shadowProg, fs);
            Native.glLinkProgram(_shadowProg);
            GlDebug.Label(GL_PROGRAM, _shadowProg.Id, "PlanetShadow");
            int linked;
            Native.glGetProgramiv(_shadowProg, GL_LINK_STATUS, &linked);
            vs.Dispose();
            fs.Dispose();
            if (linked == 0)
            {
                var log = stackalloc byte[2048];
                int len;
                Native.glGetProgramInfoLog(_shadowProg, 2048, &len, log);
                throw new InvalidOperationException("the ground's shadow program did not link: " + System.Text.Encoding.UTF8.GetString(log, len));
            }
            _sViewProj = Loc("uViewProj\0"u8);
            _sCam = Loc("uCam\0"u8);
            _sCenter = Loc("uCenter\0"u8);
            _sTexOrigin = Loc("uTexOrigin\0"u8);
            _sMorph = Loc("uMorph\0"u8);
            _sPos = Loc("uPos\0"u8);
            _sNrm = Loc("uNrm\0"u8);
            _shadowReady = true;
        }
        catch (Exception ex)
        {
            _shadowBroken = true;
            Console.WriteLine($"[planet] ground shadows off: {ex.Message}");
        }
        return _shadowReady;

        int Loc(ReadOnlySpan<byte> name)
        {
            fixed (byte* p = name)
                return Native.glGetUniformLocation(_shadowProg, p);
        }
    }
}
