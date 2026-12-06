using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Ship design bodies (DesignParts.cs): each body's design elements merged into one mesh in its frame, drawn with the body's pose
/// (Renderer.Design.cs). The merge is made again only when the body's design parts change (a part shot off, a split): it is keyed to
/// <see cref="Construct.StructStamp"/> and, past that, to the parts it holds, so a wire or a setting doesn't remake it. A body gone (or
/// not drawn for <see cref="DesignForgetFrames"/> frames) lets its buffers go.
/// <para>
/// What moves is drawn on its own (the walkable designs plan, package F), so it moves without merging the ship again: the parts on each
/// moving segment (a lift's car, a turret) as one mesh in the body's rest frame, drawn at that segment's live pose (blended between ticks, as
/// every part on a joint is: ConstructRender.SegMatrix); and each door part and part on a door's leaf as its own mesh in its part's frame,
/// drawn at its part's place and its leaf's move (ConstructDoors.DrawPose), but only while that door moves (or a held one stands open).
/// Every other door part on the body's frame is drawn in one more merged mesh, the settled doors' (<see cref="DesignSet.DoorGpu"/>), made
/// again from the doors alone when a door starts or settles (<see cref="Construct.DoorPoseStamp"/>) or the set that moves changes, so
/// shut doors cost one draw a body, never one each, and a door moving never merges the ship again.
/// </para>
/// </summary>
public static partial class ConstructRender
{
    private sealed class DesignSet
    {
        public int Stamp = int.MinValue, Seen;
        public ulong Key;
        public Renderer.DesignGpu? Gpu; // (the parts that stand still)
        public Renderer.DesignGpu? GlassGpu; // (their glass: drawn blended after everything solid, DrawDesignGlass)
        public readonly List<DesignMover> Movers = [];
        public Renderer.DesignGpu? DoorGpu; // (the door parts on the body's frame that don't move now, merged)
        public int DoorStamp = int.MinValue;
        public ulong DoorActive = ulong.MaxValue; // (a hash of the door movers drawn on their own when DoorGpu was made)
        public bool AnyDoor;
        // (its room lamps baked: ShipLightBake.cs; the grid drawn and the one being filled, the bake running and what it keeps, the door
        // stamp it was baked at, and the bricks a door's bake wrote still to send)
        public Renderer.ShipGridGpu? Grid, Filling;
        public Task<ShipLightBake.Result?>? Baking;
        public ShipLightBake.Ship? Ship;
        public readonly ShipLightBake.Snapshot Snap = new();
        public readonly List<int> Bricks = [];
        public int BrickAt;
        public bool BrickIndex, BakeFull = true;
        public int BakeDoors = int.MinValue, BakeDue = -1;
        public ulong BakeLights; // (the room switches as last baked: DesignLightSwitches.Key)
        public Matrix4x4 World; // (its rest frame to the world as last drawn: the gun's sample of its sky, EyeSky)
        public long BakeAt, BakeNext; // (when its last whole bake started, and the next may: a battle's holes bake at most half the time, FullBakeGap)
        // Its hull dents (ConstructRenderDents.cs): each still part's vertices in Gpu (to hide a dented band there), and the dented bands
        // drawn on their own.
        public int[] PartFirst = [], PartLength = [];
        public readonly Dictionary<int, DentedBand> Dented = [];
        public int DentStamp = int.MinValue;
    }

    /// <summary>A mesh of a design body that moves on its own: a moving segment's parts (Part -1), or one door part (or leaf).</summary>
    private sealed class DesignMover
    {
        public int Seg = -1, Part = -1;
        public bool OnJoint; // (a door part on a moving segment: always drawn on its own, at the segment's live pose)
        public Renderer.DesignGpu? Gpu;
    }

    private const int DesignForgetFrames = 600;
    private static readonly Dictionary<Construct, DesignSet> _designs = new(ReferenceEqualityComparer.Instance);
    private static readonly List<Construct> _designGone = new(8);
    private static int _designFrame;

