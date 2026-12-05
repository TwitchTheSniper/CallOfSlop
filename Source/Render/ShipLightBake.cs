using System.Buffers;
using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// A ship design's room lamps baked into a light grid in the body's frame (Karl, 2026-11-28, the doc "Ship lighting without hard limits":
/// straight to the bake, 10 cm cells). Every steady lamp of the design (each room's ceiling strips and every light bar, as whole lines:
/// <see cref="DesignParts.BarRun"/>) lights every cell in its range, past rays cast against the design's own mesh (its hull, rooms,
/// furniture and shut doors), so there is no cap on how many lamps light a room, a lamp's light never goes through a wall, and a bar's
/// shadow is a line's (soft, from its whole length), not a point's. The design mesh reads it in the shader (Lighting.Glsl <c>ShipLight</c>);
/// those lamps then no longer light it live (<see cref="ConstructLamps"/> marks them), though they still light people and loose parts.
/// <para>
/// The grid is sparse: bricks of <see cref="Brick"/> cells of <see cref="Cell"/>, only those holding light kept, over the lamps' reach
/// within the mesh's bounds; past <see cref="MaxBricks"/> its cell grows (the log says so). Visibility is traced at every other cell
/// first (20 cm) and only where those corners disagree at each cell, so open space costs an eighth of the rays and a shadow's edge is
/// still found at 10 cm. A light is the shader's own strip light (<c>DynLight</c>: the same falloff, face and line gain), so a baked
/// lamp looks as the live one did, less what it can't see.
/// </para>
/// <para>
/// The first bake of a body (<see cref="Ship"/>) keeps what a door can't change: the still parts' triangles and tree, their voxels and
/// the grid. When a door settles (the performance audit of 2026-11-28: a whole bake's 31 MB sent at once cost 9-22 ms frames), only the
/// cells a ray through the door's old or new place could reach are lit again (<see cref="Local"/>), in place, and the bricks that changed
/// are named for the renderer to send a few a frame. The main thread only notes each part's look and pose (<see cref="Take"/>).
/// </para>
/// Runs on a worker thread (<see cref="Start"/>); nothing here touches the GL.
/// </summary>
public static partial class ShipLightBake
{
    /// <summary>The cell's side (m).</summary>
    public const float Cell = 0.1f;

    /// <summary>How far a baked lamp's light reaches (m; the live lamps' <see cref="ConstructLamps.Range"/> is 4.5: a room's far wall stayed black).</summary>
    public const float Range = 6f;

    /// <summary>A cell's light below this is dark (a lamp taken off the sums leaves rounding behind; a lit cell is a thousand times this).</summary>
    private const float Dark = 1e-4f;

    /// <summary>The shader's strip constants (Lighting.Glsl DynLight): its fill behind its face and the piece a line's gain is measured against.</summary>
    private const float StripFill = 0.05f, StripPiece = 0.9f;

    /// <summary>A line light of the design, in the body's rest frame (colour without the frame's lamp strength).</summary>
    public readonly record struct Lamp(Vector3 At, Vector3 Half, Vector3 Face, Vector3 Colour);

    /// <summary>A design part as it stood when the bake was asked for: its look and pose in the rest frame (its triangles are placed on the worker). Shown: a door's, not held open now.</summary>
    public readonly record struct Piece(DesignParts.Look Look, Quaternion Q, Vector3 T, int Part, bool Shown);

    /// <summary>What a bake reads, noted on the main thread (<see cref="Take"/>); one per body, used again by its next bake (one runs at a time).</summary>
    public sealed class Snapshot
    {
        public readonly List<Piece> Still = [], Doors = [];
        public readonly List<Lamp> Lamps = [];
        public readonly List<Vector3> Eff = []; // (per lamp, in its order, a door's bake too: what its room's switch makes its colour, zero off)
        public int StillCount, LampCount; // (counted on a door's bake too, which notes only the doors: a change past them bakes all again)
        public bool Full;
        public string Name = "";
    }

    /// <summary>
    /// A finished grid, sparse: cell (0,0,0)'s low corner, the cell, the counts in cells and in bricks of <see cref="Brick"/>, and each
    /// brick that holds light in an atlas of <see cref="Stored"/>-cell blocks (<see cref="AX"/> x <see cref="AY"/> x <see cref="AZ"/>),
    /// light as RGB9E5 and its direction (snorm xyz, w unused), x fastest. <see cref="Index"/>: a brick's place in the atlas + 1, 0 none.
    /// The atlas has room past <see cref="Kept"/> for the bricks a door's light may add (<see cref="Used"/> of <see cref="Slots"/>).
    /// </summary>
    public sealed class Grid
    {
        public Vector3 Origin;
        public float Cell;
        public int NX, NY, NZ, BX, BY, BZ, AX, AY, AZ, Kept, Used, OpenBricks;
        public int Slots => AX * AY * AZ;
        // (the bricks with no light whose sky is mixed: their sky alone, a byte a cell, in an atlas of their own, ShipLightBake.Sky.cs; index SkyBit | slot + 1)
        public int SAX, SAY, SAZ, SkyKept, SkyUsed;
        public int SkySlots => SAX * SAY * SAZ;
        public sbyte[] SkyAtlas = [];
        public uint[] Index = [];
        public uint[] Light = [];
        public sbyte[] Dir = [];
        public int Lamps;
        public long Rays;
        public double Ms;
        public long Bytes => (long)Light.Length * 8 + Index.Length * 4 + SkyAtlas.Length;
    }

    /// <summary>A body's bake, kept for its doors' bakes: what they can't change, and the doors as they were last baked.</summary>
    public sealed class Ship
    {
        public Grid Grid = null!;
        public string Name = "";
        internal Lamp[] Lamps = [];
        internal Vector3[] Eff = []; // (each lamp's switch as last baked: its colour times this)
        internal Bvh Still = null!, Doors = null!;
        internal Bvh? Glass; // (the still parts' windows: a lamp's ray stops at one past GlassPass, Occluders; the sky's go through)
        internal float[] DoorTris = []; // (the doors' triangles as last baked)
        internal int DoorTriCount;
        internal Voxels Vox = null!;
        internal SkyCells Sky = null!; // (each cell's sky: ShipLightBake.Sky.cs)

        /// <summary>Does a still part stand between rest-frame point <paramref name="p"/> and <paramref name="p"/> + <paramref name="d"/> (the gun's sun at the eye; the doors left out: a worker may be changing them)?</summary>
        public bool SkyBlocked(Vector3 p, Vector3 d) => Still.Blocked(p, p + d);
        internal long SkyRays;
        internal double SkyMs;
        internal Accum Sums = null!; // (every lamp's light summed, kept: a door's bake takes a lamp's off and puts it back. 12 KB a brick: 67 MB on the Zero Day)
        internal int Stamp, StillCount;
        internal int[] DoorPart = [];
        internal Quaternion[] DoorQ = [];
        internal Vector3[] DoorT = [], DoorLo = [], DoorHi = [];
        internal bool[] DoorShown = [];
        internal readonly Stack<int> Free = new(), SkyFree = new();
    }

    /// <summary>What a bake gives: a whole new <see cref="Ship"/>, or the atlas bricks a door's bake wrote (and whether the index changed), or that it needs a whole bake.</summary>
    public sealed class Result
    {
        public Ship? Ship;
        public readonly List<int> Slots = []; // (a light atlas slot, or ~slot of the sky's atlas)
        public bool Index, NeedFull;
    }

    /// <summary>
    /// Notes body <paramref name="c"/>'s design parts and lamps into <paramref name="s"/> (the main thread: a look and a pose a part, nothing
    /// placed). <paramref name="full"/> false: only its doors (a door's bake). False: it has no steady design lamp.
    /// </summary>
    public static bool Take(Construct c, Snapshot s, bool full)
    {
        s.Still.Clear();
        s.Doors.Clear();
        s.Lamps.Clear();
        s.Eff.Clear();
        (s.Full, s.StillCount, s.LampCount) = (full, 0, 0);
        c.EnsureDoors();
        for (var i = 0; i < c.PartCount; i++)
        {
            ref var p = ref c.Parts[i];
            var d = p.D;
            if (!DesignParts.IsDesign(d) || p.Broken || c.MoveSeg(p.Seg) != 0)
                continue; // (on a moving segment: drawn on its own, lit live)
            var door = d.Door != null || c.DoorOfListed(i) >= 0;
            c.RestPose(p.Seg, out var sq, out var st);
            var q = sq * Rot24.Quat(p.Rot);
            var t = st + Vector3.Transform(p.Pos, sq);
            if (!door && d.Lamps.Length > 0 && d.LampLines.Length == d.Lamps.Length)
            {
                s.LampCount += d.Lamps.Length;
                var eff = DesignLightSwitches.Baked(c, i);
                for (var l = 0; l < d.Lamps.Length; l++)
                    s.Eff.Add(eff);
                if (full)
                    for (var l = 0; l < d.Lamps.Length; l++)
                    {
                        var (at, colour) = d.Lamps[l];
                        var (half, face) = d.LampLines[l];
                        s.Lamps.Add(new Lamp(t + Vector3.Transform(at, q), Vector3.Transform(half, q), Vector3.Normalize(Vector3.Transform(face, q)), colour));
                    }
            }
            if (DesignParts.LookOf(d) is not { Vertices: > 0 } look)
                continue;
            if (door)
                s.Doors.Add(new Piece(look, q, t, i, c.MovingDoorOf(i) < 0)); // (one moving or held open lets light by)
            else
            {
                s.StillCount++;
                if (full)
                    s.Still.Add(new Piece(look, q, t, i, true));
            }
        }
        if (full)
            s.Name = DesignParts.ShownName(c.Parts[0].D) ?? $"body {c.Id}";
        return s.LampCount > 0 || s.StillCount > 0; // (no lamp: its sky alone)
    }

