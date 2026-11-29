using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// The ship light bake's tracer on the GPU (step 4 of the OpenGL 4.6 plan, 2026-11-29): what <see cref="ShipLightBake"/>'s
/// <c>LightOne</c> does on the CPU, lamp by lamp, as a compute shader, the same cells, the same rays and the same sums. The bake's
/// worker does everything else as before (the triangles, the trees, the voxels, each lamp's flood: now on the pool, and the packing
/// of the sums into the atlas); it hands a <see cref="Job"/> to <see cref="Run"/>, which waits while the main thread's
/// <see cref="Pump"/> (once a frame, from <see cref="Renderer.BeginFrame"/>) sends its data a few megabytes a frame and runs its
/// lamps within <see cref="BudgetMs"/> of GPU time a frame (measured with a timer query). Per lamp there are two dispatches, one
/// thread per voxel its flood reached: the coarse lattice's visibility (one ray set a voxel), then each of its 8 cells' light,
/// read from the coarse corners where they agree, else traced, added to the cell's six sums (one thread a cell: no atomics).
/// <para>
/// The sums are made in batches of at most <see cref="MaxSlots"/> bricks (12 KB each), copied into a mapped buffer when a batch is
/// done, and added into the bake's own sums by the worker (RGB9E5 is no image format: the worker packs them into the atlas as before).
/// When there is no context (a headless check) or the GPU can't (no compute program, a tree too deep), the CPU's tracer runs;
/// <c>--cpu-light-bake</c> forces it. The CPU's tracer stays the reference: <c>--design-check NAME --light-bake --gpu</c> bakes both
/// and compares them cell by cell.
/// </para>
/// </summary>
public static unsafe class ShipLightGpu
{
    /// <summary>The GPU's tracer can take a job: a context whose tracer compiled, and frames that pump it.</summary>
    public static volatile bool Usable;

    /// <summary>The CPU's tracer always (<c>--cpu-light-bake</c>, or a check comparing the two).</summary>
    public static volatile bool Off;

    /// <summary>The GPU time a frame's lamps may take (ms; a check that pumps in a loop gives more).</summary>
    public static float BudgetMs = 2f;

    /// <summary>The most bricks of sums in one batch (12 KB each), and what a frame may send (bytes).</summary>
    public static int MaxSlots = 8192;

    private const int UploadPerFrame = 4 << 20;
    private const int SumsPerBrick = ShipLightBake.Brick * ShipLightBake.Brick * ShipLightBake.Brick * 6;
    private const int EntryWords = 40;

    /// <summary>The most coarse words a group of lamps run together holds (64 MB).</summary>
    private const long CoarseCap = 16 << 20;
    private const int StackMax = 60; // (the shader's stack is 64)

    /// <summary>Can the trees go to the GPU (each shallow enough for the shader's stack)?</summary>
    internal static bool Fits(ShipLightBake.Bvh still, ShipLightBake.Bvh doors, ShipLightBake.Bvh? old) =>
        !Off && still.Depth <= StackMax && doors.Depth <= StackMax && (old == null || old.Depth <= StackMax);

    /// <summary>A bake's lamps for the GPU: the grid, the trees (the doors now and, for a door's bake, as they were), the lamps' passes and the sums they go into.</summary>
    internal sealed class Job(string name, Vector3 origin, float cell, int nx, int ny, int nz, ShipLightBake.Bvh still, ShipLightBake.Bvh doors, ShipLightBake.Bvh? old,
        List<ShipLightBake.GpuLamp> lamps, ShipLightBake.Accum sums)
    {
        public readonly string Name = name;
        public readonly Vector3 Origin = origin;
        public readonly float Cell = cell;
        public readonly int BX = (nx + ShipLightBake.Brick - 1) / ShipLightBake.Brick, BY = (ny + ShipLightBake.Brick - 1) / ShipLightBake.Brick, BZ = (nz + ShipLightBake.Brick - 1) / ShipLightBake.Brick;
        public readonly ShipLightBake.Bvh Still = still, Doors = doors;
        public readonly ShipLightBake.Bvh? Old = old;
        public readonly List<ShipLightBake.GpuLamp> Lamps = lamps;
        public readonly ShipLightBake.Accum Sums = sums;

        // (made by the worker before it's queued)
        public uint[] StillWords = [], DoorWords = [], Entries = [], Lists = []; // (Entries, Lists and the maps pooled: given back when it finishes)
        public int DoorWordCount, EntryWords, ListWords, OldAt; // (OldAt: where the old doors' tree starts in DoorWords, in vec4s)
        public int CoarseWords;
        public readonly List<(int E0, int E1, int[] Bricks, uint[] Map)> Batches = [];
        // (each batch's lamps in groups whose coarse lattices fit side by side: a group's coarse threads go in one dispatch, then its cells,
        // so a door's few lamps fill the GPU together instead of one after another; G0 is the batch's first group)
        public readonly List<(int E0, int E1, uint Coarse, uint Fine)> Groups = [];
        public readonly List<int> G0 = [];

        // (the handshake: the main thread says a batch is in the mapped buffer, the worker that it has taken it; or the job is off)
        public readonly SemaphoreSlim Ready = new(0), Consumed = new(0);
        public volatile bool Failed, Cancelled, Finished;
        public byte* Staging;
        public long Rays;
        public uint Missing, Overflow;
        public double GpuMs;
        public int Frames;
    }

    private static readonly ConcurrentQueue<Job> Queue = new();