    /// <summary>Triangles of design meshes drawn last frame (the F9 window can read it).</summary>
    public static int LastDesignTris;

    /// <summary>Design meshes merged again since the start (a check can read how often a door or a lift remade the ship's mesh).</summary>
    public static int DesignMerges;

    /// <summary>Draws body <paramref name="c"/>'s design elements, if it has any, at <paramref name="body"/> (its moving parts at <paramref name="alpha"/> between ticks). Returns the draws.</summary>
    private static int DrawDesignBody(Renderer gfx, Construct c, in Matrix4x4 body, float alpha)
    {
        if (!c.HasDesign)
            return 0;
        if (!_designs.TryGetValue(c, out var set))
            _designs[c] = set = new DesignSet();
        set.Seen = _designFrame;
        set.World = body * Matrix4x4.CreateTranslation(gfx.Origin);
        if (set.Stamp != c.StructStamp)
        {
            set.Stamp = c.StructStamp;
            var key = DesignKey(c);
            if (key != set.Key || set.Gpu == null)
            {
                set.Key = key;
                MergeDesign(gfx, c, set);
                (set.BakeDue, set.BakeFull) = (_designFrame, true); // (its light baked again, all of it: a part shot off, a split)
            }
        }
        DesignLightSwitches.Step(c, Now); // (its rooms' switches: the strips' glow eased to them)
        StepDents(gfx, c, set);
        BakeLight(gfx, c, set);
        gfx.ShipGrid(set.Grid, body, ConstructLamps.FrameStrength);
        gfx.ShipGlow(DesignLightSwitches.Glows(c));
        if (!c.HeatServer)
            ReentryHeat.Step(c, c.Vel, c.Rot, Now); // (a joined client's: its skin's heat from its speed through the air, for the glow; the host's is the server tick's)
        gfx.ShipHeat(c.HeatFaces, c.HeatFlow, c.CladWear);
        var n = 0;
        if (set.Gpu is { } gpu)
        {
            gfx.QueueDesign(gpu, body); // (its depth first, with every design body's, then lit once a pixel: Renderer.FlushDesigns)
            LastDesignTris += gpu.Count / 3;
            n++;
        }
        foreach (var (_, db) in set.Dented)
            if (db.Gpu is { Count: > 0 } dg)
            {
                gfx.QueueDesign(dg, body); // (a dented band, in place of its range in the merged mesh: ConstructRenderDents.cs)
                LastDesignTris += dg.Count / 3;
            }
        if (set.GlassGpu is { Count: > 0 } glass && _designGlassCount < _designGlass.Length)
            _designGlass[_designGlassCount++] = (glass, body); // (its windows: after everything solid, DrawGlass)
        if (set.AnyDoor)
        {
            var act = DoorActiveHash(c, set);
            if (act != set.DoorActive || set.DoorStamp != c.DoorPoseStamp)
            {
                (set.DoorActive, set.DoorStamp) = (act, c.DoorPoseStamp);
                set.DoorGpu = UploadDoors(gfx, c, set);
            }
            if (set.DoorGpu is { Count: > 0 } dg)
            {
                gfx.QueueDesign(dg, body);
                LastDesignTris += dg.Count / 3;
                n++;
            }
        }
        foreach (var m in set.Movers)
        {
            if (m.Gpu is not { Count: > 0 } mg)
                continue;
            Matrix4x4 frame;
            if (m.Part >= 0)
            {
                if (m.Part >= c.PartCount || !m.OnJoint && c.MovingDoorOf(m.Part) < 0)
                    continue; // (settled: in the doors' merged mesh)
                ref var p = ref c.Parts[m.Part];
                // Its part's place, on its segment, moved by its door's leaf while the door moves (as ConstructRender.DrawPart does).
                var place = Matrix4x4.CreateFromQuaternion(Rot24.Quat(p.Rot)) * Matrix4x4.CreateTranslation(p.Pos);
                var seg = p.Seg > 0 && p.Seg <= c.JointCount ? SegMatrix(c, p.Seg, alpha) : Matrix4x4.Identity;
                if ((c.DoorMovingCount | c.DoorHeldCount) > 0 && c.MovingDoorOf(m.Part) is var door and >= 0)
                    seg = ConstructDoors.DrawPose(c, door) * seg;
                frame = place * seg * body;
            }
            else
            {
                if (m.Seg > c.JointCount)
                    continue;
                // The segment's rest frame (where its mesh was merged) to where it is now.
                c.RestPose(m.Seg, out var rq, out var rt);
                Matrix4x4.Invert(Matrix4x4.CreateFromQuaternion(rq) * Matrix4x4.CreateTranslation(rt), out var back);
                frame = back * SegMatrix(c, m.Seg, alpha) * body;
            }
            gfx.QueueDesign(mg, frame);
            LastDesignTris += mg.Count / 3;
            n++;
        }
        gfx.ShipGrid(null, body, 0f);
        gfx.ShipGlow(null);
        return n == 0 ? 0 : 1;
    }

