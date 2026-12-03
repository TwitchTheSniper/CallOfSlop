using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// Water over flooded dug ground (PlanetEditsWater.cs): each flooded column gets a quad at its water's top, a few
/// millimetres over a top flush with it, gathered into one mesh per drawing block (<see cref="DigBlocks"/>) and drawn
/// with the dug ground's program, whose fragment shader shades a vertex whose fourth channel is under -1 as water of
/// that depth (waves, foam, the deep's colour), as the seas' own ground is. Only blocks whose water changed are made
/// again, within <see cref="DugRebuildMs"/> a frame.
/// </summary>
public sealed unsafe partial class PlanetRenderer
{
    /// <summary>How far a flood's quad sits over its level (m): over a column's top flush with the water (no coplanar faces).</summary>
    private const float FloodLift = 0.005f;

    private readonly Dictionary<int, DugMesh> _flood = new();
    private readonly Dictionary<int, int> _floodStamp = new(), _floodWant = new();
    private readonly List<int> _floodKeys = new();
    private readonly Dictionary<int, List<int>> _floodCols = new();
    private readonly Stack<List<int>> _floodListPool = new();
    private int _floodSeen = -1, _floodGeneration = -1, _floodTime = -2;
    private PlanetEdits? _floodEdits;
    private bool _floodLeft;

    /// <summary>Drawing blocks with water over dug ground (the perf window, checks).</summary>
    public int FloodBlocks => _flood.Count;

    /// <summary>Each frame: the flood's next slice (this peer's own), then the blocks whose water changed.</summary>
    private void UpdateFlood(Planetoid pl)
    {
        if (pl.EditsIfMade is not { } e)
            return;
        if (!ReferenceEquals(e, _floodEdits) || e.Generation != _floodGeneration)
        {
            ResetFlood();
            _floodEdits = e;
            _floodGeneration = e.Generation;
        }
        e.FloodStep(); // (a host's server steps its own planetoid's; a mirror or a client's is stepped here)
        if (!_headless && !_glReady)
            return; // (meshes wait for buffers)
        if (e.FloodVersion == _floodSeen && !_floodLeft)
            return;
        if (e.FloodVersion != _floodSeen)
        {
            _floodSeen = e.FloodVersion;
            GroupFlood(e);
        }
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var built = 0;
        _floodLeft = false;
        foreach (var key in _floodKeys)
        {
            var want = _floodWant.TryGetValue(key, out var w) ? w : 0;
            var have = _floodStamp.TryGetValue(key, out var h) ? h : 0;
            if (want == have)
                continue;
            if (built > 0 && System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds >= DugRebuildMs)
            {
                _floodLeft = true;
                break;
            }
            RebuildFloodBlock(pl, e, key);
            if (want == 0)
                _floodStamp.Remove(key);
            else
                _floodStamp[key] = want;
            built++;
        }
        if (!_floodLeft)
        {
            // (blocks with no water left drop out of the walk)
            _floodKeys.RemoveAll(k => !_floodWant.ContainsKey(k) && !_flood.ContainsKey(k));
        }
    }

    /// <summary>The flooded columns by block, each block's stamp of what it holds (0: no water), and the blocks to visit.</summary>
    private void GroupFlood(PlanetEdits e)
    {
        foreach (var l in _floodCols.Values)
        {
            l.Clear();
            _floodListPool.Push(l);
        }
        _floodCols.Clear();
        _floodWant.Clear();
        var per = e.BlocksPerSide;
        var cells = e.Sub * DigBlocks.Cells;
        var flooded = e.Flooded;
        for (var k = 0; k < flooded.Count; k++)
        {
            var c = flooded[k];
            if (!e.FloodColumn(c, out var face, out var ci, out var cj, out var level, out var top))
                continue;
            var key = (face * per + cj / cells) * per + ci / cells;
            if (!_floodCols.TryGetValue(key, out var list))
                _floodCols[key] = list = _floodListPool.Count > 0 ? _floodListPool.Pop() : new List<int>();
            list.Add(c);
            var stamp = _floodWant.TryGetValue(key, out var s) ? s : 17;
            stamp = (stamp * 31 + c) * 31 + BitConverter.SingleToInt32Bits(level) ^ BitConverter.SingleToInt32Bits(top) * 7;
            _floodWant[key] = stamp == 0 ? 1 : stamp;
        }
        foreach (var key in _floodWant.Keys)
            if (!_floodKeys.Contains(key))
                _floodKeys.Add(key);
        foreach (var key in _flood.Keys)
            if (!_floodWant.ContainsKey(key) && !_floodKeys.Contains(key))
                _floodKeys.Add(key);
    }

