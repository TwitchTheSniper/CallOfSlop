using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;

namespace CallOfSlop;

/// <summary>
/// The collision world of one map: every static collider (map boxes, prop collider boxes, extra oriented boxes and triangle
/// meshes) in one <see cref="Bvh"/>, the terrain heightfield (through <see cref="ITerrainCollision"/>) and the map's movers
/// (posed per tick through <see cref="MoverPhysics"/>). Implements <see cref="IWorldQuery"/>.
///
/// <para><b>Same answers as before.</b> Ray casts visit boxes, then the terrain, then movers, with the same box test and the
/// same rules (<see cref="Box.Raycast"/>, the terrain only when nothing was hit at distance 0) as the old scans, so
/// distances match them bit for bit; the classic movement walks <see cref="CollectBoxes(float, float, float, float)"/> in map
/// order. The "Collision parity" self-test compares everything against the old code on every map.</para>
///
/// <para><b>Deterministic.</b> The BVH build is a pure function of the input; queries pick the closest hit and break ties by
/// the lowest index; gathered shape lists come out sorted.</para>
///
/// <para><b>Dynamic parts.</b> A broken prop's boxes are switched off (<see cref="UpdateBox"/>); restored props switch back on
/// (<see cref="RefreshBoxes"/>). Movers are posed at the query's tick (<see cref="QueryFilter.Tick"/>).</para>
/// </summary>
public sealed class PhysicsWorld : IWorldQuery
{
    private readonly Map? _map;
    private readonly Box[] _boxes;
    private readonly Vector3[] _bmin, _bmax; // each box's corners (Box.Min / Box.Max), computed once
    private readonly bool[] _isProp;
    private readonly bool[] _isClip; // Zombies window openings (QueryLayers.Clip)
    private readonly bool[] _isDoor; // building doors (QueryLayers.Doors)
    private readonly bool[] _enabled;
    private readonly int _boxCount;
    private readonly List<Obb> _obbs = new();
    private readonly List<IMeshCollider> _meshes = new();
    private readonly Box[] _sweeps;
    private readonly Obb[] _barrier; // the map boundary's invisible barrier (items after the meshes in the BVH)
    private Bvh _tree = null!;
    private bool _dirty = true;
    private int[] _collect = new int[64];
    private readonly List<ContactShape> _gather = new();
    private readonly List<int> _sortScratch = new(1024);

    public ITerrainCollision? Terrain { get; }

    /// <summary>The map's planetoid ground (Source/Planets/Planetoid.cs), or null. Its triangles answer as <see cref="ShapeKind.Terrain"/>.</summary>
    public Planetoid? Planet { get; }

    /// <summary>Playable half extents (the arena clamp).</summary>
    public float HalfX { get; }

    public float HalfZ { get; }

    /// <summary>Gravity for bodies in this world (the swept mover reads "up" from it).</summary>
    public IGravityField Gravity { get; set; } = UniformGravity.Down;

    /// <summary>How long the last BVH build took (ms).</summary>
    public double BuildMs { get; private set; }

    /// <summary>The map this world was built from (null for a hand-built test world).</summary>
    public Map? Map => _map;

    /// <summary>The map's boxes, in map order (indices from <see cref="CollectBoxes(float, float, float, float)"/> point here).</summary>
    public ReadOnlySpan<Box> Boxes => _boxes;

    public int BoxCount => _boxCount;
    public int ObbCount => _obbs.Count;
    public int MeshCount => _meshes.Count;

    /// <summary>Pieces of the map boundary's invisible barrier (<see cref="ShapeKind.Boundary"/> ids).</summary>
    public int BarrierCount => _barrier.Length;

    /// <summary>Static items in the BVH (boxes, oriented boxes, meshes, boundary barrier pieces).</summary>
    public int StaticCount => _boxCount + _obbs.Count + _meshes.Count + _barrier.Length;

    /// <summary>Index of the first barrier piece in the BVH's item space.</summary>
    private int BarrierStart => _boxCount + _obbs.Count + _meshes.Count;

    public Obb GetBarrier(int index) => _barrier[index];

    public Bvh Tree
    {
        get
        {
            EnsureTree();
            return _tree;
        }
    }

    public bool HasMovers => _map is { } m && m.Movers.Count > 0;

    /// <summary>
    /// This world answers for the map's generated trees too (ResourceTrunks.cs). Only the game's live world does: a copy made
    /// for building foliage or a nav graph, like every map without a Sandbox section, has none.
    /// </summary>
    public bool WithTrees { get; set; }

    /// <summary>The field whose trunks are solid here, or null.</summary>
    public ResourceField? Forest => WithTrees ? _map!.Resources : null;

    public PhysicsWorld(Map map)
        : this(map.Solid, map.TerrainCollision, map.HalfX, map.HalfZ, map)
    {
        // Planet maps (MapPlanet.cs): their gravity field and solid meshes. Ordinary maps have neither.
        Gravity = GravityFrames.FieldOf(map);
        foreach (var mesh in map.SolidColliders)
            AddMesh(mesh, closed: true);
    }

    /// <summary>
    /// A world of <paramref name="map"/> as at the start of a match (<see cref="Map.AsBuiltSolid"/>: nothing broken, doors as
    /// they start), for the nav graph build. Never updated afterwards, so it stays that way whatever happens in the match.
    /// </summary>
    public static PhysicsWorld AsBuilt(Map map)
    {
        var w = new PhysicsWorld(map.AsBuiltSolid(), map.TerrainCollision, map.HalfX, map.HalfZ, map) { Gravity = GravityFrames.FieldOf(map) };
        foreach (var mesh in map.SolidColliders)
            w.AddMesh(mesh, closed: true);
        return w;
    }

    /// <summary>A world from a list of boxes (self-tests: shuffled copies, hand-built scenes). No movers, no props.</summary>
    public PhysicsWorld(IReadOnlyList<Box> boxes, ITerrainCollision? terrain, float halfX, float halfZ)
        : this(boxes, terrain, halfX, halfZ, null)
    {
    }

    private PhysicsWorld(IReadOnlyList<Box> boxes, ITerrainCollision? terrain, float halfX, float halfZ, Map? map)
    {
        _map = map;
        _boxCount = boxes.Count;
        _boxes = new Box[_boxCount];
        _bmin = new Vector3[_boxCount];
        _bmax = new Vector3[_boxCount];
        _isProp = new bool[_boxCount];
        _isClip = new bool[_boxCount];
        _isDoor = new bool[_boxCount];
        _enabled = new bool[_boxCount];
        for (var i = 0; i < _boxCount; i++)
        {
            _boxes[i] = boxes[i];
            _bmin[i] = boxes[i].Min;
            _bmax[i] = boxes[i].Max;
            _isProp[i] = map != null && map.IsPropCollider(i);
            _isClip[i] = map != null && map.IsClipBox(i);
            _isDoor[i] = map != null && map.IsBuildingDoorBox(i);
            _enabled[i] = !Parked(boxes[i]);
        }
        Terrain = terrain;
        Planet = map?.Planetoid;
        HalfX = halfX;
        HalfZ = halfZ;
        _sweeps = map != null ? MoverPhysics.SweepPillars(map) : [];
        _barrier = map != null ? map.BoundaryBarriers.ToArray() : [];
        EnsureTree();
    }

    /// <summary>Is this a snapshot of <paramref name="map"/> as it is now? (Same guard the collision grid used.)</summary>
    public bool IsFor(Map map) => ReferenceEquals(map, _map) && map.Solid.Count == _boxCount && ReferenceEquals(map.TerrainCollision, Terrain);

    /// <summary>
    /// Is <paramref name="p"/> more than <paramref name="depth"/> metres under the world, so whatever is there has fallen out?
    /// Below Y = -depth on an ordinary map; on a planetoid, that far under its lowest ground (its far side sits kilometres
    /// below Y 0: docs/planets/PLANETS.md). A hollow planetoid has no under: its cavity's walls hold things up.
    /// </summary>
    public bool Underworld(Vector3 p, float depth) =>
        Planet is { } pl ? !pl.Hollow && Vector3.Distance(p, pl.Center) - (float)pl.Radius < pl.LowestNow - depth : p.Y < -depth;