    /// <summary>The least time between one body's whole bakes once it has one (ms): a part shot off asks for one, and a battle's holes are batched by it.</summary>
    private const long FullBakeGap = 1000;

    /// <summary>How many frames after a door settles its ship's light is baked again (a door swung to and fro bakes once).</summary>
    private const int BakeSettleFrames = 30;

    /// <summary>A whole grid is sent this much a frame (2 MB: about 20 frames for the Zero Day's), a door's bricks this many (3.6 KB each).</summary>
    private const int FillBytes = 2 << 20, BricksPerFrame = 64;

    /// <summary>
    /// The body's room light (ShipLightBake.cs): baked whole on a worker when its mesh is merged, and once a door has settled only what
    /// the door changed. A whole grid goes to the GPU a few layers a frame into new textures, drawn once full; a door's bricks a few a
    /// frame into the drawn ones, then the index. No bake starts while anything is still to send (a door's bake writes the grid in place).
    /// Until the first is in, its lamps light it live, as before.
    /// </summary>
    private static void BakeLight(Renderer gfx, Construct c, DesignSet set)
    {
        if (!ShipLightBake.On)
        {
            // (the setting off: its lamps light it live; a bake still running is let finish and dropped, and all is baked again when it comes back on)
            if (set.Baking is { IsCompleted: true })
                set.Baking = null;
            if (set.Grid is { } g0)
                gfx.FreeShipGrid(g0);
            if (set.Filling is { } f0)
                gfx.FreeShipGrid(f0);
            (set.Grid, set.Filling, set.Ship, set.BrickAt, set.BrickIndex, set.BakeFull) = (null, null, null, 0, false, true);
            set.Bricks.Clear();
            if (set.BakeDue < 0)
                set.BakeDue = _designFrame;
            return;
        }
        if (set.Baking is { IsCompleted: true } done)
        {
            set.Baking = null;
            if (done.Result is { } r)
            {
                if (r.Ship is { } ship)
                {
                    // (the next whole bake waits as long as this one took, a second at least: holed designs in a battle keep the
                    // bake threads busy half the time at most, each whole bake tracing the sky over the whole hull)
                    var bakedAt = Environment.TickCount64;
                    set.BakeNext = bakedAt + Math.Max(FullBakeGap, bakedAt - set.BakeAt);
                    set.Ship = ship;
                    if (set.Filling is { } f)
                        gfx.FreeShipGrid(f);
                    set.Filling = gfx.BeginShipGrid(ship.Grid);
                    if (set.Filling == null && set.Grid is { } stale)
                    {
                        gfx.FreeShipGrid(stale); // (none can be drawn here: the old grid's textures don't fit the new ship's bricks)
                        set.Grid = null;
                    }
                    (set.BrickAt, set.BrickIndex) = (0, false);
                    set.Bricks.Clear();
                }
                else if (r.NeedFull)
                    (set.BakeDue, set.BakeFull) = (_designFrame, true);
                else
                {
                    set.Bricks.AddRange(r.Slots);
                    set.BrickIndex |= r.Index;
                }
            }
        }
        if (set.Filling is { } fill)
        {
            if (set.Ship != null && gfx.FillShipGrid(fill, set.Ship.Grid, FillBytes))
            {
                if (set.Grid is { } old)
                    gfx.FreeShipGrid(old);
                (set.Grid, set.Filling) = (fill, null);
            }
        }
        else if (set.Bricks.Count > 0 || set.BrickIndex)
        {
            if (set.Grid is { } g && set.Ship != null)
                gfx.UploadShipBricks(g, set.Ship.Grid, set.Bricks, ref set.BrickAt, BricksPerFrame);
            else
                set.BrickAt = set.Bricks.Count;
            if (set.BrickAt >= set.Bricks.Count)
            {
                if (set.BrickIndex && set.Grid is { } gi && set.Ship != null)
                    gfx.UploadShipIndex(gi, set.Ship.Grid);
                (set.BrickAt, set.BrickIndex) = (0, false);
                set.Bricks.Clear();
            }
        }
        if (set.AnyDoor && c.DoorMovingCount == 0 && set.BakeDoors != c.DoorPoseStamp && set.BakeDue < 0 && set.Ship != null)
            set.BakeDue = _designFrame + BakeSettleFrames;
        var lights = DesignLightSwitches.Key(c);
        if (lights != set.BakeLights && set.BakeDue < 0 && set.Ship != null)
            set.BakeDue = _designFrame + 2; // (a room switched: its lamps out of the bake or back in)
        if (set.BakeDue < 0 || _designFrame < set.BakeDue || set.Baking != null || set.Filling != null || set.Bricks.Count > 0 || set.BrickIndex)
            return;
        var full = set.BakeFull || set.Ship == null;
        var now = Environment.TickCount64;
        if (full && set.Ship != null && now < set.BakeNext)
            return; // (a battle's holes: the next whole bake waits for the gap, and takes every hole since)
        if (full)
            set.BakeAt = now;
        (set.BakeDue, set.BakeDoors, set.BakeFull, set.BakeLights) = (-1, c.DoorPoseStamp, false, lights);
        if (ShipLightBake.Take(c, set.Snap, full))
            set.Baking = ShipLightBake.Start(set.Snap, full ? null : set.Ship);
    }