    /// <summary>Bakes <paramref name="j"/>'s lamps into its sums on the GPU (the bake's worker; waits for the frames that run it). The rays, or -1 when it couldn't: <paramref name="how"/> "untouched" if nothing was added to the sums.</summary>
    internal static long Run(Job j, out string how)
    {
        var sw = Stopwatch.StartNew();
        Prepare(j);
        var prep = sw.Elapsed.TotalMilliseconds;
        Queue.Enqueue(j);
        var touched = false;
        try
        {
            for (var b = 0; b < j.Batches.Count; b++)
            {
                if (!Wait(j.Ready, j))
                {
                    how = touched ? "failed" : "untouched";
                    return -1;
                }
                var (_, _, bricks, _) = j.Batches[b];
                for (var k = 0; k < bricks.Length; k++)
                    j.Sums.AddBrick(bricks[k], new ReadOnlySpan<float>(j.Staging + (long)k * SumsPerBrick * 4, SumsPerBrick));
                touched = true;
                j.Consumed.Release();
            }
        }
        finally
        {
            if (!j.Finished)
                j.Cancelled = true;
        }
        // (finished: the main thread reads none of them again; a job given up keeps its arrays, which a frame may still be sending from)
        ArrayPool<uint>.Shared.Return(j.Lists);
        ArrayPool<uint>.Shared.Return(j.Entries);
        foreach (var b in j.Batches)
            ArrayPool<uint>.Shared.Return(b.Map);
        if (j.Missing > 0 || j.Overflow > 0)
            Console.WriteLine($"[shiplight] \"{j.Name}\": the GPU's tracer found {j.Missing:N0} cells with no brick and {j.Overflow:N0} rays past its stack");
        how = $"{j.Lamps.Count} lamp passes in {j.Batches.Count} batch(es), {j.GpuMs:0.0} ms of GPU over {j.Frames} frames, {prep:0} ms to lay out, {sw.Elapsed.TotalMilliseconds:0} ms in all";
        return j.Rays;
    }

    /// <summary>Waits for <paramref name="s"/>; false when the job failed or no frame has pumped for 60 s (nothing will run it: the window shut).</summary>
    private static bool Wait(SemaphoreSlim s, Job j)
    {
        while (true)
        {
            if (j.Failed)
                return false;
            if (s.Wait(250))
                return !j.Failed;
            if (Environment.TickCount64 - Volatile.Read(ref _lastPump) > 60_000)
            {
                Console.WriteLine($"[shiplight] \"{j.Name}\": no frame ran the GPU's tracer for 60 s: the CPU's");
                return false;
            }
        }
    }

    /// <summary>The job's data as the shader reads it, and its batches (worker).</summary>
    private static void Prepare(Job j)
    {
        // The trees: the still parts' (kept with the tree, and on the GPU from bake to bake), the doors' now and as they were (each job's).
        j.StillWords = j.Still.GpuWords();
        var now = j.Doors.GpuWords();
        var old = j.Old?.GpuWords() ?? [];
        j.DoorWords = new uint[Math.Max(4, now.Length + old.Length)];
        now.CopyTo(j.DoorWords, 0);
        old.CopyTo(j.DoorWords, now.Length);
        (j.DoorWordCount, j.OldAt) = (now.Length + old.Length, now.Length / 4);
        // Each lamp's pass (36 words) and its voxels, one list after another.
        var total = 0L;
        foreach (var l in j.Lamps)
            total += l.List.Length;
        (j.ListWords, j.EntryWords) = ((int)Math.Max(1, total), Math.Max(1, j.Lamps.Count) * EntryWords);
        j.Lists = ArrayPool<uint>.Shared.Rent(j.ListWords);
        j.Entries = ArrayPool<uint>.Shared.Rent(j.EntryWords);
        var at = 0;
        for (var e = 0; e < j.Lamps.Count; e++)
        {
            var g = j.Lamps[e];
            g.List.CopyTo(j.Lists, at);
            var w = j.Entries.AsSpan(e * EntryWords, EntryWords);
            F(w, 0, g.L.At);
            F(w, 4, g.L.Half);
            F(w, 8, g.L.Face);
            F(w, 12, g.L.Colour);
            (w[16], w[17], w[18], w[19]) = ((uint)g.X0, (uint)g.Y0, (uint)g.Z0, (uint)at);
            (w[20], w[21], w[22], w[23]) = ((uint)g.X1, (uint)g.Y1, (uint)g.Z1, (uint)g.List.Length);
            (w[24], w[25], w[26], w[27]) = ((uint)g.NX, (uint)g.NY, (uint)g.NZ, (g.Neg ? 1u : 0u) | (g.Only ? 2u : 0u) | (g.Old && j.Old != null ? 4u : 0u));
            F(w, 28, g.DoorLo);
            F(w, 32, g.DoorHi);
            at += g.List.Length;
        }
        // The batches: lamps in order while the bricks they touch fit.
        var nb = j.BX * j.BY * j.BZ;
        var inBatch = ArrayPool<int>.Shared.Rent(nb);
        var seen = ArrayPool<int>.Shared.Rent(nb);
        Array.Clear(inBatch, 0, nb);
        Array.Clear(seen, 0, nb);
        var batch = 1;
        var bricks = new List<int>();
        var mine = new List<int>();
        var e0 = 0;
        for (var e = 0; e < j.Lamps.Count; e++)
        {
            var g = j.Lamps[e];
            mine.Clear();
            int vx0 = g.X0 >> 1, vy0 = g.Y0 >> 1, vz0 = g.Z0 >> 1;
            foreach (var v in g.List)
            {
                int bx = (vx0 + (int)(v & 1023)) >> 2, by = (vy0 + (int)(v >> 10 & 1023)) >> 2, bz = (vz0 + (int)(v >> 20)) >> 2;
                if (bx >= j.BX || by >= j.BY || bz >= j.BZ)
                    continue; // (a coarse voxel past the grid's last cell: no cell of its is lit)
                var bi = (bz * j.BY + by) * j.BX + bx;
                if (seen[bi] == e + 1)
                    continue;
                seen[bi] = e + 1;
                mine.Add(bi);
            }
            var fresh = 0;
            foreach (var bi in mine)
                if (inBatch[bi] != batch)
                    fresh++;
            if (bricks.Count > 0 && bricks.Count + fresh > MaxSlots)
            {
                Close(e);
                batch++;
            }
            foreach (var bi in mine)
                if (inBatch[bi] != batch)
                {
                    inBatch[bi] = batch;
                    bricks.Add(bi);
                }
        }
        Close(j.Lamps.Count);
        ArrayPool<int>.Shared.Return(inBatch);
        ArrayPool<int>.Shared.Return(seen);
        // The groups: each lamp's coarse lattice after the one before it while they fit, and where its threads start in the group's two dispatches.
        foreach (var (b0, b1, _, _) in j.Batches)
        {
            j.G0.Add(j.Groups.Count);
            var g0 = b0;
            long cw = 0;
            uint nc = 0, nf = 0;
            for (var e = b0; e < b1; e++)
            {
                var g = j.Lamps[e];
                long words = g.Empty ? 0 : (long)g.NX * g.NY * g.NZ;
                if (e > g0 && cw + words > CoarseCap)
                {
                    j.Groups.Add((g0, e, nc, nf));
                    (g0, cw, nc, nf) = (e, 0, 0, 0);
                }
                var n = g.Empty ? 0u : (uint)g.List.Length;
                var w = j.Entries.AsSpan(e * EntryWords, EntryWords);
                (w[36], w[37], w[38], w[39]) = ((uint)cw, nc, nf, 0u);
                (cw, nc, nf) = (cw + words, nc + n, nf + n * 8);
                j.CoarseWords = (int)Math.Max(j.CoarseWords, cw);
            }
            j.Groups.Add((g0, b1, nc, nf));
        }
        j.G0.Add(j.Groups.Count);

        void Close(int e1)
        {
            if (e1 <= e0 && j.Batches.Count > 0)
                return;
            var map = ArrayPool<uint>.Shared.Rent(nb);
            Array.Clear(map, 0, nb);
            for (var k = 0; k < bricks.Count; k++)
                map[bricks[k]] = (uint)k + 1;
            j.Batches.Add((e0, e1, [.. bricks], map));
            bricks.Clear();
            e0 = e1;
        }

        static void F(Span<uint> w, int o, Vector3 v) =>
            (w[o], w[o + 1], w[o + 2], w[o + 3]) = (BitConverter.SingleToUInt32Bits(v.X), BitConverter.SingleToUInt32Bits(v.Y), BitConverter.SingleToUInt32Bits(v.Z), 0u);
    }