    /// <summary>A broken prop's collider box is parked far under the world: such boxes are switched off.</summary>
    private static bool Parked(in Box b) => b.Center.Y < -500f;

    private void EnsureTree()
    {
        if (!_dirty)
            return;
        var sw = Stopwatch.StartNew();
        var n = StaticCount;
        if (_refitMin.Length < n)
        {
            _refitMin = new Vector3[n];
            _refitMax = new Vector3[n];
        }
        var mins = _refitMin.AsSpan(0, n);
        var maxs = _refitMax.AsSpan(0, n);
        for (var i = 0; i < n; i++)
            ItemBounds(i, out mins[i], out maxs[i]);
        _tree = new Bvh(mins, maxs); // (copies them: the same arrays are Refit's scratch later, so the first door that shuts in a match allocates nothing)
        _dirty = false;
        BuildMs = sw.Elapsed.TotalMilliseconds;
    }

    private void ItemBounds(int item, out Vector3 min, out Vector3 max)
    {
        if (item < _boxCount)
        {
            min = _bmin[item];
            max = _bmax[item];
        }
        else if (item < _boxCount + _obbs.Count)
            _obbs[item - _boxCount].Bounds(out min, out max);
        else if (item < BarrierStart)
        {
            var m = _meshes[item - _boxCount - _obbs.Count];
            min = m.Min;
            max = m.Max;
        }
        else
            _barrier[item - BarrierStart].Bounds(out min, out max);
    }

    // ---- Changes ----------------------------------------------------------------------------------------------

    /// <summary>Box <paramref name="index"/> changed (a prop broke: its box is parked under the world and switched off).</summary>
    public void UpdateBox(int index, Box box)
    {
        _boxes[index] = box;
        _bmin[index] = box.Min;
        _bmax[index] = box.Max;
        var on = !Parked(box);
        _enabled[index] = on;
        if (on)
            Refit(); // a box that really moved: node bounds follow it
    }

    /// <summary>Reads every box from the map again (broken props restored) and switches them back on.</summary>
    public void RefreshBoxes()
    {
        if (_map == null)
            return;
        for (var i = 0; i < _boxCount && i < _map.Solid.Count; i++)
        {
            _boxes[i] = _map.Solid[i];
            _bmin[i] = _boxes[i].Min;
            _bmax[i] = _boxes[i].Max;
            _enabled[i] = !Parked(_boxes[i]);
        }
        Refit();
    }

    private void Refit()
    {
        if (_dirty)
            return; // rebuilt on next use anyway
        var n = StaticCount;
        if (_refitMin.Length < n)
        {
            _refitMin = new Vector3[n];
            _refitMax = new Vector3[n];
        }
        for (var i = 0; i < n; i++)
            ItemBounds(i, out _refitMin[i], out _refitMax[i]);
        _tree.Refit(_refitMin.AsSpan(0, n), _refitMax.AsSpan(0, n));
    }

    private Vector3[] _refitMin = [], _refitMax = []; // Refit's scratch (a door shutting refits the tree: no garbage each time)

    /// <summary>Adds a static oriented box (ramps, turned props). Returns its index (<see cref="ShapeKind.Obb"/> ids).</summary>
    public int AddObb(in Obb box)
    {
        _obbs.Add(box);
        _dirty = true;
        return _obbs.Count - 1;
    }

    /// <summary>Adds a static triangle mesh (from the mesh pipeline). Returns its index (<see cref="ShapeKind.Mesh"/> ids).</summary>
    public int AddMesh(IMeshCollider mesh) => AddMesh(mesh, false);

    /// <summary>
    /// Adds a static triangle mesh; <paramref name="closed"/>: it's a closed solid wound outwards (a map's solid meshes, a
    /// planet), so movement and ragdolls collide with the front faces only and anything that gets behind one is pushed out
    /// of the front, never further in.
    /// </summary>
    public int AddMesh(IMeshCollider mesh, bool closed)
    {
        _meshes.Add(mesh);
        _meshClosed.Add(closed);
        _dirty = true;
        return _meshes.Count - 1;
    }

    private readonly List<bool> _meshClosed = new();

    public bool IsProp(int box) => _isProp[box];

    public bool IsEnabled(int box) => _enabled[box];

    public Obb GetObb(int index) => _obbs[index];

    public IMeshCollider GetMesh(int index) => _meshes[index];

    private static bool Ignored(ShapeId[]? ignore, ShapeKind kind, int index)
    {
        if (ignore == null)
            return false;
        foreach (var id in ignore)
            if (id.Kind == kind && id.Index == index)
                return true;
        return false;
    }

    private bool BoxWanted(int i, QueryLayers layers, ShapeId[]? ignore)
    {
        if (!_enabled[i])
            return false;
        var prop = _isProp[i];
        if ((layers & (_isClip[i] ? QueryLayers.Clip : _isDoor[i] ? QueryLayers.Doors : prop ? QueryLayers.Props : QueryLayers.Boxes)) == 0)
            return false; // a Zombies window opening is on its own layer (bullets pass, bodies don't)
        return ignore == null || !Ignored(ignore, prop ? ShapeKind.Prop : ShapeKind.Box, i);
    }

    // ---- Rays -------------------------------------------------------------------------------------------------

    private struct RayVisitor : IBvhRayVisitor
    {
        public PhysicsWorld W;
        public Vector3 O, D;
        public QueryLayers Layers;
        public ShapeId[]? Ignore;
        public int Item, Sub;

        public float Visit(int item, float best)
        {
            var w = W;
            float? hit;
            var sub = 0;
            if (item < w._boxCount)
            {
                if (!w.BoxWanted(item, Layers, Ignore))
                    return best;
                hit = Geometry.RayAabb(w._bmin[item], w._bmax[item], O, D, best); // = Box.Raycast, bit for bit
            }
            else if (item < w._boxCount + w._obbs.Count)
            {
                var k = item - w._boxCount;
                if ((Layers & QueryLayers.Obbs) == 0 || Ignored(Ignore, ShapeKind.Obb, k))
                    return best;
                hit = Geometry.RayObb(w._obbs[k], O, D, best);
            }
            else if (item >= w.BarrierStart)
            {
                var k = item - w.BarrierStart;
                if ((Layers & QueryLayers.Boundary) == 0 || Ignored(Ignore, ShapeKind.Boundary, k))
                    return best;
                hit = Geometry.RayObb(w._barrier[k], O, D, best);
            }
            else
            {
                var k = item - w._boxCount - w._obbs.Count;
                if ((Layers & QueryLayers.Meshes) == 0 || Ignored(Ignore, ShapeKind.Mesh, k))
                    return best;
                var mesh = w._meshes[k];
                var tv = new TriangleRayVisitor { Mesh = mesh, O = O, D = D, Tri = -1 };
                var t = mesh.Tree.Raycast(O, D, best, ref tv);
                hit = tv.Tri >= 0 ? t : null;
                sub = tv.Tri;
            }
            if (hit is { } v && (v < best || (v == best && Item >= 0 && item < Item)))
            {
                Item = item;
                Sub = sub;
                return v;
            }
            return best;
        }
    }

    private struct TriangleRayVisitor : IBvhRayVisitor
    {
        public IMeshCollider Mesh;
        public Vector3 O, D;
        public int Tri;

        public float Visit(int item, float best)
        {
            Mesh.Triangle(item, out var a, out var b, out var c);
            if (Geometry.RayTriangle(O, D, a, b, c, best) is { } t && (t < best || (t == best && Tri >= 0 && item < Tri)))
            {
                Tri = item;
                return t;
            }
            return best;
        }
    }

    public float Raycast(Vector3 origin, Vector3 dir, float maxDist, in QueryFilter filter) => Cast(origin, dir, maxDist, filter, out _, false);

    public bool Raycast(Vector3 origin, Vector3 dir, float maxDist, in QueryFilter filter, out RayHit hit)
    {
        Cast(origin, dir, maxDist, filter, out hit, true);
        return hit.Shape.Kind != ShapeKind.None;
    }