    /// <summary>
    /// The sky at world point <paramref name="eye"/> as a drawn design's bake holds it (ShipLightBake.Sky.cs): the first-person gun is
    /// drawn in camera space and lit by one sample at the eye (LightGrid.BeginViewModel), so aboard a design it takes the sky as the
    /// walls round it do, not the dark interiors' maps. <paramref name="amb"/>: the share eased (0..1, before the floor); <paramref name="sun"/>:
    /// 1 when a ray towards the sun leaves the design's still parts, else 0. False: the eye is in no baked design's grid.
    /// </summary>
    public static bool EyeSky(Vector3 eye, Vector3 sunDir, out float amb, out float sun, out Vector3 lamp, out Vector3 lampDir)
    {
        (amb, sun, lamp, lampDir) = (1f, 1f, Vector3.Zero, Vector3.Zero);
        // Designs nest (a Shuttle in the Zero Day's bay, two berthed together): the smallest grid holding the eye is the one you are in.
        DesignSet best = null;
        var bestVol = float.MaxValue;
        var bestP = Vector3.Zero;
        foreach (var set in _designs.Values)
        {
            if (set.Grid == null || set.Ship is not { } s || set.Seen != _designFrame || !Matrix4x4.Invert(set.World, out var inv))
                continue;
            var q = Vector3.Transform(eye, inv);
            if (!ShipLightBake.SampleSky(s, q, out _))
                continue;
            var g = s.Grid;
            var vol = (float)g.NX * g.NY * g.NZ * g.Cell * g.Cell * g.Cell;
            if (vol < bestVol)
                (best, bestVol, bestP) = (set, vol, q);
        }
        if (best == null)
            return false;
        var ship = best.Ship;
        var p = bestP;
        ShipLightBake.SampleSky(ship, p, out amb);
        // The baked lamps at the eye (they are no live lamps, so ConstructLamps.EyeLight holds none of them): as Lighting.Glsl's
        // ShipRead scales them, the frame's strength; their way back to the world's frame.
        if (ShipLightBake.SampleLight(ship, p, out lamp, out var bd))
        {
            lamp *= ConstructLamps.FrameStrength;
            lampDir = Vector3.TransformNormal(bd, best.World) * (lamp.X + lamp.Y + lamp.Z);
        }
        Matrix4x4.Invert(best.World, out var wi);
        if (amb <= 0f)
            sun = 0f;
        else
        {
            var d = Vector3.TransformNormal(sunDir, wi);
            var gr = ship.Grid;
            sun = d.LengthSquared() < 1e-8f || ship.SkyBlocked(p, Vector3.Normalize(d) * ((gr.NX + gr.NY + gr.NZ) * gr.Cell)) ? 0f : 1f;
        }
        return true;
        return false;
    }