    /// <summary>
    /// Bakes <paramref name="s"/> on the thread pool: the whole body when it was taken full (<paramref name="ship"/> unused), else what
    /// its doors changed in <paramref name="ship"/>'s grid (written in place: the renderer sends nothing of it while this runs).
    /// </summary>
    public static Task<Result?> Start(Snapshot s, Ship? ship)
    {
        Interlocked.Increment(ref Running);
        return Task.Factory.StartNew(() =>
        {
            try
            {
                return s.Full || ship == null ? Full(s) is { } sh ? new Result { Ship = sh } : null : Local(ship, s);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[shiplight] \"{(ship?.Name ?? s.Name)}\": the bake failed: {ex.Message}");
                return s.Full || ship == null ? null : new Result { NeedFull = true }; // (a door's bake may have left the kept sums half done: all again)
            }
            finally
            {
                Interlocked.Decrement(ref Running);
                Interlocked.Increment(ref Finished);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default); // (a thread of its own: a GPU bake waits on frames for a while, which would hold a pool thread)
    }

    /// <summary>Baked ship lighting on (the Video setting; off: design lamps light live, as before the bake, and no grid is kept).</summary>
    public static bool On = true;

    /// <summary>Bakes running now, and finished since the start (a window shot waits for them: "wait bake").</summary>
    public static int Running, Finished;

    /// <summary>The occluding triangles of <paramref name="pieces"/> (shown ones), placed (9 floats each), and each piece's bounds when asked.</summary>
    private static float[] Place(List<Piece> pieces, out int count, ref Vector3 lo, ref Vector3 hi, Vector3[]? plo = null, Vector3[]? phi = null)
    {
        count = 0;
        foreach (var pc in pieces)
            if (pc.Shown)
                count += Occluding(pc.Look);
        var tris = new float[count * 9];
        var n = 0;
        for (var k = 0; k < pieces.Count; k++)
        {
            var (look, q, t, _, shown) = pieces[k];
            Vector3 a = new(float.MaxValue), b = new(float.MinValue);
            for (var v = 0; v + 2 < look.Vertices; v += 3)
            {
                if (!Occludes(look, v))
                    continue;
                for (var j = 0; j < 3; j++)
                {
                    var w = t + Vector3.Transform(new Vector3(look.Pos[(v + j) * 3], look.Pos[(v + j) * 3 + 1], look.Pos[(v + j) * 3 + 2]), q);
                    (a, b) = (Vector3.Min(a, w), Vector3.Max(b, w));
                    if (!shown)
                        continue;
                    (tris[n], tris[n + 1], tris[n + 2]) = (w.X, w.Y, w.Z);
                    n += 3;
                }
            }
            if (plo != null)
                (plo[k], phi![k]) = (a, b);
            if (shown && a.X <= b.X)
                (lo, hi) = (Vector3.Min(lo, a), Vector3.Max(hi, b));
        }
        return tris;
    }

    private static int Occluding(DesignParts.Look look)
    {
        var n = 0;
        for (var v = 0; v + 2 < look.Vertices; v += 3)
            if (Occludes(look, v))
                n++;
        return n;
    }

    /// <summary>A lamp's own face and the windows let light through.</summary>
    private static bool Occludes(DesignParts.Look look, int v)
    {
        var col = look.Colour[v];
        return !DesignParts.IsGlow(col) && !(look.GlassVertices > 0 && DesignParts.IsGlass(col));
    }

    /// <summary>The whole body baked (<see cref="Start"/>; a check calls it on its own thread). Null: no grid (no lamp, no mesh).</summary>
    public static Ship? Full(Snapshot s)
    {
        var sw = Stopwatch.StartNew();
        Vector3 mlo = new(float.MaxValue), mhi = new(float.MinValue);
        var still = Place(s.Still, out var stillCount, ref mlo, ref mhi);
        var dlo = new Vector3[s.Doors.Count];
        var dhi = new Vector3[s.Doors.Count];
        var doors = Place(s.Doors, out var doorCount, ref mlo, ref mhi, dlo, dhi);
        if (stillCount + doorCount == 0)
            return null;
        // The grid: the whole mesh and a margin (its sky: ShipLightBake.Sky.cs; a lamp's reach stays inside it).
        var lo = mlo - new Vector3(SkyMargin);
        var hi = mhi + new Vector3(SkyMargin);
        var size = hi - lo;
        if (size.X <= 0 || size.Y <= 0 || size.Z <= 0)
            return null;
        var cell = Cell;
        while ((long)Math.Ceiling(size.X / cell / Brick) * (long)Math.Ceiling(size.Y / cell / Brick) * (long)Math.Ceiling(size.Z / cell / Brick) > MaxBricks)
            cell *= 1.05f;
        int nx = (int)MathF.Ceiling(size.X / cell), ny = (int)MathF.Ceiling(size.Y / cell), nz = (int)MathF.Ceiling(size.Z / cell);
        var ship = new Ship
        {
            Name = s.Name, Lamps = [.. s.Lamps], Eff = [.. s.Eff], StillCount = s.StillCount, Still = new Bvh(still, stillCount),
            Vox = new Voxels(lo, cell * 2f, (nx + 1) / 2, (ny + 1) / 2, (nz + 1) / 2),
            DoorPart = new int[s.Doors.Count], DoorQ = new Quaternion[s.Doors.Count], DoorT = new Vector3[s.Doors.Count], DoorShown = new bool[s.Doors.Count],
            DoorLo = dlo, DoorHi = dhi,
        };
        for (var k = 0; k < s.Doors.Count; k++)
            (ship.DoorPart[k], ship.DoorQ[k], ship.DoorT[k], ship.DoorShown[k]) = (s.Doors[k].Part, s.Doors[k].Q, s.Doors[k].T, s.Doors[k].Shown);
        ship.Vox.Still(still, stillCount);
        var glass = PlaceGlass(s.Still, out var glassCount);
        ship.Vox.Glass(glass, glassCount);
        ship.Glass = new Bvh(glass, glassCount); // (the lamps' rays stop at windows past GlassPass: Occluders)
        ship.Vox.Doors(doors, doorCount);
        ship.Doors = new Bvh(doors, doorCount);
        (ship.DoorTris, ship.DoorTriCount) = (doors, doorCount);
        var occ = new Occluders(ship.Still, ship.Doors, ship.Glass);
        var acc = ship.Sums = new Accum(0, 0, 0, nx, ny, nz);
        long rays = -1;
        string how = "CPU";
        if (ship.Lamps.Length > 0 && ShipLightGpu.Usable && ShipLightGpu.Fits(ship.Still, ship.Doors, null, ship.Glass))
        {
            // (the GPU's tracer: ShipLightGpu.cs; the floods here on the pool, every lamp's cells and rays there)
            var tasks = new List<GpuLamp>();
            for (var li = 0; li < ship.Lamps.Length; li++)
                if (ship.Eff[li] != Vector3.Zero)
                    tasks.Add(new GpuLamp(ship.Lamps[li] with { Colour = ship.Lamps[li].Colour * ship.Eff[li] }, lo, cell, 0, 0, 0, nx - 1, ny - 1, nz - 1));
            ship.Vox.FloodAll(tasks, new Vector3(float.MaxValue), new Vector3(float.MinValue)); // (no door)
            var prep = sw.Elapsed.TotalMilliseconds;
            rays = ShipLightGpu.Run(new ShipLightGpu.Job(s.Name, lo, cell, nx, ny, nz, ship.Still, ship.Doors, null, ship.Glass, tasks, acc), out var gpuHow);
            if (rays >= 0)
                how = $"GPU ({prep:0} ms floods and setup, {gpuHow})";
            else
                acc = ship.Sums = new Accum(0, 0, 0, nx, ny, nz); // (the GPU couldn't: the CPU's tracer, from nothing)
        }
        if (rays < 0)
        {
            rays = 0;
            for (var li = 0; li < ship.Lamps.Length; li++)
            {
                if (ship.Eff[li] == Vector3.Zero)
                    continue; // (its room's switch is off)
                var lamp = ship.Lamps[li] with { Colour = ship.Lamps[li].Colour * ship.Eff[li] };
                rays += LightOne(lamp, occ, ship.Vox, ship.Vox.Flood(lamp, ++ship.Stamp), lo, cell, 0, 0, 0, nx - 1, ny - 1, nz - 1, acc, 1f);
            }
        }
        // The sky's share at every cell (ShipLightBake.Sky.cs), on the pool.
        var lampMs = sw.Elapsed.TotalMilliseconds;
        ship.Sky = new SkyCells(nx, ny, nz);
        ship.Grid = new Grid { Origin = lo, Cell = cell, NX = nx, NY = ny, NZ = nz };
        ship.Vox.FloodSky();
        ship.SkyRays = SkyCellsIn(ship, new Occluders(ship.Still, ship.Doors, null), 0, 0, 0, nx - 1, ny - 1, nz - 1, false);
        ship.SkyMs = sw.Elapsed.TotalMilliseconds - lampMs;
        var grid = acc.Pack(nx, ny, nz, ship.Sky);
        (grid.Origin, grid.Cell, grid.Lamps, grid.Rays) = (lo, cell, ship.Lamps.Length, rays);
        grid.Ms = sw.Elapsed.TotalMilliseconds;
        ship.Grid = grid;
        if (cell > Cell * 1.01f)
            Console.WriteLine($"[shiplight] \"{s.Name}\": its lamps reach {size.X:0}x{size.Y:0}x{size.Z:0} m, past {MaxBricks:N0} bricks of {Cell * 100:0} cm cells: cells of {cell * 100:0.#} cm");
        Console.WriteLine($"[shiplight] \"{s.Name}\": {ship.Lamps.Length} lamps and the sky baked into {grid.Kept:N0} of {grid.BX * grid.BY * grid.BZ:N0} bricks of {Brick}^3 cells of {cell * 100:0.#} cm, {grid.SkyKept:N0} more of sky alone, {grid.OpenBricks:N0} open ({grid.Bytes / 1048576.0:0.0} MB with room for {grid.Slots - grid.Kept:N0} more; {nx}x{ny}x{nz} cells dense would be {(long)nx * ny * nz * 8 / 1048576.0:0} MB), {stillCount + doorCount:N0} triangles, {rays:N0} lamp rays in {lampMs:0} ms on the {how}, {ship.SkyRays:N0} sky rays in {ship.SkyMs:0} ms ({glassCount:N0} window triangles), {grid.Ms:0} ms in all");
        return ship;
    }

    /// <summary>
    /// What the doors changed since <paramref name="ship"/> was last baked, in its grid in place. Only a lamp whose reach meets a moved
    /// door's old or new place can light anything differently (a ray from a cell in its reach to its line stays in that reach), so each
    /// such lamp's light, over the cells a ray through the door can come from (its longest ray past the door), is taken off the kept sums
    /// as it was baked (the doors as they were) and put back as it is now; every other lamp's stays. The bricks it touches are packed
    /// again, and each one whose stored cells changed is named in the result. Needs a whole bake when the parts or lamps changed past the
    /// doors, or the atlas has no room left.
    /// </summary>
    public static Result Local(Ship ship, Snapshot s)
    {
        var sw = Stopwatch.StartNew();
        var r = new Result();
        var g = ship.Grid;
        if (s.StillCount != ship.StillCount || s.LampCount != ship.Lamps.Length || s.Doors.Count != ship.DoorPart.Length)
        {
            r.NeedFull = true;
            return r;
        }
        var moved = 0;
        for (var k = 0; k < s.Doors.Count; k++)
        {
            var d = s.Doors[k];
            if (d.Part != ship.DoorPart[k])
            {
                r.NeedFull = true;
                return r;
            }
            if (d.Q != ship.DoorQ[k] || d.T != ship.DoorT[k] || d.Shown != ship.DoorShown[k])
                moved++;
        }
        var switched = 0;
        for (var li = 0; li < ship.Lamps.Length; li++)
            if (s.Eff[li] != ship.Eff[li])
                switched++;
        if (moved == 0 && switched == 0)
            return r;
        ship.Sums.Untouch(); // (the bricks this bake adds to are packed again, no others)
        ship.Sky.Untouch();
        Vector3 mlo = new(float.MaxValue), mhi = new(float.MinValue), blo = mlo, bhi = mhi;
        var oldDoors = ship.Doors;
        var (oldTris, oldCount) = (ship.DoorTris, ship.DoorTriCount);
        var (doors, doorCount) = (oldTris, oldCount);
        if (moved > 0)
        {
            var dlo = new Vector3[s.Doors.Count];
            var dhi = new Vector3[s.Doors.Count];
            doors = Place(s.Doors, out doorCount, ref mlo, ref mhi, dlo, dhi);
            for (var k = 0; k < s.Doors.Count; k++)
            {
                var d = s.Doors[k];
                if (d.Q == ship.DoorQ[k] && d.T == ship.DoorT[k] && d.Shown == ship.DoorShown[k])
                    continue;
                if (ship.DoorLo[k].X <= ship.DoorHi[k].X)
                    (blo, bhi) = (Vector3.Min(blo, ship.DoorLo[k]), Vector3.Max(bhi, ship.DoorHi[k]));
                if (dlo[k].X <= dhi[k].X)
                    (blo, bhi) = (Vector3.Min(blo, dlo[k]), Vector3.Max(bhi, dhi[k]));
                (ship.DoorQ[k], ship.DoorT[k], ship.DoorShown[k]) = (d.Q, d.T, d.Shown);
            }
            (ship.DoorLo, ship.DoorHi) = (dlo, dhi);
            (ship.Doors, ship.DoorTris, ship.DoorTriCount) = (new Bvh(doors, doorCount), doors, doorCount);
        }
        if (ShipLightGpu.Usable && ShipLightGpu.Fits(ship.Still, ship.Doors, oldDoors, ship.Glass))
        {
            var gr = LocalGpu(ship, s, r, sw, moved, switched, blo, bhi, oldDoors, doors, doorCount);
            if (gr != null)
                return gr;
            // (the GPU couldn't: the voxels hold the doors as they are now, as the CPU's pass below expects them at its start: as they were)
            if (moved > 0)
                ship.Vox.Doors(oldTris, oldCount);
        }
        // Each lamp to take off as it was baked and put back as it is now: one whose light gets to a moved door, as it was or is now (its
        // flood reaches a voxel of the door's place: a ray through the door runs through empty voxels from the lamp to it), over the cells
        // a ray through the door can come from (even cells first: the coarse lattice's); and one whose switch, colour or brightness changed,
        // over its whole reach. Each pass at its colour then (its switch's tint, none while off).
        var work = new List<(int Li, bool Door, int X0, int Y0, int Z0, int X1, int Y1, int Z1)>();
        var maybe = new List<int>();
        var hit = new List<bool>();
        if (blo.X <= bhi.X)
            for (var li = 0; li < ship.Lamps.Length; li++)
                if (Meets(ship.Lamps[li], blo, bhi, 0f))
                {
                    maybe.Add(li);
                    hit.Add(ship.Vox.ReachedAny(blo, bhi, ship.Vox.Flood(ship.Lamps[li], ++ship.Stamp))); // (the voxels hold the doors as they were)
                }
        if (moved > 0)
            ship.Vox.Doors(doors, doorCount);
        var nearDoor = new bool[ship.Lamps.Length];
        for (var i = 0; i < maybe.Count; i++)
        {
            var li = maybe[i];
            var l = ship.Lamps[li];
            if (!hit[i] && !ship.Vox.ReachedAny(blo, bhi, ship.Vox.Flood(l, ++ship.Stamp)))
                continue;
            nearDoor[li] = true;
            if (s.Eff[li] != ship.Eff[li])
                continue; // (switched too: its whole reach, below)
            var m = MathF.Sqrt(Range * Range + 4f * l.Half.LengthSquared()) + g.Cell * 2f;
            var lo = (blo - new Vector3(m) - g.Origin) / g.Cell;
            var hi = (bhi + new Vector3(m) - g.Origin) / g.Cell;
            int x0 = Math.Max(0, (int)MathF.Floor(lo.X)) & ~1, y0 = Math.Max(0, (int)MathF.Floor(lo.Y)) & ~1, z0 = Math.Max(0, (int)MathF.Floor(lo.Z)) & ~1;
            int x1 = Math.Min(g.NX - 1, (int)hi.X), y1 = Math.Min(g.NY - 1, (int)hi.Y), z1 = Math.Min(g.NZ - 1, (int)hi.Z);
            if (x0 <= x1 && y0 <= y1 && z0 <= z1 && (s.Eff[li] != Vector3.Zero || ship.Eff[li] != Vector3.Zero))
                work.Add((li, true, x0, y0, z0, x1, y1, z1));
        }
        for (var li = 0; li < ship.Lamps.Length; li++)
        {
            if (s.Eff[li] == ship.Eff[li])
                continue;
            var l = ship.Lamps[li];
            var a = Vector3.Abs(l.Half) + new Vector3(Range);
            var lo = (l.At - a - g.Origin) / g.Cell;
            var hi = (l.At + a - g.Origin) / g.Cell;
            int x0 = Math.Max(0, (int)MathF.Floor(lo.X)) & ~1, y0 = Math.Max(0, (int)MathF.Floor(lo.Y)) & ~1, z0 = Math.Max(0, (int)MathF.Floor(lo.Z)) & ~1;
            int x1 = Math.Min(g.NX - 1, (int)hi.X), y1 = Math.Min(g.NY - 1, (int)hi.Y), z1 = Math.Min(g.NZ - 1, (int)hi.Z);
            if (x0 <= x1 && y0 <= y1 && z0 <= z1)
                work.Add((li, false, x0, y0, z0, x1, y1, z1));
        }
        long rays = 0;
        var acc = ship.Sums;
        Vector3 rlo = new(float.MaxValue), rhi = new(float.MinValue);
        int bx0 = int.MaxValue, by0 = int.MaxValue, bz0 = int.MaxValue, bx1 = -1, by1 = -1, bz1 = -1;
        // On as it is now, then (the doors' voxels as they were again) off as it was baked.
        var occ = new Occluders(ship.Still, ship.Doors, ship.Glass);
        foreach (var n in work)
        {
            if (s.Eff[n.Li] != Vector3.Zero)
            {
                var l = ship.Lamps[n.Li] with { Colour = ship.Lamps[n.Li].Colour * s.Eff[n.Li] };
                rays += LightOne(l, occ, ship.Vox, ship.Vox.Flood(l, ++ship.Stamp), g.Origin, g.Cell, n.X0, n.Y0, n.Z0, n.X1, n.Y1, n.Z1, acc, 1f, n.Door ? blo : default, n.Door ? bhi : default);
            }
            (bx0, by0, bz0) = (Math.Min(bx0, n.X0 / Brick), Math.Min(by0, n.Y0 / Brick), Math.Min(bz0, n.Z0 / Brick));
            (bx1, by1, bz1) = (Math.Max(bx1, (n.X1 + 1) / Brick), Math.Max(by1, (n.Y1 + 1) / Brick), Math.Max(bz1, (n.Z1 + 1) / Brick));
            (rlo, rhi) = (Vector3.Min(rlo, new Vector3(n.X0, n.Y0, n.Z0)), Vector3.Max(rhi, new Vector3(n.X1 + 1, n.Y1 + 1, n.Z1 + 1)));
        }
        if (work.Count > 0)
        {
            if (moved > 0)
                ship.Vox.Doors(oldTris, oldCount);
            var was = new Occluders(ship.Still, oldDoors, ship.Glass);
            foreach (var n in work)
                if (ship.Eff[n.Li] != Vector3.Zero)
                {
                    var l = ship.Lamps[n.Li] with { Colour = ship.Lamps[n.Li].Colour * ship.Eff[n.Li] };
                    rays += LightOne(l, n.Door || nearDoor[n.Li] ? was : occ, ship.Vox, ship.Vox.Flood(l, ++ship.Stamp), g.Origin, g.Cell, n.X0, n.Y0, n.Z0, n.X1, n.Y1, n.Z1, acc, -1f, n.Door ? blo : default, n.Door ? bhi : default);
                }
            if (moved > 0)
                ship.Vox.Doors(doors, doorCount);
        }
        for (var li = 0; li < ship.Lamps.Length; li++)
            ship.Eff[li] = s.Eff[li];
        return PackLocal(ship, r, sw, bx0, by0, bz0, bx1, by1, bz1, rlo, rhi, moved, switched, work.Count, maybe.Count, rays, "CPU", blo, bhi);
    }

    /// <summary>A door's or switch's bake, its sums changed: the bricks of cells (<paramref name="bx0"/>.. <paramref name="bx1"/>) packed again, and those that changed named in <paramref name="r"/>.</summary>
    private static Result PackLocal(Ship ship, Result r, Stopwatch sw, int bx0, int by0, int bz0, int bx1, int by1, int bz1, Vector3 rlo, Vector3 rhi, int moved, int switched, int lit, int maybe, long rays, string how, Vector3 blo, Vector3 bhi)
    {
        // The sky round the doors' old and new places (ShipLightBake.Sky.cs), with the doors as they are now.
        var skyAt = sw.Elapsed.TotalMilliseconds;
        var skyRays = moved > 0 ? SkyLocal(ship, blo, bhi, ref bx0, ref by0, ref bz0, ref bx1, ref by1, ref bz1, ref rlo, ref rhi) : 0;
        var skyMs = sw.Elapsed.TotalMilliseconds - skyAt;
        if (bx1 < 0)
            return r; // (nothing near a lamp or the sky)
        var g = ship.Grid;
        var acc = ship.Sums;
        var sky = ship.Sky;
        var packAt = sw.Elapsed.TotalMilliseconds;
        var scanned = 0;
        // The bricks it may have changed packed again, and their low neighbours (whose last cells are those bricks' first).
        Span<uint> light = stackalloc uint[Stored * Stored * Stored];
        Span<sbyte> dir = stackalloc sbyte[Stored * Stored * Stored * 4];
        var freed = new List<int>();
        var skyFreed = new List<int>();
        int tx = g.AX * Stored, ty = g.AY * Stored;
        for (var bz = Math.Max(0, bz0 - 1); bz <= Math.Min(g.BZ - 1, bz1); bz++)
            for (var by = Math.Max(0, by0 - 1); by <= Math.Min(g.BY - 1, by1); by++)
                for (var bx = Math.Max(0, bx0 - 1); bx <= Math.Min(g.BX - 1, bx1); bx++)
                {
                    var touched = false;
                    for (var o = 0; o < 8 && !touched; o++)
                    {
                        int ix = bx + (o & 1), iy = by + ((o >> 1) & 1), iz = bz + (o >> 2);
                        touched = acc.Touched(ix, iy, iz) || sky.Touched(ix, iy, iz);
                    }
                    if (!touched)
                        continue; // (its sums and sky are as they were packed)
                    scanned++;
                    var any = false;
                    for (var z = 0; z < Stored; z++)
                        for (var y = 0; y < Stored; y++)
                            for (var x = 0; x < Stored; x++)
                            {
                                var c = (z * Stored + y) * Stored + x;
                                Encode(acc, bx * Brick + x, by * Brick + y, bz * Brick + z, out light[c], dir.Slice(c * 4, 4));
                                dir[c * 4 + 3] = (sbyte)sky.Get(bx * Brick + x, by * Brick + y, bz * Brick + z);
                                any |= light[c] != 0;
                            }
                    var bi = (bz * g.BY + by) * g.BX + bx;
                    var id = g.Index[bi];
                    var slot = (id & SkyBit) != 0 ? -1 : (int)id - 1; // (in the light's atlas)
                    var skySlot = id != Open && (id & SkyBit) != 0 ? (int)(id & ~SkyBit) - 1 : -1; // (in the sky's)
                    var fp = sky.Footprint(bx, by, bz);
                    if (!any)
                    {
                        // No light: all open, all shut, or its sky alone in the sky's atlas.
                        if (slot >= 0)
                            freed.Add(slot);
                        if (fp != 2)
                        {
                            if (skySlot >= 0)
                                skyFreed.Add(skySlot);
                            var now = fp == 1 ? Open : 0u;
                            if (id != now)
                                (g.Index[bi], r.Index) = (now, true);
                            continue;
                        }
                        if (skySlot < 0)
                        {
                            if (ship.SkyFree.Count > 0)
                                skySlot = ship.SkyFree.Pop();
                            else if (g.SkyUsed < g.SkySlots)
                                skySlot = g.SkyUsed++;
                            else
                            {
                                r.NeedFull = true; // (no room left in the sky's atlas)
                                return r;
                            }
                            (g.Index[bi], r.Index) = (SkyBit | (uint)(skySlot + 1), true);
                        }
                        else if (SameSky(g, skySlot, dir))
                            continue;
                        int qx = skySlot % g.SAX * Stored, qy = skySlot / g.SAX % g.SAY * Stored, qz = skySlot / (g.SAX * g.SAY) * Stored;
                        int stx = g.SAX * Stored, sty = g.SAY * Stored;
                        for (var z = 0; z < Stored; z++)
                            for (var y = 0; y < Stored; y++)
                                for (var x = 0; x < Stored; x++)
                                    g.SkyAtlas[((long)(qz + z) * sty + qy + y) * stx + qx + x] = dir[((z * Stored + y) * Stored + x) * 4 + 3];
                        r.Slots.Add(~skySlot);
                        continue;
                    }
                    if (skySlot >= 0)
                        skyFreed.Add(skySlot);
                    if (slot < 0)
                    {
                        if (ship.Free.Count > 0)
                            slot = ship.Free.Pop();
                        else if (g.Used < g.Slots)
                            slot = g.Used++;
                        else
                        {
                            r.NeedFull = true; // (no room left in the atlas: the whole body again, with more)
                            return r;
                        }
                        (g.Index[bi], r.Index) = ((uint)slot + 1, true);
                    }
                    else if (Same(g, slot, light, dir))
                        continue;
                    int sx = slot % g.AX * Stored, sy = slot / g.AX % g.AY * Stored, sz = slot / (g.AX * g.AY) * Stored;
                    for (var z = 0; z < Stored; z++)
                        for (var y = 0; y < Stored; y++)
                        {
                            var t = ((long)(sz + z) * ty + sy + y) * tx + sx;
                            var c = (z * Stored + y) * Stored;
                            light.Slice(c, Stored).CopyTo(g.Light.AsSpan((int)t, Stored));
                            dir.Slice(c * 4, Stored * 4).CopyTo(g.Dir.AsSpan((int)(t * 4), Stored * 4));
                        }
                    r.Slots.Add(slot);
                }
        foreach (var f in freed)
            ship.Free.Push(f);
        foreach (var f in skyFreed)
            ship.SkyFree.Push(f);
        g.Kept = g.Used - ship.Free.Count;
        g.SkyKept = g.SkyUsed - ship.SkyFree.Count;
        acc.Untouch();
        sky.Untouch();
        g.OpenBricks = 0;
        foreach (var id in g.Index)
            if (id == Open)
                g.OpenBricks++;
        var sz3 = (rhi - rlo) * g.Cell;
        Console.WriteLine($"[shiplight] \"{ship.Name}\": {moved} door part(s) moved, {switched} lamps switched: {lit} lamps lit again ({maybe} in a door's reach) over {sz3.X:0.#}x{sz3.Y:0.#}x{sz3.Z:0.#} m at most, {r.Slots.Count:N0} bricks written ({g.Kept:N0} kept, room for {g.Slots - g.Kept:N0}; the sky's {g.SkyKept:N0}, room for {g.SkySlots - g.SkyKept:N0}), {rays:N0} rays, {sw.Elapsed.TotalMilliseconds:0} ms on the {how}, {sw.Elapsed.TotalMilliseconds - packAt:0} ms packing {scanned:N0} bricks");
        if (skyRays > 0)
            Console.WriteLine($"[shiplight] \"{ship.Name}\": the sky round the door(s) traced again: {skyRays:N0} rays in {skyMs:0} ms");
        return r;
    }

    /// <summary>
    /// <see cref="Local"/>'s middle on the GPU (ShipLightGpu.cs), the same lamps and cells as the CPU's: each lamp a moved door's box or
    /// a switch could change flooded on the pool with the doors as they were, then as they are now (the voxels are left so), its light
    /// as it is now put on and as it was taken off by the GPU's tracer, and what that changed added to the kept sums. Null: the GPU
    /// couldn't, and nothing was changed but the voxels (the doors now).
    /// </summary>
    private static Result? LocalGpu(Ship ship, Snapshot s, Result r, Stopwatch sw, int moved, int switched, Vector3 blo, Vector3 bhi, Bvh oldDoors, float[] doors, int doorCount)
    {
        var g = ship.Grid;
        var door = blo.X <= bhi.X;
        // Each lamp that may count: one whose reach meets a moved door's box (as the CPU's "maybe"), or whose switch changed.
        var cand = new List<int>();
        var isMaybe = new List<bool>();
        var was = new List<GpuLamp>();
        var now = new List<GpuLamp>();
        for (var li = 0; li < ship.Lamps.Length; li++)
        {
            var maybe = door && Meets(ship.Lamps[li], blo, bhi, 0f);
            var sw0 = s.Eff[li] != ship.Eff[li];
            if (!maybe && !sw0)
                continue;
            var l = ship.Lamps[li];
            int x0, y0, z0, x1, y1, z1;
            if (sw0)
            {
                var a = Vector3.Abs(l.Half) + new Vector3(Range);
                var lo = (l.At - a - g.Origin) / g.Cell;
                var hi = (l.At + a - g.Origin) / g.Cell;
                (x0, y0, z0) = (Math.Max(0, (int)MathF.Floor(lo.X)) & ~1, Math.Max(0, (int)MathF.Floor(lo.Y)) & ~1, Math.Max(0, (int)MathF.Floor(lo.Z)) & ~1);
                (x1, y1, z1) = (Math.Min(g.NX - 1, (int)hi.X), Math.Min(g.NY - 1, (int)hi.Y), Math.Min(g.NZ - 1, (int)hi.Z));
            }
            else
            {
                var m = MathF.Sqrt(Range * Range + 4f * l.Half.LengthSquared()) + g.Cell * 2f;
                var lo = (blo - new Vector3(m) - g.Origin) / g.Cell;
                var hi = (bhi + new Vector3(m) - g.Origin) / g.Cell;
                (x0, y0, z0) = (Math.Max(0, (int)MathF.Floor(lo.X)) & ~1, Math.Max(0, (int)MathF.Floor(lo.Y)) & ~1, Math.Max(0, (int)MathF.Floor(lo.Z)) & ~1);
                (x1, y1, z1) = (Math.Min(g.NX - 1, (int)hi.X), Math.Min(g.NY - 1, (int)hi.Y), Math.Min(g.NZ - 1, (int)hi.Z));
            }
            cand.Add(li);
            isMaybe.Add(maybe);
            var only = !sw0;
            was.Add(new GpuLamp(l with { Colour = l.Colour * ship.Eff[li] }, g.Origin, g.Cell, x0, y0, z0, x1, y1, z1) { Neg = true, Only = only, DoorLo = blo, DoorHi = bhi });
            now.Add(new GpuLamp(l with { Colour = l.Colour * s.Eff[li] }, g.Origin, g.Cell, x0, y0, z0, x1, y1, z1) { Only = only, DoorLo = blo, DoorHi = bhi });
        }
        var t0 = sw.Elapsed.TotalMilliseconds;
        ship.Vox.FloodAll(was, blo, bhi); // (the voxels hold the doors as they were)
        var t1 = sw.Elapsed.TotalMilliseconds;
        if (moved > 0)
            ship.Vox.Doors(doors, doorCount);
        var t2 = sw.Elapsed.TotalMilliseconds;
        ship.Vox.FloodAll(now, blo, bhi);
        var t3 = sw.Elapsed.TotalMilliseconds;
        // The work, in the CPU's order: the door lamps whose flood gets to a door's box, as it was or is now (their light over the cells a ray
        // through it can come from), then each switched lamp (over its whole reach); on as it is now, then off as it was baked.
        var on = new List<GpuLamp>();
        var off = new List<GpuLamp>();
        int bx0 = int.MaxValue, by0 = int.MaxValue, bz0 = int.MaxValue, bx1 = -1, by1 = -1, bz1 = -1;
        Vector3 rlo = new(float.MaxValue), rhi = new(float.MinValue);
        var maybeCount = isMaybe.Count(m => m);
        var lit = 0;
        for (var pass = 0; pass < 2; pass++)
            for (var k = 0; k < cand.Count; k++)
            {
                var li = cand[k];
                var sw0 = s.Eff[li] != ship.Eff[li];
                if (sw0 != (pass == 1))
                    continue;
                var near = isMaybe[k] && (was[k].ReachedDoor || now[k].ReachedDoor);
                if (was[k].WorkEmpty || !sw0 && (!near || s.Eff[li] == Vector3.Zero && ship.Eff[li] == Vector3.Zero))
                    continue;
                lit++;
                if (s.Eff[li] != Vector3.Zero && !now[k].Empty)
                    on.Add(now[k]);
                if (ship.Eff[li] != Vector3.Zero && !was[k].Empty)
                {
                    was[k].Old = moved > 0 && (!sw0 || near); // (the doors as they were; a switched lamp no door could reach: as they are, as the CPU's)
                    off.Add(was[k]);
                }
                var w = was[k];
                (bx0, by0, bz0) = (Math.Min(bx0, w.CX0 / Brick), Math.Min(by0, w.CY0 / Brick), Math.Min(bz0, w.CZ0 / Brick));
                (bx1, by1, bz1) = (Math.Max(bx1, (w.CX1 + 1) / Brick), Math.Max(by1, (w.CY1 + 1) / Brick), Math.Max(bz1, (w.CZ1 + 1) / Brick));
                (rlo, rhi) = (Vector3.Min(rlo, new Vector3(w.CX0, w.CY0, w.CZ0)), Vector3.Max(rhi, new Vector3(w.CX1 + 1, w.CY1 + 1, w.CZ1 + 1)));
            }
        on.AddRange(off);
        long rays = 0;
        var how = "GPU";
        if (on.Count > 0)
        {
            rays = ShipLightGpu.Run(new ShipLightGpu.Job(ship.Name, g.Origin, g.Cell, g.NX, g.NY, g.NZ, ship.Still, ship.Doors, moved > 0 ? oldDoors : null, ship.Glass, on, ship.Sums), out var gpuHow);
            if (rays < 0)
            {
                if (gpuHow != "untouched")
                {
                    r.NeedFull = true; // (part of its light is in the sums: all again)
                    return r;
                }
                return null;
            }
            how = $"GPU ({t0:0} ms to place the doors, {t1 - t0 + t3 - t2:0} ms for {cand.Count * 2} floods, {t2 - t1:0} ms to lay the doors' voxels, {gpuHow})";
        }
        for (var li = 0; li < ship.Lamps.Length; li++)
            ship.Eff[li] = s.Eff[li];
        return PackLocal(ship, r, sw, bx0, by0, bz0, bx1, by1, bz1, rlo, rhi, moved, switched, lit, maybeCount, rays, how, blo, bhi);
    }

    /// <summary>
    /// One lamp's pass for the GPU's tracer (ShipLightGpu.cs): its light (the colour its switch gives it), the cells it lights as
    /// <see cref="LightOne"/> takes them (the box <c>CX0..CX1</c> asked for, cut to its reach, from an even cell: <c>X0..X1</c>, and
    /// the coarse lattice's <c>NX x NY x NZ</c>), taken off (<see cref="Neg"/>), only where a ray can cross the door's box (<see cref="Only"/>),
    /// past the doors as they were (<see cref="Old"/>). <see cref="Voxels.FloodAll"/> fills <see cref="List"/>: the voxels of its coarse
    /// box its flood reaches (i | j &lt;&lt; 10 | k &lt;&lt; 20), and whether it reached the door's box.
    /// </summary>
    internal sealed class GpuLamp
    {
        public readonly Lamp L;
        public readonly int CX0, CY0, CZ0, CX1, CY1, CZ1, X0, Y0, Z0, X1, Y1, Z1, NX, NY, NZ;
        public readonly bool Empty, WorkEmpty;
        public bool Neg, Only, Old, ReachedDoor;
        public Vector3 DoorLo, DoorHi;
        public uint[] List = [];

        public GpuLamp(Lamp l, Vector3 origin, float cell, int cx0, int cy0, int cz0, int cx1, int cy1, int cz1)
        {
            L = l;
            (CX0, CY0, CZ0, CX1, CY1, CZ1) = (cx0, cy0, cz0, cx1, cy1, cz1);
            var a = Vector3.Abs(l.Half) + new Vector3(Range);
            int x0 = Math.Max(cx0, (int)((l.At.X - a.X - origin.X) / cell)), x1 = Math.Min(cx1, (int)((l.At.X + a.X - origin.X) / cell));
            int y0 = Math.Max(cy0, (int)((l.At.Y - a.Y - origin.Y) / cell)), y1 = Math.Min(cy1, (int)((l.At.Y + a.Y - origin.Y) / cell));
            int z0 = Math.Max(cz0, (int)((l.At.Z - a.Z - origin.Z) / cell)), z1 = Math.Min(cz1, (int)((l.At.Z + a.Z - origin.Z) / cell));
            WorkEmpty = cx0 > cx1 || cy0 > cy1 || cz0 > cz1;
            Empty = x0 > x1 || y0 > y1 || z0 > z1 || WorkEmpty;
            (X0, Y0, Z0, X1, Y1, Z1) = (x0 & ~1, y0 & ~1, z0 & ~1, x1, y1, z1);
            (NX, NY, NZ) = Empty ? (0, 0, 0) : ((x1 - X0) / 2 + 2, (y1 - Y0) / 2 + 2, (z1 - Z0) / 2 + 2);
        }
    }

    /// <summary>Does lamp <paramref name="l"/>'s reach (plus <paramref name="more"/>) meet the box?</summary>
    private static bool Meets(Lamp l, Vector3 lo, Vector3 hi, float more)
    {
        var a = Vector3.Abs(l.Half) + new Vector3(Range + more);
        return l.At.X + a.X >= lo.X && l.At.X - a.X <= hi.X && l.At.Y + a.Y >= lo.Y && l.At.Y - a.Y <= hi.Y && l.At.Z + a.Z >= lo.Z && l.At.Z - a.Z <= hi.Z;
    }

    /// <summary>Cell (x, y, z) as the grid holds it now (its own brick's stored copy; none: dark).</summary>
    private static void Old(Grid g, int x, int y, int z, out uint light, Span<sbyte> dir)
    {
        var id = g.Index[((z / Brick) * g.BY + y / Brick) * g.BX + x / Brick];
        var slot = (id & SkyBit) != 0 ? -1 : (int)id - 1;
        if (slot < 0)
        {
            light = 0;
            dir.Clear();
            return;
        }
        int tx = g.AX * Stored, ty = g.AY * Stored;
        int sx = slot % g.AX * Stored + x % Brick, sy = slot / g.AX % g.AY * Stored + y % Brick, sz = slot / (g.AX * g.AY) * Stored + z % Brick;
        var t = ((long)sz * ty + sy) * tx + sx;
        light = g.Light[t];
        g.Dir.AsSpan((int)(t * 4), 4).CopyTo(dir);
    }

    /// <summary>Cell (x, y, z)'s light as the grid holds it (RGB9E5; a check compares a door's bake with a whole one).</summary>
    public static uint CellLight(Grid g, int x, int y, int z)
    {
        Span<sbyte> d = stackalloc sbyte[4];
        Old(g, x, y, z, out var light, d);
        return light;
    }

    /// <summary>Does atlas brick <paramref name="slot"/> hold these already (a low neighbour whose last cells didn't change)?</summary>
    private static bool Same(Grid g, int slot, ReadOnlySpan<uint> light, ReadOnlySpan<sbyte> dir)
    {
        int tx = g.AX * Stored, ty = g.AY * Stored;
        int sx = slot % g.AX * Stored, sy = slot / g.AX % g.AY * Stored, sz = slot / (g.AX * g.AY) * Stored;
        for (var z = 0; z < Stored; z++)
            for (var y = 0; y < Stored; y++)
            {
                var t = (int)(((long)(sz + z) * ty + sy + y) * tx + sx);
                var c = (z * Stored + y) * Stored;
                if (!light.Slice(c, Stored).SequenceEqual(g.Light.AsSpan(t, Stored)) || !dir.Slice(c * 4, Stored * 4).SequenceEqual(g.Dir.AsSpan(t * 4, Stored * 4)))
                    return false;
            }
        return true;
    }

    /// <summary>Does the sky's atlas brick <paramref name="slot"/> hold these cells' sky already (the w of each of <paramref name="dir"/>)?</summary>
    private static bool SameSky(Grid g, int slot, ReadOnlySpan<sbyte> dir)
    {
        int qx = slot % g.SAX * Stored, qy = slot / g.SAX % g.SAY * Stored, qz = slot / (g.SAX * g.SAY) * Stored;
        int stx = g.SAX * Stored, sty = g.SAY * Stored;
        for (var z = 0; z < Stored; z++)
            for (var y = 0; y < Stored; y++)
                for (var x = 0; x < Stored; x++)
                    if (g.SkyAtlas[((long)(qz + z) * sty + qy + y) * stx + qx + x] != dir[((z * Stored + y) * Stored + x) * 4 + 3])
                        return false;
        return true;
    }

    /// <summary>Cell (<paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/>)'s six sums (none: dark) as the atlas stores them.</summary>
    private static void Encode(Accum acc, int x, int y, int z, out uint light, Span<sbyte> dir)
    {
        dir.Clear();
        var (a, o) = acc.At(x, y, z);
        if (a == null)
        {
            light = 0;
            return;
        }
        var lum = a[o] + a[o + 1] + a[o + 2];
        if (lum <= Dark)
        {
            light = 0; // (a switched-off lamp's sums leave a float's crumb: dark, as a whole bake has it)
            return;
        }
        light = Rgb9e5(a[o], a[o + 1], a[o + 2]);
        dir[0] = Snorm(a[o + 3] / lum); // (the light's average direction; its length: how one-sided)
        dir[1] = Snorm(a[o + 4] / lum);
        dir[2] = Snorm(a[o + 5] / lum);
    }

    /// <summary>A brick's side in cells (the GPU's copy holds one more each way, its high neighbours' first cells, so its filtering never reads past it).</summary>
    public const int Brick = 8, Stored = Brick + 1;

    /// <summary>The most bricks a ship's grid spans before its cell grows (only the ones that hold light are kept).</summary>
    public const long MaxBricks = 4_000_000;

    /// <summary>
    /// The light reaching each cell of a box of the grid (from cell <c>(ox, oy, oz)</c>, <c>nx x ny x nz</c>) as it is summed, in bricks
    /// made on first use (most of a ship's grid gets none: 15% on the Zero Day). A door's bake sums only its region's.
    /// </summary>
    internal sealed class Accum(int ox, int oy, int oz, int nx, int ny, int nz)
    {
        private readonly int _bx = (nx + Brick - 1) / Brick, _by = (ny + Brick - 1) / Brick, _bz = (nz + Brick - 1) / Brick;
        private readonly float[]?[] _b = new float[]?[(long)((nx + Brick - 1) / Brick) * ((ny + Brick - 1) / Brick) * ((nz + Brick - 1) / Brick)];
        private const int Per = Brick * Brick * Brick;
        private readonly byte[] _touched = new byte[(long)((nx + Brick - 1) / Brick) * ((ny + Brick - 1) / Brick) * ((nz + Brick - 1) / Brick)];

        /// <summary>Whether brick (<paramref name="bx"/>, <paramref name="by"/>, <paramref name="bz"/>)'s sums were added to since <see cref="Untouch"/> (past the grid: no).</summary>
        public bool Touched(int bx, int by, int bz) =>
            (uint)bx < (uint)_bx && (uint)by < (uint)_by && (uint)bz < (uint)_bz && _touched[(bz * _by + by) * _bx + bx] != 0;

        public void Untouch() => Array.Clear(_touched);

        public void Add(int x, int y, int z, Vector3 col, Vector3 dir)
        {
            (x, y, z) = (x - ox, y - oy, z - oz);
            var bi = ((z / Brick) * _by + y / Brick) * _bx + x / Brick;
            var a = _b[bi] ?? Make(bi);
            _touched[bi] = 1;
            var o = (((z % Brick) * Brick + y % Brick) * Brick + x % Brick) * 6;
            var lum = col.X + col.Y + col.Z;
            a[o] += col.X;
            a[o + 1] += col.Y;
            a[o + 2] += col.Z;
            a[o + 3] += dir.X * lum;
            a[o + 4] += dir.Y * lum;
            a[o + 5] += dir.Z * lum;
        }

        /// <summary>Brick <paramref name="bi"/>'s six sums a cell (its cells in this order) added to it, made when there is anything to add (the GPU's tracer: ShipLightGpu.cs).</summary>
        public void AddBrick(int bi, ReadOnlySpan<float> sums)
        {
            var a = _b[bi];
            if (a == null)
            {
                if (!sums.ContainsAnyExcept(0f))
                    return;
                a = Make(bi);
            }
            else if (!sums.ContainsAnyExcept(0f))
                return; // (nothing to add: it packs as it did)
            _touched[bi] = 1;
            for (var i = 0; i < a.Length; i++)
                a[i] += sums[i];
        }

        private float[] Make(int bi)
        {
            Interlocked.CompareExchange(ref _b[bi], new float[Per * 6], null);
            return _b[bi]!;
        }

        /// <summary>Cell (x, y, z)'s six sums (the grid's numbering), or null where its brick has none (past the box: the nearest inside).</summary>
        public (float[]? A, int O) At(int x, int y, int z)
        {
            (x, y, z) = (Math.Clamp(x - ox, 0, nx - 1), Math.Clamp(y - oy, 0, ny - 1), Math.Clamp(z - oz, 0, nz - 1));
            var a = _b[((z / Brick) * _by + y / Brick) * _bx + x / Brick];
            return (a, (((z % Brick) * Brick + y % Brick) * Brick + x % Brick) * 6);
        }

        /// <summary>
        /// The kept bricks (any cell lit in its stored footprint) into the atlas, and the index of where each went (the whole grid's sums:
        /// <paramref name="gx"/> x <paramref name="gy"/> x <paramref name="gz"/> cells). The atlas is made a quarter bigger, for the bricks a door may light.
        /// </summary>
        public Grid Pack(int gx, int gy, int gz, SkyCells sky)
        {
            var keep = new List<int>();
            var open = new List<int>();
            var skyOnly = new List<int>();
            for (var bz = 0; bz < _bz; bz++)
                for (var by = 0; by < _by; by++)
                    for (var bx = 0; bx < _bx; bx++)
                    {
                        var lit = false;
                        for (var o = 0; o < 8 && !lit; o++)
                        {
                            int ix = bx + (o & 1), iy = by + ((o >> 1) & 1), iz = bz + (o >> 2);
                            lit = ix < _bx && iy < _by && iz < _bz && _b[(iz * _by + iy) * _bx + ix] != null; // (its own, or a high neighbour its last cells filter into)
                        }
                        var fp = sky.Footprint(bx, by, bz); // (its sky: all shut, all open or mixed)
                        if (lit)
                            keep.Add((bz * _by + by) * _bx + bx);
                        else if (fp == 2)
                            skyOnly.Add((bz * _by + by) * _bx + bx);
                        else if (fp == 1)
                            open.Add((bz * _by + by) * _bx + bx);
                    }
            var (ax, ay, az) = AtlasSize(keep.Count, keep.Count / 4 + 64);
            var (sax, say, saz) = AtlasSize(skyOnly.Count, skyOnly.Count / 2 + 1024); // (a byte a cell: a door that lets the sky into a shut room makes many, 0.7 MB a thousand)
            int tx = ax * Stored, ty = ay * Stored, tz = az * Stored;
            int stx = sax * Stored, sty = say * Stored, stz = saz * Stored;
            var g = new Grid
            {
                NX = gx, NY = gy, NZ = gz, BX = _bx, BY = _by, BZ = _bz, AX = ax, AY = ay, AZ = az, Kept = keep.Count, Used = keep.Count,
                Index = new uint[_bx * _by * _bz], Light = new uint[(long)tx * ty * tz], Dir = new sbyte[(long)tx * ty * tz * 4], OpenBricks = open.Count,
                SAX = sax, SAY = say, SAZ = saz, SkyKept = skyOnly.Count, SkyUsed = skyOnly.Count, SkyAtlas = new sbyte[(long)stx * sty * stz],
            };
            foreach (var bi in open)
                g.Index[bi] = Open;
            Parallel.For(0, skyOnly.Count, k =>
            {
                var bi = skyOnly[k];
                g.Index[bi] = SkyBit | (uint)(k + 1);
                int bx = bi % _bx, by = bi / _bx % _by, bz = bi / (_bx * _by);
                int sx = k % sax * Stored, sy = k / sax % say * Stored, sz = k / (sax * say) * Stored;
                for (var z = 0; z < Stored; z++)
                    for (var y = 0; y < Stored; y++)
                        for (var x = 0; x < Stored; x++)
                            g.SkyAtlas[((long)(sz + z) * sty + sy + y) * stx + sx + x] = (sbyte)sky.Get(bx * Brick + x, by * Brick + y, bz * Brick + z);
            });
            Parallel.For(0, keep.Count, k =>
            {
                var bi = keep[k];
                g.Index[bi] = (uint)k + 1;
                int bx = bi % _bx, by = bi / _bx % _by, bz = bi / (_bx * _by);
                int sx = k % ax * Stored, sy = k / ax % ay * Stored, sz = k / (ax * ay) * Stored;
                Span<sbyte> d = stackalloc sbyte[4];
                for (var z = 0; z < Stored; z++)
                    for (var y = 0; y < Stored; y++)
                        for (var x = 0; x < Stored; x++)
                        {
                            var t = ((long)(sz + z) * ty + sy + y) * tx + sx + x;
                            Encode(this, bx * Brick + x, by * Brick + y, bz * Brick + z, out g.Light[t], d);
                            d[3] = (sbyte)sky.Get(bx * Brick + x, by * Brick + y, bz * Brick + z);
                            d.CopyTo(g.Dir.AsSpan((int)(t * 4), 4));
                        }
            });
            return g;
        }
    }

    private static sbyte Snorm(float v) => (sbyte)Math.Clamp(MathF.Round(v * 127f), -127f, 127f);

    /// <summary>What stands in a ray's way: the still parts' tree and the doors' as they are now.</summary>
    internal readonly struct Occluders(Bvh still, Bvh doors, Bvh? glass, float glassPass = GlassPass)
    {
        public bool Blocked(Vector3 from, Vector3 to) => doors.Blocked(from, to) || still.Blocked(from, to) || glass != null && PastGlass(from, to); // (the doors' small tree first: a door's bake's rays mostly cross a door)

        private bool PastGlass(Vector3 from, Vector3 to)
        {
            var d = to - from;
            var len = d.Length();
            if (len < 0.02f)
                return false;
            if (len > glassPass && glass!.Blocked(from + d * (glassPass / len), to))
                return true; // (a window further off than GlassPass)
            if (!glass!.Blocked(from, from + d * (MathF.Min(glassPass + 0.02f, len) / len), out var n))
                return false;
            // A window near: the light goes through only if the cell is in front of a pane (a line through it along the normal of
            // the glass it met crosses glass), in the window's own opening, not beside it over the skin.
            return n == Vector3.Zero || !glass.Blocked(from - n * glassPass, from + n * glassPass);
        }
    }

    /// <summary>
    /// How far past a window a lamp's light still reaches a cell (m; the GPU's tracer reads it as uGlassPass). A room's light out through
    /// a window lit the cells over the skin round it, and the skin, reading the grid a cell and a half off, showed patches of light
    /// where no lamp reaches (Sean's Grafter S, 2026-12-05); stopped at the glass itself, the window's own sill and jambs read the dark
    /// cells just past it and went black. So a ray from a cell to a lamp goes through glass only when the glass is within this of the
    /// cell and the cell is in front of a pane (a line through it along that glass's normal crosses glass): the window's opening, its
    /// sill, jambs and frame, keep their light, and the skin beside or below it gets none. Measured with `--light-bake --leaks` on the
    /// Grafter S: by distance alone, 0.3 m kept its side windows' sills 2% of their light and 0.7 m 71%, but in game a band 20 cm deep
    /// lit on the skin under the 4.5 m window; in front of a pane only, 1 m keeps the sills 87% and that band dark.
    /// </summary>
    public const float GlassPass = 1f;

    /// <summary>
    /// One lamp into the sums (<paramref name="sign"/> -1: taken off them): every cell in its reach within cells <c>(x0..x1, y0..y1,
    /// z0..z1)</c> (a door's bake: what it may change, starting on an even cell), by z slices on the pool. Returns the rays cast.
    /// </summary>
    private static long LightOne(Lamp lamp, Occluders bvh, Voxels vox, int stamp, Vector3 origin, float cell, int cx0, int cy0, int cz0, int cx1, int cy1, int cz1, Accum acc, float sign, Vector3 doorLo = default, Vector3 doorHi = default)
    {
        var a = Vector3.Abs(lamp.Half) + new Vector3(Range);
        int x0 = Math.Max(cx0, (int)((lamp.At.X - a.X - origin.X) / cell)), x1 = Math.Min(cx1, (int)((lamp.At.X + a.X - origin.X) / cell));
        int y0 = Math.Max(cy0, (int)((lamp.At.Y - a.Y - origin.Y) / cell)), y1 = Math.Min(cy1, (int)((lamp.At.Y + a.Y - origin.Y) / cell));
        int z0 = Math.Max(cz0, (int)((lamp.At.Z - a.Z - origin.Z) / cell)), z1 = Math.Min(cz1, (int)((lamp.At.Z + a.Z - origin.Z) / cell));
        if (x0 > x1 || y0 > y1 || z0 > z1)
            return 0;
        x0 &= ~1; y0 &= ~1; z0 &= ~1; // (the coarse lattice on even cells; a region starts on a brick, so this stays in it)
        // Pass 1: visibility at every other cell (a byte, 255 seen whole, 0 hidden, 1 out of reach: no ray).
        int cx = (x1 - x0) / 2 + 2, cy = (y1 - y0) / 2 + 2, cz = (z1 - z0) / 2 + 2;
        var size = cx * cy * cz;
        // (a door's bake: only the cells some ray to the line could take through the door's box, a fine cell's test grown by its coarse
        // corners' reach and the light's own offset, a coarse one's by a fine cell's reach more; every other cell's light is the same either way)
        var only = doorLo != doorHi;
        Vector3 fineLo = doorLo - new Vector3(cell * 4f), fineHi = doorHi + new Vector3(cell * 4f);
        Vector3 coarseLo = fineLo - new Vector3(cell * 3.5f), coarseHi = fineHi + new Vector3(cell * 3.5f);
        var coarse = ArrayPool<byte>.Shared.Rent(size); // (pooled: a lamp's was 0.5-2 MB, on the large object heap each time)
        Array.Clear(coarse, 0, size);
        long rays = 0;
        try
        {
            Parallel.For(0, cz, () => 0L, (k, _, local) =>
            {
                var z = z0 + k * 2;
                for (var j = 0; j < cy; j++)
                    for (var i = 0; i < cx; i++)
                    {
                        var p = origin + new Vector3((x0 + i * 2 + 0.5f) * cell, (y0 + j * 2 + 0.5f) * cell, (z + 0.5f) * cell);
                        if (!vox.Reached((x0 >> 1) + i, (y0 >> 1) + j, z >> 1, stamp) || only && !Through(lamp, p, coarseLo, coarseHi))
                            continue; // (0: hidden, no ray: no way to it that a wall doesn't close)
                        coarse[(k * cy + j) * cx + i] = Reaches(lamp, p, 0.6f) ? (byte)MathF.Round(Visible(lamp, p, bvh, ref local) * 254f) : (byte)255;
                    }
                return local;
            }, l => Interlocked.Add(ref rays, l));
            // Pass 2: each cell's light; its visibility from the coarse corners round it where they agree, else traced.
            Parallel.For(z0, z1 + 1, () => 0L, (z, _, local) =>
            {
                var kz = (z - z0) >> 1;
                var fz = (z - z0) & 1;
                for (var y = y0; y <= y1; y++)
                {
                    var ky = (y - y0) >> 1;
                    var fy = (y - y0) & 1;
                    for (var x = x0; x <= x1; x++)
                    {
                        if (!vox.Reached(x >> 1, y >> 1, z >> 1, stamp))
                            continue;
                        var p = origin + new Vector3((x + 0.5f) * cell, (y + 0.5f) * cell, (z + 0.5f) * cell);
                        if (only && !Through(lamp, p, fineLo, fineHi) || !Light(lamp, p, out var col, out var dir))
                            continue;
                        var kx = (x - x0) >> 1;
                        var fx = (x - x0) & 1;
                        float vis;
                        var c0 = coarse[(kz * cy + ky) * cx + kx];
                        if ((fx | fy | fz) == 0 && c0 != 255)
                            vis = c0 / 254f;
                        else
                        {
                            // (the 8 coarse corners round it: within an eighth of each other (seen whole, hidden, or a soft shadow's smooth
                            // middle), it is their blend; a hard edge between them, or a corner out of reach, its own rays)
                            float lo8 = 255f, hi8 = 0f, sum = 0f;
                            for (var o = 0; o < 8; o++)
                            {
                                int ix = Math.Min(kx + (o & 1) * fx, cx - 1), iy = Math.Min(ky + ((o >> 1) & 1) * fy, cy - 1), iz = Math.Min(kz + (o >> 2) * fz, cz - 1);
                                float cv = coarse[(iz * cy + iy) * cx + ix];
                                (lo8, hi8, sum) = (MathF.Min(lo8, cv), MathF.Max(hi8, cv), sum + cv);
                            }
                            // (a fine cell is a corner, an edge's or a face's middle or the cube's centre of the coarse lattice: with fx, fy or fz 0
                            // the loop reads a corner twice over, so the sum is the mean of the corners it lies between)
                            vis = hi8 < 255f && hi8 - lo8 <= 32f ? sum / (8f * 254f) : Visible(lamp, p, bvh, ref local);
                        }
                        if (vis <= 0f)
                            continue;
                        acc.Add(x, y, z, col * (vis * sign), dir);
                    }
                }
                return local;
            }, l => Interlocked.Add(ref rays, l));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(coarse);
        }
        return rays;
    }

    /// <summary>
    /// Could a ray from <paramref name="p"/> to a point of the lamp's line cross the box: does the triangle of <paramref name="p"/> and the
    /// line's ends meet it (the separating axis test: the box's three axes, the triangle's normal, and each edge across each box axis)?
    /// </summary>
    private static bool Through(Lamp lamp, Vector3 p, Vector3 lo, Vector3 hi)
    {
        var c = (lo + hi) * 0.5f;
        var h = (hi - lo) * 0.5f;
        Vector3 v0 = p - c, v1 = lamp.At - lamp.Half - c, v2 = lamp.At + lamp.Half - c;
        if (MathF.Max(v0.X, MathF.Max(v1.X, v2.X)) < -h.X || MathF.Min(v0.X, MathF.Min(v1.X, v2.X)) > h.X
            || MathF.Max(v0.Y, MathF.Max(v1.Y, v2.Y)) < -h.Y || MathF.Min(v0.Y, MathF.Min(v1.Y, v2.Y)) > h.Y
            || MathF.Max(v0.Z, MathF.Max(v1.Z, v2.Z)) < -h.Z || MathF.Min(v0.Z, MathF.Min(v1.Z, v2.Z)) > h.Z)
            return false;
        Vector3 e0 = v1 - v0, e1 = v2 - v1, e2 = v0 - v2;
        if (!Apart(Vector3.Cross(e0, e1)))
            return false;
        Span<Vector3> edges = [e0, e1, e2];
        foreach (var e in edges)
        {
            if (!Apart(new Vector3(0f, -e.Z, e.Y)) || !Apart(new Vector3(e.Z, 0f, -e.X)) || !Apart(new Vector3(-e.Y, e.X, 0f)))
                return false;
        }
        return true;

        bool Apart(Vector3 axis) // (true: the box and the triangle overlap along it; a zero axis never separates)
        {
            float a = Vector3.Dot(v0, axis), b = Vector3.Dot(v1, axis), d = Vector3.Dot(v2, axis);
            var r = h.X * MathF.Abs(axis.X) + h.Y * MathF.Abs(axis.Y) + h.Z * MathF.Abs(axis.Z);
            return !(MathF.Min(a, MathF.Min(b, d)) > r || MathF.Max(a, MathF.Max(b, d)) < -r);
        }
    }

    /// <summary>Is <paramref name="p"/> within the lamp's range (plus <paramref name="more"/>), by its nearest point?</summary>
    private static bool Reaches(Lamp lamp, Vector3 p, float more)
    {
        var hh = lamp.Half.LengthSquared();
        var c = hh > 1e-6f ? lamp.At + lamp.Half * Math.Clamp(Vector3.Dot(p - lamp.At, lamp.Half) / hh, -1f, 1f) : lamp.At;
        return Vector3.DistanceSquared(c, p) < (Range + more) * (Range + more);
    }

    /// <summary>The lamp's unshadowed light at <paramref name="p"/> before the surface's facing (the shader's DynLight strip, its face term
    /// apart), and the unit direction to its nearest point. False where it gives none.</summary>
    private static bool Light(Lamp lamp, Vector3 p, out Vector3 col, out Vector3 dir)
    {
        var c = lamp.At;
        var hh = lamp.Half.LengthSquared();
        var run = 1f;
        if (hh > 1e-6f)
        {
            var hl = MathF.Sqrt(hh);
            var ax = lamp.Half / hl;
            var t = Vector3.Dot(p - c, ax);
            var dp = MathF.Max((p - c - ax * t).Length(), 0.1f);
            run = MathF.Max((MathF.Atan((hl - t) / dp) + MathF.Atan((hl + t) / dp)) / (2f * MathF.Atan(StripPiece / dp)), 1f);
            c += ax * Math.Clamp(t, -hl, hl);
        }
        var l = c - p;
        var d = l.Length();
        var q = Math.Clamp(d / Range, 0f, 1f);
        var f = (1f - q * q) * (1f - q * q);
        if (f <= 0f)
        {
            (col, dir) = (default, default);
            return false;
        }
        dir = l / MathF.Max(d, 1e-3f);
        var strip = 2f * (StripFill + (1f - StripFill) * MathF.Max(Vector3.Dot(-dir, lamp.Face), 0f));
        col = lamp.Colour * (f * run * strip);
        return col.X + col.Y + col.Z > 1e-5f;
    }

    /// <summary>
    /// How much of the lamp's line <paramref name="p"/> sees, 0 to 1: the line cut into pieces (about 40 cm, at most 16), one ray to a
    /// point at the middle of each (the same for every cell: no speckle), each weighed by the angle it fills from <paramref name="p"/> (what it gives of the line's light).
    /// </summary>
    private static float Visible(Lamp lamp, Vector3 p, Occluders bvh, ref long rays)
    {
        var face = lamp.Face * 0.03f; // (off the strip's own face: its housing is no shadow on what it lights)
        var hh = lamp.Half.LengthSquared();
        if (hh <= 1e-6f)
        {
            rays++;
            return bvh.Blocked(p, lamp.At + face) ? 0f : 1f;
        }
        var hl = MathF.Sqrt(hh);
        var ax = lamp.Half / hl;
        var t = Vector3.Dot(p - lamp.At, ax);
        var dp = MathF.Max((p - lamp.At - ax * t).Length(), 0.05f);
        var k = Math.Clamp((int)MathF.Ceiling(2f * hl / 0.4f), 2, 16);
        // Each piece's weight first (the angle it fills), then its rays in an order spread along the line (every fourth piece first):
        // once the first four agree, seen or hidden, the rest are taken to as well (open air and the far side of a wall: most cells).
        Span<float> w = stackalloc float[16];
        var a0 = MathF.Atan((-hl - t) / dp);
        float all = 0f;
        for (var s = 0; s < k; s++)
        {
            var a1 = MathF.Atan((-hl + 2f * hl * (s + 1) / k - t) / dp);
            w[s] = MathF.Max(a1 - a0, 0f);
            all += w[s];
            a0 = a1;
        }
        if (all <= 0f)
            return 0f;
        var seen = 0f;
        int cast = 0, hits = 0;
        for (var pass = 0; pass < 4; pass++)
            for (var s = pass; s < k; s += 4)
            {
                if (w[s] <= 1e-4f)
                    continue;
                if (cast >= 4 && (hits == 0 || hits == cast))
                    return hits == 0 ? 1f : 0f;
                float u0 = -hl + 2f * hl * s / k, u1 = -hl + 2f * hl * (s + 1) / k;
                var u = (u0 + u1) * 0.5f; // (each piece's middle, the same for every cell: a jitter a cell made speckle where pieces were part hidden)
                rays++;
                cast++;
                if (bvh.Blocked(p, lamp.At + ax * u + face))
                    hits++;
                else
                    seen += w[s];
            }
        return seen / all;
    }

    /// <summary>RGB9E5 (GL_UNSIGNED_INT_5_9_9_9_REV): a shared exponent, 9 bits a channel.</summary>
    public static uint Rgb9e5(float r, float g, float b)
    {
        const float Max = 65408f;
        r = Math.Clamp(r, 0f, Max);
        g = Math.Clamp(g, 0f, Max);
        b = Math.Clamp(b, 0f, Max);
        var m = MathF.Max(r, MathF.Max(g, b));
        if (m < 1e-7f)
            return 0;
        var e = Math.Max(-16, (int)MathF.Floor(MathF.Log2(m))) + 1 + 15;
        var scale = MathF.Pow(2f, e - 15 - 9);
        if ((int)MathF.Round(m / scale) == 512)
        {
            e++;
            scale *= 2f;
        }
        uint R = (uint)MathF.Round(r / scale), G = (uint)MathF.Round(g / scale), B = (uint)MathF.Round(b / scale);
        return Math.Min(R, 511u) | Math.Min(G, 511u) << 9 | Math.Min(B, 511u) << 18 | (uint)e << 27;
    }

    /// <summary>
    /// The mesh as voxels of two cells (which hold a surface), and for each lamp the voxels its light can get to without crossing one: a
    /// flood from its line through the empty voxels in its range, taking the surface voxels it touches. Cells in a voxel it never reaches
    /// (the far side of a wall, the next deck, the outside of the hull) get no ray: on a ship most cells in a lamp's range are those.
    /// The still parts' voxels are kept; the doors' are laid over a copy of them for each bake (<see cref="Doors"/>).
    /// </summary>
    internal sealed class Voxels
    {
        /// <summary>
        /// How many solid voxels a lamp's flood goes on through past the first it meets (Sean's Grafter S, 2026-12-05). A voxel is solid
        /// where a surface passes within its reach, so a sloped wall, or a lining a hand off the hull, is a band of solid voxels two or
        /// three thick, and a flood that stopped at the first left the cells of the band's next voxels, between it and the wall, with no
        /// rays: blocks of black on the room's own walls and floor, stepped along a slope. Going on into solid voxels only (never out of
        /// the band's far side into open air) costs more rays (the Grafter S 2: 4.2 to 6.1 million); the rays still say what each cell
        /// sees. Deeper found no more on the Grafter S 2.
        /// </summary>
        public const int SolidDepth = 1;
        private const int DepthShift = 29, IndexMask = (1 << DepthShift) - 1; // (a flood queue entry: the voxel and how deep in solid ones)

        private readonly bool[] _still, _solid;
        private readonly int[] _reach; // (the last lamp that reached each voxel: its stamp, which goes on rising from bake to bake)
        private readonly byte[] _depthOf; // (for that lamp, the fewest solid voxels it came through to it: Flood)
        private readonly int _nx, _ny, _nz;
        private readonly Vector3 _origin;
        private readonly float _v;
        private int[] _queue = new int[4096];

        public Voxels(Vector3 origin, float v, int nx, int ny, int nz)
        {
            (_origin, _v, _nx, _ny, _nz) = (origin, v, nx, ny, nz);
            _still = new bool[nx * ny * nz];
            _solid = new bool[nx * ny * nz];
            _reach = new int[nx * ny * nz];
            _depthOf = new byte[nx * ny * nz];
        }

        public void Still(float[] tris, int count) => Lay(_still, tris, count);

        // ---- The sky's regions (ShipLightBake.Sky.cs) ----
        public const byte InO = 1, InR = 2, NearSolid = 4, NearR = 8;
        private bool[]? _glass;
        private byte[]? _reg;

        /// <summary>The still parts' windows (the outside's flood stops at them).</summary>
        public void Glass(float[] tris, int count)
        {
            _glass = new bool[_still.Length];
            Lay(_glass, tris, count);
        }

        public int Index(int x, int y, int z) => (z * _ny + y) * _nx + x;
        public Vector3 Centre(int x, int y, int z) => _origin + new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) * _v;

        /// <summary>Each voxel's sky flags as last flooded (<see cref="FloodSky"/>).</summary>
        public byte[] Regions() => _reg ?? FloodSky();

        /// <summary>
        /// The sky's regions with the doors as they are now: the outside (<see cref="InO"/>: flooded from the grid's edge through air,
        /// not glass), where the sky gets to (<see cref="InR"/>: through air and glass), and each grown by a voxel all round
        /// (<see cref="NearR"/>), and the voxels within one of a solid one (<see cref="NearSolid"/>).
        /// </summary>
        public byte[] FloodSky()
        {
            var n = _still.Length;
            var reg = _reg ??= new byte[n];
            Array.Clear(reg);
            var queue = System.Buffers.ArrayPool<int>.Shared.Rent(n);
            try
            {
                FloodFrom(reg, queue, InO, true);
                FloodFrom(reg, queue, InR, false);
            }
            finally
            {
                System.Buffers.ArrayPool<int>.Shared.Return(queue);
            }
            var tmp = new byte[n];
            for (var i = 0; i < n; i++)
                tmp[i] = (byte)((_solid[i] ? NearSolid : 0) | ((reg[i] & InR) != 0 ? NearR : 0));
            Grow(tmp, reg);
            return reg;
        }

        private void FloodFrom(byte[] reg, int[] queue, byte flag, bool glassStops)
        {
            int head = 0, tail = 0;
            for (var z = 0; z < _nz; z++)
                for (var y = 0; y < _ny; y++)
                    for (var x = 0; x < _nx; x++)
                        if (x == 0 || y == 0 || z == 0 || x == _nx - 1 || y == _ny - 1 || z == _nz - 1)
                            Visit(Index(x, y, z));
            while (head < tail)
            {
                var i = queue[head++];
                int x = i % _nx, y = i / _nx % _ny, z = i / (_nx * _ny);
                if (x > 0) Visit(i - 1);
                if (x < _nx - 1) Visit(i + 1);
                if (y > 0) Visit(i - _nx);
                if (y < _ny - 1) Visit(i + _nx);
                if (z > 0) Visit(i - _nx * _ny);
                if (z < _nz - 1) Visit(i + _nx * _ny);
            }

            void Visit(int i)
            {
                if ((reg[i] & flag) != 0 || _solid[i] || glassStops && _glass != null && _glass[i])
                    return;
                reg[i] |= flag;
                queue[tail++] = i;
            }
        }

        /// <summary>The bits of <paramref name="src"/> grown by a voxel all round (26 neighbours: by x, then y, then z), ORed into <paramref name="dst"/>.</summary>
        private void Grow(byte[] src, byte[] dst)
        {
            var a = src;
            var b = new byte[a.Length];
            for (var axis = 0; axis < 3; axis++)
            {
                int step = axis == 0 ? 1 : axis == 1 ? _nx : _nx * _ny, size = axis == 0 ? _nx : axis == 1 ? _ny : _nz;
                Parallel.For(0, _nz, z =>
                {
                    for (var y = 0; y < _ny; y++)
                        for (var x = 0; x < _nx; x++)
                        {
                            var i = Index(x, y, z);
                            var c = axis == 0 ? x : axis == 1 ? y : z;
                            var v = a[i];
                            if (c > 0) v |= a[i - step];
                            if (c < size - 1) v |= a[i + step];
                            b[i] = v;
                        }
                });
                (a, b) = (b, a);
            }
            for (var i = 0; i < dst.Length; i++)
                dst[i] |= a[i];
        }

        /// <summary>The doors as they are now over the still parts.</summary>
        public void Doors(float[] tris, int count)
        {
            Array.Copy(_still, _solid, _still.Length);
            Lay(_solid, tris, count);
        }

        private void Lay(bool[] solid, float[] tris, int count)
        {
            var half = new Vector3(_v * 0.5f);
            for (var t = 0; t < count; t++)
            {
                var a = new Vector3(tris[t * 9], tris[t * 9 + 1], tris[t * 9 + 2]);
                var b = new Vector3(tris[t * 9 + 3], tris[t * 9 + 4], tris[t * 9 + 5]);
                var c = new Vector3(tris[t * 9 + 6], tris[t * 9 + 7], tris[t * 9 + 8]);
                var nrm = Vector3.Cross(b - a, c - a);
                var len = nrm.Length();
                if (len < 1e-10f)
                    continue;
                nrm /= len;
                var r = half.X * (MathF.Abs(nrm.X) + MathF.Abs(nrm.Y) + MathF.Abs(nrm.Z)); // (a voxel's reach across the triangle's plane)
                var lo = (Vector3.Min(a, Vector3.Min(b, c)) - _origin) / _v;
                var hi = (Vector3.Max(a, Vector3.Max(b, c)) - _origin) / _v;
                int x0 = Math.Max(0, (int)lo.X), y0 = Math.Max(0, (int)lo.Y), z0 = Math.Max(0, (int)lo.Z);
                int x1 = Math.Min(_nx - 1, (int)hi.X), y1 = Math.Min(_ny - 1, (int)hi.Y), z1 = Math.Min(_nz - 1, (int)hi.Z);
                for (var z = z0; z <= z1; z++)
                    for (var y = y0; y <= y1; y++)
                        for (var x = x0; x <= x1; x++)
                        {
                            var centre = _origin + new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) * _v;
                            if (MathF.Abs(Vector3.Dot(centre - a, nrm)) <= r)
                                solid[(z * _ny + y) * _nx + x] = true;
                        }
            }
        }