    private void RebuildFloodBlock(Planetoid pl, PlanetEdits e, int key)
    {
        if (_flood.Remove(key, out var old))
            FreeDugMesh(old);
        if (!_floodCols.TryGetValue(key, out var cols) || cols.Count == 0)
            return;
        e.BlockOf(key, out var bf, out var i0, out var j0);
        pl.DirOf(bf, i0 + DigBlocks.Cells / 2.0, j0 + DigBlocks.Cells / 2.0, out var ox, out var oy, out var oz);
        double cx = pl.Cx + ox * pl.Radius, cy = pl.Cy + oy * pl.Radius, cz = pl.Cz + oz * pl.Radius;
        var origin = new Vector3((float)cx, (float)cy, (float)cz);
        e.SkyBegin();
        _dugVerts.Clear();
        _dugIdx.Clear();
        var sub = (double)e.Sub;
        foreach (var c in cols)
        {
            if (!e.FloodColumn(c, out var face, out var ci, out var cj, out var level, out var top))
                continue;
            var depth = e.FloodDepth(c, level, top);
            var r = pl.Radius + level + FloodLift;
            Vector3 P(double fi, double fj)
            {
                pl.DirOf(face, fi, fj, out var x, out var y, out var z);
                return new Vector3((float)(pl.Cx + x * r - cx), (float)(pl.Cy + y * r - cy), (float)(pl.Cz + z * r - cz));
            }
            var a = P(ci / sub, cj / sub);
            var b = P((ci + 1) / sub, cj / sub);
            var cc = P((ci + 1) / sub, (cj + 1) / sub);
            var d = P(ci / sub, (cj + 1) / sub);
            pl.DirOf(face, (ci + 0.5) / sub, (cj + 0.5) / sub, out var ux, out var uy, out var uz);
            var n = new Vector3((float)ux, (float)uy, (float)uz);
            if (Vector3.Dot(Vector3.Cross(cc - a, d - b), n) < 0)
                (b, d) = (d, b);
            var col = new Vector4(0.1f, 0.25f, 0.3f, -1f - depth); // (the shader draws the water from its depth: the rgb is unused)
            var sky = DugSkyOff ? 1f : e.SkyAt(origin + (a + cc) * 0.5f, n); // (water down a mine is as dark as its walls: PlanetEdits.SkyAt)
            var b0 = (uint)_dugVerts.Count;
            _dugVerts.Add(new DugVertex { Pos = a, Normal = n, Color = col, Sky = sky });
            _dugVerts.Add(new DugVertex { Pos = b, Normal = n, Color = col, Sky = sky });
            _dugVerts.Add(new DugVertex { Pos = cc, Normal = n, Color = col, Sky = sky });
            _dugVerts.Add(new DugVertex { Pos = d, Normal = n, Color = col, Sky = sky });
            _dugIdx.Add(b0);
            _dugIdx.Add(b0 + 1);
            _dugIdx.Add(b0 + 2);
            _dugIdx.Add(b0);
            _dugIdx.Add(b0 + 2);
            _dugIdx.Add(b0 + 3);
        }
        if (_dugIdx.Count == 0)
            return;
        var m = new DugMesh { IndexCount = _dugIdx.Count, Origin = origin, Min = new Vector3(float.MaxValue), Max = new Vector3(float.MinValue) };
        foreach (var v in _dugVerts)
        {
            m.Min = Vector3.Min(m.Min, origin + v.Pos);
            m.Max = Vector3.Max(m.Max, origin + v.Pos);
        }
        _flood[key] = m;
        if (_headless || !_glReady)
            return;
        m.Vao = GenVertexArray();
        m.Vao.Bind();
        m.Vbo = GenBuffer();
        Native.glBindBuffer(GL_ARRAY_BUFFER, m.Vbo);
        var verts = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_dugVerts);
        fixed (DugVertex* p = verts)
            Native.glBufferData(GL_ARRAY_BUFFER, verts.Length * sizeof(DugVertex), p, GL_STATIC_DRAW);
        m.Ibo = GenBuffer();
        Native.glBindBuffer(GL_ELEMENT_ARRAY_BUFFER, m.Ibo);
        var idx = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_dugIdx);
        fixed (uint* p = idx)
            Native.glBufferData(GL_ELEMENT_ARRAY_BUFFER, idx.Length * sizeof(uint), p, GL_STATIC_DRAW);
        Native.glVertexAttribPointer(0, 3, GL_FLOAT, false, sizeof(DugVertex), (void*)0);
        Native.glVertexAttribPointer(1, 3, GL_FLOAT, false, sizeof(DugVertex), (void*)12);
        Native.glVertexAttribPointer(2, 4, GL_FLOAT, false, sizeof(DugVertex), (void*)24);
        Native.glVertexAttribPointer(3, 1, GL_FLOAT, false, sizeof(DugVertex), (void*)40);
        Native.glVertexAttribPointer(4, 1, GL_FLOAT, false, sizeof(DugVertex), (void*)44); // (its sky: mining brief K2)
        for (uint a = 0; a < 5; a++)
            EnableVertexAttribArray(a);
        _vao.Bind();
    }

    /// <summary>The flood's water, after the dug blocks (the program and its uniforms as <see cref="DrawDug"/> sets them).</summary>
    private void DrawFlood(Renderer gfx, Planetoid pl, ReadOnlySpan<Vector4> planes, Vector3 texOrigin, Matrix3x3 toLocal)
    {
        if (_flood.Count == 0)
            return;
        var vp = gfx.ViewProj;
        _dugProgram.Use();
        Native.glUniformMatrix4fv(_dlViewProj, 1, false, &vp.M11);
        var cam = gfx.CameraPosition;
        Native.glUniform3f(_dlCam, cam.X, cam.Y, cam.Z);
        var c = pl.Center;
        Native.glUniform3f(_dlCenter, c.X, c.Y, c.Z);
        Native.glUniform3f(_dlTexOrigin, texOrigin.X, texOrigin.Y, texOrigin.Z);
        Native.glUniformMatrix3fv(_dlToLocal, 1, false, &toLocal.M11);
        Native.glUniform1f(_dlDip, HorizonDip(pl, cam));
        Native.glUniform1i(_dlTex, 0);
        Native.glUniform1f(_dlGround, (float)Material.Dirt);
        Native.glUniform1f(_dlRock, (float)Material.Dirt);
        var fog = gfx.FogColor;
        Native.glUniform3f(_dlFog, fog.X, fog.Y, fog.Z);
        Native.glUniform2f(_dlFogRange, gfx.FogRange.X, gfx.FogRange.Y);
        if (_floodTime == -2)
            _floodTime = Uniform(_dugProgram, "uWaterTime\0"u8);
        if (_floodTime >= 0)
            Native.glUniform1f(_floodTime, (float)(WaterClock.Elapsed.TotalSeconds % 3600.0));
        // Where the dug blocks under it are drawn (DrawDug): under a level-0 page drawn this frame; past those the coarse
        // pages carry the dug tops as ground (PlanetRendererFar.cs) and no water yet.
        var reach = _range[Math.Min(2, _levels - 1)];
        var e = pl.EditsIfMade;
        foreach (var (key, m) in _flood)
        {
            if (m.IndexCount == 0 || e == null || !TerrainRenderer.Visible(planes, m.Min, m.Max))
                continue;
            if (FarDugOff)
            {
                if (!SphereTouchesBox(cam, reach, m.Min, m.Max))
                    continue;
            }
            else
            {
                e.BlockOf(key, out var face, out var i0, out var j0);
                if (!_pageOf.TryGetValue(KeyOf(face, 0, i0 / PageCells, j0 / PageCells), out var page) || _pageDrawn[page] != _frame)
                    continue;
            }
            Native.glUniform3f(_dlOrigin, m.Origin.X, m.Origin.Y, m.Origin.Z);
            m.Vao.Bind();
            PerfCounters.Draw(m.IndexCount);
            Native.glDrawElements(GL_TRIANGLES, m.IndexCount, GL_UNSIGNED_INT, (void*)0);
        }
        _vao.Bind();
    }

    private void ResetFlood()
    {
        foreach (var m in _flood.Values)
            FreeDugMesh(m);
        _flood.Clear();
        _floodStamp.Clear();
        _floodWant.Clear();
        _floodKeys.Clear();
        foreach (var l in _floodCols.Values)
        {
            l.Clear();
            _floodListPool.Push(l);
        }
        _floodCols.Clear();
        _floodSeen = -1;
        _floodLeft = false;
        _floodEdits = null;
        _floodGeneration = -1;
        _floodTime = -2;
    }
}