    /// <summary>Is any design body's light grid still going to the GPU (a window shot's "wait bake" waits for it)?</summary>
    public static bool ShipLightSending()
    {
        foreach (var set in _designs.Values)
            if (set.Filling != null || set.Bricks.Count > 0 || set.BrickIndex)
                return true;
        return false;
    }

    /// <summary>Is body <paramref name="c"/>'s room light baked (its lamps then light its design mesh from the grid alone: ConstructLamps)?</summary>
    public static bool ShipLightBaked(Construct c) => _designs.TryGetValue(c, out var set) && set.Grid != null;

    // The design bodies' glass this frame (their still parts' windows), drawn by DrawGlass once everything solid is down.
    private static readonly (Renderer.DesignGpu Gpu, Matrix4x4 Body)[] _designGlass = new (Renderer.DesignGpu, Matrix4x4)[64];
    private static int _designGlassCount;

    /// <summary>
    /// The design bodies' windows (Karl, 2026-11-27: they were drawn solid, a pale panel inside and out): blended over what is behind them,
    /// with depth writes off, as DrawGlass leaves the state. Each body's glass is one mesh; the bodies go farthest first.
    /// </summary>
    private static void DrawDesignGlass(Renderer gfx, Vector3 eye)
    {
        var n = _designGlassCount;
        _designGlassCount = 0;
        if (n == 0)
            return;
        if (n > 1)
            Array.Sort(_designGlass, 0, n, DesignGlassFar.Eye(eye));
        for (var k = 0; k < n; k++)
        {
            gfx.DrawDesign(_designGlass[k].Gpu, _designGlass[k].Body);
            _designGlass[k] = default;
        }
    }

    private sealed class DesignGlassFar : IComparer<(Renderer.DesignGpu Gpu, Matrix4x4 Body)>
    {
        private static readonly DesignGlassFar One = new();
        private Vector3 _eye;

        public static DesignGlassFar Eye(Vector3 eye)
        {
            One._eye = eye;
            return One;
        }

        public int Compare((Renderer.DesignGpu Gpu, Matrix4x4 Body) a, (Renderer.DesignGpu Gpu, Matrix4x4 Body) b) =>
            Vector3.DistanceSquared(b.Body.Translation, _eye).CompareTo(Vector3.DistanceSquared(a.Body.Translation, _eye));
    }