        /// <summary>Did flood <paramref name="stamp"/> reach a voxel of the box (grown by a voxel)?</summary>
        public bool ReachedAny(Vector3 lo, Vector3 hi, int stamp)
        {
            var a = (lo - _origin) / _v;
            var b = (hi - _origin) / _v;
            int x0 = Math.Max(0, (int)MathF.Floor(a.X) - 1), y0 = Math.Max(0, (int)MathF.Floor(a.Y) - 1), z0 = Math.Max(0, (int)MathF.Floor(a.Z) - 1);
            int x1 = Math.Min(_nx - 1, (int)b.X + 1), y1 = Math.Min(_ny - 1, (int)b.Y + 1), z1 = Math.Min(_nz - 1, (int)b.Z + 1);
            for (var z = z0; z <= z1; z++)
                for (var y = y0; y <= y1; y++)
                    for (var x = x0; x <= x1; x++)
                        if (_reach[(z * _ny + y) * _nx + x] == stamp)
                            return true;
            return false;
        }

        public bool Reached(int x, int y, int z, int stamp) => (uint)x < (uint)_nx && (uint)y < (uint)_ny && (uint)z < (uint)_nz && _reach[(z * _ny + y) * _nx + x] == stamp;

        /// <summary>One worker's flood scratch for <see cref="FloodAll"/>: a stamp per voxel of a lamp's region, the queue and what was marked.</summary>
        private sealed class Scratch
        {
            public int[] Mark = [];
            public byte[] Depth = []; // (the solid voxels a marked voxel was reached through, fewest first: as Flood's _depthOf)
            public int Stamp;
            public int[] Queue = ArrayPool<int>.Shared.Rent(4096);
            public readonly List<uint> List = [];
        }