    private float Cast(Vector3 o, Vector3 d, float maxDist, in QueryFilter filter, out RayHit hit, bool details)
    {
        hit = default;
        var best = maxDist;
        var kind = ShapeKind.None;
        int index = 0, sub = 0;
        if ((filter.Layers & QueryLayers.Tree) != 0 && StaticCount > 0)
        {
            EnsureTree();
            var v = new RayVisitor { W = this, O = o, D = d, Layers = filter.Layers, Ignore = filter.Ignore, Item = -1 };
            best = _tree.Raycast(o, d, best, ref v);
            if (v.Item >= 0)
            {
                if (v.Item < _boxCount)
                {
                    kind = _isProp[v.Item] ? ShapeKind.Prop : ShapeKind.Box;
                    index = v.Item;
                }
                else if (v.Item < _boxCount + _obbs.Count)
                {
                    kind = ShapeKind.Obb;
                    index = v.Item - _boxCount;
                }
                else if (v.Item >= BarrierStart)
                {
                    kind = ShapeKind.Boundary;
                    index = v.Item - BarrierStart;
                }
                else
                {
                    kind = ShapeKind.Mesh;
                    index = v.Item - _boxCount - _obbs.Count;
                    sub = v.Sub;
                }
            }
        }
        if ((filter.Layers & QueryLayers.Terrain) != 0 && Terrain != null && best > 0 && !filter.Ignores(ShapeKind.Terrain, 0))
        {
            var t = Terrain.Raycast(o, d, best);
            if (t < best)
            {
                best = t;
                kind = ShapeKind.Terrain;
                index = 0;
                sub = 0;
            }
        }
        var planetNormal = default(Vector3);
        if ((filter.Layers & QueryLayers.Terrain) != 0 && Planet != null && best > 0 && !filter.Ignores(ShapeKind.Terrain, 0))
        {
            var t = Planet.Raycast(o, d, best, out planetNormal);
            if (t < best)
            {
                best = t;
                kind = ShapeKind.Terrain;
                index = 0;
                sub = 0;
            }
        }
        var rockNormal = default(Vector3);
        if ((filter.Layers & QueryLayers.Terrain) != 0 && Planet is { Flora: { } flora } && best > 0 && !filter.Ignores(ShapeKind.Terrain, 0))
        {
            var t = flora.RayRocks(o, d, best, out rockNormal);
            if (t < best)
            {
                best = t;
                kind = ShapeKind.Rock;
                index = 0;
                sub = 0;
            }
        }
        var trunkNormal = default(Vector3);
        if ((filter.Layers & QueryLayers.Trunks) != 0 && best > 0 && Forest is { } forest)
        {
            var t = forest.RayTrunks(o, d, best, out var key, out trunkNormal);
            if (t < best)
            {
                best = t;
                kind = ShapeKind.Trunk;
                index = (int)key;
                sub = 0;
            }
        }
        if ((filter.Layers & QueryLayers.Trunks) != 0 && best > 0 && Planet?.Flora is { } trees)
        {
            var t = trees.RayTrunks(o, d, best, out var n); // (a planet's tree trunks: solid to shots and sight, Karl 2026-11-30)
            if (t < best)
            {
                best = t;
                kind = ShapeKind.Trunk;
                index = 0;
                sub = 0;
                trunkNormal = n;
            }
        }
        if ((filter.Layers & QueryLayers.Movers) != 0 && HasMovers && best > 0)
        {
            var boxes = MoverPhysics.At(_map!, filter.MoverTick);
            for (var i = 0; i < boxes.Length; i++)
            {
                if (filter.Ignore != null && Ignored(filter.Ignore, ShapeKind.Mover, boxes[i].Mover))
                    continue;
                if (MoverPhysics.Raycast(boxes[i], o, d, best) is { } t && t < best)
                {
                    best = t;
                    kind = ShapeKind.Mover;
                    index = boxes[i].Mover;
                    sub = i;
                }
            }
        }
        if ((filter.Layers & QueryLayers.MoverSweeps) != 0 && _sweeps.Length > 0 && best > 0)
        {
            for (var i = 0; i < _sweeps.Length; i++)
                if (_sweeps[i].Raycast(o, d, best) is { } t && t < best)
                {
                    best = t;
                    kind = ShapeKind.MoverSweep;
                    index = i;
                    sub = 0;
                }
        }
        if (details && kind != ShapeKind.None)
        {
            hit.Distance = best;
            hit.Point = o + d * best;
            hit.Shape = new ShapeId(kind, index, sub);
            hit.Normal = kind switch
            {
                ShapeKind.Box or ShapeKind.Prop => Geometry.BoxEntryNormal(_bmin[index], _bmax[index], o, d, best),
                ShapeKind.Obb => Geometry.ObbEntryNormal(_obbs[index], o, d, best),
                ShapeKind.Mesh => TriangleHitNormal(_meshes[index], sub, d),
                ShapeKind.Terrain => best <= 0 ? -d : Terrain is { } ground ? ground.HitNormal(hit.Point, d) : planetNormal,
                ShapeKind.Mover => MoverNormal(filter.MoverTick, sub, o, d, best),
                ShapeKind.Boundary => Geometry.ObbEntryNormal(_barrier[index], o, d, best),
                ShapeKind.Trunk => trunkNormal,
                ShapeKind.Rock => rockNormal,
                _ => Geometry.BoxEntryNormal(_sweeps[index].Min, _sweeps[index].Max, o, d, best),
            };
        }
        return best;
    }

    private static Vector3 TriangleHitNormal(IMeshCollider mesh, int tri, Vector3 dir)
    {
        mesh.Triangle(tri, out var a, out var b, out var c);
        var n = Geometry.TriangleNormal(a, b, c);
        return Vector3.Dot(n, dir) > 0 ? -n : n;
    }

    private Vector3 MoverNormal(double tick, int part, Vector3 o, Vector3 d, float t)
    {
        var b = MoverPhysics.At(_map!, tick)[part];
        return Geometry.ObbEntryNormal(Obb.FromYaw(b.Center, b.Half, b.Cos, b.Sin), o, d, t);
    }

    // ---- Shape casts --------------------------------------------------------------------------------------------

    public bool SphereCast(Vector3 origin, float radius, Vector3 dir, float maxDist, in QueryFilter filter, out RayHit hit) =>
        CapsuleCast(new Capsule(origin, origin, radius), dir, maxDist, filter, out hit);