    /// <summary>Once a frame: buffers of bodies gone or long unseen go.</summary>
    private static void DesignFrame(Renderer gfx, ConstructWorld world)
    {
        _designFrame++;
        _designGlassCount = 0;
        LastDesignTris = 0;
        _dentStarts = 0;
        if (_designs.Count == 0 || (_designFrame & 63) != 0)
            return;
        foreach (var (c, set) in _designs)
            if (_designFrame - set.Seen > DesignForgetFrames || c.PartCount == 0 || !world.Bodies.Contains(c))
                _designGone.Add(c);
        foreach (var c in _designGone)
        {
            var set = _designs[c];
            if (set.Gpu is { } g)
                gfx.FreeDesign(g);
            if (set.GlassGpu is { } gg)
                gfx.FreeDesign(gg);
            if (set.Grid is { } sg)
                gfx.FreeShipGrid(sg);
            if (set.Filling is { } sf)
                gfx.FreeShipGrid(sf);
            FreeMovers(gfx, set);
            FreeDents(gfx, set);
            _designs.Remove(c);
        }
        _designGone.Clear();
    }

    private static void FreeMovers(Renderer gfx, DesignSet set)
    {
        foreach (var m in set.Movers)
            if (m.Gpu is { } g)
                gfx.FreeDesign(g);
        set.Movers.Clear();
        if (set.DoorGpu is { } dg)
            gfx.FreeDesign(dg);
        set.DoorGpu = null;
        set.AnyDoor = false;
        set.DoorActive = ulong.MaxValue;
    }

    /// <summary>Which door movers are drawn on their own now (moving, or a held one open): a hash of their parts. One compare a mover while none moves.</summary>
    private static ulong DoorActiveHash(Construct c, DesignSet set)
    {
        var h = 14695981039346656037ul;
        foreach (var m in set.Movers)
            if (m.Part >= 0 && !m.OnJoint && m.Part < c.PartCount && c.MovingDoorOf(m.Part) >= 0)
                h = (h ^ (uint)m.Part) * 1099511628211ul;
        return h;
    }

    /// <summary>The door parts on the body's frame that don't move now, at their settled places, as one mesh in its rest frame (reusing <see cref="DesignSet.DoorGpu"/>).</summary>
    private static Renderer.DesignGpu? UploadDoors(Renderer gfx, Construct c, DesignSet set)
    {
        var n = 0;
        foreach (var m in set.Movers)
            if (Settled(c, m) && DesignParts.LookOf(c.Parts[m.Part].D) is { } l)
                n += l.Vertices;
        var pos = new float[n * 3];
        var nor = new float[n * 3];
        var col = new uint[n];
        var at = 0;
        foreach (var m in set.Movers)
            if (Settled(c, m) && DesignParts.LookOf(c.Parts[m.Part].D) is { } l)
                at = AddLook(c, m.Part, l, pos, nor, col, at, n);
        return gfx.UploadDesign(set.DoorGpu, pos, nor, col, n);

        static bool Settled(Construct c, DesignMover m) => m.Part >= 0 && !m.OnJoint && m.Part < c.PartCount && c.MovingDoorOf(m.Part) < 0;
    }

    private static ulong DesignKey(Construct c)
    {
        var h = 14695981039346656037ul;
        for (var i = 0; i < c.PartCount; i++)
        {
            ref var p = ref c.Parts[i];
            if (!p.D.IsNamedRuntime || !DesignParts.IsName(p.D.Name))
                continue;
            h = (h ^ p.Def) * 1099511628211ul;
            h = (h ^ (uint)p.Pos.GetHashCode()) * 1099511628211ul;
            h = (h ^ p.Rot ^ (ulong)p.Seg << 8) * 1099511628211ul;
        }
        return h;
    }

    /// <summary>
    /// Where a design part is drawn: -1 with the parts that stand still (the body, a freeform weld's segment, a fixed joint), its own mesh
    /// (-2: a door part or a part on a door's leaf), else the moving segment it rides (its parts merged together).
    /// </summary>
    private static int DesignGroup(Construct c, int i)
    {
        ref var p = ref c.Parts[i];
        if (p.D.Door != null || c.EnsureDoors() && c.DoorOfListed(i) >= 0)
            return -2;
        var seg = c.MoveSeg(p.Seg);
        return seg == 0 ? -1 : seg;
    }