    // ---- The main thread's side -------------------------------------------------------------------------------------------

    private static long _lastPump = Environment.TickCount64;
    private static long _pumpFrame = -1;
    private static bool _tried;
    private static GlCompute? _kernel;
    private static int _uE0, _uE1, _uFine, _uStart, _uN, _uOrigin, _uCell, _uBricks, _uStill, _uNow, _uOld;
    private static Pass? _run;

    /// <summary>Where the job running now is: its buffers, what is sent, the batch, the lamp and how far through its threads.</summary>
    private sealed class Pass(Job job)
    {
        public readonly Job Job = job;
        public GlBuffer Doors, Entries, Lists, Coarse, Map, Sums, Count, Staging;
        public StillTree Still = null!;
        public long MapSent = -1;
        public long StagingBytes;
        public readonly List<(GlBuffer Buffer, uint[] Data, long Bytes, long Done)> Sends = [];
        public int Batch = -1, Group, Phase; // (phase 0 coarse, 1 fine)
        public uint At;
        public bool InBatch, Copying, Waiting, Done;
        public long ListsSent;
        public GlSync Fence;
        public bool Fenced;
        public readonly GlQuery[] Timers = new GlQuery[4];
        public readonly bool[] TimerOn = new bool[4];
        public int TimerAt;
        public long StartTicks = Stopwatch.GetTimestamp();
    }

    /// <summary>
    /// The threads (a coarse one counting 8) a frame sends, steered by the timers: up a quarter while a frame's share took no more than
    /// the budget, down to what the budget would have allowed when it took more, never under <see cref="MinThreads"/>. Not a cost a
    /// thread: a dispatch takes at least as long as its slowest thread, so a small one costs far more a thread than a big one, and an
    /// estimate a thread talked down by small dispatches kept them small (Karl's PC: a whole bake after three doors at 2 ms a frame took
    /// 2,479 frames and 7.9 s of GPU, against 0.3 s unpaced).
    /// </summary>
    private static double _frameThreads = 1 << 18;

    private const double MinThreads = 16384, MaxThreads = 1 << 26;