        /// <summary>
        /// Each lamp's flood (<see cref="Flood"/>'s, voxel for voxel) on the pool, each in its own scratch over the voxels its flood can
        /// get to: the voxels of its coarse box it reaches into its list (z, then y, then x), and whether it reached the box
        /// <paramref name="doorLo"/>..<paramref name="doorHi"/> (as <see cref="ReachedAny"/>; none when that box is empty). The voxels aren't changed.
        /// </summary>
        public void FloodAll(List<GpuLamp> lamps, Vector3 doorLo, Vector3 doorHi)
        {
            var door = doorLo.X <= doorHi.X;
            Parallel.For(0, lamps.Count, () => new Scratch(), (t, _, sc) =>
            {
                var g = lamps[t];
                if (!g.Empty || door)
                    FloodInto(g, sc, door, doorLo, doorHi);
                return sc;
            }, sc =>
            {
                if (sc.Mark.Length > 0)
                {
                    ArrayPool<int>.Shared.Return(sc.Mark);
                    ArrayPool<byte>.Shared.Return(sc.Depth);
                }
                ArrayPool<int>.Shared.Return(sc.Queue);
            });
        }

        private void FloodInto(GpuLamp g, Scratch sc, bool door, Vector3 doorLo, Vector3 doorHi)
        {
            var lamp = g.L;
            var far = Range + _v * 1.8f;
            var a = Vector3.Abs(lamp.Half) + new Vector3(far + _v);
            var lo = (lamp.At - a - _origin) / _v;
            var hi = (lamp.At + a - _origin) / _v;
            int rx0 = Math.Clamp((int)MathF.Floor(lo.X), 0, _nx - 1), ry0 = Math.Clamp((int)MathF.Floor(lo.Y), 0, _ny - 1), rz0 = Math.Clamp((int)MathF.Floor(lo.Z), 0, _nz - 1);
            int rx1 = Math.Clamp((int)MathF.Floor(hi.X), 0, _nx - 1), ry1 = Math.Clamp((int)MathF.Floor(hi.Y), 0, _ny - 1), rz1 = Math.Clamp((int)MathF.Floor(hi.Z), 0, _nz - 1);
            int rw = rx1 - rx0 + 1, rh = ry1 - ry0 + 1, rd = rz1 - rz0 + 1;
            var size = rw * rh * rd;
            if (sc.Mark.Length < size)
            {
                if (sc.Mark.Length > 0)
                {
                    ArrayPool<int>.Shared.Return(sc.Mark);
                    ArrayPool<byte>.Shared.Return(sc.Depth);
                }
                sc.Mark = ArrayPool<int>.Shared.Rent(size); // (pooled, as LightOne's: a lamp's is 1-3 MB)
                sc.Depth = ArrayPool<byte>.Shared.Rent(size); // (read only where Mark holds the stamp: never cleared)
                Array.Clear(sc.Mark);
                sc.Stamp = 0;
            }
            var stamp = ++sc.Stamp;
            var mark = sc.Mark;
            var marked = sc.Depth;
            int head = 0, tail = 0;
            var len = lamp.Half.Length() * 2f;
            var steps = Math.Max(1, (int)MathF.Ceiling(len / (_v * 0.5f)));
            for (var s = 0; s <= steps; s++)
            {
                var p = lamp.At + lamp.Half * (2f * s / steps - 1f) + lamp.Face * 0.05f;
                var q = (p - _origin) / _v;
                Visit((int)MathF.Floor(q.X), (int)MathF.Floor(q.Y), (int)MathF.Floor(q.Z), true);
            }
            while (head < tail)
            {
                var e = sc.Queue[head++];
                int i = e & IndexMask, depth = e >>> DepthShift;
                int x = i % _nx, y = i / _nx % _ny, z = i / (_nx * _ny);
                Visit(x + 1, y, z, false, depth);
                Visit(x - 1, y, z, false, depth);
                Visit(x, y + 1, z, false, depth);
                Visit(x, y - 1, z, false, depth);
                Visit(x, y, z + 1, false, depth);
                Visit(x, y, z - 1, false, depth);
            }
            // What it reached: the voxels of the lamp's coarse box (in z, y, x order), and the door's box (grown by a voxel, as ReachedAny).
            var reached = false;
            if (door)
            {
                var da = (doorLo - _origin) / _v;
                var db = (doorHi - _origin) / _v;
                int dx0 = Math.Max(rx0, (int)MathF.Floor(da.X) - 1), dy0 = Math.Max(ry0, (int)MathF.Floor(da.Y) - 1), dz0 = Math.Max(rz0, (int)MathF.Floor(da.Z) - 1);
                int dx1 = Math.Min(rx1, (int)db.X + 1), dy1 = Math.Min(ry1, (int)db.Y + 1), dz1 = Math.Min(rz1, (int)db.Z + 1);
                for (var z = dz0; z <= dz1 && !reached; z++)
                    for (var y = dy0; y <= dy1 && !reached; y++)
                        for (var x = dx0; x <= dx1; x++)
                            if (mark[((z - rz0) * rh + y - ry0) * rw + x - rx0] == stamp)
                            {
                                reached = true;
                                break;
                            }
            }
            g.ReachedDoor = reached;
            if (g.Empty)
                return;
            int vx0 = g.X0 >> 1, vy0 = g.Y0 >> 1, vz0 = g.Z0 >> 1;
            int bx0 = Math.Max(rx0, vx0), by0 = Math.Max(ry0, vy0), bz0 = Math.Max(rz0, vz0);
            int bx1 = Math.Min(rx1, vx0 + g.NX - 1), by1 = Math.Min(ry1, vy0 + g.NY - 1), bz1 = Math.Min(rz1, vz0 + g.NZ - 1);
            var list = sc.List;
            list.Clear();
            for (var z = bz0; z <= bz1; z++)
                for (var y = by0; y <= by1; y++)
                {
                    var row = ((z - rz0) * rh + y - ry0) * rw - rx0;
                    for (var x = bx0; x <= bx1; x++)
                        if (mark[row + x] == stamp)
                            list.Add((uint)(x - vx0) | (uint)(y - vy0) << 10 | (uint)(z - vz0) << 20);
                }
            g.List = [.. list];

            void Visit(int x, int y, int z, bool seed, int depth = 0)
            {
                if ((uint)x >= (uint)_nx || (uint)y >= (uint)_ny || (uint)z >= (uint)_nz)
                    return;
                int lx = x - rx0, ly = y - ry0, lz = z - rz0;
                if ((uint)lx >= (uint)rw || (uint)ly >= (uint)rh || (uint)lz >= (uint)rd)
                    return; // (past its range: Flood's range test would refuse it too)
                var li = (lz * rh + ly) * rw + lx;
                var i = (z * _ny + y) * _nx + x;
                var solid = _solid[i] && !seed;
                if (depth > 0 && !solid)
                    return; // (as Flood: from inside a surface only into more of it)
                if (solid)
                    depth++;
                if (mark[li] == stamp)
                {
                    if (marked[li] <= depth)
                        return;
                }
                else if (!seed && !Reaches(lamp, _origin + new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) * _v, far - Range))
                    return;
                mark[li] = stamp;
                marked[li] = (byte)depth;
                if (depth > SolidDepth)
                    return; // (a surface: lit on the side it was come to from, not gone through)
                if (tail == sc.Queue.Length)
                {
                    var q = ArrayPool<int>.Shared.Rent(tail * 2);
                    Array.Copy(sc.Queue, q, tail);
                    ArrayPool<int>.Shared.Return(sc.Queue);
                    sc.Queue = q;
                }
                sc.Queue[tail++] = i | depth << DepthShift;
            }
        }

        /// <summary>Floods from <paramref name="lamp"/>'s line, marking what it reaches with <paramref name="stamp"/>; returns the stamp.</summary>
        public int Flood(Lamp lamp, int stamp)
        {
            int head = 0, tail = 0;
            var far = Range + _v * 1.8f;
            var len = lamp.Half.Length() * 2f;
            var steps = Math.Max(1, (int)MathF.Ceiling(len / (_v * 0.5f)));
            for (var s = 0; s <= steps; s++)
            {
                var p = lamp.At + lamp.Half * (2f * s / steps - 1f) + lamp.Face * 0.05f;
                var q = (p - _origin) / _v;
                Visit((int)MathF.Floor(q.X), (int)MathF.Floor(q.Y), (int)MathF.Floor(q.Z), true);
            }
            while (head < tail)
            {
                var e = _queue[head++];
                int i = e & IndexMask, depth = e >>> DepthShift;
                int x = i % _nx, y = i / _nx % _ny, z = i / (_nx * _ny);
                Visit(x + 1, y, z, false, depth);
                Visit(x - 1, y, z, false, depth);
                Visit(x, y + 1, z, false, depth);
                Visit(x, y - 1, z, false, depth);
                Visit(x, y, z + 1, false, depth);
                Visit(x, y, z - 1, false, depth);
            }
            return stamp;

            void Visit(int x, int y, int z, bool seed, int depth = 0)
            {
                if ((uint)x >= (uint)_nx || (uint)y >= (uint)_ny || (uint)z >= (uint)_nz)
                    return;
                var i = (z * _ny + y) * _nx + x;
                var solid = _solid[i] && !seed;
                if (depth > 0 && !solid)
                    return; // (from inside a surface only into more of it: never out through its far side)
                if (solid)
                    depth++;
                if (_reach[i] == stamp)
                {
                    if (_depthOf[i] <= depth)
                        return; // (reached before through as few solid voxels or fewer; a voxel come to again through fewer goes on from there,
                                // so what a flood reaches doesn't hang on the order it went in: a door's bake floods as a whole bake does)
                }
                else if (!seed && !Reaches(lamp, _origin + new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) * _v, far - Range))
                    return;
                _reach[i] = stamp;
                _depthOf[i] = (byte)depth;
                if (depth > SolidDepth)
                    return; // (a surface: lit on the side it was come to from, not gone through)
                if (tail == _queue.Length)
                    Array.Resize(ref _queue, _queue.Length * 2);
                _queue[tail++] = i | depth << DepthShift;
            }
        }
    }

    /// <summary>A bounding volume tree over triangles, for "does anything stand between these two points".</summary>
    internal sealed class Bvh
    {
        private readonly float[] _t; // (the triangles, reordered: 9 floats each)
        private readonly float[] _box; // (each node's min and max: 6 floats)
        private readonly int[] _a, _n; // (a leaf: its first triangle and count; an inner node: its right child, count 0, the left child next)
        private int _nodes;
        private readonly int _count;

        /// <summary>Its triangles, its nodes and its deepest leaf's depth (the GPU's tracer keeps a stack of 64).</summary>
        public int Count => _count;
        public int Nodes => _nodes;
        public int Depth { get; private set; }

        /// <summary>
        /// The tree as the GPU's tracer reads it (ShipLightGpu.cs): each node 8 words from <paramref name="nodeAt"/> (its box's low corner
        /// and its first triangle or right child, its high corner and its count, 0 inner), each triangle 12 from <paramref name="triAt"/> (three corners, each a vec4).
        /// </summary>
        public uint[] GpuWords()
        {
            if (_words != null)
                return _words;
            var w = new uint[Math.Max(1, _nodes * 8 + _count * 12)];
            Write(w, 0, w, _nodes * 8);
            return _words = w;
        }

        private uint[]? _words; // (kept: the still tree's goes to the GPU's tracer for every bake of its body; a quarter of the tree's size again)

        public void Write(uint[] nodes, int nodeAt, uint[] tris, int triAt)
        {
            for (var n = 0; n < _nodes; n++)
            {
                var o = nodeAt + n * 8;
                for (var k = 0; k < 3; k++)
                {
                    nodes[o + k] = BitConverter.SingleToUInt32Bits(_box[n * 6 + k]);
                    nodes[o + 4 + k] = BitConverter.SingleToUInt32Bits(_box[n * 6 + 3 + k]);
                }
                (nodes[o + 3], nodes[o + 7]) = ((uint)_a[n], (uint)_n[n]);
            }
            for (var t = 0; t < _count; t++)
                for (var v = 0; v < 3; v++)
                    for (var k = 0; k < 3; k++)
                        tris[triAt + t * 12 + v * 4 + k] = BitConverter.SingleToUInt32Bits(_t[t * 9 + v * 3 + k]);
        }

        public Bvh(float[] tris, int count)
        {
            _count = count;
            var idx = new int[count];
            var cen = new Vector3[count];
            for (var i = 0; i < count; i++)
            {
                idx[i] = i;
                cen[i] = new Vector3(tris[i * 9] + tris[i * 9 + 3] + tris[i * 9 + 6], tris[i * 9 + 1] + tris[i * 9 + 4] + tris[i * 9 + 7], tris[i * 9 + 2] + tris[i * 9 + 5] + tris[i * 9 + 8]) / 3f;
            }
            var max = Math.Max(1, count * 2);
            _box = new float[max * 6];
            _a = new int[max];
            _n = new int[max];
            Build(tris, idx, cen, 0, count, 1);
            _t = new float[count * 9];
            for (var i = 0; i < count; i++)
                Array.Copy(tris, idx[i] * 9, _t, i * 9, 9);
        }

        private int Build(float[] tris, int[] idx, Vector3[] cen, int start, int count, int depth)
        {
            var node = _nodes++;
            Depth = Math.Max(Depth, depth);
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue), clo = new(float.MaxValue), chi = new(float.MinValue);
            for (var i = start; i < start + count; i++)
            {
                var t = idx[i] * 9;
                for (var k = 0; k < 9; k += 3)
                {
                    var v = new Vector3(tris[t + k], tris[t + k + 1], tris[t + k + 2]);
                    (lo, hi) = (Vector3.Min(lo, v), Vector3.Max(hi, v));
                }
                (clo, chi) = (Vector3.Min(clo, cen[idx[i]]), Vector3.Max(chi, cen[idx[i]]));
            }
            (_box[node * 6], _box[node * 6 + 1], _box[node * 6 + 2], _box[node * 6 + 3], _box[node * 6 + 4], _box[node * 6 + 5]) = (lo.X, lo.Y, lo.Z, hi.X, hi.Y, hi.Z);
            var ext = chi - clo;
            if (count <= 4 || MathF.Max(ext.X, MathF.Max(ext.Y, ext.Z)) < 1e-5f)
            {
                (_a[node], _n[node]) = (start, count);
                return node;
            }
            // The split by the surface area heuristic over 12 bins of the centroids on each axis (a ray's work goes by a box's area).
            const int Bins = 12;
            Span<float> bmin = stackalloc float[Bins * 3], bmax = stackalloc float[Bins * 3];
            Span<int> bcount = stackalloc int[Bins];
            Span<float> rightArea = stackalloc float[Bins];
            Span<int> rightCount = stackalloc int[Bins];
            float best = float.MaxValue;
            int bestAxis = -1, bestBin = 0;
            for (var axis = 0; axis < 3; axis++)
            {
                float c0 = axis == 0 ? clo.X : axis == 1 ? clo.Y : clo.Z, span = axis == 0 ? ext.X : axis == 1 ? ext.Y : ext.Z;
                if (span < 1e-6f)
                    continue;
                bmin.Fill(float.MaxValue);
                bmax.Fill(float.MinValue);
                bcount.Clear();
                for (var i = start; i < start + count; i++)
                {
                    var c = cen[idx[i]];
                    var bi = Math.Min(Bins - 1, (int)(((axis == 0 ? c.X : axis == 1 ? c.Y : c.Z) - c0) / span * Bins));
                    bcount[bi]++;
                    var t = idx[i] * 9;
                    for (var k = 0; k < 9; k += 3)
                        for (var q = 0; q < 3; q++)
                        {
                            bmin[bi * 3 + q] = MathF.Min(bmin[bi * 3 + q], tris[t + k + q]);
                            bmax[bi * 3 + q] = MathF.Max(bmax[bi * 3 + q], tris[t + k + q]);
                        }
                }
                // (from the right: the area and count of bins b.. Bins-1)
                Vector3 rlo = new(float.MaxValue), rhi = new(float.MinValue);
                var rc = 0;
                for (var bi = Bins - 1; bi > 0; bi--)
                {
                    if (bcount[bi] > 0)
                        (rlo, rhi) = (Vector3.Min(rlo, new Vector3(bmin[bi * 3], bmin[bi * 3 + 1], bmin[bi * 3 + 2])), Vector3.Max(rhi, new Vector3(bmax[bi * 3], bmax[bi * 3 + 1], bmax[bi * 3 + 2])));
                    rc += bcount[bi];
                    (rightArea[bi], rightCount[bi]) = (rc > 0 ? Area(rlo, rhi) : 0f, rc);
                }
                Vector3 llo = new(float.MaxValue), lhi = new(float.MinValue);
                var lc = 0;
                for (var bi = 0; bi < Bins - 1; bi++)
                {
                    if (bcount[bi] > 0)
                        (llo, lhi) = (Vector3.Min(llo, new Vector3(bmin[bi * 3], bmin[bi * 3 + 1], bmin[bi * 3 + 2])), Vector3.Max(lhi, new Vector3(bmax[bi * 3], bmax[bi * 3 + 1], bmax[bi * 3 + 2])));
                    lc += bcount[bi];
                    if (lc == 0 || rightCount[bi + 1] == 0)
                        continue;
                    var cost = Area(llo, lhi) * lc + rightArea[bi + 1] * rightCount[bi + 1];
                    if (cost < best)
                        (best, bestAxis, bestBin) = (cost, axis, bi);
                }
            }
            if (bestAxis < 0 || count <= 8 && best >= Area(lo, hi) * count)
            {
                (_a[node], _n[node]) = (start, count);
                return node;
            }
            float s0 = bestAxis == 0 ? clo.X : bestAxis == 1 ? clo.Y : clo.Z, sspan = bestAxis == 0 ? ext.X : bestAxis == 1 ? ext.Y : ext.Z;
            int i0 = start, i1 = start + count - 1;
            while (i0 <= i1)
            {
                var c = cen[idx[i0]];
                if (Math.Min(Bins - 1, (int)(((bestAxis == 0 ? c.X : bestAxis == 1 ? c.Y : c.Z) - s0) / sspan * Bins)) <= bestBin)
                    i0++;
                else
                {
                    (idx[i0], idx[i1]) = (idx[i1], idx[i0]);
                    i1--;
                }
            }
            var left = i0 - start;
            if (left == 0 || left == count)
                left = count / 2; // (all on one side of the middle: split by order)
            Build(tris, idx, cen, start, left, depth + 1);
            _a[node] = Build(tris, idx, cen, start + left, count - left, depth + 1);
            _n[node] = 0;
            return node;
        }

        private static float Area(Vector3 lo, Vector3 hi)
        {
            var e = Vector3.Max(hi - lo, Vector3.Zero);
            return e.X * e.Y + e.Y * e.Z + e.Z * e.X;
        }

        [ThreadStatic] private static int[]? _stack;

        /// <summary>Does a triangle cross the segment from <paramref name="from"/> to <paramref name="to"/> (its last 2 cm left out: the lamp's own face)?</summary>
        public bool Blocked(Vector3 from, Vector3 to) => Hit(from, to) >= 0;

        /// <summary>As <see cref="Blocked(Vector3, Vector3)"/>, with the unit normal of a triangle it met (zero for a sliver).</summary>
        public bool Blocked(Vector3 from, Vector3 to, out Vector3 normal)
        {
            var t = Hit(from, to);
            normal = Vector3.Zero;
            if (t < 0)
                return false;
            var v0 = new Vector3(_t[t], _t[t + 1], _t[t + 2]);
            var n = Vector3.Cross(new Vector3(_t[t + 3], _t[t + 4], _t[t + 5]) - v0, new Vector3(_t[t + 6], _t[t + 7], _t[t + 8]) - v0);
            var l = n.Length();
            if (l > 1e-9f)
                normal = n / l;
            return true;
        }

        /// <summary>The first float of a triangle found crossing the segment (as <see cref="Blocked(Vector3, Vector3)"/>), or -1.</summary>
        private int Hit(Vector3 from, Vector3 to)
        {
            var d = to - from;
            var len = d.Length();
            if (len < 0.02f || _count == 0)
                return -1;
            var tmax = 1f - 0.02f / len;
            var inv = new Vector3(1f / (MathF.Abs(d.X) < 1e-12f ? 1e-12f : d.X), 1f / (MathF.Abs(d.Y) < 1e-12f ? 1e-12f : d.Y), 1f / (MathF.Abs(d.Z) < 1e-12f ? 1e-12f : d.Z));
            var stack = _stack ??= new int[128];
            var sp = 0;
            stack[sp++] = 0;
            while (sp > 0)
            {
                var node = stack[--sp];
                var o = node * 6;
                float tx0 = (_box[o] - from.X) * inv.X, tx1 = (_box[o + 3] - from.X) * inv.X;
                float ty0 = (_box[o + 1] - from.Y) * inv.Y, ty1 = (_box[o + 4] - from.Y) * inv.Y;
                float tz0 = (_box[o + 2] - from.Z) * inv.Z, tz1 = (_box[o + 5] - from.Z) * inv.Z;
                var tn = MathF.Max(MathF.Max(MathF.Min(tx0, tx1), MathF.Min(ty0, ty1)), MathF.Max(MathF.Min(tz0, tz1), 0f));
                var tf = MathF.Min(MathF.Min(MathF.Max(tx0, tx1), MathF.Max(ty0, ty1)), MathF.Min(MathF.Max(tz0, tz1), tmax));
                if (tn > tf)
                    continue;
                if (_n[node] == 0)
                {
                    if (sp + 2 > stack.Length)
                        Array.Resize(ref _stack, stack.Length * 2);
                    stack = _stack!;
                    stack[sp++] = _a[node];
                    stack[sp++] = node + 1;
                    continue;
                }
                for (int i = _a[node], e = _a[node] + _n[node]; i < e; i++)
                    if (Hits(i * 9, from, d, tmax))
                        return i * 9;
            }
            return -1;
        }

        private bool Hits(int t, Vector3 o, Vector3 d, float tmax)
        {
            var v0 = new Vector3(_t[t], _t[t + 1], _t[t + 2]);
            var e1 = new Vector3(_t[t + 3], _t[t + 4], _t[t + 5]) - v0;
            var e2 = new Vector3(_t[t + 6], _t[t + 7], _t[t + 8]) - v0;
            var pv = Vector3.Cross(d, e2);
            var det = Vector3.Dot(e1, pv);
            if (MathF.Abs(det) < 1e-12f)
                return false;
            var id = 1f / det;
            var tv = o - v0;
            var u = Vector3.Dot(tv, pv) * id;
            if (u < 0f || u > 1f)
                return false;
            var qv = Vector3.Cross(tv, e1);
            var v = Vector3.Dot(d, qv) * id;
            if (v < 0f || u + v > 1f)
                return false;
            var s = Vector3.Dot(e2, qv) * id;
            return s > 1e-4f && s < tmax;
        }
    }
}