    /// <summary>The body's design elements' looks: the still ones into one mesh in its rest frame, the moving ones apart (<see cref="DesignMover"/>), to the GPU.</summary>
    private static void MergeDesign(Renderer gfx, Construct c, DesignSet set)
    {
        DesignMerges++;
        FreeMovers(gfx, set);
        int n = 0, ng = 0;
        for (var i = 0; i < c.PartCount; i++)
            if (DesignParts.LookOf(c.Parts[i].D) is { Vertices: > 0 } l)
            {
                var g = DesignGroup(c, i);
                if (g == -1)
                {
                    n += l.Vertices - l.GlassVertices;
                    ng += l.GlassVertices;
                }
                else if (g == -2)
                {
                    set.Movers.Add(new DesignMover { Part = i, OnJoint = c.MoveSeg(c.Parts[i].Seg) != 0, Gpu = gfx.UploadDesign(null, l.Pos, l.Normal, l.Colour, l.Vertices) }); // (in its part's frame already)
                    set.AnyDoor = true;
                }
                else if (!set.Movers.Exists(m => m.Seg == g))
                    set.Movers.Add(new DesignMover { Seg = g });
            }
        FreeDents(gfx, set);
        if (set.PartFirst.Length < c.PartCount)
            (set.PartFirst, set.PartLength) = (new int[c.PartCount], new int[c.PartCount]);
        Array.Clear(set.PartLength);
        set.Gpu = Upload(gfx, c, set.Gpu, -1, n, Glass.Solid, set);
        set.GlassGpu = ng > 0 || set.GlassGpu != null ? Upload(gfx, c, set.GlassGpu, -1, ng, Glass.Only) : null; // (its windows, drawn blended)
        foreach (var m in set.Movers)
            if (m.Part < 0)
            {
                var k = 0;
                for (var i = 0; i < c.PartCount; i++)
                    if (DesignParts.LookOf(c.Parts[i].D) is { } l && DesignGroup(c, i) == m.Seg)
                        k += l.Vertices;
                m.Gpu = Upload(gfx, c, null, m.Seg, k);
            }
    }

    /// <summary>The alpha (of 255) a hull band's opaque vertex is sent with: the design shader draws it opaque and lets it glow with reentry heat (Renderer.Design.cs, ReentryHeat.cs). Only on the GPU: a look's own colours never hold it.</summary>
    public const uint SkinAlpha = 191;

    /// <summary>A cladding plate's vertex is sent with alpha CladAlpha + its side (in the body's frame) x 15 + its step (DesignParts.CladTag): drawn as skin, hidden once its side's wear passes its step (Renderer.Design.cs Stripped).</summary>
    public const uint CladAlpha = 100;

    /// <summary>Which of a look's vertices a mesh takes: all (a moving part's glass is drawn with it, solid), the solid ones, or the glass.</summary>
    private enum Glass : byte { All, Solid, Only }

    /// <summary>The looks of the parts in group <paramref name="group"/> (<see cref="DesignGroup"/>) as one mesh in the body's rest frame.</summary>
    private static Renderer.DesignGpu? Upload(Renderer gfx, Construct c, Renderer.DesignGpu? into, int group, int n, Glass which = Glass.All, DesignSet? ranges = null)
    {
        var pos = new float[n * 3];
        var nor = new float[n * 3];
        var col = new uint[n];
        var at = 0;
        for (var i = 0; i < c.PartCount && at < n; i++)
        {
            if (DesignParts.LookOf(c.Parts[i].D) is not { } l || DesignGroup(c, i) != group)
                continue;
            var first = at;
            at = AddLook(c, i, l, pos, nor, col, at, n, which);
            if (ranges != null)
                (ranges.PartFirst[i], ranges.PartLength[i]) = (first, at - first); // (where its vertices are: a dented band is hidden there)
        }
        return gfx.UploadDesign(into, pos, nor, col, n);
    }