    /// <summary>
    /// Once a frame on the main thread (the context current): runs the job in hand a frame's worth, or takes the next. Leaves no
    /// program or buffer bound that the frame relies on (its storage bindings are 8-15, which nothing else uses).
    /// </summary>
    public static void Pump(long frame)
    {
        if (frame == _pumpFrame)
            return;
        _pumpFrame = frame;
        Volatile.Write(ref _lastPump, Environment.TickCount64);
        if (!_tried)
        {
            _tried = true;
            Usable = Init();
        }
        if (_run == null)
        {
            while (Queue.TryDequeue(out var j))
            {
                if (j.Cancelled)
                    continue;
                if (!Usable)
                {
                    j.Failed = true;
                    continue;
                }
                _run = new Pass(j);
                try
                {
                    Start(_run);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[shiplight] \"{j.Name}\": the GPU's tracer couldn't start: {ex.Message}");
                    j.Failed = true;
                    Free(_run);
                    _run = null;
                    continue;
                }
                break;
            }
            if (_run == null)
                return;
        }
        try
        {
            Step(_run);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[shiplight] the GPU's tracer failed: {ex.Message}");
            _run.Job.Failed = true;
            _run.Done = true;
        }
        if (_run.Done || _run.Job.Cancelled)
        {
            Free(_run);
            _run = null;
        }
    }

    private static bool Init()
    {
        if (!RenderCaps.Ready)
            return false;
        int blocks = 0, bindings = 0;
        long size = 0;
        Native.glGetIntegerv(GL_MAX_COMPUTE_SHADER_STORAGE_BLOCKS, &blocks);
        Native.glGetIntegerv(GL_MAX_SHADER_STORAGE_BUFFER_BINDINGS, &bindings);
        if (Native.glGetInteger64v != null)
            Native.glGetInteger64v(GL_MAX_SHADER_STORAGE_BLOCK_SIZE, &size);
        if (blocks < 8 || bindings < 16)
        {
            Console.WriteLine($"[shiplight] the GPU's tracer is off: {blocks} storage blocks in a compute shader, {bindings} bindings (it needs 8 and 16)");
            return false;
        }
        if (size > 0)
            MaxSlots = (int)Math.Clamp(size / (SumsPerBrick * 4L), 1, MaxSlots);
        _kernel = GlCompute.Create(Src, "ShipLightGpu.trace");
        if (_kernel == null)
            return false;
        var p = _kernel.Program;
        _uE0 = Loc(p, "uE0"u8);
        _uE1 = Loc(p, "uE1"u8);
        _uFine = Loc(p, "uFine"u8);
        _uStart = Loc(p, "uStart"u8);
        _uN = Loc(p, "uN"u8);
        _uOrigin = Loc(p, "uOrigin"u8);
        _uCell = Loc(p, "uCell"u8);
        _uBricks = Loc(p, "uBricks"u8);
        _uStill = Loc(p, "uStill"u8);
        _uNow = Loc(p, "uNow"u8);
        _uOld = Loc(p, "uOld"u8);
        Console.WriteLine($"[shiplight] the GPU's tracer is ready ({RenderCaps.Renderer}; batches of {MaxSlots:N0} bricks)");
        return true;
    }

    private static int Loc(GlProgram p, ReadOnlySpan<byte> name)
    {
        fixed (byte* n = name)
            return Native.glGetUniformLocation(p, n);
    }

    private static GlBuffer Make(long bytes, uint flags, string label)
    {
        GlBuffer b;
        Native.glCreateBuffers(1, &b);
        Native.glNamedBufferStorage(b, (nint)Math.Max(16, bytes), null, flags);
        GlDebug.Label(GL_BUFFER, b.Id, label);
        return b;
    }

    private static void Start(Pass r)
    {
        var j = r.Job;
        const uint dyn = GL_DYNAMIC_STORAGE_BIT;
        r.Still = TreeOf(j.Still, j.StillWords);
        r.Doors = Make(j.DoorWordCount * 4L, dyn, "shiplight doors");
        r.Entries = Make(j.EntryWords * 4L, dyn, "shiplight lamps");
        r.Lists = Make(j.ListWords * 4L, dyn, "shiplight voxels");
        r.Coarse = Make(Math.Max(1, j.CoarseWords) * 4L, 0, "shiplight coarse");
        r.Map = Make((long)j.BX * j.BY * j.BZ * 4, dyn, "shiplight bricks");
        var most = 1;
        foreach (var b in j.Batches)
            most = Math.Max(most, b.Bricks.Length);
        r.StagingBytes = (long)most * SumsPerBrick * 4;
        r.Sums = Make(r.StagingBytes, 0, "shiplight sums");
        r.Count = Make(16, dyn, "shiplight count");
        const uint read = GL_MAP_READ_BIT | GL_MAP_PERSISTENT_BIT | GL_MAP_COHERENT_BIT;
        r.Staging = Make(r.StagingBytes, read | GL_CLIENT_STORAGE_BIT, "shiplight read");
        j.Staging = (byte*)Native.glMapNamedBufferRange(r.Staging, 0, (nint)r.StagingBytes, read);
        if (j.Staging == null)
            throw new InvalidOperationException("could not map the read-back buffer");
        Native.glClearNamedBufferSubData(r.Coarse, GL_R32UI, 0, (nint)(Math.Max(1, j.CoarseWords) * 4L), GL_RED_INTEGER, GL_UNSIGNED_INT, null);
        Native.glClearNamedBufferSubData(r.Count, GL_R32UI, 0, 16, GL_RED_INTEGER, GL_UNSIGNED_INT, null);
        r.Sends.Add((r.Still.Buffer, j.StillWords, j.StillWords.Length * 4L, r.Still.Sent)); // (none left when the tree is on the GPU from an earlier bake)
        r.Sends.Add((r.Doors, j.DoorWords, j.DoorWordCount * 4L, 0));
        r.Sends.Add((r.Entries, j.Entries, j.EntryWords * 4L, 0));
        r.Sends.Add((r.Lists, j.Lists, j.ListWords * 4L, 0)); // (the last: a lamp runs once its own voxels are sent)
        for (var i = 0; i < r.Timers.Length; i++)
        {
            GlQuery q;
            Native.glGenQueries(1, &q);
            r.Timers[i] = q;
        }
    }

    /// <summary>A still tree on the GPU, kept from bake to bake (a door's bake sends only the doors'), and how much of it is sent.</summary>
    private sealed class StillTree(ShipLightBake.Bvh tree, GlBuffer buffer)
    {
        public readonly ShipLightBake.Bvh Tree = tree;
        public readonly GlBuffer Buffer = buffer;
        public long Sent;
    }

    private static readonly List<StillTree> _trees = [];
    private const int KeptTrees = 3;

    /// <summary>The still tree's buffer, made (and the least lately used let go past <see cref="KeptTrees"/>) when it isn't kept.</summary>
    private static StillTree TreeOf(ShipLightBake.Bvh tree, uint[] words)
    {
        for (var i = 0; i < _trees.Count; i++)
            if (_trees[i].Tree == tree)
            {
                var t = _trees[i];
                _trees.RemoveAt(i);
                _trees.Add(t);
                return t;
            }
        if (_trees.Count >= KeptTrees)
        {
            var b = _trees[0].Buffer;
            Native.glDeleteBuffers(1, &b);
            _trees.RemoveAt(0);
        }
        var made = new StillTree(tree, Make(words.Length * 4L, GL_DYNAMIC_STORAGE_BIT, "shiplight still"));
        _trees.Add(made);
        return made;
    }

    private static void Free(Pass r)
    {
        if (r.Fenced)
            Native.glDeleteSync(r.Fence);
        if (r.Staging.Id != 0)
            Native.glUnmapNamedBuffer(r.Staging);
        r.Job.Staging = null;
        foreach (var b in new[] { r.Doors, r.Entries, r.Lists, r.Coarse, r.Map, r.Sums, r.Count, r.Staging })
            if (b.Id != 0)
            {
                var x = b;
                Native.glDeleteBuffers(1, &x);
            }
        for (var i = 0; i < r.Timers.Length; i++)
            if (r.Timers[i].Id != 0)
            {
                var q = r.Timers[i];
                Native.glDeleteQueries(1, &q);
            }
    }

    /// <summary>Sends up to <paramref name="bytes"/> of what is waiting; the bytes left of the frame's share.</summary>
    private static long Send(Pass r, long bytes)
    {
        for (var i = 0; i < r.Sends.Count && bytes > 0; i++)
        {
            var (buf, data, all, done) = r.Sends[i];
            if (done >= all)
                continue;
            var n = Math.Min(bytes, all - done);
            fixed (uint* p = data)
                Native.glNamedBufferSubData(buf, (nint)done, (nint)n, (byte*)p + done);
            r.Sends[i] = (buf, data, all, done + n);
            bytes -= n;
            if (i == 0)
                r.Still.Sent = done + n;
            if (data == r.Job.Lists)
                r.ListsSent = done + n;
        }
        return bytes;
    }

    private static void Step(Pass r)
    {
        var j = r.Job;
        j.Frames++;
        Timers(r);
        // A batch copied out: wait for its fence, then for the worker to take it.
        if (r.Waiting)
        {
            var w = (uint)Native.glClientWaitSync(r.Fence, GL_SYNC_FLUSH_COMMANDS_BIT, 0);
            if (w == GL_WAIT_FAILED)
                throw new InvalidOperationException("a fence wait failed");
            if (w != GL_ALREADY_SIGNALED && w != GL_CONDITION_SATISFIED)
                return;
            Native.glDeleteSync(r.Fence);
            r.Fenced = false;
            r.Waiting = false;
            if (r.Batch >= j.Batches.Count - 1)
            {
                // (the last: the counters and the timers, before the worker hears; the buffers go once it has taken the batch)
                uint* c = stackalloc uint[4];
                Native.glGetNamedBufferSubData(r.Count, 0, 16, c);
                (j.Rays, j.Missing, j.Overflow) = (c[0], c[1], c[2]);
                Timers(r, wait: true);
                j.Finished = true;
            }
            j.Ready.Release();
            r.Copying = true;
            return;
        }
        if (r.Copying)
        {
            if (!j.Consumed.Wait(0))
                return;
            r.Copying = false;
            if (r.Batch >= j.Batches.Count - 1)
            {
                r.Done = true;
                return;
            }
        }
        if (r.Done)
            return;
        var bytes = Send(r, UploadPerFrame);
        if (r.Sends[0].Done < r.Sends[0].Bytes || r.Sends[1].Done < r.Sends[1].Bytes || r.Sends[2].Done < r.Sends[2].Bytes)
            return; // (the trees and the lamps first)
        if (r.Batch < 0 || r.Group >= j.G0[r.Batch + 1] && !r.InBatch)
        {
            r.Batch++;
            r.Group = j.G0[r.Batch];
            (r.Phase, r.At, r.MapSent) = (0, 0, 0);
            if (j.Batches[r.Batch].Bricks.Length > 0)
                Native.glClearNamedBufferSubData(r.Sums, GL_R32F, 0, (nint)((long)j.Batches[r.Batch].Bricks.Length * SumsPerBrick * 4), GL_RED, GL_FLOAT, null);
            r.InBatch = true;
        }
        if (r.MapSent < (long)j.BX * j.BY * j.BZ * 4)
        {
            // (the batch's brick map, within the frame's share: up to 16 MB on the biggest grid)
            var all = (long)j.BX * j.BY * j.BZ * 4;
            var n = Math.Min(Math.Max(bytes, 0), all - r.MapSent);
            if (n > 0)
                fixed (uint* p = j.Batches[r.Batch].Map)
                    Native.glNamedBufferSubData(r.Map, (nint)r.MapSent, (nint)n, (byte*)p + r.MapSent);
            r.MapSent += n;
            bytes -= n;
            if (r.MapSent < all)
                return;
        }
        // The lamps: as many threads as the frame's GPU time allows, each group's coarse pass then its cells.
        var budget = _frameThreads;
        var timed = false;
        var used = 0.0;
        var groupEnd = j.G0[r.Batch + 1];
        _kernel!.Program.Use();
        while (r.Group < groupEnd && used < budget)
        {
            var gr = j.Groups[r.Group];
            var last = gr.E1 - 1;
            var off = (long)j.Entries[last * EntryWords + 19];
            if ((off + j.Lamps[last].List.Length) * 4 > r.ListsSent && r.Sends[3].Done < r.Sends[3].Bytes)
                break; // (its voxels aren't all sent yet: next frame)
            var n = r.Phase == 0 ? gr.Coarse : gr.Fine;
            if (n == 0)
            {
                (r.Group, r.Phase, r.At) = (r.Group + 1, 0, 0);
                continue;
            }
            if (!timed)
            {
                timed = true;
                BeginTimer(r);
                Bind(r);
            }
            var take = (uint)Math.Min(n - r.At, Math.Max(64.0, (budget - used) / (r.Phase == 0 ? 8.0 : 1.0)));
            Native.glUniform1i(_uE0, gr.E0);
            Native.glUniform1i(_uE1, gr.E1);
            Native.glUniform1i(_uFine, r.Phase);
            Native.glUniform1ui(_uStart, r.At);
            Native.glUniform1ui(_uN, r.At + take);
            var groups = (take + 63) / 64;
            uint gx = Math.Min(groups, 65535u), gy = (groups + gx - 1) / gx;
            Native.glDispatchCompute(gx, gy, 1);
            GlCompute.Barrier(GL_SHADER_STORAGE_BARRIER_BIT);
            used += take * (r.Phase == 0 ? 8.0 : 1.0); // (a coarse thread casts a voxel's rays; a cell's mostly reads its corners)
            r.At += take;
            if (r.At >= n)
            {
                if (r.Phase == 0)
                    (r.Phase, r.At) = (1, 0);
                else
                    (r.Group, r.Phase, r.At) = (r.Group + 1, 0, 0);
            }
        }
        if (timed)
        {
            Native.glEndQuery(GL_TIME_ELAPSED);
            _timedThreads[r.TimerAt] = used;
            r.TimerAt = (r.TimerAt + 1) % r.Timers.Length;
        }
        if (r.Group >= groupEnd)
        {
            // The batch's sums into the mapped buffer, fenced; the worker adds them to its own.
            Native.glMemoryBarrier((GlBitfield)(GL_BUFFER_UPDATE_BARRIER_BIT | GL_SHADER_STORAGE_BARRIER_BIT | GL_CLIENT_MAPPED_BUFFER_BARRIER_BIT));
            var bytesOut = (long)j.Batches[r.Batch].Bricks.Length * SumsPerBrick * 4;
            if (bytesOut > 0)
                Native.glCopyNamedBufferSubData(r.Sums.Id, r.Staging.Id, 0, 0, (nint)bytesOut);
            (r.Fence, r.Fenced) = (Native.glFenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0), true);
            (r.Waiting, r.InBatch) = (true, false);
        }
        _ = bytes;
        Native.glUseProgram(default);
    }

    private static readonly double[] _timedThreads = new double[4];

    private static void BeginTimer(Pass r)
    {
        var i = r.TimerAt;
        if (r.TimerOn[i])
            Timers(r, wait: true, only: i); // (all four in flight: this one's result first)
        Native.glBeginQuery(GL_TIME_ELAPSED, r.Timers[i]);
        r.TimerOn[i] = true;
    }

    /// <summary>Takes the timers that have come back (all of them, waiting, at the end): the job's GPU time and the time a thread takes.</summary>
    private static void Timers(Pass r, bool wait = false, int only = -1)
    {
        for (var i = 0; i < r.Timers.Length; i++)
        {
            if (!r.TimerOn[i] || only >= 0 && i != only)
                continue;
            int avail = 0;
            Native.glGetQueryObjectiv(r.Timers[i].Id, GL_QUERY_RESULT_AVAILABLE, &avail);
            if (avail == 0 && !wait)
                continue;
            ulong ns;
            Native.glGetQueryObjectui64v(r.Timers[i].Id, GL_QUERY_RESULT, &ns);
            r.TimerOn[i] = false;
            r.Job.GpuMs += ns / 1e6;
            var ms = ns / 1e6;
            if (_timedThreads[i] > 0 && _timedThreads[i] >= _frameThreads * 0.5) // (a frame that ran short of work says little)
                _frameThreads = Math.Clamp(ms <= BudgetMs ? _frameThreads * 1.25 : Math.Min(_frameThreads, _timedThreads[i] * BudgetMs / ms), MinThreads, MaxThreads);
        }
    }

    private static void Bind(Pass r)
    {
        var j = r.Job;
        GlCompute.BindStorage(8, r.Still.Buffer);
        GlCompute.BindStorage(9, r.Doors);
        GlCompute.BindStorage(10, r.Entries);
        GlCompute.BindStorage(11, r.Lists);
        GlCompute.BindStorage(12, r.Coarse);
        GlCompute.BindStorage(13, r.Map);
        GlCompute.BindStorage(14, r.Sums);
        GlCompute.BindStorage(15, r.Count);
        Native.glUniform3f(_uOrigin, j.Origin.X, j.Origin.Y, j.Origin.Z);
        Native.glUniform1f(_uCell, j.Cell);
        Native.glUniform3i(_uBricks, j.BX, j.BY, j.BZ);
        // (a tree's first node and first triangle, in vec4s of its buffer, and its triangles)
        Native.glUniform4i(_uStill, 0, j.Still.Nodes * 2, j.Still.Count, 0);
        Native.glUniform4i(_uNow, 0, j.Doors.Nodes * 2, j.Doors.Count, 0);
        if (j.Old != null)
            Native.glUniform4i(_uOld, j.OldAt, j.OldAt + j.Old.Nodes * 2, j.Old.Count, 0);
        else
            Native.glUniform4i(_uOld, 0, j.Doors.Nodes * 2, j.Doors.Count, 0);
    }

    /// <summary>
    /// A check with no frames: pumps on this thread until <paramref name="t"/> is done (a hidden window's context current), as the
    /// game's frames would: once every <paramref name="frameMs"/> (0: straight on) with <paramref name="budgetMs"/> of GPU each.
    /// </summary>
    public static T PumpUntil<T>(Task<T> t, float budgetMs, float frameMs)
    {
        var budget = BudgetMs;
        BudgetMs = budgetMs;
        var frame = 1L << 40;
        var sw = Stopwatch.StartNew();
        try
        {
            while (!t.IsCompleted)
            {
                var next = sw.Elapsed.TotalMilliseconds + frameMs;
                Pump(frame++);
                Native.glFlush();
                while (frameMs > 0 && sw.Elapsed.TotalMilliseconds < next && !t.IsCompleted)
                    Thread.Sleep(1);
                if (frameMs <= 0)
                    Thread.Sleep(0);
            }
        }
        finally
        {
            BudgetMs = budget;
        }
        return t.Result;
    }

    // The tracer: ShipLightBake's LightOne, Visible, Light, Reaches, Through and Bvh.Blocked, line for line.
    private const string Src = """
        #version 460 core
        layout(local_size_x = 64) in;
        struct Entry { vec4 at; vec4 hl; vec4 face; vec4 col; ivec4 lo; ivec4 hi; ivec4 dim; vec4 dlo; vec4 dhi; uvec4 grp; }; // (grp: its coarse words' start, its first coarse and fine thread in the group)
        layout(std430, binding = 8) readonly buffer BStill { vec4 still[]; }; // (a tree: its nodes, 2 vec4s each, then its triangles, 3 each)
        layout(std430, binding = 9) readonly buffer BDoors { vec4 doors[]; }; // (the doors' now, then as they were)
        layout(std430, binding = 10) readonly buffer BEntries { Entry entries[]; };
        layout(std430, binding = 11) readonly buffer BVox { uint vox[]; };
        layout(std430, binding = 12) buffer BCoarse { uint coarse[]; };
        layout(std430, binding = 13) readonly buffer BMap { uint slots[]; };
        layout(std430, binding = 14) buffer BSums { uint sums[]; }; // (floats, added to by compare-and-swap: lamps of a group may light one cell)
        layout(std430, binding = 15) buffer BCount { uint rays; uint missing; uint overflow; uint spare; };
        uniform int uE0, uE1, uFine; // (the group's lamps)
        int E;
        uniform uint uStart, uN;
        uniform vec3 uOrigin;
        uniform float uCell;
        uniform ivec3 uBricks;
        uniform ivec4 uStill, uNow, uOld; // (a tree's first node, first triangle and triangle count)
        const float Range = 6.0, StripFill = 0.05, StripPiece = 0.9;

        vec3 At = vec3(0.0), Hl = vec3(0.0), Face = vec3(0.0), Col = vec3(0.0);
        int Occ;
        uint Rays = 0u;

        vec4 T(bool d, int i) { return d ? doors[i] : still[i]; }

        bool Hits(bool dt, int t, vec3 o, vec3 d, float tmax)
        {
            vec3 v0 = T(dt, t).xyz;
            vec3 e1 = T(dt, t + 1).xyz - v0;
            vec3 e2 = T(dt, t + 2).xyz - v0;
            vec3 pv = cross(d, e2);
            float det = dot(e1, pv);
            if (abs(det) < 1e-12)
                return false;
            float id = 1.0 / det;
            vec3 tv = o - v0;
            float u = dot(tv, pv) * id;
            if (u < 0.0 || u > 1.0)
                return false;
            vec3 qv = cross(tv, e1);
            float v = dot(d, qv) * id;
            if (v < 0.0 || u + v > 1.0)
                return false;
            float s = dot(e2, qv) * id;
            return s > 1e-4 && s < tmax;
        }

        bool BlockedIn(bool dt, ivec4 h, vec3 from, vec3 to)
        {
            if (h.z == 0)
                return false;
            vec3 d = to - from;
            float len = length(d);
            if (len < 0.02)
                return false;
            float tmax = 1.0 - 0.02 / len;
            vec3 inv = vec3(1.0 / (abs(d.x) < 1e-12 ? 1e-12 : d.x), 1.0 / (abs(d.y) < 1e-12 ? 1e-12 : d.y), 1.0 / (abs(d.z) < 1e-12 ? 1e-12 : d.z));
            int stack[64];
            int sp = 0;
            stack[sp++] = 0;
            while (sp > 0)
            {
                int node = stack[--sp];
                vec4 lo = T(dt, h.x + node * 2), hi = T(dt, h.x + node * 2 + 1);
                vec3 t0 = (lo.xyz - from) * inv, t1 = (hi.xyz - from) * inv;
                float tn = max(max(min(t0.x, t1.x), min(t0.y, t1.y)), max(min(t0.z, t1.z), 0.0));
                float tf = min(min(max(t0.x, t1.x), max(t0.y, t1.y)), min(max(t0.z, t1.z), tmax));
                if (tn > tf)
                    continue;
                int a = floatBitsToInt(lo.w), n = floatBitsToInt(hi.w);
                if (n == 0)
                {
                    if (sp + 2 > 64)
                    {
                        atomicAdd(overflow, 1u);
                        return true;
                    }
                    stack[sp++] = a;
                    stack[sp++] = node + 1;
                    continue;
                }
                for (int i = a; i < a + n; i++)
                    if (Hits(dt, h.y + i * 3, from, d, tmax))
                        return true;
            }
            return false;
        }

        bool Blocked(vec3 from, vec3 to) { return BlockedIn(false, uStill, from, to) || BlockedIn(true, Occ == 1 ? uOld : uNow, from, to); }

        bool Reaches(vec3 p, float more)
        {
            float hh = dot(Hl, Hl);
            vec3 c = hh > 1e-6 ? At + Hl * clamp(dot(p - At, Hl) / hh, -1.0, 1.0) : At;
            vec3 dd = c - p;
            return dot(dd, dd) < (Range + more) * (Range + more);
        }

        bool Light(vec3 p, out vec3 col, out vec3 dir)
        {
            vec3 c = At;
            float hh = dot(Hl, Hl);
            float run = 1.0;
            if (hh > 1e-6)
            {
                float hl = sqrt(hh);
                vec3 ax = Hl / hl;
                float t = dot(p - c, ax);
                float dp = max(length(p - c - ax * t), 0.1);
                run = max((atan((hl - t) / dp) + atan((hl + t) / dp)) / (2.0 * atan(StripPiece / dp)), 1.0);
                c += ax * clamp(t, -hl, hl);
            }
            vec3 l = c - p;
            float d = length(l);
            float q = clamp(d / Range, 0.0, 1.0);
            float f = (1.0 - q * q) * (1.0 - q * q);
            col = vec3(0.0);
            dir = vec3(0.0);
            if (f <= 0.0)
                return false;
            dir = l / max(d, 1e-3);
            float strip = 2.0 * (StripFill + (1.0 - StripFill) * max(dot(-dir, Face), 0.0));
            col = Col * (f * run * strip);
            return col.x + col.y + col.z > 1e-5;
        }

        float Visible(vec3 p)
        {
            vec3 face = Face * 0.03;
            float hh = dot(Hl, Hl);
            if (hh <= 1e-6)
            {
                Rays++;
                return Blocked(p, At + face) ? 0.0 : 1.0;
            }
            float hl = sqrt(hh);
            vec3 ax = Hl / hl;
            float t = dot(p - At, ax);
            float dp = max(length(p - At - ax * t), 0.05);
            int k = clamp(int(ceil(2.0 * hl / 0.4)), 2, 16);
            float w[16];
            float a0 = atan((-hl - t) / dp);
            float all = 0.0;
            for (int s = 0; s < k; s++)
            {
                float a1 = atan((-hl + 2.0 * hl * float(s + 1) / float(k) - t) / dp);
                w[s] = max(a1 - a0, 0.0);
                all += w[s];
                a0 = a1;
            }
            if (all <= 0.0)
                return 0.0;
            float seen = 0.0;
            int casts = 0, hits = 0;
            for (int pass = 0; pass < 4; pass++)
                for (int s = pass; s < k; s += 4)
                {
                    if (w[s] <= 1e-4)
                        continue;
                    if (casts >= 4 && (hits == 0 || hits == casts))
                        return hits == 0 ? 1.0 : 0.0;
                    float u0 = -hl + 2.0 * hl * float(s) / float(k), u1 = -hl + 2.0 * hl * float(s + 1) / float(k);
                    float u = (u0 + u1) * 0.5;
                    Rays++;
                    casts++;
                    if (Blocked(p, At + ax * u + face))
                        hits++;
                    else
                        seen += w[s];
                }
            return seen / all;
        }

        bool Apart(vec3 v0, vec3 v1, vec3 v2, vec3 h, vec3 axis)
        {
            float a = dot(v0, axis), b = dot(v1, axis), d = dot(v2, axis);
            float r = h.x * abs(axis.x) + h.y * abs(axis.y) + h.z * abs(axis.z);
            return !(min(a, min(b, d)) > r || max(a, max(b, d)) < -r);
        }

        bool Through(vec3 p, vec3 lo, vec3 hi)
        {
            vec3 c = (lo + hi) * 0.5;
            vec3 h = (hi - lo) * 0.5;
            vec3 v0 = p - c, v1 = At - Hl - c, v2 = At + Hl - c;
            if (max(v0.x, max(v1.x, v2.x)) < -h.x || min(v0.x, min(v1.x, v2.x)) > h.x
                || max(v0.y, max(v1.y, v2.y)) < -h.y || min(v0.y, min(v1.y, v2.y)) > h.y
                || max(v0.z, max(v1.z, v2.z)) < -h.z || min(v0.z, min(v1.z, v2.z)) > h.z)
                return false;
            vec3 e0 = v1 - v0, e1 = v2 - v1, e2 = v0 - v2;
            if (!Apart(v0, v1, v2, h, cross(e0, e1)))
                return false;
            vec3 es[3] = vec3[3](e0, e1, e2);
            for (int i = 0; i < 3; i++)
            {
                vec3 e = es[i];
                if (!Apart(v0, v1, v2, h, vec3(0.0, -e.z, e.y)) || !Apart(v0, v1, v2, h, vec3(e.z, 0.0, -e.x)) || !Apart(v0, v1, v2, h, vec3(-e.y, e.x, 0.0)))
                    return false;
            }
            return true;
        }

        uint CB = 0u; // (the lamp's coarse words' start)

        uint CoarseAt(int i, int j, int k, ivec4 dim)
        {
            uint w = coarse[CB + uint((k * dim.y + j) * dim.x + i)];
            return (w >> 8) == uint(E + 1) ? (w & 255u) : 0u;
        }

        void AddSum(int o, float v)
        {
            uint cur = sums[o];
            while (true)
            {
                uint was = atomicCompSwap(sums[o], cur, floatBitsToUint(uintBitsToFloat(cur) + v));
                if (was == cur)
                    break;
                cur = was;
            }
        }

        void main()
        {
            uint idx = uStart + gl_GlobalInvocationID.x + gl_GlobalInvocationID.y * gl_NumWorkGroups.x * 64u;
            if (idx >= uN)
                return;
            // (the group's lamp whose threads hold idx: the last whose first thread is at or before it)
            int a = uE0, b = uE1 - 1;
            while (a < b)
            {
                int m = (a + b + 1) >> 1;
                if ((uFine == 0 ? entries[m].grp.y : entries[m].grp.z) <= idx)
                    a = m;
                else
                    b = m - 1;
            }
            E = a;
            Entry e = entries[E];
            idx -= uFine == 0 ? e.grp.y : e.grp.z;
            if (idx >= uint(e.hi.w) * (uFine == 0 ? 1u : 8u))
                return;
            CB = e.grp.x;
            At = e.at.xyz; Hl = e.hl.xyz; Face = e.face.xyz; Col = e.col.xyz;
            int flags = e.dim.w;
            Occ = (flags >> 2) & 1;
            bool only = (flags & 2) != 0;
            float sign = (flags & 1) != 0 ? -1.0 : 1.0;
            uint vi = uFine == 0 ? idx : idx >> 3;
            uint pv = vox[uint(e.lo.w) + vi];
            int i = int(pv & 1023u), j = int((pv >> 10) & 1023u), k = int(pv >> 20);
            ivec4 dim = e.dim;
            float cell = uCell;
            vec3 fineLo = e.dlo.xyz - vec3(cell * 4.0), fineHi = e.dhi.xyz + vec3(cell * 4.0);
            if (uFine == 0)
            {
                // Pass 1: the coarse lattice's visibility (255 out of reach: no ray).
                vec3 p = uOrigin + vec3((float(e.lo.x + i * 2) + 0.5) * cell, (float(e.lo.y + j * 2) + 0.5) * cell, (float(e.lo.z + k * 2) + 0.5) * cell);
                if (only && !Through(p, fineLo - vec3(cell * 3.5), fineHi + vec3(cell * 3.5)))
                    return;
                uint v = Reaches(p, 0.6) ? uint(roundEven(Visible(p) * 254.0)) : 255u;
                coarse[CB + uint((k * dim.y + j) * dim.x + i)] = (uint(E + 1) << 8) | v;
            }
            else
            {
                // Pass 2: a cell's light, its visibility from the coarse corners round it where they agree, else traced.
                int sub = int(idx & 7u);
                int fx = sub & 1, fy = (sub >> 1) & 1, fz = sub >> 2;
                int x = e.lo.x + i * 2 + fx, y = e.lo.y + j * 2 + fy, z = e.lo.z + k * 2 + fz;
                if (x > e.hi.x || y > e.hi.y || z > e.hi.z)
                    return;
                vec3 p = uOrigin + vec3((float(x) + 0.5) * cell, (float(y) + 0.5) * cell, (float(z) + 0.5) * cell);
                vec3 col, dir;
                if (only && !Through(p, fineLo, fineHi) || !Light(p, col, dir))
                    return;
                float vis;
                uint c0 = CoarseAt(i, j, k, dim);
                if ((fx | fy | fz) == 0 && c0 != 255u)
                    vis = float(c0) / 254.0;
                else
                {
                    float lo8 = 255.0, hi8 = 0.0, sum = 0.0;
                    for (int o = 0; o < 8; o++)
                    {
                        int ix = min(i + (o & 1) * fx, dim.x - 1), iy = min(j + ((o >> 1) & 1) * fy, dim.y - 1), iz = min(k + (o >> 2) * fz, dim.z - 1);
                        float cv = float(CoarseAt(ix, iy, iz, dim));
                        lo8 = min(lo8, cv);
                        hi8 = max(hi8, cv);
                        sum += cv;
                    }
                    vis = hi8 < 255.0 && hi8 - lo8 <= 32.0 ? sum / (8.0 * 254.0) : Visible(p);
                }
                if (vis > 0.0)
                {
                    int bi = ((z >> 3) * uBricks.y + (y >> 3)) * uBricks.x + (x >> 3);
                    uint slot = slots[bi];
                    if (slot == 0u)
                        atomicAdd(missing, 1u);
                    else
                    {
                        int o = int(slot - 1u) * 3072 + ((((z & 7) * 8 + (y & 7)) * 8 + (x & 7)) * 6);
                        vec3 c = col * (vis * sign);
                        float lum = c.x + c.y + c.z;
                        AddSum(o, c.x);
                        AddSum(o + 1, c.y);
                        AddSum(o + 2, c.z);
                        AddSum(o + 3, dir.x * lum);
                        AddSum(o + 4, dir.y * lum);
                        AddSum(o + 5, dir.z * lum);
                    }
                }
            }
            if (Rays > 0u)
                atomicAdd(rays, Rays);
        }
        """;
}