    public bool CapsuleCast(in Capsule capsule, Vector3 dir, float maxDist, in QueryFilter filter, out RayHit hit)
    {
        hit = default;
        var end = dir * MathF.Max(0, maxDist);
        var lo = Vector3.Min(capsule.Min, capsule.Min + end) - new Vector3(CapsuleContact.Skin);
        var hi = Vector3.Max(capsule.Max, capsule.Max + end) + new Vector3(CapsuleContact.Skin);
        Gather(lo, hi, filter, _gather);
        var shapes = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_gather);
        if (!CapsuleContact.Cast(shapes, capsule.A, capsule.B, capsule.Radius, dir, maxDist, out var toi, out var n, out var p, out var i))
            return false;
        hit = new RayHit { Distance = toi, Normal = n, Point = p, Shape = shapes[i].Id };
        return true;
    }

    // ---- Overlaps -------------------------------------------------------------------------------------------------

    private struct BodyVisitor : IBvhOverlapVisitor
    {
        public PhysicsWorld W;
        public Vector3 Feet;
        public float Height;
        public QueryLayers Layers;
        public ShapeId[]? Ignore;

        public bool Visit(int item)
        {
            var w = W;
            var r = World.BodyRadius;
            if (item < w._boxCount)
            {
                if (!w.BoxWanted(item, Layers, Ignore))
                    return false;
                ref readonly var lo = ref w._bmin[item];
                ref readonly var hi = ref w._bmax[item];
                // Exactly the classic body test (World.BlockedByBoxes before the physics module).
                return Feet.Y < hi.Y - 0.001f && Feet.Y + Height > lo.Y + 0.001f
                    && Feet.X + r > lo.X && Feet.X - r < hi.X && Feet.Z + r > lo.Z && Feet.Z - r < hi.Z;
            }
            var body = new Obb(Feet + new Vector3(0, Height / 2, 0), new Vector3(r, Height / 2 - 0.001f, r), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
            return w.StaticItemOverlapsObb(item, body, Layers, Ignore);
        }
    }

    private bool StaticItemOverlapsObb(int item, in Obb box, QueryLayers layers, ShapeId[]? ignore)
    {
        if (item < _boxCount)
            return BoxWanted(item, layers, ignore) && Geometry.ObbOverlap(box, Obb.FromBox(_boxes[item]));
        if (item < _boxCount + _obbs.Count)
        {
            var k = item - _boxCount;
            return (layers & QueryLayers.Obbs) != 0 && !Ignored(ignore, ShapeKind.Obb, k) && Geometry.ObbOverlap(box, _obbs[k]);
        }
        if (item >= BarrierStart)
        {
            var k = item - BarrierStart;
            return (layers & QueryLayers.Boundary) != 0 && !Ignored(ignore, ShapeKind.Boundary, k) && Geometry.ObbOverlap(box, _barrier[k]);
        }
        var m = item - _boxCount - _obbs.Count;
        if ((layers & QueryLayers.Meshes) == 0 || Ignored(ignore, ShapeKind.Mesh, m))
            return false;
        var mesh = _meshes[m];
        box.Bounds(out var lo, out var hi);
        var v = new TriangleObbVisitor { Mesh = mesh, Box = box };
        return mesh.Tree.Overlap(lo, hi, ref v);
    }

    private struct TriangleObbVisitor : IBvhOverlapVisitor
    {
        public IMeshCollider Mesh;
        public Obb Box;

        public bool Visit(int item)
        {
            Mesh.Triangle(item, out var a, out var b, out var c);
            return Geometry.ObbTriangleOverlap(Box, a, b, c);
        }
    }

    public bool OverlapBody(Vector3 feet, float height, in QueryFilter filter)
    {
        if ((filter.Layers & QueryLayers.Terrain) != 0 && Terrain != null)
        {
            if (!Terrain.HasVoids)
            {
                if (Terrain.HeightAt(feet.X, feet.Z) > feet.Y + 0.05f)
                    return true;
            }
            else if (Terrain.GroundBelow(feet.X, feet.Z, feet.Y) > feet.Y + 0.05f || TerrainHeadroom.Over(Terrain, feet, height) > 0.05f)
                return true; // under the ground, or a cave's ceiling (or a dug lip) too low for the body, over its footprint
        }
        if ((filter.Layers & QueryLayers.Terrain) != 0 && Planet != null && Planet.Altitude(feet) < -0.05f)
            return true; // a planetoid: the feet are under its ground
        if ((filter.Layers & QueryLayers.Tree) != 0 && StaticCount > 0)
        {
            EnsureTree();
            var r = World.BodyRadius;
            var v = new BodyVisitor { W = this, Feet = feet, Height = height, Layers = filter.Layers, Ignore = filter.Ignore };
            if (_tree.Overlap(new Vector3(feet.X - r, feet.Y, feet.Z - r), new Vector3(feet.X + r, feet.Y + height, feet.Z + r), ref v))
                return true;
        }
        if ((filter.Layers & QueryLayers.Trunks) != 0 && Forest is { } forest && forest.BodyInTrunk(feet, height, World.BodyRadius))
            return true;
        if ((filter.Layers & (QueryLayers.Terrain | QueryLayers.Trunks)) != 0 && Planet?.Flora is { } rocks)
        {
            // (a planet's monolith or tree trunk: the body as a box standing along the planet's up)
            var up = Vector3.Normalize(feet - Planet.Center);
            var ex = Vector3.Normalize(Vector3.Cross(MathF.Abs(up.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX, up));
            var r = World.BodyRadius;
            var body = new Obb(feet + up * (height * 0.5f), new Vector3(r, height * 0.5f, r), ex, up, Vector3.Cross(ex, up));
            if ((filter.Layers & QueryLayers.Terrain) != 0 && rocks.ObbInRock(body))
                return true;
            if ((filter.Layers & QueryLayers.Trunks) != 0 && rocks.ObbInTrunk(body))
                return true;
        }
        if ((filter.Layers & QueryLayers.Movers) != 0 && HasMovers)
        {
            foreach (ref readonly var b in MoverPhysics.At(_map!, filter.MoverTick))
                if (feet.Y < b.Top - 0.001f && feet.Y + height > b.Bottom + 0.001f && !Ignored(filter.Ignore, ShapeKind.Mover, b.Mover)
                    && MoverPhysics.CircleOverlap(b, feet.X, feet.Z, World.BodyRadius, out _))
                    return true;
        }
        if ((filter.Layers & QueryLayers.MoverSweeps) != 0)
            foreach (var s in _sweeps)
                if (feet.Y < s.Max.Y - 0.001f && feet.Y + height > s.Min.Y + 0.001f && feet.X + World.BodyRadius > s.Min.X && feet.X - World.BodyRadius < s.Max.X
                    && feet.Z + World.BodyRadius > s.Min.Z && feet.Z - World.BodyRadius < s.Max.Z)
                    return true;
        return false;
    }

    /// <summary>The classic body check against static geometry and the terrain (what <see cref="World.Blocked"/> answers).</summary>
    public bool Blocked(Vector3 feet, float height = World.PlayerHeight) => OverlapBody(feet, height, new QueryFilter(QueryLayers.Static));

    /// <summary>The bots' nav graph's body check: <see cref="Blocked"/> with building doors left out (bots plan through them and open them).</summary>
    public bool BlockedNav(Vector3 feet, float height = World.PlayerHeight) => OverlapBody(feet, height, new QueryFilter(QueryLayers.Static & ~QueryLayers.Doors));

    /// <summary>The classic body check against boxes only (terrain ignored): <see cref="World.BlockedByBoxes"/>.</summary>
    public bool BlockedByBoxes(Vector3 feet, float height = World.PlayerHeight) => OverlapBody(feet, height, new QueryFilter(QueryLayers.StaticShapes));

    private struct PointVisitor : IBvhOverlapVisitor
    {
        public PhysicsWorld W;
        public Vector3 P;
        public float R;
        public QueryLayers Layers;
        public ShapeId[]? Ignore;

        public bool Visit(int item)
        {
            var w = W;
            var p = P;
            var r = R;
            if (item < w._boxCount)
            {
                if (!w.BoxWanted(item, Layers, Ignore))
                    return false;
                ref readonly var lo = ref w._bmin[item];
                ref readonly var hi = ref w._bmax[item];
                // Exactly the grenade test from before the physics module.
                return p.X > lo.X - r && p.X < hi.X + r && p.Y > lo.Y - r && p.Y < hi.Y + r && p.Z > lo.Z - r && p.Z < hi.Z + r;
            }
            if (item < w._boxCount + w._obbs.Count)
            {
                var k = item - w._boxCount;
                if ((Layers & QueryLayers.Obbs) == 0 || Ignored(Ignore, ShapeKind.Obb, k))
                    return false;
                var o = w._obbs[k];
                var l = Vector3.Abs(o.ToLocal(p));
                return l.X < o.Half.X + r && l.Y < o.Half.Y + r && l.Z < o.Half.Z + r;
            }
            if (item >= w.BarrierStart)
            {
                var k = item - w.BarrierStart;
                if ((Layers & QueryLayers.Boundary) == 0 || Ignored(Ignore, ShapeKind.Boundary, k))
                    return false;
                var o = w._barrier[k];
                var l = Vector3.Abs(o.ToLocal(p));
                return l.X < o.Half.X + r && l.Y < o.Half.Y + r && l.Z < o.Half.Z + r;
            }
            var m = item - w._boxCount - w._obbs.Count;
            if ((Layers & QueryLayers.Meshes) == 0 || Ignored(Ignore, ShapeKind.Mesh, m))
                return false;
            var mesh = w._meshes[m];
            var tv = new TrianglePointVisitor { Mesh = mesh, P = p, R2 = r * r };
            return mesh.Tree.Overlap(p - new Vector3(r), p + new Vector3(r), ref tv);
        }
    }

    private struct TrianglePointVisitor : IBvhOverlapVisitor
    {
        public IMeshCollider Mesh;
        public Vector3 P;
        public float R2;

        public bool Visit(int item)
        {
            Mesh.Triangle(item, out var a, out var b, out var c);
            return Vector3.DistanceSquared(P, Geometry.ClosestPointTriangle(P, a, b, c)) < R2;
        }
    }

    public bool PointInside(Vector3 point, float radius, in QueryFilter filter)
    {
        if ((filter.Layers & QueryLayers.Tree) != 0 && StaticCount > 0)
        {
            EnsureTree();
            var v = new PointVisitor { W = this, P = point, R = radius, Layers = filter.Layers, Ignore = filter.Ignore };
            if (_tree.Overlap(point - new Vector3(radius), point + new Vector3(radius), ref v))
                return true;
        }
        if ((filter.Layers & QueryLayers.Trunks) != 0 && Forest is { } forest && forest.PointInTrunk(point, radius))
            return true;
        if ((filter.Layers & QueryLayers.Trunks) != 0 && Planet?.Flora is { } trees && trees.ObbInTrunk(new Obb(point, new Vector3(radius), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ)))
            return true; // (a planet's tree trunk)
        if ((filter.Layers & QueryLayers.Terrain) != 0 && Planet?.Flora is { } rocks && rocks.ObbInRock(new Obb(point, new Vector3(radius), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ)))
            return true; // (a planet's monolith)
        if ((filter.Layers & QueryLayers.Terrain) != 0 && Terrain != null)
        {
            if (!Terrain.HasVoids)
            {
                if (point.Y - radius < Terrain.HeightAt(point.X, point.Z))
                    return true;
            }
            else if (point.Y - radius < Terrain.GroundBelow(point.X, point.Z, point.Y) || point.Y + radius > Terrain.CeilingAbove(point.X, point.Z, point.Y))
                return true;
        }
        if ((filter.Layers & QueryLayers.Terrain) != 0 && Planet != null && Planet.Altitude(point) < radius)
            return true;
        if ((filter.Layers & QueryLayers.Movers) != 0 && HasMovers)
        {
            foreach (ref readonly var b in MoverPhysics.At(_map!, filter.MoverTick))
            {
                if (filter.Ignore != null && Ignored(filter.Ignore, ShapeKind.Mover, b.Mover))
                    continue;
                // Exactly MoverPhysics.PointInside.
                var d = point - b.Center;
                float lx = d.X * b.Cos + d.Z * b.Sin, lz = -d.X * b.Sin + d.Z * b.Cos;
                if (MathF.Abs(lx) < b.Half.X + radius && MathF.Abs(d.Y) < b.Half.Y + radius && MathF.Abs(lz) < b.Half.Z + radius)
                    return true;
            }
        }
        return false;
    }

    private struct ObbVisitor : IBvhOverlapVisitor
    {
        public PhysicsWorld W;
        public Obb Box;
        public QueryLayers Layers;
        public ShapeId[]? Ignore;

        public bool Visit(int item) => W.StaticItemOverlapsObb(item, Box, Layers, Ignore);
    }

    public bool OverlapBox(in Obb box, in QueryFilter filter)
    {
        box.Bounds(out var lo, out var hi);
        if ((filter.Layers & QueryLayers.Tree) != 0 && StaticCount > 0)
        {
            EnsureTree();
            var v = new ObbVisitor { W = this, Box = box, Layers = filter.Layers, Ignore = filter.Ignore };
            if (_tree.Overlap(lo, hi, ref v))
                return true;
        }
        if ((filter.Layers & QueryLayers.Trunks) != 0 && Forest is { } forest && forest.ObbInTrunk(box, lo, hi))
            return true;
        if ((filter.Layers & QueryLayers.Trunks) != 0 && Planet?.Flora is { } trees && trees.ObbInTrunk(box))
            return true; // (a planet's tree trunk)
        if ((filter.Layers & QueryLayers.Terrain) != 0 && Planet?.Flora is { } rocks && rocks.ObbInRock(box))
            return true; // (a planet's monolith)
        if ((filter.Layers & QueryLayers.Terrain) != 0 && Terrain != null)
        {
            if (Terrain.GroundBelow(box.Center.X, box.Center.Z, box.Center.Y) > box.Center.Y || Terrain.CeilingAbove(box.Center.X, box.Center.Z, box.Center.Y) < box.Center.Y)
                return true; // the box's middle is underground
            _gather.Clear();
            AddTerrain(lo, hi, _gather);
            foreach (var t in _gather)
                if (Geometry.ObbTriangleOverlap(box, t.A, t.B, t.C))
                    return true;
        }
        if ((filter.Layers & QueryLayers.Terrain) != 0 && Planet != null)
        {
            if (Planet.Altitude(box.Center) < 0)
                return true; // the box's middle is under the ground
            _gather.Clear();
            Planet.Gather(lo, hi, _gather);
            foreach (var t in _gather)
                if (Geometry.ObbTriangleOverlap(box, t.A, t.B, t.C))
                    return true;
        }
        if ((filter.Layers & QueryLayers.Movers) != 0 && HasMovers)
            foreach (ref readonly var b in MoverPhysics.At(_map!, filter.MoverTick))
                if (!Ignored(filter.Ignore, ShapeKind.Mover, b.Mover) && Geometry.ObbOverlap(box, Obb.FromYaw(b.Center, b.Half, b.Cos, b.Sin)))
                    return true;
        if ((filter.Layers & QueryLayers.MoverSweeps) != 0)
            foreach (var s in _sweeps)
                if (Geometry.ObbOverlap(box, Obb.FromBox(s)))
                    return true;
        return false;
    }

    public bool OverlapCapsule(in Capsule capsule, in QueryFilter filter)
    {
        if ((filter.Layers & QueryLayers.Terrain) != 0 && Terrain != null)
        {
            var low = capsule.A.Y < capsule.B.Y ? capsule.A : capsule.B;
            if (Terrain.GroundBelow(low.X, low.Z, low.Y) > low.Y || Terrain.CeilingAbove(low.X, low.Z, low.Y) < low.Y)
                return true; // the core's lower end is underground
        }
        if ((filter.Layers & QueryLayers.Terrain) != 0 && Planet != null && MathF.Min(Planet.Altitude(capsule.A), Planet.Altitude(capsule.B)) < 0)
            return true;
        Gather(capsule.Min, capsule.Max, filter, _gather);
        return CapsuleContact.Overlaps(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_gather), capsule.A, capsule.B, capsule.Radius);
    }

    // ---- Lists for movement code ------------------------------------------------------------------------------

    private struct CollectVisitor : IBvhOverlapVisitor
    {
        public PhysicsWorld W;
        public int Count;

        public bool Visit(int item)
        {
            var w = W;
            if (item >= w._boxCount || !w._enabled[item])
                return false;
            if (Count == w._collect.Length)
                Array.Resize(ref w._collect, Count * 2);
            w._collect[Count++] = item;
            return false;
        }
    }

    /// <summary>
    /// Every enabled map box whose footprint could touch the rectangle x0..x1, z0..z1 (any height), as indices into
    /// <see cref="Boxes"/> in map order with no repeats: a superset of the boxes really touching it, so a loop over these
    /// visits the boxes that matter in the same order as a loop over the whole map. The answer lives in a buffer the next
    /// call reuses: finish with it first.
    /// </summary>
    public ReadOnlySpan<int> CollectBoxes(float x0, float z0, float x1, float z1) =>
        CollectBoxes(new Vector3(x0, -1e30f, z0), new Vector3(x1, 1e30f, z1));

    /// <summary>Every enabled map box whose bounds could touch min..max, in map order (see the 2D overload).</summary>
    public ReadOnlySpan<int> CollectBoxes(Vector3 min, Vector3 max)
    {
        if (_boxCount == 0)
            return default;
        EnsureTree();
        var v = new CollectVisitor { W = this };
        _tree.Overlap(min, max, ref v);
        var span = _collect.AsSpan(0, v.Count);
        span.Sort();
        return span;
    }

    /// <summary>
    /// Tops of the boxes whose footprint strictly contains (x, z), in map order, lower than <paramref name="below"/> (bot
    /// navigation's column probe). Returns how many were written.
    /// </summary>
    public int TopsAt(float x, float z, float below, Span<float> into)
    {
        var n = 0;
        foreach (var i in CollectBoxes(x, z, x, z))
        {
            if (n >= into.Length)
                break;
            var b = _boxes[i];
            if (x > b.Min.X && x < b.Max.X && z > b.Min.Z && z < b.Max.Z && b.Max.Y < below)
                into[n++] = b.Max.Y;
        }
        return n;
    }

    private struct GatherVisitor : IBvhOverlapVisitor
    {
        public List<int> Items;

        public bool Visit(int item)
        {
            Items.Add(item);
            return false;
        }
    }

    /// <summary>
    /// Every convex piece (boxes, mesh and terrain triangles, posed mover boxes) whose bounds reach min..max, for capsule
    /// queries. Deterministic order: static items by index, then terrain cells row by row, then movers.
    /// </summary>
    public void Gather(Vector3 min, Vector3 max, in QueryFilter filter, List<ContactShape> into)
    {
        into.Clear();
        var layers = filter.Layers;
        if ((layers & QueryLayers.Tree) != 0 && StaticCount > 0)
        {
            EnsureTree();
            _sortScratch.Clear();
            var v = new GatherVisitor { Items = _sortScratch };
            _tree.Overlap(min, max, ref v);
            _sortScratch.Sort();
            foreach (var item in _sortScratch)
            {
                if (item < _boxCount)
                {
                    if (BoxWanted(item, layers, filter.Ignore))
                        into.Add(ContactShape.FromObb(Obb.FromBox(_boxes[item]), new ShapeId(_isProp[item] ? ShapeKind.Prop : ShapeKind.Box, item)));
                }
                else if (item < _boxCount + _obbs.Count)
                {
                    var k = item - _boxCount;
                    if ((layers & QueryLayers.Obbs) != 0 && !Ignored(filter.Ignore, ShapeKind.Obb, k))
                        into.Add(ContactShape.FromObb(_obbs[k], new ShapeId(ShapeKind.Obb, k)));
                }
                else if (item >= BarrierStart)
                {
                    var k = item - BarrierStart;
                    if ((layers & QueryLayers.Boundary) != 0 && !Ignored(filter.Ignore, ShapeKind.Boundary, k))
                        into.Add(ContactShape.FromObb(_barrier[k], new ShapeId(ShapeKind.Boundary, k)));
                }
                else
                {
                    var k = item - _boxCount - _obbs.Count;
                    if ((layers & QueryLayers.Meshes) != 0 && !Ignored(filter.Ignore, ShapeKind.Mesh, k))
                        AddMeshTriangles(k, min, max, into);
                }
            }
        }
        if ((layers & QueryLayers.Trunks) != 0)
            Forest?.GatherTrunks(min, max, into);
        var rough = float.NaN; // (the box's middle over the planet's ground: asked once for the trunks and the rocks, it runs the world's height sum)
        if ((layers & QueryLayers.Trunks) != 0 && Planet?.Flora is { } trees)
            trees.GatherTrunks(min, max, into, rough: rough = Planet.RoughAltitude((min + max) * 0.5f)); // (a planet's tree trunks: solid to people and zombies, Karl 2026-11-30; the construct contacts ask them themselves)
        if ((layers & QueryLayers.Terrain) != 0 && Terrain != null && !filter.Ignores(ShapeKind.Terrain, 0))
            AddTerrain(min, max, into);
        if ((layers & QueryLayers.Terrain) != 0 && Planet != null && !filter.Ignores(ShapeKind.Terrain, 0))
            Planet.Gather(min, max, into);
        if ((layers & QueryLayers.Trunks) != 0 && Planet?.Flora is { } flora && !filter.Ignores(ShapeKind.Terrain, 0))
            flora.GatherRocks(min, max, into, rough); // (a planet's pillars and arches, PlanetFlora.cs: with the trunks, so the
                                               // construct contacts, whose filters leave trunks out, ask them once themselves)
        if ((layers & QueryLayers.Movers) != 0 && HasMovers)
        {
            var boxes = MoverPhysics.At(_map!, filter.MoverTick);
            for (var i = 0; i < boxes.Length; i++)
            {
                ref readonly var b = ref boxes[i];
                if (Ignored(filter.Ignore, ShapeKind.Mover, b.Mover))
                    continue;
                var s = ContactShape.FromObb(Obb.FromYaw(b.Center, b.Half, b.Cos, b.Sin), new ShapeId(ShapeKind.Mover, b.Mover, i));
                if (!(s.Min.X > max.X || s.Max.X < min.X || s.Min.Y > max.Y || s.Max.Y < min.Y || s.Min.Z > max.Z || s.Max.Z < min.Z))
                    into.Add(s);
            }
        }
        if ((layers & QueryLayers.MoverSweeps) != 0)
            for (var i = 0; i < _sweeps.Length; i++)
            {
                var s = _sweeps[i];
                if (!(s.Min.X > max.X || s.Max.X < min.X || s.Min.Y > max.Y || s.Max.Y < min.Y || s.Min.Z > max.Z || s.Max.Z < min.Z))
                    into.Add(ContactShape.FromObb(Obb.FromBox(s), new ShapeId(ShapeKind.MoverSweep, i)));
            }
    }

    private readonly List<int> _meshScratch = new(512);

    private void AddMeshTriangles(int meshIndex, Vector3 min, Vector3 max, List<ContactShape> into)
    {
        var mesh = _meshes[meshIndex];
        var tris = _meshScratch; // reused: movement gathers every tick (no allocations)
        tris.Clear();
        var v = new GatherVisitor { Items = tris };
        mesh.Tree.Overlap(min, max, ref v);
        tris.Sort();
        foreach (var t in tris)
        {
            mesh.Triangle(t, out var a, out var b, out var c);
            into.Add(ContactShape.FromTriangle(a, b, c, new ShapeId(ShapeKind.Mesh, meshIndex, t), _meshClosed[meshIndex]));
        }
    }

    /// <summary>The terrain's triangles under min..max (two per cell, split like the renderer splits them), front faces up.</summary>
    private void AddTerrain(Vector3 min, Vector3 max, List<ContactShape> into)
    {
        var d = Terrain!.Data;
        var i0 = Math.Clamp((int)MathF.Floor((min.X - d.OriginX) / d.Cell), 0, d.CountX - 2);
        var i1 = Math.Clamp((int)MathF.Floor((max.X - d.OriginX) / d.Cell), 0, d.CountX - 2);
        var j0 = Math.Clamp((int)MathF.Floor((min.Z - d.OriginZ) / d.Cell), 0, d.CountZ - 2);
        var j1 = Math.Clamp((int)MathF.Floor((max.Z - d.OriginZ) / d.Cell), 0, d.CountZ - 2);
        if (max.Y < d.LowestGround || min.Y > d.HighestGround + 1)
            return;
        var dug = d.IsDug ? d.Edits : null;
        if (dug != null)
            AddDug(dug, d, Math.Max(i0 - 1, 0), Math.Min(i1 + 1, d.CountX - 2), Math.Max(j0 - 1, 0), Math.Min(j1 + 1, d.CountZ - 2), min, max, into); // dug cells: their block faces (TerrainEdits.cs), a cell round the box too (a rounded wall's node moves up to a quarter column into the next cell: GroundSkin.Node); the loops below skip them
        if (d.Voids != null)
        {
            AddTerrainVoids(d, i0, i1, j0, j1, min, max, into);
            return;
        }
        for (var j = j0; j <= j1; j++)
            for (var i = i0; i <= i1; i++)
            {
                if (dug != null && dug.Touched(i, j))
                    continue;
                var k = j * d.CountX + i;
                d.CellCorners(i, j, out var ha, out var hb, out var hc, out var hd);
                var lo = MathF.Min(MathF.Min(ha, hb), MathF.Min(hc, hd));
                var hi = MathF.Max(MathF.Max(ha, hb), MathF.Max(hc, hd));
                if (hi < min.Y || lo > max.Y)
                    continue;
                float x0 = d.OriginX + i * d.Cell, x1 = x0 + d.Cell, z0 = d.OriginZ + j * d.Cell, z1 = z0 + d.Cell;
                var a = new Vector3(x0, ha, z0);
                var b = new Vector3(x1, hb, z0);
                var c = new Vector3(x0, hc, z1);
                var e = new Vector3(x1, hd, z1);
                if (MathF.Abs(ha - hd) <= MathF.Abs(hb - hc))
                {
                    into.Add(ContactShape.FromTriangle(a, c, e, new ShapeId(ShapeKind.Terrain, k, 0), true));
                    into.Add(ContactShape.FromTriangle(a, e, b, new ShapeId(ShapeKind.Terrain, k, 1), true));
                }
                else
                {
                    into.Add(ContactShape.FromTriangle(a, c, b, new ShapeId(ShapeKind.Terrain, k, 0), true));
                    into.Add(ContactShape.FromTriangle(b, c, e, new ShapeId(ShapeKind.Terrain, k, 1), true));
                }
            }
    }

    /// <summary>
    /// <see cref="AddTerrain"/> on ground with holes and caves (TerrainVoids.cs): solid cells as usual; holes get their floor
    /// and walls up to the neighbouring ground; roofed caves get floor, ceiling (facing down), the surface on top and walls
    /// where they meet solid ground. Sub ids: 0-1 surface, 2-3 floor, 4-5 ceiling, 6+ walls.
    /// </summary>
    private static void AddTerrainVoids(TerrainData d, int i0, int i1, int j0, int j1, Vector3 min, Vector3 max, List<ContactShape> into)
    {
        var v = d.Voids!;
        var nx = d.CountX;
        void Sheet(float[] h, int k, float x0, float z0, int sub, bool down)
        {
            float ha = h[k], hb = h[k + 1], hc = h[k + nx], hd = h[k + nx + 1];
            var lo = MathF.Min(MathF.Min(ha, hb), MathF.Min(hc, hd));
            var hi = MathF.Max(MathF.Max(ha, hb), MathF.Max(hc, hd));
            if (hi < min.Y || lo > max.Y)
                return;
            float x1 = x0 + d.Cell, z1 = z0 + d.Cell;
            Vector3 a = new(x0, ha, z0), b = new(x1, hb, z0), c = new(x0, hc, z1), e = new(x1, hd, z1);
            var id0 = new ShapeId(ShapeKind.Terrain, k, sub);
            var id1 = new ShapeId(ShapeKind.Terrain, k, sub + 1);
            if (MathF.Abs(ha - hd) <= MathF.Abs(hb - hc))
            {
                into.Add(down ? ContactShape.FromTriangle(a, e, c, id0, true) : ContactShape.FromTriangle(a, c, e, id0, true));
                into.Add(down ? ContactShape.FromTriangle(a, b, e, id1, true) : ContactShape.FromTriangle(a, e, b, id1, true));
            }
            else
            {
                into.Add(down ? ContactShape.FromTriangle(a, b, c, id0, true) : ContactShape.FromTriangle(a, c, b, id0, true));
                into.Add(down ? ContactShape.FromTriangle(b, e, c, id1, true) : ContactShape.FromTriangle(b, c, e, id1, true));
            }
        }
        // A vertical quad on a cell edge from p to q (x, z), spanning lo..hi at each end (skipped where hi <= lo).
        void Wall(int k, int sub, float px, float pz, float qx, float qz, float loP, float hiP, float loQ, float hiQ)
        {
            if (hiP <= loP + 0.001f && hiQ <= loQ + 0.001f)
                return;
            hiP = MathF.Max(hiP, loP);
            hiQ = MathF.Max(hiQ, loQ);
            if (MathF.Max(hiP, hiQ) < min.Y || MathF.Min(loP, loQ) > max.Y)
                return;
            Vector3 a = new(px, loP, pz), b = new(qx, loQ, qz), c = new(px, hiP, pz), e = new(qx, hiQ, qz);
            into.Add(ContactShape.FromTriangle(a, b, e, new ShapeId(ShapeKind.Terrain, k, sub)));
            into.Add(ContactShape.FromTriangle(a, e, c, new ShapeId(ShapeKind.Terrain, k, sub + 1)));
        }
        for (var j = j0; j <= j1; j++)
            for (var i = i0; i <= i1; i++)
            {
                if (d.IsDug && d.Edits.Touched(i, j))
                    continue; // dug: AddDug drew it
                var k = j * nx + i;
                float x0 = d.OriginX + i * d.Cell, z0 = d.OriginZ + j * d.Cell;
                var kind = d.CellKind(i, j);
                if (kind == TerrainVoids.Solid)
                {
                    Sheet(d.Heights, k, x0, z0, 0, false);
                    continue;
                }
                Sheet(v.Floor, k, x0, z0, 2, false);
                if (kind == TerrainVoids.Cave)
                {
                    Sheet(v.Ceiling, k, x0, z0, 4, true);
                    Sheet(d.Heights, k, x0, z0, 0, false);
                }
                // Walls on the four edges where the neighbour is more solid than this cell.
                for (var side = 0; side < 4; side++)
                {
                    int ni = i + (side == 0 ? -1 : side == 1 ? 1 : 0), nj = j + (side == 2 ? -1 : side == 3 ? 1 : 0);
                    var nk = ni < 0 || nj < 0 || ni > d.CountX - 2 || nj > d.CountZ - 2 ? TerrainVoids.Solid : d.CellKind(ni, nj);
                    // The edge's two samples.
                    int sp = side switch { 0 => k, 1 => k + 1, 2 => k, _ => k + nx };
                    int sq = side switch { 0 => k + nx, 1 => k + nx + 1, 2 => k + 1, _ => k + nx + 1 };
                    float px = d.OriginX + (sp % nx) * d.Cell, pz = d.OriginZ + (sp / nx) * d.Cell;
                    float qx = d.OriginX + (sq % nx) * d.Cell, qz = d.OriginZ + (sq / nx) * d.Cell;
                    var sub = 6 + side * 2;
                    if (kind == TerrainVoids.Open && nk == TerrainVoids.Solid)
                        Wall(k, sub, px, pz, qx, qz, v.Floor[sp], d.Heights[sp], v.Floor[sq], d.Heights[sq]);
                    else if (kind == TerrainVoids.Open && nk == TerrainVoids.Cave)
                        Wall(k, sub, px, pz, qx, qz, v.Ceiling[sp], d.Heights[sp], v.Ceiling[sq], d.Heights[sq]);
                    else if (kind == TerrainVoids.Cave && nk == TerrainVoids.Solid)
                        Wall(k, sub, px, pz, qx, qz, v.Floor[sp], v.Ceiling[sp], v.Floor[sq], v.Ceiling[sq]);
                }
            }
    }

    /// <summary>Dug terrain cells under min..max (TerrainEdits.cs): every face of their blocks, two-sided.</summary>
    private void AddDug(TerrainEdits dug, TerrainData d, int i0, int i1, int j0, int j1, Vector3 min, Vector3 max, List<ContactShape> into)
    {
        var sink = new DugContacts { Into = into, Min = min, Max = max };
        for (var j = j0; j <= j1; j++)
            for (var i = i0; i <= i1; i++)
            {
                if (!dug.Touched(i, j))
                    continue;
                var cell = j * d.CountX + i;
                if (DugFacesCached(dug, i, j, cell, out var start, out var count, out var lo, out var hi))
                {
                    if (!(hi.X < min.X || lo.X > max.X || hi.Y < min.Y || lo.Y > max.Y || hi.Z < min.Z || lo.Z > max.Z))
                        EmitDugFaces(start, count, cell, min, max, into);
                    continue;
                }
                sink.Cell = cell;
                sink.Sub = 0;
                dug.CellFaces(i, j, ref sink);
            }
    }

    // ---- Collision's cache of dug cells' faces (terrain brief P) ------------------------------------------------------
    // As the planetoid's (Planetoid.DugFacesCached): working a dug cell's faces out again for every query cost a 5 m boring
    // machine in its bore 7-8 ms of each tick on the 2-core box (its whole group's ground gathered every step, 1,600 faces).
    // They change only when the ground does, so they are kept per cell until the chunks round it change, and filtered by the
    // query box on the way out exactly as DugContacts does (the same triangles, in the same order, with the same sub ids).
    // Only the thread that filled the cache uses it (the game's).

    private struct DugPrim
    {
        public Vector3 A, B, C, D, Lo, Hi;
        public bool Quad;
    }

    private TerrainEdits? _dfEdits;
    private int _dfThread = -1;
    private readonly Dictionary<int, (int Start, int Count, int Stamp, int Room, Vector3 Lo, Vector3 Hi)> _dfCells = new();
    private readonly List<DugPrim> _dfPrims = new();

    /// <summary>The change counts of the chunks round a cell (2 cells either way), summed: they only grow, so its faces are good while it is the same.</summary>
    private static int DugStamp(TerrainEdits dug, int i, int j)
    {
        var cx = dug.ChunksX;
        int a0 = Math.Max(0, i - 2) / TerrainEdits.ChunkCells, a1 = Math.Min(cx * TerrainEdits.ChunkCells - 1, i + 2) / TerrainEdits.ChunkCells;
        int b0 = Math.Max(0, j - 2) / TerrainEdits.ChunkCells, b1 = Math.Min(dug.ChunksZ * TerrainEdits.ChunkCells - 1, j + 2) / TerrainEdits.ChunkCells;
        var stamp = 0;
        for (var b = b0; b <= b1; b++)
            for (var a = a0; a <= a1; a++)
                stamp += dug.ChunkVersion[b * cx + a];
        return stamp;
    }

    /// <summary>The cell's faces from the cache, and their bounds (worked out again where the ground round it changed, back in their old place if they fit). False: not this thread's cache, use the plain path.</summary>
    private bool DugFacesCached(TerrainEdits dug, int i, int j, int cell, out int start, out int count, out Vector3 lo, out Vector3 hi)
    {
        start = count = 0;
        lo = hi = default;
        var me = Environment.CurrentManagedThreadId;
        if (_dfThread == -1)
            _dfThread = me;
        else if (_dfThread != me)
            return false;
        if (!ReferenceEquals(_dfEdits, dug) || _dfPrims.Count > 1 << 18)
        {
            _dfEdits = dug;
            _dfCells.Clear();
            _dfPrims.Clear();
        }
        var stamp = DugStamp(dug, i, j);
        var had = _dfCells.TryGetValue(cell, out var at);
        if (had && at.Stamp == stamp)
        {
            (start, count, _, _, lo, hi) = at;
            return true;
        }
        var end = _dfPrims.Count;
        var rec = new DugRecord { Into = _dfPrims };
        dug.CellFaces(i, j, ref rec);
        count = _dfPrims.Count - end;
        var room = count;
        if (had && count <= at.Room)
        {
            var prims = CollectionsMarshal.AsSpan(_dfPrims);
            prims.Slice(end, count).CopyTo(prims.Slice(at.Start, count));
            _dfPrims.RemoveRange(end, count);
            start = at.Start;
            room = at.Room;
        }
        else
            start = end;
        lo = new Vector3(float.MaxValue);
        hi = new Vector3(float.MinValue);
        foreach (ref readonly var p in CollectionsMarshal.AsSpan(_dfPrims).Slice(start, count))
        {
            lo = Vector3.Min(lo, p.Lo);
            hi = Vector3.Max(hi, p.Hi);
        }
        _dfCells[cell] = (start, count, stamp, room, lo, hi);
        return true;
    }

    /// <summary>The cached faces that reach min..max, as <see cref="DugContacts"/> would have added them.</summary>
    private void EmitDugFaces(int start, int count, int cell, Vector3 min, Vector3 max, List<ContactShape> into)
    {
        var sub = 0;
        foreach (ref readonly var p in CollectionsMarshal.AsSpan(_dfPrims).Slice(start, count))
        {
            if (p.Hi.X < min.X || p.Lo.X > max.X || p.Hi.Y < min.Y || p.Lo.Y > max.Y || p.Hi.Z < min.Z || p.Lo.Z > max.Z)
                continue;
            into.Add(ContactShape.FromTriangle(p.A, p.B, p.C, new ShapeId(ShapeKind.Terrain, cell, sub++)));
            if (p.Quad)
                into.Add(ContactShape.FromTriangle(p.A, p.C, p.D, new ShapeId(ShapeKind.Terrain, cell, sub++)));
        }
    }

    /// <summary>Records a dug cell's faces for the cache, unfiltered (the same calls <see cref="DugContacts"/> takes).</summary>
    private struct DugRecord : IDigFaceSink
    {
        public List<DugPrim> Into;

        public void Smooth(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd, Vector4 ca, Vector4 cb, Vector4 cc, Vector4 cd) =>
            Quad(a, b, c, d, default, default, 0);

        public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Vector4 ca, Vector4 cb, Vector4 cc) =>
            Into.Add(new DugPrim { A = a, B = b, C = c, Lo = Vector3.Min(Vector3.Min(a, b), c), Hi = Vector3.Max(Vector3.Max(a, b), c) });

        public bool Shaded => false;

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Vector3 color, float rock) =>
            Into.Add(new DugPrim { A = a, B = b, C = c, D = d, Quad = true, Lo = Vector3.Min(Vector3.Min(a, b), Vector3.Min(c, d)), Hi = Vector3.Max(Vector3.Max(a, b), Vector3.Max(c, d)) });
    }

    private struct DugContacts : IDigFaceSink
    {
        public List<ContactShape> Into;
        public Vector3 Min, Max;
        public int Cell, Sub;

        public void Smooth(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd, Vector4 ca, Vector4 cb, Vector4 cc, Vector4 cd) =>
            Quad(a, b, c, d, default, default, 0);

        public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Vector4 ca, Vector4 cb, Vector4 cc)
        {
            var lo = Vector3.Min(Vector3.Min(a, b), c);
            var hi = Vector3.Max(Vector3.Max(a, b), c);
            if (hi.X < Min.X || lo.X > Max.X || hi.Y < Min.Y || lo.Y > Max.Y || hi.Z < Min.Z || lo.Z > Max.Z)
                return;
            Into.Add(ContactShape.FromTriangle(a, b, c, new ShapeId(ShapeKind.Terrain, Cell, Sub++)));
        }

        public bool Shaded => false;


        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Vector3 color, float rock)
        {
            var lo = Vector3.Min(Vector3.Min(a, b), Vector3.Min(c, d));
            var hi = Vector3.Max(Vector3.Max(a, b), Vector3.Max(c, d));
            if (hi.X < Min.X || lo.X > Max.X || hi.Y < Min.Y || lo.Y > Max.Y || hi.Z < Min.Z || lo.Z > Max.Z)
                return;
            Into.Add(ContactShape.FromTriangle(a, b, c, new ShapeId(ShapeKind.Terrain, Cell, Sub++)));
            Into.Add(ContactShape.FromTriangle(a, c, d, new ShapeId(ShapeKind.Terrain, Cell, Sub++)));
        }
    }

    /// <summary>One line for the logs: sizes and build time.</summary>
    public string Describe()
    {
        EnsureTree();
        return $"{_boxCount} boxes ({_isProp.Count(p => p)} prop colliders), {_obbs.Count} oriented boxes, {_meshes.Count} meshes, "
            + (_barrier.Length > 0 ? $"{_barrier.Length} boundary barrier pieces, " : "")
            + $"terrain {(Terrain != null ? "yes" : "no")}, {(_map?.Movers.Count ?? 0)} movers; BVH {_tree.NodeCount} nodes, depth {_tree.Depth}, built in {BuildMs:0.00} ms";
    }
}