    /// <summary>Part <paramref name="i"/>'s look at its place in the body's rest frame, from vertex <paramref name="at"/> on (at most <paramref name="n"/>): the next free one.</summary>
    private static int AddLook(Construct c, int i, DesignParts.Look l, float[] pos, float[] nor, uint[] col, int at, int n, Glass which = Glass.All)
    {
        if (which == Glass.Only && l.GlassVertices == 0)
            return at; // (no glass in it: none of it goes in the glass mesh. Without this a hull band's whole skin filled the glass
                       // mesh's room first and the windows after it were cut short or left out: Karl's Grafter, 2026-12-02)
        ref var p = ref c.Parts[i];
        var skin = which != Glass.Only && DesignParts.IsBand(p.D); // (the hull's skin and cladding: the reentry glow's, SkinAlpha)
        c.RestPose(p.Seg, out var sq, out var st);
        var q = sq * Rot24.Quat(p.Rot);
        var t = st + Vector3.Transform(p.Pos, sq);
        var clad = skin ? l.Clad : null;
        Span<byte> side = stackalloc byte[6]; // (each side of the part's frame as a side of the body's)
        if (clad != null)
            for (var k = 0; k < 6; k++)
                side[k] = (byte)DesignParts.FaceOf(Vector3.Transform(DesignParts.FaceNormal(k), q));
        for (var v = 0; v < l.Vertices && at < n; v++)
        {
            if (which != Glass.All && l.GlassVertices > 0 && DesignParts.IsGlass(l.Colour[v]) != (which == Glass.Only))
                continue;
            var w = t + Vector3.Transform(new Vector3(l.Pos[v * 3], l.Pos[v * 3 + 1], l.Pos[v * 3 + 2]), q);
            var m = Vector3.Transform(new Vector3(l.Normal[v * 3], l.Normal[v * 3 + 1], l.Normal[v * 3 + 2]), q);
            (pos[at * 3], pos[at * 3 + 1], pos[at * 3 + 2]) = (w.X, w.Y, w.Z);
            (nor[at * 3], nor[at * 3 + 1], nor[at * 3 + 2]) = (m.X, m.Y, m.Z);
            col[at] = which == Glass.All && !DesignParts.IsAnim(l.Colour[v]) ? l.Colour[v] | 0xff000000u : l.Colour[v]; // (glass drawn with the solid parts is solid; a moving vertex keeps its kind)
            if (skin && col[at] >> 24 == 0xff)
            {
                var tag = clad != null ? clad[v] : 0;
                col[at] = (col[at] & 0xffffffu) | (tag == 0 ? SkinAlpha : CladAlpha + side[(tag - 1) % 6] * 15u + (uint)((tag - 1) / 6)) << 24;
            }
            at++;
        }
        return at;
    }

    /// <summary>
    /// Does part <paramref name="i"/> of a design body draw nothing of its own part by part: a design element (drawn in the body's design mesh)
    /// whose boxes are all hidden, with no fire on it and nothing stored in it? Kept on its def, since a design's element defs never change.
    /// </summary>
    private static bool NoLook(Construct c, int i)
    {
        ref var p = ref c.Parts[i];
        if (p.Burn > 0 || p.Store != 0)
            return false;
        var d = p.D;
        if (d.NoLookCache == 0)
        {
            var none = DesignParts.IsDesign(d) && d.Role != PartRole.Joint && !d.HasDial && !d.HasRig && d.Logic == CLogic.None;
            for (var b = 0; none && b < d.Boxes.Length; b++)
                none = d.Boxes[b].Hidden;
            d.NoLookCache = none ? (sbyte)1 : (sbyte)-1;
        }
        return d.NoLookCache > 0;
    }
}

public sealed partial class ConstructPartDef
{
    /// <summary>ConstructRender.NoLook's answer for this def: 0 not yet asked, 1 draws nothing part by part, -1 draws.</summary>
    internal sbyte NoLookCache;
}
